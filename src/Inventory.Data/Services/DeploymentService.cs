using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Text;
using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

using Inventory.Core;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>Legt Deployments an, führt sie im Hintergrund aus und hält den Live-Stand laufender Ziele bereit.</summary>
/// <summary>Einstellungen eines Deployments; die Grenzen sind optional (null = keine).</summary>
public sealed record DeploymentOptions(bool ScanAfter, bool RetryOffline = false, bool RespectWindow = false,
    int? MaxFailures = null, int? MaxFailurePercent = null, int? MaxParallel = null)
{
    /// <summary>true = nur freigegebene Pakete; gilt für Operatoren und Zeitpläne, nicht für Administratoren.</summary>
    public bool RequireApproved { get; init; }
    /// <summary>Nicht erreichbare Rechner per Wake-on-LAN wecken; sie warten dann wie mit <see cref="RetryOffline"/>.</summary>
    public bool Wake { get; init; }
    /// <summary>Gestufter Rollout: die Mitglieder dieser Sammlung unter den Zielen laufen zuerst; null = alle zugleich.</summary>
    public int? PilotCollectionId { get; init; }
    /// <summary>Stunden zwischen dem letzten Rechner der Pilotgruppe und dem Start der übrigen.</summary>
    public int PilotHoldHours { get; init; } = 24;
    /// <summary>Höchste Fehlerquote der Pilotgruppe in Prozent, bei der die übrigen noch starten.</summary>
    public int PilotMaxFailurePercent { get; init; }
    /// <summary>Der auslösende Zeitplan, damit sich später sagen lässt, auf welchen Rechnern er schon erfolgreich war.</summary>
    public int? ScheduleId { get; init; }
    /// <summary>Wer das Deployment startet, siehe <see cref="Deployment.StartedBy"/>.</summary>
    public string? StartedBy { get; init; }
}

public sealed class DeploymentService(IDbContextFactory<InventoryDbContext> dbFactory, PackageService packages, RemoteJobService jobs, InventoryStore inventory, IHostProbe probe, IStringLocalizer<SharedResource>? localizer = null, MaintenanceService? maintenance = null, WakeService? wake = null)
{    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;
    private readonly MaintenanceService _maintenance = maintenance ?? new MaintenanceService(dbFactory, new CollectionService(dbFactory), new SettingsService(dbFactory));


    /// <summary>Längste Wartezeit zwischen Pilotgruppe und den übrigen Rechnern: 30 Tage.</summary>
    public const int MaxPilotHoldHours = 720;
    private readonly CollectionService _collections = new(dbFactory);

    /// <summary>So lange werden Offline-Rechner nachgeholt, bevor das Ziel als fehlgeschlagen gilt.</summary>
    public static readonly TimeSpan RetryWindow = TimeSpan.FromDays(3);
    /// <summary>Frist für Ziele, die auf ihr Wartungsfenster warten: auch ein Fenster, das nur einmal je Woche öffnet, muss hineinpassen.</summary>
    public static readonly TimeSpan WindowWait = TimeSpan.FromDays(8);
    /// <summary>Ein wartender Rechner wird höchstens so oft erneut geweckt: wer ihn bewusst ausschaltet, soll ihn nicht alle fünf Minuten wieder laufen sehen.</summary>
    public static readonly TimeSpan WakeAgain = TimeSpan.FromHours(1);
    private string WaitingText => L["Computer unreachable – will be retried as soon as it is online"];
    private string WokenText => L["Computer unreachable – wake-up sent, will be retried as soon as it is online"];
    /// <summary>Wann welcher Rechner zuletzt geweckt wurde; nur im Speicher, nach einem Neustart des Servers wird einmal mehr geweckt.</summary>
    private readonly ConcurrentDictionary<int, DateTime> _woken = new();
    private long _recheckTicks;

    /// <summary>
    /// true, sobald geweckte Rechner Zeit zum Hochfahren hatten: der Zeitplaner holt die wartenden Ziele dann sofort nach,
    /// statt bis zum nächsten regulären Durchlauf zu warten. Der Aufruf verbraucht die Vormerkung.
    /// </summary>
    public bool TakeWakeRecheck(DateTime utcNow)
    {
        var due = Interlocked.Read(ref _recheckTicks);
        return due != 0 && utcNow.Ticks >= due && Interlocked.CompareExchange(ref _recheckTicks, 0, due) == due;
    }

    /// <summary>Weckt den Rechner, wenn das Deployment es vorsieht und er nicht gerade erst geweckt wurde.</summary>
    private async Task<bool> WakeAsync(Deployment deployment, DeploymentTarget target, CancellationToken ct)
    {
        if (!deployment.WakeTargets || wake is null || target.ComputerId is not { } computerId)
            return false;
        var now = DateTime.UtcNow;
        // Erst vormerken, dann senden: zwei Deployments, die denselben Rechner gleichzeitig erreichen, wecken ihn so nur einmal.
        while (true)
        {
            if (_woken.TryGetValue(computerId, out var last))
            {
                if (now - last < WakeAgain)
                    return true;
                if (_woken.TryUpdate(computerId, now, last))
                    break;
            }
            else if (_woken.TryAdd(computerId, now))
                break;
        }
        var sent = false;
        try
        {
            sent = (await wake.WakeAsync(computerId, ct))?.Sent == true;
        }
        finally
        {
            // Nichts gesendet (keine MAC-Adresse, kein Weg ins Netz, Abbruch): der nächste Durchlauf darf es wieder versuchen.
            if (!sent)
                _woken.TryRemove(new KeyValuePair<int, DateTime>(computerId, now));
        }
        if (!sent)
            return false;
        // Mehrere Rechner desselben Durchlaufs teilen sich die früheste Nachprüfung.
        var due = (now + WakeService.BootWait).Ticks;
        long current;
        do
        {
            current = Interlocked.Read(ref _recheckTicks);
        } while ((current == 0 || due < current) && Interlocked.CompareExchange(ref _recheckTicks, due, current) != current);
        return true;
    }

    // Über alle Deployments hinweg begrenzt, damit mehrere gleichzeitige Deployments Server und Netz nicht überlasten.
    private readonly ParallelGate _slots = new(SettingsService.DefaultMaxParallelTargets);
    private readonly SettingsService _settings = new(dbFactory);
    /// <summary>Deployments, deren Fehlergrenze erreicht ist, mit dem Grund; ihre noch wartenden Ziele starten nicht mehr.</summary>
    private readonly ConcurrentDictionary<int, string> _stopped = new();
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _running = new();
    /// <summary>Die Ziele jedes Laufs, nach dessen Abbruch-Token.</summary>
    private readonly ConcurrentDictionary<CancellationToken, int[]> _runTargets = new();
    /// <summary>Hart beendete Läufe: kehren sie doch noch zurück, schreiben sie nichts mehr – ihr Stand ist schon gespeichert.</summary>
    private readonly ConcurrentDictionary<CancellationToken, byte> _abandoned = new();
    /// <summary>Die festgehaltenen Pakete jedes Laufs: ein hart beendeter Lauf gibt sie sofort frei, nicht erst, wenn er zurückkehrt.</summary>
    private readonly ConcurrentDictionary<CancellationToken, PackageService.PackagePin> _runPins = new();
    private readonly ConcurrentDictionary<int, LiveTarget> _live = new();

    /// <summary>Wird aus Hintergrund-Threads ausgelöst, sobald sich an einem Deployment etwas ändert.</summary>
    public event Action<int>? Changed;

    public sealed class LiveTarget
    {
        private readonly StringBuilder _output = new();
        public string? CurrentStep { get; internal set; }

        public string Output
        {
            get { lock (_output) return _output.ToString(); }
        }

        internal void Append(string? line)
        {
            lock (_output)
                _output.AppendLine(line);
        }
    }

    /// <summary>Ausgabe eines gerade laufenden Ziels; null, wenn es nicht (mehr) läuft.</summary>
    public LiveTarget? GetLive(int targetId) => _live.GetValueOrDefault(targetId);

    public bool IsRunning(int deploymentId) => _running.ContainsKey(deploymentId);

    /// <summary>true, solange irgendein Deployment Ziele ausführt.</summary>
    public bool AnyRunning => !_running.IsEmpty;

    public async Task<List<Deployment>> ListAsync(int take = 100, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Deployments.AsNoTracking().Include(d => d.Targets).OrderByDescending(d => d.Id).Take(take).ToListAsync(ct);
    }

    public async Task<Deployment?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Deployments.AsNoTracking().Include(d => d.Targets.OrderBy(t => t.ComputerName)).FirstOrDefaultAsync(d => d.Id == id, ct);
    }

    /// <summary>Legt das Deployment an und startet es im Hintergrund.</summary>
    /// <exception cref="InvalidOperationException">Das Paket lässt sich nicht ausführen (z. B. keine Schritte).</exception>
    /// <param name="respectWindow">Rechner außerhalb ihres Wartungsfensters warten, bis es beginnt (höchstens <see cref="WindowWait"/>).</param>
    public Task<Deployment> StartAsync(int packageId, IEnumerable<int> computerIds, bool scanAfter, bool retryOffline = false, CancellationToken ct = default, bool respectWindow = false) =>
        StartAsync(packageId, computerIds, new DeploymentOptions(scanAfter, retryOffline, respectWindow), ct);

    /// <summary>Legt das Deployment an und startet es im Hintergrund.</summary>
    /// <exception cref="InvalidOperationException">Das Paket lässt sich nicht ausführen (z. B. keine Schritte).</exception>
    public async Task<Deployment> StartAsync(int packageId, IEnumerable<int> computerIds, DeploymentOptions options, CancellationToken ct = default)
    {
        // Wecken ohne Warten wäre sinnlos: der Rechner braucht Minuten, bis er antwortet.
        var (scanAfter, retryOffline, respectWindow) = (options.ScanAfter, options.RetryOffline || options.Wake, options.RespectWindow);
        // Vor und nach dem Zusammenstellen prüfen: wer ein Paket ändert, zieht zuerst die Freigabe zurück und ändert dann den Inhalt.
        if (options.RequireApproved)
            await DemandApprovedAsync(packageId, [packageId], ct);
        // Startzeit vor dem Zusammenstellen: ein Ersatz danach gilt für Fortsetzungen als nach dem Start (ContinueAsync).
        var startedUtc = DateTime.UtcNow;
        var built = await BuildAsync(packageId, scanAfter, ct);
        if (options.RequireApproved)
            await DemandApprovedAsync(packageId, built.PackageIds, ct);

        var ids = computerIds.Distinct().ToList();
        HashSet<int> pilot = [];
        if (options.PilotCollectionId is { } pilotId)
        {
            // Eine gelöschte Pilot-Sammlung darf nicht dazu führen, dass stillschweigend alle Rechner zugleich starten.
            await using var check = await dbFactory.CreateDbContextAsync(ct);
            if (!await check.Collections.AnyAsync(c => c.Id == pilotId, ct))
                throw new InvalidOperationException(L["The collection for the pilot group no longer exists."]);
            pilot = [.. (await _collections.GetMemberIdsAsync(pilotId, ct)).Where(ids.Contains)];
            // Niemand oder alle in der Pilotgruppe: es gibt nichts zu stufen.
            if (pilot.Count == ids.Count)
                pilot = [];
        }
        Deployment deployment;
        PackageService.PackagePin pin;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var package = await db.Packages.AsNoTracking().FirstAsync(p => p.Id == packageId, ct);
            var computers = await db.Computers.AsNoTracking().Where(c => ids.Contains(c.Id)).OrderBy(c => c.Name).ToListAsync(ct);
            if (computers.Count == 0)
                throw new InvalidOperationException(L["No target computers selected."]);
            deployment = new Deployment
            {
                CreatedUtc = startedUtc,
                PackageId = packageId, PackageName = package.Name, PackageVersion = package.Version, ScanAfter = scanAfter,
                RetryUntilUtc = respectWindow ? DateTime.UtcNow + WindowWait : retryOffline ? DateTime.UtcNow + RetryWindow : null,
                RetryOffline = retryOffline, RespectMaintenanceWindow = respectWindow, WakeTargets = options.Wake, RequireApproved = options.RequireApproved,
                MaxFailures = options.MaxFailures is > 0 ? options.MaxFailures : null,
                MaxFailurePercent = options.MaxFailurePercent is > 0 ? Math.Min(options.MaxFailurePercent.Value, 100) : null,
                MaxParallel = options.MaxParallel is > 0 ? options.MaxParallel : null,
                ScheduleId = options.ScheduleId, StartedBy = options.StartedBy,
                PilotCollectionId = pilot.Count > 0 ? options.PilotCollectionId : null,
                PilotHoldHours = Math.Clamp(options.PilotHoldHours, 0, MaxPilotHoldHours),
                PilotMaxFailurePercent = Math.Clamp(options.PilotMaxFailurePercent, 0, 100),
                // Pakete gibt es für Macs noch nicht: ihr Ziel scheitert gleich, ohne dass ein Job hinausgeht.
                Targets = computers.Select(c => c.IsMac
                    ? new DeploymentTarget { ComputerId = c.Id, ComputerName = c.Name, Status = TargetStatus.Failed, Error = L["Not available for macOS yet: on a Mac the agent collects the inventory and can be removed, nothing else."], FinishedUtc = DateTime.UtcNow }
                    : pilot.Count == 0 || pilot.Contains(c.Id)
                    ? new DeploymentTarget { ComputerId = c.Id, ComputerName = c.Name, Status = TargetStatus.Queued, Pilot = pilot.Count > 0 }
                    : new DeploymentTarget { ComputerId = c.Id, ComputerName = c.Name, Status = TargetStatus.WaitingPilot }).ToList(),
            };
            // Unter derselben Sperre, unter der ein Import seine Dateiänderung anmeldet: entweder sieht er danach die wartenden
            // Ziele und ersetzt nicht, oder dieser Start sieht die laufende Änderung bzw. den Ersatz seit dem Zusammenstellen.
            pin = await packages.PinAsync(built.PackageIds, startedUtc, async () =>
            {
                db.Deployments.Add(deployment);
                await db.SaveChangesAsync(ct);
            }, ct, requireApproved: options.RequireApproved);
        }

        Launch(deployment, [.. deployment.Targets.Where(t => t.Status == TargetStatus.Queued)], built, pin, checkOnline: retryOffline);
        return deployment;
    }

    /// <summary>Das verteilte Paket und alle eingebetteten müssen freigegeben sein: ihr Inhalt läuft mit.</summary>
    private async Task DemandApprovedAsync(int packageId, IReadOnlyCollection<int> included, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pending = await db.Packages.AsNoTracking().Where(p => included.Contains(p.Id) && p.ApprovedUtc == null)
            .OrderBy(p => p.Id == packageId ? 0 : 1).Select(p => p.Name).FirstOrDefaultAsync(ct);
        if (pending is not null)
            throw new InvalidOperationException(L["The package \"{0}\" is not approved for deployment.", pending]);
    }

    private async Task<BuiltJob> BuildAsync(int packageId, bool scanAfter, CancellationToken ct)
    {
        var built = await packages.BuildJobAsync(packageId, ct);
        if (scanAfter)
            built.Manifest.Steps.Add(new JobStep { Name = "Inventar-Scan", Type = StepType.InventoryScan, TimeoutSeconds = 300 });
        return built;
    }

    /// <summary>
    /// Baut den Job für eine Fortsetzung (Wiederholen, Pilot-Freigabe, nach Neustart oder Aufschub) neu aus dem aktuellen
    /// Paket. Wurde das Paket oder ein eingebettetes seit dem Start durch einen Import ersetzt und nicht wieder freigegeben,
    /// läuft dieser ungeprüfte Stand nicht. Maßgeblich ist <see cref="Package.ReplacedUtc"/>, nicht die allgemeine Änderungszeit:
    /// Beschreibung oder Hinweis zu ändern hält ein bewusst ungeprüft gestartetes Deployment nicht an. Ein mit Freigabe
    /// gestartetes verlangt sie für jedes Paket des neu gebauten Jobs, auch für ein seither neu eingebettetes.
    /// </summary>
    /// <exception cref="PackageBusyException">Ein Paket wird gerade geändert oder wurde seit dem Bauen ersetzt: im nächsten Takt erneut.</exception>
    private async Task<(BuiltJob Built, PackageService.PackagePin Pin)> ContinueAsync(Deployment deployment, CancellationToken ct)
    {
        var packageId = deployment.PackageId ?? throw new InvalidOperationException(L["The package was deleted"]);
        var builtUtc = DateTime.UtcNow;
        var built = await BuildAsync(packageId, deployment.ScanAfter, ct);
        // Eine laufende Änderung (z. B. ein Bibliotheks-Update) hebt die Freigabe nur vorübergehend auf: warten, nicht scheitern.
        await packages.ThrowIfFilesChangingAsync(built.PackageIds, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var changed = await db.Packages.AsNoTracking()
            .Where(p => built.PackageIds.Contains(p.Id) && p.ApprovedUtc == null && (deployment.RequireApproved || p.ReplacedUtc > deployment.CreatedUtc))
            .OrderBy(p => p.Id == packageId ? 0 : 1).Select(p => new { p.Name, Replaced = p.ReplacedUtc > deployment.CreatedUtc }).FirstOrDefaultAsync(ct);
        if (changed is not null)
            throw new InvalidOperationException(changed.Replaced
                ? L["The package \"{0}\" was changed after the deployment started and is not approved again.", changed.Name]
                : L["The package \"{0}\" is not approved; this deployment only delivers approved packages.", changed.Name]);
        // Festhalten bis zum Ende des Laufs; ein Ersatz seit dem Bauen lässt es scheitern, dann baut der nächste Takt neu.
        return (built, await packages.PinAsync(built.PackageIds, builtUtc, ct: ct, requireApproved: deployment.RequireApproved));
    }

    /// <param name="pin">Hält die Pakete des Jobs fest, bis der Lauf endet (siehe <see cref="PackageService.PinAsync"/>).</param>
    private void Launch(Deployment deployment, IReadOnlyList<DeploymentTarget> targets, BuiltJob built, PackageService.PackagePin pin, bool checkOnline)
    {
        var cts = new CancellationTokenSource();
        _runTargets[cts.Token] = [.. targets.Select(t => t.Id)];
        _runPins[cts.Token] = pin;
        _running[deployment.Id] = cts;
        _ = Task.Run(() => RunAsync(deployment, targets, built, pin, checkOnline, cts));
    }

    /// <summary>
    /// So lange darf ein abgebrochenes Deployment noch selbst zu Ende kommen, bevor es hart beendet wird. Ein Agent erfährt vom
    /// Abbruch erst mit seinem nächsten Lebenszeichen (bis zu 15 Sekunden in einem stillen Schritt), bricht dann ab und meldet,
    /// wie weit er kam; dafür reicht die Zeit. Antwortet alles früher, endet das Warten früher.
    /// </summary>
    public TimeSpan CancelGrace { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Bricht laufende Ziele ab; wartende (auch auf Offline-Rechner) werden nicht mehr gestartet. Kommt ein laufendes Ziel
    /// nicht innerhalb von <see cref="CancelGrace"/> zum Ende – etwa weil sein Rechner mitten im Job neu gestartet ist und
    /// nicht mehr antwortet –, wird es hart beendet: als abgebrochen gespeichert und nicht mehr abgewartet. Sonst hielte es
    /// das Deployment und damit auch ein Update des Servers für immer fest.
    /// </summary>
    public async Task CancelAsync(int deploymentId)
    {
        if (_running.TryGetValue(deploymentId, out var cts))
        {
            cts.Cancel();
            var until = DateTime.UtcNow + CancelGrace;
            while (_running.TryGetValue(deploymentId, out var current) && current == cts && DateTime.UtcNow < until)
                await Task.Delay(TimeSpan.FromMilliseconds(200));
            // Der Eintrag bleibt stehen, bis der Stand gespeichert ist: solange startet kein neuer Lauf für dieses Deployment.
            if (_running.TryGetValue(deploymentId, out var still) && still == cts && _runTargets.TryGetValue(cts.Token, out var targetIds))
            {
                _abandoned[cts.Token] = 0;
                await AbandonAsync(deploymentId, targetIds);
                // Ein Transport, der den Abbruch nicht beachtet, hielte die Pakete sonst für immer fest. Danach startet kein Job mehr:
                // SMB prüft den Token vor jeder Datei und vor dem Start, WinRM beendet beim Abbruch seine PowerShell samt Kopieren.
                // Eine Kopie, die gerade läuft, hält ihre Quelle ohne Schreib-/Löschfreigabe offen: ein Ändern scheitert, statt zu mischen.
                if (_runPins.TryRemove(cts.Token, out var pin))
                    await pin.DisposeAsync();
                _running.TryRemove(new KeyValuePair<int, CancellationTokenSource>(deploymentId, cts));
            }
        }
        await UpdateAsync(db => db.DeploymentTargets.Where(t => t.DeploymentId == deploymentId
                && (t.Status == TargetStatus.WaitingOffline || t.Status == TargetStatus.WaitingReboot || t.Status == TargetStatus.WaitingWindow || t.Status == TargetStatus.WaitingPilot || t.Status == TargetStatus.WaitingUser))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Cancelled).SetProperty(t => t.Error, "Abgebrochen")
                .SetProperty(t => t.FinishedUtc, DateTime.UtcNow)));
        Changed?.Invoke(deploymentId);
    }

    private async Task AbandonAsync(int deploymentId, int[] targetIds)
    {
        var abandoned = L["Cancelled without an answer from the computer; the job may still be running there"].Value;
        var now = DateTime.UtcNow;
        await UpdateAsync(async db =>
        {
            await db.DeploymentTargets.Where(t => targetIds.Contains(t.Id) && (t.Status == TargetStatus.Running || t.Status == TargetStatus.Queued))
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Cancelled).SetProperty(t => t.Error, abandoned)
                    .SetProperty(t => t.FinishedUtc, now));
            await db.Deployments.Where(d => d.Id == deploymentId && d.FinishedUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.FinishedUtc, now));
        });
    }

    /// <summary>
    /// Holt wartende Ziele nach: Offline-Rechner, die jetzt erreichbar sind, und Rechner, deren Wartungsfenster jetzt offen ist.
    /// Ist die Frist abgelaufen, gilt das Ziel als fehlgeschlagen. Wird regelmäßig vom Zeitplaner aufgerufen.
    /// </summary>
    public async Task<int> RetryWaitingAsync(CancellationToken ct = default)
    {
        List<Deployment> waiting;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            waiting = await db.Deployments.AsNoTracking()
                .Include(d => d.Targets.Where(t => t.Status == TargetStatus.WaitingOffline || t.Status == TargetStatus.WaitingWindow))
                .Where(d => d.Targets.Any(t => t.Status == TargetStatus.WaitingOffline || t.Status == TargetStatus.WaitingWindow))
                .ToListAsync(ct);
        }

        var started = 0;
        foreach (var deployment in waiting.Where(d => !_running.ContainsKey(d.Id)))
        {
            var expired = deployment.RetryUntilUtc is null || deployment.RetryUntilUtc < DateTime.UtcNow;
            var ready = new List<DeploymentTarget>();
            if (!expired)
            {
                var closed = deployment.RespectMaintenanceWindow
                    ? await _maintenance.ClosedAsync([.. deployment.Targets.Where(t => t.ComputerId is not null).Select(t => t.ComputerId!.Value)], ct)
                    : [];
                foreach (var target in deployment.Targets)
                {
                    if (target.ComputerId is { } id && closed.ContainsKey(id))
                        continue;
                    // Wer auf sein Fenster gewartet hat, wird beim Start ohnehin auf Erreichbarkeit geprüft.
                    if (target.Status == TargetStatus.WaitingWindow || await IsReachableAsync(target, ct))
                        ready.Add(target);
                    else if (await WakeAsync(deployment, target, ct) && target.Error != WokenText)
                    {
                        var woken = WokenText;
                        await UpdateAsync(db => db.DeploymentTargets.Where(t => t.Id == target.Id && t.Status == TargetStatus.WaitingOffline)
                            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Error, woken)));
                    }
                }
            }

            BuiltJob? built = null;
            PackageService.PackagePin? pin = null;
            string? failure = null;
            if (ready.Count > 0)
            {
                try
                {
                    (built, pin) = await ContinueAsync(deployment, ct);
                }
                catch (PackageBusyException)
                {
                    continue;
                }
                catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
                {
                    failure = ex.Message;
                }
            }
            // Nicht gestartet (z. B. Frist abgelaufen): freigeben; gestartet übernimmt der Lauf das Festhalten.
            await using var held = pin;

            if (expired || failure is not null)
            {
                var offline = failure ?? L["Computer was unreachable until the deadline expired"].Value;
                var window = failure ?? L["The maintenance window did not open before the deadline expired"].Value;
                await UpdateAsync(async db =>
                {
                    await db.DeploymentTargets.Where(t => t.DeploymentId == deployment.Id && t.Status == TargetStatus.WaitingOffline)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed).SetProperty(t => t.Error, offline).SetProperty(t => t.FinishedUtc, DateTime.UtcNow));
                    await db.DeploymentTargets.Where(t => t.DeploymentId == deployment.Id && t.Status == TargetStatus.WaitingWindow)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed).SetProperty(t => t.Error, window).SetProperty(t => t.FinishedUtc, DateTime.UtcNow));
                });
                await CheckFailureLimitAsync(deployment);
                Changed?.Invoke(deployment.Id);
            }
            else if (built is not null)
            {
                Launch(deployment, ready, built, held!.Take(), checkOnline: deployment.RetryOffline);
                started += ready.Count;
            }
        }
        return started;
    }

    /// <summary>Stand der Pilotgruppe eines gestuften Rollouts.</summary>
    /// <param name="ReleaseUtc">Wann die übrigen Rechner frühestens folgen; null, solange die Pilotgruppe noch läuft oder wartet.</param>
    public sealed record PilotState(int Total, int Failed, int Pending, DateTime? ReleaseUtc, int MaxFailurePercent)
    {
        public bool WithinLimit => Failed * 100 <= MaxFailurePercent * Total;
    }

    /// <summary>Stand der Pilotgruppe; null, wenn das Deployment nicht (mehr) auf sie wartet.</summary>
    public static PilotState? Pilot(Deployment deployment)
    {
        if (deployment.PilotCollectionId is null || deployment.PilotReleasedUtc is not null || !deployment.Targets.Any(t => t.Status == TargetStatus.WaitingPilot))
            return null;
        var pilot = deployment.Targets.Where(t => t.Pilot).ToList();
        var pending = pilot.Count(t => t.Status is TargetStatus.Queued or TargetStatus.Running || t.Status.IsWaiting());
        DateTime? release = pending == 0 && pilot.Count > 0
            ? pilot.Max(t => t.FinishedUtc ?? deployment.CreatedUtc).AddHours(deployment.PilotHoldHours)
            : null;
        return new PilotState(pilot.Count, pilot.Count(t => t.Status == TargetStatus.Failed), pending, release, deployment.PilotMaxFailurePercent);
    }

    /// <summary>
    /// Gestufter Rollout: ist die Pilotgruppe fertig und die Wartezeit um, starten die übrigen Rechner – oder das Deployment
    /// hält an, wenn zu viele der Pilotgruppe fehlgeschlagen sind. Wird vom Zeitplaner in jedem Takt aufgerufen.
    /// </summary>
    /// <returns>Anzahl der gestarteten Ziele.</returns>
    public async Task<int> ReleasePilotsAsync(CancellationToken ct = default)
    {
        List<int> waiting;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            waiting = await db.Deployments.AsNoTracking().Where(d => d.PilotReleasedUtc == null && d.Targets.Any(t => t.Status == TargetStatus.WaitingPilot))
                .Select(d => d.Id).ToListAsync(ct);
        var started = 0;
        foreach (var id in waiting)
            started += await ReleasePilotAsync(id, force: false, ct);
        return started;
    }

    /// <summary>Gibt die übrigen Rechner eines gestuften Rollouts frei.</summary>
    /// <param name="force">
    /// true = sofort und ohne Blick auf Wartezeit und Fehlerquote (Entscheidung eines Menschen); auf Rechner der Pilotgruppe,
    /// die noch offline sind, wird dann nicht gewartet. Solange Rechner des Deployments gerade laufen, geschieht nichts.
    /// </param>
    /// <returns>Anzahl der gestarteten Ziele; 0, wenn es (noch) nichts freizugeben gab.</returns>
    public async Task<int> ReleasePilotAsync(int deploymentId, bool force, CancellationToken ct = default)
    {
        // Freigabe und Start gehören zusammen: der Takt und "Jetzt freigeben" dürfen dieselben Rechner nicht zweimal starten.
        await _pilotLock.WaitAsync(ct);
        try
        {
            if (await GetAsync(deploymentId, ct) is not { } deployment || Pilot(deployment) is not { } state)
                return 0;
            // Ein laufendes Deployment hält genau eine Abbruchquelle; die zweite Stufe startet erst, wenn die erste abgelaufen ist.
            if (_running.ContainsKey(deploymentId))
                return 0;
            if (!force && state.Pending > 0)
                return 0;
            // Zu viele Fehler halten sofort an; nur die Freigabe wartet die Frist ab.
            var failed = !force && !state.WithinLimit;
            if (!force && !failed && (state.ReleaseUtc is not { } release || release > DateTime.UtcNow))
                return 0;

            string? stop = null;
            BuiltJob? built = null;
            PackageService.PackagePin? pin = null;
            if (failed)
                stop = L["Stopped after the pilot group: {0} of {1} computers failed", state.Failed, state.Total];
            else
            {
                try
                {
                    (built, pin) = await ContinueAsync(deployment, ct);
                }
                catch (PackageBusyException)
                {
                    // Eine Datei wird gerade geändert: der nächste Takt (oder Klick) versucht es erneut.
                    return 0;
                }
                catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
                {
                    stop = ex.Message;
                }
            }
            await using var held = pin;

            var now = DateTime.UtcNow;
            if (stop is not null)
            {
                _stopped.TryAdd(deploymentId, stop);
                await UpdateAsync(async db =>
                {
                    await db.DeploymentTargets.Where(t => t.DeploymentId == deploymentId && t.Status == TargetStatus.WaitingPilot)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Cancelled).SetProperty(t => t.Error, stop).SetProperty(t => t.FinishedUtc, now));
                    // Das neue Ende meldet den Halt auch den Alarmregeln für fehlgeschlagene Deployments.
                    await db.Deployments.Where(d => d.Id == deploymentId)
                        .ExecuteUpdateAsync(s => s.SetProperty(d => d.StopReason, stop).SetProperty(d => d.FinishedUtc, now));
                });
                Changed?.Invoke(deploymentId);
                return 0;
            }

            var rest = deployment.Targets.Where(t => t.Status == TargetStatus.WaitingPilot).ToList();
            var restIds = rest.Select(t => t.Id).ToList();
            // Die Fristen für Offline-Rechner und Wartungsfenster beginnen für die zweite Stufe neu.
            DateTime? retryUntil = deployment.RespectMaintenanceWindow ? now + WindowWait : deployment.RetryOffline ? now + RetryWindow : null;
            await UpdateAsync(async db =>
            {
                await db.DeploymentTargets.Where(t => restIds.Contains(t.Id) && t.Status == TargetStatus.WaitingPilot)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Queued).SetProperty(t => t.Error, (string?)null));
                await db.Deployments.Where(d => d.Id == deploymentId)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.PilotReleasedUtc, now).SetProperty(d => d.RetryUntilUtc, retryUntil).SetProperty(d => d.FinishedUtc, (DateTime?)null));
            });
            // Nur starten, was diese Freigabe wirklich umgestellt hat: ein gleichzeitiges "Abbrechen" kann Ziele schon verworfen haben.
            await using (var db = await dbFactory.CreateDbContextAsync(ct))
            {
                var queued = (await db.DeploymentTargets.AsNoTracking().Where(t => restIds.Contains(t.Id) && t.Status == TargetStatus.Queued).Select(t => t.Id).ToListAsync(ct)).ToHashSet();
                rest = [.. rest.Where(t => queued.Contains(t.Id))];
            }
            if (rest.Count == 0)
            {
                await UpdateAsync(db => db.Deployments.Where(d => d.Id == deploymentId).ExecuteUpdateAsync(s => s.SetProperty(d => d.FinishedUtc, now)));
                Changed?.Invoke(deploymentId);
                return 0;
            }
            foreach (var target in rest)
                (target.Status, target.Error) = (TargetStatus.Queued, null);
            (deployment.PilotReleasedUtc, deployment.RetryUntilUtc) = (now, retryUntil);
            Launch(deployment, rest, built!, held!.Take(), checkOnline: deployment.RetryOffline);
            Changed?.Invoke(deploymentId);
            return rest.Count;
        }
        finally
        {
            _pilotLock.Release();
        }
    }

    private readonly SemaphoreSlim _pilotLock = new(1, 1);

    /// <summary>So lange hält der Agent eine Fortsetzung und ihr Ergebnis vor (wie nicht zugestellte Ergebnisse).</summary>
    internal static readonly TimeSpan LocalResumeLimit = TimeSpan.FromDays(7);

    /// <summary>
    /// Setzt Ziele fort, deren Rechner nach einem Neustart-Schritt wieder erreichbar ist: der Folgejob enthält die restlichen
    /// Schritte und läuft nur, wenn der Rechner wirklich neu gestartet ist. Nach der eingestellten Wartefrist
    /// (<see cref="SettingKeys.RebootWaitMinutes"/>) gilt das Ziel als fehlgeschlagen.
    /// Wird vom Zeitplaner in jedem Takt aufgerufen.
    /// </summary>
    public async Task<int> ResumeRebootedAsync(CancellationToken ct = default)
    {
        List<Deployment> waiting;
        TimeSpan rebootWindow;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            waiting = await db.Deployments.AsNoTracking()
                .Include(d => d.Targets.Where(t => t.Status == TargetStatus.WaitingReboot))
                .Where(d => d.Targets.Any(t => t.Status == TargetStatus.WaitingReboot))
                .ToListAsync(ct);
            if (waiting.Count == 0)
                return 0;
            rebootWindow = TimeSpan.FromMinutes(await SettingsService.RebootWaitMinutesAsync(db, ct));
        }

        var started = 0;
        foreach (var deployment in waiting.Where(d => !_running.ContainsKey(d.Id)))
        {
            var ready = new List<DeploymentTarget>();
            foreach (var target in deployment.Targets)
            {
                if (target.ResumesLocally)
                {
                    // Der Agent setzt selbst fort und liefert nach; aufgegeben wird erst, wenn er sein Ergebnis auch nicht mehr hätte.
                    if (target.RebootUtc is { } since && DateTime.UtcNow - since > LocalResumeLimit)
                    {
                        var silent = L["The agent did not report back within {0} days after the restart", (int)LocalResumeLimit.TotalDays].Value;
                        await UpdateAsync(db => db.DeploymentTargets.Where(t => t.Id == target.Id && t.Status == TargetStatus.WaitingReboot && t.ResumesLocally)
                            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed).SetProperty(t => t.Error, silent)
                                .SetProperty(t => t.ResumesLocally, false).SetProperty(t => t.FinishedUtc, DateTime.UtcNow)));
                        await CheckFailureLimitAsync(deployment);
                        Changed?.Invoke(deployment.Id);
                    }
                    continue;
                }
                if (target.RebootUtc is { } rebooted && DateTime.UtcNow - rebooted > rebootWindow)
                {
                    var timeout = L["The computer did not come back within {0} minutes after the restart", (int)rebootWindow.TotalMinutes].Value;
                    await UpdateAsync(db => db.DeploymentTargets.Where(t => t.Id == target.Id)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed).SetProperty(t => t.Error, timeout)
                            .SetProperty(t => t.FinishedUtc, DateTime.UtcNow)));
                    await CheckFailureLimitAsync(deployment);
                    Changed?.Invoke(deployment.Id);
                }
                else if (await IsReachableAsync(target, ct))
                {
                    ready.Add(target);
                }
            }
            if (ready.Count == 0)
                continue;

            BuiltJob built;
            PackageService.PackagePin pin;
            try
            {
                (built, pin) = await ContinueAsync(deployment, ct);
            }
            catch (PackageBusyException)
            {
                continue;
            }
            catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
            {
                var failure = ex.Message;
                // Nur die Ziele, für die der Server fortsetzen würde: Agenten, die selbst fortsetzen, liefern ihr Ergebnis noch nach.
                var readyIds = ready.Select(t => t.Id).ToList();
                await UpdateAsync(db => db.DeploymentTargets.Where(t => readyIds.Contains(t.Id) && t.Status == TargetStatus.WaitingReboot && !t.ResumesLocally)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed).SetProperty(t => t.Error, failure)
                        .SetProperty(t => t.FinishedUtc, DateTime.UtcNow)));
                await CheckFailureLimitAsync(deployment);
                Changed?.Invoke(deployment.Id);
                continue;
            }
            await using var held = pin;
            // Die gemerkte Schrittnummer gehört zu dem Stand, der an das Ziel ging (sein letzter Start). Wurde ein enthaltenes
            // Paket danach ersetzt, auch wieder freigegeben, passt sie nicht mehr zur neuen Schrittliste.
            DateTime? replacedUtc;
            await using (var db = await dbFactory.CreateDbContextAsync(ct))
                replacedUtc = await db.Packages.AsNoTracking().Where(p => built.PackageIds.Contains(p.Id)).MaxAsync(p => p.ReplacedUtc, ct);
            var stale = ready.Where(t => replacedUtc > (t.StartedUtc ?? deployment.CreatedUtc)).ToList();
            if (stale.Count > 0)
            {
                var staleIds = stale.Select(t => t.Id).ToList();
                var failure = L["A package was replaced after this computer's job started; after the restart it cannot continue with other steps."].Value;
                await UpdateAsync(db => db.DeploymentTargets.Where(t => staleIds.Contains(t.Id) && t.Status == TargetStatus.WaitingReboot && !t.ResumesLocally)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed).SetProperty(t => t.Error, failure)
                        .SetProperty(t => t.FinishedUtc, DateTime.UtcNow)));
                await CheckFailureLimitAsync(deployment);
                Changed?.Invoke(deployment.Id);
                ready = [.. ready.Except(stale)];
                if (ready.Count == 0)
                    continue;
            }
            Launch(deployment, ready, built, held.Take(), checkOnline: false);
            started += ready.Count;
        }
        return started;
    }

    /// <summary>
    /// Entfernt Deployments, die älter als die Frist und abgeschlossen sind, samt ihren Zielen und deren Ausgaben.
    /// Bleiben dürfen: was noch läuft oder wartet, und die Deployments bestehender Pflicht-Zeitpläne – an ihnen erkennt
    /// der Zeitplan, auf welchen Rechnern das Paket schon ist; ohne sie würde er es überall neu verteilen.
    /// </summary>
    /// <param name="days">0 = nichts entfernen.</param>
    public async Task<int> CleanupAsync(int days, CancellationToken ct = default)
    {
        if (days <= 0)
            return 0;
        var limit = DateTime.UtcNow.AddDays(-days);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var required = await db.Schedules.Where(s => s.Trigger == ScheduleTrigger.OnMembership).Select(s => (int?)s.Id).ToListAsync(ct);
        var old = await db.Deployments.Where(d => d.CreatedUtc < limit && d.FinishedUtc != null && d.FinishedUtc < limit
                && !required.Contains(d.ScheduleId)
                && !d.Targets.Any(t => t.FinishedUtc == null))
            .Select(d => d.Id).ToListAsync(ct);
        old.RemoveAll(_running.ContainsKey);
        if (old.Count == 0)
            return 0;
        // Die Ziele hängen per Fremdschlüssel am Deployment und gehen mit.
        return await db.Deployments.Where(d => old.Contains(d.Id)).ExecuteDeleteAsync(ct);
    }

    /// <summary>Nach einem Neustart des Servers: Ziele, die noch als wartend oder laufend gespeichert sind, wurden nie beendet.</summary>
    public async Task MarkInterruptedAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = DateTime.UtcNow;
        var serverStopped = L["The server was stopped during execution"].Value;
        // Ein laufender Job kann auf dem Rechner weitergelaufen sein: sein Agent darf das Ergebnis nachliefern.
        await db.DeploymentTargets.Where(t => t.Status == TargetStatus.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed)
                .SetProperty(t => t.Error, serverStopped)
                .SetProperty(t => t.Interrupted, true)
                .SetProperty(t => t.FinishedUtc, now), ct);
        await db.DeploymentTargets.Where(t => t.Status == TargetStatus.Queued)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed)
                .SetProperty(t => t.Error, serverStopped)
                .SetProperty(t => t.FinishedUtc, now), ct);
        await db.Deployments.Where(d => d.FinishedUtc == null).ExecuteUpdateAsync(s => s.SetProperty(d => d.FinishedUtc, now), ct);
    }

    private async Task RunAsync(Deployment deployment, IReadOnlyList<DeploymentTarget> targets, BuiltJob built, PackageService.PackagePin pin, bool checkOnline, CancellationTokenSource cts)
    {
        SemaphoreSlim? own = null;
        try
        {
            // Einmal für alle Ziele: die Mitgliedschaft in dynamischen Sammlungen auszuwerten ist zu teuer für jeden Rechner einzeln.
            // Eine Fortsetzung nach einem Neustart wartet nicht: ein halb installiertes Paket wäre schlimmer als ein überzogenes Fenster.
            var closed = deployment.RespectMaintenanceWindow
                ? await _maintenance.ClosedAsync([.. targets.Where(t => t.ComputerId is not null && t.Status != TargetStatus.WaitingReboot).Select(t => t.ComputerId!.Value)])
                : [];
            _slots.Limit = await _settings.GetMaxParallelTargetsAsync();
            // Eigene Grenze des Deployments: die ersten Rechner wirken so als Pilotgruppe, bevor die übrigen folgen.
            own = deployment.MaxParallel is > 0 ? new SemaphoreSlim(deployment.MaxParallel.Value) : null;
            await Task.WhenAll(targets.Select(target => RunTargetAsync(deployment, target, built, checkOnline, closed, own, cts.Token)));
        }
        finally
        {
            // Zuerst: wer auf das Ende des Laufs wartet (Deployment fertig), darf die Pakete danach ersetzen.
            _runPins.TryRemove(cts.Token, out _);
            await pin.DisposeAsync();
            var abandoned = _abandoned.TryRemove(cts.Token, out _);
            _runTargets.TryRemove(cts.Token, out _);
            // Ein hart beendeter Lauf ist schon abgeschlossen; das Deployment kann inzwischen einen neuen Lauf haben.
            if (!abandoned)
                await UpdateAsync(db => db.Deployments.Where(d => d.Id == deployment.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.FinishedUtc, DateTime.UtcNow)));
            _running.TryRemove(new KeyValuePair<int, CancellationTokenSource>(deployment.Id, cts));
            cts.Dispose();
            own?.Dispose();
            Changed?.Invoke(deployment.Id);
        }
    }

    /// <summary>
    /// Nach einem fehlgeschlagenen Ziel: ist die Fehlergrenze des Deployments erreicht, starten die noch wartenden Ziele nicht mehr.
    /// Laufende Ziele werden nicht abgebrochen – ein mitten in der Installation beendetes Setup wäre der größere Schaden.
    /// </summary>
    private async Task CheckFailureLimitAsync(Deployment deployment)
    {
        // Auch Ziele, die an einer Frist scheitern (Rechner blieb offline, Fenster öffnete nicht, Neustart kam nicht zurück), zählen mit.
        if ((deployment.MaxFailures ?? deployment.MaxFailurePercent) is null || deployment.StopReason is not null || _stopped.ContainsKey(deployment.Id))
            return;
        await using var db = await dbFactory.CreateDbContextAsync();
        var failed = await db.DeploymentTargets.CountAsync(t => t.DeploymentId == deployment.Id && t.Status == TargetStatus.Failed);
        var finished = failed + await db.DeploymentTargets.CountAsync(t => t.DeploymentId == deployment.Id
            && (t.Status == TargetStatus.Succeeded || t.Status == TargetStatus.AlreadyInstalled));
        if (!DeploymentLimits.Reached(deployment.MaxFailures, deployment.MaxFailurePercent, failed, finished))
            return;

        var reason = L["Stopped: {0} of {1} finished computers failed", failed, finished].Value;
        if (!_stopped.TryAdd(deployment.Id, reason))
            return;
        await db.Deployments.Where(d => d.Id == deployment.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.StopReason, reason));
        // Wer noch auf seinen Rechner oder sein Fenster wartet, würde sonst später doch noch starten.
        await db.DeploymentTargets.Where(t => t.DeploymentId == deployment.Id && (t.Status == TargetStatus.WaitingOffline || t.Status == TargetStatus.WaitingWindow || t.Status == TargetStatus.WaitingPilot || t.Status == TargetStatus.WaitingUser))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Cancelled).SetProperty(t => t.Error, reason).SetProperty(t => t.FinishedUtc, DateTime.UtcNow));
    }

    private async Task RunTargetAsync(Deployment deployment, DeploymentTarget target, BuiltJob built, bool checkOnline, Dictionary<int, DateTime?> closed, SemaphoreSlim? own, CancellationToken ct)
    {
        var status = TargetStatus.Failed;
        string? error = null;
        List<StepResult> steps = [];
        var started = false;
        var ownTaken = false;
        // Fortsetzung nach einem Neustart: nur die restlichen Schritte, Ergebnisse der bisherigen bleiben erhalten.
        var resumeFrom = target.Status == TargetStatus.WaitingReboot ? target.ResumeFromStep ?? 0 : 0;
        var previousSteps = resumeFrom > 0 ? target.Steps.Take(resumeFrom).ToList() : [];
        int? resumeNext = null;
        DateTime? bootTime = target.BootTimeUtc;
        var deferrals = target.Deferrals;
        DateTime? notBefore = null;
        var resumesLocally = false;
        var resultMayFollow = false;
        try
        {
            if (target.ComputerId is { } windowId && closed.TryGetValue(windowId, out var opens))
            {
                status = TargetStatus.WaitingWindow;
                error = opens is { } opensAt
                    ? L["Waiting for the maintenance window (opens {0})", opensAt.ToString("yyyy-MM-dd HH:mm")]
                    : L["Waiting for the maintenance window"];
                return;
            }
            if (own is not null)
            {
                await own.WaitAsync(ct);
                ownTaken = true;
            }
            await _slots.EnterAsync(ct);
            started = true;
            // Erst jetzt prüfen: die Grenze kann erreicht worden sein, während dieses Ziel auf einen freien Platz gewartet hat.
            // Eine Fortsetzung nach einem Neustart läuft trotzdem zu Ende.
            if (resumeFrom == 0 && (_stopped.TryGetValue(deployment.Id, out var stopReason) || (stopReason = deployment.StopReason) is not null))
            {
                status = TargetStatus.Cancelled;
                error = stopReason;
                return;
            }
            if (checkOnline && !await IsReachableAsync(target, ct))
            {
                status = TargetStatus.WaitingOffline;
                error = await WakeAsync(deployment, target, ct) ? WokenText : WaitingText;
                return;
            }
            var live = _live[target.Id] = new LiveTarget();
            // Jedes Ziel braucht eine eigene Job-ID: sie benennt Dienst und Verzeichnis auf dem Zielrechner. Gespeichert wird
            // sie vor dem Start, damit ein Ergebnis auch nach einem Neustart des Servers noch zugeordnet werden kann.
            var jobId = Guid.NewGuid().ToString("N");
            await UpdateAsync(db => db.DeploymentTargets.Where(t => t.Id == target.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Running).SetProperty(t => t.StartedUtc, DateTime.UtcNow)
                    .SetProperty(t => t.JobId, jobId).SetProperty(t => t.Interrupted, false).SetProperty(t => t.ResumesLocally, false)
                    .SetProperty(t => t.ResultSequence, 0)));
            Changed?.Invoke(deployment.Id);

            var job = new JobManifest
            {
                JobId = jobId,
                Steps = built.Manifest.Steps.Skip(resumeFrom).ToList(),
                RequireBootAfterUtc = resumeFrom > 0 ? target.BootTimeUtc : null,
                Detection = built.Manifest.Detection,
                VerifyAfterInstall = built.Manifest.VerifyAfterInstall,
                // Nach einem Neustart ist das Paket oft schon erkennbar, obwohl noch Schritte ausstehen: dann nicht überspringen.
                SkipIfDetected = resumeFrom == 0,
                // Mitten im Paket (Fortsetzung nach einem Neustart) wird nicht mehr gefragt.
                UserPrompt = resumeFrom == 0 ? Prompt(built.Notice, target.Deferrals) : null,
                Groups = built.Manifest.Groups,
                StartedGroups = JobGroups.Started(built.Manifest, resumeFrom),
                FinishedGroups = JobGroups.Finished(built.Manifest, resumeFrom),
            };
            var progress = new CallbackProgress(e =>
            {
                if (e.Kind == ProgressKind.StepStarted)
                {
                    live.CurrentStep = e.Text;
                    live.Append($"── {e.Text}");
                    Changed?.Invoke(deployment.Id);
                }
                else if (e.Kind == ProgressKind.Output)
                {
                    live.Append(e.Text);
                }
            });

            var result = target.ComputerId is { } computerId
                ? await jobs.RunAsync(computerId, job, progress, ct, built.Files)
                : JobResult.Failed(job.JobId, L["The computer was deleted"]);
            (status, error, steps, resumeNext, bootTime) = Evaluate(result, target.Steps, previousSteps, resumeFrom, bootTime, ct.IsCancellationRequested);
            resumesLocally = status == TargetStatus.WaitingReboot && result.ResumesLocally;
            resultMayFollow = result.ResultMayFollow;
            if (result.NotRebootedYet)
                return;
            if (status == TargetStatus.WaitingUser)
            {
                (deferrals, notBefore, error) = Deferred(target.Deferrals, built.Notice);
                return;
            }

            if (result.Inventory is not null && target.ComputerId is { } scannedId)
                await inventory.SaveAsync(scannedId, result.Inventory, jobId: HistoryKey(result.JobId, result.Sequence), ct: CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            status = TargetStatus.Cancelled;
            error = "Abgebrochen";
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            _live.TryRemove(target.Id, out _);
            try
            {
            // Hart beendet: der Stand „abgebrochen“ ist gespeichert, das Ziel kann schon wieder neu laufen.
            var abandoned = _abandoned.ContainsKey(ct);
            await UpdateAsync(async db =>
            {
                if (abandoned)
                    return;
                var stored = await db.DeploymentTargets.FirstAsync(t => t.Id == target.Id);
                stored.Status = status;
                stored.Error = error;
                stored.Steps = steps;
                // Ein Folgejob, dessen Ergebnis noch nachkommen kann, behält seinen Fortsetzungspunkt: die Übernahme fügt dort an.
                stored.ResumeFromStep = status == TargetStatus.WaitingReboot ? resumeNext
                    : status == TargetStatus.Failed && resultMayFollow && resumeFrom > 0 ? resumeFrom : null;
                stored.BootTimeUtc = bootTime;
                stored.ResumesLocally = status == TargetStatus.WaitingReboot && resumesLocally;
                stored.Interrupted = status == TargetStatus.Failed && resultMayFollow;
                if (status == TargetStatus.WaitingReboot)
                    stored.RebootUtc ??= DateTime.UtcNow;
                else
                    stored.RebootUtc = null;
                stored.FinishedUtc = status.IsWaiting() ? null : DateTime.UtcNow;
                stored.Deferrals = deferrals;
                stored.NotBeforeUtc = status == TargetStatus.WaitingUser ? notBefore : null;
                await db.SaveChangesAsync();
            });
            if (status == TargetStatus.Failed && !abandoned)
                await CheckFailureLimitAsync(deployment);
            }
            finally
            {
                // Erst nach der Prüfung freigeben, damit das nächste Ziel die erreichte Grenze schon sieht – auch wenn das Speichern scheitert.
                if (started)
                    _slots.Exit();
                if (ownTaken)
                    own!.Release();
            }
            Changed?.Invoke(deployment.Id);
        }
    }

    /// <summary>Erreichbar heißt: es antwortet der gemeinte Rechner, nicht bloß irgendeiner unter seiner alten Adresse.</summary>
    internal async Task<bool> IsReachableAsync(DeploymentTarget target, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Gefragt wird unter dem Namen, unter dem auch der Job den Rechner anspricht.
        var computer = target.ComputerId is { } id ? await db.Computers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) : null;
        // Über den Agenten zählt, dass er sich meldet: Er holt den Job selbst ab und braucht keine offenen Ports, die im
        // Homeoffice oder über das VPN oft zu sind. Nach einem Neustart zählt erst eine Meldung danach.
        if (computer is { AgentKeyHash: not null } && (computer.IsMac || (computer.Transport ?? await SettingsService.DefaultTransportAsync(db, ct)) == TransportKind.Agent))
            return computer.AgentLastSeenUtc is { } seen && DateTime.UtcNow - seen < ComputerService.AgentOnlineWindow && !(target.RebootUtc >= seen);
        var name = computer?.Name ?? target.ComputerName;
        var outcome = computer is null ? new ComputerProbeResult(await probe.ProbeAsync(name, ct), false, false) : await probe.ProbeComputerAsync(computer, ct);
        var result = outcome.Result;
        // Über die zuletzt bekannte IP ist der Rechner nur erreichbar, wenn er sich dort mit seinem Namen gemeldet hat.
        if (!result.Online || outcome.ViaKnownIp || !MachineNames.Differs(name, result.MachineName))
            return result.Online;
        return !await SettingsService.VerifyTargetNameAsync(db, ct);
    }

    /// <summary>Die Frage an den Benutzer; ist das Verschieben aufgebraucht, nur noch ein Hinweis mit Frist.</summary>
    internal UserPrompt? Prompt(UserNoticeOptions? notice, int deferrals)
    {
        if (notice is null)
            return null;
        var left = Math.Max(notice.MaxDeferrals - deferrals, 0);
        var minutes = UserNotice.PromptSeconds / 60;
        var warning = L["Programs may be closed or the computer restarted in the process."].Value;
        string[] lines = left > 0
            ?
            [
                L["\"{0}\" is about to be installed on this computer.", notice.Title], warning, "",
                L["Start now?"], "",
                L["Yes – start now"],
                L["No – ask again in {0} minutes (possible {1} more time(s))", notice.DeferMinutes, left], "",
                L["Without an answer the installation starts in {0} minutes.", minutes],
            ]
            :
            [
                L["\"{0}\" is now being installed on this computer and can no longer be postponed.", notice.Title], warning, "",
                L["Please save your work. The installation starts when you choose OK, at the latest in {0} minutes.", minutes],
            ];
        var text = string.Join("\n", lines);
        return new UserPrompt { Title = L["Software installation"], Text = text, CanDefer = left > 0, TimeoutSeconds = UserNotice.PromptSeconds };
    }

    /// <summary>Zähler, Wiedervorlage und Meldung nach einem "Nein" des Benutzers.</summary>
    private (int Deferrals, DateTime NotBeforeUtc, string Error) Deferred(int deferrals, UserNoticeOptions? notice)
    {
        var count = deferrals + 1;
        var until = DateTime.UtcNow.AddMinutes(notice?.DeferMinutes ?? UserNotice.DefaultMinutes);
        return (count, until, L["Postponed by the user ({0} of {1}); next attempt at {2}", count, Math.Max(notice?.MaxDeferrals ?? count, count), until.ToLocalTime().ToString("HH:mm")]);
    }

    /// <summary>
    /// Startet Ziele erneut, deren vom Benutzer gewählte Frist um ist. Wird vom Zeitplaner in jedem Takt aufgerufen.
    /// </summary>
    /// <returns>Anzahl der gestarteten Ziele.</returns>
    public async Task<int> ResumeDeferredAsync(CancellationToken ct = default)
    {
        List<Deployment> waiting;
        var now = DateTime.UtcNow;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            waiting = await db.Deployments.AsNoTracking()
                .Include(d => d.Targets.Where(t => t.Status == TargetStatus.WaitingUser && (t.NotBeforeUtc == null || t.NotBeforeUtc <= now)))
                .Where(d => d.Targets.Any(t => t.Status == TargetStatus.WaitingUser && (t.NotBeforeUtc == null || t.NotBeforeUtc <= now)))
                .ToListAsync(ct);
        }
        var started = 0;
        // Läuft das Deployment gerade für andere Rechner, kommt das Ziel im nächsten Takt an die Reihe.
        foreach (var deployment in waiting.Where(d => !_running.ContainsKey(d.Id)))
        {
            BuiltJob built;
            PackageService.PackagePin pin;
            try
            {
                (built, pin) = await ContinueAsync(deployment, ct);
            }
            catch (PackageBusyException)
            {
                continue;
            }
            catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
            {
                var failure = ex.Message;
                await UpdateAsync(db => db.DeploymentTargets.Where(t => t.DeploymentId == deployment.Id && t.Status == TargetStatus.WaitingUser)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Failed).SetProperty(t => t.Error, failure)
                        .SetProperty(t => t.FinishedUtc, DateTime.UtcNow)));
                await CheckFailureLimitAsync(deployment);
                Changed?.Invoke(deployment.Id);
                continue;
            }
            await using var held = pin;
            // Nur starten, was in diesem Augenblick noch wartet: ein inzwischen abgebrochenes Ziel bleibt abgebrochen.
            var ready = new List<DeploymentTarget>();
            foreach (var target in deployment.Targets)
            {
                var claimed = 0;
                await UpdateAsync(async db => claimed = await db.DeploymentTargets.Where(t => t.Id == target.Id && t.Status == TargetStatus.WaitingUser)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TargetStatus.Queued).SetProperty(t => t.NotBeforeUtc, (DateTime?)null)));
                if (claimed == 1)
                    ready.Add(target);
            }
            if (ready.Count == 0)
                continue;
            // Ist der Rechner inzwischen aus, wartet das Ziel wie jedes andere auf ihn.
            Launch(deployment, ready, built, held.Take(), checkOnline: true);
            started += ready.Count;
        }
        return started;
    }

    /// <summary>Was ein Job-Ergebnis für das Ziel bedeutet; gilt für den laufenden Job wie für ein nachgeliefertes Ergebnis.</summary>
    /// <param name="storedSteps">Bisher gespeicherte Schritte des Ziels (bleiben, wenn der Rechner noch nicht neu gestartet ist).</param>
    /// <param name="previousSteps">Ergebnisse der Schritte vor einer Fortsetzung.</param>
    private (TargetStatus Status, string? Error, List<StepResult> Steps, int? ResumeNext, DateTime? BootTime) Evaluate(
        JobResult result, List<StepResult> storedSteps, List<StepResult> previousSteps, int resumeFrom, DateTime? bootTime, bool cancelled)
    {
        if (result.NotRebootedYet)
        {
            // Der Rechner läuft noch mit dem alten Systemstart (z. B. Verzögerung des Neustarts): weiter warten.
            return (TargetStatus.WaitingReboot, null, storedSteps, resumeFrom, bootTime);
        }
        if (result.DeferredByUser)
        {
            // Nichts ausgeführt; Zähler, Frist und Meldung setzt der Aufrufer (er kennt die Vorgaben des Pakets).
            return (TargetStatus.WaitingUser, null, storedSteps, null, result.BootTimeUtc ?? bootTime);
        }
        foreach (var step in result.Steps)
            step.Index += resumeFrom;
        List<StepResult> steps = [.. previousSteps, .. result.Steps];
        bootTime = result.BootTimeUtc ?? bootTime;
        var error = result.Error ?? (result.Success ? null : steps.FirstOrDefault(s => s.Status == StepStatus.Failed)?.Error);
        var status = result.Success ? TargetStatus.Succeeded : cancelled ? TargetStatus.Cancelled : TargetStatus.Failed;
        int? resumeNext = null;
        if (result.Success && result.AlreadyInstalled)
        {
            status = TargetStatus.AlreadyInstalled;
            error = L["Already installed – nothing was executed"];
        }
        if (result.Success && result.ResumeFromStep is { } next)
        {
            // Der Neustart läuft; die restlichen Schritte folgen, sobald der Rechner wieder erreichbar ist.
            status = TargetStatus.WaitingReboot;
            resumeNext = resumeFrom + next;
            error = result.ResumesLocally
                ? L["Restarting – the agent continues with the remaining steps by itself, also without a connection to the server"]
                : L["Restarting – the remaining steps follow once the computer is back"];
        }
        return (status, error, steps, resumeNext, bootTime);
    }

    /// <summary>
    /// true, solange ein Ziel dieses Jobs noch als laufend gespeichert ist, obwohl kein Job mehr läuft: das Ergebnis wird
    /// gerade gespeichert. Ein Ergebnis, das in diesem Moment nachgeliefert wird, soll der Agent später erneut schicken.
    /// </summary>
    public async Task<bool> IsSettlingAsync(int computerId, string jobId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.DeploymentTargets.AnyAsync(t => t.JobId == jobId && t.ComputerId == computerId && t.Status == TargetStatus.Running, ct);
    }

    /// <summary>Ein Ergebnis im Scan-Verlauf: der Job, bei einer Fortsetzung nach dem Neustart mit ihrer Folgenummer.</summary>
    private static string HistoryKey(string jobId, int sequence) => sequence > 0 ? $"{jobId}#{sequence}" : jobId;

    /// <summary>
    /// Übernimmt ein Ergebnis, das ein Agent nachliefert, weil der Server beim Ende des Jobs nicht lief. Nur für ein Ziel,
    /// dessen Job beim Beenden des Servers unterbrochen wurde, und nur einmal.
    /// </summary>
    /// <returns>false = kein solches Ziel; der Agent kann das Ergebnis verwerfen.</returns>
    public async Task<bool> AdoptResultAsync(int computerId, string jobId, JobResult result, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Das Ergebnis des Jobs selbst (Folgenummer 0) ersetzt einen Fehlschlag, nach dem es noch kommen durfte; eine
        // Fortsetzung des Agents gehört genau an die nächste Stelle. Doppelt oder in falscher Reihenfolge Zugestelltes passt nicht.
        var sequence = result.Sequence;
        Expression<Func<DeploymentTarget, bool>> adoptable = t => t.JobId == jobId && t.ComputerId == computerId
            && ((sequence == 0 && t.Interrupted && t.Status == TargetStatus.Failed)
                || (sequence > 0 && t.ResumesLocally && t.Status == TargetStatus.WaitingReboot && t.ResultSequence == sequence - 1));
        if (!await db.DeploymentTargets.AnyAsync(adoptable, ct))
            return false;
        // Das Inventar zuerst: scheitert das Speichern, bleibt das Ziel übernehmbar und der Agent liefert erneut.
        // Doppelt gespeichert schadet es nicht, es ersetzt nur den Stand des Rechners; im Verlauf bleibt es über die
        // Job-ID ein Eintrag.
        if (result.Inventory is not null)
            await inventory.SaveAsync(computerId, result.Inventory, jobId: HistoryKey(jobId, sequence), ct: CancellationToken.None);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Genau eine Zustellung gewinnt: wer die Markierung nicht mehr vorfindet, kam zu spät.
        var claimed = await db.DeploymentTargets.Where(adoptable)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Interrupted, false).SetProperty(t => t.ResumesLocally, false)
                .SetProperty(t => t.ResultSequence, sequence), ct);
        if (claimed != 1)
            return false;
        var target = await db.DeploymentTargets.FirstAsync(t => t.JobId == jobId && t.ComputerId == computerId, ct);
        // Der unterbrochene Job war selbst schon eine Fortsetzung, wenn das Ziel noch einen Fortsetzungspunkt trägt; ebenso die
        // Fortsetzung, die der Agent nach dem Neustart selbst ausgeführt hat.
        var resumeFrom = target.ResumeFromStep ?? 0;
        var previousSteps = resumeFrom > 0 ? target.Steps.Take(resumeFrom).ToList() : [];
        var (status, error, steps, resumeNext, bootTime) = Evaluate(result, target.Steps, previousSteps, resumeFrom, target.BootTimeUtc, cancelled: false);
        target.Status = status;
        target.Error = error;
        target.Steps = steps;
        target.ResumeFromStep = status == TargetStatus.WaitingReboot ? resumeNext : null;
        target.ResumesLocally = status == TargetStatus.WaitingReboot && result.ResumesLocally;
        target.BootTimeUtc = bootTime;
        // Ein weiterer Neustart in der Fortsetzung des Agents beginnt eine neue Frist, wie beim Agent selbst.
        target.RebootUtc = status != TargetStatus.WaitingReboot ? null : target.ResumesLocally ? DateTime.UtcNow : target.RebootUtc ?? DateTime.UtcNow;
        target.FinishedUtc = status.IsWaiting() ? null : DateTime.UtcNow;
        if (status == TargetStatus.WaitingUser)
        {
            var package = await db.Deployments.Where(d => d.Id == target.DeploymentId).Join(db.Packages, d => d.PackageId, p => p.Id, (_, p) => new { p.Name, p.MaxDeferrals, p.DeferMinutes }).FirstOrDefaultAsync(ct);
            (target.Deferrals, var until, target.Error) = Deferred(target.Deferrals, new UserNoticeOptions(package?.Name ?? "", package?.MaxDeferrals ?? 0, package?.DeferMinutes ?? UserNotice.DefaultMinutes));
            target.NotBeforeUtc = until;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        Changed?.Invoke(target.DeploymentId);
        return true;
    }

    private async Task UpdateAsync(Func<InventoryDbContext, Task> update)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await update(db);
    }

    private sealed class CallbackProgress(Action<ProgressEvent> handler) : IProgress<ProgressEvent>
    {
        public void Report(ProgressEvent value) => handler(value);
    }
}
