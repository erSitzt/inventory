using System.Globalization;
using System.Text.RegularExpressions;
using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>Ein Fund einer Prüfung: ein Problem an einem Rechner (bei Platten je Laufwerk), einem Gerät, Subnetz oder Host.</summary>
/// <param name="Key">Was den Fund innerhalb der Regel ausmacht; daran erkennt der nächste Durchlauf dasselbe Problem wieder.</param>
/// <param name="DataUtc">Stand der Daten, meist der letzte Scan des Rechners.</param>
/// <param name="Path">Wo Inventory das Problem zeigt, relativ zur Adresse des Servers.</param>
public sealed record AlertFinding(string Key, int? ComputerId, string Subject, string? Detail, string? Value, NotificationSeverity Level,
    double? UsedPercent = null, DateTime? DataUtc = null, string? Path = null, int? DeviceId = null);

/// <summary>
/// Die Prüfungen der Alarmregeln (<see cref="AlertRule.IsCheck"/>): je Art eine Abfrage über die Rechner im Geltungsbereich.
/// Sie lesen nur, was der letzte Scan geliefert hat; ein eigenes Monitoring sind sie nicht.
/// </summary>
public static class AlertChecks
{
    /// <summary>Kurzname des Problems für Titel und die Liste offener Probleme.</summary>
    public static string Problem(AlertKind kind, IStringLocalizer L) => kind switch
    {
        AlertKind.DiskFull => L["Disk almost full"],
        AlertKind.DiskHealth => L["Disk reports a problem"],
        AlertKind.AntivirusProblem => L["Antivirus problem"],
        AlertKind.FirewallOff => L["Firewall off"],
        AlertKind.EncryptionOff => L["System drive not encrypted"],
        AlertKind.SecurityUpdatesPending => L["Security updates pending"],
        AlertKind.RebootPending => L["Restart pending"],
        AlertKind.NotSeen => L["Not seen for a while"],
        AlertKind.ScanOutdated => L["Scan outdated"],
        AlertKind.BatteryWorn => L["Battery worn"],
        AlertKind.WarrantyEnding => L["Warranty ending"],
        AlertKind.DeviceUnreachable => L["Device unreachable"],
        AlertKind.SupplyLow => L["Supplies low"],
        AlertKind.SubnetFull => L["Subnet almost full"],
        AlertKind.HostDisconnected => L["Host not connected"],
        AlertKind.ServiceStopped => L["Service not running"],
        _ => kind.ToString(),
    };

    /// <summary>ERROR_SERVICE_NEVER_STARTED: seit dem Start nie versucht, kein Absturz.</summary>
    private const int ServiceNeverStarted = 1077;

    /// <summary>Namensmuster aus einer Liste mit Komma, Semikolon oder Zeilenumbruch; * steht für beliebig viele Zeichen.</summary>
    internal static List<Regex> Patterns(string? list) => (list ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(p => new Regex("^" + Regex.Escape(p).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
        .ToList();

    private static bool Matches(List<Regex> patterns, string name, string? displayName) =>
        patterns.Any(p => p.IsMatch(name) || displayName is not null && p.IsMatch(displayName));

    /// <summary>Spaltenkopf für das Betroffene.</summary>
    public static string SubjectHeader(AlertKind kind, IStringLocalizer L) => kind switch
    {
        AlertKind.DeviceUnreachable or AlertKind.SupplyLow => L["Device"],
        AlertKind.SubnetFull => L["Subnet"],
        AlertKind.HostDisconnected => L["Host"],
        _ => L["Computer"],
    };

    /// <summary>Titel für mehrere Betroffene, z. B. "Disk almost full: 3 computers".</summary>
    public static string Several(AlertKind kind, string problem, int count, IStringLocalizer L) => kind switch
    {
        AlertKind.DeviceUnreachable or AlertKind.SupplyLow => L["{0}: {1} devices", problem, count],
        AlertKind.SubnetFull => L["{0}: {1} subnets", problem, count],
        AlertKind.HostDisconnected => L["{0}: {1} hosts", problem, count],
        _ => L["{0}: {1} computers", problem, count],
    };

    /// <summary>Einleitung der Nachricht über neue Probleme: woran die Prüfung sie erkennt.</summary>
    public static string Intro(AlertRule rule, IStringLocalizer L)
    {
        var s = rule.Check ?? AlertCheckSettings.Default(rule.Kind);
        return rule.Kind switch
        {
            AlertKind.DiskFull when s.Percent > 0 && s.Gigabytes > 0 => L["Less than {0} % and less than {1} GB are free on these drives.", s.Percent, s.Gigabytes],
            AlertKind.DiskFull when s.Percent > 0 => L["Less than {0} % is free on these drives.", s.Percent],
            AlertKind.DiskFull => L["Less than {0} GB are free on these drives.", s.Gigabytes],
            AlertKind.DiskHealth => L["These disks report a health problem."],
            AlertKind.AntivirusProblem => L["These computers have no active real-time protection or outdated definitions."],
            AlertKind.FirewallOff => L["A firewall profile is switched off on these computers."],
            AlertKind.EncryptionOff => L["The system drive of these computers is not encrypted."],
            AlertKind.SecurityUpdatesPending => L["Security updates are waiting on these computers, and nothing has been installed for more than {0} days.", s.Days],
            AlertKind.RebootPending => L["These computers need a restart to finish updates and have been running for more than {0} days.", s.Days],
            AlertKind.NotSeen => L["These computers have neither logged on to the domain nor been seen by Inventory for more than {0} days.", s.Days],
            AlertKind.ScanOutdated => L["These computers have not been scanned for more than {0} days.", s.Days],
            AlertKind.BatteryWorn => L["The battery of these computers holds less than {0} % of its original capacity.", s.Percent],
            AlertKind.WarrantyEnding => L["The warranty of these computers ends within {0} days or has ended.", s.Days],
            AlertKind.DeviceUnreachable => L["The last scan of their range did not find these devices, and they have not been seen for more than {0} hours.", s.Hours],
            AlertKind.SupplyLow => L["These supplies are below {0} %.", s.Percent],
            AlertKind.SubnetFull when s.Percent > 0 && s.Addresses > 0 => L["Less than {0} % and fewer than {1} addresses are free in these subnets.", s.Percent, s.Addresses],
            AlertKind.SubnetFull when s.Percent > 0 => L["Less than {0} % of the addresses are free in these subnets.", s.Percent],
            AlertKind.SubnetFull => L["Fewer than {0} addresses are free in these subnets.", s.Addresses],
            AlertKind.HostDisconnected => L["The virtualization management reports these hosts as not connected."],
            AlertKind.ServiceStopped => string.IsNullOrWhiteSpace(s.Services)
                ? L["These services start automatically but are not running. Services with delayed or trigger start and services that ended without an error are left out."]
                : L["These services start automatically but are not running."],
            _ => "",
        };
    }

    /// <summary>Spaltenköpfe der Tabelle neben "Computer": was genau, und der Messwert.</summary>
    public static (string? Detail, string? Value) Headers(AlertKind kind, IStringLocalizer L) => kind switch
    {
        AlertKind.DiskFull => (L["Drive"], L["Free"]),
        AlertKind.DiskHealth => (L["Disk"], L["State"]),
        AlertKind.AntivirusProblem => (L["Antivirus"], L["Problem"]),
        AlertKind.FirewallOff => (null, L["Profiles off"]),
        AlertKind.EncryptionOff => (null, L["Encryption"]),
        AlertKind.SecurityUpdatesPending => (L["Last installation"], L["Pending"]),
        AlertKind.RebootPending => (null, L["Last start"]),
        AlertKind.NotSeen => (null, L["Last sign of life"]),
        AlertKind.ScanOutdated => (L["Last error"], L["Last scan"]),
        AlertKind.BatteryWorn => (null, L["Battery"]),
        AlertKind.WarrantyEnding => (null, L["Warranty"]),
        AlertKind.DeviceUnreachable => (L["IP address"], L["Last seen"]),
        AlertKind.SupplyLow => (L["Supply"], L["Level"]),
        AlertKind.SubnetFull => (L["Network"], L["Free"]),
        AlertKind.HostDisconnected => (L["Cluster"], L["State"]),
        AlertKind.ServiceStopped => (L["Service"], L["State"]),
        _ => (null, null),
    };

    /// <summary>Beruht die Prüfung auf Scan-Daten? Dann sagt die Nachricht, wie alt sie sind.</summary>
    public static bool UsesScanData(AlertKind kind) => kind is not (AlertKind.NotSeen or AlertKind.ScanOutdated or AlertKind.WarrantyEnding or AlertKind.SubnetFull);

    /// <summary>Das Systemlaufwerk: C:, beim Mac das Wurzelvolume (wie die Regel "Freier Platz" der Sammlungen).</summary>
    public static bool IsSystemDrive(string drive, OsPlatform platform) =>
        platform == OsPlatform.MacOS ? drive == "/" : drive.StartsWith("C", StringComparison.OrdinalIgnoreCase);

    /// <summary>Wendet die Prüfung der Regel auf die Rechner an; <paramref name="scope"/> null = alle Rechner.</summary>
    /// <param name="addresses">Für die Subnetz-Prüfung; ohne ihn findet sie nichts.</param>
    public static async Task<List<AlertFinding>> FindAsync(InventoryDbContext db, AlertRule rule, IReadOnlyCollection<int>? scope, DateTime now,
        IStringLocalizer L, CancellationToken ct, IpAddressService? addresses = null)
    {
        var s = rule.Check ?? AlertCheckSettings.Default(rule.Kind);
        var computers = db.Computers.AsNoTracking();
        if (scope is not null)
        {
            var ids = scope.ToList();
            computers = computers.Where(c => ids.Contains(c.Id));
        }
        var cutoff = now.AddDays(-Math.Max(1, s.Days));
        var findings = new List<AlertFinding>();
        switch (rule.Kind)
        {
            case AlertKind.DiskFull:
            {
                if (s.Percent <= 0 && s.Gigabytes <= 0)
                    break;
                // Ein Join statt SelectMany über die Navigation: SQLite kennt kein APPLY.
                var disks = await (from c in computers
                                   join d in db.Set<ComputerDisk>() on c.Id equals d.ComputerId
                                   where d.SizeBytes > 0
                                   select new { c.Id, c.Name, c.Platform, c.LastScanUtc, d.Drive, d.Label, d.SizeBytes, d.FreeBytes }).ToListAsync(ct);
                foreach (var d in disks)
                {
                    if (s.SystemDriveOnly && !IsSystemDrive(d.Drive, d.Platform))
                        continue;
                    var freePercent = d.FreeBytes * 100.0 / d.SizeBytes;
                    var freeGb = d.FreeBytes / (double)(1L << 30);
                    // Beide Grenzen müssen unterschritten sein: 300 GB frei auf 4 TB sind nur 7 %, aber kein Problem.
                    if (s.Percent > 0 && freePercent >= s.Percent || s.Gigabytes > 0 && freeGb >= s.Gigabytes)
                        continue;
                    var critical = s.Percent > 0 && freePercent < s.Percent / 2.0 || s.Gigabytes > 0 && freeGb < s.Gigabytes / 4.0;
                    findings.Add(new AlertFinding($"c{d.Id}/{d.Drive}", d.Id, d.Name, string.IsNullOrWhiteSpace(d.Label) ? d.Drive : $"{d.Drive} {d.Label}",
                        L["{0} of {1} free ({2} %)", Size(d.FreeBytes), Size(d.SizeBytes), freePercent.ToString("0.0", CultureInfo.CurrentCulture)],
                        critical ? NotificationSeverity.Error : NotificationSeverity.Warning, 100 - freePercent, d.LastScanUtc, $"computers/{d.Id}?tab=disks"));
                }
                break;
            }
            case AlertKind.DiskHealth:
            {
                // Jeder Scan legt die Platten neu an, ihre Id taugt also nicht als Schlüssel. Ohne Seriennummer zählt die Reihenfolge
                // unter den gleichen Modellen des Rechners, damit zwei baugleiche Platten zwei Probleme bleiben.
                var all = db.Set<ComputerPhysicalDisk>();
                var disks = await (from c in computers
                                   join d in all on c.Id equals d.ComputerId
                                   where d.Health == "Warning" || d.Health == "Unhealthy"
                                   select new
                                   {
                                       c.Id, c.Name, c.LastScanUtc, d.Model, d.SerialNumber, d.SizeBytes, d.Health,
                                       Before = all.Count(o => o.ComputerId == d.ComputerId && o.Model == d.Model && (o.SerialNumber == null || o.SerialNumber == "") && o.Id < d.Id),
                                   }).ToListAsync(ct);
                foreach (var d in disks)
                {
                    var unhealthy = d.Health == "Unhealthy";
                    var disk = !string.IsNullOrWhiteSpace(d.SerialNumber) ? d.SerialNumber : d.Before == 0 ? d.Model : $"{d.Model}#{d.Before + 1}";
                    findings.Add(new AlertFinding($"c{d.Id}/{disk}", d.Id, d.Name, d.SizeBytes > 0 ? $"{d.Model} ({Size(d.SizeBytes)})" : d.Model,
                        unhealthy ? L["Unhealthy"] : L["Warning"], unhealthy ? NotificationSeverity.Error : NotificationSeverity.Warning, DataUtc: d.LastScanUtc,
                        Path: $"computers/{d.Id}?tab=hardware"));
                }
                break;
            }
            case AlertKind.AntivirusProblem:
            {
                // Ob ein anderes Virenschutzprogramm schützt, entscheidet Computer.AntivirusProblem; das geht nur im Speicher.
                var candidates = await computers.Where(c => c.AntivirusDefinitionsOutdated == true || c.DefenderEnabled != null && c.DefenderRealTime != true)
                    .Select(c => new { c.Id, c.Name, c.LastScanUtc, c.DefenderEnabled, c.DefenderRealTime, c.AntivirusProducts, c.AntivirusDefinitionsOutdated })
                    .ToListAsync(ct);
                foreach (var c in candidates)
                {
                    var probe = new Computer
                    {
                        Name = c.Name, LastScanUtc = c.LastScanUtc, DefenderEnabled = c.DefenderEnabled, DefenderRealTime = c.DefenderRealTime,
                        AntivirusProducts = c.AntivirusProducts,
                    };
                    var unprotected = probe.AntivirusProblem;
                    if (!unprotected && c.AntivirusDefinitionsOutdated != true)
                        continue;
                    findings.Add(new AlertFinding($"c{c.Id}", c.Id, c.Name, string.IsNullOrWhiteSpace(c.AntivirusProducts) ? null : c.AntivirusProducts,
                        unprotected ? L["No real-time protection"] : L["Definitions outdated"], unprotected ? NotificationSeverity.Error : NotificationSeverity.Warning,
                        DataUtc: c.LastScanUtc, Path: $"computers/{c.Id}?tab=security"));
                }
                break;
            }
            case AlertKind.FirewallOff:
            {
                var off = await computers.Where(c => c.FirewallDomain == false || c.FirewallPrivate == false || c.FirewallPublic == false || c.MacFirewall == false)
                    .Select(c => new { c.Id, c.Name, c.LastScanUtc, c.FirewallDomain, c.FirewallPrivate, c.FirewallPublic, c.MacFirewall }).ToListAsync(ct);
                foreach (var c in off)
                {
                    var profiles = new List<string>();
                    if (c.FirewallDomain == false)
                        profiles.Add(L["Domain"]);
                    if (c.FirewallPrivate == false)
                        profiles.Add(L["Private"]);
                    if (c.FirewallPublic == false)
                        profiles.Add(L["Public"]);
                    if (c.MacFirewall == false)
                        profiles.Add(L["Firewall"]);
                    findings.Add(new AlertFinding($"c{c.Id}", c.Id, c.Name, null, string.Join(", ", profiles), NotificationSeverity.Warning,
                        DataUtc: c.LastScanUtc, Path: $"computers/{c.Id}?tab=security"));
                }
                break;
            }
            case AlertKind.EncryptionOff:
            {
                var open = await computers.Where(c => c.SystemDriveProtected == false).Select(c => new { c.Id, c.Name, c.LastScanUtc, c.Platform }).ToListAsync(ct);
                findings.AddRange(open.Select(c => new AlertFinding($"c{c.Id}", c.Id, c.Name, null,
                    c.Platform == OsPlatform.MacOS ? L["FileVault off"] : L["BitLocker off"], NotificationSeverity.Warning, DataUtc: c.LastScanUtc,
                    Path: $"computers/{c.Id}?tab=security")));
                break;
            }
            case AlertKind.SecurityUpdatesPending:
            {
                var waiting = await computers.Where(c => c.UpdatePendingSecurityCount > 0 && (c.UpdateLastInstallUtc == null || c.UpdateLastInstallUtc < cutoff))
                    .Select(c => new { c.Id, c.Name, c.LastScanUtc, c.UpdatePendingSecurityCount, c.UpdateLastInstallUtc }).ToListAsync(ct);
                findings.AddRange(waiting.Select(c => new AlertFinding($"c{c.Id}", c.Id, c.Name,
                    c.UpdateLastInstallUtc is { } installed ? Ago(now - installed, L) : L["unknown"],
                    c.UpdatePendingSecurityCount == 1 ? L["1 security update"] : L["{0} security updates", c.UpdatePendingSecurityCount!], NotificationSeverity.Warning, DataUtc: c.LastScanUtc, Path: $"computers/{c.Id}?tab=security")));
                break;
            }
            case AlertKind.RebootPending:
            {
                var pending = await computers.Where(c => c.UpdateRebootRequired == true && c.LastBootUtc != null && c.LastBootUtc < cutoff)
                    .Select(c => new { c.Id, c.Name, c.LastScanUtc, c.LastBootUtc }).ToListAsync(ct);
                findings.AddRange(pending.Select(c => new AlertFinding($"c{c.Id}", c.Id, c.Name, null, Ago(now - c.LastBootUtc!.Value, L),
                    NotificationSeverity.Warning, DataUtc: c.LastScanUtc, Path: $"computers/{c.Id}?tab=security")));
                break;
            }
            case AlertKind.NotSeen:
            {
                // Letztes Lebenszeichen wie Computer.LastSignOfLifeUtc; ein Rechner ohne jedes Zeichen zählt ab dem Anlegen.
                var all = await computers.Where(c => c.CreatedUtc < cutoff)
                    .Select(c => new { c.Id, c.Name, c.CreatedUtc, c.DirectoryLastLogonUtc, c.LastSeenUtc, c.AgentLastSeenUtc }).ToListAsync(ct);
                foreach (var c in all)
                {
                    var last = new[] { c.DirectoryLastLogonUtc, c.LastSeenUtc, c.AgentLastSeenUtc }.Max();
                    if ((last ?? c.CreatedUtc) >= cutoff)
                        continue;
                    findings.Add(new AlertFinding($"c{c.Id}", c.Id, c.Name, null, last is { } seen ? Ago(now - seen, L) : L["never"],
                        NotificationSeverity.Warning, Path: $"computers/{c.Id}"));
                }
                break;
            }
            case AlertKind.ScanOutdated:
            {
                var old = await computers.Where(c => c.LastScanUtc < cutoff || c.LastScanUtc == null && c.CreatedUtc < cutoff)
                    .Select(c => new Computer
                    {
                        Id = c.Id, Name = c.Name, LastScanUtc = c.LastScanUtc, LastScanError = c.LastScanError, LastScanFailure = c.LastScanFailure,
                        LastScanFailureName = c.LastScanFailureName,
                    }).ToListAsync(ct);
                // Warum: „offline“ oder „Adresse hat jetzt PC-02“ statt der rohen Meldung des Transports.
                findings.AddRange(old.Select(c => new AlertFinding($"c{c.Id}", c.Id, c.Name, ScanFailures.Label(c, L),
                    c.LastScanUtc is { } scanned ? Ago(now - scanned, L) : L["never"], NotificationSeverity.Warning, Path: $"computers/{c.Id}")));
                break;
            }
            case AlertKind.BatteryWorn:
            {
                if (s.Percent <= 0)
                    break;
                var worn = await computers.Where(c => c.BatteryPresent == true && c.BatteryHealthPercent != null && c.BatteryHealthPercent < s.Percent)
                    .Select(c => new { c.Id, c.Name, c.LastScanUtc, c.BatteryHealthPercent }).ToListAsync(ct);
                findings.AddRange(worn.Select(c => new AlertFinding($"c{c.Id}", c.Id, c.Name, null, L["{0} % of the original capacity", c.BatteryHealthPercent!],
                    c.BatteryHealthPercent < s.Percent / 2.0 ? NotificationSeverity.Error : NotificationSeverity.Warning, 100 - c.BatteryHealthPercent,
                    c.LastScanUtc, $"computers/{c.Id}?tab=hardware")));
                break;
            }
            case AlertKind.WarrantyEnding:
            {
                var today = DateOnly.FromDateTime(now);
                var limit = today.AddDays(Math.Max(1, s.Days));
                var ending = await computers.Where(c => c.WarrantyUntil != null && c.WarrantyUntil <= limit)
                    .Select(c => new { c.Id, c.Name, c.WarrantyUntil }).ToListAsync(ct);
                findings.AddRange(ending.Select(c =>
                {
                    var until = c.WarrantyUntil!.Value;
                    var date = until.ToString("d", CultureInfo.CurrentCulture);
                    var value = until < today ? L["ended on {0}", date] : L["ends on {0}", date];
                    // Der Schlüssel trägt das Datum: Eine verlängerte Garantie ist ein anderes Ende.
                    return new AlertFinding($"c{c.Id}/{until:yyyy-MM-dd}", c.Id, c.Name, null, value, NotificationSeverity.Warning, Path: $"computers/{c.Id}");
                }));
                break;
            }
            case AlertKind.ServiceStopped:
            {
                var only = Patterns(s.Services);
                var except = Patterns(s.Exclude);
                var stopped = await (from c in computers
                                     join v in db.Services on c.Id equals v.ComputerId
                                     where v.StartMode == "Auto" && v.State == "Stopped"
                                     select new { c.Id, Computer = c.Name, c.LastScanUtc, Service = v.Name, v.DisplayName, v.DelayedStart, v.TriggerStart, v.ExitCode })
                    .ToListAsync(ct);
                foreach (var v in stopped)
                {
                    if (Matches(except, v.Service, v.DisplayName))
                        continue;
                    // Ohne eigene Liste fehlen, was gewollt ruht: verzögert oder auf Anstoß gestartet, oder ohne Fehler beendet.
                    if (only.Count > 0 ? !Matches(only, v.Service, v.DisplayName) : v.DelayedStart == true || v.TriggerStart == true || v.ExitCode == 0)
                        continue;
                    var crashed = v.ExitCode is { } exit and not 0 and not ServiceNeverStarted;
                    findings.Add(new AlertFinding($"c{v.Id}/{v.Service}", v.Id, v.Computer,
                        string.IsNullOrEmpty(v.DisplayName) || v.DisplayName == v.Service ? v.Service : $"{v.DisplayName} ({v.Service})",
                        v.ExitCode is { } code and not 0 ? L["stopped, exit {0}", ComputerWindowsService.ExitCodeText(code)] : L["stopped"],
                        crashed ? NotificationSeverity.Error : NotificationSeverity.Warning, DataUtc: v.LastScanUtc, Path: $"computers/{v.Id}?tab=services"));
                }
                break;
            }
            case AlertKind.DeviceUnreachable:
            {
                // Nur Geräte, deren Bereich seit ihrer letzten Sichtung gescannt wurde: Ohne Scan weiß niemand, ob sie fehlen.
                var hoursAgo = now.AddHours(-Math.Max(1, s.Hours));
                var missing = await db.NetworkDevices.AsNoTracking()
                    .Where(d => d.NetworkRangeId != null && d.LastSeenUtc < hoursAgo && d.NetworkRange!.LastScanUtc > d.LastSeenUtc)
                    .Select(d => new { d.Id, d.Name, d.DiscoveredName, d.IpAddress, d.DetectedKind, d.KindOverride, d.LastSeenUtc, d.NetworkRange!.LastScanUtc })
                    .ToListAsync(ct);
                findings.AddRange(missing.Where(d => s.Includes(d.KindOverride ?? d.DetectedKind)).Select(d =>
                {
                    var name = d.Name ?? d.DiscoveredName;
                    return new AlertFinding($"d{d.Id}", null, name ?? d.IpAddress, name is null ? null : d.IpAddress, L["{0} ago", Age(now - d.LastSeenUtc, L)],
                        NotificationSeverity.Error, DataUtc: d.LastScanUtc, Path: $"devices/{d.Id}", DeviceId: d.Id);
                }));
                break;
            }
            case AlertKind.SupplyLow:
            {
                if (s.Percent <= 0)
                    break;
                var supplies = await (from d in db.NetworkDevices
                                      join supply in db.DeviceSupplies on d.Id equals supply.NetworkDeviceId
                                      // Nur was jetzt als Drucker gilt: Umgestufte Geräte behalten alte Materialstände, die niemand mehr auffrischt.
                                      where supply.Capacity > 0 && supply.Level >= 0 && (d.KindOverride ?? d.DetectedKind) == DeviceKind.Printer
                                      select new { d.Id, d.Name, d.DiscoveredName, d.IpAddress, d.LastSeenUtc, supply.Description, supply.Level, supply.Capacity }).ToListAsync(ct);
                foreach (var x in supplies)
                {
                    // Wie DeviceSupply.Percent; das ist nur in C# berechnet.
                    var percent = new DeviceSupply { Description = x.Description, Level = x.Level, Capacity = x.Capacity }.Percent ?? 100;
                    if (percent >= s.Percent)
                        continue;
                    findings.Add(new AlertFinding($"d{x.Id}/{x.Description}", null, x.Name ?? x.DiscoveredName ?? x.IpAddress, x.Description,
                        L["{0} %", percent], percent == 0 ? NotificationSeverity.Error : NotificationSeverity.Warning, 100 - percent, x.LastSeenUtc,
                        $"devices/{x.Id}", x.Id));
                }
                break;
            }
            case AlertKind.SubnetFull:
            {
                if (addresses is null || s.Percent <= 0 && s.Addresses <= 0)
                    break;
                foreach (var view in await addresses.GetViewsAsync(ct))
                {
                    var total = view.Addresses.Count;
                    if (total == 0)
                        continue;
                    var free = view.Count(Inventory.Core.IpAddressStatus.Free);
                    var freePercent = free * 100.0 / total;
                    if (s.Percent > 0 && freePercent >= s.Percent || s.Addresses > 0 && free >= s.Addresses)
                        continue;
                    var critical = free == 0 || s.Percent > 0 && freePercent < s.Percent / 2.0 || s.Addresses > 0 && free < s.Addresses / 4.0;
                    findings.Add(new AlertFinding($"s{view.Subnet.Id}", null, view.Subnet.Name, view.Subnet.Cidr,
                        L["{0} of {1} free ({2} %)", free, total, freePercent.ToString("0.0", CultureInfo.CurrentCulture)],
                        critical ? NotificationSeverity.Error : NotificationSeverity.Warning, 100 - freePercent, Path: $"ip-addresses/{view.Subnet.Id}"));
                }
                break;
            }
            case AlertKind.HostDisconnected:
            {
                var hosts = await db.HypervisorHosts.AsNoTracking().Where(h => !h.Connected).Select(h => new { h.Id, h.Name, h.Cluster, h.SeenUtc }).ToListAsync(ct);
                findings.AddRange(hosts.Select(h => new AlertFinding($"h{h.Id}", null, h.Name, h.Cluster, L["not connected"], NotificationSeverity.Error,
                    DataUtc: h.SeenUtc, Path: "virtualization")));
                break;
            }
        }
        // Gleiche Schlüssel (zwei baugleiche Platten ohne Seriennummer) wären dasselbe Problem.
        return findings.DistinctBy(f => f.Key).OrderByDescending(f => f.Level).ThenBy(f => f.Subject, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.Detail, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Wie lange etwas her ist, grob: Minuten, Stunden oder Tage.</summary>
    public static string Age(TimeSpan span, IStringLocalizer L) => span switch
    {
        { TotalHours: < 2 } => L["{0} minutes", Math.Max(1, (int)span.TotalMinutes)],
        { TotalDays: < 2 } => L["{0} hours", (int)span.TotalHours],
        _ => L["{0} days", (int)span.TotalDays],
    };

    /// <summary>Vor wie vielen Tagen, ganz gezählt.</summary>
    private static string Ago(TimeSpan span, IStringLocalizer L) => (int)span.TotalDays switch
    {
        <= 0 => L["today"],
        1 => L["1 day ago"],
        var days => L["{0} days ago", days],
    };

    public static string Size(long bytes) => bytes switch
    {
        >= 100L << 30 => string.Create(CultureInfo.CurrentCulture, $"{bytes / (double)(1L << 30):N0} GB"),
        >= 1L << 30 => string.Create(CultureInfo.CurrentCulture, $"{bytes / (double)(1L << 30):0.#} GB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / (double)(1L << 20):N0} MB"),
    };
}
