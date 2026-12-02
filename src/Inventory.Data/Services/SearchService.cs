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
    // Ein Verweis statt eines Tupels: das Ersetzen ist so auch bei gleichzeitigen Suchen atomar.
    private Cached<List<SoftwareGroup>>? _software;
    private Cached<List<UpdateEntry>>? _updates;

    private sealed record Cached<T>(DateTimeOffset Until, T Value);

    private sealed record UpdateEntry(string Key, string Title, string? KbIds, int Computers);

    /// <param name="kinds">Nur diese Arten; null = alle.</param>
    /// <param name="perKind">Höchstens so viele Treffer je Art; die Gesamtzahl steht in <see cref="SearchGroup.Total"/>.</param>
    /// <returns>Nur Arten mit Treffern, in der Reihenfolge von <see cref="SearchKind"/>.</returns>
    public async Task<List<SearchGroup>> SearchAsync(string? query, IReadOnlyCollection<SearchKind>? kinds = null, int perKind = 5, CancellationToken ct = default)
    {
        query = query?.Trim() ?? "";
        if (query.Length < MinLength || SearchTerms.Parse(query) is not { } terms)
            return [];
        bool Wanted(SearchKind kind) => kinds is null || kinds.Contains(kind);
        var groups = new List<SearchGroup>();
        void Add(SearchKind kind, IEnumerable<SearchHit> hits)
        {
            // Stabil sortiert: bei gleichem Rang bleibt die Reihenfolge der Quelle (alphabetisch, Bereitstellungen neueste zuerst).
            var all = hits.OrderBy(h => Rank(h.Title, query, terms)).ToList();
            if (all.Count > 0)
                groups.Add(new SearchGroup(kind, all.Count, all.Take(Math.Max(perKind, 1)).ToList()));
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (Wanted(SearchKind.Computer))
            Add(SearchKind.Computer, await ComputersAsync(db, terms, ct));
        if (Wanted(SearchKind.Device))
            Add(SearchKind.Device, await DevicesAsync(db, terms, ct));
        if (Wanted(SearchKind.Subnet))
            Add(SearchKind.Subnet, await SubnetsAsync(db, terms, ct));
        if (Wanted(SearchKind.Software))
            Add(SearchKind.Software, (await SoftwareAsync(ct))
                .Where(g => Find(terms, [(null, g.Name), (null, g.Publisher), .. g.Versions.Select(v => ("Version", v.Version))], out _))
                .Select(g => new SearchHit(SearchKind.Software, null, g.Name, Join(g.Publisher, L["{0} computers", g.Computers]),
                    $"software?q={Uri.EscapeDataString(g.Name)}")));
        if (Wanted(SearchKind.Update))
            Add(SearchKind.Update, (await UpdatesAsync(db, ct))
                .Where(u => Find(terms, [(null, u.Title), (null, u.KbIds)], out _))
                .Select(u => new SearchHit(SearchKind.Update, null, u.Title, Join(u.KbIds, L["{0} computers", u.Computers]), $"updates?kb={Uri.EscapeDataString(u.Key)}")));
        if (Wanted(SearchKind.Package))
            Add(SearchKind.Package, Matching(await db.Packages.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct), terms,
                p => [(null, p.Name), (null, p.Version), ("Description", p.Description)],
                (p, match) => new SearchHit(SearchKind.Package, p.Id, p.Name, p.Version, $"packages/{p.Id}", match)));
        if (Wanted(SearchKind.Deployment))
        {
            var deployments = await db.Deployments.AsNoTracking().OrderByDescending(d => d.CreatedUtc)
                .Select(d => new { d.Id, d.PackageName, d.PackageVersion, d.CreatedUtc, d.StopReason }).ToListAsync(ct);
            Add(SearchKind.Deployment, Matching(deployments, terms,
                d => [(null, d.PackageName), (null, d.PackageVersion), (null, $"#{d.Id}"), ("Reason", d.StopReason)],
                (d, match) => new SearchHit(SearchKind.Deployment, d.Id, Join(d.PackageName, d.PackageVersion, " ")!, $"#{d.Id}", $"deployments/{d.Id}", match, d.CreatedUtc)));
        }
        if (Wanted(SearchKind.Collection))
            Add(SearchKind.Collection, Matching(await db.Collections.AsNoTracking().OrderBy(c => c.Name).Select(c => new { c.Id, c.Name, c.Description, c.IsDynamic }).ToListAsync(ct), terms,
                c => [(null, c.Name), ("Description", c.Description)],
                (c, match) => new SearchHit(SearchKind.Collection, c.Id, c.Name, c.IsDynamic ? L["Dynamic collection"] : L["Static collection"], $"computers?collection={c.Id}", match)));
        if (Wanted(SearchKind.Report))
            Add(SearchKind.Report, Matching(await db.Reports.AsNoTracking().OrderBy(r => r.Name).Select(r => new { r.Id, r.Name, r.Description }).ToListAsync(ct), terms,
                r => [(null, r.Name), (null, r.Description)],
                (r, match) => new SearchHit(SearchKind.Report, r.Id, r.Name, r.Description, $"reports/{r.Id}", match)));
        if (Wanted(SearchKind.Schedule))
            Add(SearchKind.Schedule, Matching(await db.Schedules.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name, s.Enabled }).ToListAsync(ct), terms,
                s => [(null, s.Name)],
                (s, match) => new SearchHit(SearchKind.Schedule, s.Id, s.Name, s.Enabled ? null : L["disabled"], "schedules", match)));
        if (Wanted(SearchKind.Licence))
            Add(SearchKind.Licence, Matching(await db.SoftwareLicenses.AsNoTracking().OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, l.Pattern, l.Notes }).ToListAsync(ct), terms,
                l => [(null, l.Name), ("Software", l.Pattern), ("Notes", l.Notes)],
                (l, match) => new SearchHit(SearchKind.Licence, l.Id, l.Name, null, "licenses", match)));
        if (Wanted(SearchKind.VirtualHost))
            Add(SearchKind.VirtualHost, Matching(await db.HypervisorHosts.AsNoTracking().OrderBy(h => h.Name).Select(h => new { h.Id, h.Name, h.Cluster, h.Model }).ToListAsync(ct), terms,
                h => [(null, h.Name), (null, h.Cluster), ("Model", h.Model)],
                (h, match) => new SearchHit(SearchKind.VirtualHost, h.Id, h.Name, h.Cluster, "virtualization", match)));
        if (Wanted(SearchKind.LogSource))
            Add(SearchKind.LogSource, Matching(await db.LogSources.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct), terms,
                s => [(null, s.Name), (null, s.Description), .. s.Paths.Select(p => ("Paths", p))],
                (s, match) => new SearchHit(SearchKind.LogSource, s.Id, s.Name, s.Description, "log-sources", match)));
        return groups;
    }

    private async Task<IEnumerable<SearchHit>> ComputersAsync(InventoryDbContext db, SearchTerms terms, CancellationToken ct)
    {
        var computers = await db.Computers.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        // Die Adressen aller Netzwerkkarten, damit auch die zweite IP eines Servers ihn findet.
        var adapters = (await db.NetworkAdapters.AsNoTracking().Where(a => a.IpAddresses != null).Select(a => new { a.ComputerId, a.IpAddresses }).ToListAsync(ct))
            .GroupBy(a => a.ComputerId)
            .ToDictionary(g => g.Key, g => g.SelectMany(a => a.IpAddresses!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct().ToList());
        var custom = customValues.Fields.Count > 0 ? await customValues.AllAsync(ct) : [];
        var hits = new List<SearchHit>();
        foreach (var computer in computers)
        {
            if (!ComputerSearch.Matches(computer, terms, custom.GetValueOrDefault(computer.Id), out var hit, adapters.GetValueOrDefault(computer.Id)))
                continue;
            var info = ComputerInfo.From(computer);
            string?[] shown = [info.IpAddress, info.LoggedOnUser ?? info.PrimaryUser, info.DirectoryOu];
            string? match = null;
            if (hit is not null && !shown.Contains(hit.Value, StringComparer.OrdinalIgnoreCase))
                match = $"{(hit.Custom ? customValues.Fields.FirstOrDefault(f => f.Key == hit.Label)?.Title ?? hit.Label : L[hit.Label].Value)}: {hit.Value}";
            hits.Add(new SearchHit(SearchKind.Computer, computer.Id, computer.Name, Join(shown), $"computers/{computer.Id}", match));
        }
        return hits;
    }

    private async Task<IEnumerable<SearchHit>> DevicesAsync(InventoryDbContext db, SearchTerms terms, CancellationToken ct)
    {
        var devices = await db.NetworkDevices.AsNoTracking().ToListAsync(ct);
        return Matching(devices.OrderBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase), terms,
            d => [(null, d.DisplayName), (null, d.IpAddress), (null, d.Manufacturer), (null, d.Model), ("MAC address", d.MacAddress), ("Discovered name", d.DiscoveredName),
                ("Reverse DNS", d.ReverseName), ("Name", d.WindowsName), ("Serial number", d.SerialNumber), ("Location", d.SysLocation), ("Contact", d.SysContact),
                ("Firmware", d.Firmware), .. Addresses(d.InterfaceAddresses).Select(a => ("IP address", a))],
            (d, match) => new SearchHit(SearchKind.Device, d.Id, d.DisplayName, Join(d.IpAddress, Join(d.Manufacturer, d.Model, " ")), $"devices/{d.Id}", match));
    }

    /// <summary>Subnetze nach Name, Netz, VLAN und Notiz, nach reservierten Adressen und nach einer IP, die im Netz liegt.</summary>
    private async Task<IEnumerable<SearchHit>> SubnetsAsync(InventoryDbContext db, SearchTerms terms, CancellationToken ct)
    {
        var subnets = await db.IpSubnets.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        var reservations = (await db.IpReservations.AsNoTracking().Select(r => new { r.SubnetId, r.Address, r.Note, r.ReservedBy }).ToListAsync(ct))
            .ToLookup(r => r.SubnetId);
        var hits = new List<SearchHit>();
        foreach (var subnet in subnets)
        {
            List<(string?, string?)> values = [(null, subnet.Name), (null, subnet.Cidr), (null, subnet.Vlan is { } vlan ? $"VLAN {vlan}" : null),
                ("Gateway", subnet.Gateway), ("Notes", subnet.Notes)];
            foreach (var r in reservations[subnet.Id])
                values.AddRange([("Reserved", r.Address), ("Reserved", r.Note), ("Reserved", r.ReservedBy)]);
            string? Inside(string term) => IpRanges.IsUsable(term) && IpRanges.Contains(subnet.Cidr, term) ? L["Contains {0}", term] : null;
            if (Find(terms, values, out var match, Inside))
                hits.Add(new SearchHit(SearchKind.Subnet, subnet.Id, subnet.Name, Join(subnet.Cidr, subnet.Vlan is { } v ? $"VLAN {v}" : null), $"ip-addresses/{subnet.Id}", match));
        }
        return hits;
    }

    private async Task<List<SoftwareGroup>> SoftwareAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (_software is { } cached && cached.Until > now)
            return cached.Value;
        var groups = await reports.SoftwareGroupsAsync(ct);
        _software = new(now + CacheTime, groups);
        return groups;
    }

    private async Task<List<UpdateEntry>> UpdatesAsync(InventoryDbContext db, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (_updates is { } cached && cached.Until > now)
            return cached.Value;
        var rows = await db.PendingUpdates.AsNoTracking().Select(u => new { u.Key, u.Title, u.KbIds, u.ComputerId }).ToListAsync(ct);
        var updates = rows.GroupBy(u => u.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new UpdateEntry(g.Key, g.First().Title, g.Select(u => u.KbIds).FirstOrDefault(k => k is not null), g.Select(u => u.ComputerId).Distinct().Count()))
            .OrderBy(u => u.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _updates = new(now + CacheTime, updates);
        return updates;
    }

    private IEnumerable<SearchHit> Matching<T>(IEnumerable<T> items, SearchTerms terms, Func<T, IReadOnlyList<(string? Label, string? Value)>> values, Func<T, string?, SearchHit> hit)
    {
        foreach (var item in items)
            if (Find(terms, values(item), out var match))
                yield return hit(item, match);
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
