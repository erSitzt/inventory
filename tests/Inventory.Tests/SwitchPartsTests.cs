using System.Net;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Devices;
using Microsoft.EntityFrameworkCore;
using static Inventory.Tests.SwitchStackTests;

namespace Inventory.Tests;

public class SwitchPartsTests
{
    private const string Entity = "1.3.6.1.2.1.47.1.1.1.1";
    private const string Alarm = "1.3.6.1.2.1.131.1.1.1.5";
    private const string ErrorStatus = "1.3.6.1.4.1.25506.2.6.1.1.1.1.19";

    private static void Add(Dictionary<string, (byte Type, byte[] Data)> table, int index, int kind, string name, int parent, string? model = null, string? serial = null)
    {
        table[$"{Entity}.5.{index}"] = Number(kind);
        table[$"{Entity}.7.{index}"] = Text(name);
        table[$"{Entity}.4.{index}"] = Number(parent);
        if (model is not null)
            table[$"{Entity}.13.{index}"] = Text(model);
        if (serial is not null)
            table[$"{Entity}.11.{index}"] = Text(serial);
    }

    /// <summary>
    /// Der HPE-Stack aus <see cref="SwitchStackTests.Backplane"/> mit Teilen wie bei einer 2930M: Mitglied 1 mit leerem Schacht 1 und
    /// Netzteil in Schacht 2, zwei Lüftern (einer mit Alarm) und Modul A, dessen Schacht die ENTITY-MIB nicht meldet; Mitglied 2 mit
    /// einem Netzteil und einem namenlosen Port-Modul zwei Ebenen unter dem Gehäuse.
    /// </summary>
    private static Dictionary<string, (byte Type, byte[] Data)> BackplaneParts()
    {
        var table = Backplane();
        table["1.3.6.1.4.1.11.2.14.11.5.1.69.1.3.1.8.1"] = Number(101001);
        table["1.3.6.1.4.1.11.2.14.11.5.1.69.1.3.1.8.2"] = Number(201001);
        Add(table, 101001, 3, "Chassis 1", 0);
        Add(table, 105001, 5, "Power supply bay pseudocontainer", 101001);
        Add(table, 113001, 5, "Power Supply Bay 1", 105001);
        Add(table, 113002, 5, "Power Supply Bay 2", 105001);
        Add(table, 114002, 6, "Power Supply 2", 113002, serial: "PS00TEST01");
        Add(table, 103001, 5, "Fan Tray", 101001);
        Add(table, 111001, 7, "Fan 1", 103001);
        Add(table, 111002, 7, "Fan 2", 103001);
        Add(table, 126001, 9, "A", 121001, "J9731A", "MO00TEST01");
        Add(table, 201001, 3, "Chassis 2", 0);
        Add(table, 205001, 5, "Power supply bay pseudocontainer", 201001);
        Add(table, 213001, 5, "Power Supply Bay 1", 205001);
        Add(table, 214001, 6, "Power Supply 1", 213001);
        Add(table, 209001, 5, "Interface module pseudocontainer", 201001);
        Add(table, 220002, 5, "Slot 2/1-48", 209001);
        Add(table, 225002, 9, "", 220002, "JL322A");
        table[$"{Entity}.2.225002"] = Text("Fixed 48-port module");
        // Alarm-Bits: Bit 0 ist das höchste Bit des ersten Bytes; 0x20 = critical(2). Fan 1 ist "disabled" (Oper 2), aber ohne Alarm: gesund.
        foreach (var index in new[] { 114002, 111001, 126001, 214001, 225002 })
            table[$"{Alarm}.{index}"] = (SnmpValue.OctetString, [0x00]);
        table[$"{Alarm}.111002"] = (SnmpValue.OctetString, [0x20]);
        table["1.3.6.1.2.1.131.1.1.1.3.111001"] = Number(2);
        return table;
    }

    private static string Describe(IEnumerable<DevicePartFacts> parts) =>
        string.Join(" | ", parts.Select(p => $"{p.Member?.ToString() ?? "-"} {p.Kind} {p.Name} {p.Model ?? "-"} {p.SerialNumber ?? "-"} {p.State}"));

    [Fact]
    public async Task Stack_parts_belong_to_their_member_and_empty_bays_are_listed()
    {
        using var agent = new FakeSnmpAgent("public", BackplaneParts());
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);

        Assert.NotNull(facts);
        Assert.True(facts.PartsRead);
        Assert.Equal(
            "1 PowerSupply Power Supply 2 - PS00TEST01 Ok | 1 PowerSupply Power Supply Bay 1 - - Missing | 1 Fan Fan 1 - - Ok | 1 Fan Fan 2 - - Faulty | "
            + "1 Module A J9731A MO00TEST01 Ok | 2 PowerSupply Power Supply 1 - - Ok | 2 Module Fixed 48-port module JL322A - Ok",
            Describe(facts.Parts));
    }

    [Fact]
    public async Task Irf_parts_take_their_state_from_the_comware_error_status()
    {
        var table = Irf();
        foreach (var chassis in new[] { 2, 3, 4 })
            table[$"{Entity}.5.{chassis}"] = Number(3);
        Add(table, 10, 6, "PSU 1", 2, serial: "PS00TEST02");
        Add(table, 11, 6, "PSU 2", 2);
        Add(table, 20, 7, "FAN 1", 3);
        Add(table, 30, 9, "Board", 4, serial: "CN00TEST03");
        // normal(2), psuError(51), entityAbsent(4), notSupported(1).
        foreach (var (index, status) in new[] { (10, 2), (11, 51), (20, 4), (30, 1) })
            table[$"{ErrorStatus}.{index}"] = Number(status);
        // Comware kennt die ENTITY-STATE-MIB nicht; ein Alarm dort zählt nicht.
        table[$"{Alarm}.10"] = (SnmpValue.OctetString, [0x20]);

        using var agent = new FakeSnmpAgent("public", table);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);

        Assert.NotNull(facts);
        Assert.Equal("1 PowerSupply PSU 1 - PS00TEST02 Ok | 1 PowerSupply PSU 2 - - Faulty | 2 Fan FAN 1 - - Missing | 3 Module Board - CN00TEST03 Unknown",
            Describe(facts.Parts));
    }

    [Fact]
    public async Task Parts_stay_unread_when_a_table_does_not_come_complete()
    {
        using var hanging = new FakeSnmpAgent("public", BackplaneParts(), dropBelow: Alarm);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, hanging.Port);
        Assert.NotNull(facts);
        Assert.False(facts.PartsRead);
        Assert.True(facts.StackRead);

        // Bricht die Stack-Tabelle ab, fehlt die Zuordnung zu den Mitgliedern: die Teile gelten dann auch als nicht gelesen.
        using var noStack = new FakeSnmpAgent("public", BackplaneParts(), dropBelow: "1.3.6.1.4.1.11.2.14.11.5.1.69.1.5.1");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, noStack.Port);
        Assert.NotNull(facts);
        Assert.Equal((false, false), (facts.StackRead, facts.PartsRead));

        // Hängt das Gerät bei der Beschreibung eines namenlosen Teils, bleiben die gespeicherten Teile (statt Platzhalternamen).
        using var noDescription = new FakeSnmpAgent("public", BackplaneParts(), dropBelow: "1.3.6.1.2.1.47.1.1.1.1.2");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, noDescription.Port);
        Assert.NotNull(facts);
        Assert.Equal((true, false), (facts.StackRead, facts.PartsRead));

        // Ein einzelner Switch ohne ENTITY-STATE-MIB (ältere ProCurve): Teile ohne Mitglied, Zustand unbekannt.
        var single = SwitchStackTests.Switch("1.3.6.1.4.1.11.2.3.7.11.181");
        Add(single, 1, 3, "Chassis", 0);
        Add(single, 2, 6, "Power Supply", 1);
        Add(single, 3, 7, "Fan", 1);
        using var old = new FakeSnmpAgent("public", single);
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, old.Port);
        Assert.NotNull(facts);
        Assert.True(facts.PartsRead);
        Assert.Equal("- PowerSupply Power Supply - - Unknown | - Fan Fan - - Unknown", Describe(facts.Parts));
    }

    [Theory]
    [InlineData(30, "1000BASE-T", PortMedium.Copper)]
    [InlineData(29, "1000BASE-T", PortMedium.Copper)]
    [InlineData(26, "1000BASE-SX", PortMedium.Fiber)]
    [InlineData(35, "10GBASE-LR", PortMedium.Fiber)]
    [InlineData(54, "10GBASE-T", PortMedium.Copper)]
    [InlineData(22, "1000BASE-X", PortMedium.Unknown)]
    [InlineData(999, null, PortMedium.Unknown)]
    public void Mau_types_name_the_ethernet_type_and_medium(int arc, string? name, PortMedium medium) =>
        Assert.Equal((name, medium), SnmpCollector.Mau(arc));

    [Fact]
    public void Alarms_count_from_warning_upwards()
    {
        Assert.False(SnmpCollector.Alarmed([]));
        Assert.False(SnmpCollector.Alarmed([0x00]));
        // unknown(0), underRepair(1), indeterminate(6) sind kein Fehler.
        Assert.False(SnmpCollector.Alarmed([0x80 | 0x40 | 0x02]));
        Assert.True(SnmpCollector.Alarmed([0x20]));
        Assert.True(SnmpCollector.Alarmed([0x04]));
    }

    [Fact]
    public void Bays_are_recognized_by_name_and_members_by_the_hpe_numbering()
    {
        Assert.Equal(DevicePartKind.PowerSupply, SnmpCollector.BayKind("Power Supply Bay 1"));
        Assert.Equal(DevicePartKind.Module, SnmpCollector.BayKind("Expansion Module A Bay"));
        Assert.Null(SnmpCollector.BayKind("Fan Tray"));
        Assert.Null(SnmpCollector.BayKind("Slot 2/1-48"));

        var chassis = new Dictionary<string, int> { ["101001"] = 1, ["201001"] = 2, ["1001001"] = 10 };
        Assert.Equal(1, SnmpCollector.SchemeMember("121001", chassis));
        Assert.Equal(2, SnmpCollector.SchemeMember("221003", chassis));
        Assert.Equal(10, SnmpCollector.SchemeMember("1021001", chassis));
        Assert.Null(SnmpCollector.SchemeMember("321001", chassis));
        Assert.Null(SnmpCollector.SchemeMember("21", chassis));
    }

    [Fact]
    public async Task A_scan_replaces_the_stored_parts_only_when_it_read_them()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        DeviceObservation Scan(bool read, List<DevicePartFacts> parts) => new()
        {
            IpAddress = "10.0.0.9", PingReply = true,
            Snmp = new SnmpFacts
            {
                SysDescr = "Aruba JL322A 2930M-48G-PoE+ Switch", BridgePorts = 52, PartsRead = read, Parts = parts, PortsRead = true,
                Ports = [new("1/48", 48, true, 1000, null, false, PortMedium.Fiber, "1000BASE-SX"), new("1/1", 1, false, null, null, false)],
            },
        };

        await service.StoreAsync(null, [Scan(true, [new(1, DevicePartKind.PowerSupply, "Power Supply 2", null, "PS00TEST01", DevicePartState.Ok),
            new(1, DevicePartKind.PowerSupply, "Power Supply Bay 1", null, null, DevicePartState.Missing)])], default);
        var id = Assert.Single(await service.ListAsync()).Id;
        Assert.Equal(["Power Supply 2", "Power Supply Bay 1"], (await service.PartsAsync(id)).Select(p => p.Name));
        await using (var ctx = db.CreateDbContext())
            Assert.Equal([("1/1", PortMedium.Unknown, null), ("1/48", PortMedium.Fiber, "1000BASE-SX")],
                (await ctx.DevicePorts.OrderBy(p => p.Name).ToListAsync()).Select(p => (p.Name, p.Medium, p.MauType)));

        // Nicht gelesen: die Teile bleiben. Gelesen und keine: sie fallen weg.
        await service.StoreAsync(null, [Scan(false, [])], default);
        Assert.Equal(2, (await service.PartsAsync(id)).Count);
        await service.StoreAsync(null, [Scan(true, [])], default);
        Assert.Empty(await service.PartsAsync(id));
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task A_scan_keeps_when_snmp_last_answered_and_a_switch_falls_silent_once_it_stays_away()
    {
        using var db = new TestDb();
        var clock = new Clock(new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero));
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector(), clock);
        DeviceObservation Scan(bool snmp) => new()
        {
            IpAddress = "10.0.0.9", PingReply = true,
            Snmp = snmp ? new SnmpFacts { SysDescr = "HP 2920 Switch Stack", BridgePorts = 52, Version = 1 } : null,
        };

        await service.StoreAsync(null, [Scan(true)], default);
        var answered = clock.Now.UtcDateTime;
        clock.Now = clock.Now.AddHours(1);
        // Einmal keine Antwort: Die Zeit bleibt, und verstummt ist er noch nicht.
        await service.StoreAsync(null, [Scan(false)], default);
        var device = Assert.Single(await service.ListAsync());
        Assert.Equal((answered, false), (device.SnmpSeenUtc, device.SnmpSilent));
        clock.Now = clock.Now.AddDays(1);
        await service.StoreAsync(null, [Scan(false)], default);
        device = Assert.Single(await service.ListAsync());
        Assert.Equal((answered, true, DeviceKind.Switch), (device.SnmpSeenUtc, device.SnmpSilent, device.Kind));
    }

    [Fact]
    public void A_module_without_reported_state_works_when_one_of_its_ports_has_link()
    {
        // Wie die 2930M: Für Mitglied 2 meldet sie keinen Zustand ihrer Module, nur für den Master.
        List<DevicePartFacts> parts =
        [
            new(1, DevicePartKind.Module, "A", "JL083A", "SG1", DevicePartState.Ok),
            new(2, DevicePartKind.Module, "A", "JL083A", "SG2", DevicePartState.Unknown),
            new(2, DevicePartKind.Module, "STK", "JL325A", "SG3", DevicePartState.Unknown),
            new(2, DevicePartKind.Module, "2/1-48,A", "JL322A", null, DevicePartState.Unknown),
            new(3, DevicePartKind.Module, "A", "JL083A", "SG4", DevicePartState.Unknown),
            new(3, DevicePartKind.Module, "3/1-48,A", "JL322A", null, DevicePartState.Unknown),
            new(2, DevicePartKind.Fan, "Fan 1", null, null, DevicePartState.Unknown),
        ];
        List<SwitchPortFacts> ports =
        [
            new("2/A1", 1, false, null, null, false), new("2/A3", 2, true, 10000, null, false), new("2/17", 3, true, 1000, null, false),
            new("3/A1", 4, false, null, null, false), new("3/48", 5, false, null, null, false), new("Trk1", 6, true, 20000, null, true),
        ];
        var stack = new StackFacts(StackKind.Backplane, [], [new StackPortFacts(2, 1, true, 1, 2, null), new StackPortFacts(3, 1, false, null, null, null)]);

        var states = ModuleStates.Infer(parts, ports, stack).Select(p => (p.Member, p.Name, p.State)).ToList();

        Assert.Equal(
        [
            (1, "A", DevicePartState.Ok), (2, "A", DevicePartState.Ok), (2, "STK", DevicePartState.Ok), (2, "2/1-48,A", DevicePartState.Ok),
            // Ohne Link bleibt es unbekannt: ein Modul ohne Kabel kann auch defekt sein. Lüfter leitet die Regel nicht ab.
            (3, "A", DevicePartState.Unknown), (3, "3/1-48,A", DevicePartState.Unknown), (2, "Fan 1", DevicePartState.Unknown),
        ], states.Select(s => (s.Member ?? 0, s.Name, s.State)));
        // Ein einzelner Switch: Ports ohne Mitglied ("A2", "5").
        var single = ModuleStates.Infer([new(null, DevicePartKind.Module, "A", "JL083A", null, DevicePartState.Unknown),
            new(null, DevicePartKind.Module, "1-24", "J9727A", null, DevicePartState.Unknown)],
            [new("A2", 1, true, 10000, null, false), new("5", 2, true, 1000, null, false)], null);
        Assert.All(single, p => Assert.Equal(DevicePartState.Ok, p.State));
    }
}
