using Inventory.Core.Abstractions;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;

namespace Inventory.Tests;

/// <summary>Dasselbe Gerät unter mehreren Adressen: in der Subnetz-Karte, der Verkabelung mit Ports und Pfad und auf der Geräteseite eins.</summary>
public class DeviceGroupTests
{
    private static NetworkDevice Device(int id, string ip, DeviceKind kind = DeviceKind.Unknown, string? interfaces = null, string? mac = null,
        string? serial = null, string? snmpName = null) =>
        new()
        {
            Id = id, IpAddress = ip, DetectedKind = kind, InterfaceAddresses = interfaces, MacAddress = mac, SerialNumber = serial,
            DiscoveredName = snmpName, SnmpResponded = snmpName is not null,
        };

    private static CablingDevice Cabling(NetworkDevice d) =>
        new(d.Id, d.DisplayName, d.Kind, d.IpAddress, d.MacAddress, null, true, d.SnmpResponded, d.SnmpResponded ? 1 : null, null, null);

    [Fact]
    public void Devices_are_one_by_the_interface_table_mac_serial_or_snmp_name()
    {
        var groups = DeviceGroups.Build(
        [
            // Die Firewall antwortet unter 10.0.1.1 per SNMP und meldet ihre VLAN-Schnittstellen; unter 10.0.2.1 antwortet sie nur auf Ping.
            Device(1, "10.0.2.1"),
            Device(2, "10.0.1.1", DeviceKind.Firewall, "10.0.1.1/24,10.0.2.1/24,10.0.3.1/24", snmpName: "fw-01"),
            // Drei VRRP-Adressen mit derselben virtuellen MAC.
            Device(3, "10.20.0.1", DeviceKind.Router, mac: "00:00:5E:00:01:F0"),
            Device(4, "10.20.7.1", DeviceKind.Router, mac: "00:00:5E:00:01:F0"),
            Device(5, "10.20.3.254", DeviceKind.Router, mac: "00:00:5E:00:01:F0"),
            // Ein Router unter zwei Adressen mit derselben Seriennummer.
            Device(6, "10.30.0.1", DeviceKind.Router, serial: "SN-0001"),
            Device(7, "10.30.1.1", DeviceKind.Router, serial: "sn-0001"),
            // Zwei Switches mit dem Werksnamen sind nicht eins: SNMP-Name, MAC und Seriennummer zählen nur bei Routern.
            Device(8, "10.40.0.11", DeviceKind.Switch, snmpName: "Aruba-2930M"),
            Device(9, "10.40.0.12", DeviceKind.Switch, snmpName: "Aruba-2930M"),
        ]);

        Assert.Equal(3, groups.Count);
        var firewall = groups.Single(g => g.Members.Contains(1));
        // Das Gerät mit den Schnittstellen steht für alle; die Adressen sind die der Geräte und Schnittstellen.
        Assert.Equal(2, firewall.Primary);
        Assert.Equal([2, 1], firewall.Members);
        Assert.Equal(["10.0.1.1", "10.0.2.1", "10.0.3.1"], firewall.Addresses);
        Assert.Equal([SameDeviceReason.Interfaces], firewall.Reasons);
        Assert.False(firewall.Manual);

        var vrrp = groups.Single(g => g.Members.Contains(3));
        Assert.Equal((3, 3, SameDeviceReason.MacAddress), (vrrp.Primary, vrrp.Members.Count, vrrp.Reasons.Single()));
        Assert.Equal(["10.20.0.1", "10.20.3.254", "10.20.7.1"], vrrp.Addresses);
        Assert.Equal(SameDeviceReason.SerialNumber, groups.Single(g => g.Members.Contains(6)).Reasons.Single());
        Assert.DoesNotContain(groups, g => g.Members.Contains(8));
    }

    // Zwei Sophos-Firewalls an einem Standort: ab Werk beide "Sophos XGS SNMP", beide mit den Standardadressen der SSL-VPN- und
    // internen Schnittstellen (10.81.0.1, 10.255.0.1). Seriennummer und Engine-ID unterscheiden sie.
    private static NetworkDevice Sophos(int id, string ip, string interfaces, string serial, string engine, string mac)
    {
        var device = Device(id, ip, DeviceKind.Firewall, interfaces, mac, serial, "Sophos XGS SNMP");
        device.SnmpEngineId = engine;
        return device;
    }

    private static NetworkDevice[] TwoSophos() =>
    [
        Sophos(1, "10.0.1.1", "10.0.1.1/24,10.0.2.254/24,10.0.5.1/24,10.81.0.1/16,10.255.0.1/24", "X1000TEST0001", "80001F8880AA01", "C8:4F:86:00:00:01"),
        Sophos(2, "10.0.1.254", "10.0.1.254/24,10.0.3.1/24,10.81.0.1/16,10.255.0.1/24", "X0870TEST0002", "80001F8880BB02", "C8:4F:86:00:00:02"),
        // Weitere Adressen der beiden, nur per Ping gefunden.
        Device(3, "10.0.3.1", mac: "C8:4F:86:00:00:02"),
        Device(4, "10.0.2.254", mac: "C8:4F:86:00:00:01"),
        // Unter der VPN-Adresse antwortet eines der beiden: welches, sagt nichts.
        Device(5, "10.81.0.1"),
        // Eine Adresse der ersten, für die die ARP-Tabelle die MAC der zweiten meldet (eine Adresse doppelt in der Tabelle).
        Device(6, "10.0.5.1", DeviceKind.Router, mac: "C8:4F:86:00:00:02"),
    ];

    [Fact]
    public void Two_firewalls_with_the_factory_name_and_the_same_vpn_addresses_stay_two()
    {
        var devices = TwoSophos();
        var groups = DeviceGroups.Build(devices);

        Assert.Equal(2, groups.Count);
        Assert.Equal([1, 4, 6], groups.Single(g => g.Members.Contains(1)).Members.Order());
        Assert.Equal([2, 3], groups.Single(g => g.Members.Contains(2)).Members.Order());
        Assert.DoesNotContain(groups, g => g.Members.Contains(5));
        // Beide haben die Adressen wirklich; sie verbinden nur nichts.
        Assert.All(groups, g => Assert.Contains("10.81.0.1", g.Addresses));
        Assert.Equal(["10.255.0.1", "10.81.0.1"], DeviceGroups.SharedInterfaces(devices).Order());
        Assert.Null(DeviceGroups.SameBox(devices[0], devices[1]));

        var map = NetworkMapBuilder.Build([], devices, []);
        Assert.Equal(["d1", "d2"], map.Nodes.Where(n => n.Type == MapNodeType.Router).Select(n => n.Id).Order());
        Assert.DoesNotContain(map.Nodes, n => n.Type == MapNodeType.Gateway);
        Assert.DoesNotContain(map.Nodes, n => n.Type == MapNodeType.Router && n.Detail!.Contains("10.81.0.1"));
        // Das Gerät unter der VPN-Adresse steht für sich, als Gerät in seinem Netz.
        Assert.Equal(MapNodeType.Device, map.Nodes.Single(n => n.Id == "d5").Type);
    }

    [Fact]
    public void Only_the_hand_merges_devices_with_different_serial_numbers()
    {
        // Ein Cluster aus zwei Geräten soll ein Knoten sein: Das geht nur von Hand, dann aber gegen die Belege.
        var two = TwoSophos()[..2];
        var group = Assert.Single(DeviceGroups.Build(two, [["10.0.1.1", "10.0.1.254"]]));
        Assert.Equal([1, 2], group.Members.Order());
        Assert.Equal([SameDeviceReason.Manual], group.Reasons);
        var map = NetworkMapBuilder.Build([], two, [], gatewayGroups: [["10.0.1.1", "10.0.1.254"]]);
        Assert.Single(map.Nodes, n => n.Type == MapNodeType.Router);

        // Dieselbe Seriennummer wiegt schwerer als eine Engine-ID, die sich seit dem letzten Scan geändert hat.
        var before = new NetworkDevice { Id = 7, IpAddress = "10.0.7.1", DetectedKind = DeviceKind.Router, SerialNumber = "SN-0007", SnmpEngineId = "8000000701" };
        var after = new NetworkDevice { Id = 8, IpAddress = "10.0.8.1", DetectedKind = DeviceKind.Router, SerialNumber = "sn-0007 ", SnmpEngineId = "8000000702" };
        Assert.Equal(SameDeviceReason.SerialNumber, DeviceGroups.SameBox(before, after));
        // Eine dritte Adresse ohne Seriennummer mit der neuen Engine-ID ist dasselbe Gerät, obwohl sie sich von der alten
        // unterscheidet: Die Gruppe kennt beide Engine-IDs.
        var third = new NetworkDevice { Id = 9, IpAddress = "10.0.9.1", DetectedKind = DeviceKind.Router, SnmpEngineId = "8000000702" };
        Assert.True(DeviceGroups.Different(before, third));
        Assert.Equal([7, 8, 9], Assert.Single(DeviceGroups.Build([before, after, third])).Members.Order());

        // Ohne Seriennummer unterscheidet die Engine-ID.
        before.SerialNumber = null;
        Assert.True(DeviceGroups.Different(before, after));

        // Die Engine-ID eines Geräts ohne Seriennummer bleibt der Gruppe erhalten, in die es über die MAC kommt: Ein Gerät mit
        // einer anderen Engine-ID und derselben MAC gehört nicht dazu.
        var mac = "02:00:00:00:00:0A";
        var serialOnly = new NetworkDevice { Id = 10, IpAddress = "10.0.10.1", DetectedKind = DeviceKind.Router, MacAddress = mac, SerialNumber = "SN-0010" };
        var engineOnly = new NetworkDevice { Id = 11, IpAddress = "10.0.10.2", DetectedKind = DeviceKind.Router, MacAddress = mac, SnmpEngineId = "8000000A01" };
        var other = new NetworkDevice { Id = 12, IpAddress = "10.0.10.3", DetectedKind = DeviceKind.Router, MacAddress = mac, SnmpEngineId = "8000000A02" };
        Assert.Equal([10, 11], Assert.Single(DeviceGroups.Build([serialOnly, engineOnly, other])).Members.Order());
    }

    [Fact]
    public void Addresses_merged_by_hand_join_devices_of_any_kind()
    {
        // Die Firewall beantwortet kein SNMP und zeigt in jedem Netz eine andere MAC: nur von Hand zu erkennen.
        var devices = new[] { Device(1, "10.0.1.1", mac: "02:00:5E:00:00:01"), Device(2, "10.0.2.1", mac: "02:00:5E:00:00:02"), Device(3, "10.0.9.9") };
        Assert.Empty(DeviceGroups.Build(devices));

        var group = Assert.Single(DeviceGroups.Build(devices, [["10.0.1.1", "10.0.2.1", "10.0.5.1"]]));
        Assert.Equal([1, 2], group.Members);
        Assert.Equal(SameDeviceReason.Manual, group.Reasons.Single());
        // Auch die Adresse ohne gescanntes Gerät gehört dazu: Unter ihr findet die Pfadsuche die Firewall.
        Assert.Equal(["10.0.1.1", "10.0.2.1", "10.0.5.1"], group.Addresses);
        Assert.True(group.Manual);
    }

    [Fact]
    public void A_scanned_gateway_merged_with_one_only_the_computers_report_keeps_that_address()
    {
        var devices = new[] { Device(1, "10.0.1.1", DeviceKind.Firewall), Device(2, "10.0.9.9") };
        var group = Assert.Single(DeviceGroups.Build(devices, [["10.0.1.1", "10.0.2.1"]]));
        Assert.Equal([1], group.Members);
        Assert.Equal(["10.0.1.1", "10.0.2.1"], group.Addresses);
        Assert.Equal(SameDeviceReason.Manual, group.Reasons.Single());

        // In der Verkabelung kein Zusammenlegen, aber die zweite Adresse am Knoten und in der Suche.
        var sw = Device(10, "10.0.1.2", DeviceKind.Switch, snmpName: "sw-core");
        var map = CablingMapBuilder.Build([Cabling(devices[0]), Cabling(sw)],
            [new() { NetworkDeviceId = 10, LocalPort = "24", NeighborDeviceId = 1, Capabilities = LldpCapabilities.Router }], [], [], [], false, sameDevice: [group]);
        Assert.Equal(["10.0.2.1"], Assert.Single(map.Nodes, n => n.Id == "d1").Aliases);
        Assert.Empty(map.SameAs);
        Assert.Equal("d1", Assert.Single(CablingPaths.Find(map, "10.0.2.1")).Key);
    }

    [Fact]
    public void Devices_and_addresses_of_hidden_computers_stay_out_of_the_group()
    {
        // Ein Gerät gehört zu einem Rechner, den der Benutzer nicht sehen darf: Die Gruppe hängt trotzdem zusammen, nennt es aber nicht.
        var devices = new[]
        {
            Device(1, "10.0.1.1", DeviceKind.Firewall, "10.0.1.1/24,10.0.2.1/24,10.0.7.1/24", snmpName: "fw-01"),
            Device(2, "10.0.2.1"),
            Device(3, "10.0.7.1"),
        };
        var group = Assert.Single(DeviceGroups.Build(devices, [["10.0.2.1", "10.0.5.1"]]));
        var byId = devices.ToDictionary(d => d.Id);
        Assert.Same(group, DeviceGroups.Restrict(group, byId, _ => true));
        Assert.Null(DeviceGroups.Restrict(group, byId, _ => false));

        // Ohne das Gerät 10.0.2.1: Die Adresse bleibt, der sichtbare Router meldet sie selbst.
        var seen = DeviceGroups.Restrict(group, byId, id => id != 2)!;
        Assert.Equal([1, 3], seen.Members);
        Assert.Equal(["10.0.1.1", "10.0.2.1", "10.0.5.1", "10.0.7.1"], seen.Addresses);
        // Ohne den Router: Seine eigene Adresse fehlt, es bleiben die der sichtbaren Geräte und die von Hand.
        var withoutRouter = DeviceGroups.Restrict(group, byId, id => id != 1)!;
        Assert.Equal(2, withoutRouter.Primary);
        Assert.Equal([2, 3], withoutRouter.Members);
        Assert.Equal(["10.0.2.1", "10.0.5.1", "10.0.7.1"], withoutRouter.Addresses);
    }

    [Fact]
    public void The_cabling_shows_one_firewall_under_all_its_addresses()
    {
        var devices = new[]
        {
            Device(1, "10.0.1.1", DeviceKind.Firewall, mac: "02:00:5E:00:00:01"),
            Device(2, "10.0.2.1", DeviceKind.Firewall, mac: "02:00:5E:00:00:02"),
            Device(3, "10.0.3.1", DeviceKind.Firewall, mac: "02:00:5E:00:00:03"),
            Device(10, "10.0.1.2", DeviceKind.Switch, snmpName: "sw-core"),
        };
        var groups = DeviceGroups.Build(devices, [["10.0.1.1", "10.0.2.1", "10.0.3.1"]]);
        // Der Switch meldet die Firewall per LLDP unter ihrer zweiten Adresse und hat die MAC der dritten an Port 24 gelernt.
        var neighbors = new List<DeviceNeighbor>
        {
            new() { NetworkDeviceId = 10, LocalPort = "24", NeighborDeviceId = 2, Capabilities = LldpCapabilities.Router, PortDescription = "port1" },
        };
        var macs = new List<DevicePortMac> { new() { NetworkDeviceId = 10, Port = "24", MacAddress = "02:00:5E:00:00:03", PortMacCount = 1 } };
        var map = CablingMapBuilder.Build([.. devices.Select(Cabling)], neighbors, macs, [], [], false, sameDevice: groups);

        var firewall = Assert.Single(map.Nodes, n => n.Icon == nameof(DeviceKind.Firewall));
        Assert.Equal(("d1", "10.0.1.1"), (firewall.Id, firewall.Address));
        Assert.Equal(["10.0.2.1", "10.0.3.1"], firewall.Aliases);
        Assert.Equal(("d10", "24", "port1"), Assert.Single(map.Edges, e => e.Target == "d1") is var edge ? (edge.Source, edge.SourcePort, edge.TargetPort) : default);
        Assert.Equal(new Dictionary<int, int> { [2] = 1, [3] = 1 }, map.SameAs);
        Assert.Equal((1, 10), (map.Shown(3), map.Shown(10)));
        // Die Pfadsuche findet die Firewall unter jeder ihrer Adressen und MACs.
        Assert.Equal("d1", Assert.Single(CablingPaths.Find(map, "10.0.3.1")).Key);
        Assert.Equal("d1", Assert.Single(CablingPaths.Find(map, "02:00:5E:00:00:03")).Key);
        // Ohne Gruppen zwei Firewalls am selben Switch (die erste Adresse hängt an nichts und fehlt ganz).
        Assert.Equal(2, CablingMapBuilder.Build([.. devices.Select(Cabling)], neighbors, macs, [], [], false).Nodes.Count(n => n.Icon == nameof(DeviceKind.Firewall)));
    }

    [Fact]
    public void A_switch_under_two_addresses_reports_its_tables_once()
    {
        // Ein Switch, der in zwei VLANs Adressen hat und unter beiden gescannt wurde: beide liefern dieselbe MAC-Tabelle und dieselben Ports.
        var devices = new[]
        {
            Device(1, "10.0.0.2", DeviceKind.Switch, "10.0.0.2/24,10.0.9.2/24", snmpName: "sw-core"),
            Device(2, "10.0.9.2", DeviceKind.Switch, "10.0.0.2/24,10.0.9.2/24", snmpName: "sw-core"),
        };
        var macs = new List<DevicePortMac>
        {
            new() { NetworkDeviceId = 1, Port = "5", MacAddress = "02:00:5E:00:01:05", PortMacCount = 1 },
            new() { NetworkDeviceId = 2, Port = "5", MacAddress = "02:00:5E:00:01:05", PortMacCount = 1 },
        };
        var ports = new List<DevicePort> { new() { NetworkDeviceId = 1, Name = "5" }, new() { NetworkDeviceId = 2, Name = "5" } };
        var map = CablingMapBuilder.Build([.. devices.Select(Cabling)], [], macs, [], [], false, ports, sameDevice: DeviceGroups.Build(devices));

        Assert.Equal("d1", Assert.Single(map.Nodes, n => n.Icon == nameof(DeviceKind.Switch)).Id);
        var port = Assert.Single(map.Ports);
        Assert.Equal((1, "5"), (port.Switch, port.Name));
        Assert.Single(port.Macs);
        // Die Eingaben bleiben unverändert: die Karte arbeitet mit Kopien.
        Assert.Equal(2, macs[1].NetworkDeviceId);
    }

    [Fact]
    public void A_device_at_an_interface_of_a_router_is_part_of_its_node_in_the_subnets()
    {
        var router = Device(1, "10.0.1.1", DeviceKind.Firewall, "10.0.1.1/24,10.0.2.1/24", snmpName: "fw-01");
        var pinged = Device(2, "10.0.2.1");
        var map = NetworkMapBuilder.Build([], [router, pinged], []);

        var node = Assert.Single(map.Nodes, n => n.Type == MapNodeType.Router);
        Assert.Equal(("d1", "10.0.1.1, 10.0.2.1"), (node.Id, node.Detail));
        Assert.DoesNotContain(map.Nodes, n => n.Id == "d2");
    }

    [Fact]
    public async Task The_device_page_knows_the_merged_addresses()
    {
        using var db = new TestDb();
        await using (var context = db.CreateDbContext())
        {
            context.NetworkDevices.AddRange(
                new NetworkDevice { IpAddress = "10.0.1.1", DetectedKind = DeviceKind.Firewall, Name = "fw-01" },
                new NetworkDevice { IpAddress = "10.0.2.1", DetectedKind = DeviceKind.Firewall },
                new NetworkDevice { IpAddress = "10.0.4.1", DetectedKind = DeviceKind.Router, InterfaceAddresses = "10.0.4.1/24,10.0.5.1/24" },
                new NetworkDevice { IpAddress = "10.0.9.9", DetectedKind = DeviceKind.Printer });
            await context.SaveChangesAsync();
        }
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var ids = (await service.ListAsync()).ToDictionary(d => d.IpAddress, d => d.Id);
        Assert.Null(await service.SameDeviceAsync(ids["10.0.2.1"]));

        await new NetworkMapService(db).MergeGatewaysAsync(["10.0.1.1", "10.0.2.1"]);
        var same = await service.SameDeviceAsync(ids["10.0.2.1"]);
        Assert.NotNull(same);
        Assert.Equal(ids["10.0.1.1"], same.Group.Primary);
        Assert.Equal(["fw-01", "10.0.2.1"], same.Members.Select(m => m.Name));
        Assert.True(same.Group.Manual);
        // Ein Router allein mit weiteren Schnittstellen: seine Adressen, aber nichts zu trennen.
        var router = await service.SameDeviceAsync(ids["10.0.4.1"]);
        Assert.Equal(["10.0.4.1", "10.0.5.1"], router!.Group.Addresses);
        Assert.False(router.Group.Manual);
        Assert.Null(await service.SameDeviceAsync(ids["10.0.9.9"]));
    }

    [Fact]
    public async Task The_device_page_groups_by_the_snmp_engine_id()
    {
        using var db = new TestDb();
        await using (var context = db.CreateDbContext())
        {
            context.NetworkDevices.AddRange(
                new NetworkDevice { IpAddress = "10.0.1.1", DetectedKind = DeviceKind.Firewall, SnmpEngineId = "80000C190438" },
                new NetworkDevice { IpAddress = "10.0.2.1", DetectedKind = DeviceKind.Firewall, SnmpEngineId = "80000C190438" });
            await context.SaveChangesAsync();
        }
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var ids = (await service.ListAsync()).ToDictionary(d => d.IpAddress, d => d.Id);
        var same = await service.SameDeviceAsync(ids["10.0.2.1"]);
        Assert.Equal(["10.0.1.1", "10.0.2.1"], same!.Group.Addresses);
        Assert.Equal([SameDeviceReason.SnmpEngineId], same.Group.Reasons);
    }

    /// <summary>Antwortet mit der Beobachtung, die der Test gerade vorgibt.</summary>
    private sealed class ScriptedProbe : IDeviceProbe
    {
        public Func<string, DeviceObservation> Next { get; set; } = ip => new DeviceObservation { IpAddress = ip };

        public Task<DeviceObservation> ProbeAsync(System.Net.IPAddress address, SnmpCredentials snmp, CancellationToken ct = default) =>
            Task.FromResult(Next(address.ToString()));

        public Task<TraceResult> TraceAsync(System.Net.IPAddress target, CancellationToken ct = default) => Task.FromResult(new TraceResult([], false));

        public IReadOnlyDictionary<string, string> LocalNeighbors() => new Dictionary<string, string>();
    }

    [Fact]
    public async Task The_engine_id_is_replaced_when_snmp_answers_and_kept_when_it_does_not()
    {
        using var db = new TestDb();
        var probe = new ScriptedProbe();
        var service = new DeviceService(db, probe, new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Firewall", "192.0.2.1", true, null, null);
        async Task<string?> ScanAsync(Func<string, DeviceObservation> next)
        {
            probe.Next = next;
            await service.ScanAsync(range.Id);
            return (await service.ListAsync()).Single().SnmpEngineId;
        }

        Assert.Equal("80000C190441", await ScanAsync(ip => new() { IpAddress = ip, PingReply = true, Snmp = new() { SysName = "fw", EngineId = "80000C190441" } }));
        // SNMP antwortet diesmal nicht: die Engine-ID vom letzten Mal bleibt.
        Assert.Equal("80000C190441", await ScanAsync(ip => new() { IpAddress = ip, PingReply = true }));
        // SNMP antwortet ohne brauchbare Engine-ID (anderes Gerät, ungültige ID): die alte gilt nicht mehr.
        Assert.Null(await ScanAsync(ip => new() { IpAddress = ip, PingReply = true, Snmp = new() { SysName = "fw-neu" } }));
    }

    [Fact]
    public async Task A_new_certificate_brings_its_own_names()
    {
        using var db = new TestDb();
        var probe = new ScriptedProbe();
        var service = new DeviceService(db, probe, new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Firewall", "192.0.2.1", true, null, null);
        async Task<(string?, string?)> ScanAsync(Func<string, DeviceObservation> next)
        {
            probe.Next = next;
            await service.ScanAsync(range.Id);
            var device = (await service.ListAsync()).Single();
            return (device.TlsFingerprint, device.TlsNames);
        }

        Assert.Equal(("AA11", "*.example.com"), await ScanAsync(ip => new() { IpAddress = ip, PingReply = true, TlsSubject = "CN=fw", TlsFingerprint = "AA11", TlsNames = "*.example.com" }));
        // Kein Zertifikat gelesen (Port gerade nicht erreichbar): beides bleibt.
        Assert.Equal(("AA11", "*.example.com"), await ScanAsync(ip => new() { IpAddress = ip, PingReply = true }));
        // Ein neues Zertifikat ohne SAN: auch die alten Namen sind weg.
        Assert.Equal(("BB22", null), await ScanAsync(ip => new() { IpAddress = ip, PingReply = true, TlsSubject = "CN=fw", TlsFingerprint = "BB22" }));
    }

    [Fact]
    public void The_same_snmp_engine_id_makes_routers_one_but_not_switches()
    {
        var groups = DeviceGroups.Build(
        [
            new NetworkDevice { Id = 1, IpAddress = "10.0.1.1", DetectedKind = DeviceKind.Firewall, SnmpEngineId = "80000C190438" },
            new NetworkDevice { Id = 2, IpAddress = "10.0.2.1", DetectedKind = DeviceKind.Firewall, SnmpEngineId = "80000c190438" },
            // Geklonte Switches teilen gelegentlich die Engine-ID: Wie MAC und Name zählt sie nur bei Routern.
            new NetworkDevice { Id = 3, IpAddress = "10.0.3.11", DetectedKind = DeviceKind.Switch, SnmpEngineId = "8000000903" },
            new NetworkDevice { Id = 4, IpAddress = "10.0.3.12", DetectedKind = DeviceKind.Switch, SnmpEngineId = "8000000903" },
        ]);
        var group = Assert.Single(groups);
        Assert.Equal([1, 2], group.Members.Order());
        Assert.Equal([SameDeviceReason.SnmpEngineId], group.Reasons);
    }

    private static NetworkDevice Web(int id, string ip, string? fingerprint, DeviceKind kind = DeviceKind.Router, string? mac = null,
        string subject = "CN=*.example.com", string? names = null) =>
        new() { Id = id, IpAddress = ip, DetectedKind = kind, MacAddress = mac, TlsFingerprint = fingerprint, TlsSubject = subject, TlsNames = names };

    [Fact]
    public void Routers_with_the_same_certificate_are_suggested_not_merged()
    {
        List<NetworkDevice> devices =
        [
            // Eine Firewall in drei Netzen, ohne SNMP; zwei Adressen sind schon über die VRRP-MAC eins.
            Web(1, "10.0.7.1", "AA11", mac: "00:00:5E:00:01:F0"),
            Web(2, "10.0.0.1", "AA11", mac: "00:00:5E:00:01:F0"),
            Web(3, "10.0.3.254", "aa11", kind: DeviceKind.Firewall),
            // Dasselbe Wildcard-Zertifikat auf einem Server und einem Drucker: kein Router, kein Vorschlag.
            Web(4, "10.0.3.20", "AA11", kind: DeviceKind.Linux),
            Web(5, "10.0.3.30", "AA11", kind: DeviceKind.Printer),
            // Ein Router mit eigenem Zertifikat.
            Web(6, "10.0.9.1", "BB22", subject: "CN=router"),
        ];
        var groups = DeviceGroups.Build(devices);
        Assert.Equal([1, 2], groups.Single().Members.Order());

        var suggestion = Assert.Single(DeviceGroups.Suggest(devices, groups));
        // Die zusammengeführte Gruppe zählt als ein Gerät, vertreten durch ihr Hauptgerät.
        Assert.Equal(2, suggestion.Devices.Count);
        Assert.Contains(3, suggestion.Devices);
        Assert.Equal(["10.0.0.1", "10.0.3.254", "10.0.7.1"], suggestion.Addresses);
        Assert.Equal("CN=*.example.com", suggestion.Subject);
        Assert.True(suggestion.Wildcard);

        // Abgelehnt: kommt nicht wieder; ein anderes Zertifikat unter denselben Adressen schon.
        NotSameDevice[] rejected = [new("aa11", ["10.0.0.1", "10.0.3.254", "10.0.7.1"])];
        Assert.Empty(DeviceGroups.Suggest(devices, groups, rejected));
        Assert.Single(DeviceGroups.Suggest(devices, groups, [new("CC33", ["10.0.0.1", "10.0.3.254", "10.0.7.1"])]));
        // Kommt ein weiteres Gerät mit dem Zertifikat dazu, ist es ein neuer Vorschlag.
        devices.Add(Web(7, "10.0.8.1", "AA11", kind: DeviceKind.Firewall));
        var again = Assert.Single(DeviceGroups.Suggest(devices, DeviceGroups.Build(devices), rejected));
        Assert.Equal(["10.0.0.1", "10.0.3.254", "10.0.7.1", "10.0.8.1"], again.Addresses);

        // Von Hand zusammengeführt: nichts mehr vorzuschlagen.
        var merged = DeviceGroups.Build(devices, [again.Addresses]);
        Assert.Empty(DeviceGroups.Suggest(devices, merged));
    }

    [Fact]
    public void A_wildcard_only_in_the_alternative_names_is_still_a_wildcard()
    {
        List<NetworkDevice> devices =
        [
            Web(1, "10.0.1.1", "AA11", subject: "CN=fw.example.com", names: "fw.example.com, *.example.com"),
            Web(2, "10.0.2.1", "AA11", subject: "CN=fw.example.com", names: "fw.example.com, *.example.com"),
            Web(3, "10.0.5.1", "BB22", subject: "CN=router.example.com", names: "router.example.com"),
            Web(4, "10.0.6.1", "BB22", subject: "CN=router.example.com", names: "router.example.com"),
        ];
        var suggestions = DeviceGroups.Suggest(devices, DeviceGroups.Build(devices));
        Assert.Equal([true, false], suggestions.Select(s => s.Wildcard));
        Assert.True(DeviceGroups.IsWildcard("CN=*.example.com, O=Example", null));
        Assert.False(DeviceGroups.IsWildcard("CN=fw.example.com", "fw.example.com"));
    }

    [Fact]
    public async Task Suggestions_can_be_merged_or_rejected_and_hidden_devices_stay_out()
    {
        using var db = new TestDb();
        await using (var context = db.CreateDbContext())
        {
            context.Computers.Add(new Computer { Id = 50, Name = "PC-50" });
            context.NetworkDevices.AddRange(
                new NetworkDevice { IpAddress = "10.0.1.1", DetectedKind = DeviceKind.Firewall, TlsFingerprint = "AA11", TlsSubject = "CN=fw", Name = "fw-01" },
                new NetworkDevice { IpAddress = "10.0.2.1", DetectedKind = DeviceKind.Firewall, TlsFingerprint = "AA11", TlsSubject = "CN=fw" },
                new NetworkDevice { IpAddress = "10.0.5.1", DetectedKind = DeviceKind.Router, TlsFingerprint = "CC33", DiscoveredName = "r1" },
                new NetworkDevice { IpAddress = "10.0.6.1", DetectedKind = DeviceKind.Router, TlsFingerprint = "CC33", ComputerId = 50 });
            await context.SaveChangesAsync();
        }
        var service = new NetworkMapService(db);
        var all = await service.SuggestionsAsync();
        Assert.Equal(2, all.Count);
        Assert.Equal(["fw-01", "10.0.2.1"], all[0].Names);
        Assert.False(all[0].Suggestion.Wildcard);
        // Wer den Rechner nicht sehen darf, sieht auch den Vorschlag mit seinem Gerät nicht.
        Assert.Single(await service.SuggestionsAsync(new HashSet<int>()));

        await service.MergeGatewaysAsync(all[0].Suggestion.Addresses);
        await service.RejectSuggestionAsync(all[1].Suggestion.Fingerprint, all[1].Suggestion.Addresses);
        Assert.Empty(await service.SuggestionsAsync());
        Assert.Equal([["10.0.1.1", "10.0.2.1"]], await service.ListGatewayGroupsAsync());
        await Assert.ThrowsAsync<ArgumentException>(() => service.RejectSuggestionAsync("CC33", ["10.0.1.1"]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RejectSuggestionAsync(" ", ["10.0.5.1", "10.0.6.1"]));
    }

    [Fact]
    public async Task A_suggestion_with_a_hidden_member_of_a_merged_group_stays_hidden()
    {
        using var db = new TestDb();
        await using (var context = db.CreateDbContext())
        {
            context.Computers.Add(new Computer { Id = 50, Name = "PC-50" });
            context.NetworkDevices.AddRange(
                new NetworkDevice { IpAddress = "10.0.1.1", DetectedKind = DeviceKind.Firewall, TlsFingerprint = "AA11" },
                new NetworkDevice { IpAddress = "10.0.2.1", DetectedKind = DeviceKind.Firewall, TlsFingerprint = "AA11" },
                // Von Hand mit 10.0.2.1 zusammengeführt, gehört aber zu einem Rechner, den der Benutzer nicht sehen darf.
                new NetworkDevice { IpAddress = "10.0.3.1", DetectedKind = DeviceKind.Router, ComputerId = 50 });
            await context.SaveChangesAsync();
        }
        var service = new NetworkMapService(db);
        await service.MergeGatewaysAsync(["10.0.2.1", "10.0.3.1"]);
        Assert.Equal(["10.0.1.1", "10.0.2.1", "10.0.3.1"], Assert.Single(await service.SuggestionsAsync()).Suggestion.Addresses);
        Assert.Empty(await service.SuggestionsAsync(new HashSet<int>()));
    }
}
