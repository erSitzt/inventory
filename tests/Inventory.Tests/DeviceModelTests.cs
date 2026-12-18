using System.Net;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Devices;

namespace Inventory.Tests;

public class DeviceModelTests
{
    // sysDescr, wie die Geräte sie melden (Zeilenumbrüche der Comware-Switches sind echt).
    private const string Hp1810 = "HP 1810-24G, PL.1.9, eCos-3.0, 1_12_8-customized-h";
    private const string Hp1820 = "HP 1820-24G Switch J9980A, PT.01.06, Linux 3.6.5-79c95a77, U-Boot 2012.10-00116-g3ab515c (Jul 30 2014 - 10:52:01)";
    private const string Hpe1950 = "HPE Comware Platform Software, Software Version 7.1.070, Release 3507P09\nHPE 1950 48G 2SFP+ 2XGT PoE+ Switch\nCopyright (c) 2010-2023 Hewlett Packard Enterprise Development LP";
    private const string Hpe5900 = "HPE Comware Platform Software, Software Version 7.1.045, Release 2432P06\r\nHPE 5900AF-48XGT-4QSFP+ Switch\r\nCopyright (c) 2010-2018 Hewlett Packard Enterprise Development LP";
    private const string Hp2920 = "HP J9729A 2920-48G-POE+ Switch, revision WB.16.10.0022, ROM WB.16.03 (/ws/swbuildm/rel_ajanta_arenal_qaoff/code/build/anm(swbuildm_rel_ajanta_arenal_qaoff_rel_ajanta_arenal)) (Formerly ProCurve)";
    private const string Hp2920Stack = "HP 2920 Switch Stack, revision WB.16.10.0022, ROM WB.16.03 (/ws/swbuildm/rel_ajanta_arenal_qaoff/code/build/anm(swbuildm_rel_ajanta_arenal_qaoff_rel_ajanta_arenal)) (Formerly ProCurve)";

    private const string Oid1810 = "1.3.6.1.4.1.11.2.3.7.11.151";
    private const string Oid1820 = "1.3.6.1.4.1.11.2.3.7.11.168";
    private const string Oid1950 = "1.3.6.1.4.1.25506.11.1.183";

    private static readonly IReadOnlyList<DeviceModelEntry> Table =
    [
        new() { Oid = Oid1810, Name = "HP 1810-24G v2", PartNumber = "J9803A" },
        new() { Oid = Oid1820, Name = "HP 1820-24G", PartNumber = "J9980A" },
        new() { Oid = Oid1950, Name = "HPE 1950 48G 2SFP+ 2XGT PoE+", PartNumber = "JG963A" },
    ];

    private static readonly EntityFacts Entity1950 = new("HPE 1950 48G 2SFP+ 2XGT PoE+ JG963A Software Version 7.1.070", "JG963A", "CN00TEST01", "7.1.070 Release 3507P09", "HPE");

    private static void Check(DeviceFact? fact, string? value, DeviceFactSource? source)
    {
        Assert.Equal(value, fact?.Value);
        Assert.Equal(source, fact?.Source);
    }

    [Fact]
    public void Web_smart_switches_without_entity_mib_take_model_and_part_number_from_the_table_and_firmware_from_sysdescr()
    {
        var hp1810 = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hp1810, SysObjectId = Oid1810 }, Table);
        Check(hp1810.Model, "HP 1810-24G v2", DeviceFactSource.SysObjectId);
        Check(hp1810.PartNumber, "J9803A", DeviceFactSource.SysObjectId);
        Check(hp1810.SerialNumber, null, null);
        Check(hp1810.Firmware, "PL.1.9", DeviceFactSource.SysDescr);

        // Ein führender Punkt an der sysObjectID zählt nicht.
        var hp1820 = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hp1820, SysObjectId = "." + Oid1820 }, Table);
        Check(hp1820.Model, "HP 1820-24G", DeviceFactSource.SysObjectId);
        Check(hp1820.PartNumber, "J9980A", DeviceFactSource.SysObjectId);
        Check(hp1820.SerialNumber, null, null);
        Check(hp1820.Firmware, "PT.01.06", DeviceFactSource.SysDescr);
    }

    [Fact]
    public void Without_a_table_entry_the_sysdescr_pattern_fills_model_and_part_number()
    {
        var hp1820 = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hp1820, SysObjectId = "1.3.6.1.4.1.11.2.3.7.11.32473" }, Table);
        Check(hp1820.Model, "HP 1820-24G", DeviceFactSource.SysDescr);
        Check(hp1820.PartNumber, "J9980A", DeviceFactSource.SysDescr);
        Check(hp1820.Firmware, "PT.01.06", DeviceFactSource.SysDescr);

        var hp1810 = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hp1810 }, []);
        Check(hp1810.Model, "HP 1810-24G", DeviceFactSource.SysDescr);
        Check(hp1810.PartNumber, null, null);
        Check(hp1810.Firmware, "PL.1.9", DeviceFactSource.SysDescr);
    }

    [Fact]
    public void Comware_takes_the_part_number_from_entity_model_name_and_the_model_from_its_description()
    {
        var hpe1950 = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hpe1950, SysObjectId = Oid1950, Entity = Entity1950 }, Table);
        Check(hpe1950.Model, "HPE 1950 48G 2SFP+ 2XGT PoE+", DeviceFactSource.EntityMib);
        Check(hpe1950.PartNumber, "JG963A", DeviceFactSource.EntityMib);
        Check(hpe1950.SerialNumber, "CN00TEST01", DeviceFactSource.EntityMib);
        Check(hpe1950.Firmware, "7.1.070 Release 3507P09", DeviceFactSource.EntityMib);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Comware_sysdescr_gives_model_and_firmware_with_either_line_break(string newline)
    {
        var described = DeviceModels.Describe(Hpe1950.Replace("\n", newline));
        Assert.Equal(new SysDescrModel("HPE 1950 48G 2SFP+ 2XGT PoE+", null, "7.1.070 Release 3507P09"), described);

        // Ohne ENTITY-MIB und ohne Tabelleneintrag bleibt die Firmware gleich der aus der ENTITY-MIB.
        var hpe1950 = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hpe1950.Replace("\n", newline) }, []);
        Check(hpe1950.Model, "HPE 1950 48G 2SFP+ 2XGT PoE+", DeviceFactSource.SysDescr);
        Check(hpe1950.PartNumber, null, null);
        Check(hpe1950.Firmware, Entity1950.SoftwareRevision, DeviceFactSource.SysDescr);
    }

    [Fact]
    public void A_name_in_entity_model_name_is_no_part_number_and_entity_beats_sysdescr()
    {
        // So meldet sich ein 5900AF: Name statt Artikelnummer, und Zeile 2 der sysDescr nennt das falsche Modell.
        var entity = new EntityFacts("HPE 5900AF-48XG-4QSFP+ Switch Software Version 7.1.045", "HPE 5900AF-48XG-4QSFP+ Switch", "CN00TEST02", "7.1.045 Release 2432P06", "HPE");
        var core = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hpe5900, SysObjectId = "1.3.6.1.4.1.25506.11.1.113", Entity = entity }, Table);
        Check(core.Model, "HPE 5900AF-48XG-4QSFP+", DeviceFactSource.EntityMib);
        Check(core.PartNumber, null, null);
        Check(core.Firmware, "7.1.045 Release 2432P06", DeviceFactSource.EntityMib);

        // Ohne Beschreibung gilt der Name aus entPhysicalModelName.
        var bare = DeviceModels.Resolve(new SnmpFacts { Entity = entity with { Description = null } }, []);
        Check(bare.Model, "HPE 5900AF-48XG-4QSFP+", DeviceFactSource.EntityMib);
    }

    [Fact]
    public void ProCurve_entity_and_sysdescr_give_the_same_model()
    {
        var entity = new EntityFacts("HP J9729A 2920-48G-POE+ Switch (Formerly ProCurve)", "J9729A", "SG00TEST03", "WB.16.10.0022", "HP");
        var fromEntity = DeviceModels.Resolve(new SnmpFacts { SysDescr = Hp2920, Entity = entity }, []);
        Check(fromEntity.Model, "HP 2920-48G-POE+", DeviceFactSource.EntityMib);
        Check(fromEntity.PartNumber, "J9729A", DeviceFactSource.EntityMib);
        Check(fromEntity.Firmware, "WB.16.10.0022", DeviceFactSource.EntityMib);

        Assert.Equal(new SysDescrModel("HP 2920-48G-POE+", "J9729A", "WB.16.10.0022"), DeviceModels.Describe(Hp2920));
        // Ein Stack nennt in der sysDescr kein Modell, nur die Firmware.
        Assert.Equal(new SysDescrModel(null, null, "WB.16.10.0022"), DeviceModels.Describe(Hp2920Stack));
        Assert.Equal(new SysDescrModel("Aruba 2930F-24G-4SFP", "JL259A", "WC.16.11.0016"),
            DeviceModels.Describe("Aruba JL259A 2930F-24G-4SFP Switch, revision WC.16.11.0016, ROM WC.16.01.0009"));
    }

    [Fact]
    public void Unknown_devices_stay_empty_and_the_device_mib_beats_the_entity_mib()
    {
        var unknown = DeviceModels.Resolve(new SnmpFacts { SysDescr = "Linux nas-01 4.4.302+ #69057 SMP x86_64", SysObjectId = "1.3.6.1.4.1.8072.3.2.10" }, Table);
        Assert.Equal(new DeviceModelInfo(null, null, null, null), unknown);
        Assert.Null(DeviceModels.Describe("HP ETHERNET MULTI-ENVIRONMENT,ROM none,JETDIRECT,JD153,EEPROM JSI24090006"));

        // Ein Gehäuse, das nur "Chassis" heißt, hat keinen Modellnamen; ein Wort mit Ziffern ist eine Artikelnummer.
        var generic = DeviceModels.Resolve(new SnmpFacts { Entity = new EntityFacts("Chassis", "WS-C2960X-48FPD-L", null, null, null) }, []);
        Check(generic.Model, null, null);
        Check(generic.PartNumber, "WS-C2960X-48FPD-L", DeviceFactSource.EntityMib);

        // Auch mit Nummer ist "Chassis 1" kein Modell: Es verdeckt nicht den Namen aus der sysObjectID-Tabelle.
        var numbered = DeviceModels.Resolve(new SnmpFacts { SysObjectId = Oid1810, Entity = new EntityFacts("Chassis 1", null, null, null, null) }, Table);
        Check(numbered.Model, "HP 1810-24G v2", DeviceFactSource.SysObjectId);
        Assert.Null(DeviceModels.Resolve(new SnmpFacts { Entity = new EntityFacts("Unit #2", null, null, null, null) }, []).Model);
        Assert.Equal("Catalyst 9300-48P", DeviceModels.Resolve(new SnmpFacts { Entity = new EntityFacts("Catalyst 9300-48P", null, null, null, null) }, []).Model?.Value);

        var printer = DeviceModels.Resolve(new SnmpFacts
        {
            Model = "HP LaserJet MFP M426fdn", SerialNumber = "PHB0TEST04", IsPrinter = true,
            Entity = new EntityFacts("HP LaserJet 400", null, "OTHER", "2409081_052610", "HP"),
        }, []);
        Check(printer.Model, "HP LaserJet MFP M426fdn", DeviceFactSource.DeviceMib);
        Check(printer.SerialNumber, "PHB0TEST04", DeviceFactSource.DeviceMib);
        Check(printer.Firmware, "2409081_052610", DeviceFactSource.EntityMib);
    }

    [Theory]
    [InlineData("XGS128_XN01_SFOS", "XGS 128")]
    [InlineData("XGS2100_XN01_SFOS", "XGS 2100")]
    [InlineData("XG86w_XN03_SFOS", "XG 86w")]
    [InlineData("SFVUNL_VM01_SFOS", "SFVUNL")]
    [InlineData("Not Available", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_sophos_model_comes_from_the_device_type(string? type, string? expected) =>
        Assert.Equal(expected, DeviceModels.SophosModel(type));

    [Fact]
    public async Task A_sophos_firewall_reports_model_firmware_serial_and_its_own_uptime()
    {
        // Wie eine XGS 128 antwortet (Seriennummer erfunden): sysDescr und sysUpTime sagen nichts über das Gerät.
        using var agent = new FakeSnmpAgent("public", new()
        {
            ["1.3.6.1.2.1.1.1.0"] = (SnmpValue.OctetString, "Linux localhost 4.14.302 #2 SMP Fri Sep 27 16:12:38 UTC 2024 x86_64"u8.ToArray()),
            ["1.3.6.1.2.1.1.2.0"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.4.1.2604.5")),
            ["1.3.6.1.2.1.1.3.0"] = (SnmpValue.TimeTicks, Ber.EncodeInteger(21_976_293)),
            ["1.3.6.1.2.1.1.5.0"] = (SnmpValue.OctetString, "Sophos XGS SNMP"u8.ToArray()),
            ["1.3.6.1.2.1.4.1.0"] = (SnmpValue.Integer, Ber.EncodeInteger(1)),
            ["1.3.6.1.4.1.2604.5.1.1.1.0"] = (SnmpValue.OctetString, "X12000TEST0001"u8.ToArray()),
            ["1.3.6.1.4.1.2604.5.1.1.2.0"] = (SnmpValue.OctetString, "XGS128_XN01_SFOS"u8.ToArray()),
            ["1.3.6.1.4.1.2604.5.1.1.3.0"] = (SnmpValue.OctetString, "21.0.0 GA-Build169"u8.ToArray()),
            ["1.3.6.1.4.1.2604.5.1.1.4.0"] = (SnmpValue.OctetString, "X12000TEST0001"u8.ToArray()),
            ["1.3.6.1.4.1.2604.5.1.1.5.0"] = (SnmpValue.OctetString, "Not Available"u8.ToArray()),
            ["1.3.6.1.4.1.2604.5.1.2.2.0"] = (SnmpValue.TimeTicks, Ber.EncodeInteger(49_047_374)),
        });
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);
        Assert.NotNull(facts);
        Assert.Equal(490_473, facts.UptimeSeconds);

        var info = DeviceModels.Resolve(facts, []);
        Check(info.Model, "XGS 128", DeviceFactSource.DeviceMib);
        Check(info.SerialNumber, "X12000TEST0001", DeviceFactSource.DeviceMib);
        Check(info.Firmware, "21.0.0 GA-Build169", DeviceFactSource.DeviceMib);
        Check(info.PartNumber, null, null);

        var kind = DeviceClassifier.Classify(new DeviceObservation { IpAddress = "1", Snmp = facts }, null);
        Assert.Equal((DeviceKind.Firewall, "Sophos"), (kind.Kind, kind.Manufacturer));
    }

    [Fact]
    public async Task Without_sophos_values_the_agent_uptime_stays()
    {
        using var agent = new FakeSnmpAgent("public", new()
        {
            ["1.3.6.1.2.1.1.1.0"] = (SnmpValue.OctetString, "Linux localhost"u8.ToArray()),
            ["1.3.6.1.2.1.1.2.0"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.4.1.2604.5")),
            ["1.3.6.1.2.1.1.3.0"] = (SnmpValue.TimeTicks, Ber.EncodeInteger(21_976_293)),
            ["1.3.6.1.4.1.2604.5.1.1.2.0"] = (SnmpValue.OctetString, "Not Available"u8.ToArray()),
            // 0 Ticks kann nicht stimmen, solange der Agent schon läuft.
            ["1.3.6.1.4.1.2604.5.1.2.2.0"] = (SnmpValue.TimeTicks, Ber.EncodeInteger(0)),
        });
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);
        Assert.NotNull(facts);
        Assert.Equal(219_762, facts.UptimeSeconds);
        Assert.Null(facts.Model);
        Assert.Null(facts.SerialNumber);
    }

    [Theory]
    [InlineData("HPE", "HP 1810-24G v2", "J9803A", "HP 1810-24G v2 (J9803A)")]
    [InlineData("HP", "HPE 1950 48G 2SFP+ 2XGT PoE+", "JG963A", "HPE 1950 48G 2SFP+ 2XGT PoE+ (JG963A)")]
    [InlineData("Kyocera", "TASKalfa 2553ci", null, "Kyocera TASKalfa 2553ci")]
    [InlineData("Cisco", null, "WS-C2960X-48FPD-L", "Cisco WS-C2960X-48FPD-L")]
    [InlineData("HP", "HP 2920-48G-POE+ J9729A", "J9729A", "HP 2920-48G-POE+ J9729A")]
    public void The_device_list_names_the_maker_once_and_the_product_number_in_brackets(string maker, string? model, string? part, string expected) =>
        Assert.Equal(expected, Inventory.Server.Components.Pages.Devices.MakeAndModel(new NetworkDevice { IpAddress = "1", Manufacturer = maker, Model = model, PartNumber = part }));

    [Fact]
    public void Every_shipped_table_entry_is_valid_and_each_oid_appears_once()
    {
        var entries = DeviceModels.All;
        Assert.NotEmpty(entries);
        Assert.All(entries, e => Assert.EndsWith(".json", e.File));
        var twice = entries.GroupBy(e => e.Oid).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(twice.Count == 0, "in the table more than once: " + string.Join(", ", twice));
    }

    [Fact]
    public void The_shipped_table_knows_the_v1810_48g()
    {
        var entry = DeviceModels.Find("1.3.6.1.4.1.11.2.3.7.11.134");
        Assert.Equal("HP V1810-48G", entry?.Name);
        Assert.Equal("J9660A", entry?.PartNumber);
    }

    [Theory]
    [InlineData("""[{ "oid": "1.3.6.1.4.1.11.2.3.7.11.x", "name": "HP 1820-24G" }]""", "is not a numeric OID")]
    [InlineData("""[{ "oid": "1.3.6.1.4.1.11.2.3.7.11.168" }]""", "neither a name nor a part number")]
    [InlineData("""{ "oid": "1.3.6.1.4.1.11.2.3.7.11.168" }""", "test.json")]
    public void Broken_table_files_are_refused(string json, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => DeviceModels.Parse(json, "test.json")).Message);
}

public class DeviceModelScanTests
{
    private const string Ip = "10.0.0.2";
    private const string Oid1950 = "1.3.6.1.4.1.25506.11.1.183";
    private const string Comware = "HPE Comware Platform Software, Software Version 7.1.070, Release 3507P09\r\nHPE 1950 48G 2SFP+ 2XGT PoE+ Switch\r\nCopyright (c) 2010-2023 Hewlett Packard Enterprise Development LP";
    private static readonly EntityFacts Entity = new("HPE 1950 48G 2SFP+ 2XGT PoE+ JG963A Software Version 7.1.070", "JG963A", "CN00TEST01", "7.1.070 Release 3507P09", "HPE");

    private static DeviceObservation Scan(SnmpFacts snmp) => new() { IpAddress = Ip, PingReply = true, OpenPorts = [22], Snmp = snmp };

    [Fact]
    public async Task A_scan_splits_an_old_part_number_model_keeps_better_sources_and_a_new_device_replaces_everything()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        // So stand ein Comware-Switch vor der Quellenangabe in der Datenbank: die Artikelnummer als Modell. Die Migration hat
        // die Werte als Scan-Werte übernommen.
        await using (var context = db.CreateDbContext())
        {
            context.NetworkDevices.Add(new NetworkDevice
            {
                IpAddress = Ip, Model = "JG963A", SerialNumber = "CN00TEST01", Firmware = "7.1.070 Release 3507P09", SysObjectId = Oid1950, SnmpResponded = true,
                ScannedModel = "JG963A", ScannedSerialNumber = "CN00TEST01", ScannedFirmware = "7.1.070 Release 3507P09",
            });
            await context.SaveChangesAsync();
        }

        // Diesmal geht die ENTITY-MIB verloren: Name aus Tabelle bzw. sysDescr, die Seriennummer bleibt; die Artikelnummer ist nicht mehr das Modell.
        await service.StoreAsync(null, [Scan(new SnmpFacts { SysDescr = Comware, SysObjectId = Oid1950, BridgePorts = 52 })], default);
        var device = Assert.Single(await service.ListAsync());
        Assert.Equal(("HPE 1950 48G 2SFP+ 2XGT PoE+", DeviceFactSource.SysObjectId), (device.Model, device.ModelSource));
        Assert.Equal(("JG963A", DeviceFactSource.SysObjectId), (device.PartNumber, device.PartNumberSource));
        Assert.Equal(("CN00TEST01", (DeviceFactSource?)null), (device.SerialNumber, device.SerialNumberSource));
        Assert.Equal(("7.1.070 Release 3507P09", DeviceFactSource.SysDescr), (device.Firmware, device.FirmwareSource));
        Assert.Equal("HPE 1950 48G 2SFP+ 2XGT PoE+ (JG963A)", device.ModelText);

        // Mit ENTITY-MIB gilt diese; fehlt sie danach wieder, bleiben ihre Werte (die sysDescr ist die schlechtere Quelle).
        await service.StoreAsync(null, [Scan(new SnmpFacts { SysDescr = Comware, SysObjectId = Oid1950, BridgePorts = 52, Entity = Entity })], default);
        await service.StoreAsync(null, [Scan(new SnmpFacts { SysDescr = Comware.Replace("3507P09", "3510"), SysObjectId = Oid1950, BridgePorts = 52 })], default);
        device = Assert.Single(await service.ListAsync());
        Assert.Equal(("HPE 1950 48G 2SFP+ 2XGT PoE+", DeviceFactSource.EntityMib), (device.Model, device.ModelSource));
        Assert.Equal(("JG963A", DeviceFactSource.EntityMib), (device.PartNumber, device.PartNumberSource));
        Assert.Equal(("CN00TEST01", DeviceFactSource.EntityMib), (device.SerialNumber, device.SerialNumberSource));
        Assert.Equal(("7.1.070 Release 3507P09", DeviceFactSource.EntityMib), (device.Firmware, device.FirmwareSource));

        // Unter der Adresse meldet sich ein anderes Gerät (andere sysObjectID): nur dessen Werte zählen, auch die leeren.
        await service.StoreAsync(null, [Scan(new SnmpFacts
        {
            SysDescr = "HP 1820-24G Switch J9980A, PT.01.06, Linux 3.6.5-79c95a77, U-Boot 2012.10-00116-g3ab515c (Jul 30 2014 - 10:52:01)",
            SysObjectId = "1.3.6.1.4.1.11.2.3.7.11.168", BridgePorts = 26,
        })], default);
        device = Assert.Single(await service.ListAsync());
        Assert.Equal(("HP 1820-24G", DeviceFactSource.SysObjectId), (device.Model, device.ModelSource));
        Assert.Equal(("J9980A", DeviceFactSource.SysObjectId), (device.PartNumber, device.PartNumberSource));
        Assert.Null(device.SerialNumber);
        Assert.Equal(("PT.01.06", DeviceFactSource.SysDescr), (device.Firmware, device.FirmwareSource));
    }

    [Fact]
    public async Task A_value_entered_by_hand_survives_scans_shows_a_different_scan_and_goes_back_to_the_scan_value()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var hp1810 = new SnmpFacts { SysDescr = "HP 1810-24G, PL.1.9, eCos-3.0, 1_12_8-customized-h", SysObjectId = "1.3.6.1.4.1.11.2.3.7.11.151", BridgePorts = 26 };
        await service.StoreAsync(null, [Scan(hp1810)], default);
        var device = Assert.Single(await service.ListAsync());
        Assert.Equal(("PL.1.9", DeviceFactSource.SysDescr), (device.Firmware, device.FirmwareSource));

        // Seriennummer vom Typenschild, Firmware nach einem Update von Hand; ein leerer Wert ändert nichts an einem Feld des Scans.
        await service.SetFactsAsync(device.Id, new Dictionary<DeviceFactField, string?>
        {
            [DeviceFactField.SerialNumber] = " CN00TEST02 ", [DeviceFactField.Firmware] = "PL.1.10", [DeviceFactField.Model] = "",
        });
        await service.StoreAsync(null, [Scan(hp1810)], default);
        device = Assert.Single(await service.ListAsync());
        Assert.Equal(("HP 1810-24G v2", DeviceFactSource.SysObjectId), (device.Model, device.ModelSource));
        Assert.Equal(("CN00TEST02", DeviceFactSource.Manual), (device.SerialNumber, device.SerialNumberSource));
        Assert.Equal(("PL.1.10", DeviceFactSource.Manual), (device.Firmware, device.FirmwareSource));
        var facts = device.Facts().ToDictionary(f => f.Field);
        Assert.True(facts[DeviceFactField.Firmware].Deviates);
        Assert.Equal(("PL.1.9", DeviceFactSource.SysDescr), (facts[DeviceFactField.Firmware].Scanned, facts[DeviceFactField.Firmware].ScannedSource));
        // Der Scan kennt keine Seriennummer: nichts weicht ab.
        Assert.False(facts[DeviceFactField.SerialNumber].Deviates);

        // Zurück zum Scan: die Firmware des letzten Scans, die Seriennummer ist wieder leer.
        await service.SetFactsAsync(device.Id, new Dictionary<DeviceFactField, string?> { [DeviceFactField.Firmware] = null, [DeviceFactField.SerialNumber] = " " });
        device = Assert.Single(await service.ListAsync());
        Assert.Equal(("PL.1.9", DeviceFactSource.SysDescr), (device.Firmware, device.FirmwareSource));
        Assert.Equal((null, null), (device.SerialNumber, device.SerialNumberSource));

        await Assert.ThrowsAsync<ArgumentException>(() => service.SetFactsAsync(device.Id,
            new Dictionary<DeviceFactField, string?> { [DeviceFactField.Model] = new string('x', DeviceService.MaxFact + 1) }));

        // Meldet sich unter der Adresse ein anderes Gerät, gehörten die Werte von Hand zum alten: Es gilt nur der neue Scan.
        await service.SetFactsAsync(device.Id, new Dictionary<DeviceFactField, string?> { [DeviceFactField.SerialNumber] = "CN00TEST02" });
        await service.StoreAsync(null, [Scan(new SnmpFacts
        {
            SysDescr = "HP 1820-24G Switch J9980A, PT.01.06, Linux 3.6.5-79c95a77, U-Boot 2012.10-00116-g3ab515c (Jul 30 2014 - 10:52:01)",
            SysObjectId = "1.3.6.1.4.1.11.2.3.7.11.168", BridgePorts = 26,
        })], default);
        device = Assert.Single(await service.ListAsync());
        Assert.Equal((null, null), (device.SerialNumber, device.SerialNumberSource));
        Assert.Equal(("HP 1820-24G", DeviceFactSource.SysObjectId), (device.Model, device.ModelSource));
    }

    [Fact]
    public async Task An_own_table_entry_names_devices_the_shipped_table_does_not_know_and_wins_over_it()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        // Eine sysObjectID unter der Enterprise-Nummer für Dokumentation (RFC 5612), die die mitgelieferte Tabelle nicht kennt.
        var unknown = new SnmpFacts { SysDescr = "Example switch firmware 1.0", SysObjectId = "1.3.6.1.4.1.32473.1.2", BridgePorts = 10 };
        await service.StoreAsync(null, [Scan(unknown)], default);
        var device = Assert.Single(await service.ListAsync());
        Assert.Null(device.Model);

        // Modell von Hand, dann als eigener Eintrag übernommen: der nächste Scan liefert es aus der Tabelle.
        await service.SetFactsAsync(device.Id, new Dictionary<DeviceFactField, string?> { [DeviceFactField.Model] = "Example 10", [DeviceFactField.PartNumber] = "EX10A" });
        var entry = await service.AdoptModelAsync(device.Id);
        Assert.Equal(("1.3.6.1.4.1.32473.1.2", "Example 10", "EX10A"), (entry.Oid, entry.Name, entry.PartNumber));
        await service.SetFactsAsync(device.Id, new Dictionary<DeviceFactField, string?> { [DeviceFactField.Model] = null, [DeviceFactField.PartNumber] = null });
        await service.StoreAsync(null, [Scan(unknown)], default);
        device = Assert.Single(await service.ListAsync());
        Assert.Equal(("Example 10", DeviceFactSource.SysObjectId), (device.Model, device.ModelSource));
        Assert.Equal(("EX10A", DeviceFactSource.SysObjectId), (device.PartNumber, device.PartNumberSource));

        // Ein eigener Eintrag für eine mitgelieferte sysObjectID gilt vor dem mitgelieferten.
        await service.SetOwnModelsAsync([.. await service.GetOwnModelsAsync(), new DeviceModelEntry { Oid = "1.3.6.1.4.1.11.2.3.7.11.151", Name = "Renamed 1810" }]);
        await service.StoreAsync(null, [Scan(new SnmpFacts { SysDescr = "HP 1810-24G, PL.1.9, eCos-3.0, 1_12_8-customized-h", SysObjectId = "1.3.6.1.4.1.11.2.3.7.11.151" })], default);
        device = Assert.Single(await service.ListAsync());
        Assert.Equal(("Renamed 1810", DeviceFactSource.SysObjectId), (device.Model, device.ModelSource));
        Assert.Equal(2, (await service.GetOwnModelsAsync()).Count);
    }

    [Theory]
    [InlineData("1.3.6.1.4.1.32473.1 = Example 10; EX10A", "1.3.6.1.4.1.32473.1", "Example 10", "EX10A")]
    [InlineData(" .1.3.6.1.4.1.32473.1 = Example 10 ", "1.3.6.1.4.1.32473.1", "Example 10", null)]
    [InlineData("1.3.6.1.4.1.32473.1 = ; EX10A", "1.3.6.1.4.1.32473.1", null, "EX10A")]
    public void Own_entries_are_read_from_lines_and_written_back(string line, string oid, string? name, string? part)
    {
        var entry = Assert.Single(DeviceModels.ParseLines($"\n{line}\n", out var invalid));
        Assert.Null(invalid);
        Assert.Equal((oid, name, part), (entry.Oid, entry.Name, entry.PartNumber));
        var again = Assert.Single(DeviceModels.ParseLines(DeviceModels.ToLines([entry]), out _));
        Assert.Equal((entry.Oid, entry.Name, entry.PartNumber), (again.Oid, again.Name, again.PartNumber));
        // Als JSON im Format der Dateien in models.
        Assert.Equal(entry.Oid, Assert.Single(DeviceModels.Parse(DeviceModels.ToJson([entry])!, "test")).Oid);
    }

    [Theory]
    [InlineData("not an oid = Example")]
    [InlineData("1.3.6.1.4.1.32473.1 = ;")]
    [InlineData("1.3.6.1.4.1.32473.1")]
    [InlineData("1.3.6.1.4.1.32473.1 = A\n1.3.6.1.4.1.32473.1 = B")]
    public void Invalid_own_entries_name_the_line(string text)
    {
        Assert.Empty(DeviceModels.ParseLines(text, out var invalid));
        Assert.NotNull(invalid);
    }
}
