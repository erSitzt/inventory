using Inventory.Core;
using Inventory.Core.Model;

namespace Inventory.Tests;

/// <summary>Was an jedem Port eines Switches hängt, und die Suche, wo ein Rechner, Gerät oder eine Adresse angeschlossen ist.</summary>
public class CablingPortsTests
{
    private static CablingDevice Device(int id, string name, DeviceKind kind, string? mac = null) =>
        new(id, name, kind, $"192.0.2.{id}", mac, null, true, true, 1, null, null);

    private static DeviceNeighbor Lldp(int device, string port, int? neighbor = null, LldpCapabilities capabilities = LldpCapabilities.Bridge, string? name = null,
        string? chassis = null, string? portId = null, string? description = null) =>
        new() { NetworkDeviceId = device, LocalPort = port, NeighborDeviceId = neighbor, Capabilities = capabilities, SystemName = name, ChassisId = chassis,
            PortId = portId, PortDescription = description };

    private static DevicePortMac Mac(int device, string port, string mac, int count = 1, int? vlan = null, bool uplink = false) =>
        new() { NetworkDeviceId = device, Port = port, MacAddress = mac, PortMacCount = count, Vlan = vlan, Uplink = uplink };

    /// <summary>
    /// fw-01 ← sw-01 (Port 28) ← sw-02 (Port 25 ↔ 25). An sw-02: pc-0210 (3), Drucker (5), Telefon mit pc-0147 (7), sechs fremde Adressen (12),
    /// eine fremde (19), ein Switch außerhalb des Inventars (24). An sw-01 Port 3 der Hyper-V-Host hv-01 mit vm-app und der VM vm-test ohne Host.
    /// </summary>
    private static CablingMap Network(IReadOnlySet<string>? hidden = null, bool blindSwitch = false, bool silentSwitch = false)
    {
        var devices = new List<CablingDevice>
        {
            Device(1, "fw-01", DeviceKind.Firewall), Device(2, "sw-01", DeviceKind.Switch), Device(3, "sw-02", DeviceKind.Switch),
            Device(5, "prn-02", DeviceKind.Printer, "02:00:5E:00:05:05"),
        };
        // Ein Switch mit Portliste, aber ohne MAC-Tabelle.
        if (blindSwitch)
            devices.Add(Device(6, "sw-03", DeviceKind.Switch));
        // Ein Switch, der nicht mehr auf SNMP antwortet.
        if (silentSwitch)
            devices.Add(Device(7, "sw-04", DeviceKind.Switch) with { SnmpSilent = true });
        var neighbors = new List<DeviceNeighbor>
        {
            Lldp(2, "25", 3), Lldp(3, "25", 2), Lldp(2, "28", 1, LldpCapabilities.Router, description: "internal1"),
            Lldp(3, "7", capabilities: LldpCapabilities.Telephone | LldpCapabilities.Bridge, name: "phone-07", chassis: "02:00:5E:00:07:07"),
            Lldp(3, "24", name: "sw-store", chassis: "02:00:5E:00:24:24", portId: "48"),
        };
        var macs = new List<DevicePortMac>
        {
            Mac(3, "3", "02:00:5E:00:01:02", 1, 20), Mac(3, "5", "02:00:5E:00:05:05", 1, 20),
            Mac(3, "7", "02:00:5E:00:07:07", 2, 10), Mac(3, "7", "02:00:5E:00:01:47", 2, 10),
            Mac(3, "19", "02:00:5E:00:19:19", 1, 20),
            Mac(2, "3", "02:00:5E:00:40:40", 3, 30), Mac(2, "3", "02:00:5E:00:40:41", 3, 30), Mac(2, "3", "02:00:5E:00:40:42", 3, 30),
            Mac(2, "25", "02:00:5E:00:01:02", 9, 20, uplink: true), Mac(2, "25", "02:00:5E:00:05:05", 9, 20, uplink: true),
            Mac(3, "25", "02:00:5E:00:40:40", 3, 30, uplink: true),
        };
        macs.AddRange(Enumerable.Range(1, 6).Select(i => Mac(3, "12", $"02:00:5E:00:12:0{i}", 6, 20)));
        var computers = new List<CablingComputer>
        {
            new(10, "pc-0210", true, ChassisKind.Desktop, ["02:00:5E:00:01:02"], false, null, "192.0.2.210"),
            new(11, "pc-0147", true, ChassisKind.Desktop, ["02:00:5E:00:01:47"], false, null, "192.0.2.147"),
            new(12, "nb-away", false, ChassisKind.Laptop, ["02:00:5E:00:99:99"], false, null),
            new(40, "hv-01", true, ChassisKind.Server, ["02:00:5E:00:40:40"], false, null),
            new(41, "vm-app", true, ChassisKind.VirtualMachine, ["02:00:5E:00:40:41"], true, "c40"),
            new(42, "vm-test", true, ChassisKind.VirtualMachine, ["02:00:5E:00:40:42"], true, null),
        };
        var hosts = new List<CablingHost> { new("c40", "hv-01", null, "computers/40", [new CablingVm("vm-app", 41, true), new CablingVm("vm-lab", null, false)], 40) };
        var ports = Enumerable.Range(1, 26).Select(n => new DevicePort
        {
            NetworkDeviceId = 3, Name = n.ToString(System.Globalization.CultureInfo.InvariantCulture), IfIndex = n, Up = n is 3 or 5 or 7 or 12 or 19 or 24 or 25,
            SpeedMbps = n == 25 ? 10000 : 1000, Alias = n == 25 ? "Uplink sw-01" : null,
        }).ToList();
        if (blindSwitch)
            ports.AddRange(Enumerable.Range(1, 8).Select(n => new DevicePort { NetworkDeviceId = 6, Name = n.ToString(System.Globalization.CultureInfo.InvariantCulture), IfIndex = n }));
        return CablingMapBuilder.Build(devices, neighbors, macs, computers, hosts, false, ports, hidden);
    }

    [Fact]
    public void Each_port_of_a_switch_says_what_is_connected()
    {
        var map = Network();
        var ports = map.Ports.Where(p => p.Switch == 3).ToDictionary(p => p.Name);

        Assert.Equal(26, ports.Count);
        Assert.Equal((CablingPortCategory.Free, true, false, null), (ports["1"].Category, ports["1"].Listed, ports["1"].Up, ports["1"].Title));
        Assert.Equal((CablingPortCategory.Computer, "pc-0210", "computers/10", "pc:3"), (ports["3"].Category, ports["3"].Title, ports["3"].Href, ports["3"].Node));
        Assert.Equal((CablingPortCategory.Device, "prn-02", "d5"), (ports["5"].Category, ports["5"].Title, ports["5"].Node));
        Assert.Equal((CablingPortCategory.Phone, "phone-07"), (ports["7"].Category, ports["7"].Title));
        Assert.Equal(["pc-0147"], ports["7"].Others);
        Assert.Equal(("pc-0147", CablingOwner.Computer), (ports["7"].Macs[0].Name, ports["7"].Macs[0].Kind));
        Assert.Equal(CablingOwner.Neighbor, ports["7"].Macs[1].Kind);
        Assert.Equal((CablingPortCategory.Many, 6, 0), (ports["12"].Category, ports["12"].Macs.Count, ports["12"].Transit));
        Assert.Equal((CablingPortCategory.Unknown, null), (ports["19"].Category, ports["19"].Title));
        Assert.Equal(CablingOwner.Unknown, Assert.Single(ports["19"].Macs).Kind);
        // Ein Switch außerhalb des Inventars: sein Name und Port, ohne die Adressen dahinter einzeln.
        Assert.Equal((CablingPortCategory.Unknown, "sw-store", false, "48"), (ports["24"].Category, ports["24"].Title, ports["24"].Neighbor!.Known, ports["24"].Neighbor!.Port));
        Assert.NotNull(ports["24"].Node);
        // Der Uplink: Nachbar mit seinem Port, die Adressen ziehen nur durch.
        var uplink = ports["25"];
        Assert.Equal((CablingPortCategory.Uplink, "sw-01", "25", "d2"), (uplink.Category, uplink.Title, uplink.Neighbor!.Port, uplink.Node));
        Assert.Equal((0, 1, 10000, "Uplink sw-01"), (uplink.Macs.Count, uplink.Transit, uplink.SpeedMbps, uplink.Alias));

        // An sw-01 hängt der Host mit seinen VMs, auch der ohne bekannten Host, die dort vermutlich läuft.
        var host = Assert.Single(map.Ports, p => p.Switch == 2 && p.Name == "3");
        Assert.Equal((CablingPortCategory.Host, "hv-01", "h:c40", false), (host.Category, host.Title, host.Node, host.Listed));
        Assert.Equal([("hv-01", CablingOwner.Host, null, false), ("vm-app", CablingOwner.Vm, "hv-01", false), ("vm-test", CablingOwner.Vm, "hv-01", true)],
            host.Macs.Select(m => (m.Name, m.Kind, m.Detail, m.Guess)));
        Assert.Equal(CablingPortCategory.Uplink, Assert.Single(map.Ports, p => p.Switch == 2 && p.Name == "28").Category);
    }

    [Fact]
    public void Computers_the_user_may_not_see_stay_nameless()
    {
        var map = Network(new HashSet<string>(["02:00:5E:00:19:19"]));
        var port = Assert.Single(map.Ports, p => p.Switch == 3 && p.Name == "19");
        Assert.Equal((CablingPortCategory.Computer, null), (port.Category, port.Title));
        Assert.Equal((CablingOwner.Hidden, null), (port.Macs[0].Kind, port.Macs[0].Name));

        // Die Suche nach seiner Adresse nennt den Port, aber nicht "gehört zu nichts im Inventar".
        var trace = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "02-00-5e-00-19-19")));
        Assert.Equal(CablingOwner.Hidden, trace.Target.Kind);
        Assert.Equal((CablingTraceCode.HiddenMac, CablingTraceCode.MacSeen), (trace.Answer.Code, trace.Proofs[0].Code));
        Assert.Equal(["02:00:5E:00:19:19", "sw-02", "19"], trace.Answer.Args);
    }

    [Fact]
    public void The_path_of_a_computer_behind_a_phone_leads_up_to_the_firewall()
    {
        var map = Network();
        var target = Assert.Single(CablingPaths.Find(map, "pc-0147"));
        Assert.Equal(target, Assert.Single(CablingPaths.Find(map, "192.0.2.147")));
        Assert.Equal(target, Assert.Single(CablingPaths.Find(map, "02-00-5e-00-01-47")));

        var trace = CablingPaths.Trace(map, target);
        Assert.True(trace.Found);
        Assert.Equal(["pc-0147", "phone-07", "sw-02", "sw-01", "fw-01"], trace.Hops.Select(h => h.Name));
        Assert.Equal([("via", null, null), ("lldp", null, "7"), ("lldp", "25", "25"), ("lldp", "28", "internal1")],
            trace.Links.Select(l => (l.How, l.LowerPort, l.UpperPort)));
        Assert.Equal(CablingTraceCode.AtPort, trace.Answer.Code);
        Assert.Equal(["pc-0147", "sw-02", "7", "10", "phone-07", nameof(DeviceKind.Phone)], trace.Answer.Args);
        Assert.Equal([CablingTraceCode.MacLearned, CablingTraceCode.Via, CablingTraceCode.LinkLldp, CablingTraceCode.LinkLldp], trace.Proofs.Select(p => p.Code));
        Assert.Equal(["sw-02", "02:00:5E:00:01:47", "pc-0147", "7", "10"], trace.Proofs[0].Args);
        Assert.Equal(["sw-01", "28", "fw-01", "internal1"], trace.Proofs[3].Args);
    }

    [Fact]
    public void Virtual_machines_lead_over_their_host_and_a_guessed_host_is_marked()
    {
        var map = Network();
        var app = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "vm-app")));
        Assert.Equal(["vm-app", "hv-01", "sw-01", "fw-01"], app.Hops.Select(h => h.Name));
        Assert.Equal(("vm", "mac", "3"), (app.Links[0].How, app.Links[1].How, app.Links[1].UpperPort));
        Assert.Equal(CablingTraceCode.OnHost, app.Answer.Code);
        Assert.Equal(["vm-app", "hv-01", "sw-01", "3"], app.Answer.Args);
        Assert.Equal([CablingTraceCode.HostReports, CablingTraceCode.MacLearned, CablingTraceCode.LinkLldp], app.Proofs.Select(p => p.Code));

        var test = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "vm-test")));
        Assert.Equal((CablingTraceCode.GuessedHost, "guess", true), (test.Answer.Code, test.Links[0].How, test.Hops[1].Guess));

        // Eine VM ohne Inventar steht nur unter ihrem Host, der Weg führt über ihn.
        var lab = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "vm-lab")));
        Assert.Equal((true, CablingTraceCode.OnHost), (lab.Found, lab.Answer.Code));
        Assert.Equal(["hv-01", "sw-01", "3"], lab.Answer.Args.Skip(1));

        // Der Host selbst.
        var host = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "hv-01")));
        Assert.Equal((CablingTraceCode.AtPort, CablingTraceCode.HostPort), (host.Answer.Code, host.Proofs[0].Code));
    }

    [Fact]
    public void Devices_addresses_and_switches_are_found_too()
    {
        var map = Network();
        var printer = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "prn")));
        Assert.Equal(["prn-02", "sw-02", "sw-01", "fw-01"], printer.Hops.Select(h => h.Name));
        Assert.Equal(["prn-02", "sw-02", "5", "20", "", ""], printer.Answer.Args);

        // Eine Adresse, die zu nichts im Inventar gehört.
        var stranger = Assert.Single(CablingPaths.Find(map, "02:00:5E:00:19:19"));
        var trace = CablingPaths.Trace(map, stranger);
        Assert.Equal((CablingTraceCode.UnknownMac, CablingTraceCode.MacOnly), (trace.Answer.Code, trace.Proofs[0].Code));
        Assert.Equal(["02:00:5E:00:19:19", "sw-02", "19"], trace.Answer.Args);

        // Ein Switch: der Weg nach oben; die Firewall ist die Wurzel.
        var sw = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "sw-02")));
        Assert.Equal((CablingTraceCode.Infrastructure, 3), (sw.Answer.Code, sw.Hops.Count));
        Assert.Equal(["sw-02", "fw-01", "2"], sw.Answer.Args);
        Assert.Equal(CablingTraceCode.Root, CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "fw-01"))).Answer.Code);
        // Der Switch außerhalb des Inventars hängt per LLDP an sw-02.
        var store = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "sw-store")));
        Assert.Equal(["sw-store", "sw-02", "24"], store.Answer.Args);
        Assert.Equal(("lldp", "48", "24"), (store.Links[0].How, store.Links[0].LowerPort, store.Links[0].UpperPort));
    }

    [Theory]
    [InlineData(28, true, "0+12/2 12+12/2 24+4/2a")]
    [InlineData(52, true, "0+12/2 12+12/2 24+12/2 36+12/2 48+4/2a")]
    [InlineData(10, true, "0+4/1 4+4/1 8+2/1a")]
    [InlineData(26, true, "0+12/2 12+12/2 24+2/1a")]
    [InlineData(24, true, "0+12/2 12+12/2")]
    [InlineData(16, true, "0+8/2 8+8/2")]
    [InlineData(32, true, "0+12/2 12+12/2 24+8/2")]
    [InlineData(8, true, "0+4/1 4+4/1")]
    [InlineData(4, true, "0+4/2")]
    [InlineData(30, false, "0+12/1 12+12/1 24+6/1")]
    public void Ports_lie_like_on_the_front_of_the_switch(int count, bool front, string expected)
    {
        // Start+Anzahl/Reihen, "a" = abgesetzt (Uplink-Ports).
        Assert.Equal(expected, string.Join(" ", CablingFront.Sections(count, front)
            .Select(s => $"{s.Start}+{s.Count}/{(s.TwoRows ? 2 : 1)}{(s.Apart ? "a" : "")}")));
    }

    [Theory]
    [InlineData("GigabitEthernet1/0/24", "GigabitEthernet1/0/", "24", "")]
    [InlineData("Trk1", "Trk", "1", "")]
    [InlineData("Port  1", "Port  ", "1", "")]
    [InlineData("Port: 42 Gigabit - Level", "Port: ", "42", " Gigabit - Level")]
    [InlineData("Port 3 - 1000Base-T", "Port ", "3", " - 1000Base-T")]
    [InlineData("mgmt", "mgmt", "", "")]
    public void The_port_number_is_found_also_with_text_after_it(string name, string prefix, string number, string suffix) =>
        Assert.Equal(new CablingPortName(prefix, number, suffix), CablingFront.Split(name));

    [Theory]
    [InlineData("Port: 7 Gigabit - Level", "7 Gigabit - Level")]
    [InlineData("Port  1", "1")]
    [InlineData("port1", "1")]
    [InlineData("Port-channel1", "Port-channel1")]
    [InlineData("GigabitEthernet1/0/24", "GigabitEthernet1/0/24")]
    [InlineData("Port", "Port")]
    public void Texts_that_say_port_themselves_get_the_name_without_its_own_port(string name, string expected) =>
        Assert.Equal(expected, CablingFront.WithoutPortWord(name));

    [Fact]
    public void Only_ports_numbered_without_gaps_lie_like_the_front()
    {
        Assert.True(CablingFront.Consecutive([.. Enumerable.Range(1, 28).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))]));
        Assert.True(CablingFront.Consecutive(["49", "50", "51", "52"]));
        // Lücke (kein Port 9), Beginn mit einer geraden Nummer, keine Zahl.
        Assert.False(CablingFront.Consecutive(["1", "2", "3", "4", "5", "6", "7", "8", "10", "11"]));
        Assert.False(CablingFront.Consecutive(["2", "3", "4", "5"]));
        Assert.False(CablingFront.Consecutive(["1", "x2"]));
        Assert.False(CablingFront.Consecutive([]));
    }

    [Fact]
    public void Without_a_port_the_search_gives_reasons()
    {
        var map = Network(blindSwitch: true);
        var trace = CablingPaths.Trace(map, Assert.Single(CablingPaths.Find(map, "nb-away")));
        Assert.False(trace.Found);
        Assert.Equal(CablingTraceCode.Missing, trace.Answer.Code);
        Assert.Equal([CablingTraceCode.Offline, CablingTraceCode.NotLearned, CablingTraceCode.Unmanaged, CablingTraceCode.OutsideNeighbor,
            CablingTraceCode.NoMacTable], trace.Hints.Select(h => h.Code));
        // Gezählt werden nur die Switches mit MAC-Tabelle, nicht sw-03 mit bloßer Portliste.
        Assert.Equal("2", trace.Hints[1].Args[1]);
        Assert.Equal(["sw-03"], trace.Hints[4].Args);
        // Ein verstummter Switch kommt als eigener Hinweis dazu: Seine Tabelle fehlt auch.
        var silent = Network(blindSwitch: true, silentSwitch: true);
        var hints = CablingPaths.Trace(silent, Assert.Single(CablingPaths.Find(silent, "nb-away"))).Hints;
        Assert.Equal(CablingTraceCode.SnmpSilent, hints[^1].Code);
        Assert.Equal(["sw-04"], hints[^1].Args);
        Assert.Equal(["sw-02", "12", "6"], trace.Hints[2].Args);
        Assert.Equal(["sw-store", "sw-02", "24"], trace.Hints[3].Args);
        Assert.Empty(CablingPaths.Find(map, "x"));
        Assert.Empty(CablingPaths.Find(map, "no-such-name"));
    }

    [Fact]
    public void The_lanes_of_a_cage_count_only_once_it_is_split_and_empty_aggregations_stay_out()
    {
        static CablingPort Port(string name, string category = CablingPortCategory.Free, bool? up = false) =>
            new(1, name, category, true, up, null, null, false, null, [], [], 0, [], null, null, null);
        // 1/1/49 nicht aufgeteilt (AOS-CX meldet die Lanes trotzdem), 1/1/50 aufgeteilt mit einer belegten Lane, 1/1/51 nur mit Link,
        // und Comware nennt einen aufgeteilten Käfig nur mit den Lanes: Die zählen, auch frei.
        CablingPort[] ports =
        [
            Port("1/1/49"), Port("1/1/49:1"), Port("1/1/49:2"),
            Port("1/1/50"), Port("1/1/50:1", CablingPortCategory.Computer, true), Port("1/1/50:2"),
            Port("1/1/51"), Port("1/1/51:1", up: true), Port("1/1/51:2"),
            // 1/1/52 aufgeteilt, seine Lane steckt in einem Bündel und hat gerade keinen Link.
            Port("1/1/52"), Port("1/1/52:1") with { Bundle = "lag2" }, Port("1/1/52:2"),
            Port("Ten-GigabitEthernet1/0/50:1"), Port("Ten-GigabitEthernet1/0/50:2"),
            Port("mgmt"), Port("lag1") with { Aggregate = true },
            // FASTPATH führt jedes mögliche Bündel; eins mit Mitglied, eins mit Link und eins mit Adressen bleiben.
            Port("3/1") with { Aggregate = true }, Port("3/2") with { Aggregate = true }, Port("0/1") with { Bundle = "3/2" },
            Port("3/3", up: true) with { Aggregate = true }, Port("3/4", CablingPortCategory.Many) with { Aggregate = true },
        ];

        // Ein aufgeteilter Käfig zählt nicht neben seinen Lanes.
        Assert.Equal(["1/1/49:1", "1/1/49:2", "1/1/50", "1/1/51", "1/1/52", "3/1", "lag1"], CablingFront.Idle(ports).Order());
        Assert.Equal(["1/1/49", "1/1/50:1", "1/1/50:2", "1/1/51:1", "1/1/51:2", "1/1/52:1", "1/1/52:2", "Ten-GigabitEthernet1/0/50:1", "Ten-GigabitEthernet1/0/50:2", "0/1"],
            CablingFront.Countable(ports).Select(p => p.Name));
        Assert.Equal(("1/1/49", null), (CablingFront.CageOf("1/1/49:4"), CablingFront.CageOf("1/1/49")));
    }
}
