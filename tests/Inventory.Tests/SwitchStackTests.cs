using System.Net;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Devices;

namespace Inventory.Tests;

public class SwitchStackTests
{
    internal static (byte, byte[]) Text(string text) => (SnmpValue.OctetString, System.Text.Encoding.UTF8.GetBytes(text));
    internal static (byte, byte[]) Number(long value) => (SnmpValue.Integer, Ber.EncodeInteger(value));

    internal static Dictionary<string, (byte Type, byte[] Data)> Switch(string sysObjectId) => new()
    {
        ["1.3.6.1.2.1.1.1.0"] = Text("Test switch"),
        ["1.3.6.1.2.1.1.2.0"] = (SnmpValue.ObjectId, Ber.EncodeOid(sysObjectId)),
        ["1.3.6.1.2.1.1.5.0"] = Text("sw-stack"),
        ["1.3.6.1.2.1.17.1.2.0"] = Number(52),
    };

    /// <summary>HPE-Stacking mit drei Nummern: 1 Commander, 2 Standby, 3 eingetragen, aber nicht da; 4 ist frei.</summary>
    internal static Dictionary<string, (byte Type, byte[] Data)> Backplane()
    {
        const string members = "1.3.6.1.4.1.11.2.14.11.5.1.69.1.3.1";
        const string ports = "1.3.6.1.4.1.11.2.14.11.5.1.69.1.5.1";
        var table = Switch("1.3.6.1.4.1.11.2.3.7.11.155");
        foreach (var (member, state, priority) in new[] { (1, 3, 255), (2, 4, 192), (3, 1, 128), (4, 0, 0) })
        {
            table[$"{members}.2.{member}"] = Text("JL322A");
            table[$"{members}.3.{member}"] = (SnmpValue.OctetString, [0x02, 0x00, 0x5E, 0x00, 0x00, (byte)member]);
            table[$"{members}.6.{member}"] = Number(priority);
            table[$"{members}.9.{member}"] = Number(state);
            table[$"{members}.10.{member}"] = Text(member == 3 ? "" : "Aruba JL322A 2930M-48G-PoE+ Switch");
            table[$"{members}.14.{member}"] = Text(member == 3 ? "" : $"SG00TEST0{member}");
            table[$"{members}.19.{member}"] = Text(member == 3 ? "" : "WC.16.11.0016");
        }
        // Ein Kabel von 1/1 nach 2/2; an 1/2 und 2/1 hängt nichts (Index Mitglied.Port.Typ, 1 = Backplane).
        foreach (var (member, port, status, neighbor) in new[] { (1, 1, 1, "2.2"), (1, 2, 2, "0"), (2, 1, 2, "0"), (2, 2, 1, "1.1") })
        {
            table[$"{ports}.3.{member}.{port}.1"] = Number(status);
            table[$"{ports}.4.{member}.{port}.1"] = Text(neighbor);
            table[$"{ports}.8.{member}.{port}.1"] = Number(1);
        }
        // Eine Zeile mit Typ 2 (Front-Plane) für Port 1/1 zählt nicht und darf das Backplane-Kabel nicht verdoppeln.
        table[$"{ports}.3.1.1.2"] = Number(1);
        table[$"{ports}.4.1.1.2"] = Text("2.1");
        return table;
    }

    /// <summary>IRF aus drei Comware-Switches im Ring 1 – 3 – 2; IRF-Port 1 von Mitglied 1 hat zwei gebundene Ports.</summary>
    internal static Dictionary<string, (byte Type, byte[] Data)> Irf()
    {
        const string irf = "1.3.6.1.4.1.25506.2.91";
        const string entity = "1.3.6.1.2.1.47.1.1.1.1";
        var table = Switch("1.3.6.1.4.1.25506.11.1.120");
        // Gehäuse 2, 3, 4 sind die Mitglieder 1, 2, 3; das Board 300 von Mitglied 3 ist Master.
        foreach (var (chassis, member, priority, model) in new[] { (2, 1, 32, "HPE 5900AF-48XG-4QSFP+ Switch"), (3, 2, 30, "HPE 5900AF-48XGT-4QSFP+ Switch"), (4, 3, 28, "HPE 5900AF-48XGT-4QSFP+ Switch") })
        {
            table[$"{irf}.2.1.1.{chassis}"] = Number(member);
            table[$"{irf}.2.1.3.{chassis}"] = Number(priority);
            table[$"{entity}.13.{chassis}"] = Text(model);
            table[$"{entity}.11.{chassis}"] = Text($"CN00TEST0{member}");
            table[$"{entity}.10.{chassis}"] = Text("7.1.045, Release 2432P06");
            table[$"{irf}.3.1.1.{member * 100}"] = Number(member == 3 ? 2 : 1);
            table[$"{irf}.3.1.2.{member * 100}"] = Number(member);
        }
        foreach (var (member, port, neighbor) in new[] { (1, 1, 3), (1, 2, 2), (2, 1, 1), (2, 2, 3), (3, 1, 2), (3, 2, 1) })
        {
            table[$"{irf}.4.1.3.{member}.{port}"] = Number(1);
            table[$"{irf}.4.1.4.{member}.{port}"] = Number(neighbor);
        }
        // Gebundene Ports (Index entPhysicalIndex): x/0/52 an IRF-Port 1, x/0/51 an IRF-Port 2, 1/0/50 zusätzlich an IRF-Port 1.
        var index = 500;
        foreach (var (name, port) in new[] { ("FortyGigE1/0/49", 0), ("FortyGigE1/0/50", 1), ("FortyGigE1/0/51", 2), ("FortyGigE1/0/52", 1),
            ("FortyGigE2/0/51", 2), ("FortyGigE2/0/52", 1), ("FortyGigE3/0/51", 2), ("FortyGigE3/0/52", 1) })
        {
            table[$"{irf}.5.1.1.{index}"] = Number(port);
            table[$"{entity}.7.{index}"] = Text(name);
            index++;
        }
        return table;
    }

    [Fact]
    public async Task Backplane_stacks_report_members_and_stacking_ports()
    {
        using var agent = new FakeSnmpAgent("public", Backplane());
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);

        Assert.NotNull(facts);
        Assert.True(facts.StackRead);
        var stack = Assert.IsType<StackFacts>(facts.Stack);
        Assert.Equal(StackKind.Backplane, stack.Kind);
        Assert.Equal(
            [new StackMemberFacts(1, StackRole.Master, "Aruba JL322A 2930M-48G-PoE+ Switch", "SG00TEST01", "WC.16.11.0016", "02:00:5E:00:00:01", 255),
             new StackMemberFacts(2, StackRole.Standby, "Aruba JL322A 2930M-48G-PoE+ Switch", "SG00TEST02", "WC.16.11.0016", "02:00:5E:00:00:02", 192),
             new StackMemberFacts(3, StackRole.Missing, "JL322A", null, null, "02:00:5E:00:00:03", 128)],
            stack.Members);
        Assert.Equal(
            [new StackPortFacts(1, 1, true, 2, 2, null), new StackPortFacts(1, 2, false, null, null, null),
             new StackPortFacts(2, 1, false, null, null, null), new StackPortFacts(2, 2, true, 1, 1, null)],
            stack.Ports);
    }

    [Fact]
    public async Task The_snmp_engine_id_is_read_as_hex_and_empty_ids_are_left_out()
    {
        var table = new Dictionary<string, (byte, byte[])>
        {
            ["1.3.6.1.2.1.1.1.0"] = Text("M5800"),
            ["1.3.6.1.2.1.1.2.0"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.4.1.3097.1.5.91")),
            ["1.3.6.1.6.3.10.2.1.1.0"] = (SnmpValue.OctetString, [0x80, 0x00, 0x0C, 0x19, 0x04, 0x41, 0x42]),
        };
        using (var agent = new FakeSnmpAgent("public", table))
        {
            var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);
            Assert.Equal("80000C19044142", facts?.EngineId);
        }
        // Zu kurz oder nur Nullen: sagt nichts über das Gerät.
        Assert.Null(SnmpCollector.EngineIdHex(new SnmpValue("x", SnmpValue.OctetString, [0x80, 0x00, 0x0C, 0x19])));
        Assert.Null(SnmpCollector.EngineIdHex(new SnmpValue("x", SnmpValue.OctetString, new byte[12])));
        Assert.Null(SnmpCollector.EngineIdHex(new SnmpValue("x", SnmpValue.NoSuchObject, [])));
        Assert.Null(SnmpCollector.EngineIdHex(null));
    }

    [Fact]
    public async Task A_switch_reporting_no_bridge_ports_is_read_from_its_bridge_port_table()
    {
        // HPE 5710 (Comware 7.1.070 R2612): dot1dBaseNumPorts = 0, die Bridge-Port-Tabelle ist aber gefüllt.
        var table = Irf();
        table["1.3.6.1.2.1.17.1.2.0"] = Number(0);
        foreach (var port in new[] { 1, 2, 3 })
            table[$"1.3.6.1.2.1.17.1.4.1.2.{port}"] = Number(port);
        using (var agent = new FakeSnmpAgent("public", table))
        {
            var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);
            Assert.Equal(3, facts!.BridgePorts);
            Assert.True(facts.StackRead);
            Assert.Equal(3, Assert.IsType<StackFacts>(facts.Stack).Members.Count);
        }

        // Ohne Bridge-Port-Tabelle bleibt es bei 0: kein Switch, kein Stack.
        foreach (var port in new[] { 1, 2, 3 })
            table.Remove($"1.3.6.1.2.1.17.1.4.1.2.{port}");
        using (var agent = new FakeSnmpAgent("public", table))
        {
            var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);
            Assert.Equal(0, facts!.BridgePorts);
            Assert.Null(facts.Stack);
        }
    }

    [Fact]
    public async Task Irf_reports_members_roles_and_the_ports_bound_to_irf_ports()
    {
        using var agent = new FakeSnmpAgent("public", Irf());
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);

        Assert.NotNull(facts);
        var stack = Assert.IsType<StackFacts>(facts.Stack);
        Assert.Equal(StackKind.Irf, stack.Kind);
        Assert.Equal(
            [new StackMemberFacts(1, StackRole.Standby, "HPE 5900AF-48XG-4QSFP+ Switch", "CN00TEST01", "7.1.045, Release 2432P06", null, 32),
             new StackMemberFacts(2, StackRole.Standby, "HPE 5900AF-48XGT-4QSFP+ Switch", "CN00TEST02", "7.1.045, Release 2432P06", null, 30),
             new StackMemberFacts(3, StackRole.Master, "HPE 5900AF-48XGT-4QSFP+ Switch", "CN00TEST03", "7.1.045, Release 2432P06", null, 28)],
            stack.Members);
        Assert.Equal(
            [new StackPortFacts(1, 1, true, 3, null, "FortyGigE1/0/50,FortyGigE1/0/52"), new StackPortFacts(1, 2, true, 2, null, "FortyGigE1/0/51"),
             new StackPortFacts(2, 1, true, 1, null, "FortyGigE2/0/52"), new StackPortFacts(2, 2, true, 3, null, "FortyGigE2/0/51"),
             new StackPortFacts(3, 1, true, 2, null, "FortyGigE3/0/52"), new StackPortFacts(3, 2, true, 1, null, "FortyGigE3/0/51")],
            stack.Ports);
    }

    [Fact]
    public async Task A_stack_is_kept_when_its_tables_do_not_come_complete()
    {
        // Hängt der Switch bei den Stacking-Ports, gilt der Stack als nicht gelesen: das Gespeicherte bleibt.
        using var hanging = new FakeSnmpAgent("public", Backplane(), dropBelow: "1.3.6.1.4.1.11.2.14.11.5.1.69.1.5.1");
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, hanging.Port);
        Assert.Equal((false, null), (facts?.StackRead, facts?.Stack));

        using var noBindings = new FakeSnmpAgent("public", Irf(), dropBelow: "1.3.6.1.4.1.25506.2.91.5.1.1");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, noBindings.Port);
        Assert.Equal((false, null), (facts?.StackRead, facts?.Stack));

        // Ein einzelner Switch ohne Stack-Tabelle ist gelesen, aber kein Stack: ein früher gespeicherter fällt weg.
        using var single = new FakeSnmpAgent("public", Switch("1.3.6.1.4.1.11.2.3.7.11.181"));
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, single.Port);
        Assert.Equal((true, null), (facts?.StackRead, facts?.Stack));
    }

    [Fact]
    public void Irf_port_names_name_their_member() =>
        Assert.Equal([3, 12, null], new[] { "FortyGigE3/0/51", "Ten-GigabitEthernet12/0/1", "Bridge-Aggregation1" }.Select(SnmpCollector.IrfMember));

    private static StackMember Member(int number, StackRole role = StackRole.Member) => new() { Number = number, Role = role };

    private static StackPort Port(int member, int port, int? to, int? toPort = null, bool up = true) =>
        new() { Member = member, Port = port, Up = up, NeighborMember = to, NeighborPort = toPort };

    private static string Describe(SwitchStack stack) =>
        string.Join(" ", stack.Cables.Select(c => $"{c.From.Member}/{c.From.Port}-{(c.ToMember is { } to ? $"{to}/{c.ToPort?.ToString() ?? "?"}" : "none")}{(c.Up ? "" : "!")}"));

    [Fact]
    public void Irf_cables_join_irf_port_1_with_irf_port_2()
    {
        // Ring 1 – 3 – 4 – 2 aus vier Comware-Switches: der Switch nennt nur das Mitglied am anderen Ende.
        var stack = SwitchStacks.Build(StackKind.Irf, [Member(1, StackRole.Master), Member(2), Member(3), Member(4)],
            [Port(1, 1, 3), Port(1, 2, 2), Port(2, 1, 1), Port(2, 2, 4), Port(3, 1, 4), Port(3, 2, 1), Port(4, 1, 2), Port(4, 2, 3)]);
        Assert.Equal("1/1-3/2 1/2-2/1 2/2-4/1 3/1-4/2", Describe(stack));
        Assert.Equal(StackShape.Ring, stack.Shape);

        // Zwei Mitglieder mit zwei Kabeln: beide Ports nennen dasselbe Mitglied, gepaart wird 1 mit 2.
        var pair = SwitchStacks.Build(StackKind.Irf, [Member(1), Member(2)], [Port(1, 1, 2), Port(1, 2, 2), Port(2, 1, 1), Port(2, 2, 1)]);
        Assert.Equal("1/1-2/2 1/2-2/1", Describe(pair));
        Assert.Equal(StackShape.Ring, pair.Shape);
    }

    [Fact]
    public void A_pulled_cable_turns_the_ring_into_a_chain()
    {
        // Ring aus vier HPE-Switches, das Kabel zwischen 4/2 und 1/2 ist gezogen.
        var stack = SwitchStacks.Build(StackKind.Backplane, [Member(1, StackRole.Master), Member(2, StackRole.Standby), Member(3), Member(4)],
            [Port(1, 1, 2, 1), Port(1, 2, null, up: false), Port(2, 1, 1, 1), Port(2, 2, 3, 1), Port(3, 1, 2, 2), Port(3, 2, 4, 1), Port(4, 1, 3, 2), Port(4, 2, null, up: false)]);
        Assert.Equal("1/1-2/1 1/2-none! 2/2-3/1 3/2-4/1 4/2-none!", Describe(stack));
        Assert.Equal(StackShape.Chain, stack.Shape);

        // Fehlt ein Mitglied ganz, zählen nur die vorhandenen: zwei mit einem Kabel sind eine Kette.
        var missing = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3, StackRole.Missing)],
            [Port(1, 1, 2, 2), Port(2, 2, 1, 1), Port(1, 2, null, up: false), Port(2, 1, null, up: false)]);
        Assert.Equal(StackShape.Chain, missing.Shape);

        // Ein Mitglied ohne Kabel mit Link: der Stack ist geteilt.
        var split = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3)], [Port(1, 1, 2, 2), Port(2, 2, 1, 1), Port(3, 1, 2, 1, up: false)]);
        Assert.Equal(StackShape.Split, split.Shape);
    }

    [Fact]
    public void A_port_that_does_not_point_back_is_not_paired()
    {
        // 1/1 nennt 2/1, aber 2/1 nennt 3/2 (veraltete Tabelle): kein Kabel zwischen 1 und 2, und es zählt nicht als verbunden.
        var stack = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3)],
            [Port(1, 1, 2, 1), Port(2, 1, 3, 2), Port(3, 2, 2, 1), Port(2, 2, 3, 1), Port(3, 1, 2, 2)]);
        var disputed = stack.Cables[0];
        Assert.Equal((1, 1, 2, 1, true, false), (disputed.From.Member, disputed.From.Port, disputed.ToMember!.Value, disputed.ToPort!.Value, disputed.Disputed, disputed.Up));
        Assert.Null(disputed.To);
        Assert.Equal("1/1-2/1! 2/1-3/2 2/2-3/1", Describe(stack));
        Assert.Equal(StackShape.Split, stack.Shape);

        // Fehlt das andere Mitglied in der Tabelle ganz, widerspricht niemand: das Kabel zählt, wie der Port es meldet.
        var unknown = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2)], [Port(1, 1, 2, 1)]);
        Assert.Equal((false, true), (unknown.Cables[0].Disputed, unknown.Cables[0].Up));

        // IRF: das andere Mitglied meldet Ports, aber keiner nennt Mitglied 1.
        var irf = SwitchStacks.Build(StackKind.Irf, [Member(1), Member(2), Member(3)], [Port(1, 1, 2), Port(2, 1, 3), Port(2, 2, 3), Port(3, 1, 2), Port(3, 2, 2)]);
        Assert.True(irf.Cables[0].Disputed);

        // IRF: nur der gleichnamige Port am anderen Ende nennt Mitglied 1. IRF-Port 1 gehört an IRF-Port 2, also kein Kabel.
        var same = SwitchStacks.Build(StackKind.Irf, [Member(1), Member(2)], [Port(1, 1, 2), Port(2, 1, 1), Port(1, 2, null, up: false), Port(2, 2, null, up: false)]);
        Assert.Equal("1/1-2/?! 1/2-none! 2/1-1/?! 2/2-none!", Describe(same));
        Assert.Equal(StackShape.Split, same.Shape);
    }

    [Fact]
    public void More_cables_than_a_ring_count_as_mesh_unless_one_cable_holds_it_together()
    {
        // Ring 1–2–3–4 mit einer Diagonale 1–3: kein einzelnes Kabel teilt den Stack.
        var mesh = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3), Member(4)],
            [Port(1, 1, 2, 1), Port(2, 1, 1, 1), Port(2, 2, 3, 1), Port(3, 1, 2, 2), Port(3, 2, 4, 1), Port(4, 1, 3, 2), Port(4, 2, 1, 2), Port(1, 2, 4, 2),
             Port(1, 3, 3, 3), Port(3, 3, 1, 3)]);
        Assert.Equal(StackShape.Mesh, mesh.Shape);

        // Zwei Dreiecke, verbunden über ein einziges Kabel 3–4: fällt es aus, zerfällt der Stack.
        var bridged = SwitchStacks.Build(StackKind.Backplane, [.. Enumerable.Range(1, 6).Select(n => Member(n))],
            [Port(1, 1, 2, 1), Port(2, 1, 1, 1), Port(2, 2, 3, 1), Port(3, 1, 2, 2), Port(3, 2, 1, 2), Port(1, 2, 3, 2), Port(3, 3, 4, 3), Port(4, 3, 3, 3),
             Port(4, 1, 5, 1), Port(5, 1, 4, 1), Port(5, 2, 6, 1), Port(6, 1, 5, 2), Port(6, 2, 4, 2), Port(4, 2, 6, 2)]);
        Assert.Equal(StackShape.Chain, bridged.Shape);
    }

    [Fact]
    public async Task A_scan_replaces_the_stored_stack_only_when_it_read_the_tables()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        DeviceObservation Scan(bool read, StackFacts? stack) => new()
        {
            IpAddress = "10.0.0.9", PingReply = true,
            Snmp = new SnmpFacts { SysDescr = "HPE Comware Platform Software", BridgePorts = 52, StackRead = read, Stack = stack },
        };
        var irf = new StackFacts(StackKind.Irf,
            [new(1, StackRole.Master, "HPE 5900AF-48XG-4QSFP+ Switch", "CN00TEST01", null, null, 32), new(2, StackRole.Standby, "HPE 5900AF-48XGT-4QSFP+ Switch", "CN00TEST02", null, null, 30)],
            [new(1, 1, true, 2, null, "FortyGigE1/0/52"), new(1, 2, true, 2, null, "FortyGigE1/0/51"), new(2, 1, true, 1, null, "FortyGigE2/0/52"), new(2, 2, true, 1, null, "FortyGigE2/0/51")]);

        await service.StoreAsync(null, [Scan(true, irf)], default);
        var id = Assert.Single(await service.ListAsync()).Id;
        var stack = Assert.IsType<SwitchStack>(await service.StackAsync(id));
        Assert.Equal((StackKind.Irf, StackShape.Ring), (stack.Kind, stack.Shape));
        Assert.Equal(["HPE 5900AF-48XG-4QSFP+ Switch", "HPE 5900AF-48XGT-4QSFP+ Switch"], stack.Members.Select(m => m.Model));
        Assert.Equal("1/1-2/2 1/2-2/1", Describe(stack));
        Assert.Equal("FortyGigE2/0/51", stack.Cables[0].To?.Interfaces);

        // Nicht gelesen: der Stack bleibt. Gelesen und keiner: er fällt weg.
        await service.StoreAsync(null, [Scan(false, null)], default);
        Assert.NotNull(await service.StackAsync(id));
        await service.StoreAsync(null, [Scan(true, null)], default);
        Assert.Null(await service.StackAsync(id));
        Assert.Equal(StackKind.None, (await service.GetAsync(id))!.StackKind);
    }
}
