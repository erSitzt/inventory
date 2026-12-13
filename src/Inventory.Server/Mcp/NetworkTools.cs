using System.ComponentModel;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Api;
using Inventory.Server.Components;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Inventory.Server.Mcp;

/// <summary>Lesende Werkzeuge zu Netzwerkgeräten, IP-Adressen, Virtualisierung und der Microsoft-Lizenzierung; für jede Rolle.</summary>
[McpServerToolType]
public sealed class NetworkTools(DeviceService devices, IpAddressService ipAddresses, LicensingService licensing, VirtualizationService virtualization,
    HypervisorSyncService hypervisors, CablingMapService cabling)
{
    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "list_devices", Title = "Network devices", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Printers, switches, routers, storage and other devices found by the device scan. "
        + "kind: Printer, Switch, Router, Firewall, AccessPoint, Storage, Linux, Windows, Hypervisor, Camera, Phone, Ups, Management, Iot, Apple, Unknown.")]
    public async Task<object> ListDevices([Description("Only devices of this kind.")] DeviceKind? kind = null,
        [Description("Text in name, IP, model, manufacturer or location.")] string? query = null, CancellationToken ct = default)
    {
        IEnumerable<NetworkDevice> list = await devices.ListAsync(ct);
        if (kind is { } k)
            list = list.Where(d => d.Kind == k);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            list = list.Where(d => new[] { d.DisplayName, d.IpAddress, d.Model, d.Manufacturer, d.MacVendor, d.SysLocation, d.SerialNumber }
                .Any(t => t?.Contains(q, StringComparison.OrdinalIgnoreCase) == true));
        }
        return McpCaller.Page(list.Select(DeviceEndpoints.ToDto));
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "list_subnets", Title = "IP subnets", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Subnets of the IP address management with the number of addresses per status (in use, DNS only, stale, free, reserved, excluded).")]
    public async Task<object> ListSubnets(CancellationToken ct = default) => McpCaller.Page((await ipAddresses.GetViewsAsync(ct)).Select(IpAddressEndpoints.ToDto));

    /// <summary>Ein ganzes /24 passt in eine Antwort; größere Netze lassen sich über status eingrenzen.</summary>
    public const int MaxAddresses = 256;

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "subnet_addresses", Title = "Addresses of a subnet", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Every address of a subnet with its status and the evidence behind it (ping, ARP, inventory, DNS records, reservation). "
        + "status: Free, Stale, DnsOnly, InUse, Excluded, Reserved. Stale = only old traces such as an orphaned PTR record. "
        + "At most 256 addresses per call (total/truncated tell whether more exist); narrow larger subnets with status.")]
    public async Task<object> SubnetAddresses([Description("Subnet name, CIDR or id.")] string subnet,
        [Description("Only addresses with this status.")] IpAddressStatus? status = null, CancellationToken ct = default)
    {
        var view = await ViewAsync(ipAddresses, subnet, ct);
        return McpCaller.Page(view.Addresses.Where(a => status is null || a.Status == status).Select(IpAddressEndpoints.ToDto), MaxAddresses);
    }

    internal static async Task<IpSubnetView> ViewAsync(IpAddressService ipAddresses, string subnet, CancellationToken ct)
    {
        var subnets = await ipAddresses.ListSubnetsAsync(ct);
        var match = subnets.FirstOrDefault(s => s.Cidr == subnet.Trim()) ?? McpCaller.Pick(subnets, subnet, s => s.Id, s => s.Name, "subnet");
        return await ipAddresses.GetViewAsync(match.Id, ct) ?? throw new McpException("The subnet no longer exists.");
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "get_network_topology", Title = "Network cabling", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("How switches, routers and firewalls are connected (LLDP) and what is at their ports (MAC tables of the device scan): devices, "
        + "computers grouped per switch, hypervisor hosts with their VMs, and findings such as LLDP neighbors outside the inventory, VMs without a known host, "
        + "ports with many addresses but no LLDP neighbor (likely an unmanaged switch). The same data as the Cabling view of the network map, as text. "
        + "Node types: device, neighbor (reported by LLDP, not in the inventory), host, computers (group per switch), devices (three or more devices of one kind "
        + "at a switch), vms (VMs without a known host). "
        + "Link kinds: lldp, mac (learned at a switch port), guess (VMs at the port of only one host).")]
    public async Task<object> GetNetworkTopology(
        [Description("Only this node and its direct connections: name, IP address or node id (e.g. d12).")] string? node = null,
        [Description("Also list the computers and VMs in the groups and under the hosts, with switch, port and VLAN.")] bool members = false,
        CancellationToken ct = default)
    {
        var map = await cabling.BuildAsync(null, ct);
        var byId = map.Nodes.ToDictionary(n => n.Id);
        string Name(CablingNode n) => n.Type switch
        {
            CablingNodeType.Computers => $"{n.Count} computers at {map.Edges.Where(e => e.Target == n.Id).Select(e => byId[e.Source].Label).FirstOrDefault()}",
            CablingNodeType.Devices => $"{n.Count} {n.Icon} devices at {map.Edges.Where(e => e.Target == n.Id).Select(e => byId[e.Source].Label).FirstOrDefault()}",
            CablingNodeType.Vms => $"{n.Count} VMs without a known host",
            _ => n.Label,
        };
        IEnumerable<CablingNode> nodes = map.Nodes;
        IEnumerable<CablingEdge> edges = map.Edges;
        IEnumerable<CablingFinding> findings = map.Findings;
        if (!string.IsNullOrWhiteSpace(node))
        {
            var key = node.Trim();
            var target = byId.GetValueOrDefault(key)
                ?? McpCaller.Pick(map.Nodes.Where(n => n.Type is CablingNodeType.Device or CablingNodeType.Neighbor or CablingNodeType.Host).ToList(), key,
                    n => n.DeviceId ?? -1, n => string.Equals(n.Address, key, StringComparison.OrdinalIgnoreCase) ? key : n.Label, "node");
            edges = map.Edges.Where(e => e.Source == target.Id || e.Target == target.Id).ToList();
            var near = edges.SelectMany(e => new[] { e.Source, e.Target }).Append(target.Id).ToHashSet();
            nodes = map.Nodes.Where(n => near.Contains(n.Id));
            findings = map.Findings.Where(f => f.Nodes.Contains(target.Id));
        }
        var shown = nodes.ToList();
        return new
        {
            summary = new
            {
                switches = map.Switches, occupiedPorts = map.OccupiedPorts, devicesAndComputersAtPorts = map.Endpoints, hosts = map.Hosts,
                virtualMachines = map.VirtualMachines, virtualMachinesWithoutKnownHost = map.VmsWithoutHost,
            },
            nodes = McpCaller.Page(shown.Select(n => new
            {
                n.Id, n.Type, name = Name(n), kind = n.Icon, n.Address, online = n.Online, count = n.Count > 0 ? n.Count : (int?)null, vlans = n.Vlans,
                snmp = n.SnmpVersion is { } v ? (v == 3 ? "v3" : v == 1 ? "v1" : "v2c") : null,
            })),
            links = McpCaller.Page(edges.Select(e => new
            {
                from = Name(byId[e.Source]), fromId = e.Source, fromPort = e.SourcePort, to = Name(byId[e.Target]), toId = e.Target, toPort = e.TargetPort, e.Kind,
            })),
            members = members
                ? shown.Where(n => map.Members.ContainsKey(n.Id)).ToDictionary(n => n.Id, n => McpCaller.Page(map.Members[n.Id].Select(m => new
                    {
                        m.Name, role = m.Icon, m.Switch, m.Port, m.Vlan, via = m.Via, online = m.Online,
                    })))
                : null,
            findings = findings.Select(f => new
            {
                severity = f.Severity.ToString(), title = CablingTexts.Title(f, PassthroughLocalizer.Instance),
                detail = CablingTexts.Detail(f, PassthroughLocalizer.Instance), nodes = f.Nodes,
            }),
        };
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "list_virtual_hosts", Title = "Virtualization hosts and their VMs", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Physical virtualization hosts (ESXi hosts read from vCenter, XCP-ng hosts, inventoried Hyper-V hosts) with cluster, cores, DRS/HA and "
        + "the virtual machines on each, including VMs without an agent such as Linux servers. Answers which host a VM runs on. "
        + "query matches host, cluster or VM name (substring, case-insensitive) or a VM's IP address (exact): a host or cluster match lists all its VMs, otherwise only the matching VMs. "
        + "addresses = IPv4 addresses the guest tools (VMware Tools, Xen guest agent) last reported, also for VMs outside the inventory and the domain. "
        + "The data is as of the last sync of each management server (managers: lastSyncUtc, lastResult); with DRS a VM may have moved since. "
        + "No managers = no vCenter or XCP-ng is connected (Virtualization page in the web interface).")]
    public async Task<object> ListVirtualHosts(
        [Description("Host, cluster or VM name (substring) or IP address; empty = all.")] string? query = null, CancellationToken ct = default)
    {
        var q = query?.Trim();
        bool Match(string? text) => string.IsNullOrEmpty(q) || text?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;
        var hosts = new List<object>();
        foreach (var host in await virtualization.HostsAsync(ct))
        {
            // Ein Treffer auf Host oder Cluster zeigt den Host auch ohne VMs.
            var hostMatch = Match(host.Name) || Match(host.Cluster);
            var vms = hostMatch ? host.VirtualMachines : host.VirtualMachines.Where(v => Match(v.Name) || Match(v.GuestName) || (q is not null && v.Addresses?.Contains(q) == true)).ToList();
            if (!hostMatch && vms.Count == 0)
                continue;
            hosts.Add(new
            {
                name = host.Name, source = host.Source.ToString(), host.Cluster, managedBy = host.ManagerName, host.CpuSockets, host.CpuCores, host.Model,
                drs = host.ClusterDrs, ha = host.ClusterHa, inventoriedComputerId = host.ComputerId,
                virtualMachines = vms.Select(v => new { v.Name, running = v.Running, v.VirtualCpus, v.GuestOs, addresses = v.Addresses, inventoriedAs = v.GuestName, computerId = v.GuestComputerId }),
            });
        }
        var unplaced = (await virtualization.GuestsWithoutHostAsync(ct)).Where(c => Match(c.Name)).Select(c => c.Name).ToList();
        return new
        {
            managers = (await hypervisors.ListAsync(ct)).Select(m => new
            {
                m.Name, kind = HypervisorSyncService.Name(m.Kind), m.Enabled,
                lastSyncUtc = m.LastRunUtc is { } run ? DateTime.SpecifyKind(run, DateTimeKind.Utc) : (DateTime?)null, m.LastResult,
            }),
            hosts = McpCaller.Page(hosts),
            // Inventarisierte VMs, deren Host keine Quelle kennt, z. B. eine VMware-VM ohne angebundenes vCenter.
            virtualMachinesWithoutKnownHost = McpCaller.Page(unplaced),
        };
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "licensing_summary", Title = "Microsoft licensing", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Estimated Microsoft licence need (Windows Server and SQL Server per core) versus licences owned, per product, plus the data gaps that keep the estimate incomplete. An estimate, not an audit result.")]
    public async Task<object> LicensingSummary(CancellationToken ct = default)
    {
        var overview = await licensing.CalculateAsync(ct);
        return new
        {
            calculatedUtc = DateTime.SpecifyKind(overview.CalculatedUtc, DateTimeKind.Utc),
            balance = overview.Balances.Select(b => new { product = b.Product.Name, unit = b.Product.Unit, need = b.Need, stock = b.Stock, delta = b.Delta, missing = b.Missing,
                versions = b.Versions.Select(v => new { version = v.Version, need = v.Need, stock = v.Stock, missing = v.Missing }) }),
            windowsServerHosts = overview.WindowsServer.Hosts.Count,
            sqlServerEntries = overview.SqlServer.Entries.Count,
            gaps = overview.Gaps.Select(licensing.Format),
        };
    }
}
