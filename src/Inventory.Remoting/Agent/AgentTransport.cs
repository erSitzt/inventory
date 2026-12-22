using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;

using Inventory.Core;
using Microsoft.Extensions.Localization;

namespace Inventory.Remoting.Agent;

/// <summary>
/// Zustellung über den fest installierten Agenten: der Job wird bereitgelegt, der Agent holt ihn über seine
/// ausgehende Verbindung ab. Funktioniert damit auch für Rechner, die der Server nicht direkt erreicht.
/// </summary>
public sealed class AgentTransport(AgentHub hub, IStringLocalizer<SharedResource>? localizer = null) : IRemoteTransport
{
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;

    /// <summary>
    /// Der Agent fragt im Normalfall ununterbrochen nach; meldet er sich so lange nicht, ist er offline. Arbeitet er gerade an
    /// einem anderen Job, zählt die Frist erst ab dessen Ende.
    /// </summary>
    public TimeSpan PickupTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Wie oft der Server nachsieht, ob der Agent noch an seinem anderen Job arbeitet.</summary>
    public TimeSpan BusyCheckInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// So lange wartet ein abgebrochener Job noch auf das Ergebnis des Agenten (wie über SMB). Der Agent erfährt vom Abbruch mit
    /// seiner nächsten Meldung, spätestens nach seinem Lebenszeichen-Takt (15 Sekunden).
    /// </summary>
    public TimeSpan CancelGrace { get; init; } = TimeSpan.FromMinutes(1);

    public TransportKind Kind => TransportKind.Agent;

    public async Task<JobResult> RunAsync(RemoteTarget target, JobManifest job, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress, CancellationToken ct)
    {
        var pending = hub.Enqueue(target.Host, job, files, progress, target.RunAsAccount);
        try
        {
            while (true)
            {
                // Vor dem Abholen: Stellt der Server den Job gleich danach wieder ein (die Verbindung war schon weg), sieht es dieser
                // Durchgang, statt auf ein späteres Wiedereinstellen zu warten.
                var returned = pending.Returned;
                try
                {
                    await WaitForPickupAsync(pending, target.Host, progress, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // Noch nicht abgeholt: er startet nie mehr. Sonst hat ihn der Agent gerade in diesem Moment geholt.
                    if (AgentHub.TryWithdraw(pending))
                        throw;
                    return await CancelAsync(pending, target.Host, progress, ct);
                }

                // Die Antwort mit dem Job kann unterwegs verloren gehen (VPN verbindet neu): Dann stellt ihn der Server wieder ein,
                // sobald der Agent erneut fragt, ohne ihn zu haben, und hier beginnt das Warten aufs Abholen von vorn.
                try
                {
                    if (await Task.WhenAny(pending.Completion.Task, returned).WaitAsync(pending.Limit, ct) == returned)
                    {
                        progress?.Report(new ProgressEvent
                        {
                            Kind = ProgressKind.Output,
                            Text = L["The job did not reach the agent on {0} (connection lost); it waits for the agent again.", target.Host],
                        });
                        continue;
                    }
                    return await pending.Completion.Task;
                }
                catch (TimeoutException)
                {
                    // Ein Notebook, das mitten im Job das Netz verlässt (etwa durch einen Neustart), meldet sein Ergebnis später nach.
                    throw new RemoteException(L["The agent on {0} returned no result (connection lost during the job?).", target.Host], resultMayFollow: true);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // Eben wieder eingestellt: Er wartet, also nur zurückziehen.
                    if (AgentHub.TryWithdraw(pending))
                        throw;
                    return await CancelAsync(pending, target.Host, progress, ct);
                }
            }
        }
        finally
        {
            hub.Withdraw(pending);
        }
    }

    /// <summary>
    /// Bricht einen abgeholten Job auf dem Agenten ab und wartet bis zu <see cref="CancelGrace"/> auf sein Ergebnis: Es zeigt, wie
    /// weit der Job kam. Ohne Ergebnis (Agent weg, oder ein älterer Agent, der den Abbruch nicht kennt) bleibt es beim Abbruch.
    /// </summary>
    private async Task<JobResult> CancelAsync(AgentJob pending, string host, IProgress<ProgressEvent>? progress, CancellationToken ct)
    {
        // Ohne Lebenszeichen arbeitet der Agent nicht mehr an dem Job (Rechner aus, vom Netz): auf ihn zu warten lohnt nicht.
        if (!hub.IsLive(pending))
            throw new OperationCanceledException(ct);
        pending.RequestCancel();
        progress?.Report(new ProgressEvent { Kind = ProgressKind.Output, Text = L["Cancelled: the agent on {0} stops the job and reports how far it got.", host] });
        try
        {
            return await pending.Completion.Task.WaitAsync(CancelGrace, CancellationToken.None);
        }
        catch (TimeoutException)
        {
            throw new OperationCanceledException(ct);
        }
    }

    /// <summary>
    /// Wartet, bis der Agent den Job abholt. Der Agent arbeitet je Spur einen Job nach dem anderen ab (<see cref="AgentLanes"/>:
    /// ein leichter Job läuft neben einem schweren, ein älterer Agent kennt nur eine Spur): Solange er an einem Job arbeitet, der
    /// diesen aufhält, und sich dazu meldet, wartet der Job, längstens bis zu dessen Zeitlimit. Ein leichter Job (Scan, Protokolle,
    /// Wecken) wartet nicht so lange: Scans im Hintergrund liefen sonst stundenlang, und wer ein Protokoll lesen will, wartet keine
    /// halbe Stunde. Kehrt zurück, sobald der Job abgeholt ist; sonst eine <see cref="RemoteException"/> mit dem Grund.
    /// </summary>
    private async Task WaitForPickupAsync(AgentJob pending, string host, IProgress<ProgressEvent>? progress, CancellationToken ct)
    {
        var giveUpWhileBusy = AgentLanes.IsLight(pending.Manifest) ? DateTime.UtcNow + PickupTimeout : DateTime.MaxValue;
        // Seit wann der Agent nicht (mehr erkennbar) an einem anderen Job arbeitet: ab da läuft die Frist zum Abholen.
        var idleSince = DateTime.UtcNow;
        AgentJob? reported = null;
        DateTime busyUntil = default;
        var wasBusy = false;
        // Der andere Job ist erst nach seinem Zeitlimit verschwunden (sein Transport hat aufgegeben): Der Agent war die ganze
        // Zeit beschäftigt, nicht weg.
        var ranOut = false;
        while (true)
        {
            var now = DateTime.UtcNow;
            TimeSpan wait;
            if (hub.Running(host, pending) is { } running && running.PickedUpUtc is { } started)
            {
                (idleSince, wasBusy, busyUntil) = (now, true, started + running.Limit);
                if (now >= busyUntil || now >= giveUpWhileBusy)
                {
                    if (AgentHub.TryWithdraw(pending))
                        throw Busy(host, running);
                    return;
                }
                if (reported != running)
                {
                    reported = running;
                    progress?.Report(new ProgressEvent
                    {
                        Kind = ProgressKind.Output,
                        Text = L["Waiting: the agent is busy with another job ({0}, since {1}).", running.Description, Clock(started)],
                    });
                }
                var next = busyUntil < giveUpWhileBusy ? busyUntil : giveUpWhileBusy;
                wait = next - now < BusyCheckInterval ? next - now : BusyCheckInterval;
            }
            else
            {
                // Erst jetzt ist der Agent erkennbar frei: ab hier zählt die Frist zum Abholen, nicht ab der letzten Prüfung davor.
                if (wasBusy)
                    (ranOut, wasBusy, idleSince) = (now >= busyUntil, false, now);
                wait = idleSince + PickupTimeout - now;
                if (wait <= TimeSpan.Zero)
                {
                    if (AgentHub.TryWithdraw(pending))
                        throw ranOut && reported is not null
                            ? Busy(host, reported)
                            : new RemoteException(L["The agent on {0} did not pick up the job – the computer is off or the agent is not running.", host],
                                failure: DeliveryFailure.AgentNotConnected);
                    // In diesem Moment doch abgeholt: dann läuft er, und das Ergebnis kommt.
                    return;
                }
                if (wait > BusyCheckInterval)
                    wait = BusyCheckInterval;
            }
            try
            {
                await pending.PickedUp.Task.WaitAsync(wait, ct);
                return;
            }
            catch (TimeoutException)
            {
            }
        }
    }

    /// <summary>Kein Ausweichen auf einen anderen Weg: zwei Installationen zugleich kämen sich in die Quere.</summary>
    private RemoteException Busy(string host, AgentJob running) =>
        new(L["The agent on {0} is still busy with another job ({1}, since {2}) and did not get to this one.", host, running.Description,
            running.PickedUpUtc is { } started ? Clock(started) : "?"], noFallback: true, failure: DeliveryFailure.AgentBusy);

    private static string Clock(DateTime utc) => utc.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
