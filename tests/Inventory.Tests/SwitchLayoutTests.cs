using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;

namespace Inventory.Tests;

public class SwitchLayoutTests
{
    private const string Hpe2920 = "HP J9729A 2920-48G-POE+ Switch";

    [Fact]
    public void Every_shipped_layout_is_valid_and_each_model_belongs_to_one_layout()
    {
        var layouts = SwitchLayouts.All;
        Assert.True(layouts.Count >= 10, $"only {layouts.Count} layouts are embedded");
        Assert.All(layouts, l => Assert.EndsWith(".json", l.File));
        var models = layouts.SelectMany(l => l.Models.Select(m => (Model: m, l.File))).ToList();
        var twice = models.GroupBy(m => m.Model, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(twice.Count == 0, "in several layouts: " + string.Join(", ", twice));
    }

    [Theory]
    [InlineData(Hpe2920, "hpe-2920-48g.json")]
    [InlineData("J9728A", "hpe-2920-48g.json")]
    [InlineData("HPE 5900AF-48XG-4QSFP+ Switch", "hpe-5900af-48xg-4qsfpp.json")]
    [InlineData("HPE 5900AF-48XGT-4QSFP+ Switch", "hpe-5900af-48xgt-4qsfpp.json")]
    [InlineData("Aruba JL259A 2930F-24G-4SFP Switch", "aruba-2930f-24g-4sfp.json")]
    [InlineData("Aruba JL253A 2930F-24G-4SFP+ Switch", "aruba-2930f-24g-4sfpp.json")]
    [InlineData("HP 1810-24G v2 (J9803A)", "hpe-1810-24g-v2.json")]
    [InlineData("HP 1820-24G (J9980A)", "hpe-1820-24g.json")]
    [InlineData("HPE 1950 24G 2SFP+ 2XGT (JG960A)", "hpe-1950-24g.json")]
    [InlineData("HPE 1950 48G 2SFP+ 2XGT PoE+ (JG963A)", "hpe-1950-48g-poe.json")]
    [InlineData("HPE 1950 48G 2SFP+ 2XGT (JG961A)", "hpe-1950-48g.json")]
    [InlineData("HP V1810-48G (J9660A)", "hpe-v1810-48g.json")]
    [InlineData("HP V1810-48G", "hpe-v1810-48g.json")]
    [InlineData("HP 1810-24G", null)]
    [InlineData("J9729", null)]
    [InlineData("HP 2530-8G-PoE+", "hpe-2530-8g-poe.json")]
    [InlineData("HP 2530-8G-PoEP (J9774A)", "hpe-2530-8g-poe.json")]
    [InlineData("HP 2530-24G", null)]
    // UniFi mit FASTPATH: sysDescr neuer Firmware, Modell aus ENTITY-MIB älterer.
    [InlineData("USW-Pro-24-PoE, 7.6.11.17272, Linux 3.6.5", "ubiquiti-usw-pro-24-poe.json")]
    [InlineData("UBNT US24PRO - 24 GE POE + 2 XE", "ubiquiti-usw-pro-24-poe.json")]
    [InlineData("USW-Pro-48-PoE, 7.6.11.17272, Linux 3.6.5", null)]
    // Ohne Produktnummer: die Wortfolge "5710 24SFP+", nicht jedes Modell mit 24 SFP+-Ports oder mit 6QS+/2QS28.
    [InlineData("HPE 5710 24SFP+ 6QS+/2QS28 Switch", "hpe-5710-24sfpp-6qsfpp.json")]
    [InlineData("HPE 5710 48SFP+ 6QS+/2QS28 Switch", null)]
    [InlineData("Aruba 6300M 24SFP+ 4SFP56 Switch", null)]
    [InlineData("HPE 24SFP+ 5710", null)]
    [InlineData("HPE 5710", null)]
    [InlineData(null, null)]
    public void Layouts_are_found_by_a_whole_word_of_the_model(string? model, string? file) =>
        Assert.Equal(file, SwitchLayouts.Find(model)?.File);

    [Fact]
    public void Port_numbers_and_ranges()
    {
        Assert.Equal(["1", "2", "3", "A1", "A2", "49"], SwitchLayouts.Numbers("1-3, A1-A2,49"));
        Assert.Equal(["A1", "A2"], SwitchLayouts.Numbers("A1-2"));
        foreach (var bad in new[] { "A1-B2", "x", "5-3", "1-", "1-999", "1,,2", "", "1-4,", "2147483647", "99999999999", "1-2147483647" })
            Assert.Throws<InvalidDataException>(() => SwitchLayouts.Numbers(bad));
    }

    [Theory]
    [InlineData("""{ "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45" } ] }""", "name")]
    [InlineData("""{ "name": "X", "models": ["X  1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45" } ] }""", "single spaces")]
    [InlineData("""{ "name": "X", "models": [" X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45" } ] }""", "single spaces")]
    [InlineData("""{ "name": "X", "models": ["X1,X2"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45" } ] }""", "product numbers")]
    [InlineData("""{ "name": "X", "models": ["5710 \"24SFP+"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45" } ] }""", "product numbers")]
    [InlineData("""{ "name": "X", "models": [""], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45" } ] }""", "product numbers")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "rumour", "front": [ { "ports": "1-4", "kind": "rj45" } ] }""", "source")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj11" } ] }""", "kind")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45", "rows": 4 } ] }""", "rows")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-2", "kind": "sfp", "below": true } ] }""", "below needs a block")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45", "rows": 2 }, { "ports": "5-6", "kind": "sfp", "below": true } ] }""", "below needs a block")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-2", "kind": "rj45" }, { "ports": "3-5", "kind": "sfp", "below": true } ] }""", "as many ports")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-2", "kind": "rj45" }, { "ports": "3-4", "kind": "sfp", "columns": 1, "below": true } ] }""", "both in one group")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-2", "kind": "rj45" }, { "ports": "3-4", "kind": "combo", "below": true } ] }""", "below is for")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45", "rows": 2, "bottom": true } ] }""", "bottom")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45" }, { "ports": "4-5", "kind": "sfp" } ] }""", "twice")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "part": "psu", "ports": "1" } ] }""", "no ports")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "part": "toaster" } ] }""", "part must be")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "names": ["port"], "front": [ { "ports": "1", "kind": "rj45" } ] }""", "{n}")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [] }""", "front is empty")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45", "names": [] } ] }""", "at least one pattern")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1,,4", "kind": "rj45" } ] }""", "not a port number")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45", "rows": 2, "columns": 2147483647 } ] }""", "columns")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1-4", "kind": "rj45", "columns": -1 } ] }""", "columns")]
    [InlineData("""{ "name": "X", "models": ["X1"], "source": "snmp", "front": [ { "ports": "1", "kind": "rj45", } ] """, "")]
    public void Broken_layouts_are_refused_with_a_reason(string json, string reason)
    {
        var error = Assert.Throws<InvalidDataException>(() => SwitchLayouts.Parse(json, "test.json"));
        Assert.Contains(reason, error.Message);
        Assert.StartsWith("test.json", error.Message);
    }

    private static IEnumerable<string> Range(string prefix, int from, int to) => Enumerable.Range(from, to - from + 1).Select(n => prefix + n);

    [Fact]
    public void A_single_switch_gets_front_and_rear_from_its_layout()
    {
        var ports = Range("", 1, 48).Concat(["A1", "A2", "Trk1"]);
        var parts = new List<SwitchPartInfo>
        {
            new(null, DevicePartKind.PowerSupply, "Power Supply", null, DevicePartState.Ok),
            new(null, DevicePartKind.Fan, "Fan 1", null, DevicePartState.Ok),
            new(null, DevicePartKind.Fan, "Fan 2", null, DevicePartState.Faulty),
            new(null, DevicePartKind.Module, "1/1-48", "J9729x", DevicePartState.Ok),
            new(null, DevicePartKind.Module, "A", "J9731A", DevicePartState.Ok),
            new(null, DevicePartKind.Module, "STK", "J9733A", DevicePartState.Ok),
        };
        var front = SwitchFaces.Build(Hpe2920, [], ports, parts);
        var panel = Assert.Single(front.Panels);
        Assert.Null(panel.Member);
        Assert.Equal("hpe-2920-48g.json", panel.Layout.File);

        // Vorne links die Verwaltungsbuchse, leer: Dieser Switch meldet keinen Verwaltungsport.
        Assert.Equal((SwitchLayoutPart.Management, null), (panel.Front[0].Name, panel.Front[0].Groups[0].Slots[0].Port));
        // Danach Gruppen zu 12 in zwei Reihen, die ungeraden oben (spaltenweise gefüllt); 45–48 als Buchse und Käfig.
        var groups = panel.Front.Skip(1).SelectMany(i => i.Groups).ToList();
        Assert.Equal(["1", "2", "3", "4"], groups[0].Slots.Take(4).Select(s => s.Port));
        Assert.Equal((2, 12, 6), (groups[0].Rows, groups[0].Slots.Count, groups[0].Columns));
        Assert.Equal(["37", "38", "39", "40", "41", "42", "43", "44"], groups[3].Slots.Select(s => s.Number));
        var jacks = groups[4];
        var cages = groups[5];
        Assert.Equal((SwitchGap.Join, ComboHalf.Jack, SwitchLayoutKind.Rj45), (jacks.Gap, jacks.Slots[0].Half, jacks.Slots[0].Kind));
        Assert.Equal((ComboHalf.Cage, SwitchLayoutKind.Sfp, "45"), (cages.Slots[0].Half, cages.Slots[0].Kind, cages.Slots[0].Port));
        Assert.Equal(27, panel.Columns);

        // Hinten: Schacht A mit Modul und Ports, Schacht B leer, Stacking-Modul, Netzteil, Lüfter zusammengefasst.
        var bayA = panel.Rear.Single(i => i is { Type: SwitchItemType.Bay, Name: "A" });
        Assert.Equal((DevicePartState.Ok, "J9731A"), (bayA.State!.Value, bayA.Model));
        Assert.Equal(["A1", "A2"], bayA.Groups.SelectMany(g => g.Slots).Select(s => s.Port));
        var bayB = panel.Rear.Single(i => i is { Type: SwitchItemType.Bay, Name: "B" });
        Assert.Null(bayB.State);
        Assert.All(bayB.Groups.SelectMany(g => g.Slots), s => Assert.Null(s.Port));
        Assert.Equal("J9733A", panel.Rear.Single(i => i.Name == SwitchLayoutPart.Stacking).Model);
        Assert.Equal(DevicePartState.Ok, panel.Rear.Single(i => i.Name == SwitchLayoutPart.PowerSupply).State);
        var fans = panel.Rear.Single(i => i.Name == SwitchLayoutPart.Fans);
        Assert.Equal((DevicePartState.Faulty, 2), (fans.State!.Value, fans.Count));
        Assert.Null(panel.Rear.Single(i => i.Name == SwitchLayoutPart.Rps).State);

        // Was keine Vorlage verortet (Trunks), zeigt die Oberfläche wie bisher.
        Assert.Equal(50, front.Placed.Count);
        Assert.DoesNotContain("Trk1", front.Placed);
    }

    [Fact]
    public void Each_stack_member_gets_the_layout_of_its_own_model()
    {
        // Gemischter IRF wie am Core: Mitglied 1 mit SFP+-Käfigen (XG), Mitglied 2 mit RJ45 (XGT), Mitglied 3 ohne Vorlage.
        var ports = Range("Ten-GigabitEthernet1/0/", 1, 48).Concat(Range("FortyGigE1/0/", 49, 52))
            .Concat(Range("Ten-GigabitEthernet2/0/", 1, 48)).Concat(["FortyGigE2/0/51", "Ten-GigabitEthernet3/0/1", "M-GigabitEthernet0/0/0"]);
        var parts = new List<SwitchPartInfo>
        {
            new(1, DevicePartKind.PowerSupply, "PSU 2", null, DevicePartState.Faulty),
            new(1, DevicePartKind.PowerSupply, "PSU 1", null, DevicePartState.Ok),
            new(2, DevicePartKind.PowerSupply, "PSU 1", null, DevicePartState.Ok),
            new(2, DevicePartKind.PowerSupply, "PSU 2", null, DevicePartState.Missing),
        };
        var front = SwitchFaces.Build("HPE 5900AF-48XG-4QSFP+ Switch", [(2, "JG336A"), (1, "JC772A"), (3, "Something else")], ports, parts);

        // In der übergebenen Reihenfolge (der des Rings), nicht nach Nummer.
        Assert.Equal([2, 1], front.Panels.Select(p => p.Member!.Value));
        var (first, second) = (front.Panels[1], front.Panels[0]);
        Assert.Equal(SwitchLayoutKind.SfpPlus, first.Front[0].Groups[0].Slots[0].Kind);
        Assert.Equal(SwitchLayoutKind.Rj45, second.Front[0].Groups[0].Slots[0].Kind);
        Assert.Equal("Ten-GigabitEthernet2/0/1", second.Front[0].Groups[0].Slots[0].Port);
        // Die QSFP+-Ports haben ein eigenes Namensmuster; was der Switch nicht meldet, bleibt ohne Port.
        Assert.Equal(["FortyGigE1/0/49", "FortyGigE1/0/50", "FortyGigE1/0/51", "FortyGigE1/0/52"], first.Front[1].Groups.SelectMany(g => g.Slots).Select(s => s.Port));
        Assert.Equal([null, null, "FortyGigE2/0/51", null], second.Front[1].Groups.SelectMany(g => g.Slots).Select(s => s.Port));
        // Netzteil 1 und 2 nach der Nummer im Namen, nicht nach der Reihenfolge der Liste.
        Assert.Equal([DevicePartState.Ok, DevicePartState.Faulty], first.Rear.Where(i => i.Name == SwitchLayoutPart.PowerSupply).Select(i => i.State!.Value));
        Assert.Equal([DevicePartState.Ok, DevicePartState.Missing], second.Rear.Where(i => i.Name == SwitchLayoutPart.PowerSupply).Select(i => i.State!.Value));
        // Mitglied 3 bleibt für die geschätzte Anordnung. Der Verwaltungsport liegt an der Buchse des ersten Mitglieds hinten links,
        // beim zweiten bleibt sie leer.
        Assert.DoesNotContain("Ten-GigabitEthernet3/0/1", front.Placed);
        Assert.Equal(("Mgmt", "M-GigabitEthernet0/0/0", SwitchLayoutKind.Rj45), second.Rear[0].Groups[0].Slots[0] is var m ? (m.Number, m.Port, m.Kind) : default);
        Assert.Null(first.Rear[0].Groups[0].Slots[0].Port);
        Assert.Equal([SwitchLayoutPart.Management, SwitchLayoutPart.Fans, SwitchLayoutPart.Fans, SwitchLayoutPart.PowerSupply, SwitchLayoutPart.PowerSupply],
            first.Rear.Select(i => i.Name));
    }

    [Fact]
    public void Stacked_procurve_ports_and_empty_bays()
    {
        // 2930M-Stack: Ports 1/1 …, je Mitglied ein Netzteilschacht leer ("Bay 1"), Erweiterungsschacht A leer.
        var ports = Range("1/", 1, 48).Concat(Range("2/", 1, 48)).Concat(["1/A1", "1/A2", "1/A3", "1/A4"]);
        var parts = new List<SwitchPartInfo>
        {
            new(1, DevicePartKind.PowerSupply, "Power Supply 2", "JL085A", DevicePartState.Ok),
            new(1, DevicePartKind.PowerSupply, "Bay 1", null, DevicePartState.Missing),
            new(1, DevicePartKind.Module, "A", "JL083A", DevicePartState.Ok),
            new(2, DevicePartKind.Module, "Expansion Module A Bay", null, DevicePartState.Missing),
            new(2, DevicePartKind.Module, "STK", "JL325A", DevicePartState.Ok),
        };
        var front = SwitchFaces.Build(null, [(1, "Aruba JL322A 2930M-48G-PoE+ Switch"), (2, "Aruba JL322A 2930M-48G-PoE+ Switch")], ports, parts);

        var (first, second) = (front.Panels[0], front.Panels[1]);
        Assert.Equal("1/1", first.Front[0].Groups[0].Slots[0].Port);
        Assert.Equal("2/48", second.Front[1].Groups[0].Slots[^1].Port);
        Assert.Equal([DevicePartState.Missing, DevicePartState.Ok], first.Rear.Where(i => i.Name == SwitchLayoutPart.PowerSupply).Select(i => i.State!.Value));
        Assert.Equal("JL085A", first.Rear.Where(i => i.Name == SwitchLayoutPart.PowerSupply).Last().Model);
        // Schacht A sitzt hinten (Fotos), mit dem JL083A und seinen vier SFP+ in einer Reihe.
        Assert.DoesNotContain(first.Front, i => i.Type == SwitchItemType.Bay);
        var bay1 = first.Rear.Single(i => i.Type == SwitchItemType.Bay);
        Assert.Equal(("JL083A", "1/A4"), (bay1.Model, bay1.Groups.SelectMany(g => g.Slots).Last().Port));
        Assert.Equal(1, Assert.Single(bay1.Groups).Rows);
        var bay2 = second.Rear.Single(i => i.Type == SwitchItemType.Bay);
        Assert.Equal(DevicePartState.Missing, bay2.State);
        // Das Stacking-Modul gehört zum Mitglied, das es meldet.
        Assert.Null(first.Rear.Single(i => i.Name == SwitchLayoutPart.Stacking).Model);
        Assert.Equal("JL325A", second.Rear.Single(i => i.Name == SwitchLayoutPart.Stacking).Model);
        Assert.Equal(100, front.Placed.Count);
    }

    [Fact]
    public void A_split_cage_shows_its_lanes_and_the_lanes_of_an_unsplit_one_stay_out_of_the_other_ports()
    {
        // Comware meldet einen aufgeteilten FortyGigE-Port nur mit seinen Lanes, benannt wie die Einzelports.
        string[] split = ["Ten-GigabitEthernet1/0/50:1", "Ten-GigabitEthernet1/0/50:2", "Ten-GigabitEthernet1/0/50:3", "Ten-GigabitEthernet1/0/50:4"];
        var core = SwitchFaces.Build("HPE 5900AF-48XG-4QSFP+ Switch", [],
            [.. Range("Ten-GigabitEthernet1/0/", 1, 48), "FortyGigE1/0/49", .. split, "FortyGigE1/0/51", "FortyGigE1/0/52"], []);
        var cages = Assert.Single(core.Panels).Front[1].Groups.SelectMany(g => g.Slots).ToList();
        Assert.Equal(("FortyGigE1/0/49", 0), (cages[0].Port, cages[0].Lanes.Count));
        Assert.Null(cages[1].Port);
        Assert.Equal(split, cages[1].Lanes);
        Assert.Superset(split.ToHashSet(), core.Placed.ToHashSet());

        // AOS-CX meldet zu jedem QSFP-Port auch seine Lanes, aufgeteilt oder nicht.
        var cx = SwitchFaces.Build("Aruba JL624A 8325-48Y8C", [], [.. Range("1/1/", 1, 56), .. Range("1/1/49:", 1, 4)], []);
        var first = Assert.Single(cx.Panels).Front[1].Groups[0].Slots[0];
        Assert.Equal(("1/1/49", 4), (first.Port, first.Lanes.Count));
        Assert.Contains("1/1/49:3", cx.Placed);
    }

    [Fact]
    public void Three_rows_a_block_below_another_and_a_row_at_the_bottom()
    {
        // CX 8325: drei Reihen, je Spalte von oben gezählt, Gruppen zu zwei Spalten.
        var cx = Assert.Single(SwitchFaces.Build("Aruba JL624A 8325-48Y8C", [], Range("1/1/", 1, 56), []).Panels);
        var sfp28 = cx.Front[0].Groups;
        Assert.Equal(8, sfp28.Count);
        Assert.Equal((3, 2), (sfp28[0].Rows, sfp28[0].Columns));
        Assert.Equal(["1/1/1", "1/1/2", "1/1/3", "1/1/4", "1/1/5", "1/1/6"], sfp28[0].Slots.Select(s => s.Port));
        Assert.Equal(["49", "50", "51", "52"], cx.Front[1].Groups[0].Slots.Select(s => s.Number));
        Assert.Equal([SwitchLayoutPart.PowerSupply, SwitchLayoutPart.Fans, SwitchLayoutPart.PowerSupply], cx.Rear.Select(i => i.Name));
        Assert.Equal([2, 1], cx.Rear.Where(i => i.Name == SwitchLayoutPart.PowerSupply).Select(i => i.Number!.Value));

        // 2610: 49 50 oben, 51 52 darunter, zeilenweise gezählt; eine Gruppe aus zwei Blöcken.
        var procurve = Assert.Single(SwitchFaces.Build("HP J9088A ProCurve Switch 2610-48", [], Range("", 1, 52), []).Panels);
        Assert.Equal(2, procurve.Front.Count);
        var uplinks = Assert.Single(procurve.Front[1].Groups);
        Assert.Equal((true, 2, 2, SwitchGap.Apart), (uplinks.ByRow, uplinks.Rows, uplinks.Columns, uplinks.Gap));
        Assert.Equal(["49:rj45", "50:rj45", "51:sfp", "52:sfp"], uplinks.Slots.Select(s => $"{s.Port}:{s.Kind}"));
        Assert.Equal(26, procurve.Columns);

        // 1950 48G: Ten-GigabitEthernet 51 und 52 nebeneinander in der unteren Reihe, neben der SFP+-Spalte 49/50.
        var ports = Range("GigabitEthernet1/0/", 1, 48).Concat(Range("Ten-GigabitEthernet1/0/", 49, 52));
        var comware = Assert.Single(SwitchFaces.Build("HPE 1950 48G 2SFP+ 2XGT PoE+ (JG963A)", [], ports, []).Panels);
        var tenGig = comware.Front[2].Groups.Single();
        Assert.Equal((true, 1, 2), (tenGig.Bottom, tenGig.Rows, tenGig.Columns));
        Assert.Equal(["Ten-GigabitEthernet1/0/51", "Ten-GigabitEthernet1/0/52"], tenGig.Slots.Select(s => s.Port));
        Assert.Equal("GigabitEthernet1/0/1", comware.Front[0].Groups[0].Slots[0].Port);
        Assert.False(comware.Front[1].Groups.Single().Bottom);
    }

    [Fact]
    public void Port_names_and_power_supplies_as_the_devices_report_them()
    {
        // 1810-24G v2: ifName "Port  1" bis "Port 26", einstellig mit zwei Leerzeichen.
        var padded = Enumerable.Range(1, 26).Select(n => $"Port {n,2}").Append("IP Interface").ToList();
        var hp1810 = SwitchFaces.Build("HP 1810-24G v2 (J9803A)", [], padded, []);
        Assert.Equal(26, hp1810.Placed.Count);
        var panel1810 = Assert.Single(hp1810.Panels);
        Assert.Equal("Port  1", panel1810.Front[0].Groups[0].Slots[0].Port);
        Assert.Equal(["Port 25:sfp", "Port 26:sfp"], panel1810.Front[1].Groups.SelectMany(g => g.Slots).Select(s => $"{s.Port}:{s.Kind}"));

        // V1810-48G: "Port: 1 Gigabit - Level" bis "Port: 52 Gigabit - Level", die SFP-Käfige 49-52 als 2×2-Block.
        var v1810 = SwitchFaces.Build("HP V1810-48G (J9660A)", [], Enumerable.Range(1, 52).Select(n => $"Port: {n} Gigabit - Level"), []);
        Assert.Equal(52, v1810.Placed.Count);
        var panelV1810 = Assert.Single(v1810.Panels);
        Assert.Equal(4, panelV1810.Front[0].Groups.Count);
        Assert.Equal("Port: 1 Gigabit - Level", panelV1810.Front[0].Groups[0].Slots[0].Port);
        var sfp = Assert.Single(panelV1810.Front[1].Groups);
        Assert.Equal(2, sfp.Rows);
        Assert.Equal(["49:sfp", "50:sfp", "51:sfp", "52:sfp"], sfp.Slots.Select(s => $"{s.Number}:{s.Kind}"));
        Assert.Equal("Port: 52 Gigabit - Level", sfp.Slots[^1].Port);

        // 1820-24G: 1 bis 26, die Trunks bleiben außerhalb der Vorlage.
        var hp1820 = SwitchFaces.Build("HP 1820-24G (J9980A)", [], Range("", 1, 26).Concat(Enumerable.Range(1, 8).Select(n => $"TRK{n}")), []);
        Assert.Equal(26, hp1820.Placed.Count);
        Assert.DoesNotContain("TRK1", hp1820.Placed);

        // 1950 48G PoE+: PSU 1 und PSU 2 je für sich, der Fehler von PSU 2 nur an PSU 2.
        SwitchPartInfo[] parts =
        [
            new(null, DevicePartKind.PowerSupply, "PSU 1", null, DevicePartState.Ok),
            new(null, DevicePartKind.PowerSupply, "PSU 2", null, DevicePartState.Faulty),
            .. Enumerable.Range(1, 4).Select(n => new SwitchPartInfo(null, DevicePartKind.Fan, $"FAN {n}", null, DevicePartState.Ok)),
        ];
        var ports = Range("GigabitEthernet1/0/", 1, 48).Concat(Range("Ten-GigabitEthernet1/0/", 49, 52)).ToList();
        var poe = Assert.Single(SwitchFaces.Build("HPE 1950 48G 2SFP+ 2XGT PoE+ (JG963A)", [], ports, parts).Panels);
        Assert.Equal([(1, DevicePartState.Ok), (2, DevicePartState.Faulty)], poe.Rear.Select(i => (i.Number!.Value, i.State!.Value)));
        Assert.Equal(52, SwitchFaces.Build("HPE 1950 48G 2SFP+ 2XGT PoE+ (JG963A)", [], ports, parts).Placed.Count);

        // Ohne PoE ist die Rückseite nicht geprüft: ein Netzteil, in dem beide zusammen zählen.
        var plain = Assert.Single(SwitchFaces.Build("HPE 1950 48G 2SFP+ 2XGT (JG961A)", [], ports, parts).Panels);
        var psu = Assert.Single(plain.Rear);
        Assert.Equal((DevicePartState.Faulty, 2), (psu.State, psu.Count));
    }

    [Fact]
    public void A_model_of_several_words_in_the_editor_field_and_back()
    {
        Assert.Equal(["JL587A", "5710 24SFP+", "J9774A"], SwitchLayouts.ParseModels("JL587A, \"5710   24SFP+\" J9774A;j9774a"));
        Assert.Equal(["2920-48G", "5710 24SFP+"], SwitchLayouts.ParseModels("2920-48G \"5710 24SFP+"));
        Assert.Empty(SwitchLayouts.ParseModels(" , \"\" "));
        string[] models = ["JL587A", "5710 24SFP+"];
        Assert.Equal("JL587A \"5710 24SFP+\"", SwitchLayouts.FormatModels(models));
        Assert.Equal(models, SwitchLayouts.ParseModels(SwitchLayouts.FormatModels(models)));
    }

    [Fact]
    public void An_irf_of_5710_without_product_numbers_and_a_2530_with_dual_personality_ports()
    {
        // 5710 im IRF: Die Mitglieder melden nur "HPE 5710 24SFP+ 6QS+/2QS28 Switch"; alle sechs QSFP-Käfige heißen FortyGigE.
        const string model = "HPE 5710 24SFP+ 6QS+/2QS28 Switch";
        var ports = new[] { 1, 2 }.SelectMany(m => Range($"Ten-GigabitEthernet{m}/0/", 1, 24).Concat(Range($"FortyGigE{m}/0/", 25, 30)))
            .Concat(["Bridge-Aggregation1", "M-GigabitEthernet0/0/0"]).ToList();
        var parts = new[] { 1, 2 }.SelectMany(m => new[] { new SwitchPartInfo(m, DevicePartKind.PowerSupply, "PSU 1", null, DevicePartState.Ok),
                new SwitchPartInfo(m, DevicePartKind.PowerSupply, "PSU 2", null, m == 2 ? DevicePartState.Faulty : DevicePartState.Ok) }
            .Concat(Enumerable.Range(1, 4).Select(n => new SwitchPartInfo(m, DevicePartKind.Fan, $"FAN {n}", null, DevicePartState.Ok)))).ToList();
        var irf = SwitchFaces.Build(model, [(1, model), (2, model)], ports, parts);
        // 60 Ports und der Verwaltungsport an der Buchse des ersten Mitglieds.
        Assert.Equal(61, irf.Placed.Count);
        Assert.DoesNotContain("Bridge-Aggregation1", irf.Placed);
        Assert.Equal("M-GigabitEthernet0/0/0", irf.Panels[0].Rear[0].Groups[0].Slots[0].Port);
        var second = irf.Panels[1];
        Assert.Equal(3, second.Front[0].Groups.Count);
        Assert.Equal("Ten-GigabitEthernet2/0/1", second.Front[0].Groups[0].Slots[0].Port);
        Assert.Equal(["FortyGigE2/0/25:qsfp", "FortyGigE2/0/26:qsfp", "FortyGigE2/0/27:qsfp", "FortyGigE2/0/28:qsfp"],
            second.Front[1].Groups.SelectMany(g => g.Slots).Select(s => $"{s.Port}:{s.Kind}"));
        Assert.Equal(["FortyGigE2/0/29:qsfp28", "FortyGigE2/0/30:qsfp28"], second.Front[2].Groups.SelectMany(g => g.Slots).Select(s => $"{s.Port}:{s.Kind}"));
        // Hinten links die Verwaltungsbuchse, beim zweiten Mitglied leer: IRF meldet einen Verwaltungsport für alle.
        Assert.Equal([(SwitchLayoutPart.Management, (int?)null), (SwitchLayoutPart.Fans, 1), (SwitchLayoutPart.Fans, 2), (SwitchLayoutPart.Fans, 3),
            (SwitchLayoutPart.Fans, 4), (SwitchLayoutPart.PowerSupply, 1), (SwitchLayoutPart.PowerSupply, 2)], second.Rear.Select(i => (i.Name, i.Number)));
        Assert.Null(second.Rear[0].Groups[0].Slots[0].Port);
        Assert.Equal(DevicePartState.Faulty, second.Rear[^1].State);

        // 2530-8G-PoE+: Ports 1 bis 10, 9 und 10 Dual-Personality, wie am Gerät erst die Buchsen, dann die Käfige; der Trunk bleibt außerhalb.
        var hp2530 = SwitchFaces.Build("HP 2530-8G-PoEP (J9774A)", [], Range("", 1, 10).Append("Trk1"),
            [new SwitchPartInfo(null, DevicePartKind.PowerSupply, "Power Supply", null, DevicePartState.Ok)]);
        Assert.Equal(10, hp2530.Placed.Count);
        var panel = Assert.Single(hp2530.Panels);
        Assert.Equal(["9:rj45", "10:rj45", "9:sfp", "10:sfp"], panel.Front[1].Groups.SelectMany(g => g.Slots).Select(s => $"{s.Port}:{s.Kind}"));
        Assert.Equal(DevicePartState.Ok, Assert.Single(panel.Rear).State);
    }

    [Fact]
    public void Without_a_layout_nothing_is_placed()
    {
        var front = SwitchFaces.Build("HP J9776A 2530-24G Switch", [], Range("", 1, 28), []);
        Assert.Same(SwitchFront.None, front);
        Assert.Empty(front.Placed);
    }

    [Fact]
    public async Task The_cabling_map_carries_model_members_and_parts_of_the_simulated_switches()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await service.SaveRangeAsync(null, "Office", "10.0.0.1-100", true, null, null);
        await service.ScanAsync(range.Id);
        var sw = (await service.ListAsync()).Single(d => d.IpAddress == "10.0.0.2");

        var map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();
        Assert.Contains("JL259A", map.Hardware[sw.Id].Model);
        var panel = Assert.Single(map.Front(sw.Id).Panels);
        Assert.Equal("aruba-2930f-24g-4sfp.json", panel.Layout.File);
        Assert.Equal("25", panel.Front[1].Groups[0].Slots[0].Port);

        // Das MCP-Werkzeug nennt die Vorlage, nach der die Ports angeordnet sind.
        var tools = new Inventory.Server.Mcp.NetworkTools(service, null!, null!, null!, null!, new CablingMapService(db, new VirtualizationService(db)));
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(await tools.GetSwitchPorts("10.0.0.2"),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))!;
        var layout = Assert.Single(json["layouts"]!.AsArray())!;
        Assert.Equal((null, panel.Layout.Name, "datasheet"), ((int?)layout["member"], (string?)layout["name"], (string?)layout["source"]));
    }
    [Fact]
    public void A_unifi_switch_shows_its_26_ports_without_the_aggregations_fastpath_lists()
    {
        // FASTPATH nennt die Ports 0/1 bis 0/26 und führt jedes mögliche Bündel als 3/1 bis 3/26.
        var ports = Range("0/", 1, 26).Concat(Range("3/", 1, 26)).ToList();
        var parts = new List<SwitchPartInfo> { new(null, DevicePartKind.PowerSupply, "Power Supply", null, DevicePartState.Ok) };
        var face = SwitchFaces.Build("USW-Pro-24-PoE, 7.6.11.17272, Linux 3.6.5", [], ports, parts);
        var panel = Assert.Single(face.Panels);
        Assert.Equal("ubiquiti-usw-pro-24-poe.json", panel.Layout.File);
        Assert.Equal(26, face.Placed.Count);
        Assert.DoesNotContain(face.Placed, p => p.StartsWith("3/", StringComparison.Ordinal));
        var groups = panel.Front.SelectMany(i => i.Groups).ToList();
        Assert.Equal(["0/1", "0/2", "0/3"], groups[0].Slots.Take(3).Select(s => s.Port));
        Assert.Equal(("0/25", SwitchLayoutKind.SfpPlus), (groups[^1].Slots[0].Port, groups[^1].Slots[0].Kind));
        Assert.Equal([SwitchLayoutPart.Rps, SwitchLayoutPart.PowerSupply], panel.Rear.Select(i => i.Name));
    }

    [Fact]
    public void Every_shipped_layout_survives_export_and_parse()
    {
        foreach (var layout in SwitchLayouts.All)
        {
            var json = SwitchLayouts.ToJson(layout);
            var again = SwitchLayouts.Parse(json, layout.File);
            Assert.Equal(json, SwitchLayouts.ToJson(again));
            Assert.Equal((layout.Name, layout.Source, layout.Front.Count, layout.Rear.Count), (again.Name, again.Source, again.Front.Count, again.Rear.Count));
            Assert.Equal(layout.Models, again.Models);
            Assert.Equal(layout.Names, again.Names);
        }
        // Im Stil der Dateien: je Block eine Zeile, Vorgaben weggelassen, "+" nicht maskiert.
        var hpe = SwitchLayouts.ToJson(SwitchLayouts.Find(Hpe2920)!);
        Assert.Contains("\"models\": [\"J9728A\", \"J9729A\", \"2920-48G\", \"2920-48G-PoE+\"]", hpe);
        Assert.Contains("    { \"ports\": \"45-48\", \"kind\": \"combo\", \"rows\": 2, \"columns\": 2, \"join\": true }\n  ],", hpe);
        Assert.Contains("    { \"bay\": \"A\", \"ports\": \"A1-A2\", \"kind\": \"sfpp\" },", hpe);
        Assert.DoesNotContain("\"names\"", hpe);
    }

    [Fact]
    public void Own_layouts_come_before_the_shipped_ones_and_each_model_belongs_to_one_own_layout()
    {
        var shipped = SwitchLayouts.Find(Hpe2920)!;
        var own = SwitchLayouts.WithId(SwitchLayouts.Parse(SwitchLayouts.ToJson(shipped).Replace("HPE 2920-48G", "Unsere 2920")), 7);
        var combined = SwitchLayouts.Combine([own]);
        Assert.Equal(SwitchLayouts.All.Count + 1, combined.Count);
        Assert.Same(own, SwitchLayouts.Find(Hpe2920, combined));
        Assert.True(own.Own);
        Assert.False(shipped.Own);
        Assert.Same(shipped, SwitchLayouts.Replaced(own));
        Assert.Same(SwitchLayouts.All, SwitchLayouts.Combine([]));

        var other = SwitchLayouts.WithId(SwitchLayouts.Parse("""{ "name": "X", "models": ["j9729a", "Z1"], "source": "photo", "front": [{ "ports": "1-4", "kind": "rj45" }] }"""), 8);
        Assert.Equal(["J9729A"], SwitchLayouts.Conflicts(own, [own, other]));
        Assert.Empty(SwitchLayouts.Conflicts(own, [own]));
        // Eine neue (noch ohne Id) prallt an jeder eigenen ab, die ein Modell schon nennt.
        Assert.Equal(["j9729a"], SwitchLayouts.Conflicts(SwitchLayouts.Parse(SwitchLayouts.ToJson(other)), [own]));
    }

    [Fact]
    public void The_model_with_the_most_words_wins_and_own_layouts_win_a_tie()
    {
        const string member = "HPE 5710 24SFP+ 6QS+/2QS28 Switch";
        var shipped = SwitchLayouts.Find(member)!;
        Assert.Equal("hpe-5710-24sfpp-6qsfpp.json", shipped.File);
        // Eine eigene für alle 5710 verdeckt nicht die genauere mitgelieferte, gilt aber für die anderen 5710.
        var any5710 = SwitchLayouts.WithId(SwitchLayouts.Parse("""{ "name": "5710", "models": ["5710"], "source": "photo", "front": [{ "ports": "1-54", "kind": "sfpp" }] }"""), 9);
        var combined = SwitchLayouts.Combine([any5710]);
        Assert.Same(shipped, SwitchLayouts.Find(member, combined));
        Assert.Same(any5710, SwitchLayouts.Find("HPE 5710 48SFP+ 6QS+/2QS28 Switch", combined));
        // Gleich lang: die eigene.
        var same = SwitchLayouts.WithId(SwitchLayouts.Parse("""{ "name": "Unsere 5710", "models": ["5710 24SFP+"], "source": "photo", "front": [{ "ports": "1-30", "kind": "sfpp" }] }"""), 10);
        Assert.Same(same, SwitchLayouts.Find(member, SwitchLayouts.Combine([any5710, same])));
    }

    [Fact]
    public void A_suggestion_from_the_ports_a_switch_reports()
    {
        var procurve = SwitchLayouts.Suggest(["J9729A", "HP J9729A 2920-48G-POE+ Switch"], [.. Range("", 1, 52), "Trk1", "Vlan1", "A1", "A2"]);
        Assert.Equal("HP J9729A 2920-48G-POE+ Switch", procurve.Name);
        Assert.Equal(["J9729A", "2920-48G-POE+"], procurve.Models);
        Assert.Equal(new SwitchLayout().Names, procurve.Names);
        Assert.Collection(procurve.Front,
            i => Assert.Equal(("1-48", "rj45", 2, 6, false), (i.Ports, i.Kind, i.Rows, i.Columns, i.Apart)),
            i => Assert.Equal(("49-52", "sfp", 2, 0, true), (i.Ports, i.Kind, i.Rows, i.Columns, i.Apart)));
        // Der Entwurf ist gültig und passt auf den Switch.
        Assert.Same(procurve, SwitchLayouts.Find("HP J9729A 2920-48G-POE+ Switch", [procurve]));
        SwitchLayouts.Parse(SwitchLayouts.ToJson(procurve));
        // Die Ausstattung im Namen ist kein Modell, sonst griffe die Vorlage auf jeden Switch mit "2SFP".
        Assert.Equal(["1920S", "JL381A"], SwitchLayouts.Suggest(["HPE 1920S 24G 2SFP Switch (JL381A)"], Range("", 1, 28)).Models);

        // Comware-Stack: Mitglied wird {m}, nur das erste zählt; die 10G-Ports ein eigener, abgesetzter Block mit eigenem Muster.
        var comware = SwitchLayouts.Suggest([null, "HPE 5130-24G-4SFP+ EI Switch"],
            [.. Range("GigabitEthernet1/0/", 1, 24), .. Range("Ten-GigabitEthernet1/0/", 25, 28), .. Range("GigabitEthernet2/0/", 1, 24), "Bridge-Aggregation1"]);
        Assert.Equal(["GigabitEthernet{m}/0/{n}"], comware.Names);
        Assert.Equal(["5130-24G-4SFP+"], comware.Models);
        Assert.Collection(comware.Front,
            i => Assert.Equal(("1-24", 2, 6, null), (i.Ports, i.Rows, i.Columns, (IReadOnlyList<string>?)i.Names)),
            i =>
            {
                Assert.Equal(("25-28", true), (i.Ports, i.Apart));
                Assert.Equal(["Ten-GigabitEthernet{m}/0/{n}"], i.Names!);
            });
        SwitchLayouts.Parse(SwitchLayouts.ToJson(comware));
    }
    [Fact]
    public async Task Own_layouts_are_stored_checked_and_used_by_the_map()
    {
        using var db = new TestDb();
        var devices = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await devices.SaveRangeAsync(null, "Office", "10.0.0.1-100", true, null, null);
        await devices.ScanAsync(range.Id);
        var sw = (await devices.ListAsync()).Single(d => d.IpAddress == "10.0.0.2");
        var layouts = new SwitchLayoutService(db);
        var shipped = SwitchLayouts.All.Single(l => l.File == "aruba-2930f-24g-4sfp.json");

        // Angepasst: die SFP-Ports in einer Reihe statt in zweien.
        var json = SwitchLayouts.ToJson(shipped).Replace("\"name\": \"" + shipped.Name, "\"name\": \"Unsere 2930F").Replace("\"kind\": \"sfp\", \"rows\": 2", "\"kind\": \"sfp\"");
        var saved = await layouts.SaveAsync(null, json, "admin");
        Assert.NotNull(saved.Id);
        Assert.StartsWith("Unsere 2930F", saved.Name);

        var map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();
        var panel = Assert.Single(map.Front(sw.Id).Panels);
        Assert.True(panel.Layout.Own);
        Assert.Equal(saved.Id, panel.Layout.Id);
        // Ohne die eigenen Vorlagen zeichnet die Karte wie zuvor.
        Assert.Equal("aruba-2930f-24g-4sfp.json", Assert.Single(map.Front(sw.Id, SwitchLayouts.All).Panels).Layout.File);

        // Ein Modell darf nur in einer eigenen Vorlage stehen; die gespeicherte selbst darf es behalten.
        var twice = await Assert.ThrowsAsync<InvalidDataException>(() => layouts.SaveAsync(null, json.Replace("Unsere 2930F", "Noch eine"), "admin"));
        Assert.Contains("JL259A", twice.Message);
        var again = await layouts.SaveAsync(saved.Id, json.Replace("Unsere 2930F", "Unsere 2930F, geprüft"), "operator");
        Assert.Equal(saved.Id, again.Id);
        var stored = Assert.Single(await layouts.OwnAsync());
        Assert.Equal(("operator", null), (stored.ChangedBy, stored.Error));
        Assert.StartsWith("Unsere 2930F, geprüft", stored.Layout!.Name);
        await Assert.ThrowsAsync<InvalidDataException>(() => layouts.SaveAsync(null, "{ \"name\": \"leer\" }", "admin"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => layouts.SaveAsync(999, json, "admin"));

        Assert.NotNull(await layouts.DeleteAsync(saved.Id!.Value));
        Assert.Null(await layouts.DeleteAsync(saved.Id!.Value));
        map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();
        Assert.Equal("aruba-2930f-24g-4sfp.json", Assert.Single(map.Front(sw.Id).Panels).Layout.File);
    }
}
