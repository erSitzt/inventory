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
    /// <summary>Die Zeile legt ihre PDQ-Schritte an (nicht übersprungen, kein Bibliothekspaket) und braucht dafür ihre eingebetteten Pakete.</summary>
    public bool ImportsPdqSteps => Selected && !(UseCatalog && CatalogMatch is not null) && !(HasConflict && Action == PdqConflict.Skip);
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

/// <param name="Changed">Namen der angelegten und ersetzten Pakete, für das Protokoll.</param>
public sealed record PdqImportResult(int Created, int Replaced, int FromLibrary, int Skipped, List<string> Errors, List<string> Changed);

/// <summary>Liest einen PDQ-Export oder eine Datenbank-Kopie in eine Vorschau und legt die gewählten Pakete an.</summary>
public sealed class PdqImportService(IDbContextFactory<InventoryDbContext> dbFactory, PackageService packages, CatalogService catalog, IStringLocalizer<SharedResource>? localizer = null)
{
    private readonly IStringLocalizer L = localizer ?? PassthroughLocalizer.Instance;
    private const int MaxImportDepth = 32;

    /// <param name="repository">Wert von $(Repository); beim XML-Export nötig, bei der Datenbank ersetzt er deren eigenen Wert.</param>
    /// <param name="copyFiles">Installer aus dem Repository in den Paketordner kopieren statt sie von der Freigabe zu starten.</param>
    public async Task<PdqPreview> ReadAsync(Stream file, string fileName, string? repository, bool copyFiles = false, CancellationToken ct = default)
    {
        List<PdqImportItem> items;
        string? warning = null;
        // Außerhalb von Windows ist \\proc\sys\… nach dem Umwandeln der Trennzeichen ein Pfad auf dem Server selbst, keine Freigabe.
        var copyRefused = copyFiles && !OperatingSystem.IsWindows();
        if (copyRefused)
            copyFiles = false;
        // Nur eine Freigabe (\\server\share) meint überall dasselbe: ein Laufwerks-, Umgebungs- oder relativer Pfad gälte auf
        // jedem Zielrechner bzw. dem Inventory-Server für dessen eigene Platte, nicht für die des PDQ-Servers.
        string? Usable(string? path)
        {
            // \\?\ und \\.\ sind Gerätepfade auf dem lokalen Rechner, keine Freigabe.
            if (path is null || Regex.IsMatch(path, @"^\\\\(?![?.][\\/])[^\\/]+[\\/][^\\/]+"))
                return path;
            warning = string.Join(" ", new[] { warning, L["The repository {0} is not a share path (\\\\server\\share). Enter its share path as $(Repository); until then nothing is copied and $(Repository) stays unresolved.", path].Value }.OfType<string>());
            return null;
        }
        if (Path.GetExtension(fileName).Equals(".db", StringComparison.OrdinalIgnoreCase))
        {
            // SQLite liest nur aus Dateien; die Kopie verschwindet gleich wieder.
            var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
            try
            {
                await using (var copy = PdqDatabaseReader.CreateCopy(path))
                    await file.CopyToAsync(copy, ct);
                var result = PdqDatabaseReader.Read(path, L);
                warning = result.Warning;
                repository = Usable(!string.IsNullOrWhiteSpace(repository) ? repository.Trim()
                    : string.IsNullOrWhiteSpace(result.Repository) ? null : result.Repository.Trim());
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
            repository = Usable(string.IsNullOrWhiteSpace(repository) ? null : repository.Trim());
            items = PdqImporter.Map(PdqImporter.ReadXml(buffer, L), repository, L, copyFiles);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Wie die Spalte (NOCASE): nur A–Z ohne Groß/klein, "Überwachung" und "überwachung" sind verschiedene Pakete.
        var all = await db.Packages.AsNoTracking().ToListAsync(ct);
        var existing = all.ToDictionary(p => NoCase(p.Name));
        var taken = new HashSet<string>(all.Select(p => p.Name), AsciiNoCase.Instance);
        var seen = new HashSet<string>(AsciiNoCase.Instance);
        var nextSuffix = new Dictionary<string, int>(AsciiNoCase.Instance);
        var rows = new List<PdqImportRow>();
        foreach (var item in items.OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
        {
            var name = item.Package.Name.Trim();
            // Auch ein Name, den eine frühere Zeile als Ersatz ("Viewer (2)") bekommen hat, ist vergeben.
            var duplicate = !seen.Add(name) || (!existing.ContainsKey(NoCase(name)) && taken.Contains(name));
            var row = new PdqImportRow { Item = item, Name = name, Existing = existing.GetValueOrDefault(NoCase(name)), DuplicateInImport = duplicate };
            if (row.HasConflict)
                row.Name = UniqueName(name, taken, nextSuffix);
            taken.Add(row.Name);
            rows.Add(row);
        }
        // Bibliothekspakete und eingebettete Pakete (typisch Laufzeiten wie .NET oder VC++) gibt es oft fertig über winget.
        var embedded = items.SelectMany(i => i.Nested).Select(n => n.Target).OfType<PdqImportItem>().ToHashSet();
        await SuggestCatalogAsync(rows.Where(r => r.Item.Library || embedded.Contains(r.Item)).ToList(), ct);
        if (copyFiles && repository is null)
            warning = string.Join(" ", new[] { warning, L["$(Repository) is unknown; installers are not copied."].Value }.OfType<string>());
        if (copyRefused)
            warning = string.Join(" ", new[] { warning, L["Installers are copied only by a server running on Windows; they are started from the share."].Value }.OfType<string>());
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
        // Programme je Wort: ein Paket passt nur zu Programmen, die all seine Wörter haben, also auch sein seltenstes.
        var byWord = new Dictionary<string, List<string>>();
        foreach (var (program, entry) in byProgram)
            foreach (var word in entry.Words)
            {
                if (!byWord.TryGetValue(word, out var list))
                    byWord[word] = list = [];
                list.Add(program);
            }

        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            row.InstalledPrograms = [];
            row.InstalledOn = null;
            // Ohne jede Softwareliste ist "nicht installiert" nicht belegt.
            if (!row.Checkable || software.Count == 0)
                continue;
            var words = PdqSoftware.Words(row.Item.Package.Name);
            // Ein Wort ohne Programm ergibt null und damit keine Kandidaten.
            var candidates = words.Select(w => byWord.GetValueOrDefault(w)).MinBy(l => l?.Count ?? 0) ?? [];
            var hits = candidates.Where(p => PdqSoftware.Matches(words, byProgram[p].Words)).Select(p => (Name: p, byProgram[p].Computers)).ToList();
            row.InstalledOn = hits.SelectMany(h => h.Computers).Distinct().Count();
            row.InstalledPrograms = [.. hits.Select(h => (h.Name, h.Computers.Count)).OrderByDescending(h => h.Item2).Take(10)];
        }
        return new PdqInstalledCheck(software.Count, fromInventory, fromPdq, pdq?.LastScanUtc, pdq?.Warning);
    }

    private static string NoCase(string name) => string.Concat(name.Select(c => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c));

    /// <summary>Namensvergleich wie die Spalte (NOCASE): nur A–Z ohne Groß/klein.</summary>
    private sealed class AsciiNoCase : IEqualityComparer<string>
    {
        public static readonly AsciiNoCase Instance = new();
        public bool Equals(string? x, string? y) => x is null || y is null ? x == y : NoCase(x) == NoCase(y);
        public int GetHashCode(string s) => NoCase(s).GetHashCode(StringComparison.Ordinal);
    }

    /// <summary>"Name (2)", "Name (3)" … bis der Name frei ist.</summary>
    /// <param name="next">Nächste zu prüfende Nummer je Name: viele gleiche Namen fangen so nicht jedes Mal bei 2 an.</param>
    public static string UniqueName(string name, IReadOnlySet<string> taken, Dictionary<string, int>? next = null)
    {
        if (!taken.Contains(name))
            return name;
        var i = next?.GetValueOrDefault(name, 2) ?? 2;
        string candidate;
        while (taken.Contains(candidate = $"{name} ({i})"))
            i++;
        if (next is not null)
            next[name] = i + 1;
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
        IReadOnlyList<CatalogEntry> index = [];
        try
        {
            index = await catalog.IndexAsync(ct);
        }
        catch (Exception e) when (e is RemoteException or HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
        }
        // Einmal nach bereinigtem Namen ordnen; je Zeile ist der Abgleich dann ein Nachschlagen statt einer Suche über den
        // ganzen Index. Die eigene Auswahl zuerst, danach kurze Namen vor langen wie bisher bei der Suche.
        var byKey = new Dictionary<string, CatalogEntry>();
        foreach (var entry in known.Concat(index.OrderBy(e => e.Name.Length).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)))
            if (Key(string.Concat(Words(entry.Name))) is { Length: >= 3 } key)
                byKey.TryAdd(key, entry);
        foreach (var row in rows)
        {
            // Nur gleiche Namen nach dem Bereinigen: "WinRAR Lizenz" ist kein WinRAR-Installer, "Java 10" kein "Java 8".
            // Nur vorgeschlagen, nie vorgewählt: das Bibliothekspaket ersetzt alle PDQ-Schritte, und ohne Versionsnummer sind
            // "Java 8.0" und "Java 10.0" derselbe Name. Ob das passt, entscheidet der Benutzer.
            row.CatalogMatch = Key(string.Concat(Words(row.Item.Package.Name))) is { Length: >= 3 } key ? byKey.GetValueOrDefault(key) : null;
        }
    }

    /// <summary>Gleicher Programmname, abgesehen von Version, Klammerzusätzen und Zusätzen wie "64bit" oder "Enterprise".</summary>
    public static bool SameProgram(string pdqName, string catalogName) =>
        Key(string.Concat(Words(pdqName))) is { Length: >= 3 } key && key == Key(string.Concat(Words(catalogName)));

    private static readonly HashSet<string> NoiseWords = new(["x64", "x86", "64bit", "32bit", "64-bit", "32-bit", "enterprise", "for", "business", "app", "client"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Name ohne Klammern, Versionsnummern (1.2, 26.003.22110) und Zusätze wie "64bit" oder "Enterprise". Der Inhalt einer
    /// Klammer zählt mit: "Firefox (Uninstall)" ist nicht der Firefox-Installer.
    /// </summary>
    private static List<string> Words(string name) =>
        [.. name.Replace('(', ' ').Replace(')', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !Regex.IsMatch(w, @"^v?\d+(\.\d+)+$") && !NoiseWords.Contains(w))];

    // "+" und "#" unterscheiden Programme: Notepad++ ist nicht Notepad, C# nicht C.
    private static string Key(string name) => new([.. name.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is '+' or '#')]);

    /// <summary>Legt die gewählten Pakete an. Eingebettete Pakete entstehen vor denen, die sie einbetten.</summary>
    public async Task<PdqImportResult> ImportAsync(IReadOnlyList<PdqImportRow> rows, AuditActor actor, CancellationToken ct = default)
    {
        var ids = new Dictionary<PdqImportItem, int>();
        var byItem = rows.ToDictionary(r => r.Item);
        var done = new HashSet<PdqImportRow>();
        var errors = new List<string>();
        var replacedTargets = new Dictionary<int, string>();
        var changed = new List<string>();
        int created = 0, replaced = 0, fromLibrary = 0, skipped = 0;

        async Task ImportRowAsync(PdqImportRow row, HashSet<PdqImportRow> path)
        {
            if (done.Contains(row) || !path.Add(row))
                return;
            // Eine lange Kette ohne Zyklus aus einer präparierten Datei soll den Stapel nicht sprengen; tiefer verschachtelt speichert PackageService ohnehin nicht.
            if (path.Count > MaxImportDepth)
            {
                path.Remove(row);
                done.Add(row);
                errors.Add(L["{0}: nested too deeply.", row.Name]);
                return;
            }
            // Mit gewähltem Bibliothekspaket gilt die Konfliktwahl nicht; der Dialog blendet sie dann auch aus.
            var fromCatalog = row.UseCatalog && row.CatalogMatch is not null;
            // Was nicht angelegt wird, braucht seine eingebetteten Pakete nicht vorher: erst prüfen, dann absteigen.
            var skip = !row.Selected || (row.HasConflict && row.Action == PdqConflict.Skip && !fromCatalog);
            if (row.ImportsPdqSteps)
                foreach (var nested in row.Item.Nested)
                    if (nested.Target is { } target && byItem.TryGetValue(target, out var targetRow))
                        await ImportRowAsync(targetRow, path);
            path.Remove(row);
            done.Add(row);

            if (skip)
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
                    var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.CatalogId == entry.Id, ct);
                    if (package is null)
                    {
                        // Nur ein neues Bibliothekspaket kommt in den PDQ-Ordner; ein vorhandenes bleibt, wo es ist.
                        package = await catalog.ImportAsync(entry.Id, autoUpdate: false, createCollection: false, actor, ct: ct);
                        await packages.SetFolderAsync(package.Id, row.Item.Folder, ct);
                    }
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
                    // Zwei Zeilen desselben Namens dürfen nicht nacheinander dasselbe Paket ersetzen; die zweite überschriebe die erste.
                    if (!replacedTargets.TryAdd(row.Existing.Id, row.Item.Path))
                    {
                        errors.Add(L["{0}: {1} already replaces this package; rename or skip one of them.", row.Name, replacedTargets[row.Existing.Id]]);
                        return;
                    }
                    // Die Sperre gilt ab dem neuen Stand bis zum Ende des Kopierens: neue Schritte mit alten Dateien sind nicht freizugeben.
                    // Ohne Aufheben vorab: scheitert das Ersetzen (z. B. an einem Kreis), behält der alte Stand seine Freigabe.
                    // ReplaceAsync hebt sie mit dem neuen Stand zusammen auf.
                    await using (var change = await packages.BeginFileChangeAsync(row.Existing.Id, ct, revokeFirst: false))
                    {
                        // Setzt change.Revoke nach dem Speichern selbst.
                        await packages.ReplaceAsync(row.Existing.Id, draft, row.Existing, change, ct);
                        ids[row.Item] = row.Existing.Id;
                        changed.Add(L["{0} (replaced)", row.Name]);
                        await CopyFilesAsync(row, row.Existing.Id, errors, ct);
                    }
                    replaced++;
                    return;
                }
                // Ein eben angelegtes Bibliothekspaket (oder jemand anderes) kann den Namen inzwischen belegt haben.
                var name = row.Name.Trim();
                await using (var check = await dbFactory.CreateDbContextAsync(ct))
                {
                    // Nur der Name und seine Ersatznamen "Name (n)": über den Index, nicht alle Pakete je Zeile.
                    var prefix = name + " (";
                    var names = (await check.Packages.AsNoTracking().Where(p => p.Name == name || p.Name.StartsWith(prefix)).Select(p => p.Name)
                        .ToListAsync(ct)).ToHashSet(AsciiNoCase.Instance);
                    if (names.Contains(name))
                    {
                        var unique = UniqueName(name, names);
                        errors.Add(L["{0}: the name is taken meanwhile; imported as {1}.", name, unique]);
                        name = unique;
                    }
                }
                // Ein halb angelegtes Paket (erste Schritte, Dateien fehlen noch) ist weder freizugeben noch zu verteilen.
                var (newPackage, filling) = await packages.CreateForFilesAsync(name, draft.Version, draft.Description, ct);
                ids[row.Item] = newPackage.Id;
                changed.Add(name);
                await using (filling)
                {
                    await packages.SetFolderAsync(newPackage.Id, draft.Folder, ct);
                    foreach (var step in draft.Steps)
                        await packages.SaveStepAsync(newPackage.Id, null, step.Definition, step.NestedPackageId, ct);
                    await CopyFilesAsync(row, newPackage.Id, errors, ct);
                }
                created++;
            }
            // KeyNotFoundException: das Paket aus der Vorschau wurde inzwischen gelöscht. DbException: z. B. Datenbank belegt beim Beginn der Transaktion.
            catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or DbUpdateException or System.Data.Common.DbException or RemoteException or HttpRequestException or IOException)
            {
                errors.Add($"{row.Name}: {e.Message}");
            }
        }

        foreach (var row in rows)
            await ImportRowAsync(row, []);
        return new PdqImportResult(created, replaced, fromLibrary, skipped, errors, changed);
    }

    /// <summary>
    /// Der Server liest das PDQ-Repository mit seinem eigenen Konto; eine fehlende Datei wird gemeldet, der Rest kopiert.
    /// Der Aufrufer hält dabei die Sperre aus <see cref="PackageService.BeginFileChangeAsync"/>: wer während des Kopierens
    /// freigibt, gäbe sonst Dateien frei, die er nicht gesehen hat.
    /// </summary>
    private async Task CopyFilesAsync(PdqImportRow row, int packageId, List<string> errors, CancellationToken ct)
    {
        // Zielpfad → Quelle über alle Quellen: ein später kopierter Ordner darf eine schon kopierte Datei (Viewer\settings.mst)
        // nicht überschreiben; dieselbe Datei aus zwei Schritten ist dagegen keine Kollision.
        var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in row.Item.Files)
        {
            var source = file.Source.Replace('\\', Path.DirectorySeparatorChar);
            try
            {
                var files = file.Directory
                    ? Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Select(f => (Path: f, Relative: string.Join('\\', new[] { file.RelativePath, Path.GetRelativePath(source, f).Replace('/', '\\') }.Where(p => p.Length > 0))))
                    : [(Path: source, Relative: file.RelativePath)];
                foreach (var (path, relative) in files)
                {
                    if (written.TryGetValue(relative, out var from))
                    {
                        if (!from.Equals(path, StringComparison.OrdinalIgnoreCase))
                            errors.Add(L["\"{0}\": {1} has the same name as a file of another step and is not copied.", row.Name, path]);
                        continue;
                    }
                    try
                    {
                        await using (var stream = File.OpenRead(path))
                            await packages.Repository.SaveAsync(packageId, relative, stream, ct);
                        written[relative] = path;
                    }
                    // Eine unlesbare Datei in einem Ordner: die übrigen werden trotzdem kopiert. Die alte Kopie dieser einen
                    // entfernt RemoveStale unten, sie gehört nicht zum neuen Stand.
                    catch (Exception e) when (file.Directory && e is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        errors.Add(L["{0}: {1} could not be copied and is missing in the package: {2}", row.Name, path, e.Message]);
                    }
                }
            }
            // ArgumentException: der Paketordner lehnt einen Zielpfad ab; das betrifft nur diese Datei, nicht den ganzen Import.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Eine alte Datei gleichen Namens (beim Ersetzen) fände der neue Schritt sonst und installierte die alte Version.
                // Ordner räumt die Schleife unten auf, wenn alle Quellen geschrieben sind.
                if (!file.Directory)
                    RemoveStale(row, packageId, file, written, errors);
                errors.Add(L["{0}: {1} could not be copied and is missing in the package: {2}", row.Name, file.Source, e.Message]);
            }
        }
        // Beim Ersetzen liegen im Paketordner noch Dateien, die es in der Quelle nicht mehr gibt: ein Ordner-Schritt verteilte sie
        // mit. Erst nach allen Quellen, damit eine Datei, die eine andere Quelle in denselben Ordner schreibt, bleibt.
        foreach (var directory in row.Item.Files.Where(f => f.Directory))
            RemoveStale(row, packageId, directory, written, errors);
        // Ein Installer in einem mitkopierten Ordner, der auf der Freigabe fehlt: die alte Datei im Paketordner liefe sonst weiter.
        foreach (var installer in row.Item.Package.Steps.Select(s => s.Definition).Where(d => d.Type == StepType.Install && d.File is not null).Select(d => d.File!))
            if (!written.ContainsKey(installer) && row.Item.Files.Any(f => f.Directory && installer.StartsWith(f.RelativePath + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                RemoveStale(row, packageId, new PdqFile("", installer, false), written, errors);
                errors.Add(L["{0}: the installer {1} is missing in the copied folder.", row.Name, installer]);
            }
    }

    /// <summary>
    /// Entfernt am Ziel nur, was dieser Import nicht geschrieben hat: gelungene Kopien anderer Quellen bleiben. Was sich nicht
    /// löschen lässt, steht als Fehler in der Liste: das Paket bleibt ohne Freigabe, und vor dem Freigeben ist die Datei zu entfernen.
    /// </summary>
    private void RemoveStale(PdqImportRow row, int packageId, PdqFile file, Dictionary<string, string> written, List<string> errors)
    {
        List<string> stale;
        try
        {
            var prefix = file.RelativePath.Length == 0 ? "" : file.RelativePath + "\\";
            stale = file.Directory
                ? [.. packages.Repository.List(packageId).Select(f => f.RelativePath).Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !written.ContainsKey(f))]
                : written.ContainsKey(file.RelativePath) ? [] : [file.RelativePath];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            errors.Add(L["{0}: old files in {1} could not be checked; check the package folder before approving: {2}", row.Name, file.RelativePath, e.Message]);
            return;
        }
        foreach (var path in stale)
            try
            {
                packages.Repository.Delete(packageId, path);
            }
            // ArgumentException: ungültiger Zielpfad, dann gibt es dort auch keine alte Datei.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                errors.Add(L["{0}: the old file {1} could not be removed; delete it before approving the package: {2}", row.Name, path, e.Message]);
            }
            catch (ArgumentException)
            {
            }
    }
}
