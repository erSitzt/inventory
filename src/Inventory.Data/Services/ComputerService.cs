using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

public sealed class ComputerService(IDbContextFactory<InventoryDbContext> dbFactory, IHostProbe probe, IStringLocalizer<SharedResource>? localizer = null)
{    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;


    private const int MaxParallelProbes = 32;

    public async Task<List<Computer>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Computers.AsNoTracking().Include(c => c.Credential).OrderBy(c => c.Name).ToListAsync(ct);
    }

    public async Task<Computer?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Computers.AsNoTracking().Include(c => c.Credential).FirstOrDefaultAsync(c => c.Id == id, ct);
    }

    /// <summary>Rechner mit allen Inventardaten des letzten Scans.</summary>
    public async Task<Computer?> GetDetailAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Computers.AsNoTracking().AsSplitQuery()
            .Include(c => c.Credential).Include(c => c.Software).Include(c => c.Hotfixes).Include(c => c.Disks)
            .Include(c => c.NetworkAdapters).Include(c => c.Services).Include(c => c.Collections)
            .Include(c => c.LocalUsers).Include(c => c.LocalAdmins).Include(c => c.Apps)
            .Include(c => c.PendingUpdates).Include(c => c.UserProfiles).Include(c => c.MemoryModules).Include(c => c.PhysicalDisks).Include(c => c.Volumes).Include(c => c.Monitors).Include(c => c.Printers)
            .Include(c => c.ServerFeatures).Include(c => c.SqlInstances).Include(c => c.VirtualMachines)
            .Include(c => c.OptionalFeatures).Include(c => c.WslDistros).Include(c => c.PrinterConnections).Include(c => c.UpdatePolicySettings)
            .FirstOrDefaultAsync(c => c.Id == id, ct);
    }

    /// <summary>Die Namen der angegebenen Rechner, z. B. für Verweise auf Host und Gäste.</summary>
    public async Task<Dictionary<int, string>> NamesAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
            return [];
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Computers.Where(c => wanted.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
    }

    /// <summary>
    /// Das Wichtigste zu den angegebenen Rechnern (Infokarte, zweite Zeile in Auswahllisten) in einer Abfrage, ohne die
    /// Inventardaten zu laden. Unbekannte Ids fehlen im Ergebnis.
    /// </summary>
    public async Task<Dictionary<int, ComputerInfo>> InfoAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
            return [];
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Computers.AsNoTracking().Where(c => wanted.Contains(c.Id))
            .Select(c => new
            {
                c.Id, c.Name, c.DnsName, c.IpAddress, c.LoggedOnUser, c.PrimaryUser, c.DirectoryPath, c.OsName, c.OsRelease, c.Model,
                c.IsOnline, HasAgent = c.AgentKeyHash != null, c.LastSeenUtc, c.AgentLastSeenUtc,
            })
            .ToListAsync(ct);
        // Die OU-Schreibweise und das letzte Lebenszeichen rechnet die Anwendung, nicht die Datenbank.
        return rows.ToDictionary(r => r.Id, r => new ComputerInfo(r.Id, r.Name, r.DnsName, r.IpAddress, r.LoggedOnUser, r.PrimaryUser,
            DirectoryNames.Path(r.DirectoryPath), r.OsName, r.OsRelease, r.Model, r.IsOnline, r.HasAgent,
            new[] { r.LastSeenUtc, r.AgentLastSeenUtc }.Max()));
    }

    /// <summary>Die virtuellen Maschinen, die einem Host zugeordnet sind (auch ohne Eintrag in seiner eigenen VM-Liste).</summary>
    public async Task<List<Computer>> GuestsAsync(int hostId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Computers.AsNoTracking().Where(c => c.HostComputerId == hostId).OrderBy(c => c.Name).ToListAsync(ct);
    }

    /// <summary>Legt alle noch unbekannten Rechner aus dem Text an und liefert die neu angelegten.</summary>
    public Task<List<Computer>> ImportAsync(string? text, CancellationToken ct = default) =>
        ImportAsync(ComputerNames.Parse(text), ct);

    /// <summary>Legt die Rechner an, die es noch nicht gibt; Namen, die <see cref="ComputerNames.IsValid"/> nicht erfüllen, werden übergangen.</summary>
    public async Task<List<Computer>> ImportAsync(IEnumerable<string> names, CancellationToken ct = default)
    {
        var valid = names.Where(ComputerNames.IsValid).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (valid.Count == 0)
            return [];

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var existing = (await db.Computers.Select(c => c.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = valid.Where(n => !existing.Contains(n)).Select(n => new Computer { Name = n }).ToList();
        db.Computers.AddRange(added);
        await db.SaveChangesAsync(ct);
        return added;
    }

    public async Task UpdateAsync(int id, string? description, TransportKind? transport, int? credentialId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.Computers.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Computer {0} not found", id]);
        computer.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        computer.Transport = transport;
        computer.CredentialId = credentialId;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Setzt die Zugangsdaten mehrerer Rechner auf einmal; null = wieder die Standard-Zugangsdaten.</summary>
    /// <returns>Die Namen der Rechner, bei denen sich etwas geändert hat; wer die Zugangsdaten schon hatte, fehlt.</returns>
    /// <exception cref="KeyNotFoundException">Die Zugangsdaten gibt es nicht (mehr); dann ändert sich nichts.</exception>
    public async Task<List<string>> SetCredentialAsync(IReadOnlyCollection<int> ids, int? credentialId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (credentialId is { } id && !await db.Credentials.AnyAsync(c => c.Id == id, ct))
            throw new KeyNotFoundException(L["The chosen credentials no longer exist."]);
        var targets = await db.Computers.Where(c => ids.Contains(c.Id) && c.CredentialId != credentialId)
            .Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        var targetIds = targets.Select(t => t.Id).ToList();
        // Prüfen und Ändern in einer Anweisung: Werden die Zugangsdaten gerade gelöscht, ändert sie nichts, statt an der
        // Fremdschlüsselprüfung zu scheitern.
        var changed = await db.Computers
            .Where(c => targetIds.Contains(c.Id) && (credentialId == null || db.Credentials.Any(x => x.Id == credentialId)))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CredentialId, credentialId), ct);
        // Die Bedingung gilt für alle Zeilen der Anweisung gleich: Nichts geändert und die Zugangsdaten fehlen, dann hat
        // das Löschen gewonnen. Wurde etwas geändert, gilt die Änderung, auch wenn danach gelöscht wird.
        if (changed == 0 && targetIds.Count > 0 && credentialId is { } chosen && !await db.Credentials.AnyAsync(c => c.Id == chosen, ct))
            throw new KeyNotFoundException(L["The chosen credentials no longer exist."]);
        return [.. targets.Select(t => t.Name).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Setzt die MAC-Adresse für Wake-on-LAN; leer = wieder die Adapter des letzten Scans verwenden.</summary>
    /// <exception cref="InvalidOperationException">Der Text ist keine MAC-Adresse.</exception>
    public async Task SetWakeMacAsync(int id, string? mac, CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(mac) ? null
            : WakeOnLan.NormalizeMac(mac) ?? throw new InvalidOperationException(L["\"{0}\" is not a MAC address (expected like 00:1A:2B:3C:4D:5E).", mac.Trim()]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.Computers.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Computer {0} not found", id]);
        computer.WakeMac = normalized;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Setzt die Verbindungsadresse (IP oder DNS-Name), über die der Server den Rechner statt über seinen Namen anspricht;
    /// leer = wieder über den Namen.
    /// </summary>
    /// <exception cref="InvalidOperationException">Der Text ist weder eine IP-Adresse noch ein Hostname.</exception>
    public async Task SetConnectAddressAsync(int id, string? address, CancellationToken ct = default)
    {
        var normalized = NormalizeConnectAddress(address);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.Computers.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Computer {0} not found", id]);
        if (computer.ConnectAddress == normalized)
            return;
        computer.ConnectAddress = normalized;
        // Was die letzte Prüfung über den Namen wusste, gilt für die neue Adresse nicht.
        computer.NameNotInDns = false;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>IP-Adresse in üblicher Schreibweise oder Hostname ohne Punkt am Ende; null für leer.</summary>
    /// <exception cref="InvalidOperationException">Der Text ist weder eine IP-Adresse noch ein Hostname.</exception>
    public string? NormalizeConnectAddress(string? address)
    {
        var text = address?.Trim().TrimEnd('.');
        if (string.IsNullOrEmpty(text))
            return null;
        // IPAddress.TryParse nähme auch "10.1" oder "123"; eine IPv4-Adresse hat hier immer vier Teile.
        var ipShape = text.Contains(':') || text.Split('.') is { Length: 4 } parts && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit));
        if (ipShape && System.Net.IPAddress.TryParse(text, out var ip))
            return ip.ToString();
        var labels = text.Split('.');
        if (text.Length <= 253 && labels.All(l => l.Length is > 0 and <= 63 && l.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && l[0] != '-' && l[^1] != '-')
            && !labels.All(l => l.All(char.IsAsciiDigit)))
            return text;
        throw new InvalidOperationException(L["\"{0}\" is neither an IP address nor a host name.", address!.Trim()]);
    }

    /// <summary>Setzt die Bestandsangaben eines Rechners; leere Texte werden zu "nicht angegeben".</summary>
    public async Task UpdateAssetAsync(int id, AssetData asset, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.Computers.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Computer {0} not found", id]);
        Apply(computer, asset);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Setzt nur die Inventarnummer; was andere zugleich an den übrigen Angaben ändern, bleibt stehen.</summary>
    public async Task SetInventoryNumberAsync(int id, string? number, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.Computers.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Computer {0} not found", id]);
        computer.InventoryNumber = string.IsNullOrWhiteSpace(number) ? null : number.Trim();
        await db.SaveChangesAsync(ct);
    }

    private static void Apply(Computer computer, AssetData asset)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        computer.Owner = Clean(asset.Owner);
        computer.Location = Clean(asset.Location);
        computer.CostCenter = Clean(asset.CostCenter);
        computer.InventoryNumber = Clean(asset.InventoryNumber);
        computer.PurchaseDate = asset.PurchaseDate;
        computer.WarrantyUntil = asset.WarrantyUntil;
        computer.Tags = AssetTags.Normalize(asset.Tags);
        computer.Notes = Clean(asset.Notes);
    }

    /// <summary>
    /// Übernimmt Bestandsangaben aus einer CSV-Tabelle (Semikolon oder Komma, erste Zeile = Spaltennamen wie im Export
    /// oder englisch). Zugeordnet wird über den Rechnernamen. Eine leere Zelle lässt den Wert unverändert, "-" löscht ihn;
    /// Spalten, die die Tabelle nicht enthält, bleiben unberührt.
    /// </summary>
    public async Task<AssetImportResult> ImportAssetsAsync(string csv, CancellationToken ct = default)
    {
        var rows = AssetCsv.Parse(csv);
        if (rows.Count < 2)
            throw new InvalidOperationException(L["The table needs a header row and at least one data row."]);
        var columns = rows[0].Select(h => AssetCsv.Column(h, L)).ToList();
        var nameIndex = columns.IndexOf("Name");
        if (nameIndex < 0)
            throw new InvalidOperationException(L["The table has no column \"Name\"."]);
        if (columns.Count(c => c is not null and not "Name") == 0)
            throw new InvalidOperationException(L["The table contains none of the asset columns."]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computers = await db.Computers.ToListAsync(ct);
        // Der genaue Name geht vor; der Kurzname hilft nur, wenn er eindeutig ist.
        var exact = computers.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var byShortName = computers.GroupBy(c => c.Name.Split('.')[0], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var updated = new List<string>();
        var unknown = new List<string>();
        var errors = new List<string>();
        for (var r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            var name = nameIndex < row.Count ? row[nameIndex].Trim() : "";
            if (name.Length == 0)
                continue;
            if (!exact.TryGetValue(name, out var computer))
            {
                var candidates = byShortName.GetValueOrDefault(name.Split('.')[0]) ?? [];
                if (candidates.Count > 1)
                {
                    errors.Add(L["{0}: several computers have this short name ({1}); use the full name.", name, string.Join(", ", candidates.Select(c => c.Name))]);
                    continue;
                }
                if (candidates.Count == 0)
                {
                    unknown.Add(name);
                    continue;
                }
                computer = candidates[0];
            }
            var asset = computer.Asset;
            var description = computer.Description;
            string? problem = null;
            for (var c = 0; c < columns.Count && c < row.Count && problem is null; c++)
            {
                var cell = row[c].Trim();
                if (columns[c] is not { } column || column == "Name" || cell.Length == 0)
                    continue;
                var text = cell == "-" ? null : AssetCsv.Unescape(cell);
                switch (column)
                {
                    case "Owner": asset = asset with { Owner = text }; break;
                    case "Location": asset = asset with { Location = text }; break;
                    case "Cost center": asset = asset with { CostCenter = text }; break;
                    case "Inventory number": asset = asset with { InventoryNumber = text }; break;
                    case "Tags": asset = asset with { Tags = text }; break;
                    case "Notes": asset = asset with { Notes = text }; break;
                    case "Description": description = text; break;
                    case "Purchase date" or "Warranty until":
                        DateOnly? date = null;
                        if (text is not null)
                        {
                            if (AssetCsv.Date(text) is { } parsed)
                                date = parsed;
                            else
                                problem = L["{0}: \"{1}\" is not a date (expected e.g. 2027-03-31 or 31.03.2027).", name, cell];
                        }
                        asset = column == "Purchase date" ? asset with { PurchaseDate = date } : asset with { WarrantyUntil = date };
                        break;
                }
            }
            if (problem is not null)
            {
                errors.Add(problem);
                continue;
            }
            Apply(computer, asset);
            computer.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            updated.Add(computer.Name);
        }
        await db.SaveChangesAsync(ct);
        return new AssetImportResult(updated, unknown, errors);
    }

    /// <summary>Benennt den Eintrag auf den Namen um, den der Rechner selbst gemeldet hat.</summary>
    /// <exception cref="InvalidOperationException">Kein gemeldeter Name vorhanden, oder es gibt bereits einen Eintrag mit diesem Namen.</exception>
    public async Task<string> RenameToReportedAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.Computers.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Computer {0} not found", id]);
        var name = computer.ReportedName ?? throw new InvalidOperationException(L["The computer has not reported a name yet."]);
        var names = await db.Computers.Where(c => c.Id != id).Select(c => c.Name).ToListAsync(ct);
        if (names.Any(n => n.Split('.')[0].Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(L["{0} is already listed as a computer of its own. This entry is a duplicate and can be deleted.", name]);
        computer.Name = name;
        // Der gespeicherte DNS-Name gehörte zum alten Namen; der nächste Abgleich oder Scan liefert den passenden.
        computer.DnsName = MachineNames.ValidDnsName(computer.DnsName, name);
        await db.SaveChangesAsync(ct);
        return name;
    }

    /// <summary>Hält fest, was die Verzeichnis-Synchronisation über die Rechner herausgefunden hat.</summary>
    /// <param name="states">Je Rechner: im Verzeichnis vorhanden (und nicht ausgeschlossen), Konto deaktiviert, dazu das Konto selbst, soweit das Verzeichnis es geliefert hat.</param>
    /// <summary>Setzt die Kennzeichnung „vermutlich außer Betrieb“ für alle Rechner neu (<see cref="Computer.IsInactive"/>) und liefert die Anzahl.</summary>
    public async Task<int> MarkInactiveAsync(int days, DateTime nowUtc, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computers = await db.Computers.ToListAsync(ct);
        foreach (var computer in computers)
            computer.DirectoryInactive = Computer.IsInactive(computer, days, nowUtc);
        await db.SaveChangesAsync(ct);
        return computers.Count(c => c.DirectoryInactive);
    }

    public async Task SetDirectoryStateAsync(IReadOnlyDictionary<int, (bool Present, bool Disabled, DirectoryComputer? Account)> states, DateTime nowUtc, CancellationToken ct = default)
    {
        var ids = states.Keys.ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        foreach (var computer in await db.Computers.Where(c => ids.Contains(c.Id)).ToListAsync(ct))
        {
            var (present, disabled, account) = states[computer.Id];
            computer.DirectoryDisabled = disabled;
            // Ohne Antwort zum Konto (es fehlt) bleibt stehen, was zuletzt bekannt war.
            if (account is not null)
            {
                computer.DirectoryPath = DirectoryNames.Parent(account.DistinguishedName);
                computer.DirectoryGroups = account.Groups is { Count: > 0 } groups ? string.Join('\n', groups) : null;
                computer.DirectoryDescription = account.Description;
                computer.DirectoryLastLogonUtc = account.LastLogonUtc;
                // Das Verzeichnis ist die verlässlichste Quelle; ohne (passenden) Eintrag bleibt stehen, was Agent oder Scan gemeldet haben.
                computer.DnsName = MachineNames.ValidDnsName(account.DnsHostName, computer.Name) ?? computer.DnsName;
            }
            if (present)
            {
                computer.DirectorySeenUtc = nowUtc;
                computer.DirectoryMissingSinceUtc = null;
            }
            else
            {
                computer.DirectoryMissingSinceUtc ??= nowUtc;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> DeleteAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        var idList = ids.ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Computers.Where(c => idList.Contains(c.Id)).ExecuteDeleteAsync(ct);
    }

    /// <summary>So lange gilt ein Rechner nach dem letzten Kontakt seines Agenten als erreichbar.</summary>
    public static readonly TimeSpan AgentOnlineWindow = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Netzwerkkarten früherer Scans, die der letzte nicht mehr gemeldet hat (Dock, USB-Adapter) und die kein anderer Rechner jetzt
    /// hat; zuletzt gesehene zuerst.
    /// </summary>
    public async Task<List<ComputerMacs.Earlier>> EarlierAdaptersAsync(int computerId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await ComputerMacs.EarlierAsync(db, DateTime.UtcNow, ct, computerId)).GetValueOrDefault(computerId) ?? [];
    }

    /// <summary>Die IP-Adressen, unter denen der Rechner zuletzt gesehen wurde (höchstens zehn), die jüngste zuerst.</summary>
    public async Task<List<ComputerIpSighting>> IpHistoryAsync(int computerId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.Computers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == computerId, ct);
        return computer is null ? [] : await IpSightings.HistoryAsync(db, computer, ct);
    }

    /// <summary>Prüft die Erreichbarkeit der angegebenen Rechner (null = alle) und speichert das Ergebnis.</summary>
    public async Task<int> ProbeAsync(IEnumerable<int>? ids = null, CancellationToken ct = default)
    {
        var idList = ids?.ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computers = await db.Computers.Where(c => idList == null || idList.Contains(c.Id)).ToListAsync(ct);
        var verifyName = await SettingsService.VerifyTargetNameAsync(db, ct);
        var sightings = new System.Collections.Concurrent.ConcurrentBag<IpSightings.Sighting>();

        await Parallel.ForEachAsync(computers, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelProbes, CancellationToken = ct },
            async (computer, token) =>
            {
                var now = DateTime.UtcNow;
                // Ein Agent meldet sich etwa jede Minute: wer sich gerade gemeldet hat, ist erreichbar, auch ohne offene Ports.
                var agentRecent = computer.AgentKeyHash is not null && computer.AgentLastSeenUtc is { } seen && now - seen < AgentOnlineWindow;
                if (computer.IsMac)
                {
                    // Ein Mac hat keine Windows-Ports (445, 5985); erreichbar ist er nur über seinen Agenten.
                    computer.IsOnline = agentRecent;
                    computer.LastProbeUtc = now;
                    return;
                }
                var outcome = await probe.ProbeComputerAsync(computer, token);
                var result = outcome.Result;
                computer.NameNotInDns = outcome.NameNotFound && computer.ConnectAddress is null;
                // Antwortet unter der Adresse ein anderer Rechner, ist der eingetragene nicht erreichbar – nur seine alte Adresse.
                // Über die zuletzt bekannte IP zählt ohnehin nur der Rechner, der sich mit seinem Namen meldet.
                var online = agentRecent || result.Online && (outcome.ViaKnownIp || !(verifyName && MachineNames.Differs(computer.Name, result.MachineName)));
                computer.IsOnline = online;
                computer.LastProbeUtc = now;
                // Gemerkt wird die Adresse nur, wenn dort der Rechner selbst mit seinem Namen geantwortet hat: was der DNS sagt,
                // kann längst ein anderer Rechner sein, oder niemand; nennt der Rechner dort keinen Namen, ist das nicht belegt.
                // Hat der Agent sie gerade bestätigt, weiß er besser, wo der Rechner ist (VPN).
                var agentKnowsAddress = agentRecent && computer.IpSeenUtc is { } ipSeen && now - ipSeen < AgentOnlineWindow;
                if (!agentKnowsAddress && result.Online && result.IpAddress is { } ip && result.MachineName is { } answered
                    && !MachineNames.Differs(computer.Name, answered))
                    sightings.Add(new IpSightings.Sighting(computer, ip, IpSource.Probe, now));
                if (result.MachineName is not null)
                    computer.ReportedName = result.MachineName;
                if (result.Online)
                    computer.ReverseDnsName = result.ReverseName;
                if (online)
                {
                    computer.LastSeenUtc = now;
                    computer.DirectoryInactive = false;
                }
            });

        await IpSightings.RecordAsync(db, sightings, ct);
        await db.SaveChangesAsync(ct);
        return computers.Count(c => c.IsOnline);
    }
}
