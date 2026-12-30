using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>Arten von Treffern der globalen Suche, in der Reihenfolge der Anzeige.</summary>
public enum SearchKind
{
    Computer,
    Device,
    Subnet,
    Software,
    Update,
    Package,
    Deployment,
    Collection,
    Report,
    Schedule,
    Licence,
    VirtualHost,
    LogSource,
}

/// <summary>Ein Treffer der globalen Suche.</summary>
/// <param name="Subtitle">Kurzinfo zum Erkennen, z. B. "10.0.1.5 · CORP\max · Clients/Laptops".</param>
/// <param name="Match">Warum der Eintrag passt, wenn Titel und Kurzinfo es nicht zeigen, z. B. "Seriennummer: ABC123".</param>
/// <param name="Utc">Zeitpunkt (bei Bereitstellungen), für die Anzeige in der Zeitzone des Benutzers.</param>
public sealed record SearchHit(SearchKind Kind, int? Id, string Title, string? Subtitle, string Href, string? Match = null, DateTime? Utc = null);

/// <summary>Die Treffer einer Art: die ersten, dazu die Gesamtzahl.</summary>
public sealed record SearchGroup(SearchKind Kind, int Total, List<SearchHit> Hits);

/// <summary>
/// Die globale Suche über alles, was die Oberfläche zeigt: Rechner (mit derselben Suche wie die Rechnerliste), Geräte,
/// Subnetze (auch über eine IP darin), Software, Updates, Pakete, Bereitstellungen, Sammlungen, Berichte, Zeitpläne,
/// Lizenzen, Virtualisierungshosts und Protokollquellen. Begriffe wie bei <see cref="SearchTerms"/>. Welche Arten ein
/// Benutzer sehen darf, entscheidet der Aufrufer.
/// </summary>
public sealed class SearchService(IDbContextFactory<InventoryDbContext> dbFactory, ReportService reports, CustomValueService customValues,
    IStringLocalizer<SharedResource>? localizer = null, TimeProvider? clock = null)
{
    /// <summary>Kürzere Suchtexte liefern nichts: ein einzelnes Zeichen passt auf fast alles.</summary>
    public const int MinLength = 2;

    /// <summary>Software und offene Updates sind teuer zusammenzufassen und ändern sich nur mit Scans: kurz zwischenspeichern.</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(2);

    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    // Verweise statt Tupel: das Ersetzen ist so auch bei gleichzeitigen Suchen atomar.
    private Cached<List<SoftwareGroup>>? _software;
    private Cached<List<UpdateEntry>>? _updates;
    private Cached<Corpus>? _corpus;

    private sealed record Cached<T>(DateTimeOffset At, T Value);

    private sealed record UpdateEntry(string Key, string Title, string? KbIds, int Computers);

    private sealed record ComputerEntry(Computer Computer, List<string>? Addresses, Dictionary<string, string>? Custom);

    /// <summary>
    /// Ein durchsuchbarer Eintrag außer Rechnern. Kurzinfo und Grund entstehen erst beim Suchen, in der Sprache des
    /// Suchenden: der Bestand wird zwischengespeichert und von Benutzern mit verschiedenen Sprachen geteilt.
    /// </summary>
    /// <param name="Values">Durchsuchte Werte; ohne Etikett zeigen Titel oder Kurzinfo sie schon.</param>
    /// <param name="Extra">Prüft einen Begriff, der auf keinen Wert passt, auf andere Weise (IP im Subnetz) und nennt dann den Grund.</param>
    private sealed record Entry(int? Id, string Title, Func<string?> Subtitle, string Href, IReadOnlyList<(string? Label, string? Value)> Values,
        DateTime? Utc = null, Func<string, string?>? Extra = null);

    /// <summary>Alles Durchsuchbare der gewünschten Arten, roh aus der Datenbank.</summary>
    private sealed class Corpus
    {
        public List<ComputerEntry> Computers { get; init; } = [];
        public Dictionary<SearchKind, List<Entry>> Entries { get; } = [];
    }

    /// <param name="kinds">Nur diese Arten; null = alle.</param>
    /// <param name="perKind">Höchstens so viele Treffer je Art; die Gesamtzahl steht in <see cref="SearchGroup.Total"/>.</param>
    /// <param name="maxAge">
    /// Darf der Bestand einer früheren Suche wiederverwendet werden, wenn er höchstens so alt ist? Für die Suche beim
    /// Tippen, die sonst bei jedem Buchstaben alle Tabellen läse. Null = frisch aus der Datenbank.
    /// </param>
    /// <returns>Nur Arten mit Treffern, in der Reihenfolge von <see cref="SearchKind"/>.</returns>
    public async Task<List<SearchGroup>> SearchAsync(string? query, IReadOnlyCollection<SearchKind>? kinds = null, int perKind = 5, TimeSpan? maxAge = null,
        CancellationToken ct = default)
    {
        query = query?.Trim() ?? "";
        if (query.Length < MinLength || SearchTerms.Parse(query) is not { } terms)
            return [];
        var corpus = await CorpusAsync(kinds, maxAge, ct);
        var groups = new List<SearchGroup>();
        foreach (var kind in Enum.GetValues<SearchKind>())
        {
            if (kinds is not null && !kinds.Contains(kind))
                continue;
            var hits = kind == SearchKind.Computer ? Computers(corpus.Computers, terms)
                : corpus.Entries.TryGetValue(kind, out var entries) ? Matching(kind, entries, terms) : [];
            // Stabil sortiert: bei gleichem Rang bleibt die Reihenfolge der Quelle (alphabetisch, Bereitstellungen neueste zuerst).
            var all = hits.OrderBy(h => Rank(h.Title, query, terms)).ToList();
            if (all.Count > 0)
                groups.Add(new SearchGroup(kind, all.Count, all.Take(Math.Max(perKind, 1)).ToList()));
        }
        return groups;
    }

    /// <summary>Gültige Art aus ihrem Namen ("subnet", "virtualHost"); Zahlen gelten nicht.</summary>
    public static bool TryParseKind(string? name, out SearchKind kind)
    {
        foreach (var value in Enum.GetValues<SearchKind>())
            if (string.Equals(value.ToString(), name?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                kind = value;
                return true;
            }
        kind = default;
        return false;
    }

    private async Task<Corpus> CorpusAsync(IReadOnlyCollection<SearchKind>? kinds, TimeSpan? maxAge, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (maxAge is { } age && _corpus is { } cached && now - cached.At <= age)
            return cached.Value;
        // Für die Wiederverwendung alle Arten laden: der nächste Suchende darf vielleicht mehr sehen.
        var corpus = await LoadAsync(maxAge is null ? kinds : null, ct);
        if (maxAge is not null)
            _corpus = new(now, corpus);
        return corpus;
    }

    private async Task<Corpus> LoadAsync(IReadOnlyCollection<SearchKind>? kinds, CancellationToken ct)
    {
        bool Wanted(SearchKind kind) => kinds is null || kinds.Contains(kind);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var corpus = new Corpus { Computers = Wanted(SearchKind.Computer) ? await ComputersAsync(db, ct) : [] };
        void Add(SearchKind kind, IEnumerable<Entry> entries) => corpus.Entries[kind] = [.. entries];

        if (Wanted(SearchKind.Device))
            Add(SearchKind.Device, (await db.NetworkDevices.AsNoTracking().ToListAsync(ct)).OrderBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(d => new Entry(d.Id, d.DisplayName, () => Join(d.IpAddress, Join(d.Manufacturer, d.ModelText, " ")), $"devices/{d.Id}",
                    [(null, d.DisplayName), (null, d.IpAddress), (null, d.Manufacturer), (null, d.Model), ("Product number", d.PartNumber), ("MAC address", d.MacAddress),
                        ("Discovered name", d.DiscoveredName), ("Reverse DNS", d.ReverseName), ("Name", d.WindowsName), ("Serial number", d.SerialNumber),
                        ("Location", d.SysLocation), ("Contact", d.SysContact), ("Firmware", d.Firmware), ("Inventory number", d.InventoryNumber),
                        .. Addresses(d.InterfaceAddresses).Select(a => ("IP address", a))])));
        if (Wanted(SearchKind.Subnet))
            Add(SearchKind.Subnet, await SubnetsAsync(db, ct));
        if (Wanted(SearchKind.Software))
            Add(SearchKind.Software, (await SoftwareAsync(ct)).Select(g => new Entry(null, g.Name, () => Join(g.Publisher, L["{0} computers", g.Computers]),
                $"software?q={Uri.EscapeDataString(g.Name)}", [(null, g.Name), (null, g.Publisher), .. g.Versions.Select(v => ("Version", v.Version))])));
        if (Wanted(SearchKind.Update))
            Add(SearchKind.Update, (await UpdatesAsync(db, ct)).Select(u => new Entry(null, u.Title, () => Join(u.KbIds, L["{0} computers", u.Computers]),
                $"updates?kb={Uri.EscapeDataString(u.Key)}", [(null, u.Title), (null, u.KbIds)])));
        if (Wanted(SearchKind.Package))
            Add(SearchKind.Package, (await db.Packages.AsNoTracking().OrderBy(p => p.Name).Select(p => new { p.Id, p.Name, p.Version, p.Description }).ToListAsync(ct))
                .Select(p => new Entry(p.Id, p.Name, () => p.Version, $"packages/{p.Id}", [(null, p.Name), (null, p.Version), ("Description", p.Description)])));
        if (Wanted(SearchKind.Deployment))
            Add(SearchKind.Deployment, (await db.Deployments.AsNoTracking().OrderByDescending(d => d.CreatedUtc)
                    .Select(d => new { d.Id, d.PackageName, d.PackageVersion, d.CreatedUtc, d.StopReason }).ToListAsync(ct))
                .Select(d => new Entry(d.Id, Join(d.PackageName, d.PackageVersion, " ")!, () => $"#{d.Id}", $"deployments/{d.Id}",
                    [(null, d.PackageName), (null, d.PackageVersion), (null, $"#{d.Id}"), ("Reason", d.StopReason)], d.CreatedUtc)));
        if (Wanted(SearchKind.Collection))
            Add(SearchKind.Collection, (await db.Collections.AsNoTracking().OrderBy(c => c.Name).Select(c => new { c.Id, c.Name, c.Description, c.IsDynamic }).ToListAsync(ct))
                .Select(c => new Entry(c.Id, c.Name, () => c.IsDynamic ? L["Dynamic collection"] : L["Static collection"], $"computers?collection={c.Id}",
                    [(null, c.Name), ("Description", c.Description)])));
        if (Wanted(SearchKind.Report))
            Add(SearchKind.Report, (await db.Reports.AsNoTracking().OrderBy(r => r.Name).Select(r => new { r.Id, r.Name, r.Description }).ToListAsync(ct))
                .Select(r => new Entry(r.Id, r.Name, () => r.Description, $"reports/{r.Id}", [(null, r.Name), (null, r.Description)])));
        if (Wanted(SearchKind.Schedule))
            Add(SearchKind.Schedule, (await db.Schedules.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name, s.Enabled }).ToListAsync(ct))
                .Select(s => new Entry(s.Id, s.Name, () => s.Enabled ? null : L["disabled"], "schedules", [(null, s.Name)])));
        if (Wanted(SearchKind.Licence))
            Add(SearchKind.Licence, (await db.SoftwareLicenses.AsNoTracking().OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, l.Pattern, l.Notes }).ToListAsync(ct))
                .Select(l => new Entry(l.Id, l.Name, () => null, "licenses", [(null, l.Name), ("Software", l.Pattern), ("Notes", l.Notes)])));
        if (Wanted(SearchKind.VirtualHost))
            Add(SearchKind.VirtualHost, (await db.HypervisorHosts.AsNoTracking().OrderBy(h => h.Name).Select(h => new { h.Id, h.Name, h.Cluster, h.Model }).ToListAsync(ct))
                .Select(h => new Entry(h.Id, h.Name, () => h.Cluster, "virtualization", [(null, h.Name), (null, h.Cluster), ("Model", h.Model)])));
        if (Wanted(SearchKind.LogSource))
            Add(SearchKind.LogSource, (await db.LogSources.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct))
                .Select(s => new Entry(s.Id, s.Name, () => s.Description, "log-sources", [(null, s.Name), (null, s.Description), .. s.Paths.Select(p => ("Paths", p))])));
        return corpus;
    }

    private async Task<List<ComputerEntry>> ComputersAsync(InventoryDbContext db, CancellationToken ct)
    {
        var computers = await db.Computers.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        // Die Adressen aller Netzwerkkarten, damit auch die zweite IP eines Servers ihn findet.
        var adapters = (await db.NetworkAdapters.AsNoTracking().Where(a => a.IpAddresses != null).Select(a => new { a.ComputerId, a.IpAddresses }).ToListAsync(ct))
            .GroupBy(a => a.ComputerId)
            .ToDictionary(g => g.Key, g => g.SelectMany(a => a.IpAddresses!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct().ToList());
        var custom = customValues.Fields.Count > 0 ? await customValues.AllAsync(ct) : [];
        return [.. computers.Select(c => new ComputerEntry(c, adapters.GetValueOrDefault(c.Id), custom.GetValueOrDefault(c.Id)))];
    }

    private IEnumerable<SearchHit> Computers(List<ComputerEntry> computers, SearchTerms terms)
    {
        foreach (var (computer, addresses, custom) in computers)
        {
            if (!ComputerSearch.Matches(computer, terms, custom, out var hit, addresses))
                continue;
            var info = ComputerInfo.From(computer);
            string?[] shown = [info.IpAddress, info.LoggedOnUser ?? info.PrimaryUser, info.DirectoryOu];
            string? match = null;
            if (hit is not null && !shown.Contains(hit.Value, StringComparer.OrdinalIgnoreCase))
                match = $"{(hit.Custom ? customValues.Fields.FirstOrDefault(f => f.Key == hit.Label)?.Title ?? hit.Label : L[hit.Label].Value)}: {hit.Value}";
            yield return new SearchHit(SearchKind.Computer, computer.Id, computer.Name, Join(shown), $"computers/{computer.Id}", match);
        }
    }

    /// <summary>Subnetze nach Name, Netz, VLAN und Notiz, nach reservierten Adressen und nach einer IP, die im Netz liegt.</summary>
    private async Task<IEnumerable<Entry>> SubnetsAsync(InventoryDbContext db, CancellationToken ct)
    {
        var subnets = await db.IpSubnets.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        var reservations = (await db.IpReservations.AsNoTracking().Select(r => new { r.SubnetId, r.Address, r.Note, r.ReservedBy }).ToListAsync(ct))
            .ToLookup(r => r.SubnetId);
        return subnets.Select(subnet =>
        {
            var vlan = subnet.Vlan is { } number ? $"VLAN {number}" : null;
            List<(string?, string?)> values = [(null, subnet.Name), (null, subnet.Cidr), (null, vlan), ("Gateway", subnet.Gateway), ("Notes", subnet.Notes)];
            foreach (var r in reservations[subnet.Id])
                values.AddRange([("Reserved", r.Address), ("Reserved", r.Note), ("Reserved", r.ReservedBy)]);
            return new Entry(subnet.Id, subnet.Name, () => Join(subnet.Cidr, vlan), $"ip-addresses/{subnet.Id}", values,
                Extra: term => IpRanges.IsUsable(term) && IpRanges.Contains(subnet.Cidr, term) ? L["Contains {0}", term] : null);
        });
    }

    private async Task<List<SoftwareGroup>> SoftwareAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (_software is { } cached && now - cached.At < CacheTime)
            return cached.Value;
        var groups = await reports.SoftwareGroupsAsync(ct);
        _software = new(now, groups);
        return groups;
    }

    private async Task<List<UpdateEntry>> UpdatesAsync(InventoryDbContext db, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (_updates is { } cached && now - cached.At < CacheTime)
            return cached.Value;
        var rows = await db.PendingUpdates.AsNoTracking().Select(u => new { u.Key, u.Title, u.KbIds, u.ComputerId }).ToListAsync(ct);
        var updates = rows.GroupBy(u => u.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new UpdateEntry(g.Key, g.First().Title, g.Select(u => u.KbIds).FirstOrDefault(k => k is not null), g.Select(u => u.ComputerId).Distinct().Count()))
            .OrderBy(u => u.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _updates = new(now, updates);
        return updates;
    }

    private IEnumerable<SearchHit> Matching(SearchKind kind, List<Entry> entries, SearchTerms terms)
    {
        foreach (var entry in entries)
            if (Find(terms, entry.Values, out var match, entry.Extra))
                yield return new SearchHit(kind, entry.Id, entry.Title, entry.Subtitle(), entry.Href, match, entry.Utc);
    }

    /// <summary>
    /// Passt jeder Begriff auf einen der Werte? Werte ohne Etikett zeigt der Treffer schon (Titel, Kurzinfo); traf ein
    /// Begriff nur einen Wert mit Etikett, nennt <paramref name="match"/> ihn ("Seriennummer: …").
    /// </summary>
    /// <param name="extra">Prüft einen Begriff, der auf keinen Wert passt, auf andere Weise; liefert dann den Grund.</param>
    private bool Find(SearchTerms terms, IReadOnlyList<(string? Label, string? Value)> values, out string? match, Func<string, string?>? extra = null)
    {
        match = null;
        for (var i = 0; i < terms.Count; i++)
        {
            var found = false;
            foreach (var (label, value) in values)
            {
                if (!terms.Matches(i, value))
                    continue;
                found = true;
                if (match is null && label is not null)
                    match = $"{L[label]}: {value}";
                break;
            }
            if (!found && extra?.Invoke(terms.Terms[i]) is { } reason)
            {
                found = true;
                match ??= reason;
            }
            if (!found)
            {
                match = null;
                return false;
            }
        }
        return true;
    }

    /// <summary>0 = Titel ist genau der Suchtext, 1 = Titel beginnt damit, 2 = ein Begriff steht im Titel, 3 = sonst.</summary>
    private static int Rank(string title, string query, SearchTerms terms) =>
        title.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0
        : title.StartsWith(query, StringComparison.OrdinalIgnoreCase) || title.StartsWith(terms.Terms[0].Trim('*'), StringComparison.OrdinalIgnoreCase) ? 1
        : Enumerable.Range(0, terms.Count).Any(i => terms.Matches(i, title)) ? 2
        : 3;

    private static IEnumerable<string> Addresses(string? text) =>
        (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(a => a.Split('/')[0]);

    private static string? Join(string? first, string? second, string separator = " · ") => Join([first, second], separator);

    private static string? Join(IEnumerable<string?> parts, string separator = " · ")
    {
        var text = string.Join(separator, parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return text.Length == 0 ? null : text;
    }
}
