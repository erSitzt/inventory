using System.Text.Json;
using System.Text.Json.Nodes;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;

namespace Inventory.Tests;

/// <summary>Standorte von Switches und Stack-Mitgliedern: Schreibweise, Kürzel, Warnungen, Befehle für die sysLocation, Reihenfolge nach Höheneinheit.</summary>
public class StackLocationTests
{
    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.OrdinalIgnoreCase) { ["AB"] = "Old building", ["DC"] = "Data center" };

    [Fact]
    public void Locations_are_split_composed_and_written_out()
    {
        Assert.Equal(new LocationParts("AB", "Server room", "S03"), Locations.Split(" AB / Server room / S03 "));
        Assert.Equal(new LocationParts("AB", "DV1", ""), Locations.Split("AB / DV1"));
        Assert.Equal(new LocationParts("DC", "Hall 2", "Row B / 7"), Locations.Split("DC/Hall 2/Row B/7"));
        Assert.Equal("AB / Server room / S03", Locations.Compose(" AB ", "Server room", " S03"));
        Assert.Equal("AB / DV1", Locations.Compose("AB", "DV1", ""));
        // Anführungszeichen und Zeilenumbrüche brächen den Befehl auf dem Switch.
        Assert.Equal("AB / Room 1", Locations.Compose("AB", "Room \"1\"", null));
        Assert.Equal("AB / Server room / S03 reload", Locations.Compose("AB", "Server\r\nroom", "S03\nreload"));
        Assert.Equal("a b", Locations.Clean(" a\t\u0000 b "));

        Assert.Equal("Old building · Server room, S03", Locations.Display("AB / Server room / S03", Abbreviations));
        Assert.Equal("Branch · Office", Locations.Display("Branch / Office", Abbreviations));
        Assert.Null(Locations.Display(" ", Abbreviations));
    }

    [Fact]
    public void Spelling_variants_and_words_that_depend_on_the_view_are_noticed()
    {
        string[] rooms = ["Server room", "DV1"];
        Assert.Equal("Server room", Locations.Variant(rooms, "server  Room"));
        Assert.Equal("Server room", Locations.Variant(rooms, "Serverroom"));
        Assert.Null(Locations.Variant(rooms, "Server room"));
        Assert.Null(Locations.Variant(rooms, "Hall 2"));

        Assert.Equal("links", Locations.RelativeWord("Serverraum links"));
        Assert.Equal("right", Locations.RelativeWord("rack right"));
        Assert.Null(Locations.RelativeWord("S03"));
        // Nur ganze Wörter: „Mitte“ in „Mitteltrakt“ ist keine Richtung.
        Assert.Null(Locations.RelativeWord("Mitteltrakt"));
    }

    [Fact]
    public void Abbreviations_are_entered_as_lines_and_stored_as_json()
    {
        var parsed = Locations.ParseLines("NB = New building\n\n AB = Old building ", out var error);
        Assert.Null(error);
        Assert.Equal("AB = Old building\nNB = New building", Locations.ToLines(parsed));
        Assert.Equal(parsed, Locations.ParseAbbreviations(Locations.FormatAbbreviations(parsed)));
        Assert.Equal("Old building", Locations.ParseAbbreviations(Locations.FormatAbbreviations(parsed))["ab"]);

        foreach (var bad in new[] { "AB Old building", "= Old building", "AB =", "A/B = Old building", "AB = Old\nab = again" })
        {
            Assert.Empty(Locations.ParseLines(bad, out var invalid));
            Assert.NotNull(invalid);
        }
        Assert.Empty(Locations.ParseAbbreviations("not json"));
    }

    [Fact]
    public void The_sys_location_command_fits_the_platform()
    {
        Assert.Equal(SwitchPlatform.ProCurve, Locations.PlatformOf("1.3.6.1.4.1.11.2.3.7.11.155", "HP J9729A 2920-48G-POE+ Switch"));
        Assert.Equal(SwitchPlatform.Comware, Locations.PlatformOf("1.3.6.1.4.1.25506.11.1.101", "HPE Comware Platform Software"));
        Assert.Equal(SwitchPlatform.ArubaCx, Locations.PlatformOf("1.3.6.1.4.1.47196.4.1.1.1.200", "Aruba JL635A 8325"));
        Assert.Equal(SwitchPlatform.CiscoIos, Locations.PlatformOf("1.3.6.1.4.1.9.1.1208", "Cisco IOS Software"));
        Assert.Equal(SwitchPlatform.Unknown, Locations.PlatformOf(null, "Some switch"));

        Assert.Equal("snmp-server location \"AB / Server room / S03\"\nwrite memory", Locations.Command(SwitchPlatform.ProCurve, "AB / Server room / S03"));
        Assert.Equal("snmp-agent sys-info location AB / Server room / S03\nsave force", Locations.Command(SwitchPlatform.Comware, "AB / Server room / S03"));
        Assert.Equal("snmp-server system-location \"AB / DV1\"\nwrite memory", Locations.Command(SwitchPlatform.ArubaCx, "AB / \"DV1\""));
        Assert.StartsWith("snmp-server location AB / DV1\n", Locations.Command(SwitchPlatform.CiscoIos, "AB / DV1"));
        Assert.Null(Locations.Command(SwitchPlatform.Unknown, "AB / DV1"));
        // Ein eingefügter Umbruch wird kein zweiter Befehl.
        Assert.Equal("snmp-agent sys-info location AB / DV1 reboot\nsave force", Locations.Command(SwitchPlatform.Comware, "AB / DV1\r\nreboot"));
    }

    [Fact]
    public void Members_at_one_location_are_ordered_by_rack_unit_within_their_places()
    {
        var places = new Dictionary<int, (string, int?)>
        {
            [3] = ("AB / Server room / S03", 30),
            [4] = ("AB / Server room / S03", 38),
            [2] = ("AB / Server room / S04", null),
            [6] = ("ab / server room / S03", 34),
        };
        // 4 (HE 38) und 6 (HE 34) hängen über 3 (HE 30); sie tauschen nur die Plätze, die die drei im Ring haben.
        Assert.Equal([1, 4, 6, 2, 3, 7, 5], SwitchStacks.Arrange([1, 3, 4, 2, 6, 7, 5], places));
        Assert.Equal([1, 3, 4], SwitchStacks.Arrange([1, 3, 4], new Dictionary<int, (string, int?)>()));
    }

    [Fact]
    public async Task Member_locations_are_kept_over_scans_and_order_the_drawing()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        int id, hiddenComputer;
        await using (var context = db.CreateDbContext())
        {
            var device = new NetworkDevice { IpAddress = "10.0.5.1", Name = "sw-core", DetectedKind = DeviceKind.Switch, SnmpResponded = true, Model = "HPE 5900AF-48XG-4QSFP+ Switch",
                StackKind = StackKind.Irf, SysLocation = "AB / Server room / S03", SysObjectId = "1.3.6.1.4.1.25506.11.1.101" };
            context.NetworkDevices.Add(device);
            context.NetworkDevices.Add(new NetworkDevice { IpAddress = "10.0.5.9", Name = "printer", SysLocation = "AB / Office 2" });
            var hidden = new Computer { Name = "srv-hr" };
            context.Computers.Add(hidden);
            await context.SaveChangesAsync();
            hiddenComputer = hidden.Id;
            context.NetworkDevices.Add(new NetworkDevice { IpAddress = "10.0.5.20", Name = "srv-hr-ilo", SysLocation = "HR / Archive", ComputerId = hidden.Id });
            await context.SaveChangesAsync();
            id = device.Id;
            foreach (var member in new[] { 1, 2, 3 })
            {
                context.StackMembers.Add(new StackMember { NetworkDeviceId = id, Number = member, Model = "JC772A", Role = member == 1 ? StackRole.Master : StackRole.Standby });
                foreach (var n in Enumerable.Range(1, 52))
                    context.DevicePorts.Add(new DevicePort { NetworkDeviceId = id, Name = n > 48 ? $"FortyGigE{member}/0/{n}" : $"Ten-GigabitEthernet{member}/0/{n}", IfIndex = member * 100 + n });
            }
            // Ring 1–2–3.
            foreach (var (member, port, to) in new[] { (1, 1, 2), (2, 2, 1), (2, 1, 3), (3, 2, 2), (3, 1, 1), (1, 2, 3) })
                context.StackPorts.Add(new StackPort { NetworkDeviceId = id, Member = member, Port = port, Up = true, NeighborMember = to });
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SetMemberLocationAsync(id, 2, "AB / Server room / S03", 100));
        await service.SetMemberLocationAsync(id, 2, "AB / Server room / S03", 20);
        await service.SetMemberLocationAsync(id, 3, "AB / Server room / S03", 40);
        await service.SetMemberLocationAsync(id, 1, "NB / Server room / S01", null);
        await service.SetMemberLocationAsync(id, 1, " \r\n", null);
        var stored = await service.MemberLocationsAsync(id);
        Assert.Equal([2, 3], stored.Keys.Order());
        Assert.Equal(["AB / Office 2", "AB / Server room / S03", "HR / Archive"], await service.KnownLocationsAsync());
        // Wer nur einen Teil der Rechner sieht, bekommt die Standorte der Geräte anderer Rechner nicht vorgeschlagen.
        Assert.Equal(["AB / Office 2", "AB / Server room / S03"], await service.KnownLocationsAsync(new HashSet<int> { hiddenComputer + 1 }));
        Assert.Contains("HR / Archive", await service.KnownLocationsAsync(new HashSet<int> { hiddenComputer }));

        await service.SetLocationAbbreviationsAsync(new Dictionary<string, string> { ["AB"] = "Old building" });
        Assert.Equal("Old building", (await service.GetLocationAbbreviationsAsync())["AB"]);

        var map = await new CablingMapService(db, new VirtualizationService(db)).BuildAsync();
        var hardware = map.Hardware[id];
        Assert.Equal((SwitchPlatform.Comware, "AB / Server room / S03"), (hardware.Platform, hardware.SysLocation));
        Assert.Equal(40, hardware.Places![3].RackUnit);
        // Im Ring 1, 2, 3; 3 (HE 40) hängt über 2 (HE 20).
        Assert.Equal([1, 3, 2], map.Front(id).Panels.Select(p => p.Member!.Value));

        // Das MCP-Werkzeug nennt die sysLocation, die Standorte der Mitglieder und dieselbe Reihenfolge.
        var tools = new Inventory.Server.Mcp.NetworkTools(service, null!, null!, null!, null!, new CablingMapService(db, new VirtualizationService(db)));
        var json = JsonNode.Parse(JsonSerializer.Serialize(await tools.GetSwitchPorts("sw-core"), new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        Assert.Equal("AB / Server room / S03", (string?)json["switch"]!["location"]);
        Assert.Equal([1, 3, 2], json["stack"]!["order"]!.AsArray().Select(n => (int)n!));
        var three = json["stack"]!["members"]!.AsArray().Single(m => (int)m!["number"]! == 3)!;
        Assert.Equal(("AB / Server room / S03", 40), ((string?)three["location"], (int?)three["rackUnit"]));
        Assert.Null(json["stack"]!["members"]!.AsArray().Single(m => (int)m!["number"]! == 1)!["location"]);
    }
}
