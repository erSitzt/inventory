using System.Globalization;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Data.Services;

/// <param name="Key">Fester Name der Spalte; damit merken sich gespeicherte Berichte ihre Auswahl unabhängig von der Sprache.</param>
/// <param name="Numeric">Die Werte sind Zahlen: sie werden als Zahl sortiert und in Excel als Zahl abgelegt.</param>
public sealed record ReportColumn(string Key, string Title, bool Numeric = false);

public sealed record ReportTable(List<ReportColumn> Columns, List<string?[]> Rows);

/// <param name="Columns">Schlüssel in der gewünschten Reihenfolge; null oder leer = alle Spalten der Quelle.</param>
/// <param name="TimeZone">Zeitzone der Zeitangaben; null = die des Servers.</param>
/// <param name="Installations">Nur für die Quelle Software: welche Installationen gemeint sind; gilt zusätzlich zur Sammlung.</param>
public sealed record ReportQuery(ReportSource Source, int? CollectionId = null, int? Days = null, IReadOnlyList<string>? Columns = null,
    string? SortColumn = null, bool SortDescending = false, TimeZoneInfo? TimeZone = null, SoftwareFilter? Installations = null);

public sealed partial class ReportService
{
    /// <summary>Ohne Angabe reichen Deployments und Änderungen so viele Tage zurück.</summary>
    public const int DefaultDays = 30;
    /// <summary>Mehr Zeilen liefert kein Bericht; die Tabelle soll sich noch öffnen lassen.</summary>
    public const int MaxRows = 100_000;

    private readonly CollectionService _collections = collectionService ?? new CollectionService(dbFactory, localizer);

    private sealed record Column<T>(string Key, string Title, Func<T, string?> Value, bool Numeric = false);

    private const string Date = "yyyy-MM-dd";
    private const string DateTimeFormat = "yyyy-MM-dd HH:mm";

    /// <summary>Ein UTC-Zeitpunkt aus der Datenbank in der Zeitzone des Lesers (Browser, sonst Server).</summary>
    private static string? Stamp(DateTime? utc, TimeZoneInfo zone) =>
        utc is { } value ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc), zone).ToString(DateTimeFormat, CultureInfo.InvariantCulture) : null;

    /// <summary>Alle Spalten einer Quelle in ihrer Standardreihenfolge.</summary>
    public IReadOnlyList<ReportColumn> ColumnsOf(ReportSource source) => source switch
    {
        ReportSource.Computers => ComputerColumns(TimeZoneInfo.Local).Select(c => new ReportColumn(c.Key, c.Title, c.Numeric)).ToList(),
        ReportSource.Software => SoftwareColumns(TimeZoneInfo.Local).Select(c => new ReportColumn(c.Key, c.Title, c.Numeric)).ToList(),
        ReportSource.PendingUpdates => UpdateColumns(TimeZoneInfo.Local).Select(c => new ReportColumn(c.Key, c.Title, c.Numeric)).ToList(),
        ReportSource.Deployments => DeploymentColumns(TimeZoneInfo.Local).Select(c => new ReportColumn(c.Key, c.Title, c.Numeric)).ToList(),
        ReportSource.Changes => ChangeColumns(TimeZoneInfo.Local).Select(c => new ReportColumn(c.Key, c.Title, c.Numeric)).ToList(),
        _ => [],
    };

    /// <summary>Die Zeilen eines Berichts, höchstens <see cref="MaxRows"/>. Oberfläche, CSV, Excel und der Versand per Zeitplan gehen alle hier durch.</summary>
    public Task<ReportTable> TableAsync(ReportQuery query, CancellationToken ct = default) => TableAsync(query, MaxRows, ct);

    /// <param name="limit">
    /// Obergrenze der gelieferten Zeilen, angewandt nach Filter und Sortierung – sonst fehlten bei einer anderen Sortierung
    /// gerade die Zeilen, die vorn stehen müssten. Die Abfrage selbst begrenzen Sammlung und Zeitraum.
    /// </param>
    private async Task<ReportTable> TableAsync(ReportQuery query, int limit, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Die Mitglieder gehen als Filter in die Abfrage: ein Bericht über eine kleine Sammlung lädt nicht den ganzen Bestand.
        var members = query.CollectionId is { } collectionId && Report.HasCollectionFilter(query.Source) ? (await _collections.GetMemberIdsAsync(collectionId, ct)).ToList() : null;
        var since = DateTime.UtcNow.AddDays(-Math.Clamp(query.Days ?? DefaultDays, 1, 3650));
        var zone = query.TimeZone ?? TimeZoneInfo.Local;

        switch (query.Source)
        {
            case ReportSource.Computers:
            {
                // Die Update-Richtlinie für ihre Spalten; je Rechner eine Handvoll Werte.
                var computerQuery = db.Computers.AsNoTracking().AsSplitQuery().Include(c => c.UpdatePolicySettings)
                    .Where(c => members == null || members.Contains(c.Id));
                if (customValues is { Fields.Count: > 0 })
                    computerQuery = computerQuery.Include(c => c.CustomValues);
                var computers = await computerQuery.OrderBy(c => c.Name).ToListAsync(ct);
                // Der Host einer VM muss nicht in derselben Sammlung sein.
                var hostIds = computers.Select(c => c.HostComputerId).OfType<int>().Distinct().ToList();
                var names = await db.Computers.Where(c => hostIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
                var esxIds = computers.Select(c => c.HypervisorHostId).OfType<int>().Distinct().ToList();
                var esx = await db.HypervisorHosts.Where(h => esxIds.Contains(h.Id)).ToDictionaryAsync(h => h.Id, h => (h.Name, h.Cluster), ct);
                return Build(ComputerColumns(zone, names, esx), computers, query, limit);
            }
            case ReportSource.Software:
            {
                // Erst sortieren, dann in den Zeilentyp füllen: nach einem Konstruktoraufruf kann die Datenbank nicht mehr ordnen.
                var rows = (await (await InstallationsAsync(db, query.Installations, ct)).Where(s => members == null || members.Contains(s.ComputerId))
                        .Join(db.Computers, s => s.ComputerId, c => c.Id, (s, c) => new { c.Id, Computer = c.Name, s.Name, s.Version, s.Publisher, s.InstallDate, s.Is64Bit, s.PerUser, s.Origin, s.Architecture })
                        .OrderBy(r => r.Computer).ThenBy(r => r.Name).ToListAsync(ct))
                    .Select(r => new SoftwareRow(r.Id, r.Computer, r.Name, r.Version, r.Publisher, r.InstallDate, r.Is64Bit, r.PerUser, r.Origin, r.Architecture));
                return Build(SoftwareColumns(zone), rows, query, limit);
            }
            case ReportSource.PendingUpdates:
            {
                var rows = (await db.PendingUpdates.AsNoTracking().Where(u => members == null || members.Contains(u.ComputerId))
                        .Join(db.Computers, u => u.ComputerId, c => c.Id, (u, c) => new { c.Id, Computer = c.Name, c.UpdateLastSearchUtc, Update = u })
                        .OrderBy(r => r.Computer).ThenBy(r => r.Update.Title).ToListAsync(ct))
                    .Select(r => new UpdateRow(r.Id, r.Computer, r.UpdateLastSearchUtc, r.Update));
                return Build(UpdateColumns(zone), rows, query, limit);
            }
            case ReportSource.Deployments:
            {
                var rows = (await db.Deployments.AsNoTracking().Where(d => d.CreatedUtc >= since).OrderByDescending(d => d.CreatedUtc)
                        .Select(d => new
                        {
                            d.Id, d.PackageName, d.PackageVersion, d.CreatedUtc, d.FinishedUtc, d.StopReason, Total = d.Targets.Count,
                            Succeeded = d.Targets.Count(t => t.Status == TargetStatus.Succeeded || t.Status == TargetStatus.AlreadyInstalled),
                            Failed = d.Targets.Count(t => t.Status == TargetStatus.Failed),
                            Cancelled = d.Targets.Count(t => t.Status == TargetStatus.Cancelled),
                        })
                        .ToListAsync(ct))
                    // Offen ist, was weder gelungen, gescheitert noch abgebrochen ist: in der Warteschlange, laufend oder wartend.
                    .Select(d => new DeploymentRow(d.Id, d.PackageName, d.PackageVersion, d.CreatedUtc, d.FinishedUtc, d.StopReason, d.Total, d.Succeeded, d.Failed, d.Cancelled,
                        d.Total - d.Succeeded - d.Failed - d.Cancelled));
                return Build(DeploymentColumns(zone), rows, query, limit);
            }
            case ReportSource.Changes:
            {
                var rows = (await db.InventoryChanges.AsNoTracking().Where(c => c.TimeUtc >= since && (members == null || members.Contains(c.ComputerId)))
                        .Join(db.Computers, c => c.ComputerId, c => c.Id, (change, computer) => new { computer.Id, computer.Name, Change = change })
                        .OrderByDescending(r => r.Change.TimeUtc).ThenByDescending(r => r.Change.Id).ToListAsync(ct))
                    .Select(r => new ChangeRow(r.Id, r.Name, r.Change));
                return Build(ChangeColumns(zone), rows, query, limit);
            }
            default:
                return new ReportTable([], []);
        }
    }

    /// <summary>Für die festen Exporte (alle Rechner, alle Software, alle Updates): ohne Obergrenze, wie bisher.</summary>
    private Task<ReportTable> AllRowsAsync(ReportSource source, CancellationToken ct, TimeZoneInfo? zone = null, SoftwareFilter? installations = null) =>
        TableAsync(new ReportQuery(source, TimeZone: zone, Installations: installations), int.MaxValue, ct);

    private static ReportTable Build<T>(List<Column<T>> all, IEnumerable<T> items, ReportQuery query, int limit)
    {
        // Unbekannte Schlüssel (Spalte in einer späteren Version entfernt) fallen still weg; bleibt nichts, gelten alle.
        var chosen = query.Columns is { Count: > 0 }
            ? query.Columns.Select(key => all.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase))).OfType<Column<T>>().Distinct().ToList()
            : all;
        if (chosen.Count == 0)
            chosen = all;

        var source = items;
        // Sortiert wird auch nach einer Spalte, die der Bericht nicht zeigt.
        if (all.FirstOrDefault(c => c.Key.Equals(query.SortColumn, StringComparison.OrdinalIgnoreCase)) is { } sort)
        {
            var comparer = sort.Numeric ? ValueOrder.Numbers : ValueOrder.Text;
            // Leere Werte stehen in beiden Richtungen am Ende.
            var filledFirst = items.OrderBy(item => string.IsNullOrEmpty(sort.Value(item)));
            source = query.SortDescending ? filledFirst.ThenByDescending(sort.Value, comparer) : filledFirst.ThenBy(sort.Value, comparer);
        }
        var rows = source.Take(limit).Select(item => chosen.Select(c => c.Value(item)).ToArray()).ToList();
        return new ReportTable(chosen.Select(c => new ReportColumn(c.Key, c.Title, c.Numeric)).ToList(), rows);
    }

    /// <summary>Zahlen werden als Zahl verglichen, Text ohne Rücksicht auf Groß- und Kleinschreibung.</summary>
    private sealed class ValueOrder(bool numeric) : IComparer<string?>
    {
        public static readonly ValueOrder Text = new(false);
        public static readonly ValueOrder Numbers = new(true);

        public int Compare(string? x, string? y)
        {
            var (emptyX, emptyY) = (string.IsNullOrEmpty(x), string.IsNullOrEmpty(y));
            if (emptyX || emptyY)
                return emptyX == emptyY ? 0 : emptyX ? 1 : -1;
            if (numeric && double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
                return a.CompareTo(b);
            return StringComparer.CurrentCultureIgnoreCase.Compare(x, y);
        }
    }

    private sealed record SoftwareRow(int ComputerId, string Computer, string Name, string? Version, string? Publisher, string? InstallDate, bool Is64Bit, bool PerUser,
        string? Origin = null, string? Architecture = null);
    private sealed record UpdateRow(int ComputerId, string Computer, DateTime? LastSearchUtc, ComputerPendingUpdate Update);
    private sealed record DeploymentRow(int Id, string Package, string? Version, DateTime CreatedUtc, DateTime? FinishedUtc, string? StopReason, int Targets, int Succeeded, int Failed, int Cancelled, int Open);
    private sealed record ChangeRow(int ComputerId, string Computer, InventoryChange Change);

    private static string? Number(long? value) => value?.ToString(CultureInfo.InvariantCulture);

    /// <param name="names">Rechnernamen nach Kennung, für die Spalte Host; ohne sie bleibt sie leer.</param>
    /// <param name="esx">ESXi-Hosts aus dem vCenter nach Kennung (Name, Cluster).</param>
    private List<Column<Computer>> ComputerColumns(TimeZoneInfo zone, IReadOnlyDictionary<int, string>? names = null, IReadOnlyDictionary<int, (string Name, string? Cluster)>? esx = null) =>
        [.. BuiltInComputerColumns(zone, names, esx), .. CustomComputerColumns()];

    /// <summary>Eigene Inventarfelder der Plugins, Schlüssel "custom:&lt;Feld&gt;"; gespeicherte Berichte behalten sie über den Schlüssel.</summary>
    private IEnumerable<Column<Computer>> CustomComputerColumns() =>
        (customValues?.Fields ?? []).Select(f => new Column<Computer>($"custom:{f.Key}", $"{f.Source}: {f.Title}",
            c => c.CustomValues.FirstOrDefault(v => v.Key.Equals(f.Key, StringComparison.OrdinalIgnoreCase))?.Value, f.Kind == Inventory.Core.Abstractions.CustomFieldKind.Number));

    private List<Column<Computer>> BuiltInComputerColumns(TimeZoneInfo zone, IReadOnlyDictionary<int, string>? names, IReadOnlyDictionary<int, (string Name, string? Cluster)>? esx) =>
    [
        new("name", L["Name"], c => c.Name),
        new("reportedName", L["Reported name"], c => c.ReportedName),
        new("online", L["Online"], c => YesNo(c.IsOnline)),
        new("ip", L["IP address"], c => c.IpAddress),
        new("platform", L["Platform"], c => c.IsMac ? "macOS" : "Windows"),
        new("os", L["Operating system"], c => c.OsName),
        new("osVersion", L["Version"], c => c.OsVersion),
        new("osRelease", L["Feature update"], c => c.OsRelease),
        new("manufacturer", L["Manufacturer"], c => c.Manufacturer),
        new("model", L["Model"], c => c.Model),
        new("serial", L["Serial number"], c => c.SerialNumber),
        new("cpu", L["Processor"], c => c.CpuName),
        new("memoryGb", L["Memory (GB)"], c => c.MemoryBytes is { } bytes ? Math.Round(bytes / 1024d / 1024 / 1024).ToString(CultureInfo.InvariantCulture) : null, Numeric: true),
        new("user", L["User"], c => c.LoggedOnUser),
        new("lastBoot", L["Last boot"], c => Stamp(c.LastBootUtc, zone)),
        new("lastScan", L["Last successful scan"], c => Stamp(c.LastScanUtc, zone)),
        new("scanFailure", L["Why the last scan failed"], c => ScanFailures.Label(c, L)),
        new("scanError", L["Scan error message"], c => c.LastScanError),
        new("description", L["Description"], c => c.Description),
        new("firewallDomain", L["Firewall domain"], c => YesNo(c.FirewallDomain)),
        new("firewallPrivate", L["Firewall private"], c => YesNo(c.FirewallPrivate)),
        new("firewallPublic", L["Firewall public"], c => YesNo(c.FirewallPublic)),
        new("defenderRealTime", L["Defender real-time protection"], c => YesNo(c.DefenderRealTime)),
        new("defenderSignature", L["Defender signature"], c => Stamp(c.DefenderSignatureUpdatedUtc, zone)),
        new("antivirus", L["Antivirus"], c => c.AntivirusProducts),
        new("lastUpdateInstall", L["Last update installation"], c => Stamp(c.UpdateLastInstallUtc, zone)),
        new("pendingUpdates", L["Pending updates"], c => Number(c.UpdatePendingCount), Numeric: true),
        new("pendingSecurityUpdates", L["Pending security updates"], c => Number(c.UpdatePendingSecurityCount), Numeric: true),
        new("rebootPending", L["Reboot pending"], c => YesNo(c.UpdateRebootRequired)),
        // Leer = noch nicht erfasst (älterer Runner, Mac); "nicht konfiguriert" = Windows-Standard ohne Richtlinie.
        new("updateSource", L["Update source"], c => c.UpdatePolicyScanUtc is null ? null : UpdatePolicies.Summarize(c.UpdatePolicySettings, L).Source ?? L["not configured"]),
        new("wsusTargetGroup", L["WSUS target group"], c => UpdatePolicies.TargetGroup(c.UpdatePolicySettings)),
        new("automaticUpdates", L["Automatic updates"], c => c.UpdatePolicyScanUtc is null ? null : UpdatePolicies.Summarize(c.UpdatePolicySettings, L).Automatic ?? L["Windows default"]),
        new("updateGpos", L["Windows Update GPOs"], c => string.Join(", ", UpdatePolicies.Gpos(c.UpdatePolicySettings))),
        new("updatePolicyConflicts", L["Conflicting Windows Update GPOs"], c => c.UpdatePolicyScanUtc is null ? null : YesNo(UpdatePolicies.Summarize(c.UpdatePolicySettings, L).Conflicts)),
        new("policyGroups", L["Groups for Group Policy"], c => string.Join(", ", c.PolicyGroupNames)),
        new("groupPolicyApplied", L["Group Policy last applied"], c => Stamp(c.GroupPolicyAppliedUtc, zone)),
        new("deviceType", L["Device type"], c => c.ChassisType is null ? null : L[Chassis.Label(Chassis.Kind(c.ChassisType, c.Model))]),
        new("firmware", L["Firmware"], c => c.FirmwareType),
        new("secureBoot", "Secure Boot", c => YesNo(c.SecureBoot)),
        new("tpm", "TPM", c => c.TpmPresent == false ? L["none"] : c.TpmVersion),
        new("tpmReady", L["TPM ready"], c => YesNo(c.TpmReady)),
        new("bitLocker", L["BitLocker / FileVault (system drive)"], c => YesNo(c.SystemDriveProtected)),
        new("graphics", L["Graphics"], c => c.Gpu),
        new("batteryHealth", L["Battery health (%)"], c => Number(c.BatteryHealthPercent), Numeric: true),
        new("biosDate", L["BIOS date"], c => c.BiosDateUtc?.ToString(Date)),
        new("remoteDesktop", L["Remote Desktop"], c => YesNo(c.RdpEnabled)),
        new("nla", L["Network level authentication"], c => YesNo(c.RdpNla)),
        new("uac", L["User Account Control"], c => YesNo(c.UacEnabled)),
        new("uacLevel", L["User Account Control level"], c => c.UacLevel is >= 0 and <= 3 ? L[InventoryDiff.UacLevels[c.UacLevel.Value]] : null),
        new("smb1", "SMB 1", c => YesNo(c.Smb1Enabled)),
        new("credentialGuard", "Credential Guard", c => YesNo(c.CredentialGuard)),
        new("memoryIntegrity", L["Memory integrity"], c => YesNo(c.MemoryIntegrity)),
        new("lsaProtection", L["LSA protection"], c => YesNo(c.LsaProtection)),
        new("builtinAdmin", L["Built-in administrator account"], c => YesNo(c.BuiltinAdminEnabled)),
        new("builtinAdminPasswordAge", L["Built-in administrator: password age (days)"], c => Number(c.BuiltinAdminPasswordAgeDays), Numeric: true),
        new("activated", L["Windows activated"], c => YesNo(c.WindowsActivated)),
        new("macFirewall", L["macOS firewall"], c => YesNo(c.MacFirewall)),
        new("gatekeeper", "Gatekeeper", c => YesNo(c.MacGatekeeper)),
        new("sip", L["System Integrity Protection"], c => YesNo(c.MacSip)),
        new("macAutoUpdateCheck", L["Automatic update check"], c => YesNo(c.MacAutoUpdateCheck)),
        new("macOsFinal", L["Last macOS version"], c => MacOsSupport.Assess(c) is { } a ? a.FinalMajor ?? L["current"] : null),
        new("macOsSecurityUpdates", L["macOS security updates (estimate)"], c => MacOsSupport.Assess(c)?.SecurityUpdates is { } updates ? YesNo(updates) : null),
        new("edition", L["Edition"], c => c.OsEdition),
        new("licenseChannel", L["Licence channel"], c => c.LicenseChannel),
        new("sockets", L["Processor sockets"], c => Number(c.CpuSockets), Numeric: true),
        new("cores", L["Physical cores"], c => Number(c.CpuCores), Numeric: true),
        new("virtual", L["Virtual machine"], c => c.LicensingScanUtc is null && !c.IsVirtual ? null : YesNo(c.IsVirtual)),
        new("host", L["Host"], c => c.HypervisorHostId is { } vc && esx is not null && esx.TryGetValue(vc, out var vcHost) ? vcHost.Name
            : c.HostComputerId is { } host && names is not null && names.TryGetValue(host, out var name) ? name : c.ReportedHostName),
        new("cluster", L["Cluster"], c => c.ClusterName ?? (c.HypervisorHostId is { } vc && esx is not null && esx.TryGetValue(vc, out var vcHost) ? vcHost.Cluster : null)),
        new("adOu", L["AD organizational unit"], c => c.DirectoryOu),
        new("adGroups", L["AD groups"], c => string.Join(", ", c.DirectoryGroupNames)),
        new("adDescription", L["AD description"], c => c.DirectoryDescription),
        new("adLastLogon", L["Last AD logon"], c => Stamp(c.DirectoryLastLogonUtc, zone)),
        new("adInactive", L["Presumably decommissioned"], c => YesNo(c.DirectoryInactive)),
        new("adMissingSince", L["Not in AD since"], c => Stamp(c.DirectoryMissingSinceUtc, zone)),
        new("adDisabled", L["AD account disabled"], c => YesNo(c.DirectoryDisabled)),
        new("lastSighting", L["Last seen by the inventory"], c => Stamp(c.LastInventorySightingUtc, zone)),
        new("lastSignOfLife", L["Last sign of life"], c => Stamp(c.LastSignOfLifeUtc, zone)),
        new("primaryUser", L["Primary user"], c => c.PrimaryUser),
        new("owner", L["Owner"], c => c.Owner),
        new("location", L["Location"], c => c.Location),
        new("costCenter", L["Cost center"], c => c.CostCenter),
        new("inventoryNumber", L["Inventory number"], c => c.InventoryNumber),
        new("purchaseDate", L["Purchase date"], c => c.PurchaseDate?.ToString(Date)),
        new("warrantyUntil", L["Warranty until"], c => c.WarrantyUntil?.ToString(Date)),
        new("tags", L["Tags"], c => c.Tags),
        new("notes", L["Notes"], c => c.Notes),
    ];

    private List<Column<SoftwareRow>> SoftwareColumns(TimeZoneInfo zone) =>
    [
        new("computer", L["Computer"], r => r.Computer),
        new("program", L["Program"], r => r.Name),
        new("version", L["Version"], r => r.Version),
        new("publisher", L["Publisher"], r => r.Publisher),
        new("installed", L["Installed"], r => InventoryDates.Iso(r.InstallDate)),
        new("architecture", L["Architecture"], r => r.Is64Bit ? "64 Bit" : "32 Bit"),
        new("perUser", L["Installed per user"], r => YesNo(r.PerUser)),
        new("origin", L["Origin (Mac)"], r => r.Origin switch
        {
            SoftwareOrigins.Apple => "Apple",
            SoftwareOrigins.AppStore => "App Store",
            SoftwareOrigins.IdentifiedDeveloper => L["identified developer"],
            SoftwareOrigins.Unknown => L["unknown developer"],
            _ => null,
        }),
        new("macArchitecture", L["Processor (Mac)"], r => r.Architecture switch
        {
            SoftwareArchitectures.Universal => L["Universal"],
            SoftwareArchitectures.AppleSilicon => "Apple Silicon",
            SoftwareArchitectures.Intel => L["Intel only (Rosetta)"],
            SoftwareArchitectures.IOS => L["iPhone/iPad app"],
            _ => null,
        }),
    ];

    private List<Column<UpdateRow>> UpdateColumns(TimeZoneInfo zone) =>
    [
        new("computer", L["Computer"], r => r.Computer),
        new("kb", "KB", r => r.Update.KbIds),
        new("title", L["Update title"], r => r.Update.Title),
        new("classification", L["Classification"], r => r.Update.Classification is null ? null : L[r.Update.Classification]),
        new("severity", L["Severity"], r => r.Update.Severity is null ? null : L[r.Update.Severity]),
        new("security", L["Security-relevant"], r => YesNo(r.Update.IsSecurity)),
        new("downloaded", L["Downloaded"], r => YesNo(r.Update.IsDownloaded)),
        new("sizeMb", L["Size (MB)"], r => r.Update.SizeBytes > 0 ? Math.Round(r.Update.SizeBytes / 1024d / 1024).ToString(CultureInfo.InvariantCulture) : null, Numeric: true),
        new("lastSearch", L["Last search"], r => Stamp(r.LastSearchUtc, zone)),
    ];

    private List<Column<DeploymentRow>> DeploymentColumns(TimeZoneInfo zone) =>
    [
        new("id", L["Number"], r => Number(r.Id), Numeric: true),
        new("package", L["Package"], r => r.Package),
        new("version", L["Version"], r => r.Version),
        new("started", L["Started"], r => Stamp(r.CreatedUtc, zone)),
        new("finished", L["Ended"], r => Stamp(r.FinishedUtc, zone)),
        new("computers", L["Computers"], r => Number(r.Targets), Numeric: true),
        new("succeeded", L["Computers succeeded"], r => Number(r.Succeeded), Numeric: true),
        new("failed", L["Computers failed"], r => Number(r.Failed), Numeric: true),
        new("cancelled", L["Computers cancelled"], r => Number(r.Cancelled), Numeric: true),
        new("open", L["Still open"], r => Number(r.Open), Numeric: true),
        new("stopReason", L["Stopped because"], r => r.StopReason),
    ];

    private List<Column<ChangeRow>> ChangeColumns(TimeZoneInfo zone) =>
    [
        new("time", L["Time"], r => Stamp(r.Change.TimeUtc, zone)),
        new("computer", L["Computer"], r => r.Computer),
        new("category", L["Area"], r => L[r.Change.Category]),
        new("kind", L["Change"], r => InventoryDiff.IsSuperseded(r.Change) ? L["superseded"]
            : r.Change.Kind switch { ChangeKind.Added => L["new"], ChangeKind.Removed => L["removed"], _ => L["changed"] }),
        new("item", L["Item"], r => r.Change.Item),
        new("old", L["Before"], r => r.Change.OldValue),
        new("new", L["After"], r => r.Change.NewValue),
    ];
}
