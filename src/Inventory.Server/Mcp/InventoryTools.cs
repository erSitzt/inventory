using Inventory.Core;
using System.ComponentModel;
using Inventory.Core.Model;
using Inventory.Data;
using Microsoft.EntityFrameworkCore;
using Inventory.Data.Services;
using Inventory.Server.Api;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Inventory.Server.Mcp;

/// <summary>Lesende Werkzeuge zu Rechnern, Software, Updates, Paketen und Deployments; für jede Rolle.</summary>
[McpServerToolType]
public sealed class InventoryTools(McpCaller caller, IDbContextFactory<InventoryDbContext> dbFactory, CustomValueService customValues, ComputerService computerService, CollectionService collections, ReportService reports, PackageService packages,
    DeploymentService deployments, VirtualizationService virtualization, DeviceService devices)
{
    /// <param name="LastScanFailure">Warum der letzte Scan scheiterte; <paramref name="ScanProblem"/> = false heißt: kein Fehler, nur gerade nicht erreichbar.</param>
    /// <param name="LastScanFailureName">Der Rechner, der unter der Adresse des DNS-Eintrags stattdessen antwortet.</param>
    public sealed record ComputerSummary(int Id, string Name, bool IsOnline, string? OsName, string? OsVersion, string? IpAddress, string? LoggedOnUser,
        string? Model, DateTime? LastSeenUtc, DateTime? LastScanUtc, string? LastScanError, int? PendingUpdates, int? PendingSecurityUpdates, bool? RebootRequired,
        ScanFailure? LastScanFailure = null, string? LastScanFailureName = null, bool? ScanProblem = null);

    private static ComputerSummary Summary(Computer c) => new(c.Id, c.Name, c.IsOnline, c.OsName, c.OsVersion, c.IpAddress, c.LoggedOnUser, c.Model,
        c.LastSeenUtc, c.LastScanUtc, c.LastScanError, c.UpdatePendingCount, c.UpdatePendingSecurityCount, c.UpdateRebootRequired,
        ScanFailures.Of(c), c.LastScanFailureName, c.LastScanError is null ? null : c.ScanProblem);

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "search_computers", Title = "Search computers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists inventoried computers with status, operating system, IP, logged-on user, model, last scan (for a failed one its cause: lastScanFailure, "
        + "scanProblem = false means expected, e.g. offline, stale DNS entry, VPN) and pending updates. "
        + "query matches name, DNS name, IP, logged-on or primary user, AD organizational unit, description, operating system, model, serial number, "
        + "owner, location, tags, notes or the values of plugin inventory fields (case-insensitive). Several words must all match; * is a wildcard for the whole value (\"10.0.1.*\").")]
    public async Task<object> SearchComputers(
        [Description("Text to search for; empty = all computers.")] string? query = null,
        [Description("true = only reachable computers, false = only unreachable ones.")] bool? online = null,
        [Description("Only members of this collection (name or id).")] string? collection = null,
        CancellationToken ct = default)
    {
        IEnumerable<Computer> list = await computerService.ListAsync(ct);
        if (!string.IsNullOrWhiteSpace(collection))
        {
            var match = McpCaller.Pick(await collections.ListAsync(ct), collection, s => s.Collection.Id, s => s.Collection.Name, "collection");
            var members = (await collections.GetMemberIdsAsync(match.Collection.Id, ct)).ToHashSet();
            list = list.Where(c => members.Contains(c.Id));
        }
        if (online is { } wanted)
            list = list.Where(c => c.IsOnline == wanted);
        if (SearchTerms.Parse(query) is { } terms)
        {
            var custom = customValues.Fields.Count > 0 ? await customValues.AllAsync(ct) : [];
            list = list.Where(c => ComputerSearch.Matches(c, terms, custom.GetValueOrDefault(c.Id)));
        }
        return McpCaller.Page(list.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(Summary));
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "get_computer", Title = "Computer details", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Master data, status, hardware, security (Defender, firewall, BitLocker, TPM, Secure Boot; on Macs FileVault, firewall, Gatekeeper, SIP), update state, "
        + "optional Windows features that are turned on, WSL (Windows Subsystem for Linux: version and the users' distributions with their last use) of one computer, "
        + "for a virtual machine the host it runs on (ESXi host from vCenter, XCP-ng host or Hyper-V host; for VMs without an agent use list_virtual_hosts), "
        + "and the effective Windows Update policy: every setting from Group Policy or Intune with the GPO it comes from, overruled GPOs that set it too, "
        + "and the domain groups (nested ones included) the computer applied Group Policy with. "
        + "network lists the adapters; switchPort is where a switch learned the adapter's MAC address (from the MAC tables of the device scan; via = phone or access point in between). "
        + "earlierAdapters are adapters earlier scans saw but the last one did not (the last scan lists only adapters with an IP address, so a dock or USB "
        + "adapter is missing when a notebook was last scanned elsewhere), with lastSeenUtc and switchPort; they still count for the computer at switch ports. "
        + "ipHistory lists the last IP addresses where the computer itself was seen (DHCP addresses change; the DNS does not count). "
        + "scanHistory lists the last scans, newest first: failure is the cause of a failed one (expected = false means a real error, "
        + "otherwise e.g. offline, stale DNS entry, VPN); answeringName is the computer that answered instead.")]
    public async Task<object> GetComputer([Description("Computer name, DNS name or id.")] string computer, CancellationToken ct = default)
    {
        var c = await computerService.GetDetailAsync((await caller.ComputerAsync(computer, ct)).Id, ct) ?? throw new McpException("The computer no longer exists.");
        var host = await virtualization.HostOfAsync(c, ct);
        var earlier = await computerService.EarlierAdaptersAsync(c.Id, ct);
        var ports = await devices.LocateAsync(c.NetworkAdapters.Select(a => a.MacAddress).Concat(earlier.Select(e => e.MacAddress)), ct);
        return new
        {
            computer = ComputerEndpoints.ToDto(c),
            hardware = new { c.CpuName, c.CpuCores, c.CpuLogicalProcessors, c.MemoryBytes, c.Gpu, c.FirmwareType, c.SecureBoot, c.TpmPresent, c.TpmVersion, c.TpmReady, c.BiosVersion },
            security = new
            {
                c.DefenderEnabled, c.DefenderRealTime, c.DefenderSignatureUpdatedUtc, c.AntivirusProducts, c.FirewallDomain, c.FirewallPrivate, c.FirewallPublic,
                c.UacEnabled, c.RdpEnabled, c.Smb1Enabled, c.CredentialGuard, c.LsaProtection, c.SystemDriveProtected,
                volumes = c.Volumes.Select(v => new { v.Drive, v.Protected, v.EncryptedPercent, v.Method }),
                macOS = c.IsMac ? new { firewall = c.MacFirewall, firewallStealth = c.MacFirewallStealth, gatekeeper = c.MacGatekeeper, sip = c.MacSip, automaticUpdateCheck = c.MacAutoUpdateCheck } : null,
            },
            updates = new { c.UpdatePendingCount, c.UpdatePendingSecurityCount, c.UpdateRebootRequired, c.UpdateLastSearchUtc, c.UpdateLastInstallUtc },
            disks = c.Disks.Select(d => new { d.Drive, d.SizeBytes, d.FreeBytes }),
            network = c.NetworkAdapters.Select(a => new
            {
                a.Name, a.MacAddress, a.IpAddresses, a.Gateways, a.DhcpEnabled,
                switchPort = WakeOnLan.NormalizeMac(a.MacAddress) is { } mac && ports.GetValueOrDefault(mac) is { } port
                    ? new { @switch = port.SwitchName, port.Port, port.Vlan, port.Via } : null,
            }),
            earlierAdapters = earlier.Count == 0 ? null : earlier.Select(e => new
            {
                name = e.AdapterName, macAddress = e.MacAddress, e.LastSeenUtc,
                switchPort = ports.GetValueOrDefault(e.MacAddress) is { } port ? new { @switch = port.SwitchName, port.Port, port.Vlan, port.Via } : null,
            }),
            // Wo der Rechner selbst gesehen wurde (Prüfung, Agent, Scan); computer.ipSeenUtc gilt für die aktuelle Adresse.
            ipHistory = (await computerService.IpHistoryAsync(c.Id, ct)).Select(h => new { h.Address, h.FirstSeenUtc, h.LastSeenUtc, source = h.Source.ToString() }),
            scanHistory = await ScanHistoryAsync(c.Id, ct),
            agent = new { c.AgentVersion, c.AgentLastSeenUtc },
            virtualization = new { isVirtual = c.IsVirtual || host is not null, host, hostReportedByGuest = c.ReportedHostName },
            // null = noch nicht erfasst (älterer Runner, Mac).
            updatePolicy = c.UpdatePolicyScanUtc is null ? null : UpdatePolicy(c),
            // null = noch nicht erfasst (älterer Runner, Mac).
            windowsFeatures = c.FeaturesScanUtc is null ? null : c.OptionalFeatures.Select(f => f.Name).Order(StringComparer.OrdinalIgnoreCase),
            wsl = c.WslScanUtc is null ? null : new
            {
                installed = c.WslInstalled, version = c.WslVersion,
                distributions = c.WslDistros.Select(d => new { d.Name, user = d.UserName ?? d.UserSid, d.WslVersion, d.LastUsedUtc, d.SizeBytes, fromEarlierScan = d.CarriedOver }),
            },
            customFields = (await customValues.GetAsync(c.Id, ct)).Select(v => new
            {
                key = v.Key, title = customValues.Fields.FirstOrDefault(f => f.Key.Equals(v.Key, StringComparison.OrdinalIgnoreCase))?.Title, value = v.Value, v.UpdatedUtc,
            }),
        };
    }

    private static object UpdatePolicy(Computer c)
    {
        var L = Inventory.Core.PassthroughLocalizer.Instance;
        var summary = Inventory.Core.UpdatePolicies.Summarize(c.UpdatePolicySettings, L);
        return new
        {
            configured = c.UpdatePolicySettings.Count > 0,
            source = summary.Source, wsusTargetGroup = summary.TargetGroup, automaticUpdates = summary.Automatic, gpos = summary.Gpos,
            conflictingGpos = summary.Conflicts, deferral = summary.Deferral,
            groupPolicyAppliedUtc = c.GroupPolicyAppliedUtc is { } applied ? DateTime.SpecifyKind(applied, DateTimeKind.Utc) : (DateTime?)null,
            // null = unbekannt (RSoP war nie lesbar).
            groups = c.PolicyGroups is null ? null : c.PolicyGroupNames,
            settings = c.UpdatePolicySettings.Select(s => new
            {
                s.Source, s.Key, s.Name, label = Inventory.Core.UpdatePolicies.Label(s, L), s.Value, display = Inventory.Core.UpdatePolicies.Display(s, L), s.Gpo,
                alsoSetBy = s.Overrides.Select(o => new { gpo = o.Gpo, value = o.Value }),
            }),
        };
    }

    /// <summary>Die letzten Scans eines Rechners, der neueste zuerst.</summary>
    private async Task<object[]> ScanHistoryAsync(int computerId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var attempts = await db.ScanAttempts.AsNoTracking().Where(a => a.ComputerId == computerId)
            .OrderByDescending(a => a.FinishedUtc).ThenByDescending(a => a.Id).Take(20).ToListAsync(ct);
        return [.. attempts.Select(a => (object)new
        {
            a.FinishedUtc, a.Success, durationSeconds = a.Duration is { } d ? (int?)Math.Round(d.TotalSeconds) : null,
            failure = a.Success ? null : (a.Failure ?? ScanFailure.Failed).ToString(),
            expected = a.Success ? (bool?)null : ScanFailures.IsExpected(a.Failure ?? ScanFailure.Failed),
            a.Address, a.AnsweringName, a.Error,
        })];
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "computer_software", Title = "Software on a computer", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Programs installed on one computer (name, version, publisher, install date).")]
    public async Task<object> ComputerSoftware([Description("Computer name, DNS name or id.")] string computer,
        [Description("Optional filter on the program name (substring).")] string? filter = null, CancellationToken ct = default)
    {
        var c = await computerService.GetDetailAsync((await caller.ComputerAsync(computer, ct)).Id, ct) ?? throw new McpException("The computer no longer exists.");
        var list = c.Software.Where(s => string.IsNullOrWhiteSpace(filter) || s.Name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Name).Select(s => new { s.Name, s.Version, s.Publisher, InstallDate = Inventory.Core.InventoryDates.Iso(s.InstallDate), s.PerUser });
        return McpCaller.Page(list);
    }

    /// <summary>Mit Rechnernamen werden höchstens so viele Versionen ausgewertet.</summary>
    private const int MaxVersionsWithComputers = 50;

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "find_software", Title = "Find software", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Which versions of a program are installed and on how many computers. With computers = true also lists the computer names per version.")]
    public async Task<object> FindSoftware([Description("Program name or part of it, e.g. 'Office', '7-Zip', 'Java'.")] string name,
        [Description("Also list the computer names per version.")] bool computers = false, CancellationToken ct = default)
    {
        var matches = (await reports.SoftwareAsync(ct)).Where(s => s.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Name).ThenBy(s => s.Version).ToList();
        if (!computers)
            return McpCaller.Page(matches.Select(s => new { s.Name, s.Version, s.Publisher, s.Computers }));
        var keys = matches.Take(MaxVersionsWithComputers).ToList();
        var names = keys.Select(k => k.Name).Distinct().ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Software.AsNoTracking().Where(x => names.Contains(x.Name))
            .Join(db.Computers, x => x.ComputerId, c => c.Id, (x, c) => new { x.Name, x.Version, Computer = c.Name }).ToListAsync(ct);
        var result = keys.Select(s => new
        {
            s.Name, s.Version, s.Publisher, s.Computers,
            computerNames = rows.Where(r => r.Name == s.Name && r.Version == s.Version).Select(r => r.Computer).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList(),
        });
        // total und truncated beziehen sich auf alle Treffer, nicht nur auf die ausgewerteten.
        return new { total = matches.Count, truncated = matches.Count > keys.Count, items = result };
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "missing_updates", Title = "Missing updates", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Pending Windows updates. With a computer: its pending updates. Without: every pending update across all computers with the number and names of computers missing it, security updates first.")]
    public async Task<object> MissingUpdates([Description("Computer name or id; empty = overview over all computers.")] string? computer = null,
        [Description("Only security and critical updates.")] bool securityOnly = false, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(computer))
        {
            var c = await computerService.GetDetailAsync((await caller.ComputerAsync(computer, ct)).Id, ct) ?? throw new McpException("The computer no longer exists.");
            return new
            {
                computer = c.Name, c.UpdateLastSearchUtc, c.UpdateRebootRequired,
                updates = c.PendingUpdates.Where(u => !securityOnly || u.IsSecurity).OrderByDescending(u => u.IsSecurity).ThenBy(u => u.Title)
                    .Select(u => new { u.Title, u.KbIds, u.Classification, u.Severity, u.IsSecurity }),
            };
        }
        var compliance = await reports.PatchComplianceAsync(ct);
        return McpCaller.Page(compliance.Updates.Where(u => !securityOnly || u.IsSecurity).OrderByDescending(u => u.IsSecurity).ThenByDescending(u => u.Computers)
            .Select(u => new { u.Title, u.KbIds, u.Classification, u.Severity, u.IsSecurity, u.Computers, computerNames = u.ComputerNames.Take(50) }));
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "list_collections", Title = "Collections", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Collections (groups of computers, static or rule-based) with their number of members.")]
    public async Task<object> ListCollections(CancellationToken ct = default) =>
        McpCaller.Page((await collections.ListAsync(ct)).Select(s => new { s.Collection.Id, s.Collection.Name, s.Collection.Description, s.Collection.IsDynamic, s.Collection.ParentId, members = s.Count }));

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "list_packages", Title = "Packages", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Software packages that can be deployed. Assistants can only deploy approved ones directly; others need an approval in the web interface.")]
    public async Task<object> ListPackages([Description("Optional filter on the name (substring).")] string? filter = null, CancellationToken ct = default) =>
        McpCaller.Page((await packages.ListAsync(ct)).Where(p => string.IsNullOrWhiteSpace(filter) || p.Name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Name).Select(p => new { p.Id, p.Name, p.Version, p.Description, approved = p.IsApproved, steps = p.Steps.Count }));

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "list_deployments", Title = "Deployments", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Recent deployments, newest first, with counts per outcome.")]
    public async Task<object> ListDeployments([Description("How many (default 20, at most 200).")] int take = 20,
        [Description("true = only deployments that are not finished yet.")] bool runningOnly = false, CancellationToken ct = default) =>
        McpCaller.Page((await deployments.ListAsync(Math.Clamp(take, 1, 200), ct)).Where(d => !runningOnly || d.FinishedUtc is null).Select(d => new
        {
            d.Id, d.PackageName, d.PackageVersion, d.CreatedUtc, d.FinishedUtc, targets = d.Targets.Count,
            succeeded = d.Targets.Count(t => t.Status is TargetStatus.Succeeded or TargetStatus.AlreadyInstalled),
            failed = d.Targets.Count(t => t.Status is TargetStatus.Failed or TargetStatus.Cancelled),
            waiting = d.Targets.Count(t => t.Status.IsWaiting()), d.StopReason,
        }));

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "get_deployment", Title = "Deployment details", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Status per computer of one deployment, with errors.")]
    public async Task<object> GetDeployment([Description("Deployment id.")] int id, CancellationToken ct = default)
    {
        var d = await deployments.GetAsync(id, ct) ?? throw new McpException($"Deployment {id} not found.");
        return new
        {
            d.Id, d.PackageName, d.PackageVersion, d.CreatedUtc, d.FinishedUtc, d.StopReason,
            targets = d.Targets.OrderBy(t => t.ComputerName).Select(t => new { t.ComputerName, status = t.Status, t.Error, t.StartedUtc, t.FinishedUtc, t.Pilot }),
        };
    }
}
