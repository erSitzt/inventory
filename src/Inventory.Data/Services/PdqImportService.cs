using System.Text.RegularExpressions;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Core.Pdq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

public enum PdqConflict { Rename, Replace, Skip }

/// <summary>Ein Paket in der Vorschau des PDQ-Imports, mit der Entscheidung des Benutzers.</summary>
public sealed class PdqImportRow
{
    public required PdqImportItem Item { get; init; }
    public bool Selected { get; set; } = true;
    /// <summary>Name, unter dem das Paket angelegt wird (beim Umbenennen änderbar).</summary>
    public required string Name { get; set; }
    /// <summary>Gleichnamiges vorhandenes Paket; null = kein Konflikt mit dem Bestand.</summary>
    public Package? Existing { get; init; }
    /// <summary>Gleicher Name wie ein anderes Paket desselben Imports.</summary>
    public bool DuplicateInImport { get; init; }
    public bool HasConflict => Existing is not null || DuplicateInImport;
    public PdqConflict Action { get; set; } = PdqConflict.Rename;
    /// <summary>Passender Eintrag der eigenen Paketbibliothek; wird statt des PDQ-Pakets verwendet, solange <see cref="UseCatalog"/> gilt.</summary>
    public CatalogEntry? CatalogMatch { get; set; }
    public bool UseCatalog { get; set; }
    /// <summary>Auf so vielen Rechnern ist das Programm installiert; null = nicht geprüft oder nicht prüfbar (siehe <see cref="Checkable"/>).</summary>
    public int? InstalledOn { get; set; }
    /// <summary>Das Paket installiert ein Programm, an dem sich die Verbreitung prüfen lässt.</summary>
    public bool Checkable => Item.Installs && !PdqSoftware.IsRemover(Item.Package.Name) && PdqSoftware.Words(Item.Package.Name).Count > 0;
    /// <summary>Gefundene Programmnamen mit Anzahl Rechner, die häufigsten zuerst.</summary>
    public List<(string Program, int Computers)> InstalledPrograms { get; set; } = [];
}

/// <summary>Ergebnis der Prüfung: so viele Rechner hatten Softwaredaten, aus diesen Quellen.</summary>
public sealed record PdqInstalledCheck(int Computers, int FromInventory, int FromPdqInventory, DateTime? PdqInventoryScanUtc, string? Warning);

public sealed record PdqPreview(List<PdqImportRow> Rows, string? Repository, string? Warning);

public sealed record PdqImportResult(int Created, int Replaced, int FromLibrary, int Skipped, List<string> Errors);

/// <summary>Liest einen PDQ-Export oder eine Datenbank-Kopie in eine Vorschau und legt die gewählten Pakete an.</summary>
public sealed class PdqImportService(IDbContextFactory<InventoryDbContext> dbFactory, PackageService packages, CatalogService catalog, IStringLocalizer<SharedResource>? localizer = null)
{
    private readonly IStringLocalizer L = localizer ?? PassthroughLocalizer.Instance;

    /// <param name="repository">Nur für den XML-Export: Wert von $(Repository). Die Datenbank kennt ihn selbst.</param>
    /// <param name="copyFiles">Installer aus dem Repository in den Paketordner kopieren statt sie von der Freigabe zu starten.</param>
    public async Task<PdqPreview> ReadAsync(Stream file, string fileName, string? repository, bool copyFiles = false, CancellationToken ct = default)
    {
        List<PdqImportItem> items;
        string? warning = null;
        if (Path.GetExtension(fileName).Equals(".db", StringComparison.OrdinalIgnoreCase))
        {
            // SQLite liest nur aus Dateien; die Kopie verschwindet gleich wieder.
            var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
            try
            {
                await using (var copy = File.Create(path))
                    await file.CopyToAsync(copy, ct);
                var result = PdqDatabaseReader.Read(path, L);
                repository = result.Repository;
                warning = result.Warning;
                items = PdqImporter.Map(result.Packages, repository, L, copyFiles);
            }
            finally
            {
                PdqDatabaseReader.DeleteCopy(path);
            }
        }
        else
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            items = PdqImporter.Map(PdqImporter.ReadXml(buffer, L), string.IsNullOrWhiteSpace(repository) ? null : repository.Trim(), L, copyFiles);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var existing = (await db.Packages.AsNoTracking().ToListAsync(ct)).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<string>(existing.Keys, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<PdqImportRow>();
        foreach (var item in items.OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
        {
            var name = item.Package.Name.Trim();
            var duplicate = !seen.Add(name);
            var row = new PdqImportRow { Item = item, Name = name, Existing = existing.GetValueOrDefault(name), DuplicateInImport = duplicate };
            if (row.HasConflict)
                row.Name = UniqueName(name, taken);
            taken.Add(row.Name);
            rows.Add(row);
        }
        // Bibliothekspakete und eingebettete Pakete (typisch Laufzeiten wie .NET oder VC++) gibt es oft fertig über winget.
        var embedded = items.SelectMany(i => i.Nested).Select(n => n.Target).OfType<PdqImportItem>().ToHashSet();
        await SuggestCatalogAsync(rows.Where(r => r.Item.Library || embedded.Contains(r.Item)).ToList(), ct);
        return new PdqPreview(rows, repository, warning);
    }

    /// <summary>
    /// Zählt je Paket, auf wie vielen Rechnern sein Programm installiert ist: aus den Scans von Inventory und, falls
    /// angegeben, aus einer Kopie der PDQ-Inventory-Datenbank. Ein Rechner, den beide kennen, zählt einmal.
    /// </summary>
    public async Task<PdqInstalledCheck> CheckInstalledAsync(IReadOnlyList<PdqImportRow> rows, string? pdqInventoryPath, CancellationToken ct = default)
    {
        var software = new Dictionary<string, HashSet<string>>();
        void Add(string computer, string program)
        {
            var key = PdqSoftware.ComputerKey(computer);
            if (!software.TryGetValue(key, out var set))
                software[key] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.Add(program);
        }

        int fromInventory;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var installed = await db.Software.AsNoTracking().Join(db.Computers, s => s.ComputerId, c => c.Id, (s, c) => new { Computer = c.Name, s.Name }).ToListAsync(ct);
            foreach (var entry in installed)
                Add(entry.Computer, entry.Name);
            fromInventory = installed.Select(e => e.Computer).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        }
        int fromPdq = 0;
        PdqInventoryReader.Result? pdq = null;
        if (pdqInventoryPath is not null)
        {
            pdq = PdqInventoryReader.Read(pdqInventoryPath, L);
            fromPdq = pdq.Software.Count;
            foreach (var (computer, programs) in pdq.Software)
                foreach (var program in programs)
                    Add(computer, program);
        }

        // Wörter je Programmname einmal bilden: es gibt viele Rechner, aber wenige verschiedene Programme.
        var byProgram = new Dictionary<string, (HashSet<string> Words, HashSet<string> Computers)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (computer, programs) in software)
            foreach (var program in programs)
            {
                if (!byProgram.TryGetValue(program, out var entry))
                    byProgram[program] = entry = (PdqSoftware.Words(program), []);
                entry.Computers.Add(computer);
            }

        foreach (var row in rows)
        {
            row.InstalledPrograms = [];
            row.InstalledOn = null;
            if (!row.Checkable)
                continue;
            var words = PdqSoftware.Words(row.Item.Package.Name);
            var hits = byProgram.Where(p => PdqSoftware.Matches(words, p.Value.Words)).ToList();
            row.InstalledOn = hits.SelectMany(h => h.Value.Computers).Distinct().Count();
            row.InstalledPrograms = [.. hits.Select(h => (h.Key, h.Value.Computers.Count)).OrderByDescending(h => h.Item2).Take(10)];
        }
        return new PdqInstalledCheck(software.Count, fromInventory, fromPdq, pdq?.LastScanUtc, pdq?.Warning);
    }

    /// <summary>"Name (2)", "Name (3)" … bis der Name frei ist.</summary>
    public static string UniqueName(string name, IReadOnlySet<string> taken)
    {
        var candidate = name;
        for (var i = 2; taken.Contains(candidate); i++)
            candidate = $"{name} ({i})";
        return candidate;
    }

    private async Task SuggestCatalogAsync(List<PdqImportRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
            return;
        List<CatalogEntry> known;
        try
        {
            known = [.. (await catalog.ListAsync(ct)).Select(i => i.Entry)];
        }
        catch (Exception e) when (e is RemoteException or HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            // Ohne erreichbare Bibliothek wird normal importiert.
            return;
        }
        foreach (var row in rows)
        {
            var words = Words(row.Item.Package.Name);
            if (Key(string.Concat(words)).Length < 3)
                continue;
            var candidates = known;
            try
            {
                candidates = [.. known, .. (await catalog.SearchAsync(string.Join(' ', words), 20, ct)).Select(i => i.Entry)];
            }
            catch (Exception e) when (e is RemoteException or HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
            {
            }
            // Nur gleiche Namen nach dem Bereinigen: "WinRAR Lizenz" ist kein WinRAR-Installer, "Java 10" kein "Java 8".
            row.CatalogMatch = candidates.FirstOrDefault(e => SameProgram(row.Item.Package.Name, e.Name));
            row.UseCatalog = row.CatalogMatch is not null;
        }
    }

    /// <summary>Gleicher Programmname, abgesehen von Version, Klammerzusätzen und Zusätzen wie "64bit" oder "Enterprise".</summary>
    public static bool SameProgram(string pdqName, string catalogName) =>
        Key(string.Concat(Words(pdqName))) is { Length: >= 3 } key && key == Key(string.Concat(Words(catalogName)));

    private static readonly HashSet<string> NoiseWords = new(["x64", "x86", "64bit", "32bit", "64-bit", "32-bit", "enterprise", "for", "business", "app", "client"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Name ohne Klammerzusätze, Versionsnummern (1.2, 26.003.22110) und Zusätze wie "64bit" oder "Enterprise".</summary>
    private static List<string> Words(string name) =>
        [.. Regex.Replace(name, @"\(.*?\)", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !Regex.IsMatch(w, @"^v?\d+(\.\d+)+$") && !NoiseWords.Contains(w))];

    private static string Key(string name) => new([.. name.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    /// <summary>Legt die gewählten Pakete an. Eingebettete Pakete entstehen vor denen, die sie einbetten.</summary>
    public async Task<PdqImportResult> ImportAsync(IReadOnlyList<PdqImportRow> rows, AuditActor actor, CancellationToken ct = default)
    {
        var ids = new Dictionary<PdqImportItem, int>();
        var byItem = rows.ToDictionary(r => r.Item);
        var done = new HashSet<PdqImportRow>();
        var errors = new List<string>();
        int created = 0, replaced = 0, fromLibrary = 0, skipped = 0;

        async Task ImportRowAsync(PdqImportRow row, HashSet<PdqImportRow> path)
        {
            if (done.Contains(row) || !path.Add(row))
                return;
            foreach (var nested in row.Item.Nested)
                if (nested.Target is { } target && byItem.TryGetValue(target, out var targetRow))
                    await ImportRowAsync(targetRow, path);
            path.Remove(row);
            done.Add(row);

            if (!row.Selected || (row.HasConflict && row.Action == PdqConflict.Skip))
            {
                // Ein übersprungenes Paket mit gleichnamigem Bestand: Einbettungen zeigen auf den Bestand.
                if (row.Selected && row.Existing is not null)
                    ids[row.Item] = row.Existing.Id;
                skipped++;
                return;
            }
            try
            {
                if (row.UseCatalog && row.CatalogMatch is { } entry)
                {
                    await using var db = await dbFactory.CreateDbContextAsync(ct);
                    var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.CatalogId == entry.Id, ct)
                                  ?? await catalog.ImportAsync(entry.Id, autoUpdate: false, createCollection: false, actor, ct: ct);
                    ids[row.Item] = package.Id;
                    fromLibrary++;
                    return;
                }

                var draft = new Package { Name = row.Name, Version = row.Item.Package.Version, Description = row.Item.Package.Description, Folder = row.Item.Folder };
                for (var i = 0; i < row.Item.Package.Steps.Count; i++)
                {
                    var step = row.Item.Package.Steps[i];
                    var nested = row.Item.Nested.FirstOrDefault(n => n.StepIndex == i);
                    if (nested is null)
                        draft.Steps.Add(new PackageStep { Definition = step.Definition });
                    else if (nested.Target is { } target && ids.TryGetValue(target, out var targetId))
                        draft.Steps.Add(new PackageStep { Definition = step.Definition, NestedPackageId = targetId });
                    else
                        errors.Add(L["{0}: nested package \"{1}\" was not imported; the step is dropped.", row.Name, nested.Path]);
                }

                if (row.HasConflict && row.Action == PdqConflict.Replace && row.Existing is not null)
                {
                    await packages.ReplaceAsync(row.Existing.Id, draft, ct);
                    ids[row.Item] = row.Existing.Id;
                    await CopyFilesAsync(row, row.Existing.Id, errors, ct);
                    replaced++;
                    return;
                }
                var newPackage = await packages.SaveAsync(null, row.Name, draft.Version, draft.Description, ct);
                ids[row.Item] = newPackage.Id;
                await packages.SetFolderAsync(newPackage.Id, draft.Folder, ct);
                foreach (var step in draft.Steps)
                    await packages.SaveStepAsync(newPackage.Id, null, step.Definition, step.NestedPackageId, ct);
                await CopyFilesAsync(row, newPackage.Id, errors, ct);
                created++;
            }
            catch (Exception e) when (e is InvalidOperationException or DbUpdateException or RemoteException or HttpRequestException or IOException)
            {
                errors.Add($"{row.Name}: {e.Message}");
            }
        }

        foreach (var row in rows)
            await ImportRowAsync(row, []);
        return new PdqImportResult(created, replaced, fromLibrary, skipped, errors);
    }

    /// <summary>Der Server liest das PDQ-Repository mit seinem eigenen Konto; eine fehlende Datei wird gemeldet, der Rest kopiert.</summary>
    private async Task CopyFilesAsync(PdqImportRow row, int packageId, List<string> errors, CancellationToken ct)
    {
        foreach (var file in row.Item.Files)
        {
            var source = file.Source.Replace('\\', Path.DirectorySeparatorChar);
            try
            {
                var files = file.Directory
                    ? Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Select(f => (Path: f, Relative: file.RelativePath + "\\" + Path.GetRelativePath(source, f).Replace('/', '\\')))
                    : [(Path: source, Relative: file.RelativePath)];
                foreach (var (path, relative) in files)
                {
                    await using var stream = File.OpenRead(path);
                    await packages.Repository.SaveAsync(packageId, relative, stream, ct);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                errors.Add(L["{0}: {1} could not be copied: {2}", row.Name, file.Source, e.Message]);
            }
        }
    }
}
