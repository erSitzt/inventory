using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>LLDP-Nachbarn und MAC-Tabellen aus dem simulierten Netz: zwei Switches, Firewall, Access Points, Telefone, Drucker.</summary>
public class TopologyTests
{
    private static async Task<(DeviceService Service, Dictionary<string, NetworkDevice> Devices)> ScanAsync(TestDb db)
    {
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Office", "10.0.0.1-100", true, null, null);
        await service.ScanAsync(range.Id);
        return (service, (await service.ListAsync()).ToDictionary(d => d.IpAddress));
    }

    [Fact]
    public async Task Lldp_neighbors_are_linked_to_the_scanned_devices()
    {
        using var db = new TestDb();
        var (service, devices) = await ScanAsync(db);
        var sw1 = devices["10.0.0.2"];

        var neighbors = await service.NeighborsAsync(sw1.Id);
        Assert.Equal(["10", "11", "25", "28"], neighbors.Select(n => n.LocalPort));
        Assert.Equal([devices["10.0.0.50"].Id, devices["10.0.0.51"].Id, devices["10.0.0.3"].Id, devices["10.0.0.1"].Id],
            neighbors.Select(n => n.NeighborDeviceId));
        Assert.Equal("sw-02", neighbors[2].NeighborDevice?.DisplayName);
        Assert.True(neighbors[3].LeadsToInfrastructure);
        Assert.False(neighbors[0].LeadsToInfrastructure);
        Assert.Equal("94:18:82:00:BB:02", (await service.GetAsync(sw1.Id))?.LldpChassisId);

        // Ein neuer Scan ersetzt die Einträge, statt sie zu verdoppeln.
        await service.ScanAsync();
        Assert.Equal(4, (await service.NeighborsAsync(sw1.Id)).Count);
        await using var context = db.CreateDbContext();
        Assert.Equal(await context.DevicePortMacs.CountAsync(), await context.DevicePortMacs.Select(m => new { m.NetworkDeviceId, m.Port, m.MacAddress }).Distinct().CountAsync());
    }

    [Fact]
    public async Task Devices_are_located_by_lldp_or_by_the_mac_table()
    {
        using var db = new TestDb();
        var (service, devices) = await ScanAsync(db);
        var (sw1, sw2) = (devices["10.0.0.2"], devices["10.0.0.3"]);

        // Per LLDP: der zweite Switch, die Firewall, Access Points und Telefone.
        Assert.Equal((sw1.Id, "25"), await At(devices["10.0.0.3"]));
        Assert.Equal((sw1.Id, "28"), await At(devices["10.0.0.1"]));
        Assert.Equal((sw1.Id, "10"), await At(devices["10.0.0.50"]));
        Assert.Equal((sw2.Id, "7"), await At(devices["10.0.0.70"]));
        // Aus der MAC-Tabelle: Drucker und NAS; der Verbindungsport 25, an dem sie auch zu sehen sind, zählt nicht.
        Assert.Equal((sw2.Id, "5"), await At(devices["10.0.0.10"]));
        Assert.Equal((sw2.Id, "9"), await At(devices["10.0.0.12"]));
        Assert.Equal((sw1.Id, "12"), await At(devices["10.0.0.20"]));

        async Task<(int, string)?> At(NetworkDevice device) =>
            await service.LocateDeviceAsync(device.Id) is { } location ? (location.SwitchId, location.Port) : null;
    }

    [Fact]
    public async Task Computers_are_located_at_their_switch_port_also_behind_a_phone()
    {
        using var db = new TestDb();
        var (service, devices) = await ScanAsync(db);
        var sw2 = devices["10.0.0.3"];

        var located = await service.LocateAsync(["d4-81-d7-00-bb-01", "D4:81:D7:00:BB:02", "00:00:5E:00:53:99", null]);
        Assert.Equal(2, located.Count);
        var behindPhone = located["D4:81:D7:00:BB:01"];
        Assert.Equal((sw2.Id, "sw-02", "7", 1, "SIP-T54W"), (behindPhone.SwitchId, behindPhone.SwitchName, behindPhone.Port, behindPhone.Vlan, behindPhone.Via));
        Assert.Equal(("3", null), (located["D4:81:D7:00:BB:02"].Port, located["D4:81:D7:00:BB:02"].Via));

        // Die Port-Liste des Switches nennt Rechner und Geräte an den Endgeräte-Ports, an Verbindungsports nur die Zahl.
        var computer = (await new ComputerService(db, new SimulatedHostProbe()).ImportAsync("pc-01"))[0];
        await using (var context = db.CreateDbContext())
        {
            context.NetworkAdapters.Add(new ComputerNetworkAdapter { ComputerId = computer.Id, Name = "LAN", MacAddress = "D4-81-D7-00-BB-02" });
            await context.SaveChangesAsync();
        }
        var ports = await service.PortsAsync(sw2.Id);
        Assert.Equal(["3", "5", "6", "7", "8", "9", "25"], ports.Select(p => p.Name));
        Assert.Equal(computer.Id, Assert.Single(ports[0].Members).ComputerId);
        Assert.Equal(devices["10.0.0.10"].Id, Assert.Single(ports[1].Members).DeviceId);
        Assert.Equal(2, ports[3].Members.Count);
        Assert.Equal("SIP-T54W", Assert.Single(ports[3].Neighbors).SystemName);
        var uplink = ports[^1];
        Assert.True(uplink.Uplink);
        Assert.Empty(uplink.Members);
        Assert.Equal(8, uplink.MacCount);
    }

    [Fact]
    public async Task The_map_draws_lldp_links_once_with_their_ports()
    {
        using var db = new TestDb();
        var (_, devices) = await ScanAsync(db);
        var map = await new NetworkMapService(db).BuildAsync();

        var links = map.Edges.Where(e => e.Label is not null).ToList();
        string Node(string ip) => $"d{devices[ip].Id}";
        var switches = Assert.Single(links, e => (e.Source, e.Target) == (Node("10.0.0.2"), Node("10.0.0.3")) || (e.Source, e.Target) == (Node("10.0.0.3"), Node("10.0.0.2")));
        Assert.Equal("25 ↔ 25", switches.Label);
        Assert.Contains(links, e => e.Source == Node("10.0.0.2") && e.Target == Node("10.0.0.50") && e.Label == "10 ↔ eth0");
        Assert.Contains(links, e => e.Source == Node("10.0.0.3") && e.Target == Node("10.0.0.70") && e.Label == "7 ↔ WAN PORT");
        // Die Firewall steht als Router in der Karte; die Verbindung führt zu ihrem Knoten.
        Assert.Contains(links, e => e.Source == Node("10.0.0.2") && e.Label == "28 ↔ internal1" && map.Nodes.Any(n => n.Id == e.Target));
        Assert.All(links, e => Assert.Contains(map.Nodes, n => n.Id == e.Source));
    }

    [Theory]
    [InlineData("2", "10")]
    [InlineData("1/0/9", "1/0/10")]
    [InlineData("GigabitEthernet1/0/2", "GigabitEthernet1/0/12")]
    [InlineData("A1", "B1")]
    [InlineData("port2", "Port10")]
    [InlineData("Gi1/0/1", "Gi1/0/1.100")]
    public void Port_names_sort_naturally(string first, string second)
    {
        Assert.True(PortNameComparer.Instance.Compare(first, second) < 0);
        Assert.True(PortNameComparer.Instance.Compare(second, first) > 0);
        Assert.Equal(0, PortNameComparer.Instance.Compare(first, first));
    }
}
