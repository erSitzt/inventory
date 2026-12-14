using System.Text.Json;
using System.Text.Json.Nodes;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;

namespace Inventory.Tests;

/// <summary>Stacks in der Port-Ansicht: Reihenfolge der Mitglieder entlang des Rings, Linien der Stacking-Kabel, Befund bei offenem Ring.</summary>
public class StackViewTests
{
    private static StackMember Member(int number, StackRole role = StackRole.Member, string? model = null) => new() { Number = number, Role = role, Model = model };

    private static StackPort Port(int member, int port, int? to, int? toPort = null, bool up = true, string? bound = null) =>
        new() { Member = member, Port = port, Up = up, NeighborMember = to, NeighborPort = toPort, Interfaces = bound };

    /// <summary>IRF-Ring in der Reihenfolge <paramref name="ring"/>: IRF-Port 1 zeigt zum nächsten, IRF-Port 2 zum vorigen (x/0/52 und x/0/51).</summary>
    private static SwitchStack IrfRing(params int[] ring)
    {
        var ports = new List<StackPort>();
        for (var i = 0; i < ring.Length; i++)
        {
            var (me, next, previous) = (ring[i], ring[(i + 1) % ring.Length], ring[(i + ring.Length - 1) % ring.Length]);
            ports.Add(Port(me, 1, next, bound: $"FortyGigE{me}/0/52"));
            ports.Add(Port(me, 2, previous, bound: $"FortyGigE{me}/0/51"));
        }
        return SwitchStacks.Build(StackKind.Irf, [.. ring.Order().Select(n => Member(n, model: "JC772A"))], ports);
    }

    [Fact]
    public void Members_are_drawn_along_the_ring()
    {
        // Der Core-IRF: Ring 3–4–2–6–7–5–1. Gezeichnet ab Mitglied 1, zuerst über seinen IRF-Port 1.
        Assert.Equal([1, 3, 4, 2, 6, 7, 5], SwitchStacks.Order(IrfRing(3, 4, 2, 6, 7, 5, 1)));

        // HPE-Ring 1–2–3–4, bei dem 1/1 zu 4 führt: Port 1 zuerst, also 1, 4, 3, 2.
        var backplane = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3), Member(4)],
            [Port(1, 1, 4, 2), Port(4, 2, 1, 1), Port(1, 2, 2, 1), Port(2, 1, 1, 2), Port(2, 2, 3, 1), Port(3, 1, 2, 2), Port(3, 2, 4, 1), Port(4, 1, 3, 2)]);
        Assert.Equal([1, 4, 3, 2], SwitchStacks.Order(backplane));
    }

    [Fact]
    public void A_chain_is_drawn_from_its_end_and_members_without_cables_come_last()
    {
        // Kette 3–1–4–2 (der Ring ist zwischen 2 und 3 offen): von einem Ende an, dem kleineren.
        var chain = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3), Member(4), Member(5, StackRole.Missing)],
            [Port(3, 1, 1, 2), Port(1, 2, 3, 1), Port(1, 1, 4, 2), Port(4, 2, 1, 1), Port(4, 1, 2, 2), Port(2, 2, 4, 1), Port(2, 1, null, up: false), Port(3, 2, null, up: false)]);
        Assert.Equal([2, 4, 1, 3, 5], SwitchStacks.Order(chain));

        // Ein Kabel ohne Link, dessen Nachbar der Switch noch nennt, liegt ja noch: Es hält die Reihenfolge des Rings.
        var down = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3)],
            [Port(1, 1, 2, 2), Port(2, 2, 1, 1), Port(2, 1, 3, 2), Port(3, 2, 2, 1), Port(3, 1, 1, 2, up: false), Port(1, 2, 3, 1, up: false)]);
        Assert.Equal(StackShape.Chain, down.Shape);
        Assert.Equal([1, 2, 3], SwitchStacks.Order(down));

        // Ein Mitglied ohne Kabel steht hinten, auch mit der kleinsten Nummer: Der Ring 2–3–4 beginnt bei 2.
        var loose = SwitchStacks.Build(StackKind.Backplane, [Member(1, StackRole.Missing), Member(2), Member(3), Member(4)],
            [Port(2, 1, 3, 2), Port(3, 2, 2, 1), Port(3, 1, 4, 2), Port(4, 2, 3, 1), Port(4, 1, 2, 2), Port(2, 2, 4, 1)]);
        Assert.Equal([2, 3, 4, 1], SwitchStacks.Order(loose));
    }

    [Fact]
    public void Cable_lines_end_at_the_bound_front_ports_or_the_stacking_module()
    {
        var irf = SwitchStacks.Lines(IrfRing(1, 2, 3));
        Assert.Equal(3, irf.Count);
        Assert.All(irf, line => Assert.False(line.Rear));
        Assert.Contains(irf, l => l.From == "port:FortyGigE1/0/52" && l.To == "port:FortyGigE2/0/51");
        Assert.Contains(irf, l => l.From == "port:FortyGigE1/0/51" && l.To == "port:FortyGigE3/0/52");

        // HPE: hinten am Stacking-Modul; ein Port ohne Nachbarn ergibt keine Linie, eine widersprochene bleibt (gestrichelt).
        var backplane = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3)],
            [Port(1, 1, 2, 1), Port(2, 1, 3, 2), Port(3, 2, 2, 1), Port(1, 2, null, up: false)]);
        var lines = SwitchStacks.Lines(backplane);
        Assert.All(lines, line => Assert.True(line.Rear));
        Assert.Equal(["stk:1.1>stk:2.1 disputed", "stk:2.1>stk:3.2 up"], lines.Select(l => $"{l.From}>{l.To} {(l.Cable.Up ? "up" : l.Cable.Disputed ? "disputed" : "down")}"));

        // IRF ohne gebundene Ports am anderen Ende: keine Linie, die Tabelle der Geräteseite nennt das Kabel weiter.
        var unbound = SwitchStacks.Build(StackKind.Irf, [Member(1), Member(2)], [Port(1, 1, 2, bound: "FortyGigE1/0/52"), Port(2, 2, 1)]);
        Assert.Empty(SwitchStacks.Lines(unbound));
    }

    [Fact]
    public void Only_a_stack_that_one_cable_failure_would_split_is_a_finding()
    {
        Assert.Null(CablingMap.StackFinding(7, "sw-core", IrfRing(1, 2, 3)));

        var open = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3)],
            [Port(1, 1, 2, 2), Port(2, 2, 1, 1), Port(2, 1, 3, 2), Port(3, 2, 2, 1), Port(3, 1, 1, 2, up: false), Port(1, 2, 3, 1, up: false)]);
        var finding = CablingMap.StackFinding(7, "sw-core", open)!;
        Assert.Equal((CablingFindingCode.StackCabling, CablingSeverity.Important, "d7"), (finding.Code, finding.Severity, finding.Nodes.Single()));
        Assert.Equal(["sw-core", "chain", "1.2-3.1"], finding.Args);

        // Als Kette verkabelt, ohne gezogenes Kabel: ein Hinweis.
        var chain = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2)], [Port(1, 1, 2, 2), Port(2, 2, 1, 1), Port(1, 2, null, up: false), Port(2, 1, null, up: false)]);
        Assert.Equal(CablingSeverity.Hint, CablingMap.StackFinding(7, "sw-core", chain)!.Severity);

        // Widersprochene Nachbarn (1.2 nennt 2, 3.1 nennt 1) sind keine Kabel ohne Link: Kette 1–2–3, nur ein Hinweis.
        var stale = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2), Member(3)],
            [Port(1, 1, 2, 2), Port(2, 2, 1, 1), Port(2, 1, 3, 2), Port(3, 2, 2, 1), Port(3, 1, 1, 2), Port(1, 2, 2, 1)]);
        Assert.Contains(stale.Cables, c => c.Disputed);
        var hint = CablingMap.StackFinding(7, "sw-core", stale)!;
        Assert.Equal((CablingSeverity.Hint, "chain", ""), (hint.Severity, hint.Args[1], hint.Args[2]));

        // So steht der Befund in der Liste (englisch wie im MCP-Werkzeug).
        var L = PassthroughLocalizer.Instance;
        Assert.Equal("sw-core: a stacking cable has no link, the ring is open", Inventory.Server.Components.CablingTexts.Title(finding, L));
        Assert.EndsWith("Without link: Member 1, port 2 – Member 3, port 1.", Inventory.Server.Components.CablingTexts.Detail(finding, L));

        var split = SwitchStacks.Build(StackKind.Backplane, [Member(1), Member(2)], [Port(1, 1, null, up: false), Port(2, 1, null, up: false)]);
        Assert.Equal((CablingSeverity.Important, "split"), (CablingMap.StackFinding(7, "sw-core", split)!.Severity, CablingMap.StackFinding(7, "sw-core", split)!.Args[1]));
    }

    [Fact]
    public async Task The_cabling_map_draws_a_stack_along_its_ring_and_reports_an_open_one()
    {
        using var db = new TestDb();
        int id;
        await using (var context = db.CreateDbContext())
        {
            var device = new NetworkDevice { IpAddress = "10.0.5.1", Name = "sw-core", DetectedKind = DeviceKind.Switch, SnmpResponded = true, Model = "HPE 5900AF-48XG-4QSFP+ Switch", StackKind = StackKind.Irf };
            context.NetworkDevices.Add(device);
            await context.SaveChangesAsync();
            id = device.Id;
            foreach (var member in new[] { 1, 2, 3 })
            {
                context.StackMembers.Add(new StackMember { NetworkDeviceId = id, Number = member, Model = "JC772A", Role = member == 1 ? StackRole.Master : StackRole.Standby });
                foreach (var n in Enumerable.Range(1, 52))
                    context.DevicePorts.Add(new DevicePort { NetworkDeviceId = id, Name = n > 48 ? $"FortyGigE{member}/0/{n}" : $"Ten-GigabitEthernet{member}/0/{n}", IfIndex = member * 100 + n, Up = true });
            }
            // Ring 1–3–2, das Kabel zwischen 2 und 1 hat keinen Link mehr.
            context.StackPorts.AddRange(
                new StackPort { NetworkDeviceId = id, Member = 1, Port = 1, Up = true, NeighborMember = 3, Interfaces = "FortyGigE1/0/52" },
                new StackPort { NetworkDeviceId = id, Member = 3, Port = 2, Up = true, NeighborMember = 1, Interfaces = "FortyGigE3/0/51" },
                new StackPort { NetworkDeviceId = id, Member = 3, Port = 1, Up = true, NeighborMember = 2, Interfaces = "FortyGigE3/0/52" },
                new StackPort { NetworkDeviceId = id, Member = 2, Port = 2, Up = true, NeighborMember = 3, Interfaces = "FortyGigE2/0/51" },
                new StackPort { NetworkDeviceId = id, Member = 2, Port = 1, Up = false, NeighborMember = 1, Interfaces = "FortyGigE2/0/52" },
                new StackPort { NetworkDeviceId = id, Member = 1, Port = 2, Up = false, NeighborMember = 2, Interfaces = "FortyGigE1/0/51" });
            await context.SaveChangesAsync();
        }

        var map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();
        Assert.Equal([1, 3, 2], map.Front(id).Panels.Select(p => p.Member!.Value));
        var stack = map.Hardware[id].Stack!;
        Assert.Equal(StackShape.Chain, stack.Shape);
        var finding = Assert.Single(map.Findings, f => f.Code == CablingFindingCode.StackCabling);
        Assert.Equal(CablingSeverity.Important, finding.Severity);
        Assert.Equal(3, SwitchStacks.Lines(stack).Count);

        // Das MCP-Werkzeug nennt die Reihenfolge, in der die Zeichnung die Mitglieder stapelt.
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var tools = new Inventory.Server.Mcp.NetworkTools(service, null!, null!, null!, null!, new CablingMapService(db, new VirtualizationService(db)));
        var json = JsonNode.Parse(JsonSerializer.Serialize(await tools.GetSwitchPorts("sw-core"), new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        Assert.Equal([1, 3, 2], json["stack"]!["order"]!.AsArray().Select(n => (int)n!));
        Assert.Equal([1, 3, 2], json["layouts"]!.AsArray().Select(n => (int)n!["member"]!));
    }
}
