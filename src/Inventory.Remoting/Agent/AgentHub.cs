using System.Collections.Concurrent;
using System.Net;
using System.Threading.Channels;
using Inventory.Contracts;
using Inventory.Core.Abstractions;

namespace Inventory.Remoting.Agent;

public sealed class AgentJob(string host, JobManifest manifest, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress)
{
    public string Host { get; } = host;
    public JobManifest Manifest { get; } = manifest;
    public IReadOnlyList<JobFile> Files { get; } = files;
    public IProgress<ProgressEvent>? Progress { get; } = progress;
    internal TaskCompletionSource PickedUp { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource<JobResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private const int Queued = 0, Taken = 1, Withdrawn = 2;
    /// <summary>
    /// Wartet, abgeholt oder zurückgezogen. Abholen und Zurückziehen schließen sich aus: ein Job, den der Server nach Ablauf der
    /// Frist aufgibt, läuft nicht doch noch auf dem Agenten (und ein abgeholter nicht zusätzlich auf anderem Weg).
    /// </summary>
    private int _state;
    private long _pickedUpTicks, _lastSignTicks;
    private int _receiving, _cancel;

    /// <summary>Zugangsdaten je <see cref="JobStep.CredentialId"/>, die der Verbindung unter <see cref="ConnectionAccount"/>.</summary>
    private readonly ConcurrentDictionary<int, NetworkCredential> _secrets = new();
    /// <summary>IDs der Zugangsdaten auf dem Server beginnen bei 1.</summary>
    private const int ConnectionAccount = 0;

    /// <summary>Wann der Agent den Job abgeholt hat; null, solange er wartet.</summary>
    public DateTime? PickedUpUtc => Interlocked.Read(ref _pickedUpTicks) is > 0 and var ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;

    /// <summary>Wann sich der Agent zuletzt zu diesem Job gemeldet hat (Abholen, Dateien, Fortschritt, Zugangsdaten).</summary>
    public DateTime? LastSignUtc => Interlocked.Read(ref _lastSignTicks) is > 0 and var ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;

    /// <summary>So lange darf der Job nach der Abholung dauern (<see cref="AgentHub.LimitOf"/>); danach gibt der Server ihn auf.</summary>
    public TimeSpan Limit { get; init; }

    /// <summary>Was der Job tut, für Meldungen: die Namen seiner Schritte.</summary>
    public string Description
    {
        get
        {
            var names = Manifest.Steps.Select(s => string.IsNullOrWhiteSpace(s.Name) ? s.Type.ToString() : s.Name.Trim()).Distinct().ToList();
            return names.Count <= 3 ? string.Join(", ", names) : string.Join(", ", names.Take(3)) + ", …";
        }
    }

    /// <summary>Der Agent meldet sich zu diesem Job: er arbeitet noch daran.</summary>
    public void Touch() => Interlocked.Exchange(ref _lastSignTicks, DateTime.UtcNow.Ticks);

    /// <summary>
    /// Das Ergebnis kommt gerade an. Ein großes (bis 64 MB) braucht über eine langsame Leitung Minuten, in denen der Agent sonst
    /// nichts meldet; so lange arbeitet er noch an diesem Job.
    /// </summary>
    public void ReceivingResult(bool receiving)
    {
        Interlocked.Exchange(ref _receiving, receiving ? 1 : 0);
        Touch();
    }

    /// <summary>
    /// Der Job wurde abgebrochen, nachdem der Agent ihn abgeholt hat. Der Agent erfährt es mit seiner nächsten Meldung zum Job
    /// (<see cref="AgentProtocol.CancelHeader"/>), bricht ab und liefert sein Ergebnis.
    /// </summary>
    public bool CancelRequested => Volatile.Read(ref _cancel) == 1;

    internal void RequestCancel() => Interlocked.Exchange(ref _cancel, 1);

    /// <summary>Der Agent hat sich seit <paramref name="since"/> zu diesem Job gemeldet oder liefert gerade sein Ergebnis.</summary>
    internal bool LiveSince(DateTime since) => Volatile.Read(ref _receiving) == 1 || LastSignUtc >= since;

    internal bool TryTake()
    {
        if (Interlocked.CompareExchange(ref _state, Taken, Queued) != Queued)
            return false;
        var now = DateTime.UtcNow.Ticks;
        Interlocked.Exchange(ref _pickedUpTicks, now);
        Interlocked.Exchange(ref _lastSignTicks, now);
        return true;
    }

    /// <summary>Zieht den Job zurück, sofern der Agent ihn noch nicht abgeholt hat.</summary>
    internal bool TryWithdraw() => Interlocked.CompareExchange(ref _state, Withdrawn, Queued) == Queued;

    /// <summary>Zugangsdaten für <see cref="StepRunAs.CredentialsUser"/>: nur die, nach denen die Schritte des Jobs fragen können.</summary>
    internal void KeepSecrets(Func<int?, NetworkCredential?>? accounts)
    {
        if (accounts is null)
            return;
        foreach (var id in JobSecrets.Accounts(Manifest))
            if (accounts(id) is { } credential)
                _secrets[id ?? ConnectionAccount] = credential;
    }

    /// <summary>Gibt die Zugangsdaten eines Kontos genau einmal heraus; danach vergisst der Server sie für diesen Job.</summary>
    /// <param name="credentialId"><see cref="SecretRequest.CredentialId"/>; null = die Zugangsdaten der Verbindung.</param>
    public NetworkCredential? TakeSecret(int? credentialId = null) =>
        _secrets.TryRemove(credentialId ?? ConnectionAccount, out var credential) ? credential : null;
}

/// <summary>Briefkasten zwischen Server und Agenten: Jobs warten hier, bis der Agent des Rechners sie abholt.</summary>
public sealed class AgentHub
{
    private readonly ConcurrentDictionary<string, Channel<AgentJob>> _queues = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AgentJob> _active = new();

    /// <summary>
    /// Meldet sich der Agent so lange nicht zu seinem laufenden Job, arbeitet er nicht mehr daran (Rechner aus, vom Netz).
    /// Der Agent meldet sich während eines Jobs mindestens alle 15 Sekunden.
    /// </summary>
    public TimeSpan LiveWithin { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Zuschlag auf die Zeitlimits der Schritte, ehe der Server einen abgeholten Job aufgibt.</summary>
    public TimeSpan Slack { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Jeder Schritt zählt mindestens so lange, auch mit kürzerem Zeitlimit.</summary>
    public TimeSpan MinimumStepTime { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Wie lange ein Job nach der Abholung dauern darf: die Zeitlimits seiner Schritte und ein Zuschlag. Die Schritte haben eigene
    /// Zeitlimits; die Obergrenze fängt nur einen mitten im Job verschwundenen Agenten ab.
    /// </summary>
    public TimeSpan LimitOf(JobManifest manifest) =>
        TimeSpan.FromSeconds(manifest.Steps.Sum(s => Math.Max(s.TimeoutSeconds, MinimumStepTime.TotalSeconds))) + Slack;

    /// <param name="accounts">Zugangsdaten, nach denen der Runner für <see cref="StepRunAs.CredentialsUser"/> fragt (<see cref="RemoteTarget.RunAsAccount"/>).</param>
    public AgentJob Enqueue(string host, JobManifest manifest, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress, Func<int?, NetworkCredential?>? accounts = null)
    {
        var job = new AgentJob(host, manifest, files, progress) { Limit = LimitOf(manifest) };
        job.KeepSecrets(accounts);
        Queue(host).Writer.TryWrite(job);
        return job;
    }

    /// <summary>Wartet bis zu <paramref name="wait"/> auf einen Job für den Rechner; null, wenn keiner kommt.</summary>
    public async Task<AgentJob?> DequeueAsync(string host, TimeSpan wait, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(wait);
        try
        {
            while (true)
            {
                var job = await Queue(host).Reader.ReadAsync(timeout.Token);
                // Zurückgezogen, weil der Server nicht mehr wartet: überspringen.
                if (!job.TryTake())
                    continue;
                _active[job.Manifest.JobId] = job;
                job.PickedUp.TrySetResult();
                return job;
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Laufender Job, sofern er dem angegebenen Rechner gehört.</summary>
    public AgentJob? Find(string jobId, string host) =>
        _active.TryGetValue(jobId, out var job) && job.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ? job : null;

    /// <summary>
    /// Der Job, an dem der Agent des Rechners gerade arbeitet (außer <paramref name="except"/>); null, wenn er keinen hat oder
    /// sich seit <see cref="LiveWithin"/> nicht mehr dazu gemeldet hat.
    /// </summary>
    public AgentJob? Running(string host, AgentJob? except = null)
    {
        var since = DateTime.UtcNow - LiveWithin;
        return _active.Values
            .Where(j => j != except && j.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && j.LiveSince(since))
            .OrderBy(j => j.PickedUpUtc)
            .FirstOrDefault();
    }

    /// <summary>Der Agent hat sich innerhalb von <see cref="LiveWithin"/> zu dem Job gemeldet: er arbeitet noch daran.</summary>
    public bool IsLive(AgentJob job) => job.LiveSince(DateTime.UtcNow - LiveWithin);

    public void Complete(AgentJob job, JobResult result)
    {
        _active.TryRemove(job.Manifest.JobId, out _);
        job.Completion.TrySetResult(result);
    }

    /// <summary>Zieht einen wartenden Job zurück; false, wenn der Agent ihn schon abgeholt hat.</summary>
    internal static bool TryWithdraw(AgentJob job) => job.TryWithdraw();

    /// <summary>Der Server wartet nicht mehr auf den Job: er wird nicht mehr abgeholt, und Meldungen dazu laufen ins Leere.</summary>
    internal void Withdraw(AgentJob job)
    {
        job.TryWithdraw();
        _active.TryRemove(job.Manifest.JobId, out _);
    }

    private Channel<AgentJob> Queue(string host) => _queues.GetOrAdd(host, _ => Channel.CreateUnbounded<AgentJob>());
}
