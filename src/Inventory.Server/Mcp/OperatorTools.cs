using System.ComponentModel;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Api;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Inventory.Server.Mcp;

/// <summary>
/// Handelnde Werkzeuge: scannen, wecken, verteilen, IP-Adressen reservieren, Protokoll. Wer sie sieht, bestimmt je Werkzeug
/// die Seite „Berechtigungen“ (Vorgabe: Operatoren). Fernbefehle, Zugangsdaten und Einstellungen gibt es hier bewusst nicht.
/// </summary>
[McpServerToolType]
public sealed class OperatorTools(McpCaller caller, ComputerService computerService, ScanService scans, WakeService wake, CollectionService collections, PackageService packages,
    DeploymentService deployments, IpAddressService ipAddresses, DeviceService devices, AuditService audit, DeploymentRequestService requests, PackageTools packageTools,
    EventLogService events)
{
    /// <summary>Ein Scan wartet auf jeden Rechner; mehr würde den Aufruf minutenlang blockieren.</summary>
    public const int MaxScan = 20;

    [McpPermission(Permissions.ComputersScan)]
    [McpServerTool(Name = "scan_computers", Title = "Scan computers", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Runs an inventory scan on the computers now and waits for the result (seconds to minutes each). At most 20 per call.")]
    public async Task<object> ScanComputers([Description("Computer names or ids.")] string[] computers, CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.ComputersScan);
        if (computers.Length > MaxScan)
            throw new McpException($"At most {MaxScan} computers per call.");
        var targets = await caller.ComputersAsync(computers, ct);
        await caller.RequireScopeAsync(targets.Select(c => c.Id), ct);
        await caller.LogAsync("Computer scan started via MCP", string.Join(", ", targets.Select(c => c.Name)), ct);
        var outcomes = await scans.ScanAsync(targets.Select(c => c.Id), ct: ct);
        var names = targets.ToDictionary(c => c.Id, c => c.Name);
        return outcomes.Select(o => new { computer = names.GetValueOrDefault(o.ComputerId), o.Success, o.Error });
    }

    /// <summary>Je Rechner höchstens so viele Ereignisse: mehr liest kein Modell sinnvoll, und die Antwort bliebe riesig.</summary>
    public const int MaxEventsPerComputer = 500;
    /// <summary>Meldungen werden in der Antwort auf so viele Zeichen gekürzt; die Oberfläche zeigt sie ganz.</summary>
    public const int EventMessageLength = 1500;
    /// <summary>Der Zeitraum einer Installation beginnt so viel früher und endet so viel später als der Job selbst.</summary>
    public static readonly TimeSpan DeploymentMargin = TimeSpan.FromMinutes(5);

    [McpPermission(Permissions.EventsRead)]
    [McpServerTool(Name = "query_event_log", Title = "Query event logs", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Reads the Windows event logs of computers now (seconds each) and returns the matching events, newest first. Nothing is stored. "
        + "Give either computers or a deployment: with a deployment, each of its started target computers is read for the time of its installation "
        + "(5 minutes before its start to 5 minutes after its end), e.g. to find the errors an installation caused. "
        + "Defaults: logs System and Application, levels Critical, Error and Warning, the last 24 hours, 50 events per computer. "
        + "With several computers the events come grouped by level, source and event ID (how many, on which computers). "
        + "The Security log needs a token whose role may read it (by default administrators).")]
    public async Task<object> QueryEventLog(
        [Description("Computer names or ids (at most 20). Either this or deployment.")] string[]? computers = null,
        [Description("Deployment id: its target computers, each for the time of its installation. Either this or computers.")] int? deployment = null,
        [Description("Log names or channels, e.g. System, Application, Setup, Microsoft-Windows-PowerShell/Operational. Default System and Application.")] string[]? logs = null,
        [Description("Levels: Critical, Error, Warning, Information, Verbose. Default Critical, Error and Warning.")] EventLevel[]? levels = null,
        [Description("The last n hours (default 24). Ignored with from/to or deployment.")] int? hours = null,
        [Description("Start of the period (ISO 8601 with offset).")] DateTimeOffset? from = null,
        [Description("End of the period (ISO 8601 with offset).")] DateTimeOffset? to = null,
        [Description("Exact source (provider) names, e.g. MsiInstaller, Service Control Manager.")] string[]? sources = null,
        [Description("Event IDs, e.g. 1033, 11707.")] int[]? eventIds = null,
        [Description("Text that must occur in the message or source, case-insensitive.")] string? text = null,
        [Description("At most this many events per computer, newest first (default 50, at most 500).")] int max = 50,
        [Description("Group equal events across computers. Default: grouped with several computers, a plain list with one.")] bool? grouped = null,
        CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.EventsRead);
        if ((computers is { Length: > 0 }) == (deployment is not null))
            throw new McpException("Give either computers or a deployment.");
        var now = DateTime.UtcNow;
        var perComputer = Math.Clamp(max, 1, MaxEventsPerComputer);
        EventQuery Query(DateTime? fromUtc, DateTime? toUtc) =>
            EventLogService.Build(logs, levels, fromUtc, toUtc, hours, sources, eventIds, text, perComputer, now);

        var requests = new List<(int Id, string Name, EventQuery Query)>();
        var skipped = new List<object>();
        if (deployment is { } deploymentId)
        {
            var found = await deployments.GetAsync(deploymentId, ct) ?? throw new McpException($"Deployment {deploymentId} not found.");
            // Wie bei den übrigen Deployment-Werkzeugen: alle Zielrechner müssen im Bereich liegen, auch die übersprungenen,
            // sonst nennte die Antwort Rechner außerhalb.
            await caller.RequireScopeAsync(found.Targets.Where(t => t.ComputerId is not null).Select(t => t.ComputerId!.Value), ct);
            foreach (var target in found.Targets)
            {
                if (target.ComputerId is not { } id)
                    skipped.Add(new { computer = target.ComputerName, reason = "no longer in the inventory" });
                else if (target.StartedUtc is null)
                    skipped.Add(new { computer = target.ComputerName, reason = "not started yet" });
                else
                {
                    // Nach der Uhr des Rechners, wie seine Ereignisse: Startzeiten der Schritte laut Runner, sonst die des Servers.
                    var (start, duration, _) = Inventory.Server.Components.Shared.DeploymentTimeline.Of(target, now);
                    requests.Add((id, target.ComputerName, Query(start - DeploymentMargin, start.AddSeconds(duration) + DeploymentMargin)));
                }
            }
            if (requests.Count > EventLogService.MaxComputers)
                throw new McpException($"The deployment has {requests.Count} started computers; at most {EventLogService.MaxComputers} per call. Name the computers instead.");
        }
        else
        {
            if (computers!.Length > EventLogService.MaxComputers)
                throw new McpException($"At most {EventLogService.MaxComputers} computers per call.");
            foreach (var computer in await caller.ComputersAsync(computers, ct))
                requests.Add((computer.Id, computer.Name, Query(from?.UtcDateTime, to?.UtcDateTime)));
        }
        if (requests.Count == 0)
            return new { computers = Array.Empty<object>(), skipped };
        await caller.RequireScopeAsync(requests.Select(r => r.Id), ct);
        var first = requests[0].Query;
        if (events.Validate(first) is { } invalid)
            throw new McpException(invalid);
        if (EventLogService.ReadsSecurityLog(first) && !await caller.CanAsync(Permissions.EventsSecurity))
            throw new McpException("The role of this API token may not read the Security log; by default only administrators may (Settings > Permissions).");
        await caller.LogAsync("Event logs queried via MCP",
            $"{string.Join(", ", requests.Select(r => r.Name))}: {(deployment is null ? EventLogService.Describe(first) : $"deployment #{deployment} · {EventLogService.Describe(first, withTime: false)}")}", ct);

        var outcomes = await events.QueryAsync([.. requests.Select(r => (r.Id, r.Query))], ct);
        var group = grouped ?? requests.Count > 1;
        var results = outcomes.Select((o, i) => new
        {
            computer = requests[i].Name,
            o.Success,
            o.Error,
            o.FromUtc,
            o.ToUtc,
            count = o.Data?.Entries.Count,
            truncated = o.Data?.Truncated == true ? true : (bool?)null,
            warnings = o.Data?.Warnings is { Count: > 0 } warnings ? warnings : null,
            events = group ? null : o.Data?.Entries.Select(e => new { e.TimeUtc, e.Log, e.Level, e.Source, id = e.EventId, message = Clip(e.Message) }),
        }).ToList();
        var groups = group
            ? EventLogService.Group(outcomes.SelectMany((o, i) => (o.Data?.Entries ?? []).Select(e => (requests[i].Name, e))))
                .Select(g => new { g.Level, g.Source, id = g.EventId, g.Count, g.Computers, g.FirstUtc, g.LastUtc, sample = Clip(g.Sample), variants = g.Variants > 1 ? g.Variants : (int?)null })
            : null;
        var described = deployment is null ? EventLogService.Describe(first)
            : $"deployment #{deployment}, each computer from 5 min before its start to 5 min after its end · {EventLogService.Describe(first, withTime: false)}";
        return new { query = described, computers = results, groups, skipped = skipped.Count > 0 ? skipped : null };

        static string? Clip(string? message) => message is null || message.Length <= EventMessageLength ? message : message[..EventMessageLength] + " …";
    }

    [McpPermission(Permissions.ComputersScan)]
    [McpServerTool(Name = "check_reachability", Title = "Check reachability", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Checks whether the computers answer on the network and updates their online status.")]
    public async Task<object> CheckReachability([Description("Computer names or ids.")] string[] computers, CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.ComputersScan);
        var targets = await caller.ComputersAsync(computers, ct);
        await caller.RequireScopeAsync(targets.Select(c => c.Id), ct);
        await computerService.ProbeAsync(targets.Select(c => c.Id), ct);
        await caller.LogAsync("Reachability checked via MCP", string.Join(", ", targets.Select(c => c.Name)), ct);
        var ids = targets.Select(c => c.Id).ToHashSet();
        return (await computerService.ListAsync(ct)).Where(c => ids.Contains(c.Id)).Select(c => new { c.Name, c.IsOnline, c.IpAddress, c.LastSeenUtc });
    }

    [McpPermission(Permissions.ComputersScan)]
    [McpServerTool(Name = "wake_computers", Title = "Wake computers", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sends Wake-on-LAN to the computers (from the server and through agents in their subnet). Sent does not mean awake: check reachability about two minutes later.")]
    public async Task<object> WakeComputers([Description("Computer names or ids.")] string[] computers, CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.ComputersScan);
        var targets = await caller.ComputersAsync(computers, ct);
        await caller.RequireScopeAsync(targets.Select(c => c.Id), ct);
        var results = await wake.WakeAsync(targets.Select(c => c.Id).ToList(), ct);
        if (results.Any(r => r.Sent))
            await caller.LogAsync("Wake-up sent via MCP", string.Join(", ", results.Where(r => r.Sent).Select(r => r.ComputerName)), ct);
        return results.Select(r => new { computer = r.ComputerName, r.Sent, r.Macs, r.Relays });
    }

    [McpPermission(Permissions.DeployStart)]
    [McpServerTool(Name = "deploy_package", Title = "Deploy a package", Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Installs a package on computers (or on all members of a collection). An approved package starts at once (follow it with get_deployment); "
        + "for a package that is not approved, e.g. one created with create_package, this creates a request that an administrator approves in the web "
        + "interface (follow it with list_deployment_requests). The computers are scanned again afterwards.")]
    public async Task<object> DeployPackage(
        [Description("Package name or id.")] string package,
        [Description("Computer names or ids. Either this or collection.")] string[]? computers = null,
        [Description("Collection name or id; all its current members. Either this or computers.")] string? collection = null,
        [Description("Retry unreachable computers for up to 3 days.")] bool retryOffline = false,
        [Description("Computers outside their maintenance window wait until it opens.")] bool respectMaintenanceWindow = false,
        [Description("Why, shown to the administrator if the package still needs approval.")] string? reason = null,
        CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.DeployStart);
        var ids = await packageTools.TargetsAsync(computers, collection, ct);
        var target = McpCaller.Pick(await packages.ListAsync(ct), package, p => p.Id, p => p.Name, "package");
        try
        {
            // Über MCP läuft nie ein nicht freigegebenes Paket, auch nicht mit Administrator-Token: dann wartet eine Anfrage auf einen Menschen.
            if (!target.IsApproved)
            {
                var request = await requests.RequestAsync(target.Id, ids, caller.User.Identity?.Name ?? "MCP", reason, retryOffline, respectMaintenanceWindow, ct);
                await caller.LogAsync("Deployment requested via MCP", $"{target.Name} on {ids.Count} computers{(reason is null ? "" : $": {reason}")}", ct);
                return new { requestId = request.Id, package = target.Name, computers = ids.Count, status = "waiting for approval in the web interface (Deployments)" };
            }
            var deployment = await deployments.StartAsync(target.Id, ids, new DeploymentOptions(ScanAfter: true, retryOffline, respectMaintenanceWindow)
            {
                RequireApproved = true, StartedBy = AuditActors.McpActor(caller.User).User,
            }, ct);
            await caller.LogAsync("Deployment started via MCP", $"#{deployment.Id} {deployment.PackageName} on {string.Join(", ", deployment.Targets.Select(t => t.ComputerName))}", ct);
            return new { deployment.Id, deployment.PackageName, deployment.PackageVersion, computers = deployment.Targets.Select(t => t.ComputerName) };
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        {
            throw new McpException(ex.Message);
        }
    }

    [McpPermission(Permissions.DeployStart)]
    [McpServerTool(Name = "cancel_deployment", Title = "Cancel a deployment", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Stops the running computers of a deployment and drops those still waiting.")]
    public async Task<string> CancelDeployment([Description("Deployment id.")] int id, CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.DeployStart);
        var deployment = await deployments.GetAsync(id, ct) ?? throw new McpException($"Deployment {id} not found.");
        await caller.RequireScopeAsync(deployment.Targets.Where(t => t.ComputerId is not null).Select(t => t.ComputerId!.Value), ct);
        await deployments.CancelAsync(id);
        await caller.LogAsync("Deployment cancelled via MCP", $"#{id} {deployment.PackageName}", ct);
        return $"Deployment #{id} ({deployment.PackageName}) cancelled.";
    }

    [McpPermission(Permissions.IpReserve)]
    [McpServerTool(Name = "find_free_ips", Title = "Find free IP addresses", Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Finds free addresses in a subnet and pings each candidate again before returning it; candidates that answer are skipped and recorded as in use. "
        + "Does not reserve them: use reserve_ips for that. Empty when not enough are free.")]
    public async Task<object> FindFreeIps(
        [Description("Subnet name, CIDR or id.")] string subnet,
        [Description("How many addresses (1 to 256).")] int count = 1,
        [Description("All addresses in one contiguous block.")] bool contiguous = false,
        [Description("Search from the highest address down.")] bool fromTop = false,
        [Description("Also offer stale addresses (only old DNS entries or not seen for 30 days).")] bool includeStale = false,
        CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.IpReserve);
        var view = await NetworkTools.ViewAsync(ipAddresses, subnet, ct);
        try
        {
            var result = await ipAddresses.FindFreeAsync(view.Subnet.Id, count, contiguous, includeStale, fromTop, ct);
            // Die Suche vermerkt Kandidaten, die geantwortet haben, als belegt; deshalb steht sie im Protokoll.
            await caller.LogAsync("Free IP addresses searched via MCP",
                $"{view.Subnet.Name}: {(result.Addresses.Count == 0 ? "none" : string.Join(", ", result.Addresses))}{(result.Answered.Count > 0 ? $"; answered: {string.Join(", ", result.Answered)}" : "")}", ct);
            return new { subnet = view.Subnet.Name, view.Subnet.Cidr, addresses = result.Addresses, answeredNow = result.Answered };
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message);
        }
    }

    [McpPermission(Permissions.IpReserve)]
    [McpServerTool(Name = "reserve_ips", Title = "Reserve IP addresses", Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Reserves addresses in a subnet so nobody else takes them: either the given addresses, or count free ones found (and checked by ping) right now. "
        + "Reserved addresses are never offered as free. Give a note saying what they are for.")]
    public async Task<object> ReserveIps(
        [Description("Subnet name, CIDR or id.")] string subnet,
        [Description("What the addresses are for, e.g. 'new SQL server, ticket 4711'.")] string note,
        [Description("Specific addresses to reserve. Leave empty to have count free ones found.")] string[]? addresses = null,
        [Description("How many free addresses to find and reserve when no addresses are given.")] int count = 1,
        [Description("Find one contiguous block when no addresses are given.")] bool contiguous = false,
        [Description("Release automatically after this date (yyyy-MM-dd); empty = until released by hand.")] DateOnly? until = null,
        CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.IpReserve);
        var view = await NetworkTools.ViewAsync(ipAddresses, subnet, ct);
        DateTime? expires = until is { } day ? day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime() : null;
        var user = caller.User.Identity?.Name;
        try
        {
            var reserved = addresses is { Length: > 0 }
                ? await ipAddresses.ReserveAsync(view.Subnet.Id, addresses, note, expires, user, ct)
                : await ipAddresses.ReserveFreeAsync(view.Subnet.Id, count, contiguous, note, expires, user, ct);
            await caller.LogAsync("IP addresses reserved via MCP", IpAddressEndpoints.Details(reserved), ct);
            return reserved.Select(IpAddressEndpoints.ToDto);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new McpException(ex.Message);
        }
    }

    [McpPermission(Permissions.IpReserve)]
    [McpServerTool(Name = "release_ip_reservation", Title = "Release an IP reservation", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Releases the reservation of an address so it can be offered as free again.")]
    public async Task<string> ReleaseIpReservation([Description("The reserved IP address.")] string address, CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.IpReserve);
        foreach (var subnet in await ipAddresses.ListSubnetsAsync(ct))
        {
            if (!IpRanges.Contains(subnet.Cidr, address.Trim()))
                continue;
            var reservation = (await ipAddresses.ListReservationsAsync(subnet.Id, ct)).FirstOrDefault(r => r.Address == address.Trim())
                ?? throw new McpException($"{address} is not reserved.");
            await ipAddresses.ReleaseAsync(reservation.Id, ct);
            await caller.LogAsync("IP reservation released via MCP", IpAddressEndpoints.Details([reservation]), ct);
            return $"Reservation of {reservation.Address} released.";
        }
        throw new McpException($"{address} is in none of the subnets.");
    }

    [McpPermission(Permissions.NetworkScan)]
    [McpServerTool(Name = "start_ip_scan", Title = "Scan IP subnets", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Starts a scan of one subnet (or all) in the background: ping, ARP and DNS. Takes seconds to a few minutes; check list_subnets afterwards.")]
    public async Task<string> StartIpScan([Description("Subnet name, CIDR or id; empty = all subnets.")] string? subnet = null, CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.NetworkScan);
        if (ipAddresses.Current is not null)
            return "An IP address scan is already running.";
        int? id = string.IsNullOrWhiteSpace(subnet) ? null : (await NetworkTools.ViewAsync(ipAddresses, subnet, ct)).Subnet.Id;
        await caller.LogAsync("IP address scan started via MCP", subnet, ct);
        _ = Task.Run(() => ipAddresses.ScanAsync(id, CancellationToken.None), CancellationToken.None);
        return "IP address scan started.";
    }

    [McpPermission(Permissions.NetworkScan)]
    [McpServerTool(Name = "start_device_scan", Title = "Scan for network devices", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Starts the device scan of one address range (or all enabled ones) in the background. Takes minutes; check list_devices afterwards.")]
    public async Task<string> StartDeviceScan([Description("Range name or id; empty = all enabled ranges.")] string? range = null, CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.NetworkScan);
        if (devices.Current is not null)
            return "A device scan is already running.";
        int? id = string.IsNullOrWhiteSpace(range) ? null : McpCaller.Pick(await devices.ListRangesAsync(ct), range, r => r.Id, r => r.Name, "address range").Id;
        await caller.LogAsync("Device scan started via MCP", range, ct);
        _ = Task.Run(() => devices.ScanAsync(id, CancellationToken.None), CancellationToken.None);
        return "Device scan started.";
    }

    [McpPermission(Permissions.AuditRead)]
    [McpServerTool(Name = "audit_log", Title = "Audit log", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Who did what and when (sign-ins, deployments, changes), newest first.")]
    public async Task<object> AuditLog(
        [Description("Text in user, action or details.")] string? search = null,
        [Description("Only the last n days (default 7).")] int days = 7,
        [Description("How many entries (default 100, at most 500).")] int take = 100,
        CancellationToken ct = default)
    {
        await caller.RequireAsync(Permissions.AuditRead);
        var entries = await audit.ListAsync(Math.Clamp(take, 1, 500), ct, new AuditFilter(FromUtc: DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 3650)), Search: search));
        return entries.Select(e => new { timeUtc = DateTime.SpecifyKind(e.TimeUtc, DateTimeKind.Utc), e.User, e.Role, e.Source, e.Action, e.Details });
    }
}
