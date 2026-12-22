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
    private TaskCompletionSource _pickedUp = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _returned = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Vollendet, sobald der Agent den Job abholt; nach <see cref="TryReturn"/> ein neues für die nächste Abholung.</summary>
    internal TaskCompletionSource PickedUp => Volatile.Read(ref _pickedUp);
    /// <summary>
    /// Vollendet, wenn der Server den abgeholten Job wieder einstellt, weil er nie beim Agenten ankam (<see cref="TryReturn"/>):
    /// Der Transport wartet dann wieder aufs Abholen.
    /// </summary>
    internal Task Returned => Volatile.Read(ref _returned).Task;
    internal TaskCompletionSource<JobResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private const int Queued = 0, Taken = 1, Withdrawn = 2;
    /// <summary>
    /// Wartet, abgeholt oder zurückgezogen. Abholen und Zurückziehen schließen sich aus: ein Job, den der Server nach Ablauf der
    /// Frist aufgibt, läuft nicht doch noch auf dem Agenten (und ein abgeholter nicht zusätzlich auf anderem Weg).
    /// </summary>
    private int _state;
    private long _pickedUpTicks, _lastSignTicks;
    private int _receiving, _cancel;
    /// <summary>
    /// Lebenszeichen, Abbruch und Wiedereinstellen schließen sich aus: Meldet sich der Agent zum Job, während der Server ihn
    /// wieder einstellen will, gewinnt die Meldung (er läuft dort), und ein abgebrochener Job wird nicht wieder ausgegeben.
    /// </summary>
    private readonly object _signLock = new();

    /// <summary>Zugangsdaten je <see cref="JobStep.CredentialId"/>, die der Verbindung unter <see cref="ConnectionAccount"/>.</summary>
    private readonly ConcurrentDictionary<int, NetworkCredential> _secrets = new();
    /// <summary>Schon gegebene Antworten, je Konto mit dem Schlüssel, für den sie verschlüsselt sind.</summary>
    private readonly Dictionary<int, (string Modulus, string Exponent, SecretAnswer Answer)> _answers = [];
    /// <summary>IDs der Zugangsdaten auf dem Server beginnen bei 1.</summary>
    private const int ConnectionAccount = 0;

    /// <summary>Wann der Agent den Job abgeholt hat; null, solange er wartet.</summary>
    public DateTime? PickedUpUtc => Interlocked.Read(ref _pickedUpTicks) is > 0 and var ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;

    /// <summary>Wann sich der Agent zuletzt zu diesem Job gemeldet hat (Abholen, Dateien, Fortschritt, Zugangsdaten).</summary>
    public DateTime? LastSignUtc => Interlocked.Read(ref _lastSignTicks) is > 0 and var ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;

    /// <summary>So lange darf der Job nach der Abholung dauern (<see cref="AgentHub.LimitOf"/>); danach gibt der Server ihn auf.</summary>
    public TimeSpan Limit { get; init; }
    /// <summary>
    /// Kein Job aus der Warteschlange, sondern die Fortsetzung eines schon beendeten nach einem Neustart
    /// (<see cref="AgentHub.Continues"/>): Sie zählt nur als Arbeit des Agenten, wieder einstellen lässt sie sich nicht.
    /// </summary>
    internal bool Continuation { get; init; }
    /// <summary>Laufende Nummer beim Einreihen: Der ältere Job geht vor, auch über die Spuren hinweg.</summary>
    internal long Order { get; init; }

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
    public void Touch()
    {
        lock (_signLock)
            Interlocked.Exchange(ref _lastSignTicks, DateTime.UtcNow.Ticks);
    }

    /// <summary>
    /// Das Ergebnis kommt gerade an. Ein großes (bis 64 MB) braucht über eine langsame Leitung Minuten, in denen der Agent sonst
    /// nichts meldet; so lange arbeitet er noch an diesem Job.
    /// </summary>
    public void ReceivingResult(bool receiving)
    {
        lock (_signLock)
            Interlocked.Exchange(ref _receiving, receiving ? 1 : 0);
        Touch();
    }

    /// <summary>
    /// Der Job wurde abgebrochen, nachdem der Agent ihn abgeholt hat. Der Agent erfährt es mit seiner nächsten Meldung zum Job
    /// (<see cref="AgentProtocol.CancelHeader"/>), bricht ab und liefert sein Ergebnis.
    /// </summary>
    public bool CancelRequested => Volatile.Read(ref _cancel) == 1;

    internal void RequestCancel()
    {
        lock (_signLock)
            Interlocked.Exchange(ref _cancel, 1);
    }

    /// <summary>Der Agent hat sich seit <paramref name="since"/> zu diesem Job gemeldet oder liefert gerade sein Ergebnis.</summary>
    internal bool LiveSince(DateTime since) => Volatile.Read(ref _receiving) == 1 || LastSignUtc >= since;

    internal bool TryTake()
    {
        lock (_signLock)
        {
            if (Interlocked.CompareExchange(ref _state, Taken, Queued) != Queued)
                return false;
            var now = DateTime.UtcNow.Ticks;
            Interlocked.Exchange(ref _pickedUpTicks, now);
            Interlocked.Exchange(ref _lastSignTicks, now);
            return true;
        }
    }

    /// <summary>
    /// Stellt einen abgeholten Job wieder ein, zu dem sich der Agent seit dem Abholen nicht gemeldet hat (keine Datei, kein
    /// Fortschritt, keine Zugangsdaten, kein Ergebnis) und der nicht abgebrochen wurde: Die Antwort mit dem Job kam nie an.
    /// </summary>
    internal bool TryReturn()
    {
        TaskCompletionSource returned;
        lock (_signLock)
        {
            if (CancelRequested || Volatile.Read(ref _receiving) == 1 || Interlocked.Read(ref _lastSignTicks) != Interlocked.Read(ref _pickedUpTicks)
                || Volatile.Read(ref _state) != Taken)
                return false;
            returned = Volatile.Read(ref _returned);
            // Vor dem Zustand: Wer den Job danach abholt, vollendet schon das neue.
            Volatile.Write(ref _pickedUp, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            Volatile.Write(ref _returned, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            Interlocked.Exchange(ref _pickedUpTicks, 0);
            // Nur der Transport (Zurückziehen) und das Abholen ändern den Zustand sonst; beide brauchen einen wartenden Job.
            Interlocked.Exchange(ref _state, Queued);
        }
        returned.TrySetResult();
        return true;
    }

    /// <summary>Weder abgeholt noch zurückgezogen.</summary>
    internal bool Waiting => Volatile.Read(ref _state) == Queued;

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

    /// <summary>
    /// Gibt die Zugangsdaten eines Kontos für genau einen Schlüssel heraus; danach vergisst der Server sie für diesen Job und
    /// behält nur die verschlüsselte Antwort. Dieselbe Anfrage bekommt sie wieder: Geht die Antwort unterwegs verloren (VPN),
    /// fragt der Agent noch einmal, und lesen kann sie nur der Runner, der den Schlüssel erzeugt hat.
    /// </summary>
    /// <returns>null, wenn der Job das Konto nicht braucht oder ein anderer Schlüssel es schon bekommen hat.</returns>
    /// <exception cref="ArgumentException">Kein brauchbarer Schlüssel in der Anfrage; die Zugangsdaten bleiben.</exception>
    public SecretAnswer? AnswerSecret(SecretRequest request)
    {
        var account = request.CredentialId ?? ConnectionAccount;
        lock (_answers)
        {
            if (_answers.TryGetValue(account, out var given))
                return given.Modulus == request.Modulus && given.Exponent == request.Exponent ? given.Answer : null;
            if (!_secrets.TryGetValue(account, out var credential))
                return null;
            var answer = JobSecrets.Answer(request, JobSecrets.Account(credential), credential.Password);
            _answers[account] = (request.Modulus, request.Exponent, answer);
            _secrets.TryRemove(account, out _);
            return answer;
        }
    }
}

/// <summary>Welche Jobs eine Abfrage des Agenten nimmt (<see cref="AgentPollRequest.Accepts"/>).</summary>
[Flags]
public enum AgentLaneSet
{
    /// <summary>Keine: nur warten, bis ein Job des Rechners endet (ein veralteter Agent, der erst ein Update braucht).</summary>
    None = 0,
    Light = 1,
    Heavy = 2,
    Any = Light | Heavy,
}

/// <summary>
/// Briefkasten zwischen Server und Agenten: Jobs warten hier, bis der Agent des Rechners sie abholt. Leichte Jobs
/// (<see cref="AgentLanes"/>) und schwere warten getrennt: Ein Agent, der beide Spuren kennt, holt einen leichten Job auch,
/// während ein schwerer läuft.
/// </summary>
public sealed class AgentHub
{
    private sealed class HostQueues
    {
        public Channel<AgentJob> Light { get; } = Channel.CreateUnbounded<AgentJob>();
        public Channel<AgentJob> Heavy { get; } = Channel.CreateUnbounded<AgentJob>();
        /// <summary>Der Agent meldet bei seiner letzten Abfrage, welche Spur frei ist: er arbeitet einen leichten Job neben einem schweren ab.</summary>
        public volatile bool Lanes;
        /// <summary>
        /// Endet ein Job des Rechners, kehrt eine Abfrage, die nur eine Spur nimmt, zurück: Der Agent fragt dann gleich mit der
        /// frei gewordenen, statt bis zum Ende der langen Abfrage zu warten.
        /// </summary>
        public TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Die zuletzt beendeten Jobs des Rechners: Nennt eine Abfrage einen davon als laufend, ist sie überholt.</summary>
        public ConcurrentQueue<string> Ended { get; } = new();
        /// <summary>
        /// Wartende Jobs, die Agent oder Rechner beenden (<see cref="AgentLanes.IsExclusive"/>): Wer hinter einem davon wartet, wartet
        /// wie dieser auf alles, was gerade läuft.
        /// </summary>
        public ConcurrentDictionary<AgentJob, byte> Exclusive { get; } = new();
    }

    /// <summary>So viele beendete Jobs je Rechner merkt sich der Server (<see cref="HostQueues.Ended"/>).</summary>
    private const int EndedKept = 16;

    private readonly ConcurrentDictionary<string, HostQueues> _queues = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Zählt die Jobs in der Reihenfolge, in der sie kommen: Über beide Spuren hinweg geht der ältere vor.</summary>
    private long _order;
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
        var job = new AgentJob(host, manifest, files, progress) { Limit = LimitOf(manifest), Order = Interlocked.Increment(ref _order) };
        job.KeepSecrets(accounts);
        var queues = Queues(host);
        if (AgentLanes.IsExclusive(manifest))
            queues.Exclusive[job] = 0;
        (AgentLanes.IsLight(manifest) ? queues.Light : queues.Heavy).Writer.TryWrite(job);
        return job;
    }

    /// <summary>
    /// Wartet bis zu <paramref name="wait"/> auf einen Job für den Rechner; null, wenn keiner kommt. Nimmt die Abfrage nur eine
    /// Spur, kehrt sie auch zurück, sobald ein Job des Rechners endet (<see cref="Complete"/>).
    /// </summary>
    /// <param name="lanes">Welche Jobs der Agent nimmt; null = ein älterer Agent ohne Spuren, der jeden nimmt, wenn er fragt.</param>
    /// <param name="running">Die Jobs, an denen der Agent beim Abschicken arbeitete (<see cref="AgentPollRequest.Running"/>).</param>
    /// <param name="holds">Alle Jobs, die der Agent hat (<see cref="AgentPollRequest.Holds"/>); null bei älteren Agenten.</param>
    public async Task<AgentJob?> DequeueAsync(string host, TimeSpan wait, CancellationToken ct, AgentLaneSet? lanes = null, IReadOnlyCollection<string>? running = null,
        IReadOnlyCollection<string>? holds = null)
    {
        var queues = Queues(host);
        if (holds is not null)
        {
            var held = new HashSet<string>(holds, StringComparer.OrdinalIgnoreCase);
            foreach (var lost in _active.Values.Where(j => !j.Continuation && j.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && !held.Contains(j.Manifest.JobId)).ToList())
                Return(lost);
        }
        // Ein Agent, der erst ein Update braucht (keine Spur), nimmt nichts neben seinem Job: Leichte Jobs warten dann wie bei
        // einem älteren Agenten auf ihn, statt als „nicht abgeholt“ zu scheitern.
        queues.Lanes = lanes is { } named && named != AgentLaneSet.None;
        var take = lanes ?? AgentLaneSet.Any;
        // Vor dem ersten Blick in die Warteschlangen: ein Job, der gleich danach endet, weckt diese Abfrage.
        var finished = take == AgentLaneSet.Any ? null : Volatile.Read(ref queues.Finished).Task;
        // Erst danach: Endete ein Job des Agenten, während die Abfrage unterwegs war, hat sie den Wecker verpasst. Er hat seine
        // Spur dann schon frei und fragt gleich neu, statt bis zum Ende der langen Abfrage auf nichts zu warten.
        if (finished is not null && running is { Count: > 0 } && running.Any(queues.Ended.Contains))
            return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(wait);
        try
        {
            while (true)
            {
                // In der Reihenfolge, in der die Jobs kamen: Ein älterer Agent arbeitet wie bisher eine Warteschlange ab, und ein
                // früher Job der einen Spur wird nicht von späteren der anderen überholt.
                var light = take.HasFlag(AgentLaneSet.Light) && queues.Light.Reader.TryPeek(out var first) ? first : null;
                var heavy = take.HasFlag(AgentLaneSet.Heavy) && queues.Heavy.Reader.TryPeek(out var second) ? second : null;
                // Ein Job, der Agent oder Rechner beendet, geht nur an einen Agenten, der sonst nichts tut: Er bleibt vorn in seiner
                // Spur, bis der Agent mit beiden fragt (dann weckt ihn das Ende des laufenden Jobs), und nichts überholt ihn dort.
                // Ein zurückgezogener hält nichts auf: Er wird gelesen und übersprungen.
                var held = heavy is not null && take != AgentLaneSet.Any && heavy.Waiting && AgentLanes.IsExclusive(heavy.Manifest);
                if (held)
                    heavy = null;
                var next = light is not null && (heavy is null || light.Order < heavy.Order) ? queues.Light.Reader : heavy is not null ? queues.Heavy.Reader : null;
                if (next is not null)
                {
                    // Eine andere Abfrage kam zuvor: neu schauen.
                    if (!next.TryRead(out var job))
                        continue;
                    // Zurückgezogen, weil der Server nicht mehr wartet: überspringen.
                    queues.Exclusive.TryRemove(job, out _);
                    if (job.CancelRequested || !job.TryTake())
                        continue;
                    _active[job.Manifest.JobId] = job;
                    job.PickedUp.TrySetResult();
                    return job;
                }
                var waits = new List<Task> { Task.Delay(Timeout.Infinite, timeout.Token) };
                if (take.HasFlag(AgentLaneSet.Light))
                    waits.Add(queues.Light.Reader.WaitToReadAsync(timeout.Token).AsTask());
                if (take.HasFlag(AgentLaneSet.Heavy) && !held)
                    waits.Add(queues.Heavy.Reader.WaitToReadAsync(timeout.Token).AsTask());
                if (finished is not null)
                    waits.Add(finished);
                var done = await Task.WhenAny(waits);
                if (done == finished)
                    return null;
                await done;
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            // Die übrigen Wartenden lösen sich so von den Warteschlangen, statt dort bis zum nächsten Job zu hängen.
            timeout.Cancel();
        }
    }

    /// <summary>Laufender Job, sofern er dem angegebenen Rechner gehört.</summary>
    public AgentJob? Find(string jobId, string host) =>
        _active.TryGetValue(jobId, out var job) && job.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ? job : null;

    /// <summary>
    /// Der Job, an dem der Agent des Rechners gerade arbeitet (außer <paramref name="except"/>); null, wenn er keinen hat oder
    /// sich seit <see cref="LiveWithin"/> nicht mehr dazu gemeldet hat. Mit <paramref name="except"/> nur einer, der ihn aufhält:
    /// Kennt der Agent die Spuren, hält ein schwerer Job einen leichten nicht auf und umgekehrt, außer einer der beiden beendet
    /// Agent oder Rechner (<see cref="AgentLanes.IsExclusive"/>): der läuft allein. Ebenso ein schwerer Job, vor dem ein solcher
    /// wartet: Der geht erst, wenn der Agent nichts mehr tut, und der schwere nach ihm. Ein leichter läuft dagegen neben einem
    /// schweren auch vor einem wartenden Neustart; der wartet dann noch auf ihn, nicht aber auf spätere.
    /// </summary>
    public AgentJob? Running(string host, AgentJob? except = null)
    {
        var since = DateTime.UtcNow - LiveWithin;
        var queues = Queues(host);
        foreach (var gone in queues.Exclusive.Keys.Where(j => !j.Waiting))
            queues.Exclusive.TryRemove(gone, out _);
        var alone = except is not null && (AgentLanes.IsExclusive(except.Manifest)
                                           || !AgentLanes.IsLight(except.Manifest) && queues.Exclusive.Keys.Any(j => j.Order < except.Order));
        var lane = except is not null && queues.Lanes && !alone ? AgentLanes.IsLight(except.Manifest) : (bool?)null;
        return _active.Values
            .Where(j => j != except && j.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && j.LiveSince(since)
                        && (lane is null || AgentLanes.IsLight(j.Manifest) == lane || AgentLanes.IsExclusive(j.Manifest)))
            .OrderBy(j => j.PickedUpUtc)
            .FirstOrDefault();
    }

    /// <summary>Der Agent hat sich innerhalb von <see cref="LiveWithin"/> zu dem Job gemeldet: er arbeitet noch daran.</summary>
    public bool IsLive(AgentJob job) => job.LiveSince(DateTime.UtcNow - LiveWithin);

    public void Complete(AgentJob job, JobResult result)
    {
        _active.TryRemove(job.Manifest.JobId, out _);
        job.Completion.TrySetResult(result);
        SignalEnd(Queues(job.Host), job.Manifest.JobId);
    }

    /// <summary>Der Agent setzt einen Job nach einem Neustart fort und arbeitet noch daran (<see cref="AgentContinuation"/>).</summary>
    public void Continues(string host, string jobId, AgentContinuation continuation)
    {
        var id = AgentContinuation.IdOf(jobId, continuation.Sequence);
        var queues = Queues(host);
        lock (queues.Ended)
        {
            // Das Lebenszeichen hat das Ergebnis überholt oder kam nach ihm an: Die Fortsetzung ist vorbei.
            if (queues.Ended.Contains(id))
                return;
            // Es läuft immer nur eine; eine andere hat der Agent nicht beendet, sondern verloren (Rechner mittendrin aus).
            foreach (var other in _active.Values.Where(j => j.Continuation && j.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && j.Manifest.JobId != id).ToList())
                _active.TryRemove(new KeyValuePair<string, AgentJob>(other.Manifest.JobId, other));
            if (!_active.TryGetValue(id, out var job))
            {
                var manifest = new JobManifest { JobId = id, Steps = [.. continuation.Steps.Take(MaxContinuedSteps)] };
                job = new AgentJob(host, manifest, [], null) { Limit = LimitOf(manifest), Order = Interlocked.Increment(ref _order), Continuation = true };
                job.TryTake();
                _active[id] = job;
            }
            if (job.Host.Equals(host, StringComparison.OrdinalIgnoreCase))
                job.Touch();
        }
    }

    /// <summary>Das Ergebnis der Fortsetzung ist da (oder kommt gerade): Wer auf sie wartet, ist an der Reihe.</summary>
    public void ContinuationEnded(string host, string jobId, int sequence)
    {
        var id = AgentContinuation.IdOf(jobId, sequence);
        var queues = Queues(host);
        lock (queues.Ended)
        {
            if (_active.TryGetValue(id, out var job) && job.Continuation && job.Host.Equals(host, StringComparison.OrdinalIgnoreCase))
                _active.TryRemove(id, out _);
            SignalEnd(queues, id);
        }
    }

    /// <summary>Mehr Schritte einer Fortsetzung braucht der Server nicht zu kennen.</summary>
    private const int MaxContinuedSteps = 500;

    private static void SignalEnd(HostQueues queues, string jobId)
    {
        // Vor dem Wecken: Eine Abfrage, die den alten Wecker nicht mehr sieht, findet den Job hier.
        queues.Ended.Enqueue(jobId);
        while (queues.Ended.Count > EndedKept && queues.Ended.TryDequeue(out _))
        {
        }
        Interlocked.Exchange(ref queues.Finished, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    /// <summary>
    /// Stellt einen abgeholten Job wieder ein, der nie beim Agenten ankam (<see cref="AgentJob.TryReturn"/>): Die Antwort auf die
    /// Abfrage ging unterwegs verloren, etwa weil das VPN gerade neu verband. Er wartet wieder in seiner Spur.
    /// </summary>
    /// <returns>false, wenn sich der Agent zu dem Job schon gemeldet hat (dann läuft er dort) oder er abgebrochen ist.</returns>
    public bool Return(AgentJob job)
    {
        if (!job.TryReturn())
            return false;
        _active.TryRemove(new KeyValuePair<string, AgentJob>(job.Manifest.JobId, job));
        var queues = Queues(job.Host);
        if (AgentLanes.IsExclusive(job.Manifest))
            queues.Exclusive[job] = 0;
        (AgentLanes.IsLight(job.Manifest) ? queues.Light : queues.Heavy).Writer.TryWrite(job);
        return true;
    }

    /// <summary>Zieht einen wartenden Job zurück; false, wenn der Agent ihn schon abgeholt hat.</summary>
    internal static bool TryWithdraw(AgentJob job) => job.TryWithdraw();

    /// <summary>Der Server wartet nicht mehr auf den Job: er wird nicht mehr abgeholt, und Meldungen dazu laufen ins Leere.</summary>
    internal void Withdraw(AgentJob job)
    {
        job.TryWithdraw();
        Queues(job.Host).Exclusive.TryRemove(job, out _);
        _active.TryRemove(job.Manifest.JobId, out _);
    }

    private HostQueues Queues(string host) => _queues.GetOrAdd(host, _ => new HostQueues());
}
