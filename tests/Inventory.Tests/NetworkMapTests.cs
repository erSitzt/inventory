using System.Net;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Devices;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

public class NetworkMapTests
{
    [Theory]
    [InlineData("255.255.255.0", 24)]
    [InlineData("255.255.252.0", 22)]
    [InlineData("255.255.255.255", 32)]
    [InlineData("0.0.0.0", 0)]
    [InlineData("255.0.255.0", null)]
    [InlineData("ffff::", null)]
    [InlineData(null, null)]
    public void Masks_become_prefix_lengths(string? mask, int? prefix) => Assert.Equal(prefix, IpRanges.PrefixLength(mask));

    [Fact]
    public void Networks_and_containment()
    {
        Assert.Equal("10.0.4.0/22", IpRanges.Network("10.0.5.17", 22));
        Assert.Equal("10.0.0.7/32", IpRanges.Network("10.0.0.7", 32));
        Assert.Null(IpRanges.Network("not an ip", 24));
        Assert.True(IpRanges.Contains("10.0.4.0/22", "10.0.7.255"));
        Assert.False(IpRanges.Contains("10.0.4.0/22", "10.0.8.1"));
        Assert.False(IpRanges.IsUsable("169.254.10.1"));
        Assert.False(IpRanges.IsUsable("127.0.0.1"));
        Assert.True(IpRanges.IsUsable("192.168.1.10"));
    }

    private static MapComputer Pc(int id, string name, string ip, int? prefix = 24, string? gateway = null) =>
        new(id, name, true, ChassisKind.Desktop, [(ip, prefix)], gateway is null ? [] : [gateway]);

    private static NetworkDevice Device(int id, string ip, DeviceKind kind, string? interfaces = null, string? mac = null, int? computerId = null) =>
        new() { Id = id, IpAddress = ip, DetectedKind = kind, InterfaceAddresses = interfaces, MacAddress = mac, ComputerId = computerId, DiscoveredName = $"dev-{id}" };

    [Fact]
    public void Computers_are_grouped_per_subnet_and_devices_stand_alone()
    {
        var map = NetworkMapBuilder.Build(
            [Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1"), Pc(2, "PC-2", "10.0.0.11", gateway: "10.0.0.1"), Pc(3, "PC-3", "10.20.0.5", gateway: "10.20.0.1")],
            [Device(10, "10.0.0.50", DeviceKind.Printer), Device(11, "10.0.0.101", DeviceKind.Windows, computerId: 1)],
            []);

        Assert.Equal(["10.0.0.0/24", "10.20.0.0/24"], map.Nodes.Where(n => n.Type == MapNodeType.Subnet).Select(n => n.Id));
        var group = map.Nodes.Single(n => n.Id == "c10.0.0.0/24");
        Assert.Equal(2, group.Count);
        Assert.All(map.Nodes.Where(n => n.Type == MapNodeType.Computer && n.Parent == "10.0.0.0/24"), n => Assert.Equal(group.Id, n.Group));
        Assert.Equal("10.0.0.0/24", map.Nodes.Single(n => n.Id == "d10").Parent);
        // Der als Rechner inventarisierte Windows-Fund erscheint nur einmal.
        Assert.DoesNotContain(map.Nodes, n => n.Id == "d11");
        // Gateways ohne gescanntes Gerät werden zu eigenen Knoten.
        Assert.Contains(new MapEdge("g10.0.0.1", "10.0.0.0/24"), map.Edges);
        Assert.Contains(new MapEdge("g10.20.0.1", "10.20.0.0/24"), map.Edges);
    }

    [Fact]
    public void A_router_with_several_interfaces_connects_its_subnets_as_one_node()
    {
        var map = NetworkMapBuilder.Build(
            [Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1"), Pc(2, "PC-2", "10.20.0.5", gateway: "10.20.0.1")],
            [Device(1, "10.0.0.1", DeviceKind.Firewall, "10.0.0.1/24,10.20.0.1/24,10.0.1.1/24")],
            []);

        var router = Assert.Single(map.Nodes, n => n.Type is MapNodeType.Router or MapNodeType.Gateway);
        Assert.Equal("d1", router.Id);
        Assert.Equal(["10.0.0.0/24", "10.0.1.0/24", "10.20.0.0/24"], map.Edges.Where(e => e.Source == "d1").Select(e => e.Target).Order());
        // Das Server-Netz ist nur über die Schnittstelle bekannt und erscheint trotzdem.
        Assert.Contains(map.Nodes, n => n.Id == "10.0.1.0/24");
    }

    [Fact]
    public void Gateways_with_the_same_mac_are_one_router()
    {
        var map = NetworkMapBuilder.Build(
            [Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1"), Pc(2, "PC-2", "10.20.0.5", gateway: "10.20.0.1")],
            [Device(1, "10.0.0.1", DeviceKind.Router, mac: "00:11:22:33:44:55"), Device(2, "10.20.0.1", DeviceKind.Router, mac: "00:11:22:33:44:55")],
            []);
        var router = Assert.Single(map.Nodes, n => n.Type is MapNodeType.Router or MapNodeType.Gateway);
        Assert.Equal(2, map.Edges.Count(e => e.Source == router.Id));
    }

    [Fact]
    public void Gateways_with_the_same_serial_number_are_one_router()
    {
        var first = Device(1, "10.0.0.1", DeviceKind.Firewall);
        var second = Device(2, "10.20.0.1", DeviceKind.Firewall);
        first.SerialNumber = second.SerialNumber = "FGT60F0001";
        var map = NetworkMapBuilder.Build(
            [Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1"), Pc(2, "PC-2", "10.20.0.5", gateway: "10.20.0.1")], [first, second], []);
        Assert.Single(map.Nodes, n => n.Type is MapNodeType.Router or MapNodeType.Gateway);
    }

    [Fact]
    public void Traceroute_links_routers_and_places_the_server()
    {
        var map = NetworkMapBuilder.Build(
            [Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1"), Pc(2, "PC-2", "10.20.0.5", gateway: "10.20.0.1"), Pc(3, "SRV-1", "10.0.1.20", gateway: "10.0.1.1")],
            [],
            [],
            [
                new NetworkTrace { Target = "10.0.0.10", Hops = "10.0.1.1", Reached = true },
                new NetworkTrace { Target = "10.20.0.5", Hops = "10.0.1.1,*,172.16.0.2", Reached = true },
                new NetworkTrace { Target = "10.0.1.20", Hops = "", Reached = true },
            ]);

        // Ohne SNMP: der letzte Hop vor einem Ziel gehört zum Gateway des Zielnetzes – 10.0.1.1 und 10.0.0.1 sind dieselbe Firewall,
        // 172.16.0.2 und 10.20.0.1 der Router der Filiale.
        var routers = map.Nodes.Where(n => n.Type is MapNodeType.Router or MapNodeType.Gateway).ToList();
        Assert.Equal(2, routers.Count);
        var central = routers.Single(r => r.Detail!.Contains("10.0.0.1"));
        Assert.Contains("10.0.1.1", central.Detail);
        var branch = routers.Single(r => r.Detail!.Contains("172.16.0.2"));
        Assert.Contains("10.20.0.1", branch.Detail);

        // Der Server steht im Netz 10.0.1.0/24 (Ziel ohne Hop); sein Weg zur Firewall führt über dieses Netz, nicht direkt.
        Assert.Contains(new MapEdge("server", "10.0.1.0/24"), map.Edges);
        Assert.DoesNotContain(new MapEdge("server", central.Id), map.Edges);
        Assert.Contains(new MapEdge(central.Id, "10.0.1.0/24"), map.Edges);
        Assert.Contains(new MapEdge(central.Id, branch.Id), map.Edges);
        Assert.Contains(new MapEdge(branch.Id, "10.20.0.0/24"), map.Edges);
        // Hop-Adressen erzeugen keine eigenen (angenommenen) Netze.
        Assert.DoesNotContain(map.Nodes, n => n.Id == "172.16.0.0/24");
    }

    [Fact]
    public void Transfer_networks_from_router_interfaces_are_not_drawn()
    {
        var map = NetworkMapBuilder.Build([Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1")],
            [Device(1, "10.0.0.1", DeviceKind.Firewall, "10.0.0.1/24,172.16.0.1/30")], []);
        Assert.DoesNotContain(map.Nodes, n => n.Id == "172.16.0.0/30");
    }

    [Fact]
    public void Unknown_masks_assume_a_slash_24_and_the_longest_prefix_wins()
    {
        var map = NetworkMapBuilder.Build(
            [Pc(1, "PC-1", "10.0.4.20", prefix: 22), Pc(2, "PC-2", "172.16.5.9", prefix: null)],
            [Device(1, "10.0.6.9", DeviceKind.Switch), Device(2, "192.168.7.3", DeviceKind.Printer)],
            [("Branch", "192.168.7.0/24")]);

        Assert.Equal("10.0.4.0/22", map.Nodes.Single(n => n.Id == "d1").Parent);
        var assumed = map.Nodes.Single(n => n.Id == "172.16.5.0/24");
        Assert.True(assumed.Assumed);
        var branch = map.Nodes.Single(n => n.Id == "192.168.7.0/24");
        Assert.False(branch.Assumed);
        Assert.Equal("Branch", branch.Detail);
    }

    [Fact]
    public async Task Service_reads_adapters_and_respects_the_operator_scope()
    {
        using var db = new TestDb();
        var computers = await new ComputerService(db, new SimulatedHostProbe()).ImportAsync("pc-01 pc-02");
        await using (var context = db.CreateDbContext())
        {
            context.NetworkAdapters.Add(new ComputerNetworkAdapter { ComputerId = computers[0].Id, Name = "LAN", IpAddresses = "10.0.0.10, fe80::1", SubnetMasks = "255.255.255.0", Gateways = "10.0.0.1" });
            context.NetworkAdapters.Add(new ComputerNetworkAdapter { ComputerId = computers[1].Id, Name = "LAN", IpAddresses = "10.20.0.10", SubnetMasks = "255.255.255.0", Gateways = "10.20.0.1" });
            await context.SaveChangesAsync();
        }
        await using (var context = db.CreateDbContext())
        {
            await context.Computers.Where(c => c.Id == computers[0].Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.LoggedOnUser, @"CORP\m.mueller"));
            await context.Computers.Where(c => c.Id == computers[1].Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.PrimaryUser, @"CORP\a.schmidt"));
        }
        var service = new NetworkMapService(db);

        var all = await service.BuildAsync();
        Assert.Equal(2, all.Subnets);
        // Hinweis und Suche der Karte kennen den Benutzer: angemeldet, sonst Hauptbenutzer.
        Assert.Equal(@"CORP\m.mueller", all.Nodes.Single(n => n.Href == $"computers/{computers[0].Id}").User);
        Assert.Equal(@"CORP\a.schmidt", all.Nodes.Single(n => n.Href == $"computers/{computers[1].Id}").User);
        var limited = await service.BuildAsync(new HashSet<int> { computers[0].Id });
        Assert.Equal(["10.0.0.0/24"], limited.Nodes.Where(n => n.Type == MapNodeType.Subnet).Select(n => n.Id));
        Assert.DoesNotContain(limited.Nodes, n => n.Href == $"computers/{computers[1].Id}");
    }

    [Fact]
    public async Task Routers_report_their_interfaces_over_snmp()
    {
        using var agent = new FakeSnmpAgent("public", new()
        {
            ["1.3.6.1.2.1.1.1.0"] = (SnmpValue.OctetString, "Router"u8.ToArray()),
            ["1.3.6.1.2.1.1.2.0"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.4.1.9.1.1")),
            ["1.3.6.1.2.1.4.1.0"] = (SnmpValue.Integer, Ber.EncodeInteger(1)),
            ["1.3.6.1.2.1.4.20.1.1.10.0.0.1"] = (SnmpValue.IpAddress, [10, 0, 0, 1]),
            ["1.3.6.1.2.1.4.20.1.1.10.20.0.1"] = (SnmpValue.IpAddress, [10, 20, 0, 1]),
            ["1.3.6.1.2.1.4.20.1.1.127.0.0.1"] = (SnmpValue.IpAddress, [127, 0, 0, 1]),
            ["1.3.6.1.2.1.4.20.1.3.10.0.0.1"] = (SnmpValue.IpAddress, [255, 255, 255, 0]),
            ["1.3.6.1.2.1.4.20.1.3.10.20.0.1"] = (SnmpValue.IpAddress, [255, 255, 0, 0]),
            ["1.3.6.1.2.1.4.20.1.3.127.0.0.1"] = (SnmpValue.IpAddress, [255, 0, 0, 0]),
        });
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);
        Assert.NotNull(facts);
        Assert.Equal(["10.0.0.1/24", "10.20.0.1/16"], facts.InterfaceAddresses);
    }

    [Fact]
    public async Task The_device_scan_traces_one_target_per_subnet()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        await service.SaveRangeAsync(null, "Head office", "10.0.0.0/24", true, null, null);
        await service.SaveRangeAsync(null, "Branch", "10.20.0.0/24", true, null, null);
        Assert.Contains("Paths to 2 subnets traced.", await service.ScanAsync());

        var map = await new NetworkMapService(db).BuildAsync();
        Assert.Contains(map.Nodes, n => n.Type == MapNodeType.Server);
        var firewall = map.Nodes.Single(n => n.Label == "fw-01");
        var branch = map.Nodes.Single(n => n.Label == "rt-hamburg");
        // Der Server steht im Servernetz (eigene Adresse), die Firewall hängt an diesem Netz.
        Assert.Contains(new MapEdge("server", "10.0.1.0/24"), map.Edges);
        Assert.Contains(new MapEdge(firewall.Id, "10.0.1.0/24"), map.Edges);
        Assert.Contains(new MapEdge(firewall.Id, branch.Id), map.Edges);
        Assert.Contains(new MapEdge(branch.Id, "10.20.0.0/24"), map.Edges);
    }

    [Theory]
    [InlineData("10.0.0.0/8", new[] { "10.0.0.0/8" })]
    [InlineData("10.1.2.3/15, 192.168.7.x\n192.168.8.*", new[] { "10.0.0.0/15", "192.168.7.0/24", "192.168.8.0/24" })]
    [InlineData("10.*.*.*; 10.0.0.0/8", new[] { "10.0.0.0/8" })]
    [InlineData("10.0.0.5", new[] { "10.0.0.5/32" })]
    [InlineData("", new string[0])]
    public void Relevant_networks_are_parsed_as_cidr(string text, string[] expected) => Assert.Equal(expected, IpRanges.ParseNetworks(text));

    [Theory]
    [InlineData("10.0.0.0/0")]
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0.0")]
    [InlineData("*.*.*.*")]
    [InlineData("fe80::/10")]
    public void Invalid_relevant_networks_are_rejected(string text) => Assert.Throws<FormatException>(() => IpRanges.ParseNetworks(text));

    [Fact]
    public void Networks_overlap_when_one_lies_in_the_other()
    {
        Assert.True(IpRanges.Overlaps("10.0.0.0/8", "10.20.0.0/24"));
        Assert.True(IpRanges.Overlaps("10.20.0.0/24", "10.0.0.0/8"));
        Assert.False(IpRanges.Overlaps("10.0.0.0/15", "10.2.0.0/24"));
        Assert.True(IpRanges.InAny([], "192.168.178.20"));
        Assert.False(IpRanges.InAny(["10.0.0.0/15"], "192.168.178.20"));
    }

    [Fact]
    public void Relevant_networks_keep_home_networks_off_the_map()
    {
        // Notebook im Homeoffice, über das VPN-Netz erreichbar; ein anderes offline im Heimnetz; ein Drucker zu Hause.
        var vpn = new MapComputer(1, "NB-1", true, ChassisKind.Laptop, [("192.168.178.20", 24)], ["192.168.178.1"], "10.99.0.7");
        var offline = new MapComputer(2, "NB-2", false, ChassisKind.Laptop, [("192.168.2.30", 24)], ["192.168.2.1"], "192.168.2.30");
        var office = Pc(3, "PC-3", "10.0.0.10", gateway: "10.0.0.1");
        var traces = new List<NetworkTrace>
        {
            new() { Target = "10.0.0.10", Reached = true, Hops = "10.1.0.1" },
            new() { Target = "192.168.2.30", Reached = true, Hops = "10.1.0.1,192.168.2.1" },
        };

        var map = NetworkMapBuilder.Build([vpn, offline, office], [Device(10, "192.168.2.50", DeviceKind.Printer)], [], traces, IpRanges.ParseNetworks("10.0.0.0/15, 10.99.0.x"));

        Assert.Equal([MapNodeType.Remote, "10.0.0.0/24", "10.99.0.0/24"], map.Nodes.Where(n => n.Type == MapNodeType.Subnet).Select(n => n.Id));
        Assert.Equal(["10.0.0.0/15", "10.99.0.0/24"], map.Networks);
        // Die Heimnetze stehen nicht einzeln im Sammelknoten, ihre Router, Geräte und Wege fehlen.
        Assert.Null(map.Nodes.Single(n => n.Id == MapNodeType.Remote).Detail);
        Assert.Equal(2, map.Nodes.Single(n => n.Id == $"c{MapNodeType.Remote}").Count);
        Assert.DoesNotContain(map.Nodes, n => n.Id is "g192.168.178.1" or "g192.168.2.1" or "d10");
        Assert.Contains(map.Nodes, n => n.Id == "c1@10.99.0.0/24");
    }

    [Fact]
    public async Task The_device_scan_stays_inside_the_relevant_networks()
    {
        using var db = new TestDb();
        var computers = await new ComputerService(db, new SimulatedHostProbe()).ImportAsync("pc-01 nb-01");
        await using (var context = db.CreateDbContext())
        {
            context.NetworkAdapters.Add(new ComputerNetworkAdapter { ComputerId = computers[0].Id, Name = "LAN", IpAddresses = "10.0.0.10", SubnetMasks = "255.255.255.0", Gateways = "10.0.0.1" });
            context.NetworkAdapters.Add(new ComputerNetworkAdapter { ComputerId = computers[1].Id, Name = "WLAN", IpAddresses = "192.168.178.20", SubnetMasks = "255.255.255.0", Gateways = "192.168.178.1" });
            await context.SaveChangesAsync();
        }
        var map = new NetworkMapService(db);
        await map.SetNetworksAsync("10.0.0.0/16");
        Assert.Equal(["10.0.0.0/16"], await map.GetNetworksAsync());

        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var result = await service.ScanAsync();
        Assert.Contains("1 of 1", result);
        Assert.Contains("Paths to 1 subnets traced.", result);
        await using (var context = db.CreateDbContext())
        {
            Assert.DoesNotContain(context.NetworkDevices, d => d.IpAddress.StartsWith("192.168."));
            Assert.All(context.NetworkTraces, t => Assert.StartsWith("10.0.", t.Target));
        }

        await map.SetNetworksAsync("");
        Assert.Empty(await map.GetNetworksAsync());
        Assert.Throws<FormatException>(() => map.SetNetworksAsync("10.0.0.0/40").GetAwaiter().GetResult());
    }

    [Fact]
    public void Gateways_count_their_subnets_and_can_be_named()
    {
        var computers = new[] { Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1"), Pc(2, "PC-2", "10.0.1.10", gateway: "10.0.1.1"), Pc(3, "PC-3", "10.20.0.5", gateway: "10.20.0.1") };
        var traces = new List<NetworkTrace> { new() { Target = "10.0.0.10", Hops = "10.0.1.1", Reached = true } };

        var map = NetworkMapBuilder.Build(computers, [], [], traces);
        var central = map.Nodes.Single(n => n.Type == MapNodeType.Gateway && n.Detail!.Contains("10.0.1.1"));
        Assert.Equal(2, central.Count);
        Assert.False(central.Named);
        Assert.Equal(1, map.Nodes.Single(n => n.Id == "g10.20.0.1").Count);

        // Der Name gilt für die ganze Gruppe, auch wenn er unter einer anderen ihrer Adressen gespeichert ist.
        var named = NetworkMapBuilder.Build(computers, [], [], traces, gatewayNames: new Dictionary<string, string> { ["10.0.1.1"] = "Core firewall" });
        var renamed = named.Nodes.Single(n => n.Id == central.Id);
        Assert.Equal("Core firewall", renamed.Label);
        Assert.True(renamed.Named);
    }

    [Fact]
    public async Task Gateway_names_are_stored_per_address()
    {
        using var db = new TestDb();
        var service = new NetworkMapService(db);
        await service.SetGatewayNameAsync("10.0.0.1", "Core firewall");
        await service.SetGatewayNameAsync("10.20.0.1", "Branch");
        await service.SetGatewayNameAsync("10.20.0.1", " ");
        await using var context = db.CreateDbContext();
        Assert.Equal("""{"10.0.0.1":"Core firewall"}""", context.Settings.Single(s => s.Key == SettingKeys.NetworkMapGatewayNames).Value);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetGatewayNameAsync("not-an-ip", "x"));
    }

    [Fact]
    public void A_gateway_answering_without_hops_does_not_put_the_server_into_its_subnet()
    {
        // Server in 10.0.1.0/24; das Druckernetz 10.0.7.0/24 hängt an derselben Firewall, deren Adresse 10.0.7.1 (VRRP) direkt antwortet.
        var computers = new[] { Pc(1, "SRV-1", "10.0.1.20", gateway: "10.0.1.1"), Pc(2, "PC-2", "10.0.9.10", gateway: "10.0.9.1") };
        var printer = Device(10, "10.0.7.30", DeviceKind.Printer);
        var vrrp = Device(11, "10.0.7.1", DeviceKind.Unknown, mac: "00:00:5E:00:01:F0");
        vrrp.DiscoveredName = null;
        var traces = new List<NetworkTrace>
        {
            new() { Target = "10.0.1.20", Hops = "", Reached = true },
            new() { Target = "10.0.7.1", Hops = "", Reached = true },
            new() { Target = "10.0.9.10", Hops = "10.0.1.1", Reached = true },
        };

        var map = NetworkMapBuilder.Build(computers, [printer, vrrp], [("Printers", "10.0.7.0/24")], traces, serverAddresses: [("10.0.1.5", 24), ("192.0.2.1", 24)]);

        Assert.Equal([new MapEdge("server", "10.0.1.0/24")], map.Edges.Where(e => e.Source == "server"));
        // 10.0.7.1 gehört zur Firewall (VRRP-Adresse, direkt hinter dem ersten Router), die alle drei Netze verbindet.
        var firewall = map.Nodes.Single(n => n.Type is MapNodeType.Router && n.Detail!.Contains("10.0.7.1"));
        Assert.Contains("10.0.1.1", firewall.Detail);
        Assert.Contains(new MapEdge(firewall.Id, "10.0.7.0/24"), map.Edges);
        Assert.Contains(new MapEdge(firewall.Id, "10.0.1.0/24"), map.Edges);
        // Ohne Namen und mit mehreren Netzen zeigt die Karte sie als "Gateway"; benannt wird sie auf ihrer Geräteseite.
        Assert.False(firewall.Named);
        Assert.Equal(3, firewall.Count);
        // Der virtuelle Hyper-V-Adapter des Servers wird kein Netz.
        Assert.DoesNotContain(map.Nodes, n => n.Id.StartsWith("192.0.2."));
        // Auch ohne eigene Adressen (Messung einer älteren Version) erkennt die Karte die VRRP-Adresse als Router.
        var older = NetworkMapBuilder.Build(computers, [printer, vrrp], [("Printers", "10.0.7.0/24")], traces);
        Assert.Equal([new MapEdge("server", "10.0.1.0/24")], older.Edges.Where(e => e.Source == "server"));
        Assert.True(DeviceClassifier.IsVrrp("00-00-5e-00-02-01"));
        Assert.False(DeviceClassifier.IsVrrp("00:00:5E:00:03:01"));
    }

    [Fact]
    public void Gateways_merged_by_hand_are_one_node()
    {
        // Drei Netze, deren Gateways nichts verbindet (kein SNMP, keine gemeinsame MAC, kein Traceroute).
        var computers = new[] { Pc(1, "PC-1", "10.0.0.10", gateway: "10.0.0.1"), Pc(2, "PC-2", "10.0.1.10", gateway: "10.0.1.1"), Pc(3, "PC-3", "10.20.0.5", gateway: "10.20.0.1") };
        Assert.Equal(3, NetworkMapBuilder.Build(computers, [], []).Nodes.Count(n => n.Type == MapNodeType.Gateway));

        // Von Hand zusammengeführt; eine Adresse, die die Karte nicht kennt, legt keinen Knoten an.
        var merged = NetworkMapBuilder.Build(computers, [], [], gatewayGroups: [["10.0.0.1", "10.0.1.1", "10.99.0.1"]]);
        var gateways = merged.Nodes.Where(n => n.Type == MapNodeType.Gateway).ToList();
        Assert.Equal(2, gateways.Count);
        var firewall = gateways.Single(n => n.Detail == "10.0.0.1, 10.0.1.1");
        Assert.Equal(2, firewall.Count);
        Assert.DoesNotContain(merged.Nodes, n => n.Detail?.Contains("10.99.0.1") == true);

        // Mit einem gescannten Router zusammengeführt, wird der Router der Knoten und hängt in beiden Netzen.
        var router = Device(7, "10.20.0.254", DeviceKind.Router, interfaces: "10.20.0.254/24");
        var joined = NetworkMapBuilder.Build(computers, [router], [], gatewayGroups: [["10.0.0.1", "10.20.0.254"]]);
        var node = joined.Nodes.Single(n => n.Id == "d7");
        Assert.Contains("10.0.0.1", node.Detail);
        Assert.Contains(joined.Edges, e => e.Source == "d7" && e.Target == "10.0.0.0/24");
        Assert.DoesNotContain(joined.Nodes, n => n.Id == "g10.0.0.1");
    }

    [Fact]
    public async Task Gateway_groups_are_stored_and_grow_together_when_they_overlap()
    {
        using var db = new TestDb();
        var service = new NetworkMapService(db);
        Assert.Equal(["10.0.0.1", "10.0.1.1"], await service.MergeGatewaysAsync(["10.0.1.1", "10.0.0.1"]));
        Assert.Equal(["10.0.0.1", "10.0.1.1", "10.0.2.1"], await service.MergeGatewaysAsync(["10.0.2.1", "10.0.1.1"]));
        await service.MergeGatewaysAsync(["10.20.0.1", "10.20.1.1"]);
        Assert.Equal(2, (await service.ListGatewayGroupsAsync()).Count);

        Assert.Equal(["10.0.0.1", "10.0.1.1", "10.0.2.1"], await service.SeparateGatewaysAsync("10.0.2.1"));
        Assert.Equal([["10.20.0.1", "10.20.1.1"]], await service.ListGatewayGroupsAsync());
        Assert.Empty(await service.SeparateGatewaysAsync("10.0.2.1"));

        await Assert.ThrowsAsync<ArgumentException>(() => service.MergeGatewaysAsync(["10.0.0.1"]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.MergeGatewaysAsync(["10.0.0.1", "not-an-ip"]));
    }

    [Fact]
    public async Task Gateway_merges_at_the_same_time_do_not_overwrite_each_other()
    {
        using var db = new TestDb();
        var service = new NetworkMapService(db);
        // Jede Änderung liest die ganze Liste und schreibt sie zurück: gleichzeitig dürfen keine Gruppen verloren gehen.
        await Task.WhenAll(Enumerable.Range(1, 12).Select(i => Task.Run(() => service.MergeGatewaysAsync([$"10.{i}.0.1", $"10.{i}.1.1"]))));
        Assert.Equal(12, (await service.ListGatewayGroupsAsync()).Count);
    }
}
