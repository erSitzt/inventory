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
        + "kind: Printer, Switch, Router, Firewall, AccessPoint, Storage, Linux, Windows, Hypervisor, Camera, Phone, Ups, Management, Iot, Apple, Unknown. "
        + "model is the model name, partNumber the vendor's part number; sources says where model, partNumber, serialNumber and firmware come from: "
        + "manual (entered by hand in Inventory), deviceMib (printer, UPS or NAS MIB), entityMib (chassis entry), sysObjectId (table of known models) "
        + "or sysDescr (pattern of the device family). For values entered by hand, scanned holds what the last scan found, e.g. a newer firmware.")]
    public async Task<object> ListDevices([Description("Only devices of this kind.")] DeviceKind? kind = null,
        [Description("Text in name, IP, model, part number, manufacturer, serial number or location.")] string? query = null, CancellationToken ct = default)
    {
        IEnumerable<NetworkDevice> list = await devices.ListAsync(ct);
        if (kind is { } k)
            list = list.Where(d => d.Kind == k);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            list = list.Where(d => new[] { d.DisplayName, d.IpAddress, d.Model, d.PartNumber, d.Manufacturer, d.MacVendor, d.SysLocation, d.SerialNumber }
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
            // Nach Knoten-ID, Name wie in der Antwort (auch Gruppen), Adresse oder Geräte-ID.
            var target = byId.GetValueOrDefault(key)
                ?? McpCaller.Pick(map.Nodes, key, n => n.DeviceId ?? -1, n => string.Equals(n.Address, key, StringComparison.OrdinalIgnoreCase) ? key : Name(n), "node");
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
                snmp = n.SnmpVersion is { } v ? CablingMapBuilder.SnmpLabel(v) : null,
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
            findings = McpCaller.Page(findings.Select(f => new
            {
                severity = f.Severity.ToString(), title = CablingTexts.Title(f, PassthroughLocalizer.Instance),
                detail = CablingTexts.Detail(f, PassthroughLocalizer.Instance), nodes = f.Nodes,
            })),
        };
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "find_network_path", Title = "Where is it connected", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Where a computer, device, hypervisor host, VM or MAC address is connected: switch and port with VLAN, a phone or access point in between, "
        + "the host of a VM, and the way from there over the switches up to the gateway, with the evidence for each step (MAC tables, LLDP, hypervisors). "
        + "Without a port: possible reasons. The same as the Path view of the network map. "
        + "Link kinds (how): lldp, mac (address learned at the port), via (behind a phone or in the WLAN of an access point), vm (runs on the host), "
        + "guess (VM at the port of only one host).")]
    public async Task<object> FindNetworkPath([Description("Name, IP address or MAC address.")] string query, CancellationToken ct = default)
    {
        var map = await cabling.BuildAsync(null, ct);
        var matches = CablingPaths.Find(map, query);
        if (matches.Count == 0)
            throw new McpException($"Nothing in the cabling matches '{query.Trim()}'.");
        var trace = CablingPaths.Trace(map, matches[0]);
        string Text(CablingStatement statement) => CablingTexts.Statement(statement, PassthroughLocalizer.Instance);
        var byId = map.Nodes.ToDictionary(n => n.Id);
        return new
        {
            target = new
            {
                trace.Target.Name, trace.Target.Kind, trace.Target.Address, macs = trace.Target.Macs,
                @switch = trace.Target.Switch is { } id && byId.TryGetValue(CablingMapBuilder.DeviceNode(id), out var sw) ? sw.Label : null,
                trace.Target.Port, trace.Target.Vlan,
            },
            found = trace.Found,
            answer = Text(trace.Answer),
            // Vom Gesuchten nach oben; "up" sagt, wie das Glied mit dem nächsten verbunden ist.
            path = trace.Hops.Select((hop, i) => new
            {
                hop.Name, hop.Kind, deviceKind = hop.Icon, hop.Address, node = hop.Node, guessed = hop.Guess ? true : (bool?)null,
                up = i < trace.Links.Count ? new { how = trace.Links[i].How, port = trace.Links[i].LowerPort, nextPort = trace.Links[i].UpperPort } : null,
            }),
            evidence = trace.Proofs.Select(Text),
            reasons = trace.Hints.Count > 0 ? trace.Hints.Select(Text) : null,
            otherMatches = matches.Count > 1 ? matches.Skip(1).Select(m => m.Name) : null,
        };
    }

    [McpPermission(Permissions.InventoryRead)]
    [McpServerTool(Name = "get_switch_ports", Title = "Ports of a switch", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Every port of a switch (also the free ones, from its port list) with what is connected: category (uplink, host, computer, phone, device, "
        + "accesspoint, vms = VMs without a known host, many = many addresses without LLDP neighbor, unknown = not in the inventory, free), the LLDP neighbor, "
        + "link state, speed, medium (copper, fiber, dac: the active half of a dual-personality port) with the Ethernet type such as 1000BASE-SX, description, "
        + "VLANs and the MAC addresses connected there with their owner. The same as the Switch ports view of the network map. "
        + "Link aggregations (Trk, Bridge-Aggregation, lag) have aggregate = true, bundleMode (lacp or static) and their members with carrying = the member "
        + "carries traffic in the bundle (LACP selected, else link up); a member port names its bundle. Their LLDP neighbor is that of the members. "
        + "management = true marks a management port (oobm, M-GigabitEthernet, mgmt). summary counts the physical ports, without bundles and management ports. "
        + "The lanes of a QSFP port that is not split (Aruba CX lists 1/1/49:1 to :4 next to 1/1/49) are left out unless asked for by port; "
        + "the lanes of a split port (Ten-GigabitEthernet1/0/50:1 on Comware) are ports of their own. Aggregations without members, link or addresses "
        + "(FASTPATH switches such as UniFi list 3/1 to 3/26 whether configured or not) are left out the same way. "
        + "parts = power supplies, fans and modules with stack member and state (ok, faulty, empty bay, unknown when the switch does not report it; "
        + "a module without a reported state counts as ok when one of its ports, for a stacking module a stacking port, has link). "
        + "layouts = the port layout template that draws the front and rear, per stack member in drawing order, with its source (photo, snmp, datasheet = not yet checked) "
        + "and own = true for a layout created in Inventory instead of one that ships with it; "
        + "missing when no template fits the model and the arrangement is estimated. "
        + "location = the sysLocation the switch reports (building / room / rack). "
        + "For a stack (HPE stacking or Comware IRF) also its members with role, model, serial number, firmware and the location kept per member in Inventory "
        + "(with rackUnit = topmost unit in the rack), the order in which the drawing stacks them "
        + "(following the ring, so neighbors are drawn one below the other; members at one location with a rack unit top to bottom), "
        + "and the stacking cables with their link; "
        + "shape ring or mesh means one cable may fail, chain means a single cable failure splits the stack, split means it is split already; "
        + "disputed means the other end reports a different neighbor (stale table), such a cable does not count as connected. "
        + "notice = why the ports are missing or out of date: missed (the last scan of its range did not find it; sinceUtc = last seen), "
        + "snmpSilent (answered SNMP before but not in the recent scans although reachable; sinceUtc = last answer, missing when before Inventory kept it), "
        + "noSnmp (never answered SNMP), noPorts (answers SNMP, reports no ports); oldPorts = the ports listed are from before. "
        + "A switch without ports is found too and comes with its notice only.")]
    public async Task<object> GetSwitchPorts([Description("Switch name, IP address or device id.")] string @switch,
        [Description("Only this port, with all its addresses.")] string? port = null,
        [Description("Only ports of this category.")] string? category = null, CancellationToken ct = default)
    {
        var map = await cabling.BuildAsync(null, ct);
        var withPorts = map.Ports.Select(p => p.Switch).Concat(map.SwitchNotes.Select(n => n.Switch)).ToHashSet();
        var key = @switch.Trim();
        // Ein Switch mit Hinweis, aber ohne Knoten in der Karte (kein SNMP, von keinem gemeldet), ist trotzdem zu finden.
        var nodes = map.Nodes.Where(n => n.DeviceId is { } id && withPorts.Contains(id)).ToList();
        nodes.AddRange(map.SwitchNotes.Where(s => !nodes.Any(n => n.DeviceId == s.Switch)).Select(s => new CablingNode(CablingMapBuilder.DeviceNode(s.Switch),
            CablingNodeType.Device, s.Name, nameof(DeviceKind.Switch), s.Address, $"devices/{s.Switch}", s.Issue != CablingSwitchIssue.Missed, DeviceId: s.Switch)));
        var node = McpCaller.Pick(nodes, key, n => n.DeviceId!.Value,
            n => string.Equals(n.Address, key, StringComparison.OrdinalIgnoreCase) ? key : n.Label, "switch");
        var all = map.Ports.Where(p => p.Switch == node.DeviceId).ToList();
        // Lanes eines Käfigs, der nicht aufgeteilt ist, und leere Bündel nur auf ausdrückliche Frage.
        var idle = CablingFront.Idle(all);
        var ports = all.Where(p => !idle.Contains(p.Name)).ToList();
        if (!string.IsNullOrWhiteSpace(port))
            ports = [McpCaller.Pick(all, port, _ => -1, p => p.Name, "port")];
        if (!string.IsNullOrWhiteSpace(category))
            ports = [.. ports.Where(p => string.Equals(p.Category, category.Trim(), StringComparison.OrdinalIgnoreCase))];
        var single = ports.Count == 1 && !string.IsNullOrWhiteSpace(port);
        var stack = await devices.StackAsync(node.DeviceId!.Value, ct);
        var parts = await devices.PartsAsync(node.DeviceId!.Value, ct);
        var front = map.Front(node.DeviceId!.Value);
        var hardware = map.Hardware.GetValueOrDefault(node.DeviceId!.Value);
        var places = hardware?.Places ?? new Dictionary<int, (string Location, int? RackUnit)>();
        var device = await devices.GetAsync(node.DeviceId!.Value, ct);
        var bundles = CablingBundles.Of([.. map.Ports.Where(p => p.Switch == node.DeviceId)]).ToDictionary(b => b.Port.Name);
        var note = map.SwitchNotes.FirstOrDefault(n => n.Switch == node.DeviceId);
        return new
        {
            @switch = new
            {
                name = node.Label, node.Address, snmp = node.SnmpVersion is { } v ? CablingMapBuilder.SnmpLabel(v) : null, node = node.Id,
                location = hardware?.SysLocation,
                model = device?.Model, partNumber = device?.PartNumber, serialNumber = device?.SerialNumber, firmware = device?.Firmware,
                sources = device is null ? null : DeviceEndpoints.Sources(device),
                scanned = device is null ? null : DeviceEndpoints.Scanned(device),
            },
            notice = note is null ? null : new
            {
                issue = note.Issue switch
                {
                    CablingSwitchIssue.Missed => "missed", CablingSwitchIssue.SnmpSilent => "snmpSilent", CablingSwitchIssue.NoSnmp => "noSnmp", _ => "noPorts",
                },
                sinceUtc = note.Since, oldPorts = note.HasPorts && note.Issue is CablingSwitchIssue.Missed or CablingSwitchIssue.SnmpSilent ? true : (bool?)null,
            },
            layouts = front.Panels.Count == 0 ? null : front.Panels.Select(p => new { p.Member, name = p.Layout.Name, p.Layout.Source, own = p.Layout.Own ? true : (bool?)null }),
            stack = stack is null ? null : new
            {
                kind = stack.Kind == StackKind.Irf ? "irf" : "stacking",
                shape = stack.Shape.ToString().ToLowerInvariant(),
                order = SwitchStacks.Arrange(SwitchStacks.Order(stack), places),
                members = stack.Members.Select(m => new
                {
                    m.Number, role = m.Role.ToString().ToLowerInvariant(), m.Model, m.SerialNumber, m.Firmware, m.Priority,
                    location = places.TryGetValue(m.Number, out var place) ? place.Location : null,
                    rackUnit = places.TryGetValue(m.Number, out var unit) ? unit.RackUnit : null,
                }),
                cables = stack.Cables.Select(c => new
                {
                    from = $"{c.From.Member}/{c.From.Port}", fromPorts = c.From.Interfaces,
                    to = c.ToMember is { } to ? c.ToPort is { } toPort ? $"{to}/{toPort}" : $"{to}" : null, toPorts = c.To?.Interfaces,
                    up = c.ToMember is null ? (bool?)null : c.Up,
                    disputed = c.Disputed ? true : (bool?)null,
                }),
            },
            parts = parts.Count == 0 ? null : parts.Select(p => new
            {
                p.Member, kind = p.Kind switch { DevicePartKind.PowerSupply => "powerSupply", DevicePartKind.Fan => "fan", _ => "module" }, p.Name, p.Model, p.SerialNumber,
                state = p.State switch { DevicePartState.Ok => "ok", DevicePartState.Faulty => "faulty", DevicePartState.Missing => "empty", _ => "unknown" },
            }),
            // Wie in der Ansicht: Bündel und Verwaltungsports zählen nicht mit.
            summary = CablingFront.Countable(all).GroupBy(p => p.Category).ToDictionary(g => g.Key, g => g.Count()),
            ports = McpCaller.Page(ports.Select(p => new
            {
                p.Name, p.Category, connected = CablingTexts.Who(p, PassthroughLocalizer.Instance), up = p.Up, speedMbps = p.SpeedMbps, description = p.Alias,
                medium = p.Medium == PortMedium.Unknown ? null : p.Medium switch { PortMedium.Copper => "copper", PortMedium.Fiber => "fiber", _ => "dac" }, mauType = p.MauType,
                aggregate = p.Aggregate ? true : (bool?)null,
                bundleMode = p.Aggregate ? p.BundleMode switch { PortBundleMode.Lacp => "lacp", PortBundleMode.Static => "static", _ => null } : null,
                members = p.Aggregate ? bundles.GetValueOrDefault(p.Name)?.Members.Select(m => new { m.Name, carrying = CablingBundles.Carries(m) }) : null,
                bundle = p.Bundle, carrying = p.Bundle is null ? (bool?)null : CablingBundles.Carries(p),
                management = CablingFront.IsManagement(p.Name) ? true : (bool?)null,
                vlans = p.Vlans.Count > 0 ? p.Vlans : null,
                lldp = p.Neighbor is { } n ? new { n.Name, n.Port, kind = n.Icon, inInventory = n.Known, n.Address } : null,
                addresses = p.Macs.Count, passingThrough = p.Transit > 0 ? p.Transit : (int?)null,
                macs = single || p.Macs.Count <= 5
                    ? (single ? p.Macs : p.Macs.Take(5)).Select(m => new { m.Mac, owner = m.Name, m.Kind, ownerKind = m.Icon, host = m.Detail is { Length: > 0 } ? m.Detail : null, guessed = m.Guess ? true : (bool?)null, m.Vlan })
                    : null,
                note = CablingTexts.Note(p, PassthroughLocalizer.Instance),
            }), 200),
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
