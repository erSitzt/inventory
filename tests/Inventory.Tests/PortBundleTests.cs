using System.Net;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting.Devices;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Port-Bündel (LACP, Trunk, Bridge-Aggregation): Mitglieder über SNMP, Gegenstelle per LLDP der Mitglieder, Verwaltungsports.</summary>
public class PortBundleTests
{
    private static (byte, byte[]) Text(string text) => (SnmpValue.OctetString, System.Text.Encoding.UTF8.GetBytes(text));
    private static (byte, byte[]) Number(long value) => (SnmpValue.Integer, Ber.EncodeInteger(value));
    private static (byte, byte[]) Bits(byte value) => (SnmpValue.OctetString, [value]);

    /// <summary>Ein Switch mit diesen Interfaces (ifIndex, Name, ifType, Link); dazu kommen die Werte des Tests.</summary>
    private static Dictionary<string, (byte Type, byte[] Data)> Switch(params (int Index, string Name, int Type, bool Up)[] interfaces)
    {
        var table = new Dictionary<string, (byte Type, byte[] Data)>
        {
            ["1.3.6.1.2.1.1.1.0"] = Text("Test switch"),
            ["1.3.6.1.2.1.1.2.0"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.4.1.25506.11.1.239")),
            ["1.3.6.1.2.1.1.5.0"] = Text("sw-test"),
            ["1.3.6.1.2.1.17.1.2.0"] = Number(interfaces.Length),
        };
        foreach (var (index, name, type, up) in interfaces)
        {
            table[$"1.3.6.1.2.1.31.1.1.1.1.{index}"] = Text(name);
            table[$"1.3.6.1.2.1.2.2.1.3.{index}"] = Number(type);
            table[$"1.3.6.1.2.1.2.2.1.8.{index}"] = Number(up ? 1 : 2);
            table[$"1.3.6.1.2.1.31.1.1.1.15.{index}"] = (SnmpValue.Gauge32, Ber.EncodeInteger(up ? 10000 : 0));
            table[$"1.3.6.1.2.1.31.1.1.1.18.{index}"] = Text("");
        }
        return table;
    }

    private static async Task<Dictionary<string, SwitchPortFacts>> PortsAsync(Dictionary<string, (byte Type, byte[] Data)> table)
    {
        using var agent = new FakeSnmpAgent("public", table);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, new SnmpCredentials(["public"], []), CancellationToken.None, agent.Port);
        Assert.NotNull(facts);
        Assert.True(facts.PortsRead);
        return facts.Ports.ToDictionary(p => p.Name);
    }

    private const string Selected = "1.2.840.10006.300.43.1.2.1.1.12", Attached = "1.2.840.10006.300.43.1.2.1.1.13", ActorState = "1.2.840.10006.300.43.1.2.1.1.21";

    [Fact]
    public async Task Comware_reports_the_configured_bundle_of_every_member_and_which_ones_are_selected()
    {
        // Werte wie vom IRF zweier HPE 5710: BC = aktiv, im Bündel; A0 = ohne Link; BE = sammelt und verteilt, ist aber nicht gewählt.
        var table = Switch((1, "Ten-GigabitEthernet1/0/1", 6, true), (2, "Ten-GigabitEthernet2/0/1", 6, false), (3, "Ten-GigabitEthernet2/0/8", 6, true),
            (4, "Ten-GigabitEthernet1/0/24", 6, true), (5, "M-GigabitEthernet0/0/0", 6, true), (6, "Ten-GigabitEthernet1/0/2", 6, true),
            (1619, "Bridge-Aggregation1001", 161, true), (1626, "Bridge-Aggregation1008", 161, true), (1700, "Bridge-Aggregation102", 161, false));
        table[$"{Selected}.1"] = Number(1619);
        table[$"{Selected}.2"] = Number(0);
        table[$"{Selected}.3"] = Number(0);
        table[$"{Selected}.4"] = Number(0);
        table[$"{Attached}.1"] = Number(1619);
        table[$"{Attached}.2"] = Number(1619);
        table[$"{Attached}.3"] = Number(1626);
        table[$"{Attached}.4"] = Number(0);
        // Gewählt, aber ohne gemeldeten Zustand: ob er trägt, bleibt offen (die Ansicht geht dann nach dem Link).
        table[$"{Selected}.6"] = Number(1619);
        table[$"{Attached}.6"] = Number(1619);
        table[$"{ActorState}.1"] = Bits(0xBC);
        table[$"{ActorState}.2"] = Bits(0xA0);
        table[$"{ActorState}.3"] = Bits(0xBE);
        table[$"{ActorState}.4"] = Bits(0x00);
        // hh3cAggLinkMode je Nummer der Aggregation: dynamic(3), static(2).
        table["1.3.6.1.4.1.25506.8.25.1.1.1.3.1001"] = Number(3);
        table["1.3.6.1.4.1.25506.8.25.1.1.1.3.1008"] = Number(3);
        table["1.3.6.1.4.1.25506.8.25.1.1.1.3.102"] = Number(2);

        var ports = await PortsAsync(table);

        Assert.Equal(("Bridge-Aggregation1001", true), (ports["Ten-GigabitEthernet1/0/1"].Bundle, ports["Ten-GigabitEthernet1/0/1"].BundleActive));
        Assert.Equal(("Bridge-Aggregation1001", false), (ports["Ten-GigabitEthernet2/0/1"].Bundle, ports["Ten-GigabitEthernet2/0/1"].BundleActive));
        Assert.Equal(("Bridge-Aggregation1008", false), (ports["Ten-GigabitEthernet2/0/8"].Bundle, ports["Ten-GigabitEthernet2/0/8"].BundleActive));
        Assert.Equal(("Bridge-Aggregation1001", null), (ports["Ten-GigabitEthernet1/0/2"].Bundle, ports["Ten-GigabitEthernet1/0/2"].BundleActive));
        Assert.Equal((null, null), (ports["Ten-GigabitEthernet1/0/24"].Bundle, ports["Ten-GigabitEthernet1/0/24"].BundleActive));
        Assert.Null(ports["M-GigabitEthernet0/0/0"].Bundle);
        Assert.Equal([PortBundleMode.Lacp, PortBundleMode.Lacp, PortBundleMode.Static],
            new[] { "Bridge-Aggregation1001", "Bridge-Aggregation1008", "Bridge-Aggregation102" }.Select(n => ports[n].BundleMode));
        Assert.All(ports.Values.Where(p => p.Aggregate), p => Assert.Null(p.Bundle));
    }

    [Fact]
    public async Task Members_of_a_static_trunk_come_from_the_interface_stack()
    {
        // Trk2 mit LACP in der LAG-MIB; Trk3 fehlt dort, seine Mitglieder nennt nur der Interface-Stapel. Port 3/1 hängt (wie bei
        // manchen Herstellern) an sich selbst: kein Bündel.
        var table = Switch((1, "1/48", 6, true), (2, "4/48", 6, true), (4, "3/1", 6, true), (5, "3/2", 6, true), (6, "3/3", 6, false),
            (300, "Trk2", 161, true), (301, "Trk3", 54, true));
        table[$"{Selected}.1"] = Number(300);
        table[$"{Selected}.2"] = Number(300);
        table[$"{Selected}.4"] = Number(4);
        table[$"{Attached}.1"] = Number(300);
        table[$"{Attached}.2"] = Number(300);
        table[$"{Attached}.4"] = Number(4);
        table[$"{ActorState}.1"] = Bits(0xBC);
        table[$"{ActorState}.2"] = Bits(0xBC);
        table[$"{ActorState}.4"] = Bits(0x3C);
        // ifStackStatus (höhere.niedrigere Schicht): die Zeilen zur untersten Schicht (x.0) und zu Trk2 ändern nichts.
        table["1.3.6.1.2.1.31.1.2.1.3.0.1"] = Number(1);
        table["1.3.6.1.2.1.31.1.2.1.3.300.1"] = Number(1);
        table["1.3.6.1.2.1.31.1.2.1.3.301.5"] = Number(1);
        table["1.3.6.1.2.1.31.1.2.1.3.301.6"] = Number(1);

        var ports = await PortsAsync(table);

        Assert.Equal([("Trk2", true), ("Trk2", true)], new[] { "1/48", "4/48" }.Select(n => (ports[n].Bundle, ports[n].BundleActive)));
        Assert.Equal([("Trk3", null), ("Trk3", null)], new[] { "3/2", "3/3" }.Select(n => (ports[n].Bundle, ports[n].BundleActive)));
        Assert.Null(ports["3/1"].Bundle);
        Assert.Equal((PortBundleMode.Lacp, PortBundleMode.Unknown), (ports["Trk2"].BundleMode, ports["Trk3"].BundleMode));
    }

    [Fact]
    public async Task ProCurve_reports_the_lacp_state_as_a_decimal_number()
    {
        // Werte wie vom HP 2920-Stack (WB.16.10): Text „61“ = 1 + 4 + 8 + 16 + 32 (aktiv, im Bündel, synchron, sammelnd, verteilend,
        // Bit 0 zuerst wie im LACPDU). „69“ = aktiv, im Bündel, ohne Gegenstelle: trägt nicht.
        var table = Switch((48, "1/48", 6, true), (204, "4/48", 6, true), (99, "2/47", 6, true), (211, "Trk2", 161, true), (212, "Trk3", 161, true));
        foreach (var (port, bundle, state) in new[] { (48, 211, "61"), (204, 211, "61"), (99, 212, "69") })
        {
            table[$"{Selected}.{port}"] = Number(bundle);
            table[$"{Attached}.{port}"] = Number(bundle);
            table[$"{ActorState}.{port}"] = Text(state);
        }

        var ports = await PortsAsync(table);

        Assert.Equal([("Trk2", true), ("Trk2", true), ("Trk3", false)], new[] { "1/48", "4/48", "2/47" }.Select(n => (ports[n].Bundle, ports[n].BundleActive)));
        Assert.Equal((PortBundleMode.Lacp, PortBundleMode.Lacp), (ports["Trk2"].BundleMode, ports["Trk3"].BundleMode));
    }

    [Fact]
    public async Task A_switch_without_bundles_keeps_its_ports_as_they_are()
    {
        var ports = await PortsAsync(Switch((1, "1", 6, true), (2, "2", 6, false)));
        Assert.All(ports.Values, p => Assert.Equal((null, null, PortBundleMode.Unknown), (p.Bundle, p.BundleActive, p.BundleMode)));
    }

    private static CablingDevice Device(int id, string name) => new(id, name, DeviceKind.Switch, $"192.0.2.{id}", null, null, true, true, 1, null, null);

    /// <summary>sw-access hängt mit Trk2 (1/48, 4/48) am Bündel BAGG1020 von sw-core; 4/48 hat keinen Link. Dazu ein OOBM-Port.</summary>
    private static CablingMap Network()
    {
        var neighbors = new List<DeviceNeighbor>
        {
            new() { NetworkDeviceId = 3, LocalPort = "1/48", NeighborDeviceId = 2, Capabilities = LldpCapabilities.Bridge },
            new() { NetworkDeviceId = 2, LocalPort = "Ten1/0/21", NeighborDeviceId = 3, Capabilities = LldpCapabilities.Bridge },
        };
        // Die Adressen lernt der Switch am Bündel, nicht an den Mitgliedern; als Uplink gekennzeichnet sind sie (noch) nicht.
        var macs = Enumerable.Range(1, 5).Select(i => new DevicePortMac { NetworkDeviceId = 3, Port = "Trk2", MacAddress = $"02:00:5E:00:20:0{i}", PortMacCount = 5 }).ToList();
        var ports = new List<DevicePort>
        {
            new() { NetworkDeviceId = 3, Name = "1/1", IfIndex = 1 },
            new() { NetworkDeviceId = 3, Name = "1/48", IfIndex = 48, Up = true, Bundle = "Trk2", BundleActive = true },
            new() { NetworkDeviceId = 3, Name = "4/48", IfIndex = 448, Up = false, Bundle = "Trk2", BundleActive = false },
            new() { NetworkDeviceId = 3, Name = "Trk2", IfIndex = 300, Up = true, Aggregate = true, BundleMode = PortBundleMode.Lacp },
            new() { NetworkDeviceId = 3, Name = "oobm0", IfIndex = 900, Up = true },
            new() { NetworkDeviceId = 2, Name = "Ten1/0/21", IfIndex = 21, Up = true, Bundle = "BAGG1020", BundleActive = true },
            new() { NetworkDeviceId = 2, Name = "BAGG1020", IfIndex = 1020, Up = true, Aggregate = true, BundleMode = PortBundleMode.Lacp },
        };
        return CablingMapBuilder.Build([Device(2, "sw-core"), Device(3, "sw-access")], neighbors, macs, [], [], false, ports);
    }

    [Fact]
    public void A_bundle_leads_where_its_members_lead_and_names_the_bundle_at_the_other_end()
    {
        var ports = Network().Ports.Where(p => p.Switch == 3).ToList();
        var trunk = Assert.Single(ports, p => p.Name == "Trk2");

        // Ohne eigenes LLDP: der Nachbar der Mitglieder, und dort dessen Bündel statt des einzelnen Ports. Die Adressen ziehen nur durch.
        Assert.Equal((CablingPortCategory.Uplink, "sw-core", "BAGG1020", 0, 5), (trunk.Category, trunk.Title, trunk.Neighbor?.Port, trunk.Macs.Count, trunk.Transit));
        Assert.Equal(PortBundleMode.Lacp, trunk.BundleMode);
        // Ein Mitglied nennt den Port am anderen Ende.
        Assert.Equal("Ten1/0/21", Assert.Single(ports, p => p.Name == "1/48").Neighbor?.Port);

        var bundle = Assert.Single(CablingBundles.Of(ports));
        Assert.Equal(["1/48", "4/48"], bundle.Members.Select(m => m.Name));
        Assert.Equal(1, bundle.Carrying);

        // Gezählt werden die Buchsen: kein Bündel, kein Verwaltungsport.
        Assert.Equal(["1/1", "1/48", "4/48"], ports.Where(CablingFront.Counts).Select(p => p.Name));
    }

    [Fact]
    public void With_several_links_between_two_switches_each_port_names_its_own_far_end()
    {
        // sw-access hängt mit Trk2 (1/48) am Bündel BAGG1020 von sw-core und mit 1/47 und 1/46 an einzelnen Ports. sw-core meldet,
        // welchen Port von sw-access es an seinen Ports hört; zu 1/46 meldet es nichts.
        var neighbors = new List<DeviceNeighbor>
        {
            new() { NetworkDeviceId = 3, LocalPort = "1/48", NeighborDeviceId = 2, PortId = "Ten-GigabitEthernet1/0/21", Capabilities = LldpCapabilities.Bridge },
            new() { NetworkDeviceId = 3, LocalPort = "1/47", NeighborDeviceId = 2, PortId = "Ten-GigabitEthernet1/0/30", Capabilities = LldpCapabilities.Bridge },
            new() { NetworkDeviceId = 3, LocalPort = "1/46", NeighborDeviceId = 2, PortId = "Ten-GigabitEthernet1/0/31", Capabilities = LldpCapabilities.Bridge },
            new() { NetworkDeviceId = 2, LocalPort = "Ten-GigabitEthernet1/0/30", NeighborDeviceId = 3, PortId = "1/47", Capabilities = LldpCapabilities.Bridge },
            new() { NetworkDeviceId = 2, LocalPort = "Ten-GigabitEthernet1/0/21", NeighborDeviceId = 3, PortId = "1/48", Capabilities = LldpCapabilities.Bridge },
        };
        var ports = new List<DevicePort>
        {
            new() { NetworkDeviceId = 3, Name = "1/46", IfIndex = 46, Up = true },
            new() { NetworkDeviceId = 3, Name = "1/47", IfIndex = 47, Up = true },
            new() { NetworkDeviceId = 3, Name = "1/48", IfIndex = 48, Up = true, Bundle = "Trk2", BundleActive = true },
            new() { NetworkDeviceId = 3, Name = "Trk2", IfIndex = 300, Up = true, Aggregate = true, BundleMode = PortBundleMode.Lacp },
            new() { NetworkDeviceId = 2, Name = "Ten-GigabitEthernet1/0/21", IfIndex = 21, Up = true, Bundle = "BAGG1020", BundleActive = true },
            new() { NetworkDeviceId = 2, Name = "Ten-GigabitEthernet1/0/30", IfIndex = 30, Up = true },
            new() { NetworkDeviceId = 2, Name = "Ten-GigabitEthernet1/0/31", IfIndex = 31, Up = true },
            new() { NetworkDeviceId = 2, Name = "BAGG1020", IfIndex = 1020, Up = true, Aggregate = true, BundleMode = PortBundleMode.Lacp },
        };
        var access = CablingMapBuilder.Build([Device(2, "sw-core"), Device(3, "sw-access")], neighbors, [], [], [], false, ports).Ports
            .Where(p => p.Switch == 3).ToDictionary(p => p.Name, p => p.Neighbor?.Port);

        Assert.Equal("BAGG1020", access["Trk2"]);
        Assert.Equal("Ten-GigabitEthernet1/0/21", access["1/48"]);
        Assert.Equal("Ten-GigabitEthernet1/0/30", access["1/47"]);
        // Ohne passende Meldung der Gegenseite: was sw-core selbst über LLDP sendet.
        Assert.Equal("Ten-GigabitEthernet1/0/31", access["1/46"]);
    }

    [Theory]
    [InlineData("oobm0", true)]
    [InlineData("oobm", true)]
    [InlineData("M-GigabitEthernet0/0/0", true)]
    [InlineData("mgmt", true)]
    [InlineData("Ten-GigabitEthernet1/0/1", false)]
    [InlineData("1/1/1", false)]
    [InlineData("Management VLAN", false)]
    public void Management_ports_by_name(string name, bool management) => Assert.Equal(management, CablingFront.IsManagement(name));

    [Fact]
    public void Without_a_reported_state_a_member_counts_by_its_link()
    {
        static CablingPort Member(bool? active, bool? up) =>
            new(1, "x", CablingPortCategory.Free, true, up, null, null, false, null, [], [], 0, [], null, null, null, Bundle: "Trk3", BundleActive: active);
        Assert.Equal([true, false, true, false, false], new[] { Member(true, false), Member(false, true), Member(null, true), Member(null, false), Member(null, null) }
            .Select(CablingBundles.Carries));
    }

    [Fact]
    public async Task Addresses_on_a_bundle_pass_through_when_its_members_lead_to_a_switch()
    {
        using var db = new TestDb();
        await using (var context = db.CreateDbContext())
        {
            var core = new NetworkDevice { IpAddress = "192.0.2.2", DiscoveredName = "sw-core", DetectedKind = DeviceKind.Switch };
            var access = new NetworkDevice { IpAddress = "192.0.2.3", DiscoveredName = "sw-access", DetectedKind = DeviceKind.Switch };
            context.NetworkDevices.AddRange(core, access);
            await context.SaveChangesAsync();
            context.DeviceNeighbors.Add(new DeviceNeighbor { NetworkDeviceId = access.Id, LocalPort = "1/48", ManagementAddress = "192.0.2.2", Capabilities = LldpCapabilities.Bridge });
            context.DevicePorts.AddRange(
                new DevicePort { NetworkDeviceId = access.Id, Name = "1/48", IfIndex = 48, Bundle = "Trk2", BundleActive = true },
                new DevicePort { NetworkDeviceId = access.Id, Name = "Trk2", IfIndex = 300, Aggregate = true },
                new DevicePort { NetworkDeviceId = access.Id, Name = "1/7", IfIndex = 7 });
            context.DevicePortMacs.AddRange(
                new DevicePortMac { NetworkDeviceId = access.Id, Port = "Trk2", MacAddress = "02:00:5E:00:20:01" },
                new DevicePortMac { NetworkDeviceId = access.Id, Port = "1/7", MacAddress = "02:00:5E:00:07:01" });
            await context.SaveChangesAsync();

            await DeviceService.LinkTopologyAsync(context, CancellationToken.None);
        }

        await using var check = db.CreateDbContext();
        Assert.Equal([("1/7", false), ("Trk2", true)], await check.DevicePortMacs.OrderBy(m => m.Port).Select(m => ValueTuple.Create(m.Port, m.Uplink)).ToListAsync());
    }
}
