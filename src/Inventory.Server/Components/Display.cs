using System.Globalization;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Services;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace Inventory.Server.Components;

/// <summary>Anzeigetexte für die Oberfläche; alle Texte englisch, übersetzt über den <see cref="IStringLocalizer"/>.</summary>
public sealed class Display(IStringLocalizer<SharedResource> localizer, BrowserTime browserTime)
{
    private string T(string text) => localizer[text];

    private string T(string text, params object[] args) => localizer[text, args];

    /// <summary>Überschrift einer Trefferart der globalen Suche, wie der Menüpunkt dazu.</summary>
    public string SearchKindName(SearchKind kind) => kind switch
    {
        SearchKind.Computer => T("Computers"),
        SearchKind.Device => T("Devices"),
        SearchKind.Subnet => T("Subnets"),
        SearchKind.Software => T("Software"),
        SearchKind.Update => T("Updates"),
        SearchKind.Package => T("Packages"),
        SearchKind.Deployment => T("Deployments"),
        SearchKind.Collection => T("Collections"),
        SearchKind.Report => T("Reports"),
        SearchKind.Schedule => T("Schedules"),
        SearchKind.Licence => T("Licences"),
        SearchKind.VirtualHost => T("Virtualization hosts"),
        SearchKind.LogSource => T("Log sources"),
        _ => kind.ToString(),
    };

    /// <summary>Dasselbe Symbol wie im Menü.</summary>
    public static string SearchKindIcon(SearchKind kind) => kind switch
    {
        SearchKind.Computer => Icons.Material.Filled.Computer,
        SearchKind.Device => Icons.Material.Filled.Router,
        SearchKind.Subnet => Icons.Material.Filled.Lan,
        SearchKind.Software => Icons.Material.Filled.Apps,
        SearchKind.Update => Icons.Material.Filled.SystemUpdateAlt,
        SearchKind.Package => Icons.Material.Filled.Inventory2,
        SearchKind.Deployment => Icons.Material.Filled.RocketLaunch,
        SearchKind.Collection => Icons.Material.Filled.Folder,
        SearchKind.Report => Icons.Material.Filled.Assessment,
        SearchKind.Schedule => Icons.Material.Filled.Schedule,
        SearchKind.Licence => Icons.Material.Filled.WorkspacePremium,
        SearchKind.VirtualHost => Icons.Material.Filled.Dns,
        SearchKind.LogSource => Icons.Material.Filled.Description,
        _ => Icons.Material.Filled.Search,
    };

    /// <summary>Kurzinfo, Grund und Zeitpunkt eines Treffers in einer Zeile.</summary>
    public string SearchHitDetails(SearchHit hit) =>
        string.Join(" · ", new[] { hit.Subtitle, hit.Match, hit.Utc is null ? null : LocalTime(hit.Utc) }.Where(p => !string.IsNullOrWhiteSpace(p)));

    public string Transport(TransportKind kind) => kind switch
    {
        TransportKind.SmbService => T("SMB + service"),
        TransportKind.WinRm => "WinRM",
        TransportKind.Agent => T("Agent"),
        _ => kind.ToString(),
    };

    public string AlertKind(AlertKind kind) => kind switch
    {
        Inventory.Core.Model.AlertKind.CollectionEntered => T("A computer enters a collection"),
        Inventory.Core.Model.AlertKind.CollectionCount => T("A collection reaches a number of members"),
        Inventory.Core.Model.AlertKind.DeploymentFailed => T("A deployment finishes with failures"),
        Inventory.Core.Model.AlertKind.ScheduleFailed => T("A schedule fails or is missed"),
        Inventory.Core.Model.AlertKind.AdSyncFailed => T("The Active Directory synchronization fails"),
        Inventory.Core.Model.AlertKind.BackupFailed => T("The database backup fails"),
        Inventory.Core.Model.AlertKind.UpdateFailed => T("The update of the server fails"),
        Inventory.Core.Model.AlertKind.NewComputer => T("A computer is added"),
        Inventory.Core.Model.AlertKind.NewDevice => T("A new device appears on the network"),
        Inventory.Core.Model.AlertKind.ScanErrors => T("Scan errors reach a number of computers"),
        Inventory.Core.Model.AlertKind.LicenseExceeded => T("A licence is exceeded"),
        Inventory.Core.Model.AlertKind.PluginFailed => T("A plugin job fails"),
        Inventory.Core.Model.AlertKind.ApprovalRequested => T("A deployment waits for approval"),
        Inventory.Core.Model.AlertKind.ServerCertificate => T("The HTTPS certificate of the server expires soon or cannot be loaded"),
        Inventory.Core.Model.AlertKind.DiskFull => T("A drive is almost full"),
        Inventory.Core.Model.AlertKind.DiskHealth => T("A disk reports a health problem"),
        Inventory.Core.Model.AlertKind.AntivirusProblem => T("Antivirus protection is off or outdated"),
        Inventory.Core.Model.AlertKind.FirewallOff => T("The firewall is off"),
        Inventory.Core.Model.AlertKind.EncryptionOff => T("The system drive is not encrypted"),
        Inventory.Core.Model.AlertKind.SecurityUpdatesPending => T("Security updates are pending too long"),
        Inventory.Core.Model.AlertKind.RebootPending => T("A restart is pending too long"),
        Inventory.Core.Model.AlertKind.NotSeen => T("A computer has not been seen for a while"),
        Inventory.Core.Model.AlertKind.ScanOutdated => T("The last scan is too old"),
        Inventory.Core.Model.AlertKind.BatteryWorn => T("A battery is worn"),
        Inventory.Core.Model.AlertKind.WarrantyEnding => T("A warranty ends soon"),
        Inventory.Core.Model.AlertKind.DeviceUnreachable => T("A network device is unreachable"),
        Inventory.Core.Model.AlertKind.SupplyLow => T("Printer supplies run low"),
        Inventory.Core.Model.AlertKind.SubnetFull => T("A subnet is almost full"),
        Inventory.Core.Model.AlertKind.HostDisconnected => T("A virtualization host is not connected"),
        Inventory.Core.Model.AlertKind.ServiceStopped => T("An automatic service is not running"),
        _ => kind.ToString(),
    };

    /// <summary>Kurzname des Problems einer Prüfung, wie in den Nachrichten.</summary>
    /// <summary>Starttyp eines Dienstes wie Windows ihn nennt, ergänzt um verzögerten und Trigger-Start.</summary>
    public string ServiceStart(Inventory.Core.Model.ComputerWindowsService service) => (service.StartMode, service.DelayedStart == true, service.TriggerStart == true) switch
    {
        ("Auto", true, true) => T("Auto (delayed, trigger)"),
        ("Auto", true, false) => T("Auto (delayed)"),
        ("Auto", false, true) => T("Auto (trigger)"),
        ("Manual", _, true) => T("Manual (trigger)"),
        _ => service.StartMode ?? "",
    };

    /// <summary>Zustand eines Dienstes, bei einem beendeten mit dem Exit-Code, wenn er nicht 0 ist.</summary>
    public string ServiceState(Inventory.Core.Model.ComputerWindowsService service) =>
        service is { State: "Stopped", ExitCode: { } code and not 0 } ? $"{service.State} ({T("exit {0}", Inventory.Core.Model.ComputerWindowsService.ExitCodeText(code))})" : service.State ?? "";

    public string AlertProblem(AlertKind kind) => kind switch
    {
        Inventory.Core.Model.AlertKind.DiskFull => T("Disk almost full"),
        Inventory.Core.Model.AlertKind.DiskHealth => T("Disk reports a problem"),
        Inventory.Core.Model.AlertKind.AntivirusProblem => T("Antivirus problem"),
        Inventory.Core.Model.AlertKind.FirewallOff => T("Firewall off"),
        Inventory.Core.Model.AlertKind.EncryptionOff => T("System drive not encrypted"),
        Inventory.Core.Model.AlertKind.SecurityUpdatesPending => T("Security updates pending"),
        Inventory.Core.Model.AlertKind.RebootPending => T("Restart pending"),
        Inventory.Core.Model.AlertKind.NotSeen => T("Not seen for a while"),
        Inventory.Core.Model.AlertKind.ScanOutdated => T("Scan outdated"),
        Inventory.Core.Model.AlertKind.BatteryWorn => T("Battery worn"),
        Inventory.Core.Model.AlertKind.WarrantyEnding => T("Warranty ending"),
        Inventory.Core.Model.AlertKind.DeviceUnreachable => T("Device unreachable"),
        Inventory.Core.Model.AlertKind.SupplyLow => T("Supplies low"),
        Inventory.Core.Model.AlertKind.SubnetFull => T("Subnet almost full"),
        Inventory.Core.Model.AlertKind.HostDisconnected => T("Host not connected"),
        Inventory.Core.Model.AlertKind.ServiceStopped => T("Service not running"),
        _ => AlertKind(kind),
    };

    /// <summary>Woran Inventory erkennt, dass zwei Adressen dasselbe Gerät sind.</summary>
    public string SameDeviceReason(SameDeviceReason reason) => reason switch
    {
        Inventory.Core.SameDeviceReason.Interfaces => T("interface table"),
        Inventory.Core.SameDeviceReason.MacAddress => T("same MAC address"),
        Inventory.Core.SameDeviceReason.SerialNumber => T("same serial number"),
        Inventory.Core.SameDeviceReason.SnmpName => T("same SNMP name"),
        Inventory.Core.SameDeviceReason.SnmpEngineId => T("same SNMP engine ID"),
        _ => T("by hand"),
    };

    public string DeviceKind(DeviceKind kind) => kind switch
    {
        Inventory.Core.Model.DeviceKind.Printer => T("Printer"),
        Inventory.Core.Model.DeviceKind.Switch => T("Switch"),
        Inventory.Core.Model.DeviceKind.Router => T("Router"),
        Inventory.Core.Model.DeviceKind.Firewall => T("Firewall"),
        Inventory.Core.Model.DeviceKind.AccessPoint => T("Access point"),
        Inventory.Core.Model.DeviceKind.Storage => T("Storage (NAS)"),
        Inventory.Core.Model.DeviceKind.Linux => T("Linux/Unix"),
        Inventory.Core.Model.DeviceKind.Windows => T("Windows"),
        Inventory.Core.Model.DeviceKind.Hypervisor => T("Hypervisor"),
        Inventory.Core.Model.DeviceKind.Camera => T("Camera"),
        Inventory.Core.Model.DeviceKind.Phone => T("IP phone"),
        Inventory.Core.Model.DeviceKind.Ups => T("UPS"),
        Inventory.Core.Model.DeviceKind.Management => T("Server management"),
        Inventory.Core.Model.DeviceKind.Iot => T("IoT / media"),
        Inventory.Core.Model.DeviceKind.Apple => T("Apple"),
        _ => T("Unknown type"),
    };

    /// <summary>MudBlazor-Symbolpfade je Geräteart und Rechnerrolle, für die Karten im Browser.</summary>
    public static Dictionary<string, string> MapIconPaths()
    {
        var paths = Enum.GetValues<DeviceKind>().ToDictionary(k => k.ToString(), DeviceIcon);
        paths[nameof(ChassisKind.Desktop)] = Icons.Material.Filled.DesktopWindows;
        paths[nameof(ChassisKind.Laptop)] = Icons.Material.Filled.LaptopWindows;
        paths[nameof(ChassisKind.Server)] = Icons.Material.Filled.Dns;
        paths[nameof(ChassisKind.VirtualMachine)] = Icons.Material.Filled.Cloud;
        paths[nameof(ChassisKind.Tablet)] = Icons.Material.Filled.TabletMac;
        return paths;
    }

    public static string DeviceIcon(DeviceKind kind) => kind switch
    {
        Inventory.Core.Model.DeviceKind.Printer => MudBlazor.Icons.Material.Filled.Print,
        Inventory.Core.Model.DeviceKind.Switch => MudBlazor.Icons.Material.Filled.Hub,
        Inventory.Core.Model.DeviceKind.Router => MudBlazor.Icons.Material.Filled.Router,
        Inventory.Core.Model.DeviceKind.Firewall => MudBlazor.Icons.Material.Filled.Security,
        Inventory.Core.Model.DeviceKind.AccessPoint => MudBlazor.Icons.Material.Filled.Wifi,
        Inventory.Core.Model.DeviceKind.Storage => MudBlazor.Icons.Material.Filled.Storage,
        Inventory.Core.Model.DeviceKind.Linux => MudBlazor.Icons.Material.Filled.Terminal,
        Inventory.Core.Model.DeviceKind.Windows => MudBlazor.Icons.Material.Filled.Computer,
        Inventory.Core.Model.DeviceKind.Hypervisor => MudBlazor.Icons.Material.Filled.Layers,
        Inventory.Core.Model.DeviceKind.Camera => MudBlazor.Icons.Material.Filled.Videocam,
        Inventory.Core.Model.DeviceKind.Phone => MudBlazor.Icons.Material.Filled.Phone,
        Inventory.Core.Model.DeviceKind.Ups => MudBlazor.Icons.Material.Filled.BatteryChargingFull,
        Inventory.Core.Model.DeviceKind.Management => MudBlazor.Icons.Material.Filled.SettingsRemote,
        Inventory.Core.Model.DeviceKind.Iot => MudBlazor.Icons.Material.Filled.DevicesOther,
        Inventory.Core.Model.DeviceKind.Apple => MudBlazor.Icons.Material.Filled.PhoneIphone,
        _ => MudBlazor.Icons.Material.Filled.QuestionMark,
    };

    /// <summary>Der Auslöser einer Regel samt Sammlung und Schwelle.</summary>
    /// <summary>Wert eines eigenen Inventarfelds zur Anzeige: Ja/Nein, Datum in der Schreibweise der Sprache, Zahl mit Trennzeichen.</summary>
    public string CustomValue(Inventory.Core.Abstractions.CustomFieldKind kind, string? value) => value is null ? "" : kind switch
    {
        Inventory.Core.Abstractions.CustomFieldKind.Bool => value == "true" ? T("yes") : T("no"),
        Inventory.Core.Abstractions.CustomFieldKind.Date when DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            => date.ToString("d", CultureInfo.CurrentCulture),
        Inventory.Core.Abstractions.CustomFieldKind.Number when decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            => number.ToString("#,##0.########", CultureInfo.CurrentCulture),
        _ => value,
    };

    public string IpStatus(IpAddressStatus status) => status switch
    {
        IpAddressStatus.Free => T("Free"),
        IpAddressStatus.Stale => T("Stale"),
        IpAddressStatus.DnsOnly => T("DNS only"),
        IpAddressStatus.InUse => T("In use"),
        IpAddressStatus.Excluded => T("Excluded range"),
        IpAddressStatus.Reserved => T("Reserved"),
        _ => status.ToString(),
    };

    /// <summary>Reihenfolge der Zustände in Belegungsbalken, Legende und Filter: belegt zuerst, frei zuletzt.</summary>
    public static readonly IReadOnlyList<IpAddressStatus> IpStatusOrder =
        [IpAddressStatus.InUse, IpAddressStatus.DnsOnly, IpAddressStatus.Stale, IpAddressStatus.Reserved, IpAddressStatus.Excluded, IpAddressStatus.Free];

    /// <summary>
    /// Farbe einer Adresse; Adresskarte, Belegungsbalken, Legende, Filter und Liste nehmen alle diese, damit sie gleich aussehen.
    /// Wie eine Ampel von belegt (rot) über nur DNS (orange) und veraltet (gelb) bis frei (grün); reserviert in der Hausfarbe,
    /// ausgenommen grau. Frei ist das volle Grün des Themes: aufgehellt wirkt es türkis. Orange und Gelb sind feste Werte: Die
    /// Warnfarbe von MudBlazor ist im Dunkelmodus fast gelb und wäre von „veraltet“ kaum zu unterscheiden.
    /// </summary>
    public static string IpStatusColor(IpAddressStatus status) => status switch
    {
        IpAddressStatus.InUse => "var(--mud-palette-error)",
        IpAddressStatus.DnsOnly => "#f97316",
        IpAddressStatus.Stale => "#facc15",
        IpAddressStatus.Reserved => "var(--mud-palette-primary)",
        IpAddressStatus.Excluded => "var(--mud-palette-gray-default)",
        _ => "var(--mud-palette-success)",
    };

    /// <summary>Schriftfarbe auf einer Kachel der Adresskarte, lesbar auf <see cref="IpStatusColor"/>.</summary>
    public static string IpStatusTextColor(IpAddressStatus status) => status switch
    {
        // Fast schwarz erreicht auf Orange, Gelb, Grau und dem Grün beider Themes mindestens 4,5:1; weiß auf dem hellen Grün nur 3,8:1.
        IpAddressStatus.DnsOnly or IpAddressStatus.Stale or IpAddressStatus.Excluded or IpAddressStatus.Free => "#111827",
        // Die Hausfarbe ist hell dunkelblau, dunkel hellblau: die Flächenfarbe (weiß bzw. fast schwarz) ist auf beiden lesbar.
        IpAddressStatus.Reserved => "var(--mud-palette-surface)",
        _ => "#ffffff",
    };

    public string IpEvidence(IpEvidence e) => e.Kind switch
    {
        IpEvidenceKind.Ping => T("Ping reply"),
        IpEvidenceKind.Arp => T("MAC {0}", e.Text ?? ""),
        IpEvidenceKind.Gateway => T("Gateway"),
        IpEvidenceKind.Computer => T("Computer {0}", e.Text ?? ""),
        IpEvidenceKind.Device => T("Device {0}", e.Text ?? ""),
        IpEvidenceKind.RouterInterface => T("Router interface of {0}", e.Text ?? ""),
        IpEvidenceKind.VirtualMachine => T("VM {0}", e.Text ?? ""),
        IpEvidenceKind.ARecord => e.Status == IpAddressStatus.Stale ? T("A record {0} (outdated)", e.Text ?? "") : T("A record {0}", e.Text ?? ""),
        IpEvidenceKind.PtrRecord => e.Status == IpAddressStatus.Stale ? T("PTR {0} (outdated)", e.Text ?? "") : T("PTR {0}", e.Text ?? ""),
        IpEvidenceKind.Excluded => T("Excluded range"),
        IpEvidenceKind.Reservation => T("Reserved"),
        _ => e.Kind.ToString(),
    };

    public string Alert(AlertRule rule)
    {
        var text = AlertKind(rule.Kind);
        if (AlertRule.NeedsCollection(rule.Kind))
            text += $": {rule.Collection?.Name ?? "–"}";
        if (AlertRule.NeedsThreshold(rule.Kind))
            text += $" (≥ {rule.Threshold})";
        if (AlertRule.IsCheck(rule.Kind) && rule.Check is { } check)
        {
            var limits = rule.Kind switch
            {
                Inventory.Core.Model.AlertKind.DiskFull => string.Join(T(" and "), new[] { check.Percent > 0 ? $"< {check.Percent} %" : null, check.Gigabytes > 0 ? $"< {check.Gigabytes} GB" : null }
                    .OfType<string>()) + (check.SystemDriveOnly ? $", {T("system drive")}" : ""),
                Inventory.Core.Model.AlertKind.BatteryWorn or Inventory.Core.Model.AlertKind.SupplyLow => $"< {check.Percent} %",
                Inventory.Core.Model.AlertKind.SubnetFull => string.Join(T(" and "), new[] { check.Percent > 0 ? $"< {check.Percent} %" : null,
                    check.Addresses > 0 ? T("< {0} addresses", check.Addresses) : null }.OfType<string>()),
                Inventory.Core.Model.AlertKind.DeviceUnreachable => T("{0} hours", check.Hours),
                Inventory.Core.Model.AlertKind.ServiceStopped when !string.IsNullOrEmpty(check.Services) => check.Services.Length > 60 ? check.Services[..57] + "…" : check.Services,
                _ when AlertRule.UsesDays(rule.Kind) => T("{0} days", check.Days),
                _ => null,
            };
            if (limits is not null)
                text += $" ({limits})";
            if (AlertRule.IsComputerCheck(rule.Kind))
                text += $" · {(check.InCollection ? rule.Collection?.Name ?? "–" : T("All computers"))}";
            if (rule.DigestMinutes is { } minutes)
                text += $" · {T("daily at {0}", TimeSpan.FromMinutes(minutes).ToString(@"hh\:mm"))}";
        }
        return text;
    }

    public string Report(ReportSource source) => source switch
    {
        ReportSource.Computers => T("Computers"),
        ReportSource.Software => T("Installed software"),
        ReportSource.PendingUpdates => T("Pending updates"),
        ReportSource.Deployments => T("Deployments"),
        ReportSource.Changes => T("Changes"),
        _ => source.ToString(),
    };

    public string Webhook(WebhookFormat format) => format switch
    {
        WebhookFormat.Teams => "Microsoft Teams",
        WebhookFormat.Slack => "Slack",
        _ => T("Generic (JSON)"),
    };

    public string Channel(NotificationChannel channel) =>
        channel.Kind == NotificationKind.Email ? T("E-mail") : $"{T("Webhook")} – {Webhook(channel.WebhookFormat)}";

    /// <summary>Kurz: warum der letzte Scan nicht geklappt hat („offline“, „Adresse hat jetzt PC-02“); null, wenn er geklappt hat.</summary>
    public string? ScanFailureLabel(Computer computer) => ScanFailures.Label(computer, localizer);

    /// <summary>Was passiert ist und was zu tun ist; null, wenn der letzte Scan geklappt hat.</summary>
    public string? ScanFailureExplanation(Computer computer) => ScanFailures.Explanation(computer, localizer);

    /// <summary>Für den Tooltip in Listen: Erklärung, letzter erfolgreicher Scan und die Meldung des Transports.</summary>
    public string? ScanFailureTooltip(Computer computer) => computer.LastScanError is null ? null : string.Join(" ",
        ScanFailures.Explanation(computer, localizer),
        localizer["Last successful scan: {0}.", computer.LastScanUtc is null ? T("never") : LocalTime(computer.LastScanUtc)],
        localizer["Message: {0}", computer.LastScanError]);

    /// <summary>Symbol zur Ursache: erwartete Gründe sagen, was los ist; echte Fehler warnen.</summary>
    public static string ScanFailureIcon(ScanFailure? kind) => kind switch
    {
        ScanFailure.Offline => Icons.Material.Filled.PowerOff,
        ScanFailure.NotInDns => Icons.Material.Filled.Dns,
        ScanFailure.AddressTaken => Icons.Material.Filled.SwapHoriz,
        ScanFailure.VpnUnreachable or ScanFailure.VpnAddressTaken => Icons.Material.Filled.VpnLock,
        ScanFailure.AgentOffline or ScanFailure.AgentOnly => Icons.Material.Filled.SettingsRemote,
        ScanFailure.AgentBusy => Icons.Material.Filled.HourglassTop,
        ScanFailure.AccessDenied => Icons.Material.Filled.Lock,
        ScanFailure.Blocked => Icons.Material.Filled.Block,
        _ => Icons.Material.Filled.ErrorOutline,
    };

    /// <summary>Ergebnis eines Scans im Verlauf: „erfolgreich“ oder die Ursache wie in der Liste.</summary>
    public string ScanAttemptLabel(ScanAttempt attempt) => attempt switch
    {
        { Success: true, AnsweringName: { } other } => localizer["scanned, but {0} answered", ScanFailures.Short(other)],
        { Success: true } => T("successful"),
        _ => ScanFailures.Label(attempt.Failure ?? ScanFailure.Failed, attempt.AnsweringName, localizer),
    };

    /// <summary>Was bei einem Scan im Verlauf passiert ist; null bei einem gewöhnlichen Erfolg.</summary>
    public string? ScanAttemptExplanation(ScanAttempt attempt) => attempt switch
    {
        { Success: true, AnsweringName: { } other } =>
            localizer["Under this name the computer {0} answered; its data was stored here. Check the DNS entry and the name of the entry.", ScanFailures.Short(other)],
        { Success: true } => null,
        _ => ScanFailures.Explanation(attempt.Failure ?? ScanFailure.Failed, attempt.Address, attempt.AnsweringName, localizer),
    };

    public static string ScanAttemptIcon(ScanAttempt attempt) => attempt switch
    {
        { Success: true, AnsweringName: not null } => Icons.Material.Filled.SwapHoriz,
        { Success: true } => Icons.Material.Filled.CheckCircle,
        _ => ScanFailureIcon(attempt.Failure ?? ScanFailure.Failed),
    };

    /// <summary>Grün für Erfolg, gelb für den falschen Rechner, grau für erwartete Ursachen, rot für echte Fehler.</summary>
    public static Color ScanAttemptColor(ScanAttempt attempt) => attempt switch
    {
        { Success: true, AnsweringName: not null } => Color.Warning,
        { Success: true } => Color.Success,
        _ when ScanFailures.IsExpected(attempt.Failure ?? ScanFailure.Failed) => Color.Default,
        _ => Color.Error,
    };

    /// <summary>Dauer als „12 s“, „3:05 min“ oder „1:02:03 h“.</summary>
    public static string Duration(TimeSpan? duration) => duration switch
    {
        null => "–",
        { TotalSeconds: < 60 } d => $"{Math.Max(1, (int)Math.Round(d.TotalSeconds))} s",
        { TotalHours: < 1 } d => $"{d.Minutes}:{d.Seconds:00} min",
        { } d => $"{(int)d.TotalHours}:{d.Minutes:00}:{d.Seconds:00} h",
    };

    public string Agentless(AgentlessPolicy policy) => policy switch
    {
        AgentlessPolicy.Always => T("allowed for all jobs"),
        AgentlessPolicy.AgentInstallOnly => T("only to install the agent"),
        AgentlessPolicy.Never => T("never"),
        _ => policy.ToString(),
    };

    /// <summary>Ein Agent gilt als verbunden, solange sein letzter Kontakt nur wenige Minuten zurückliegt.</summary>
    public bool AgentConnected(Computer c) => c.AgentLastSeenUtc is { } seen && DateTime.UtcNow - seen < TimeSpan.FromMinutes(5);

    /// <summary>Wann der Rechner zuletzt unter seiner IP-Adresse gesehen wurde; null ohne Adresse.</summary>
    public string? IpSeen(Computer c) => c.IpAddress is null ? null
        : c.IpSeenUtc is { } seen ? T("Last seen at this address: {0}", LocalTime(seen))
        : T("Not confirmed yet: the computer has not answered at this address since the update");

    /// <summary>Woher eine Adresse im Verlauf stammt.</summary>
    public string IpOrigin(IpSource source) => source switch
    {
        IpSource.Probe => T("Reachability check"),
        IpSource.Agent => T("Agent"),
        IpSource.Scan => T("Inventory scan"),
        IpSource.DeviceScan => T("Device scan"),
        _ => source.ToString(),
    };

    /// <summary>
    /// Zeigt einen UTC-Zeitpunkt in der Ortszeit des Browsers, in der Schreibweise der aktuellen Sprache. Werte aus der Datenbank tragen keine Kennzeichnung und gelten als UTC.
    /// Bewusst nur diese eine Überladung: eine zweite für nicht-nullbare Werte würde von allen Pflichtfeldern (CreatedUtc,
    /// TimeUtc) gewählt und zeigte sie unumgerechnet an.
    /// </summary>
    public string LocalTime(DateTime? utc) =>
        utc is not { } value ? "–" : browserTime.ToLocal(value).ToString("g", CultureInfo.CurrentCulture);

    /// <summary>Zeigt eine Uhrzeit, die schon in der Ortszeit des Servers gespeichert ist (z. B. <see cref="Schedule.StartLocal"/>).</summary>
    public string WallTime(DateTime local) => local.ToString("g", CultureInfo.CurrentCulture);

    public string Bytes(long? bytes)
    {
        if (bytes is null)
            return "–";
        var gb = bytes.Value / 1024d / 1024 / 1024;
        return gb >= 10 ? $"{gb:N0} GB" : $"{gb:N1} GB";
    }

    /// <summary>Lizenzkanal von Windows in Worten, z. B. "OEM (pre-installed)" für OEM:DM.</summary>
    public string? LicenseChannel(string? channel) => channel switch
    {
        null => null,
        Contracts.LicenseChannels.OemDm => T("OEM (key in the firmware)"),
        Contracts.LicenseChannels.OemSlp or Contracts.LicenseChannels.OemNonSlp or Contracts.LicenseChannels.Oem => T("OEM (pre-installed)"),
        Contracts.LicenseChannels.Retail => T("Retail"),
        Contracts.LicenseChannels.VolumeMak => T("Volume licence (MAK)"),
        Contracts.LicenseChannels.VolumeGvlk => T("Volume licence (KMS / Active Directory)"),
        _ => channel,
    };

    public string Os(Computer c) =>
        c.OsName is null ? "–" : $"{c.OsName.Replace("Microsoft ", "")} {c.OsRelease}".Trim();

    /// <summary>Name der Plattform; "macOS" bleibt in jeder Sprache gleich.</summary>
    public string Platform(OsPlatform platform) => platform == OsPlatform.MacOS ? "macOS" : "Windows";

    /// <summary>
    /// Wie lange ein Mac noch versorgt wird, z. B. "letzte Version: macOS 15; Upgrade auf macOS 15 möglich; Sicherheitsupdates bis
    /// etwa Herbst 2027"; null für andere Rechner und unbekannte Intel-Modelle.
    /// </summary>
    public string? MacOsSupport(Computer c)
    {
        if (Core.MacOsSupport.Assess(c) is not { } a)
            return null;
        var parts = new List<string> { a.AppleSilicon ? T("receives the current macOS") : T("last version: macOS {0}", a.FinalMajor!) };
        if (a.UpgradeTo is not null)
            parts.Add(T("upgrade to macOS {0} possible", a.UpgradeTo));
        parts.Add(a.SecurityUpdates switch
        {
            true when a.SecurityUntilYear is { } year => T("security updates until about autumn {0} (estimate)", year),
            true => T("receives security updates (estimate)"),
            false when a.UpgradeTo is not null => T("no security updates any more – upgrade needed (estimate)"),
            false => T("no security updates any more – replace (estimate)"),
            null => T("macOS version unknown"),
        });
        return string.Join("; ", parts);
    }

    /// <summary>Art eines Mac-Programms: Architektur und Herkunft, z. B. "nur Intel (Rosetta), App Store".</summary>
    public string MacSoftwareKind(ComputerSoftware s) => string.Join(", ", new[]
    {
        s.Architecture switch
        {
            SoftwareArchitectures.Universal => T("Universal"),
            SoftwareArchitectures.AppleSilicon => "Apple Silicon",
            SoftwareArchitectures.Intel => T("Intel only (Rosetta)"),
            SoftwareArchitectures.IOS => T("iPhone/iPad app"),
            _ => null,
        },
        SoftwareOrigin(s.Origin),
        s.PerUser ? T("per user") : null,
    }.Where(p => p is not null));

    public string? SoftwareOrigin(string? origin) => origin switch
    {
        SoftwareOrigins.Apple => "Apple",
        SoftwareOrigins.AppStore => "App Store",
        SoftwareOrigins.IdentifiedDeveloper => T("identified developer"),
        SoftwareOrigins.Unknown => T("unknown developer"),
        _ => null,
    };

    /// <summary>Art eines Pakets auf dem Mac.</summary>
    public string MacPackageKind(string? kind) => kind switch
    {
        AppKinds.InstallerPackage => T("Installer package"),
        AppKinds.HomebrewFormula => T("Homebrew formula"),
        AppKinds.HomebrewCask => T("Homebrew cask"),
        _ => kind ?? "",
    };

    /// <summary>Kennzeichen der Plattform neben dem Betriebssystem; null für Windows (der Normalfall braucht keins).</summary>
    public static string? PlatformIcon(Computer c) => c.IsMac ? Icons.Custom.Brands.Apple : null;

    public string Field(RuleField field) => field switch
    {
        RuleField.ComputerName => T("Computer name"),
        RuleField.NameMismatch => T("Reported name differs"),
        RuleField.MissingInDirectory => T("Not (anymore) in Active Directory"),
        RuleField.DirectoryInactive => T("Presumably decommissioned"),
        RuleField.LocalAdmin => T("Local administrator"),
        RuleField.FirewallOff => T("Firewall (partly) off"),
        RuleField.AntivirusProblem => T("No real-time antivirus"),
        RuleField.RebootRequired => T("Reboot pending"),
        RuleField.PendingUpdates => T("Pending updates (count)"),
        RuleField.DaysSinceUpdate => T("Days since last update installation"),
        RuleField.RdpEnabled => T("Remote Desktop enabled"),
        RuleField.RdpWithoutNla => T("Remote Desktop without network level authentication"),
        RuleField.UacOff => T("User Account Control off"),
        RuleField.Smb1Enabled => T("SMB 1 enabled"),
        RuleField.CredentialGuard => T("Credential Guard running"),
        RuleField.MemoryIntegrity => T("Memory integrity on"),
        RuleField.LsaProtection => T("LSA protection on"),
        RuleField.BuiltinAdminEnabled => T("Built-in administrator account active"),
        RuleField.BuiltinAdminPasswordAgeDays => T("Built-in administrator: password age (days)"),
        RuleField.NotActivated => T("Windows not activated"),
        RuleField.PendingSecurityUpdates => T("Pending security updates (count)"),
        RuleField.Hotfix => T("Hotfix installed (KB number)"),
        RuleField.PendingUpdate => T("Pending update (KB number or title)"),
        RuleField.DirectoryOu => T("AD organizational unit"),
        RuleField.DirectoryGroup => T("AD group (direct member)"),
        RuleField.DaysSinceDirectoryLogon => T("Days since last AD logon"),
        RuleField.DirectoryDescription => T("AD description"),
        RuleField.Tag => T("Tag"),
        RuleField.Location => T("Location"),
        RuleField.Owner => T("Owner"),
        RuleField.CostCenter => T("Cost center"),
        RuleField.InventoryNumber => T("Inventory number"),
        RuleField.PrimaryUser => T("Primary user"),
        RuleField.WarrantyDaysLeft => T("Warranty: days left"),
        RuleField.Domain => T("Domain"),
        RuleField.SerialNumber => T("Serial number"),
        RuleField.CpuName => T("Processor"),
        RuleField.OsArchitecture => T("Architecture"),
        RuleField.IpAddress => T("IP address"),
        RuleField.DiskFreeGb => T("Free space on the system drive (GB)"),
        RuleField.DaysSinceBoot => T("Days since last boot"),
        RuleField.ScanAgeDays => T("Days since last scan"),
        RuleField.AgentPresent => T("Agent installed"),
        RuleField.Service => T("Windows service"),
        RuleField.InCollection => T("Member of collection"),
        RuleField.DeviceType => T("Device type"),
        RuleField.Platform => T("Platform"),
        RuleField.MacOsSecurityUpdatesEnded => T("macOS without security updates (estimate)"),
        RuleField.IntelOnlyApps => T("Mac with Intel-only apps (Rosetta)"),
        RuleField.UnknownDeveloperApps => T("Mac with apps from unknown developers"),
        RuleField.SecureBoot => T("Secure Boot on"),
        RuleField.TpmReady => T("TPM ready"),
        RuleField.SystemDriveProtected => T("BitLocker (system drive)"),
        RuleField.FirmwareType => T("Firmware"),
        RuleField.Gpu => T("Graphics"),
        RuleField.BatteryHealthPercent => T("Battery health (%)"),
        RuleField.DiskHealthProblem => T("Physical disk reports a problem"),
        RuleField.Online => T("Online"),
        RuleField.Scanned => T("Scanned"),
        RuleField.OsName => T("Operating system"),
        RuleField.OsVersion => T("Operating system version"),
        RuleField.OsRelease => T("Feature update (e.g. 24H2)"),
        RuleField.Manufacturer => T("Manufacturer"),
        RuleField.Model => T("Model"),
        RuleField.LoggedOnUser => T("Logged-on user"),
        RuleField.MemoryGb => T("Memory (GB)"),
        RuleField.Software => T("Software"),
        RuleField.CustomField => T("Custom field (plugin)"),
        RuleField.App => T("App (MSIX/Store)"),
        RuleField.IsVirtual => T("Virtual machine"),
        RuleField.LicenseChannel => T("Licence channel (e.g. OEM:DM, Volume:MAK)"),
        RuleField.OsEdition => T("Windows edition (e.g. ServerStandard)"),
        RuleField.SqlInstance => T("SQL Server instance or edition"),
        RuleField.ServerFeature => T("Server role or feature"),
        RuleField.CpuSockets => T("Processor sockets"),
        RuleField.WindowsFeature => T("Windows feature (optional feature)"),
        RuleField.WslInstalled => T("WSL installed"),
        RuleField.WslDaysSinceUse => T("WSL: days since last use"),
        RuleField.WslDistro => T("WSL distribution"),
        RuleField.UpdateGpo => T("Windows Update GPO"),
        RuleField.WsusTargetGroup => T("WSUS target group"),
        RuleField.PolicyGroup => T("Group for Group Policy (nested ones included)"),
        _ => field.ToString(),
    };

    public string Operator(RuleOperator op) => op switch
    {
        RuleOperator.Contains => T("contains"),
        RuleOperator.NotContains => T("does not contain"),
        RuleOperator.Equals => T("equals"),
        RuleOperator.NotEquals => T("does not equal"),
        RuleOperator.StartsWith => T("starts with"),
        RuleOperator.LessThan => T("less than"),
        RuleOperator.GreaterOrEqual => T("greater or equal"),
        _ => op.ToString(),
    };

    /// <summary>Operatoren, die für ein Feld sinnvoll sind.</summary>
    public IReadOnlyList<RuleOperator> OperatorsFor(RuleField field) => field switch
    {
        RuleField.Online or RuleField.Scanned or RuleField.NameMismatch or RuleField.MissingInDirectory or RuleField.DirectoryInactive
            or RuleField.FirewallOff or RuleField.AntivirusProblem or RuleField.RebootRequired
            or RuleField.RdpEnabled or RuleField.RdpWithoutNla or RuleField.UacOff or RuleField.Smb1Enabled or RuleField.CredentialGuard or RuleField.MemoryIntegrity
            or RuleField.LsaProtection or RuleField.BuiltinAdminEnabled or RuleField.NotActivated
            or RuleField.AgentPresent or RuleField.SecureBoot or RuleField.TpmReady or RuleField.SystemDriveProtected or RuleField.DiskHealthProblem
            or RuleField.IsVirtual or RuleField.MacOsSecurityUpdatesEnded or RuleField.IntelOnlyApps or RuleField.UnknownDeveloperApps
            or RuleField.WslInstalled => [RuleOperator.Equals],
        RuleField.InCollection or RuleField.DeviceType or RuleField.Platform => [RuleOperator.Equals, RuleOperator.NotEquals],
        RuleField.DiskFreeGb or RuleField.BatteryHealthPercent or RuleField.DaysSinceBoot or RuleField.ScanAgeDays
            or RuleField.WslDaysSinceUse => [RuleOperator.LessThan, RuleOperator.GreaterOrEqual],
        RuleField.CpuSockets => [RuleOperator.Equals, RuleOperator.LessThan, RuleOperator.GreaterOrEqual],
        RuleField.Service => [RuleOperator.Equals, RuleOperator.NotEquals, RuleOperator.Contains],
        RuleField.IpAddress => [RuleOperator.StartsWith, RuleOperator.Equals, RuleOperator.NotEquals, RuleOperator.Contains],
        RuleField.PendingUpdates or RuleField.PendingSecurityUpdates or RuleField.DaysSinceUpdate or RuleField.BuiltinAdminPasswordAgeDays
            or RuleField.DaysSinceDirectoryLogon => [RuleOperator.GreaterOrEqual, RuleOperator.LessThan, RuleOperator.Equals],
        RuleField.MemoryGb => [RuleOperator.LessThan, RuleOperator.GreaterOrEqual, RuleOperator.Equals],
        RuleField.OsVersion => [RuleOperator.StartsWith, RuleOperator.LessThan, RuleOperator.GreaterOrEqual, RuleOperator.Equals, RuleOperator.Contains],
        RuleField.Hotfix => [RuleOperator.Equals, RuleOperator.NotEquals],
        RuleField.WarrantyDaysLeft => [RuleOperator.LessThan, RuleOperator.GreaterOrEqual],
        RuleField.Tag => [RuleOperator.Equals, RuleOperator.NotEquals, RuleOperator.Contains, RuleOperator.NotContains],
        RuleField.PendingUpdate => [RuleOperator.Contains, RuleOperator.NotContains, RuleOperator.Equals, RuleOperator.NotEquals],
        RuleField.Software or RuleField.LocalAdmin or RuleField.SqlInstance or RuleField.ServerFeature
            or RuleField.WindowsFeature or RuleField.WslDistro => [RuleOperator.Contains, RuleOperator.NotContains, RuleOperator.Equals, RuleOperator.NotEquals, RuleOperator.StartsWith],
        _ => [RuleOperator.Contains, RuleOperator.NotContains, RuleOperator.Equals, RuleOperator.NotEquals, RuleOperator.StartsWith],
    };

    public string Step(StepType type) => type switch
    {
        StepType.Command => T("Command (cmd)"),
        StepType.PowerShell => "PowerShell",
        StepType.Install => T("Installation"),
        StepType.FileCopy => T("Copy files"),
        StepType.Service => T("Service"),
        StepType.Sleep => T("Wait"),
        StepType.Reboot => T("Reboot"),
        StepType.InventoryScan => T("Inventory scan"),
        StepType.Uninstall => T("Uninstall"),
        StepType.WindowsUpdate => T("Windows Update"),
        StepType.WakeOnLan => "Wake-on-LAN",
        StepType.Registry => T("Registry"),
        StepType.WindowsFeature => T("Windows feature"),
        StepType.RemoveApp => T("Remove app (MSIX/Store)"),
        StepType.UninstallAgent => T("Remove agent"),
        StepType.EventLog => T("Event logs"),
        _ => type.ToString(),
    };

    public string StepIcon(StepType type) => type switch
    {
        StepType.Command => Icons.Material.Filled.Terminal,
        StepType.PowerShell => Icons.Material.Filled.Code,
        StepType.Install => Icons.Material.Filled.InstallDesktop,
        StepType.FileCopy => Icons.Material.Filled.FileCopy,
        StepType.Service => Icons.Material.Filled.MiscellaneousServices,
        StepType.Sleep => Icons.Material.Filled.HourglassEmpty,
        StepType.Reboot => Icons.Material.Filled.RestartAlt,
        StepType.InventoryScan => Icons.Material.Filled.ManageSearch,
        StepType.Uninstall => Icons.Material.Filled.DeleteSweep,
        StepType.WindowsUpdate => Icons.Material.Filled.SystemUpdateAlt,
        StepType.Registry => Icons.Material.Filled.AccountTree,
        StepType.WindowsFeature => Icons.Material.Filled.Extension,
        StepType.RemoveApp => Icons.Material.Filled.AppBlocking,
        StepType.EventLog => Icons.Material.Filled.EventNote,
        _ => Icons.Material.Filled.PlayArrow,
    };

    private string UpdateStepSummary(JobStep step)
    {
        if (step.UpdateKbIds.Count > 0)
            return string.Join(", ", step.UpdateKbIds);
        var scope = step.UpdateSecurityOnly ? T("security and critical updates") : T("all pending updates");
        return step.UpdateIncludeDrivers ? T("{0}, including drivers", scope) : scope;
    }

    /// <summary>Kurzbeschreibung dessen, was ein Schritt tut, für Listen.</summary>
    public string StepSummary(JobStep step) => step.Type switch
    {
        StepType.Install => $"{step.File} {step.Arguments}".Trim(),
        StepType.FileCopy => $"{(string.IsNullOrWhiteSpace(step.SourcePath) ? step.File : step.SourcePath)} → {step.Destination}",
        StepType.Registry => step.RegistryAction switch
        {
            RegistryAction.DeleteKey => T("delete {0}", step.RegistryKey ?? ""),
            RegistryAction.DeleteValue => T("delete {0}", $"{step.RegistryKey}\\{RegistryValueLabel(step)}"),
            _ => $"{step.RegistryKey}\\{RegistryValueLabel(step)} = {step.RegistryData}",
        },
        StepType.RemoveApp => step.AppName + (step.AppKeepProvisioned ? $" ({T("stays provisioned for new users")})" : ""),
        StepType.WindowsFeature => $"{(step.FeatureDisable ? T("disable") : T("enable"))}: {string.Join(", ", step.FeatureNames)}",
        StepType.Service => $"{ServiceActionName(step.ServiceAction)}: {step.ServiceName}",
        StepType.Sleep => T("{0} seconds", step.Seconds),
        StepType.Reboot => step.Seconds > 0 ? T("after {0} seconds", step.Seconds) : T("immediately"),
        StepType.InventoryScan => "",
        StepType.WindowsUpdate => UpdateStepSummary(step),
        StepType.Uninstall => $"{(string.IsNullOrWhiteSpace(step.ProductCode) ? step.SoftwareName : step.ProductCode)} {step.Arguments}".Trim(),
        _ => step.Script.Split('\n')[0].Trim(),
    };

    private string RegistryValueLabel(JobStep step) => string.IsNullOrEmpty(step.RegistryValueName) ? T("(default)") : step.RegistryValueName;

    public string RegistryActionName(RegistryAction action) => action switch
    {
        RegistryAction.SetValue => T("Set value"),
        RegistryAction.DeleteValue => T("Delete value"),
        RegistryAction.DeleteKey => T("Delete key with all subkeys"),
        _ => action.ToString(),
    };

    public string RegistryTypeName(RegistryDataType type) => type switch
    {
        RegistryDataType.String => "REG_SZ",
        RegistryDataType.ExpandString => "REG_EXPAND_SZ",
        RegistryDataType.DWord => "REG_DWORD",
        RegistryDataType.QWord => "REG_QWORD",
        RegistryDataType.MultiString => "REG_MULTI_SZ",
        RegistryDataType.Binary => "REG_BINARY",
        _ => type.ToString(),
    };

    public string Role(AccessRole role) => role switch
    {
        AccessRole.Admin => T("Administrator"),
        AccessRole.Operator => T("Operator"),
        AccessRole.Viewer => T("Viewer"),
        _ => T("none"),
    };

    public string Source(AuditSource source) => source switch
    {
        AuditSource.Web => T("Web interface"),
        AuditSource.Api => "API",
        AuditSource.ApiToken => T("API token"),
        AuditSource.Agent => T("Agent"),
        AuditSource.System => T("Server"),
        AuditSource.Mcp => "MCP",
        AuditSource.Chat => T("AI chat"),
        _ => "",
    };

    public string RoleHint(AccessRole role) => role switch
    {
        AccessRole.Admin => T("Everything, including packages, credentials, settings and commands on target computers."),
        AccessRole.Operator => T("By default: view everything; scan, deploy existing packages, cancel and retry deployments, remote access."),
        _ => T("By default: view everything, change and run nothing."),
    };

    /// <summary>Mindestrolle einer Funktion, kurz für die Felder der Matrix; <see cref="AccessRole.None"/> = der Weg ist für niemanden offen.</summary>
    public string RequiredRole(AccessRole role) => role switch
    {
        AccessRole.None => T("Off (nobody)"),
        AccessRole.Admin => "Admin",
        _ => Role(role),
    };

    public string Channel(PermissionChannel channel) => channel switch
    {
        PermissionChannel.Ui => T("Web interface"),
        PermissionChannel.Api => T("REST API"),
        _ => T("MCP (AI assistants)"),
    };

    public string ChannelShort(PermissionChannel channel) => channel switch
    {
        PermissionChannel.Ui => T("Web interface"),
        PermissionChannel.Api => "API",
        _ => "MCP",
    };

    public string PermissionArea(PermissionArea area) => area switch
    {
        Core.PermissionArea.Inventory => T("Inventory"),
        Core.PermissionArea.Diagnostics => T("Diagnostics"),
        Core.PermissionArea.Deployment => T("Deployment"),
        Core.PermissionArea.Network => T("Network"),
        _ => T("Administration"),
    };

    public string PermissionName(string key) => key switch
    {
        Permissions.InventoryRead => T("Read the inventory"),
        Permissions.ComputersScan => T("Scan, check reachability, wake"),
        Permissions.ComputersEdit => T("Add, change and delete computers"),
        Permissions.ComputersMaintain => T("Maintain computers"),
        Permissions.ReportsEdit => T("Manage saved reports"),
        Permissions.RemoteAccess => T("Remote access"),
        Permissions.RemoteCommand => T("Run remote commands"),
        Permissions.EventsRead => T("Read event logs"),
        Permissions.EventsSecurity => T("Read the Security log"),
        Permissions.LogsRead => T("Read log files of log sources"),
        Permissions.LogsFree => T("Read free paths"),
        Permissions.LogSources => T("Manage log sources"),
        Permissions.DeployStart => T("Deploy approved packages"),
        Permissions.PackagesEdit => T("Create and change packages"),
        Permissions.PackagesApprove => T("Approve packages"),
        Permissions.CollectionsEdit => T("Manage collections and schedules"),
        Permissions.IpReserve => T("Find and reserve IP addresses"),
        Permissions.NetworkScan => T("Scan networks and devices"),
        Permissions.DevicesEdit => T("Name devices and gateways"),
        Permissions.PhotosEdit => T("Add and edit photos"),
        Permissions.NetworkEdit => T("Manage subnets and scan ranges"),
        Permissions.AuditRead => T("Read the audit log"),
        Permissions.LicensesEdit => T("Manage licences"),
        Permissions.ChatUse => T("Use the AI chat"),
        _ => key,
    };

    public string PermissionDescription(string key) => key switch
    {
        Permissions.InventoryRead => T("Computers, software, hardware, updates, devices, IP addresses, packages, deployments and reports"),
        Permissions.ComputersScan => T("Starts inventory scans and reachability checks, sends Wake-on-LAN"),
        Permissions.ComputersEdit => T("Also asset data and its import, and adding scanned devices as computers. Never with an operator area, because a changed name or address could point to any computer."),
        Permissions.ComputersMaintain => T("Install or remove the agent, install updates and .NET Framework, uninstall software"),
        Permissions.ReportsEdit => T("Create, change and delete saved reports"),
        Permissions.RemoteAccess => T("RDP file, remote assistance and the other remote access links"),
        Permissions.RemoteCommand => T("Any command or PowerShell script as Local System"),
        Permissions.EventsRead => T("System, Application and further channels"),
        Permissions.EventsSecurity => T("Sign-ins of all users, e.g. NPS events 6272/6273"),
        Permissions.LogsRead => T("List, read and search across computers"),
        Permissions.LogsFree => T("Any file or pattern on a computer"),
        Permissions.LogSources => T("Create, change and test log sources"),
        Permissions.DeployStart => T("Also cancel, retry and release after the pilot group"),
        Permissions.PackagesEdit => T("Via MCP only own packages, which need an approval in the web interface"),
        Permissions.PackagesApprove => T("Also deployment requests of AI assistants, and deploying unapproved packages for a test"),
        Permissions.CollectionsEdit => T("Also adding computers to static collections. Never with an operator area, because collections define it."),
        Permissions.IpReserve => T("Also release reservations"),
        Permissions.NetworkScan => T("IP and device scans, network paths for the network map"),
        Permissions.DevicesEdit => T("Name and notes of network devices, names of gateways on the network map"),
        Permissions.PhotosEdit => T("Photos of network devices and computers: add, describe, assign, delete"),
        Permissions.NetworkEdit => T("Subnets, device scan ranges, relevant networks; delete devices"),
        Permissions.AuditRead => T("Who did what, also on the overview"),
        Permissions.LicensesEdit => T("Software licences, Microsoft licence entitlements, prices and rules"),
        Permissions.ChatUse => T("The chat in the header; which tools it may use follows the MCP column"),
        _ => "",
    };

    /// <summary>Warum ein Feld fest ist.</summary>
    public string PermissionLockReason(string key, PermissionLock reason) => reason switch
    {
        PermissionLock.Basis => T("The basis of the web interface: whoever should see nothing gets no role."),
        PermissionLock.NoTool => T("There is no MCP tool for this."),
        PermissionLock.NoApi => T("There is no API call for this."),
        PermissionLock.NeedsPerson => T("Remote access needs a person at the screen."),
        PermissionLock.NeverAssistant => key switch
        {
            Permissions.RemoteCommand => T("AI assistants never run commands directly; deploy_script creates a request that a person approves."),
            Permissions.LogsFree => T("An assistant could be steered to files with passwords by manipulated text."),
            Permissions.PackagesApprove => T("An assistant may never approve its own packages."),
            _ => T("Never for AI assistants."),
        },
        _ => "",
    };

    /// <summary>Hinweis, wenn eine riskante Funktion für mehr Rollen geöffnet wird; null = keiner.</summary>
    public string? PermissionWarning(string key) => key switch
    {
        Permissions.RemoteCommand => T("Whoever may do this can do anything on every computer."),
        Permissions.EventsSecurity => T("Shows sign-ins and user names of all accounts."),
        Permissions.LogsFree => T("Reads every file, also configuration files with passwords."),
        Permissions.ComputersMaintain => T("Runs installations as Local System on the computers."),
        Permissions.PackagesApprove => T("Approved packages can be deployed by everyone who may deploy, also by schedules."),
        _ => null,
    };

    /// <summary>Wartungsfenster in einer Zeile, z. B. "Mo, Di 19:00–06:00".</summary>
    public string Window(MaintenanceWindow? window) => window is null || (window.DaysOfWeek & 0x7F) == 0
        ? T("none")
        : $"{string.Join(", ", WeekDays.Where(d => (window.DaysOfWeek & (1 << (int)d)) != 0).Select(Day))} {window.From:hh\\:mm}–{window.To:hh\\:mm}";

    /// <summary>Kurzfassung einer Paket-Erkennung, z. B. für das Protokoll.</summary>
    public string Detection(StepConditions detection) => string.Join(", ", new[]
    {
        string.IsNullOrWhiteSpace(detection.SoftwareInstalled) ? null
            : string.IsNullOrWhiteSpace(detection.SoftwareMinVersion) ? detection.SoftwareInstalled : $"{detection.SoftwareInstalled} ≥ {detection.SoftwareMinVersion}",
        detection.MsiProductCode, detection.FileExists, detection.RegistryKeyExists,
    }.Where(part => !string.IsNullOrWhiteSpace(part)));

    public string RunAs(StepRunAs runAs) => runAs switch
    {
        StepRunAs.System => T("Local System"),
        StepRunAs.LoggedOnUser => T("Logged-on user"),
        StepRunAs.CredentialsUser => T("Credentials user"),
        _ => runAs.ToString(),
    };

    /// <summary>Name der Zugangsdaten mit dem Konto dahinter, wenn es anders heißt.</summary>
    public string CredentialName(Credential credential) =>
        credential.Name == credential.Username ? credential.Name : $"{credential.Name} ({credential.Username})";

    /// <summary>Unter welchem Konto ein Schritt läuft; null = als Lokales System.</summary>
    /// <param name="credentials">Die hinterlegten Zugangsdaten, für den Namen des gewählten Kontos.</param>
    public string? RunAsLabel(JobStep step, IEnumerable<Credential> credentials) => step.RunAs switch
    {
        StepRunAs.LoggedOnUser => T("as logged-on user"),
        StepRunAs.CredentialsUser when step.CredentialId is { } id =>
            T("as {0}", credentials.FirstOrDefault(c => c.Id == id) is { } credential ? CredentialName(credential) : T("Deleted credentials")),
        StepRunAs.CredentialsUser => T("as the credentials of the computer"),
        _ => null,
    };

    /// <summary>Schritt-Typen, bei denen sich der Ausführungskontext wählen lässt.</summary>
    public bool SupportsRunAs(StepType type) => type is StepType.Command or StepType.PowerShell or StepType.Install or StepType.Registry;

    public string ServiceActionName(ServiceAction action) => action switch
    {
        ServiceAction.Start => T("Start"),
        ServiceAction.Stop => T("Stop"),
        ServiceAction.Restart => T("Restart"),
        _ => action.ToString(),
    };

    public string Status(TargetStatus status) => status switch
    {
        TargetStatus.Queued => T("queued"),
        TargetStatus.Running => T("running"),
        TargetStatus.Succeeded => T("succeeded"),
        TargetStatus.Failed => T("failed"),
        TargetStatus.Cancelled => T("cancelled"),
        TargetStatus.WaitingOffline => T("waiting for computer"),
        TargetStatus.WaitingReboot => T("restarting"),
        TargetStatus.AlreadyInstalled => T("already installed"),
        TargetStatus.WaitingWindow => T("waiting for maintenance window"),
        TargetStatus.WaitingPilot => T("waiting for pilot group"),
        TargetStatus.WaitingUser => T("postponed by the user"),
        _ => status.ToString(),
    };

    public Color StatusColor(TargetStatus status) => status switch
    {
        TargetStatus.Running => Color.Info,
        TargetStatus.Succeeded => Color.Success,
        TargetStatus.Failed => Color.Error,
        TargetStatus.Cancelled => Color.Warning,
        TargetStatus.WaitingOffline => Color.Warning,
        TargetStatus.WaitingReboot => Color.Info,
        TargetStatus.AlreadyInstalled => Color.Success,
        TargetStatus.WaitingWindow => Color.Warning,
        TargetStatus.WaitingPilot => Color.Default,
        TargetStatus.WaitingUser => Color.Warning,
        _ => Color.Default,
    };

    public string Status(StepStatus status) => status switch
    {
        StepStatus.Succeeded => T("succeeded"),
        StepStatus.Failed => T("failed"),
        StepStatus.Skipped => T("skipped"),
        StepStatus.Deferred => T("after restart"),
        _ => status.ToString(),
    };

    public Color StatusColor(StepStatus status) => status switch
    {
        StepStatus.Succeeded => Color.Success,
        StepStatus.Failed => Color.Error,
        _ => Color.Default,
    };

    /// <summary>Ebenen eines Ereignisses wie in der Ereignisanzeige, schwerste zuerst.</summary>
    public static readonly IReadOnlyList<EventLevel> EventLevels = [EventLevel.Critical, EventLevel.Error, EventLevel.Warning, EventLevel.Information, EventLevel.Verbose];

    public string EventLevelName(EventLevel level) => level switch
    {
        EventLevel.Critical => T("Critical"),
        EventLevel.Error => T("Error"),
        EventLevel.Warning => T("Warning"),
        EventLevel.Information => T("Information"),
        EventLevel.Verbose => T("Verbose"),
        _ => level.ToString(),
    };

    public static Color EventLevelColor(EventLevel level) => level switch
    {
        EventLevel.Critical or EventLevel.Error => Color.Error,
        EventLevel.Warning => Color.Warning,
        EventLevel.Information => Color.Info,
        _ => Color.Default,
    };

    /// <summary>Wie <see cref="LocalTime"/>, aber mit Sekunden: bei Ereignissen kommt es auf sie an.</summary>
    public string LocalTimeSeconds(DateTime? utc) =>
        utc is not { } value ? "–" : browserTime.ToLocal(value).ToString("G", CultureInfo.CurrentCulture);

    /// <summary>
    /// Name einer Protokollquelle; unveränderte Standardquellen in der Sprache der Oberfläche (in der Datenbank stehen sie englisch).
    /// </summary>
    public string LogSourceName(LogSource source) =>
        source.BuiltInKey is not null && Inventory.Data.Services.LogSourceService.Defaults.Any(d => d.Key == source.BuiltInKey && d.Name == source.Name) ? T(source.Name) : source.Name;

    public string? LogSourceDescription(LogSource source) =>
        source.Description is { } text && source.BuiltInKey is not null && Inventory.Data.Services.LogSourceService.Defaults.Any(d => d.Key == source.BuiltInKey && d.Description == text) ? T(text) : source.Description;

    /// <summary>Für welche Rechner eine Quelle gilt, in Worten, z. B. "Dienst W3SVC" oder "alle Windows-Rechner".</summary>
    public string LogSourceScope(LogSource source, IReadOnlyDictionary<int, string>? collections = null)
    {
        if (source.Rules.Count == 0)
            return T("all Windows computers");
        var parts = source.Rules.Select(r => r.Field switch
        {
            RuleField.Service => T("service {0}", r.Value),
            RuleField.Software => T("software contains {0}", r.Value),
            RuleField.InCollection => T("collection {0}", int.TryParse(r.Value, out var id) && collections?.GetValueOrDefault(id) is { } name ? name : r.Value),
            RuleField.ComputerName => T("Computer {0}", r.Value),
            RuleField.AgentPresent => T("Agent installed"),
            RuleField.ServerFeature => T("server role {0}", r.Value),
            _ => $"{Field(r.Field)} {r.Value}".Trim(),
        });
        return string.Join(source.MatchAll ? T(" and ") : T(" or "), parts);
    }

    /// <summary>Abstand zu einem Bezugspunkt als ±mm:ss bzw. ±h:mm:ss, z. B. "+01:34" nach dem Start einer Installation.</summary>
    public static string Offset(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Round(Math.Abs(seconds)));
        var text = span.TotalHours >= 1 ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}" : $"{span.Minutes:00}:{span.Seconds:00}";
        return (seconds < 0 ? "−" : "+") + text;
    }

    /// <summary>Felder, die nur "ja" oder "nein" kennen.</summary>
    public bool IsFlag(RuleField field) => field is RuleField.Online or RuleField.Scanned or RuleField.NameMismatch or RuleField.MissingInDirectory or RuleField.DirectoryInactive
        or RuleField.FirewallOff or RuleField.AntivirusProblem or RuleField.RebootRequired
        or RuleField.RdpEnabled or RuleField.RdpWithoutNla or RuleField.UacOff or RuleField.Smb1Enabled or RuleField.CredentialGuard or RuleField.MemoryIntegrity
        or RuleField.LsaProtection or RuleField.BuiltinAdminEnabled or RuleField.NotActivated
        or RuleField.AgentPresent or RuleField.SecureBoot or RuleField.TpmReady or RuleField.SystemDriveProtected or RuleField.DiskHealthProblem
        or RuleField.IsVirtual or RuleField.MacOsSecurityUpdatesEnded or RuleField.IntelOnlyApps or RuleField.UnknownDeveloperApps
        or RuleField.WslInstalled;

    /// <summary>Der Wert einer Regel, wie er in Listen erscheint: Namen statt Kennungen, übersetzte feste Werte.</summary>
    public string RuleValue(CollectionRule rule, Func<int, string?> collectionName) => rule.Field switch
    {
        RuleField.InCollection => int.TryParse(rule.Value, out var id) ? collectionName(id) ?? T("(deleted collection)") : rule.Value,
        RuleField.DeviceType => Enum.TryParse<ChassisKind>(rule.Value, true, out var kind) ? T(Core.Chassis.Label(kind)) : rule.Value,
        RuleField.Platform => Enum.TryParse<OsPlatform>(rule.Value, true, out var platform) ? Platform(platform) : rule.Value,
        RuleField.Service when !string.IsNullOrWhiteSpace(rule.Value2) => $"{rule.Value} ({ServiceState(rule.Value2)})",
        _ when IsFlag(rule.Field) => rule.Value.Trim().ToLowerInvariant() is "true" or "ja" or "1" ? T("yes") : T("no"),
        _ => rule.Value,
    };

    public string ServiceState(string? state) => state switch { "Running" => T("running"), "Stopped" => T("stopped"), _ => state ?? "" };

    public string OnOff(bool? value) => value switch { true => T("on"), false => T("off"), null => T("unknown") };

    /// <summary>Betriebsart von Defender, wie MSFT_MpComputerStatus.AMRunningMode sie meldet.</summary>
    public string DefenderMode(string mode) => mode switch
    {
        "Normal" => T("normal"),
        "Passive Mode" => T("passive – another antivirus is active"),
        "SxS Passive Mode" => T("passive (side by side)"),
        "EDR Block Mode" => T("EDR block mode"),
        "Not running" => T("not running"),
        _ => mode,
    };

    public string YesNo(bool value) => value ? T("yes") : T("no");

    public Color SeverityColor(string? severity) => severity switch { "Critical" => Color.Error, "Important" => Color.Warning, null => Color.Default, _ => Color.Info };

    public string UacLevel(int? level) => level is >= 0 and <= 3 ? T(InventoryDiff.UacLevels[level.Value]) : T("unknown");

    /// <summary>Symbol für die Rechnerliste: Server (auch virtuelle, am Betriebssystem erkannt), Laptop, Tablet, Desktop, virtuelle Maschine.</summary>
    public string DeviceIcon(Computer computer) => Core.Chassis.Role(computer.ChassisType, computer.Model, computer.OsName) switch
    {
        ChassisKind.Server => Icons.Material.Filled.Dns,
        ChassisKind.Laptop => Icons.Material.Filled.LaptopWindows,
        ChassisKind.Tablet => Icons.Material.Filled.TabletMac,
        ChassisKind.Desktop => Icons.Material.Filled.DesktopWindows,
        ChassisKind.VirtualMachine => Icons.Material.Filled.Cloud,
        _ => Icons.Material.Outlined.DevicesOther,
    };

    /// <summary>Text zum Symbol; bei einem Server steht das Gehäuse dabei, wenn es etwas anderes sagt (z. B. "Server (Virtuelle Maschine)").</summary>
    public string DeviceLabel(Computer computer)
    {
        var chassis = Core.Chassis.Kind(computer.ChassisType, computer.Model);
        var role = Core.Chassis.Role(computer.ChassisType, computer.Model, computer.OsName);
        if (role == ChassisKind.Unknown)
            return computer.LastScanUtc is null ? T("Device type unknown – not scanned yet") : T("Device type unknown");
        return role == chassis || chassis == ChassisKind.Unknown ? T(Core.Chassis.Label(role)) : $"{T(Core.Chassis.Label(role))} ({T(Core.Chassis.Label(chassis))})";
    }

    public string Chassis(Computer computer) => T(Core.Chassis.Label(Core.Chassis.Kind(computer.ChassisType, computer.Model)));

    /// <summary>Rolle eines Rechners als Text: Desktop, Laptop, Server …</summary>
    public string ChassisRole(ChassisKind role) => T(Core.Chassis.Label(role));

    /// <summary>Zustand eines Datenträgers laut Windows-Speicherverwaltung.</summary>
    public Color HealthColor(string? health) => health switch { "Healthy" => Color.Success, "Warning" => Color.Warning, "Unhealthy" => Color.Error, _ => Color.Default };

    public Color OnOffColor(bool? value) => value switch { true => Color.Success, false => Color.Error, null => Color.Default };

    public string Change(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => T("new"),
        ChangeKind.Removed => T("removed"),
        ChangeKind.Changed => T("changed"),
        _ => kind.ToString(),
    };

    /// <summary>Bei Software sagt "aktualisiert" mehr als "geändert", bei einem Hotfix "ersetzt" mehr als "entfernt".</summary>
    public string Change(InventoryChange change) =>
        InventoryDiff.IsSuperseded(change) ? T("superseded") : IsDowngrade(change) ? T("older version") : IsUpgrade(change) ? T("updated") : Change(change.Kind);

    /// <summary>Erklärung zur Art der Änderung, wo das Wort allein in die Irre führen könnte; sonst null.</summary>
    public string? ChangeHint(InventoryChange change) => InventoryDiff.IsSuperseded(change)
        ? T("Windows no longer lists an update once a newer cumulative update replaces it. A real uninstall looks the same in the data, but is rare.")
        : null;

    private static bool IsUpgrade(InventoryChange c) => c is { Category: "Software", Kind: ChangeKind.Changed, OldValue: { } old, NewValue: { } updated } && VersionComparer.Compare(old, updated) < 0;

    private static bool IsDowngrade(InventoryChange c) => c is { Category: "Software", Kind: ChangeKind.Changed, OldValue: { } old, NewValue: { } updated } && VersionComparer.Compare(old, updated) > 0;

    /// <summary>Ein ersetzter Hotfix ist der normale Lauf der Dinge, kein Verlust: neutral statt rot.</summary>
    public Color ChangeColor(InventoryChange change) =>
        InventoryDiff.IsSuperseded(change) ? Color.Default : IsDowngrade(change) ? Color.Warning : ChangeColor(change.Kind);

    public Color ChangeColor(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => Color.Success,
        ChangeKind.Removed => Color.Error,
        _ => Color.Info,
    };

    /// <summary>Alt → Neu, je nachdem, welche Seite vorhanden ist.</summary>
    /// <param name="translate">Übersetzt feste Werte wie "on"/"off"; Versionsnummern und Namen bleiben unverändert, weil es dafür keine Übersetzung gibt.</param>
    public string ChangeValues(InventoryChange c, Func<string, string>? translate = null)
    {
        translate ??= v => v;
        return (c.OldValue, c.NewValue) switch
        {
            (null, null) => "",
            (null, var added) => translate(added!),
            (var removed, null) => translate(removed!),
            var (old, updated) => $"{translate(old)} → {translate(updated)}",
        };
    }

    public string FileSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):N1} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):N1} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):N0} KB",
        _ => $"{bytes} Bytes",
    };

    /// <summary>Dateiart des Setups, wie sie im Paket landet.</summary>
    public string InstallerFormat(string? type) => (type ?? "").ToLowerInvariant() switch
    {
        "wix" or "msi" => "MSI",
        "" => "?",
        _ => "EXE",
    };

    /// <summary>Womit das Setup gebaut ist; daraus ergeben sich die Silent-Parameter.</summary>
    public string InstallerTechnology(string? type) => (type ?? "").ToLowerInvariant() switch
    {
        "wix" => "Windows Installer (WiX)",
        "msi" => "Windows Installer",
        "burn" => "WiX Burn",
        "inno" => "Inno Setup",
        "nullsoft" => "Nullsoft (NSIS)",
        "exe" => T("vendor-specific"),
        _ => type ?? "",
    };

    public string InstallerScope(string? scope) => (scope ?? "").ToLowerInvariant() switch
    {
        "machine" => T("all users"),
        "user" => T("logged-on user only"),
        _ => "",
    };

    /// <summary>Adressen aus fremden Quellen nur als Link anbieten, wenn sie wirklich ins Web zeigen.</summary>
    public string? WebLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri.AbsoluteUri : null;

    /// <summary>Wochentage, Montag zuerst.</summary>
    public static readonly DayOfWeek[] WeekDays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>Abgekürzter Wochentag in der aktuellen Sprache (Mo/Mon).</summary>
    public string Day(DayOfWeek day) => CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(day).TrimEnd('.');

    public string Trigger(Schedule s) => s.Trigger switch
    {
        ScheduleTrigger.Once => T("once on {0}", s.StartLocal is { } start ? WallTime(start) : "–"),
        ScheduleTrigger.Interval => s.IntervalMinutes % 60 == 0 ? T("every {0} hours", s.IntervalMinutes / 60) : T("every {0} minutes", s.IntervalMinutes),
        ScheduleTrigger.Daily => T("daily at {0}", s.TimeOfDay.ToString(@"hh\:mm")),
        ScheduleTrigger.Weekly => T("{0} at {1}", string.Join(", ", WeekDays.Where(d => (s.DaysOfWeek & (1 << (int)d)) != 0).Select(Day)), s.TimeOfDay.ToString(@"hh\:mm")),
        ScheduleTrigger.Monthly => T("monthly, {0} at {1}", MonthlyDay(s), s.TimeOfDay.ToString(@"hh\:mm")),
        ScheduleTrigger.OnMembership => s.RecheckDays > 0 ? T("required for every member, checked again every {0} days", s.RecheckDays) : T("required for every member"),
        _ => s.Trigger.ToString(),
    } + (s.EndLocal is { } end ? ", " + T("until {0}", end.ToString("d")) : "");

    /// <summary>"am 15.", "am 2. Dienstag" oder "3 Tage nach dem 2. Dienstag".</summary>
    private string MonthlyDay(Schedule s)
    {
        var day = s.MonthDay > 0
            ? T("on day {0}", s.MonthDay)
            : s.MonthWeek >= 5 ? T("on the last {0}", WeekdayName(s.MonthWeekday)) : T("on the {0}. {1}", s.MonthWeek, WeekdayName(s.MonthWeekday));
        return s.MonthOffsetDays > 0 ? T("{0} days after: {1}", s.MonthOffsetDays, day) : day;
    }

    public string WeekdayName(int day) => CultureInfo.CurrentCulture.DateTimeFormat.GetDayName((DayOfWeek)(((day % 7) + 7) % 7));
}
