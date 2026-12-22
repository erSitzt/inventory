using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;

namespace Inventory.Tests;

/// <summary>Verkabelungskarte: Switches mit LLDP, Endgeräte und Rechner an Ports, Hosts mit ihren VMs und die Befunde.</summary>
public class CablingMapTests
{
    /// <param name="snmp">Gespeicherte SNMP-Version: 0 = v1, 1 = v2c, 3 = v3, null = keine Antwort.</param>
    private static CablingDevice Device(int id, string name, DeviceKind kind, string? mac = null, int? snmp = 1, string? ip = null, int? computer = null,
        bool online = true) =>
        new(id, name, kind, ip ?? $"192.0.2.{id}", mac, null, online, snmp is not null, snmp, null, computer);

    private static DeviceNeighbor Lldp(int device, string port, int? neighbor = null, LldpCapabilities capabilities = LldpCapabilities.Bridge, string? name = null,
        string? chassis = null, string? portId = null, string? description = null, string? address = null) =>
        new() { NetworkDeviceId = device, LocalPort = port, NeighborDeviceId = neighbor, Capabilities = capabilities, SystemName = name, ChassisId = chassis,
            PortId = portId, PortDescription = description, ManagementAddress = address };

    private static DevicePortMac Mac(int device, string port, string mac, int count = 1, int? vlan = null, bool uplink = false) =>
        new() { NetworkDeviceId = device, Port = port, MacAddress = mac, PortMacCount = count, Vlan = vlan, Uplink = uplink };

    private static CablingComputer Computer(int id, string name, string? mac = null, bool virtualMachine = false, string? host = null) =>
        new(id, name, true, virtualMachine ? ChassisKind.VirtualMachine : ChassisKind.Desktop, mac is null ? [] : [mac], virtualMachine, host);

    private static CablingMap Build(IReadOnlyList<CablingDevice> devices, IReadOnlyList<DeviceNeighbor>? neighbors = null, IReadOnlyList<DevicePortMac>? macs = null,
        IReadOnlyList<CablingComputer>? computers = null, IReadOnlyList<CablingHost>? hosts = null, bool v3 = false) =>
        CablingMapBuilder.Build(devices, neighbors ?? [], macs ?? [], computers ?? [], hosts ?? [], v3);

    [Fact]
    public void Switches_are_linked_once_with_the_ports_of_both_ends()
    {
        var map = Build([Device(1, "fw-01", DeviceKind.Firewall), Device(2, "sw-01", DeviceKind.Switch), Device(3, "sw-02", DeviceKind.Switch)],
            [Lldp(2, "25", 3, portId: "Gi1/0/25"), Lldp(3, "25", 2), Lldp(2, "28", 1, LldpCapabilities.Router, description: "internal1")]);

        var link = Assert.Single(map.Edges, e => new[] { e.Source, e.Target }.Order().SequenceEqual(["d2", "d3"]));
        Assert.Equal((CablingLinkKind.Lldp, "25", "25"), (link.Kind, link.SourcePort, link.TargetPort));
        var firewall = Assert.Single(map.Edges, e => e.Target == "d1");
        Assert.Equal(("d2", "28", "internal1"), (firewall.Source, firewall.SourcePort, firewall.TargetPort));
        Assert.Equal(2, map.Switches);
        // Meldet nur das Telefon die Verbindung, führt die Linie trotzdem vom Switch zum Telefon.
        var phone = Build([Device(2, "sw-01", DeviceKind.Switch), Device(9, "phone-09", DeviceKind.Phone)], [Lldp(9, "WAN", 2, portId: "7")]).Edges.Single();
        Assert.Equal(("d2", "d9", "7", "WAN"), (phone.Source, phone.Target, phone.SourcePort, phone.TargetPort));
        // Ohne MAC-Tabellen bleibt nur der Hinweis darauf.
        Assert.Equal([CablingFindingCode.NoMacTable], map.Findings.Select(f => f.Code));
    }

    [Fact]
    public void A_switch_outside_the_inventory_is_drawn_and_reported_but_a_phone_is_not()
    {
        var map = Build([Device(2, "sw-01", DeviceKind.Switch)],
            [Lldp(2, "48", name: "sw-store", chassis: "02-00-5E-00-00-48", address: "192.0.2.99"),
             Lldp(2, "7", capabilities: LldpCapabilities.Telephone | LldpCapabilities.Bridge, name: "phone-07", chassis: "02:00:5E:00:00:07")]);

        var ghost = Assert.Single(map.Nodes, n => n.Type == CablingNodeType.Neighbor);
        Assert.Equal(("sw-store", nameof(DeviceKind.Switch), "192.0.2.99"), (ghost.Label, ghost.Icon, ghost.Address));
        Assert.Equal("48", Assert.Single(map.Edges, e => e.Target == ghost.Id).SourcePort);
        var finding = Assert.Single(map.Findings, f => f.Code == CablingFindingCode.UnknownNeighbor);
        Assert.Equal(CablingSeverity.Important, finding.Severity);
        Assert.Equal(["sw-store", "sw-01", "48", "192.0.2.99"], finding.Args);
        Assert.Contains(ghost.Id, finding.Nodes);
    }

    [Fact]
    public void Access_points_outside_the_inventory_are_one_finding_and_an_esxi_host_sending_lldp_is_its_host()
    {
        const LldpCapabilities ap = LldpCapabilities.Bridge | LldpCapabilities.AccessPoint;
        var map = Build([Device(2, "sw-01", DeviceKind.Switch), Device(3, "sw-02", DeviceKind.Switch)],
            [
                Lldp(2, "1", capabilities: ap, name: "ap-03", chassis: "02:00:5E:00:0A:03", address: "192.0.2.13"),
                Lldp(2, "2", capabilities: ap, name: "ap-01", chassis: "02:00:5E:00:0A:01", address: "192.0.2.11"),
                Lldp(3, "5", capabilities: ap, name: "ap-02", chassis: "02:00:5E:00:0A:02", address: "198.51.100.12"),
                Lldp(3, "48", name: "sw-store", chassis: "02:00:5E:00:00:48"),
                // ESXi über den Distributed Switch: Name und vmnic, keine Chassis-MAC.
                Lldp(2, "20", name: "esx-01.example.test", portId: "vmnic1"), Lldp(3, "20", name: "esx-01.example.test", portId: "vmnic3"),
            ],
            hosts: [new CablingHost("v1", "esx-01", null, "virtualization/hosts/v1", [new CablingVm("vm-01", null, true)])]);

        var aps = Assert.Single(map.Findings, f => f.Code == CablingFindingCode.UnknownAccessPoints);
        Assert.Equal(CablingSeverity.Info, aps.Severity);
        Assert.Equal(["3", "ap-01, ap-02, ap-03", "192.0.2.0/24, 198.51.100.0/24"], aps.Args);
        Assert.Equal(3, map.Nodes.Count(n => n.Type == CablingNodeType.Neighbor && n.Icon == nameof(DeviceKind.AccessPoint)));
        Assert.Equal("sw-store", Assert.Single(map.Findings, f => f.Code == CablingFindingCode.UnknownNeighbor).Args[0]);
        // Der Host steht an beiden Ports, als bekannter Nachbar.
        Assert.DoesNotContain(map.Nodes, n => n.Label.StartsWith("esx-01.", StringComparison.Ordinal));
        var esx = map.Ports.Where(p => p.Name == "20").ToList();
        Assert.Equal(2, esx.Count);
        Assert.All(esx, p => Assert.Equal((CablingPortCategory.Host, "esx-01", true, "virtualization/hosts/v1"),
            (p.Category, p.Neighbor!.Name, p.Neighbor.Known, p.Neighbor.Href)));
    }

    [Fact]
    public void Computers_are_grouped_per_switch_with_port_vlan_and_the_phone_in_between()
    {
        var map = Build([Device(2, "sw-01", DeviceKind.Switch)],
            [Lldp(2, "7", capabilities: LldpCapabilities.Telephone | LldpCapabilities.Bridge, name: "phone-07", chassis: "02:00:5E:00:00:07")],
            [Mac(2, "7", "02:00:5E:00:01:01", 2, 10), Mac(2, "7", "02:00:5E:00:00:07", 2, 10), Mac(2, "3", "02:00:5E:00:01:02", 1, 20)],
            [Computer(11, "pc-0147", "02:00:5E:00:01:01"), Computer(12, "pc-0210", "02:00:5E:00:01:02"), Computer(13, "nb-elsewhere", "02:00:5E:00:01:99")]);

        var group = Assert.Single(map.Nodes, n => n.Type == CablingNodeType.Computers);
        Assert.Equal(("pc:2", 2), (group.Id, group.Count));
        Assert.Equal([10, 20], group.Vlans);
        Assert.Equal("3, 7", Assert.Single(map.Edges, e => e.Target == group.Id).SourcePort);
        var members = map.Members[group.Id];
        Assert.Equal(["pc-0210", "pc-0147"], members.Select(m => m.Name));
        Assert.Equal(("sw-01", "7", 10, "phone-07", "computers/11"), (members[1].Switch, members[1].Port, members[1].Vlan, members[1].Via, members[1].Href));
        Assert.Null(members[0].Via);
        Assert.Equal(2, map.Endpoints);
    }

    [Fact]
    public void A_virtual_machine_counts_towards_its_host_which_hangs_at_the_port_of_its_vms()
    {
        var host = new CablingHost("v5", "esx-01", "Cluster A", "virtualization", [new CablingVm("app01", 11, true), new CablingVm("db01", null, false)]);
        var map = Build([Device(2, "sw-01", DeviceKind.Switch)], macs: [Mac(2, "1", "02:00:5E:00:02:01", 5, 30)],
            computers: [Computer(11, "app01", "02:00:5E:00:02:01", virtualMachine: true, host: "v5")], hosts: [host]);

        var node = Assert.Single(map.Nodes, n => n.Type == CablingNodeType.Host);
        Assert.Equal(("h:v5", "esx-01", 2), (node.Id, node.Label, node.Count));
        Assert.Equal([30], node.Vlans);
        Assert.Equal(("d2", "1", CablingLinkKind.Mac), Assert.Single(map.Edges, e => e.Target == node.Id) is var e ? (e.Source, e.SourcePort, e.Kind) : default);
        Assert.Equal(["app01", "db01"], map.Members[node.Id].Select(m => m.Name));
        Assert.Equal(("computers/11", "1"), (map.Members[node.Id][0].Href, map.Members[node.Id][0].Port));
        Assert.Null(map.Members[node.Id][1].Href);
        Assert.DoesNotContain(map.Nodes, n => n.Type is CablingNodeType.Computers or CablingNodeType.Vms);
        Assert.Equal((1, 2, 0), (map.Hosts, map.VirtualMachines, map.VmsWithoutHost));
        Assert.Empty(map.Findings);
    }

    [Fact]
    public void Virtual_machines_without_a_host_are_guessed_at_the_port_of_the_only_host_there()
    {
        var host = new CablingHost("c20", "hv-01", null, "computers/20", [], ComputerId: 20);
        var map = Build([Device(2, "sw-01", DeviceKind.Switch)],
            macs: [Mac(2, "4", "02:00:5E:00:03:20", 2), Mac(2, "4", "02:00:5E:00:03:21", 2), Mac(2, "9", "02:00:5E:00:03:22")],
            computers: [Computer(20, "hv-01", "02:00:5E:00:03:20"), Computer(21, "vm-guessed", "02:00:5E:00:03:21", true), Computer(22, "vm-port9", "02:00:5E:00:03:22", true),
                Computer(23, "vm-nowhere", "02:00:5E:00:03:23", true)],
            hosts: [host]);

        Assert.Equal(CablingLinkKind.Guess, Assert.Single(map.Edges, e => e.Target == "vm:h:c20").Kind);
        Assert.Equal("h:c20", Assert.Single(map.Edges, e => e.Target == "vm:h:c20").Source);
        Assert.Equal(("d2", "9", CablingLinkKind.Mac), Assert.Single(map.Edges, e => e.Target == "vm:d2") is var e ? (e.Source, e.SourcePort, e.Kind) : default);
        Assert.Equal(["vm-guessed"], map.Members["vm:h:c20"].Select(m => m.Name));

        var findings = map.Findings.Where(f => f.Code == CablingFindingCode.VmsWithoutHost).ToList();
        Assert.Equal(3, findings.Count);
        Assert.Equal(["1", "vm-guessed", "hv-01", "sw-01", "4"], findings.Single(f => f.Nodes.Contains("vm:h:c20")).Args);
        Assert.Equal(["1", "vm-port9", "", "sw-01", "9"], findings.Single(f => f.Nodes.Contains("vm:d2")).Args);
        var nowhere = findings.Single(f => f.Severity == CablingSeverity.Hint);
        Assert.Equal(["1", "vm-nowhere", "", "", ""], nowhere.Args);
        Assert.Empty(nowhere.Nodes);
        // Ports mit Host oder VMs gelten nicht als Switch ohne Verwaltung.
        Assert.DoesNotContain(map.Findings, f => f.Code == CablingFindingCode.UnmanagedSwitch);
        // Die Summen zählen alle VMs ohne Host, auch die ohne Port.
        Assert.Equal((1, 3, 3), (map.Hosts, map.VirtualMachines, map.VmsWithoutHost));
    }

    [Fact]
    public void Many_addresses_at_a_port_without_lldp_point_to_an_unmanaged_switch()
    {
        var macs = Enumerable.Range(1, 6).Select(i => Mac(2, "12", $"02:00:5E:00:04:{i:X2}", 6))
            .Concat(Enumerable.Range(1, 8).Select(i => Mac(2, "25", $"02:00:5E:00:05:{i:X2}", 8))).ToList();
        var map = Build([Device(2, "sw-01", DeviceKind.Switch)], [Lldp(2, "25", name: "sw-store", chassis: "02:00:5E:00:00:25")], macs);

        var finding = Assert.Single(map.Findings, f => f.Code == CablingFindingCode.UnmanagedSwitch);
        Assert.Equal(["sw-01", "12", "6"], finding.Args);
        Assert.Equal(CablingSeverity.Hint, finding.Severity);
    }

    [Fact]
    public void A_switch_that_went_silent_or_was_not_found_keeps_its_place_with_the_reason()
    {
        var now = new DateTime(2026, 12, 21, 6, 0, 0, DateTimeKind.Utc);
        IReadOnlyList<CablingDevice> devices =
        [
            Device(1, "core", DeviceKind.Switch),
            // Antwortet seit drei Wochen nicht mehr auf SNMP, ist aber erreichbar; Ports gab es nie.
            Device(2, "sw-quiet", DeviceKind.Switch) with { SnmpSilent = true, SnmpSeenUtc = now.AddDays(-20), LastSeenUtc = now },
            // Vom letzten Scan nicht gefunden.
            Device(3, "sw-gone", DeviceKind.Switch, online: false) with { LastSeenUtc = now.AddDays(-60), Missed = true },
            // Verstummt, seit wann unbekannt, mit einer MAC-Tabelle von früher.
            Device(4, "sw-stale", DeviceKind.Switch) with { SnmpSilent = true, LastSeenUtc = now },
            Device(5, "sw-blind", DeviceKind.Switch),
            Device(6, "sw-never", DeviceKind.Switch, snmp: null),
            // Ein Router ohne Ports ist gewöhnlich; verstummt er, zählt er mit.
            Device(7, "gw", DeviceKind.Router) with { SnmpSilent = true, SnmpSeenUtc = now.AddDays(-2), LastSeenUtc = now },
            // Ohne SNMP und von keinem Switch gemeldet, also nicht in der Karte; antwortet auch nicht auf Ping, ist aber nicht vermisst.
            Device(8, "sw-alone", DeviceKind.Switch, snmp: null, online: false),
        ];
        IReadOnlyList<DeviceNeighbor> lldp = [Lldp(1, "1", 2), Lldp(1, "2", 3), Lldp(1, "3", 4), Lldp(1, "4", 5), Lldp(1, "5", 6), Lldp(1, "6", 7, LldpCapabilities.Router)];
        IReadOnlyList<DevicePortMac> macs = [Mac(1, "10", "02:00:5E:00:07:01"), Mac(4, "7", "02:00:5E:00:07:02")];

        var map = Build(devices, lldp, macs);

        Assert.Equal(
        [
            ("gw", CablingSwitchIssue.SnmpSilent, now.AddDays(-2), false), ("sw-alone", CablingSwitchIssue.NoSnmp, (DateTime?)null, false),
            ("sw-blind", CablingSwitchIssue.NoPorts, null, false),
            ("sw-gone", CablingSwitchIssue.Missed, now.AddDays(-60), false), ("sw-never", CablingSwitchIssue.NoSnmp, null, false),
            ("sw-quiet", CablingSwitchIssue.SnmpSilent, now.AddDays(-20), false), ("sw-stale", CablingSwitchIssue.SnmpSilent, null, true),
        ], map.SwitchNotes.Select(n => (n.Name, n.Issue, n.Since, n.HasPorts)));
        Assert.Equal(["3", "gw, sw-quiet, sw-stale"], Assert.Single(map.Findings, f => f.Code == CablingFindingCode.SnmpSilent).Args);
        Assert.Equal(CablingSeverity.Hint, map.Findings.Single(f => f.Code == CablingFindingCode.SnmpSilent).Severity);
        Assert.Equal(["1", "sw-gone"], Assert.Single(map.Findings, f => f.Code == CablingFindingCode.SwitchMissed).Args);
        // Ohne MAC-Tabelle heißt nur, wer jetzt antwortet: Verstummte und nicht gefundene liefern gar nichts.
        Assert.Equal(["1", "sw-blind"], Assert.Single(map.Findings, f => f.Code == CablingFindingCode.NoMacTable).Args);
    }

    [Fact]
    public void A_device_counts_as_silent_after_half_a_day_without_snmp_and_as_missed_when_its_range_scan_did_not_see_it()
    {
        var now = new DateTime(2026, 12, 21, 6, 0, 0, DateTimeKind.Utc);
        var range = new NetworkRange { Name = "lan", Addresses = "192.0.2.0/24", LastScanUtc = now };
        NetworkDevice Seen(bool responded, DateTime? snmp, DateTime last) =>
            new() { IpAddress = "192.0.2.1", SnmpResponded = responded, SnmpSeenUtc = snmp, LastSeenUtc = last, NetworkRange = range };

        Assert.False(Seen(true, now, now).SnmpSilent);
        // Ein verlorener Scan zählt nicht, ein halber Tag ohne Antwort schon; ohne Zeit (vor dem Festhalten verstummt) gleich.
        Assert.False(Seen(true, now.AddHours(-11), now).SnmpSilent);
        Assert.True(Seen(true, now.AddHours(-13), now).SnmpSilent);
        Assert.True(Seen(true, null, now).SnmpSilent);
        Assert.False(Seen(false, null, now).SnmpSilent);
        Assert.False(Seen(true, now, now.AddMinutes(-20)).Missed);
        Assert.True(Seen(true, now, now.AddDays(-1)).Missed);
        Assert.False(new NetworkDevice { IpAddress = "192.0.2.2", LastSeenUtc = now.AddDays(-30) }.Missed);
    }

    [Fact]
    public void Old_snmp_is_reported_only_when_v3_users_exist_and_switches_without_a_mac_table_always()
    {
        // sw-04 antwortet nur auf SNMP v1 und hat weder LLDP noch MAC-Tabelle: Er steht allein in der Karte und in beiden Befunden.
        IReadOnlyList<CablingDevice> devices = [Device(2, "sw-01", DeviceKind.Switch), Device(3, "sw-02", DeviceKind.Switch, snmp: 3), Device(4, "sw-03", DeviceKind.Switch),
            Device(5, "sw-04", DeviceKind.Switch, snmp: 0), Device(6, "sw-silent", DeviceKind.Switch, snmp: null)];
        IReadOnlyList<DeviceNeighbor> lldp = [Lldp(2, "25", 3), Lldp(2, "26", 4)];
        IReadOnlyList<DevicePortMac> macs = [Mac(2, "1", "02:00:5E:00:06:01"), Mac(3, "1", "02:00:5E:00:06:02")];

        var map = Build(devices, lldp, macs, v3: true);
        Assert.Equal(["3", "sw-01, sw-03, sw-04"], Assert.Single(map.Findings, f => f.Code == CablingFindingCode.LegacySnmp).Args);
        var blind = Assert.Single(map.Findings, f => f.Code == CablingFindingCode.NoMacTable);
        Assert.Equal(["2", "sw-03, sw-04"], blind.Args);
        Assert.Contains(map.Nodes, n => n.Id == "d5");
        Assert.DoesNotContain(map.Nodes, n => n.Id == "d6");
        Assert.Equal(0, Assert.Single(map.Nodes, n => n.Id == "d5").SnmpVersion);
        Assert.Equal(CablingSeverity.Info, blind.Severity);
        Assert.Equal(3, Assert.Single(map.Nodes, n => n.Id == "d3").SnmpVersion);

        Assert.DoesNotContain(Build(devices, lldp, macs).Findings, f => f.Code == CablingFindingCode.LegacySnmp);
    }

    [Fact]
    public void Devices_without_lldp_hang_at_the_port_where_their_mac_was_learned()
    {
        var map = Build([Device(2, "sw-01", DeviceKind.Switch, "02:00:5E:00:07:02"), Device(3, "sw-02", DeviceKind.Switch, "02:00:5E:00:07:03"),
                Device(4, "prn-02", DeviceKind.Printer, "02:00:5E:00:07:04"), Device(5, "pc-device", DeviceKind.Windows, "02:00:5E:00:07:05", computer: 50)],
            macs: [Mac(2, "24", "02:00:5E:00:07:03", 10, uplink: true), Mac(2, "24", "02:00:5E:00:07:04", 10, uplink: true), Mac(3, "5", "02:00:5E:00:07:04", 1, 40),
                Mac(3, "6", "02:00:5E:00:07:05")]);

        Assert.Equal(("d2", "24", CablingLinkKind.Mac), Assert.Single(map.Edges, e => e.Target == "d3") is var s ? (s.Source, s.SourcePort, s.Kind) : default);
        Assert.Equal(("d3", "5"), Assert.Single(map.Edges, e => e.Target == "d4") is var p ? (p.Source, p.SourcePort) : default);
        Assert.Equal([40], Assert.Single(map.Nodes, n => n.Id == "d4").Vlans);
        // Ein Gerät, das ein inventarisierter Rechner ist, steht als Rechner in der Karte, nicht als Gerät.
        Assert.DoesNotContain(map.Nodes, n => n.Id == "d5");
        // Belegt sind auch Uplink-Ports ohne LLDP: sw-01 Port 24, sw-02 Ports 5 und 6.
        Assert.Equal(3, map.OccupiedPorts);
    }

    [Fact]
    public void Three_or_more_devices_of_one_kind_at_a_switch_become_one_node()
    {
        var map = Build([Device(2, "sw-01", DeviceKind.Switch), Device(3, "sw-02", DeviceKind.Switch), Device(10, "phone-10", DeviceKind.Phone, snmp: 1),
                Device(11, "phone-11", DeviceKind.Phone, "02:00:5E:00:0A:11"), Device(12, "phone-12", DeviceKind.Phone, "02:00:5E:00:0A:12"),
                Device(13, "cam-13", DeviceKind.Camera, "02:00:5E:00:0A:13"), Device(14, "cam-14", DeviceKind.Camera, "02:00:5E:00:0A:14")],
            [Lldp(2, "25", 3), Lldp(2, "10", 10, LldpCapabilities.Telephone | LldpCapabilities.Bridge, portId: "WAN")],
            [Mac(2, "11", "02:00:5E:00:0A:11", 1, 50), Mac(2, "9", "02:00:5E:00:0A:12", 1, 50), Mac(2, "13", "02:00:5E:00:0A:13"), Mac(2, "14", "02:00:5E:00:0A:14")],
            v3: true);

        var phones = Assert.Single(map.Nodes, n => n.Type == CablingNodeType.Devices);
        Assert.Equal(("g:d2:Phone", 3, "3"), (phones.Id, phones.Count, phones.Label));
        Assert.Equal([50], phones.Vlans);
        Assert.Contains("phone-11", phones.Search);
        var link = Assert.Single(map.Edges, e => e.Target == phones.Id);
        Assert.Equal(("d2", "9, 10, 11", CablingLinkKind.Mac), (link.Source, link.SourcePort, link.Kind));
        Assert.Equal(["phone-12", "phone-10", "phone-11"], map.Members[phones.Id].Select(m => m.Name));
        Assert.Equal(("sw-01", "10", "devices/10"), (map.Members[phones.Id][1].Switch, map.Members[phones.Id][1].Port, map.Members[phones.Id][1].Href));
        Assert.DoesNotContain(map.Nodes, n => n.Id is "d10" or "d11" or "d12");
        Assert.DoesNotContain(map.Edges, e => e.Target is "d10" or "d11" or "d12" || e.Source is "d10");
        // Zwei Kameras bleiben einzeln; ein Befund zu einem Telefon zeigt auf die Gruppe.
        Assert.Contains(map.Nodes, n => n.Id == "d13");
        Assert.Contains("g:d2:Phone", Assert.Single(map.Findings, f => f.Code == CablingFindingCode.LegacySnmp).Nodes);
        Assert.Equal(5, map.Endpoints);
    }

    [Fact]
    public void A_scanned_esxi_host_is_merged_into_its_host_node()
    {
        var host = new CablingHost("v7", "192.0.2.6", "Cluster A", "virtualization", [new CablingVm("vm-a", null, true)]);
        var map = Build([Device(2, "sw-01", DeviceKind.Switch), Device(6, "esx-02.example.local", DeviceKind.Hypervisor, "02:00:5E:00:08:06")],
            macs: [Mac(2, "2", "02:00:5E:00:08:06")], hosts: [host]);

        Assert.DoesNotContain(map.Nodes, n => n.Id == "d6");
        Assert.Equal(("d2", "2"), Assert.Single(map.Edges, e => e.Target == "h:v7") is var e ? (e.Source, e.SourcePort) : default);
    }

    [Fact]
    public void A_scanned_esxi_host_linked_by_lldp_is_one_host_node_with_the_switch_port()
    {
        var host = new CablingHost("v7", "esx-02.example.local", null, "virtualization", [new CablingVm("vm-a", null, true)]);
        var map = Build([Device(2, "sw-01", DeviceKind.Switch), Device(3, "sw-02", DeviceKind.Switch), Device(6, "esx-02", DeviceKind.Hypervisor, "02:00:5E:00:08:06")],
            [Lldp(2, "3", 6, LldpCapabilities.Station, portId: "vmnic0")],
            [Mac(2, "3", "02:00:5E:00:08:06"), Mac(3, "7", "02:00:5E:00:08:66")],
            [Computer(66, "vm-a", "02:00:5E:00:08:66", virtualMachine: true, host: "v7")], [host]);

        Assert.DoesNotContain(map.Nodes, n => n.Id == "d6");
        var link = Assert.Single(map.Edges, e => e.Source == "d2");
        Assert.Equal(("h:v7", "3", "vmnic0", CablingLinkKind.Lldp), (link.Target, link.SourcePort, link.TargetPort, link.Kind));
        // Am zweiten Switch ist der Host nur über die MAC seiner VM bekannt: dort keine LLDP-Linie.
        var other = Assert.Single(map.Edges, e => e.Source == "d3");
        Assert.Equal(("h:v7", "7", null, CablingLinkKind.Mac), (other.Target, other.SourcePort, other.TargetPort, other.Kind));
        Assert.Equal(1, Assert.Single(map.Nodes, n => n.Type == CablingNodeType.Host).Count);
    }

    [Fact]
    public void Hosts_without_a_port_are_left_out()
    {
        var map = Build([Device(2, "sw-01", DeviceKind.Switch)], macs: [Mac(2, "1", "02:00:5E:00:09:01")],
            hosts: [new CablingHost("v1", "esx-far", null, "virtualization", [new CablingVm("vm-far", null, true)])]);
        Assert.DoesNotContain(map.Nodes, n => n.Type == CablingNodeType.Host);
        // In den Summen zählen Host und VM trotzdem.
        Assert.Equal((1, 1, 0), (map.Hosts, map.VirtualMachines, map.VmsWithoutHost));
    }

    [Fact]
    public void A_computer_that_names_itself_over_lldp_is_that_computer_at_its_port()
    {
        // Das Notebook hängt am Dock an Port 3/26; sein letzter Scan kannte nur das WLAN. Per LLDP meldet es sich mit Namen und der MAC des Docks.
        IReadOnlyList<CablingDevice> devices = [Device(2, "sw-01", DeviceKind.Switch)];
        IReadOnlyList<DeviceNeighbor> lldp =
        [
            Lldp(2, "3/26", capabilities: LldpCapabilities.Station, name: "nb-07.corp.example", chassis: "02:00:5e:00:0b:07", portId: "02:00:5e:00:0b:07"),
            // Zwei Rechner heißen so: keiner von beiden.
            Lldp(2, "3/27", capabilities: LldpCapabilities.Station, name: "twin", chassis: "02:00:5E:00:0A:02"),
            // Ein Switch, der heißt wie ein Rechner, bleibt ein Switch.
            Lldp(2, "3/28", name: "lab"),
            // Ohne Namen, aber mit der MAC einer bekannten Karte als Port-ID.
            Lldp(2, "3/29", capabilities: LldpCapabilities.Station, chassis: "pc-11", portId: "02:00:5e:00:0d:11"),
        ];
        IReadOnlyList<DevicePortMac> macs = [Mac(2, "3/26", "02:00:5E:00:0B:07"), Mac(2, "3/27", "02:00:5E:00:0A:02")];
        IReadOnlyList<CablingComputer> computers =
        [
            Computer(7, "NB-07", "02:00:5E:00:0C:07"), Computer(8, "twin"), Computer(9, "TWIN.other.example"), Computer(10, "lab"),
            Computer(11, "PC-11", "02:00:5E:00:0D:11"),
        ];

        var map = Build(devices, lldp, macs, computers);

        var dock = Assert.Single(map.Ports, p => p.Name == "3/26");
        Assert.Equal(CablingPortCategory.Computer, dock.Category);
        Assert.Equal(("NB-07", true, "computers/7"), (dock.Neighbor!.Name, dock.Neighbor.Known, dock.Neighbor.Href));
        Assert.Equal(("NB-07", CablingOwner.Computer), (Assert.Single(dock.Macs).Name, dock.Macs[0].Kind));
        Assert.False(Assert.Single(map.Ports, p => p.Name == "3/27").Neighbor!.Known);
        Assert.False(Assert.Single(map.Ports, p => p.Name == "3/28").Neighbor!.Known);
        // Die MAC als Gegenstelle sagt nichts und fällt weg.
        // Nur per LLDP, keine seiner Adressen in der MAC-Tabelle: trotzdem ein Rechner an diesem Port, nicht ein unbekanntes Gerät.
        var lldpOnly = Assert.Single(map.Ports, p => p.Name == "3/29");
        Assert.Equal(("PC-11", true, null), lldpOnly.Neighbor is { } pc ? (pc.Name, pc.Known, pc.Port) : default);
        Assert.Equal((CablingPortCategory.Computer, "PC-11", "computers/11"), (lldpOnly.Category, lldpOnly.Title, lldpOnly.Href));
        Assert.Equal(("sw-01", "3/26"), Assert.Single(map.Locations, l => l.Name == "NB-07") is var at ? (map.Nodes.Single(n => n.DeviceId == at.Switch).Label, at.Port) : default);
    }

    [Fact]
    public async Task A_dock_seen_in_an_earlier_scan_still_places_the_notebook_until_another_computer_has_it()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Office", "10.0.0.1-100", true, null, null);
        await service.ScanAsync(range.Id);
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var notebook = (await computers.ImportAsync("nb-01"))[0];
        var other = (await computers.ImportAsync("nb-02"))[0];
        var store = new InventoryStore(db);
        InventoryData Scan(string name, params (string Adapter, string Mac)[] adapters) => new()
        {
            ComputerName = name, NetworkAdapters = [.. adapters.Select(a => new NetworkAdapterItem { Name = a.Adapter, MacAddress = a.Mac, IpAddresses = ["10.0.0.99"] })],
        };
        string? PortOf(CablingMap map, string name) =>
            map.Members.Values.SelectMany(m => m).FirstOrDefault(m => m.Name == name)?.Port;

        // Im Büro am Dock gescannt (dessen MAC lernt sw-02 an Port 3), danach zu Hause nur mit WLAN.
        await store.SaveAsync(notebook.Id, Scan("nb-01", ("Realtek USB GbE Family Controller", "D4-81-D7-00-BB-02"), ("Wi-Fi", "02:00:5E:00:0C:07")));
        await store.SaveAsync(notebook.Id, Scan("nb-01", ("Wi-Fi", "02:00:5E:00:0C:07")));
        var maps = new CablingMapService(db, new VirtualizationService(db));
        Assert.Equal("3", PortOf(await maps.BuildAsync(), "nb-01"));
        var earlier = Assert.Single(await computers.EarlierAdaptersAsync(notebook.Id));
        Assert.Equal(("D4:81:D7:00:BB:02", "Realtek USB GbE Family Controller"), (earlier.MacAddress, earlier.AdapterName));

        // Jetzt hat ein anderer Rechner das Dock: Es gehört ihm, beim ersten zählt es nicht mehr.
        await store.SaveAsync(other.Id, Scan("nb-02", ("Dock", "D4:81:D7:00:BB:02")));
        var map = await maps.BuildAsync();
        Assert.Equal(("3", null), (PortOf(map, "nb-02"), PortOf(map, "nb-01")));
        Assert.Empty(await computers.EarlierAdaptersAsync(notebook.Id));
    }

    [Fact]
    public async Task A_switch_hearing_itself_outside_its_irf_ports_is_a_hint_but_its_own_management_port_is_not()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Office", "10.0.0.1-100", true, null, null);
        await service.ScanAsync(range.Id);
        var sw = (await service.ListAsync()).Single(d => d.IpAddress == "10.0.0.2");
        await using (var context = db.CreateDbContext())
        {
            // Ein Kabel von 21 nach 22 und der eigene Verwaltungsport an 23.
            context.DeviceNeighbors.AddRange(
                new DeviceNeighbor { NetworkDeviceId = sw.Id, NeighborDeviceId = sw.Id, LocalPort = "21", PortId = "22", SystemName = sw.DisplayName },
                new DeviceNeighbor { NetworkDeviceId = sw.Id, NeighborDeviceId = sw.Id, LocalPort = "22", PortId = "21", SystemName = sw.DisplayName },
                new DeviceNeighbor { NetworkDeviceId = sw.Id, NeighborDeviceId = sw.Id, LocalPort = "23", PortId = "M-GigabitEthernet0/0/0",
                    PortDescription = "M-GigabitEthernet0/0/0 Interface", SystemName = sw.DisplayName });
            await context.SaveChangesAsync();
        }

        var map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();

        var loop = Assert.Single(map.Findings, f => f.Code == CablingFindingCode.SelfLoop);
        Assert.Equal(CablingSeverity.Hint, loop.Severity);
        Assert.Equal([sw.DisplayName, "21, 22"], loop.Args);
        Assert.DoesNotContain(map.Findings, f => f.Code == CablingFindingCode.UnknownNeighbor && f.Args[0] == sw.DisplayName);
        // An den Ports steht der Switch selbst, und seinen Platz sucht die Pfadsuche nicht an seinen eigenen Ports.
        var self = Assert.Single(map.Ports, p => p.Switch == sw.Id && p.Name == "21").Neighbor;
        Assert.Equal((sw.DisplayName, true), (self?.Name, self?.Known ?? false));
        Assert.NotEqual(sw.Id, (await service.LocateDeviceAsync(sw.Id))?.SwitchId);
    }

    [Fact]
    public async Task A_switch_hearing_itself_under_its_second_address_is_one_hint_at_the_switch_in_the_map()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Office", "10.0.0.1-100", true, null, null);
        await service.ScanAsync(range.Id);
        var sw = (await service.ListAsync()).Single(d => d.IpAddress == "10.0.0.2");
        int second;
        await using (var context = db.CreateDbContext())
        {
            // Derselbe Switch unter einer zweiten Adresse (er meldet sie als seine Schnittstelle); beide melden das Kabel von 21 nach 22.
            var device = await context.NetworkDevices.FindAsync(sw.Id) ?? throw new InvalidOperationException();
            device.InterfaceAddresses = "10.0.0.2/24,192.0.2.12/24";
            var other = new NetworkDevice { IpAddress = "192.0.2.12", Name = "sw-second", KindOverride = DeviceKind.Switch,
                FirstSeenUtc = DateTime.UtcNow, LastSeenUtc = DateTime.UtcNow };
            context.NetworkDevices.Add(other);
            await context.SaveChangesAsync();
            second = other.Id;
            context.DeviceNeighbors.AddRange(
                new DeviceNeighbor { NetworkDeviceId = second, NeighborDeviceId = second, LocalPort = "21", PortId = "22", SystemName = sw.DisplayName },
                new DeviceNeighbor { NetworkDeviceId = second, NeighborDeviceId = sw.Id, LocalPort = "22", PortId = "21", SystemName = sw.DisplayName },
                new DeviceNeighbor { NetworkDeviceId = sw.Id, NeighborDeviceId = second, LocalPort = "21", PortId = "22", SystemName = sw.DisplayName });
            await context.SaveChangesAsync();
        }

        var map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();

        Assert.Equal(sw.Id, map.Shown(second));
        var loop = Assert.Single(map.Findings, f => f.Code == CablingFindingCode.SelfLoop);
        Assert.Equal([CablingMapBuilder.DeviceNode(sw.Id)], loop.Nodes);
        Assert.Contains(map.Nodes, n => n.Id == CablingMapBuilder.DeviceNode(sw.Id));
        Assert.Equal([sw.DisplayName, "21, 22"], loop.Args);
    }

    [Fact]
    public async Task The_service_builds_the_cabling_of_the_simulated_network()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Office", "10.0.0.1-100", true, null, null);
        await service.ScanAsync(range.Id);
        var devices = (await service.ListAsync()).ToDictionary(d => d.IpAddress);
        var computer = (await new ComputerService(db, new SimulatedHostProbe()).ImportAsync("pc-01"))[0];
        await using (var context = db.CreateDbContext())
        {
            context.NetworkAdapters.Add(new ComputerNetworkAdapter { ComputerId = computer.Id, Name = "LAN", MacAddress = "D4-81-D7-00-BB-02" });
            // Ein Switch ohne SNMP, den kein anderer per LLDP meldet: nicht in der Karte, aber mit seinem Hinweis.
            context.NetworkDevices.Add(new NetworkDevice { IpAddress = "192.0.2.99", Name = "sw-dark", KindOverride = DeviceKind.Switch,
                FirstSeenUtc = DateTime.UtcNow, LastSeenUtc = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        var map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();
        Assert.Equal(CablingSwitchIssue.NoSnmp, Assert.Single(map.SwitchNotes, n => n.Name == "sw-dark").Issue);
        string Node(string ip) => CablingMapBuilder.DeviceNode(devices[ip].Id);
        var switches = Assert.Single(map.Edges, e => new[] { e.Source, e.Target }.Order().SequenceEqual(new[] { Node("10.0.0.2"), Node("10.0.0.3") }.Order()));
        Assert.Equal((CablingLinkKind.Lldp, "25", "25"), (switches.Kind, switches.SourcePort, switches.TargetPort));
        Assert.Contains(map.Edges, e => e.Source == Node("10.0.0.2") && e.Target == Node("10.0.0.1") && e.SourcePort == "28");
        // Die drei Drucker an sw-02 stehen als ein Knoten in der Karte.
        var printers = Assert.Single(map.Nodes, n => n.Type == CablingNodeType.Devices);
        Assert.Equal((nameof(DeviceKind.Printer), 3), (printers.Icon, printers.Count));
        Assert.Equal((Node("10.0.0.3"), "5, 6, 9"), Assert.Single(map.Edges, e => e.Target == printers.Id) is var p ? (p.Source, p.SourcePort) : default);
        Assert.Equal($"devices/{devices["10.0.0.10"].Id}", map.Members[printers.Id][0].Href);
        var group = Assert.Single(map.Nodes, n => n.Type == CablingNodeType.Computers);
        Assert.Equal($"pc:{devices["10.0.0.3"].Id}", group.Id);
        Assert.Equal(("pc-01", "3"), (Assert.Single(map.Members[group.Id]).Name, map.Members[group.Id][0].Port));

        // Rechner, die der Benutzer nicht sehen darf, fehlen.
        var limited = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync(new HashSet<int>());
        Assert.DoesNotContain(limited.Nodes, n => n.Type == CablingNodeType.Computers);

        // Das MCP-Werkzeug liefert dieselbe Verkabelung als Text, auf Wunsch für einen Knoten und seine Verbindungen.
        var tools = new Inventory.Server.Mcp.NetworkTools(service, null!, null!, null!, null!, new CablingMapService(db, new VirtualizationService(db)));
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        System.Text.Json.Nodes.JsonNode Call(object result) => System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(result, json))!;
        var all = Call(await tools.GetNetworkTopology());
        Assert.Equal(map.Switches, all["summary"]!["switches"]!.GetValue<int>());
        Assert.Equal(map.Edges.Count, all["links"]!["total"]!.GetValue<int>());
        Assert.Null(all["members"]);

        var one = Call(await tools.GetNetworkTopology("sw-02", members: true));
        var links = one["links"]!["items"]!.AsArray();
        Assert.All(links, l => Assert.True(l!["fromId"]!.GetValue<string>() == Node("10.0.0.3") || l["toId"]!.GetValue<string>() == Node("10.0.0.3")));
        Assert.Contains(links, l => l!["to"]!.GetValue<string>() == "1 computers at sw-02" && l["fromPort"]!.GetValue<string>() == "3");
        Assert.Equal("pc-01", one["members"]![group.Id]!["items"]![0]!["name"]!.GetValue<string>());
        // Gruppen lassen sich unter dem Namen eingrenzen, den die Antwort nennt.
        var computers = Call(await tools.GetNetworkTopology("1 computers at sw-02"));
        Assert.Equal(group.Id, Assert.Single(computers["links"]!["items"]!.AsArray())!["toId"]!.GetValue<string>());
        await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => tools.GetNetworkTopology("no-such-switch"));

        // Die Ports von sw-02 mit der Portliste aus dem Scan (auch die freien) und der Pfad von pc-01 bis zur Firewall.
        var ports = map.Ports.Where(p => p.Switch == devices["10.0.0.3"].Id).ToList();
        Assert.Equal(28, ports.Count(p => p.Listed));
        Assert.Equal((CablingPortCategory.Computer, "pc-01", true), ports.Single(p => p.Name == "3") is var three ? (three.Category, three.Title, three.Up) : default);
        Assert.Equal((CablingPortCategory.Free, false), ports.Single(p => p.Name == "20") is var free ? (free.Category, free.Up) : default);
        Assert.Equal((CablingPortCategory.Uplink, "Uplink"), ports.Single(p => p.Name == "25") is var up ? (up.Category, up.Alias) : default);
        var trace = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "pc-01")));
        Assert.Equal(["pc-01", "sw-02", "sw-01", devices["10.0.0.1"].DisplayName], trace.Hops.Select(h => h.Name));

        var path = Call(await tools.FindNetworkPath("pc-01"));
        Assert.True(path["found"]!.GetValue<bool>());
        Assert.Equal("pc-01 is connected to sw-02, port 3, VLAN 1.", path["answer"]!.GetValue<string>());
        Assert.Equal("3", path["path"]![0]!["up"]!["nextPort"]!.GetValue<string>());
        await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => tools.FindNetworkPath("no-such-thing"));
        var swPorts = Call(await tools.GetSwitchPorts("sw-02", port: "3"));
        Assert.Null(swPorts["stack"]);
        var port = swPorts["ports"]!["items"]![0]!;
        Assert.Equal(("pc-01", "computer"), (port["connected"]!.GetValue<string>(), port["category"]!.GetValue<string>()));
        Assert.Equal("pc-01", port["macs"]![0]!["owner"]!.GetValue<string>());
        Assert.Equal(28, Call(await tools.GetSwitchPorts("10.0.0.3"))["ports"]!["total"]!.GetValue<int>());
        var dark = Call(await tools.GetSwitchPorts("192.0.2.99"));
        Assert.Equal(("sw-dark", "noSnmp"), (dark["switch"]!["name"]!.GetValue<string>(), dark["notice"]!["issue"]!.GetValue<string>()));
    }
}
