using System.Text.Json;
using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

using Inventory.Core;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <param name="Title">Name des Pakets, wie ihn der Benutzer zu sehen bekommt.</param>
public sealed record UserNoticeOptions(string Title, int MaxDeferrals, int DeferMinutes);

/// <param name="PackageIds">Alle Pakete, deren Schritte und Dateien im Job stecken: das verteilte und die eingebetteten.</param>
public sealed record BuiltJob(JobManifest Manifest, List<JobFile> Files, IReadOnlyCollection<int> PackageIds)
{
    /// <summary>Gesetzt = das Paket fragt den angemeldeten Benutzer vor dem Start.</summary>
    public UserNoticeOptions? Notice { get; init; }

    /// <summary>Job ohne Paket dahinter, z. B. die Installation des Agenten.</summary>
    public BuiltJob(JobManifest manifest, List<JobFile> files) : this(manifest, files, []) { }

    /// <summary>Nur vom <see cref="AgentService"/> gesetzt: dieser Job darf auch dann agentenlos laufen, wenn sonst nur der Agent erlaubt ist.</summary>
    public bool InstallsAgent { get; internal init; }
}

public sealed class PackageService(IDbContextFactory<InventoryDbContext> dbFactory, PackageRepository repository, IStringLocalizer<SharedResource>? localizer = null)
{    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;


    /// <summary>So tief dürfen Pakete ineinander verschachtelt sein; fängt zugleich Zyklen ab.</summary>
    private const int MaxNestingDepth = 5;

    /// <summary>
    /// Änderungen am Geflecht aus Voraussetzungen und eingebetteten Paketen laufen nacheinander: sonst sähen zwei gleichzeitige
    /// Änderungen (A braucht B, B braucht A) jeweils noch keinen Zyklus, und ein Löschen verpasste eine eben erst angelegte Voraussetzung.
    /// </summary>
    private static readonly SemaphoreSlim GraphLock = new(1, 1);

    public PackageRepository Repository => repository;

    /// <summary>Pakete, deren Dateien gerade geschrieben werden, mit Anzahl der Schreiber (auch wartender); geprüft und gezählt unter <see cref="ApprovalLock"/>.</summary>
    private readonly Dictionary<int, int> FilesChanging = [];
    /// <summary>Je Paket ein Schreiber zur Zeit; der Eintrag lebt, solange <see cref="FilesChanging"/> das Paket zählt.</summary>
    private readonly Dictionary<int, SemaphoreSlim> Writers = [];
    private readonly SemaphoreSlim ApprovalLock = new(1, 1);

    /// <summary>
    /// Sperrt die Freigabe, solange Dateien des Pakets geschrieben werden, und lässt nur einen Schreiber zur Zeit zu: zwei
    /// Importe ergäben sonst die Schritte des einen mit den Dateien des anderen. Hebt die Freigabe davor (außer mit
    /// <paramref name="revokeFirst"/> = false) und danach auf, Letzteres nur bei <see cref="FileChange.Revoke"/>. Eine Freigabe,
    /// die schon läuft, endet vor dem Eintragen; eine spätere scheitert, bis der letzte Schreiber fertig ist.
    /// </summary>
    /// <exception cref="PackageBusyException">Ein laufender Job hält das Paket fest (<see cref="PinAsync"/>).</exception>
    public async Task<FileChange> BeginFileChangeAsync(int id, CancellationToken ct = default, bool revokeFirst = true)
    {
        SemaphoreSlim? writer;
        await ApprovalLock.WaitAsync(ct);
        try
        {
            // Laufende Jobs lesen die Dateien erst beim Übertragen aus dem Paketordner: neue Dateien liefen mit dem alten Manifest.
            if (InUse.ContainsKey(id))
                throw new PackageBusyException(L["The package is being deployed right now; change it when the running deployments are done."]);
            FilesChanging[id] = FilesChanging.GetValueOrDefault(id) + 1;
            if (!Writers.TryGetValue(id, out writer))
                Writers[id] = writer = new SemaphoreSlim(1, 1);
        }
        finally
        {
            ApprovalLock.Release();
        }
        try
        {
            await writer.WaitAsync(ct);
        }
        catch
        {
            await EndFileChangeAsync(id);
            throw;
        }
        try
        {
            if (revokeFirst)
                await RevokeApprovalAsync(id, ct);
        }
        catch
        {
            // Ohne zurückgegebene Sperre gäbe sie sonst niemand frei, und das Paket bliebe bis zum Neustart gesperrt.
            writer.Release();
            await EndFileChangeAsync(id);
            throw;
        }
        return new FileChange(this, id, writer) { Revoke = revokeFirst };
    }

    /// <summary>
    /// Legt ein Paket an und meldet unter derselben Sperre seine Dateiänderung an: ein Job sieht es nie halb befüllt
    /// (<see cref="PinAsync"/> lehnt ab, bis die zurückgegebene Änderung endet).
    /// </summary>
    public async Task<(Package Package, FileChange Change)> CreateForFilesAsync(string name, string? version, string? description, CancellationToken ct = default)
    {
        await ApprovalLock.WaitAsync(ct);
        try
        {
            var package = await SaveAsync(null, name, version, description, ct);
            FilesChanging[package.Id] = 1;
            // Ohne freien Platz angelegt: der Aufrufer hält den Schreiber bereits, FileChange gibt ihn am Ende frei.
            var writer = Writers[package.Id] = new SemaphoreSlim(0, 1);
            return (package, new FileChange(this, package.Id, writer) { Revoke = true });
        }
        finally
        {
            ApprovalLock.Release();
        }
    }

    /// <summary>
    /// Ende der letzten Dateiänderung je Paket; unter <see cref="ApprovalLock"/>. Im Speicher wie <see cref="InUse"/>: ein Job,
    /// der vor einem Neustart gebaut wurde, wird danach ohnehin neu gebaut.
    /// </summary>
    private readonly Dictionary<int, DateTime> FilesChangedUtc = [];

    /// <summary>Pakete in laufenden Jobs (aus dem gebauten Job, nicht dem aktuellen Geflecht), mit Anzahl; unter <see cref="ApprovalLock"/>.</summary>
    private readonly Dictionary<int, int> InUse = [];

    /// <summary>
    /// Hält die Pakete eines gebauten Jobs fest, bis sein Lauf endet: solange ersetzt kein Import sie. Unter derselben Sperre,
    /// unter der sich Dateiänderungen anmelden: entweder sieht ein Ersatz danach das Festhalten, oder dieser Aufruf sieht die
    /// laufende Änderung bzw. einen Ersatz seit <paramref name="builtUtc"/> und lehnt mit <see cref="PackageBusyException"/> ab.
    /// </summary>
    /// <param name="save">Läuft unter der Sperre vor dem Festhalten, z. B. das Anlegen des Deployments.</param>
    /// <param name="requireApproved">Jedes Paket muss noch freigegeben und seit <paramref name="builtUtc"/> unverändert sein: eine Bearbeitung
    /// zwischen der Prüfung des Aufrufers und hier hebt die Freigabe auf, der gebaute Job liefe sonst ungeprüft.</param>
    public async Task<PackagePin> PinAsync(IReadOnlyCollection<int> packageIds, DateTime builtUtc, Func<Task>? save = null, CancellationToken ct = default, bool requireApproved = false)
    {
        await ApprovalLock.WaitAsync(ct);
        try
        {
            // Auch eine Änderung, die zwischen Bauen und hier schon fertig wurde: der gebaute Job kennt die neuen Dateien nicht.
            if (packageIds.Any(id => FilesChanging.ContainsKey(id) || FilesChangedUtc.GetValueOrDefault(id) > builtUtc))
                throw new PackageBusyException(L["Files of this package are being changed; start the deployment afterwards."]);
            await using (var db = await dbFactory.CreateDbContextAsync(ct))
                if (await db.Packages.AnyAsync(p => packageIds.Contains(p.Id) && p.ReplacedUtc > builtUtc, ct))
                    throw new PackageBusyException(L["The package was replaced while the deployment was being prepared; start it again."]);
                // Auch ohne Freigabe: eine Änderung an Schritten, Erkennung oder Voraussetzungen seit dem Bauen fehlte im Job. Eine
                // reine Beschreibung trifft es mit, dann baut der nächste Versuch eben neu.
                else if (await db.Packages.AnyAsync(p => packageIds.Contains(p.Id) && (p.ModifiedUtc > builtUtc || (requireApproved && p.ApprovedUtc == null)), ct))
                    throw new PackageBusyException(L["The package was changed while the deployment was being prepared; start it again."]);
            if (save is not null)
                await save();
            foreach (var id in packageIds)
                InUse[id] = InUse.GetValueOrDefault(id) + 1;
            return new PackagePin(this, packageIds);
        }
        finally
        {
            ApprovalLock.Release();
        }
    }

    /// <exception cref="PackageBusyException">Dateien eines der Pakete werden gerade geändert: später erneut.</exception>
    public async Task ThrowIfFilesChangingAsync(IReadOnlyCollection<int> packageIds, CancellationToken ct = default)
    {
        await ApprovalLock.WaitAsync(ct);
        try
        {
            if (packageIds.Any(FilesChanging.ContainsKey))
                throw new PackageBusyException(L["Files of this package are being changed; start the deployment afterwards."]);
        }
        finally
        {
            ApprovalLock.Release();
        }
    }

    /// <summary>
    /// Ändert, was ein Job ausführt (Schritte, Erkennung, Voraussetzungen), nur, solange kein laufender Job das Paket festhält:
    /// eine Fortsetzung nach Neustart baut den Job neu und setzt beim gemerkten Schritt fort, der dann ein anderer wäre.
    /// Unter <see cref="ApprovalLock"/>, damit kein <see cref="PinAsync"/> zwischen Prüfen und Ändern fällt.
    /// </summary>
    /// <exception cref="PackageBusyException">Ein laufender Job hält das Paket fest.</exception>
    private async Task UnlessInUseAsync(int id, Func<Task> change, CancellationToken ct)
    {
        await ApprovalLock.WaitAsync(ct);
        try
        {
            if (InUse.ContainsKey(id))
                throw new PackageBusyException(L["The package is being deployed right now; change it when the running deployments are done."]);
            await change();
        }
        finally
        {
            ApprovalLock.Release();
        }
    }

    private async Task UnpinAsync(IReadOnlyCollection<int> packageIds)
    {
        await ApprovalLock.WaitAsync();
        foreach (var id in packageIds)
            if (InUse[id] == 1)
                InUse.Remove(id);
            else
                InUse[id]--;
        ApprovalLock.Release();
    }

    /// <summary>Festgehaltene Pakete aus <see cref="PinAsync"/>; DisposeAsync gibt sie frei (einmal).</summary>
    public sealed class PackagePin : IAsyncDisposable
    {
        private PackageService? _service;
        private readonly IReadOnlyCollection<int> _ids;

        internal PackagePin(PackageService service, IReadOnlyCollection<int> ids) => (_service, _ids) = (service, ids);

        /// <summary>Übergibt das Festhalten an einen neuen Besitzer (z. B. den gestarteten Lauf); dieses Objekt gibt dann nichts mehr frei.</summary>
        internal PackagePin Take() =>
            Interlocked.Exchange(ref _service, null) is { } service ? new PackagePin(service, _ids) : throw new ObjectDisposedException(nameof(PackagePin));

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _service, null) is { } service)
                await service.UnpinAsync(_ids);
        }
    }

    private async Task EndFileChangeAsync(int id, bool changed = false)
    {
        await ApprovalLock.WaitAsync();
        if (changed)
            FilesChangedUtc[id] = DateTime.UtcNow;
        if (FilesChanging[id] == 1)
        {
            FilesChanging.Remove(id);
            Writers.Remove(id);
        }
        else
            FilesChanging[id]--;
        ApprovalLock.Release();
    }

    /// <summary>Laufende Dateiänderung aus <see cref="BeginFileChangeAsync"/>; endet mit DisposeAsync.</summary>
    public sealed class FileChange : IAsyncDisposable
    {
        private readonly PackageService _service;
        private readonly int _id;
        private readonly SemaphoreSlim _writer;

        internal FileChange(PackageService service, int id, SemaphoreSlim writer) => (_service, _id, _writer) = (service, id, writer);

        internal int PackageId => _id;

        /// <summary>Am Ende die Freigabe aufheben; false, solange sich nichts geändert hat (z. B. ein abgelehntes Ersetzen).</summary>
        public bool Revoke { get => _revoke; set { _revoke = value; Changed |= value; } }
        private bool _revoke;

        /// <summary>
        /// Das Paket hat sich geändert (gesetzt mit <see cref="Revoke"/>, bleibt auch, wenn das Aufheben danach wieder entfällt):
        /// nur dann gilt ein vorher gebauter Job als veraltet (<see cref="PinAsync"/>). Ein Vorgang ohne Änderung (keine neuere
        /// Version, keine Schattenkopie) hält so kein Deployment an.
        /// </summary>
        public bool Changed { get; set; }

        /// <summary>
        /// Gibt den eben geschriebenen Stand frei, solange diese Änderung die Sperre noch hält: sonst wäre das Paket zwischen
        /// Ende der Änderung und Freigabe ungeprüft, und eine Fortsetzung, die Freigabe verlangt, scheiterte endgültig.
        /// </summary>
        /// <exception cref="InvalidOperationException">Ein weiterer Schreiber wartet auf das Paket.</exception>
        public Task<bool> ApproveIfUnchangedAsync(string user, DateTime reviewedModifiedUtc, CancellationToken ct = default) =>
            _service.ApproveLockedAsync(_id, () => _service.ApproveIfUnchangedCoreAsync(_id, user, reviewedModifiedUtc, ct), ct, ownWriters: 1);

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (Revoke)
                    await _service.RevokeApprovalAsync(_id, CancellationToken.None);
            }
            finally
            {
                _writer.Release();
                await _service.EndFileChangeAsync(_id, Changed);
            }
        }
    }

    /// <summary>Gibt unter <see cref="ApprovalLock"/> frei, außer während (weitere) Dateien des Pakets geschrieben werden.</summary>
    /// <param name="ownWriters">Schreiber, die der Aufrufer selbst hält (<see cref="FileChange.ApproveIfUnchangedAsync"/>).</param>
    private async Task<T> ApproveLockedAsync<T>(int id, Func<Task<T>> approve, CancellationToken ct, int ownWriters = 0)
    {
        await ApprovalLock.WaitAsync(ct);
        try
        {
            if (FilesChanging.GetValueOrDefault(id) > ownWriters)
                throw new InvalidOperationException(L["Files of this package are being copied; approve it afterwards."]);
            return await approve();
        }
        finally
        {
            ApprovalLock.Release();
        }
    }

    public async Task<List<Package>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Packages.AsNoTracking().Include(p => p.Steps).OrderBy(p => p.Name).ToListAsync(ct);
    }

    public async Task<Package?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Packages.AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.Steps.OrderBy(s => s.Order)).ThenInclude(s => s.NestedPackage)
            .Include(p => p.Dependencies.OrderBy(d => d.Order)).ThenInclude(d => d.RequiredPackage)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    /// <summary>Hinweis an den Benutzer vor dem Start. Ändert nichts an dem, was das Paket ausführt: die Freigabe bleibt.</summary>
    public async Task SaveNoticeAsync(int id, bool askUser, int maxDeferrals, int deferMinutes, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var package = await db.Packages.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Package {0} not found", id]);
        package.AskUser = askUser;
        package.MaxDeferrals = Math.Clamp(maxDeferrals, 0, UserNotice.MaxDeferrals);
        package.DeferMinutes = Math.Clamp(deferMinutes, UserNotice.MinMinutes, UserNotice.MaxMinutes);
        package.ModifiedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Prüft Voraussetzungen, ohne etwas zu speichern: jedes Paket muss existieren und darf dieses nicht selbst enthalten.</summary>
    public async Task CheckDependenciesAsync(int packageId, IReadOnlyList<int> requiredPackageIds, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await CheckDependenciesAsync(db, packageId, requiredPackageIds, ct);
    }

    private async Task CheckDependenciesAsync(InventoryDbContext db, int packageId, IReadOnlyList<int> requiredPackageIds, CancellationToken ct)
    {
        foreach (var id in requiredPackageIds.Distinct())
        {
            if (!await db.Packages.AnyAsync(p => p.Id == id, ct))
                throw new KeyNotFoundException(L["Package {0} not found", id]);
            if (await ContainsAsync(db, id, packageId, MaxNestingDepth, ct))
                throw new InvalidOperationException(L["This package would then contain itself."]);
        }
    }

    /// <summary>Ersetzt die Voraussetzungen des Pakets; die Reihenfolge der Liste ist die der Ausführung.</summary>
    public async Task SetDependenciesAsync(int packageId, IReadOnlyList<int> requiredPackageIds, CancellationToken ct = default)
    {
        await GraphLock.WaitAsync(ct);
        try
        {
            await UnlessInUseAsync(packageId, () => SetDependenciesCoreAsync(packageId, requiredPackageIds, ct), ct);
        }
        finally
        {
            GraphLock.Release();
        }
    }

    private async Task SetDependenciesCoreAsync(int packageId, IReadOnlyList<int> requiredPackageIds, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var wanted = requiredPackageIds.Distinct().ToList();
        var current = await db.PackageDependencies.Where(d => d.PackageId == packageId).OrderBy(d => d.Order).ToListAsync(ct);
        if (current.Select(d => d.RequiredPackageId).SequenceEqual(wanted))
            return;
        await CheckDependenciesAsync(db, packageId, wanted, ct);
        // Eine Transaktion: niemand sieht das Paket zwischendurch ohne Voraussetzungen.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.PackageDependencies.RemoveRange(current);
        // Erst entfernen, dann neu anlegen: der eindeutige Index gilt je Paar.
        await db.SaveChangesAsync(ct);
        for (var i = 0; i < wanted.Count; i++)
            db.PackageDependencies.Add(new PackageDependency { PackageId = packageId, RequiredPackageId = wanted[i], Order = i + 1 });
        await TouchAsync(db, packageId, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Package> SaveAsync(int? id, string name, string? version, string? description, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        Package package;
        if (id is null)
        {
            package = new Package { Name = name.Trim() };
            db.Packages.Add(package);
        }
        else
        {
            package = await db.Packages.FindAsync([id.Value], ct) ?? throw new KeyNotFoundException(L["Package {0} not found", id]);
            package.Name = name.Trim();
        }
        package.Version = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        package.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        package.ModifiedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return package;
    }

    /// <summary>Ordnet das Paket in der Baumansicht ein; ändert nichts an der Ausführung, die Freigabe bleibt.</summary>
    public async Task SetFolderAsync(int id, string? folder, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var package = await db.Packages.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Package {0} not found", id]);
        package.Folder = NormalizeFolder(folder);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Ebenen getrimmt, leere entfernt, / wie \ als Trenner; nichts übrig = null.</summary>
    public static string? NormalizeFolder(string? folder)
    {
        return Package.ClampFolder((folder ?? "").Split('\\', '/').Select(l => l.Trim()).Where(l => l.Length > 0));
    }

    /// <summary>Gibt das Paket zum Verteilen durch Operatoren und Zeitpläne frei.</summary>
    /// <exception cref="InvalidOperationException">Ein Paket ohne Schritte lässt sich nicht freigeben.</exception>
    public Task ApproveAsync(int id, string user, CancellationToken ct = default) =>
        ApproveLockedAsync(id, async () => { await ApproveCoreAsync(id, user, ct); return true; }, ct);

    private async Task ApproveCoreAsync(int id, string user, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var package = await db.Packages.Include(p => p.Steps).FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new KeyNotFoundException(L["Package {0} not found", id]);
        if (package.Steps.Count == 0)
            throw new InvalidOperationException(L["The package contains no steps."]);
        package.ApprovedBy = user;
        package.ApprovedUtc = DateTime.UtcNow;
        // ReplacedUtc bleibt: eine Fortsetzung nach Neustart erkennt daran auch einen wieder freigegebenen Ersatz.
        package.ReplacedDefinition = null;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Gibt frei, aber nur den Stand, den der Freigebende gesehen hat: in einem Schritt geprüft und geschrieben, damit eine
    /// Änderung dazwischen nicht ungesehen mit freigegeben wird.
    /// </summary>
    /// <returns>false, wenn sich das Paket seit <paramref name="reviewedModifiedUtc"/> geändert hat.</returns>
    public Task<bool> ApproveIfUnchangedAsync(int id, string user, DateTime reviewedModifiedUtc, CancellationToken ct = default) =>
        ApproveLockedAsync(id, () => ApproveIfUnchangedCoreAsync(id, user, reviewedModifiedUtc, ct), ct);

    private async Task<bool> ApproveIfUnchangedCoreAsync(int id, string user, DateTime reviewedModifiedUtc, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.PackageSteps.AnyAsync(s => s.PackageId == id, ct))
            throw new InvalidOperationException(L["The package contains no steps."]);
        var now = DateTime.UtcNow;
        return await db.Packages.Where(p => p.Id == id && p.ModifiedUtc == reviewedModifiedUtc)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ApprovedBy, user).SetProperty(p => p.ApprovedUtc, now)
                .SetProperty(p => p.ReplacedDefinition, (string?)null), ct) == 1;
    }

    private sealed record Snapshot(string? Version, string? Description, string? Folder, List<SnapshotStep> Steps, List<int> Dependencies,
        StepConditions? Detection, bool VerifyAfterInstall, bool AskUser, int MaxDeferrals, int DeferMinutes, string? ApprovedBy, DateTime? ApprovedUtc);

    private sealed record SnapshotStep(int? NestedPackageId, JobStep Definition);

    /// <summary>Schritte, die <see cref="UndoReplaceAsync"/> zurückholen würde; leer ohne Schattenkopie.</summary>
    public static List<JobStep> ReplacedSteps(Package package) =>
        package.ReplacedDefinition is { } json && JsonSerializer.Deserialize<Snapshot>(json) is { } old ? [.. old.Steps.Select(s => s.Definition)] : [];

    /// <summary>
    /// Ersetzt Version, Beschreibung, Ordner, Schritte und Erkennung durch die von <paramref name="draft"/> (Import). Der vorige
    /// Stand bleibt als Schattenkopie, bis das Paket wieder freigegeben ist; eine ältere Kopie bleibt dabei stehen, denn sie
    /// ist der zuletzt freigegebene Stand. Name, Dateien und Voraussetzungen bleiben. Die alte Erkennung bliebe sonst aktiv
    /// und ließe den Runner die neuen Schritte überspringen, wo die alte Version installiert ist.
    /// </summary>
    /// <param name="expected">Der Stand, den der Aufrufer gesehen hat (Vorschau): wurde das Paket seitdem umbenannt oder geändert, wird nichts ersetzt.</param>
    public async Task ReplaceAsync(int id, Package draft, Package? expected = null, FileChange? change = null, CancellationToken ct = default)
    {
        if (change is not null && change.PackageId != id)
            throw new ArgumentException("The file change belongs to another package.", nameof(change));
        // Unter der Schreibsperre des Pakets wie jede Dateiänderung: kein Hochladen oder Import mischt seine Dateien in den neuen
        // Stand, und ein PinAsync dazwischen sieht die Änderung. Wer die Sperre schon hält (PDQ-Import), gibt sie mit. Erst die
        // Sperre, dann GraphLock, wie in UndoReplaceAsync.
        await using var own = change is null ? await BeginFileChangeAsync(id, ct, revokeFirst: false) : null;
        await GraphLock.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var package = await db.Packages.Include(p => p.Steps).Include(p => p.Dependencies).FirstOrDefaultAsync(p => p.Id == id, ct)
                ?? throw new KeyNotFoundException(L["Package {0} not found", id]);
            if (package.CatalogId is not null)
                throw new InvalidOperationException(L["Packages from the package library cannot be replaced."]);
            foreach (var nested in draft.Steps.Select(s => s.NestedPackageId).OfType<int>())
                if (nested == id || await ContainsAsync(db, nested, id, MaxNestingDepth, ct))
                    throw new InvalidOperationException(L["This package would then contain itself."]);
            // Schreibsperre ab hier (SQLite: BEGIN IMMEDIATE), erst nach der Dateisperre: zwischen der Prüfung auf <paramref name="expected"/>
            // und dem Ersetzen benennt niemand um. Neu gelesen, denn das geladene Paket kann vor der Sperre schon veraltet sein.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (expected is not null && await db.Packages.AsNoTracking().Where(p => p.Id == id).Select(p => new { p.Name, p.ModifiedUtc }).FirstOrDefaultAsync(ct) is var now
                && (now is null || now.Name != expected.Name || now.ModifiedUtc != expected.ModifiedUtc || now.ModifiedUtc != package.ModifiedUtc))
                throw new InvalidOperationException(L["{0} was changed after the preview; load the preview again.", package.Name]);

            package.ReplacedDefinition ??= JsonSerializer.Serialize(new Snapshot(package.Version, package.Description, package.Folder,
                [.. package.Steps.OrderBy(s => s.Order).Select(s => new SnapshotStep(s.NestedPackageId, s.Definition))],
                [.. package.Dependencies.OrderBy(d => d.Order).Select(d => d.RequiredPackageId)],
                package.Detection, package.VerifyAfterInstall, package.AskUser, package.MaxDeferrals, package.DeferMinutes, package.ApprovedBy, package.ApprovedUtc));
            // Die Kopie bleibt die ältere (zuletzt freigegebene), die Zeit ist die des letzten Ersetzens: daran erkennen
            // wartende Deployments, dass ihr Paket seit dem Start ersetzt wurde.
            package.ReplacedUtc = DateTime.UtcNow;

            package.Version = draft.Version;
            package.Description = draft.Description;
            package.Folder = NormalizeFolder(draft.Folder);
            db.PackageSteps.RemoveRange(package.Steps);
            package.Steps = [.. draft.Steps.Select((s, i) => new PackageStep { Order = i + 1, NestedPackageId = s.NestedPackageId, Definition = s.Definition })];
            package.Detection = draft.Detection;
            package.VerifyAfterInstall = draft.VerifyAfterInstall;
            package.ModifiedUtc = DateTime.UtcNow;
            package.ApprovedBy = null;
            package.ApprovedUtc = null;
            // Auch wenn das Paket beim Laden schon ungeprüft war: eine Freigabe, die inzwischen erteilt wurde, fällt mit derselben Änderung.
            db.Entry(package).Property(p => p.ApprovedBy).IsModified = true;
            db.Entry(package).Property(p => p.ApprovedUtc).IsModified = true;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            (change ?? own)!.Revoke = true;
        }
        finally
        {
            GraphLock.Release();
        }
    }

    /// <summary>
    /// Stellt den Stand vor dem Ersetzen wieder her, ohne Freigabe: Die Dateien des Pakets sind nicht Teil der Kopie und
    /// können sich seitdem geändert haben (der Import kopiert Installer hinein). Inzwischen gelöschte eingebettete oder
    /// vorausgesetzte Pakete entfallen; würde das Paket sich damit selbst enthalten, wird nichts geändert.
    /// </summary>
    /// <returns>false, wenn es keine Schattenkopie gibt.</returns>
    /// <exception cref="InvalidOperationException">Der alte Stand ergäbe einen Kreis.</exception>
    /// <param name="expectedSnapshot">Die Schattenkopie, die der Aufrufer geprüft hat (z. B. auf Zugangsdaten); eine andere wird nicht zurückgeholt.</param>
    public async Task<bool> UndoReplaceAsync(int id, string? expectedSnapshot = null, CancellationToken ct = default)
    {
        // Wie ein Import: eine laufende Freigabe endet vorher, eine spätere wartet, und ein noch kopierender Import ist erst fertig.
        // Ohne Aufheben vorab: ohne Kopie ändert sich nichts, mit ihr hebt das Speichern unten die Freigabe auf.
        await using var change = await BeginFileChangeAsync(id, ct, revokeFirst: false);
        await GraphLock.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var package = await db.Packages.Include(p => p.Steps).Include(p => p.Dependencies).FirstOrDefaultAsync(p => p.Id == id, ct)
                ?? throw new KeyNotFoundException(L["Package {0} not found", id]);
            if (package.ReplacedDefinition is null || JsonSerializer.Deserialize<Snapshot>(package.ReplacedDefinition) is not { } old)
                return false;
            if (expectedSnapshot is not null && expectedSnapshot != package.ReplacedDefinition)
                throw new InvalidOperationException(L["The previous version has changed meanwhile; check it again before restoring."]);
            var existing = await db.Packages.Select(p => p.Id).ToHashSetAsync(ct);
            // Seit dem Ersetzen kann ein anderes Paket dieses eingebettet haben; dieselbe Prüfung wie beim Bearbeiten.
            foreach (var target in old.Steps.Select(s => s.NestedPackageId).OfType<int>().Concat(old.Dependencies).Where(existing.Contains).Distinct())
                if (await ContainsAsync(db, target, id, MaxNestingDepth, ct))
                    throw new InvalidOperationException(L["The previous version cannot be restored: the package would then contain itself."]);

            package.Version = old.Version;
            package.Description = old.Description;
            package.Folder = old.Folder;
            db.PackageSteps.RemoveRange(package.Steps);
            package.Steps = [.. old.Steps.Where(s => s.NestedPackageId is not { } n || existing.Contains(n))
                .Select((s, i) => new PackageStep { Order = i + 1, NestedPackageId = s.NestedPackageId, Definition = s.Definition })];
            db.PackageDependencies.RemoveRange(package.Dependencies);
            package.Dependencies = [.. old.Dependencies.Where(existing.Contains).Select((d, i) => new PackageDependency { Order = i + 1, RequiredPackageId = d })];
            package.Detection = old.Detection;
            package.VerifyAfterInstall = old.VerifyAfterInstall;
            package.AskUser = old.AskUser;
            package.MaxDeferrals = old.MaxDeferrals;
            package.DeferMinutes = old.DeferMinutes;
            package.ApprovedBy = null;
            package.ApprovedUtc = null;
            // Auch wenn das Paket beim Laden schon ungeprüft war: eine Freigabe, die inzwischen erteilt wurde, fällt mit derselben Änderung.
            db.Entry(package).Property(p => p.ApprovedBy).IsModified = true;
            db.Entry(package).Property(p => p.ApprovedUtc).IsModified = true;
            package.ReplacedDefinition = null;
            // Bleibt bis zur nächsten Freigabe: auch der wiederhergestellte Stand ist für laufende Deployments ein ungeprüfter Wechsel.
            package.ReplacedUtc = DateTime.UtcNow;
            package.ModifiedUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            change.Changed = true;
            return true;
        }
        finally
        {
            GraphLock.Release();
        }
    }

    /// <summary>Hebt die Freigabe auf, z. B. weil sich Dateien des Pakets geändert haben.</summary>
    public async Task RevokeApprovalAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Auch die Änderungszeit: eine wartende Anfrage erkennt daran, dass sich der Inhalt seit dem Ansehen geändert hat.
        await db.Packages.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ApprovedBy, (string?)null).SetProperty(p => p.ApprovedUtc, (DateTime?)null)
            .SetProperty(p => p.ModifiedUtc, DateTime.UtcNow), ct);
    }

    /// <summary>Legt fest, woran ein bereits installiertes Paket erkannt wird; eine leere Erkennung schaltet sie ab.</summary>
    public Task SaveDetectionAsync(int id, StepConditions? detection, bool verifyAfterInstall, CancellationToken ct = default) =>
        UnlessInUseAsync(id, () => SaveDetectionCoreAsync(id, detection, verifyAfterInstall, ct), ct);

    private async Task SaveDetectionCoreAsync(int id, StepConditions? detection, bool verifyAfterInstall, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var package = await db.Packages.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Package {0} not found", id]);
        var before = (package.Detection is null ? "" : JobJson.Serialize(package.Detection), package.VerifyAfterInstall);
        package.Detection = detection is null or { IsEmpty: true } ? null : detection;
        // Ohne Erkennung gäbe es nichts zu prüfen.
        package.VerifyAfterInstall = verifyAfterInstall && package.Detection is not null;
        // Nur eine wirkliche Änderung hebt die Freigabe auf – ein Speichern ohne Unterschied (z. B. über die API zusammen mit dem Namen) nicht.
        if (before != (package.Detection is null ? "" : JobJson.Serialize(package.Detection), package.VerifyAfterInstall))
        {
            package.ModifiedUtc = DateTime.UtcNow;
            package.ApprovedBy = null;
            package.ApprovedUtc = null;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Liefert das Paket "Uninstall &lt;Name&gt;" mit einem Deinstallations-Schritt und legt es an, falls es noch fehlt.
    /// Ein vorhandenes Paket dieses Namens bleibt unverändert, damit eigene Anpassungen (Parameter, weitere Schritte) erhalten bleiben.
    /// </summary>
    /// <param name="approvedBy">Gesetzt = ein neu angelegtes Paket ist sofort freigegeben (der Administrator hat es gerade bewusst erzeugt).</param>
    public async Task<(Package Package, bool Created)> EnsureUninstallPackageAsync(string label, string? softwareName, string? productCode, CancellationToken ct = default, string? approvedBy = null)
    {
        var name = L["Uninstall {0}", label.Trim()].Value;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            if (await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.Name == name, ct) is { } existing)
                return (existing, false);
        }
        var package = await SaveAsync(null, name, null, null, ct);
        await SaveStepAsync(package.Id, null, new JobStep
        {
            Name = name, Type = StepType.Uninstall, TimeoutSeconds = 3600,
            SoftwareName = string.IsNullOrWhiteSpace(softwareName) ? null : softwareName.Trim(),
            ProductCode = string.IsNullOrWhiteSpace(productCode) ? null : productCode.Trim(),
        }, null, ct);
        if (approvedBy is not null)
            await ApproveAsync(package.Id, approvedBy, ct);
        return (package, true);
    }

    /// <summary>
    /// Paket für alle ausstehenden Updates (oder nur Sicherheits- und kritische). Mit <paramref name="restart"/> folgt ein
    /// Neustart nur dann, wenn einer aussteht – mit fünf Minuten Vorwarnung für angemeldete Benutzer; ohne startet der Rechner
    /// nie neu (die Updates werden dann beim nächsten Neustart fertig). Wiederverwendet wird ein Paket mit genau diesen
    /// Schritten, unabhängig vom Namen.
    /// </summary>
    public async Task<(Package Package, bool Created)> EnsurePendingUpdatesPackageAsync(bool securityOnly, bool restart = true, CancellationToken ct = default, string? approvedBy = null)
    {
        // Zwei gleichzeitige Klicks sollen nicht zwei Pakete anlegen: Suchen und Anlegen hintereinander, nie verschränkt.
        await EnsureLock.WaitAsync(ct);
        try
        {
            return await EnsurePendingUpdatesPackageCoreAsync(securityOnly, restart, approvedBy, ct);
        }
        finally
        {
            EnsureLock.Release();
        }
    }

    private static readonly SemaphoreSlim EnsureLock = new(1, 1);
    private const int PendingUpdatesTimeoutSeconds = 7200;
    private const int PendingUpdatesRestartSeconds = 300;

    private async Task<(Package Package, bool Created)> EnsurePendingUpdatesPackageCoreAsync(bool securityOnly, bool restart, string? approvedBy, CancellationToken ct)
    {
        var name = (securityOnly, restart) switch
        {
            (true, true) => L["Install pending security updates"].Value,
            (false, true) => L["Install pending updates"].Value,
            (true, false) => L["Install pending security updates without restart"].Value,
            (false, false) => L["Install pending updates without restart"].Value,
        };
        var stepCount = restart ? 2 : 1;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            // Nur ein unverändertes Paket wiederverwenden: wer Zeitlimit, Neustart, Bedingungen, Erkennung oder Voraussetzungen
            // geändert hat, hat ein anderes Paket gebaut, und die Aktion soll das versprochene Verhalten liefern.
            var candidates = await db.Packages.AsNoTracking().Include(p => p.Steps)
                .Where(p => p.Steps.Count == stepCount && !db.PackageDependencies.Any(d => d.PackageId == p.Id)).ToListAsync(ct);
            var existing = candidates.FirstOrDefault(p =>
            {
                var steps = p.Steps.OrderBy(s => s.Order).ToList();
                return p.Detection is null or { IsEmpty: true }
                       && steps[0] is { NestedPackageId: null, Definition: { Type: StepType.WindowsUpdate, UpdateKbIds.Count: 0, UpdateIncludeDrivers: false, UpdateMaxCount: 0,
                           TimeoutSeconds: PendingUpdatesTimeoutSeconds, Conditions: null, ContinueOnError: false } update }
                       && update.UpdateSecurityOnly == securityOnly
                       && (!restart || steps[1] is { NestedPackageId: null, Definition: { Type: StepType.Reboot, Seconds: PendingUpdatesRestartSeconds, ContinueOnError: false } reboot }
                           && reboot.Conditions is { } conditions && JobJson.Serialize(conditions) == JobJson.Serialize(new StepConditions { RebootPending = true }));
            });
            if (existing is not null)
                return (existing, false);
            if (await db.Packages.AnyAsync(p => p.Name == name, ct))
                name = $"{name} ({DateTime.Now:yyyy-MM-dd HH:mm})";
        }
        var package = await SaveAsync(null, name, null, null, ct);
        await SaveStepAsync(package.Id, null, new JobStep { Name = name, Type = StepType.WindowsUpdate, TimeoutSeconds = PendingUpdatesTimeoutSeconds, UpdateSecurityOnly = securityOnly }, null, ct);
        if (restart)
        {
            await SaveStepAsync(package.Id, null, new JobStep
            {
                Name = L["Restart if needed"], Type = StepType.Reboot, Seconds = PendingUpdatesRestartSeconds,
                Script = L["Windows updates were installed. The computer restarts in 5 minutes – please save your work."],
                Conditions = new StepConditions { RebootPending = true },
            }, null, ct);
        }
        if (approvedBy is not null)
            await ApproveAsync(package.Id, approvedBy, ct);
        return (package, true);
    }

    /// <summary>Paket, das genau diese Updates installiert; wird beim ersten Aufruf angelegt und danach wiederverwendet.</summary>
    /// <param name="kbIds">KB-Nummern wie in <see cref="ComputerPendingUpdate.KbIds"/>, durch Komma getrennt.</param>
    public async Task<(Package Package, bool Created)> EnsureUpdatePackageAsync(string kbIds, CancellationToken ct = default, string? approvedBy = null)
    {
        var ids = PendingUpdates.NormalizeKbIds(kbIds);
        if (ids.Count == 0)
            throw new InvalidOperationException(L["This update has no KB number and cannot be installed on its own."]);
        var name = L["Install update {0}", string.Join(", ", ids)].Value;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            // Wiederverwendet wird, was genau diese Updates installiert, nicht was so heißt: der Name hängt von der Sprache ab
            // und bleibt stehen, wenn jemand den Schritt ändert.
            var candidates = await db.Packages.AsNoTracking().Include(p => p.Steps).Where(p => p.Steps.Count == 1).ToListAsync(ct);
            if (candidates.FirstOrDefault(p => p.Steps[0] is { NestedPackageId: null, Definition: { Type: StepType.WindowsUpdate } step }
                                               && step.UpdateKbIds.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(ids.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)) is { } existing)
                return (existing, false);
            if (await db.Packages.AnyAsync(p => p.Name == name, ct))
                name = $"{name} ({DateTime.Now:yyyy-MM-dd HH:mm})";
        }
        var package = await SaveAsync(null, name, null, null, ct);
        await SaveStepAsync(package.Id, null, new JobStep { Name = name, Type = StepType.WindowsUpdate, TimeoutSeconds = 7200, UpdateKbIds = ids }, null, ct);
        if (approvedBy is not null)
            await ApproveAsync(package.Id, approvedBy, ct);
        return (package, true);
    }

    /// <exception cref="PackageBusyException">Ein laufender Job hält das Paket fest: er kopiert seine Dateien womöglich noch.</exception>
    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        // Wie jede Dateiänderung: nicht unter einem laufenden Job, und ein Hochladen oder Import ist erst fertig. Vor GraphLock wie beim Ersetzen.
        await using (await BeginFileChangeAsync(id, ct, revokeFirst: false))
        {
            await GraphLock.WaitAsync(ct);
            try
            {
                await DeleteCoreAsync(id, ct);
            }
            finally
            {
                GraphLock.Release();
            }
        }
    }

    private async Task DeleteCoreAsync(int id, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Pakete, die dieses voraussetzen oder einbetten, verlieren mit ihm einen Teil: sie sind nicht mehr das, was freigegeben wurde.
        var users = await db.PackageDependencies.Where(d => d.RequiredPackageId == id).Select(d => d.PackageId)
            .Union(db.PackageSteps.Where(s => s.NestedPackageId == id).Select(s => s.PackageId)).ToListAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (var user in users.Where(user => user != id))
            await TouchAsync(db, user, ct);
        await db.SaveChangesAsync(ct);
        await db.Packages.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        repository.DeleteAll(id);
    }

    /// <summary>Legt einen Schritt an (stepId = null, ans Ende) oder ändert ihn.</summary>
    public async Task SaveStepAsync(int packageId, int? stepId, JobStep definition, int? nestedPackageId, CancellationToken ct = default)
    {
        // Nur ein eingebettetes Paket verändert das Geflecht; gewöhnliche Schritte warten nicht.
        if (nestedPackageId is null)
        {
            await UnlessInUseAsync(packageId, () => SaveStepCoreAsync(packageId, stepId, definition, null, ct), ct);
            return;
        }
        await GraphLock.WaitAsync(ct);
        try
        {
            await UnlessInUseAsync(packageId, () => SaveStepCoreAsync(packageId, stepId, definition, nestedPackageId, ct), ct);
        }
        finally
        {
            GraphLock.Release();
        }
    }

    private async Task SaveStepCoreAsync(int packageId, int? stepId, JobStep definition, int? nestedPackageId, CancellationToken ct)
    {
        // Entfernt den Agenten, ohne dass der Server ihn vergisst: dafür gibt es "Agent entfernen", nicht Pakete.
        if (definition.Type == StepType.UninstallAgent)
            throw new InvalidOperationException(L["Agents are removed with \"Remove agent\", not with a package step."]);
        // Das Ergebnis eines solchen Schritts hielte niemand fest: Ereignisse fragt man auf der Rechnerseite, per API oder MCP ab.
        if (definition.Type is StepType.EventLog or StepType.LogFiles)
            throw new InvalidOperationException(L["Event logs and log files are read on the computer page, through the API or MCP, not with a package step."]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (nestedPackageId is not null && await ContainsAsync(db, nestedPackageId.Value, packageId, MaxNestingDepth, ct))
            throw new InvalidOperationException(L["This package would then contain itself."]);

        PackageStep step;
        if (stepId is null)
        {
            var last = await db.PackageSteps.Where(s => s.PackageId == packageId).MaxAsync(s => (int?)s.Order, ct) ?? 0;
            step = new PackageStep { PackageId = packageId, Order = last + 1 };
            db.PackageSteps.Add(step);
        }
        else
        {
            step = await db.PackageSteps.FirstAsync(s => s.Id == stepId && s.PackageId == packageId, ct);
        }
        // Auch über die API gelten die Grenzen des Dialogs; der Runner begrenzt zusätzlich selbst.
        definition.Retries = Math.Clamp(definition.Retries, 0, 20);
        definition.RetryDelaySeconds = Math.Clamp(definition.RetryDelaySeconds, 1, 3600);
        definition.CloseProcessesWarnSeconds = Math.Clamp(definition.CloseProcessesWarnSeconds, 0, 3600);
        definition.MinFreeDiskMb = Math.Max(definition.MinFreeDiskMb, 0);
        if (definition.RunAs != StepRunAs.CredentialsUser)
            definition.CredentialId = null;
        else if (!SupportsCredentialsUser(definition.Type))
            throw new InvalidOperationException(L["Only commands, PowerShell scripts and installers can run as the credentials user."]);
        else if (definition.CredentialId is { } credentialId && !await db.Credentials.AnyAsync(c => c.Id == credentialId, ct))
            throw new InvalidOperationException(L["The chosen credentials no longer exist."]);
        step.Definition = definition;
        step.NestedPackageId = nestedPackageId;
        await TouchAsync(db, packageId, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Schritte, die der Runner als ein angemeldetes Konto startet; die übrigen laufen immer als Lokales System.</summary>
    public static bool SupportsCredentialsUser(StepType type) => type is StepType.Command or StepType.PowerShell or StepType.Install;

    public Task DeleteStepAsync(int packageId, int stepId, CancellationToken ct = default) =>
        UnlessInUseAsync(packageId, () => DeleteStepCoreAsync(packageId, stepId, ct), ct);

    private async Task DeleteStepCoreAsync(int packageId, int stepId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.PackageSteps.Where(s => s.Id == stepId && s.PackageId == packageId).ExecuteDeleteAsync(ct);
        await TouchAsync(db, packageId, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Verschiebt einen Schritt um eine Position nach oben (-1) oder unten (+1).</summary>
    public Task MoveStepAsync(int packageId, int stepId, int direction, CancellationToken ct = default) =>
        UnlessInUseAsync(packageId, () => MoveStepCoreAsync(packageId, stepId, direction, ct), ct);

    private async Task MoveStepCoreAsync(int packageId, int stepId, int direction, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var steps = await db.PackageSteps.Where(s => s.PackageId == packageId).OrderBy(s => s.Order).ToListAsync(ct);
        var index = steps.FindIndex(s => s.Id == stepId);
        var other = index + Math.Sign(direction);
        if (index < 0 || other < 0 || other >= steps.Count)
            return;
        (steps[index], steps[other]) = (steps[other], steps[index]);
        for (var i = 0; i < steps.Count; i++)
            steps[i].Order = i + 1;
        await TouchAsync(db, packageId, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Baut aus einem Paket den Job für den Runner: eingebettete Pakete werden zu einer flachen Schrittfolge,
    /// und jedes beteiligte Paket bringt seinen kompletten Repository-Ordner als Unterordner p&lt;Id&gt; mit.
    /// </summary>
    public async Task<BuiltJob> BuildJobAsync(int packageId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var manifest = new JobManifest();
        var files = new List<JobFile>();
        var included = new HashSet<int>();
        await AppendAsync(db, packageId, prefix: "", manifest, files, included, MaxNestingDepth, group: null, ct);
        if (manifest.Steps.Count == 0)
            throw new InvalidOperationException(L["The package contains no steps."]);
        // Maßgeblich ist die Erkennung des verteilten Pakets; eingebettete Pakete bringen nur ihre Schritte mit.
        var header = await db.Packages.AsNoTracking().Where(p => p.Id == packageId)
            .Select(p => new { p.Name, p.Detection, p.VerifyAfterInstall, p.AskUser, p.MaxDeferrals, p.DeferMinutes }).FirstAsync(ct);
        manifest.Detection = header.Detection;
        manifest.VerifyAfterInstall = header.VerifyAfterInstall;
        return new BuiltJob(manifest, files, included)
        {
            Notice = header.AskUser ? new UserNoticeOptions(header.Name, header.MaxDeferrals, header.DeferMinutes) : null,
        };
    }

    /// <param name="group">Die Voraussetzung, zu der die Schritte gehören; null = Schritte des verteilten Pakets.</param>
    private async Task AppendAsync(InventoryDbContext db, int packageId, string prefix, JobManifest manifest, List<JobFile> files, HashSet<int> included, int depth, int? group, CancellationToken ct)
    {
        if (depth < 0)
            throw new InvalidOperationException(L["Packages are nested too deeply or in a cycle."]);
        var package = await db.Packages.AsNoTracking().AsSplitQuery()
                          .Include(p => p.Steps.OrderBy(s => s.Order))
                          .Include(p => p.Dependencies.OrderBy(d => d.Order)).ThenInclude(d => d.RequiredPackage)
                          .FirstOrDefaultAsync(p => p.Id == packageId, ct)
                      ?? throw new KeyNotFoundException(L["Package {0} not found", packageId]);

        // Voraussetzungen zuerst. Jede bildet eine Gruppe: der Runner prüft ihre Erkennung einmal vor ihrem ersten Schritt.
        foreach (var dependency in package.Dependencies)
        {
            var required = dependency.RequiredPackage!;
            var own = new JobGroup
            {
                Id = manifest.Groups.Count + 1, Name = required.Name, Parent = group,
                Detection = required.Detection, Verify = required.VerifyAfterInstall && required.Detection is not null,
            };
            manifest.Groups.Add(own);
            await AppendAsync(db, required.Id, $"{prefix}{required.Name} › ", manifest, files, included, depth - 1, own.Id, ct);
        }

        var folder = $"p{packageId}";
        if (included.Add(packageId))
            files.AddRange(repository.List(packageId).Select(f => new JobFile(repository.Resolve(packageId, f.RelativePath), $@"{folder}\{f.RelativePath}")));

        foreach (var step in package.Steps)
        {
            if (step.NestedPackageId is { } nestedId)
            {
                await AppendAsync(db, nestedId, $"{prefix}{step.Definition.Name} › ", manifest, files, included, depth - 1, group, ct);
                continue;
            }
            // Kopie, damit das Umschreiben der Pfade nicht auf das geladene Paket durchschlägt.
            var copy = JobJson.Deserialize<JobStep>(JobJson.Serialize(step.Definition))!;
            copy.Name = prefix + copy.Name;
            copy.Group = group;
            if (!string.IsNullOrWhiteSpace(copy.File))
                copy.File = $@"{folder}\{copy.File.TrimStart('\\', '/')}";
            manifest.Steps.Add(copy);
        }
    }

    /// <summary>true, wenn <paramref name="packageId"/> (direkt, über Verschachtelung oder Voraussetzungen) <paramref name="searchedId"/> enthält oder selbst ist.</summary>
    private static async Task<bool> ContainsAsync(InventoryDbContext db, int packageId, int searchedId, int depth, CancellationToken ct)
    {
        if (packageId == searchedId || depth < 0)
            return true;
        var nested = await db.PackageSteps.Where(s => s.PackageId == packageId && s.NestedPackageId != null).Select(s => s.NestedPackageId!.Value).ToListAsync(ct);
        nested.AddRange(await db.PackageDependencies.Where(d => d.PackageId == packageId).Select(d => d.RequiredPackageId).ToListAsync(ct));
        foreach (var id in nested)
        {
            if (await ContainsAsync(db, id, searchedId, depth - 1, ct))
                return true;
        }
        return false;
    }

    private static async Task TouchAsync(InventoryDbContext db, int packageId, CancellationToken ct)
    {
        var package = await db.Packages.FindAsync([packageId], ct);
        if (package is not null)
        {
            package.ModifiedUtc = DateTime.UtcNow;
            // Geänderte Schritte sind nicht mehr das, was freigegeben wurde.
            package.ApprovedBy = null;
            package.ApprovedUtc = null;
        }
    }
}

/// <summary>Ein Paket des Jobs wird gerade geändert oder wurde seit dem Bauen ersetzt: später erneut versuchen.</summary>
public sealed class PackageBusyException(string message) : InvalidOperationException(message);
