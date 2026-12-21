using System.Net;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Remoting.Devices;

namespace Inventory.Tests;

public class SnmpV3Tests
{
    private static readonly Dictionary<string, (byte Type, byte[] Data)> SystemGroup = new()
    {
        ["1.3.6.1.2.1.1.1.0"] = (SnmpValue.OctetString, "Test switch"u8.ToArray()),
        ["1.3.6.1.2.1.1.2.0"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.4.1.11.2.3.7.11.181")),
        ["1.3.6.1.2.1.1.5.0"] = (SnmpValue.OctetString, "sw-test"u8.ToArray()),
    };

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    [Fact]
    public void Keys_are_localized_as_in_rfc_3414()
    {
        // RFC 3414 A.3.1 und A.3.2: Passwort "maplesyrup", Engine-ID 00…02.
        var engine = Hex("000000000000000000000002");
        Assert.Equal(Hex("526f5eed9fcce26f8964c2930787d82b"), Usm.LocalizedKey(SnmpAuthProtocol.Md5, "maplesyrup", engine));
        Assert.Equal(Hex("6695febc9288e36282235fc7151f128497b38f3f"), Usm.LocalizedKey(SnmpAuthProtocol.Sha1, "maplesyrup", engine));
    }

    [Fact]
    public void Privacy_keys_are_extended_where_the_hash_is_too_short()
    {
        var engine = Hex("000000000000000000000002");
        var kul = Usm.LocalizedKey(SnmpAuthProtocol.Sha1, "maplesyrup", engine);
        var blumenthal = Usm.PrivacyKey(SnmpAuthProtocol.Sha1, SnmpPrivProtocol.Aes256, "maplesyrup", engine);
        var reeder = Usm.PrivacyKey(SnmpAuthProtocol.Sha1, SnmpPrivProtocol.Aes256Cisco, "maplesyrup", engine);
        Assert.Equal(32, blumenthal.Length);
        Assert.Equal(kul, blumenthal[..20]);
        Assert.Equal(kul, reeder[..20]);
        Assert.NotEqual(blumenthal[20..], reeder[20..]);
        // Ab SHA-256 reicht der Schlüssel, beide Arten ergeben dasselbe.
        Assert.Equal(Usm.PrivacyKey(SnmpAuthProtocol.Sha256, SnmpPrivProtocol.Aes256, "maplesyrup", engine),
            Usm.PrivacyKey(SnmpAuthProtocol.Sha256, SnmpPrivProtocol.Aes256Cisco, "maplesyrup", engine));
        Assert.Equal(16, Usm.PrivacyKey(SnmpAuthProtocol.Md5, SnmpPrivProtocol.Des, "maplesyrup", engine).Length);
    }

    [Theory]
    [InlineData(SnmpPrivProtocol.Des)]
    [InlineData(SnmpPrivProtocol.Aes128)]
    [InlineData(SnmpPrivProtocol.Aes192)]
    [InlineData(SnmpPrivProtocol.Aes256)]
    public void Encryption_round_trips_with_any_length(SnmpPrivProtocol privacy)
    {
        var key = Usm.PrivacyKey(SnmpAuthProtocol.Sha1, privacy, "maplesyrup", Hex("000000000000000000000002"));
        foreach (var length in new[] { 1, 15, 16, 17, 100 })
        {
            var plain = Enumerable.Range(0, length).Select(i => (byte)i).ToArray();
            var encrypted = Usm.Encrypt(privacy, key, 3, 12345, 42, plain, out var salt);
            Assert.Equal(8, salt.Length);
            Assert.NotEqual(plain, encrypted[..length]);
            // DES füllt auf ganze Blöcke auf; gelesen wird nur bis zum Ende der BER-Struktur.
            Assert.Equal(plain, Usm.Decrypt(privacy, key, 3, 12345, salt, encrypted)[..length]);
        }
    }

    public static TheoryData<SnmpAuthProtocol, SnmpPrivProtocol> Levels()
    {
        var data = new TheoryData<SnmpAuthProtocol, SnmpPrivProtocol>();
        foreach (var auth in Enum.GetValues<SnmpAuthProtocol>().Where(a => a != SnmpAuthProtocol.None))
            foreach (var privacy in Enum.GetValues<SnmpPrivProtocol>())
                data.Add(auth, privacy);
        data.Add(SnmpAuthProtocol.None, SnmpPrivProtocol.None);
        return data;
    }

    [Theory]
    [MemberData(nameof(Levels))]
    public async Task Devices_answer_over_snmpv3(SnmpAuthProtocol auth, SnmpPrivProtocol privacy)
    {
        var user = new SnmpV3User("monitor", auth, auth == SnmpAuthProtocol.None ? null : "auth-pass-1",
            privacy, privacy == SnmpPrivProtocol.None ? null : "priv-pass-1");
        using var agent = new FakeSnmpAgent("not-used", SystemGroup, [user]);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, new SnmpCredentials([], [user]), CancellationToken.None, agent.Port);
        Assert.NotNull(facts);
        Assert.Equal(3, facts.Version);
        Assert.Equal("monitor", facts.User);
        Assert.Null(facts.Community);
        Assert.Equal("sw-test", facts.SysName);
    }

    [Fact]
    public async Task A_wrong_password_falls_back_to_the_next_user_and_the_communities()
    {
        var real = new SnmpV3User("monitor", SnmpAuthProtocol.Sha256, "auth-pass-1", SnmpPrivProtocol.Aes128, "priv-pass-1");
        using var agent = new FakeSnmpAgent("public", SystemGroup, [real]);

        var wrong = real with { AuthPassword = "wrong-pass" };
        var other = real with { Name = "nobody" };
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, new SnmpCredentials([], [wrong, other, real]), CancellationToken.None, agent.Port);
        Assert.Equal("monitor", facts?.User);
        Assert.Contains("1.3.6.1.6.3.15.1.1.5.0", agent.Reports); // falsche Prüfsumme
        Assert.Contains("1.3.6.1.6.3.15.1.1.3.0", agent.Reports); // unbekannter Benutzer

        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, new SnmpCredentials(["public"], [wrong]), CancellationToken.None, agent.Port);
        Assert.Equal((1, "public", (string?)null), (facts?.Version, facts?.Community, facts?.User));
    }

    [Fact]
    public async Task Users_with_short_passwords_are_skipped()
    {
        Assert.False(SnmpCollector.Usable(new SnmpV3User("a", SnmpAuthProtocol.Sha1, "short")));
        Assert.False(SnmpCollector.Usable(new SnmpV3User("a", SnmpAuthProtocol.Sha1, "long-enough", SnmpPrivProtocol.Aes128, "short")));
        Assert.False(SnmpCollector.Usable(new SnmpV3User("a", SnmpAuthProtocol.None, null, SnmpPrivProtocol.Aes128, "long-enough")));
        Assert.True(SnmpCollector.Usable(new SnmpV3User("a")));

        using var agent = new FakeSnmpAgent("public", SystemGroup);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback,
            new SnmpCredentials(["public"], [new SnmpV3User("a", SnmpAuthProtocol.Sha1, "short")]), CancellationToken.None, agent.Port);
        Assert.Equal(1, facts?.Version);
        Assert.Empty(agent.Reports); // keine Entdeckung für SNMPv3
    }

    [Fact]
    public async Task Unprotected_responses_to_a_protected_request_are_ignored()
    {
        // Eine Antwort ohne Prüfsumme könnte jeder im Netz schicken; der Client wartet weiter und gibt dann auf.
        var user = new SnmpV3User("monitor", SnmpAuthProtocol.Sha256, "auth-pass-1", SnmpPrivProtocol.Aes128, "priv-pass-1");
        using var agent = new FakeSnmpAgent("public", SystemGroup, [user], unprotectedResponses: true);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, new SnmpCredentials(["public"], [user]), CancellationToken.None, agent.Port);
        Assert.Equal((1, (string?)null), (facts?.Version, facts?.User));
    }

    [Fact]
    public async Task A_device_without_time_in_the_discovery_is_synchronized_by_its_report()
    {
        var user = new SnmpV3User("monitor", SnmpAuthProtocol.Sha1, "auth-pass-1", SnmpPrivProtocol.Des, "priv-pass-1");
        using var agent = new FakeSnmpAgent("public", SystemGroup, [user], hideTimeInDiscovery: true);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, new SnmpCredentials([], [user]), CancellationToken.None, agent.Port);
        Assert.Equal("monitor", facts?.User);
        Assert.Contains(SnmpV3Session.NotInTimeWindow, agent.Reports);
    }

    [Fact]
    public async Task Walks_use_getbulk_and_fall_back_to_getnext()
    {
        var table = new Dictionary<string, (byte Type, byte[] Data)>(SystemGroup);
        for (var i = 1; i <= 60; i++)
            table[$"1.3.6.1.2.1.31.1.1.1.1.{i}"] = (SnmpValue.OctetString, System.Text.Encoding.UTF8.GetBytes($"port{i}"));
        table["1.3.6.1.2.1.31.1.1.1.2.1"] = (SnmpValue.Integer, Ber.EncodeInteger(1));

        using (var agent = new FakeSnmpAgent("public", table))
        {
            var values = await new SnmpClient(IPAddress.Loopback, "public", SnmpClient.V2c, TimeSpan.FromSeconds(2), agent.Port)
                .WalkAsync("1.3.6.1.2.1.31.1.1.1.1", 1000, CancellationToken.None);
            Assert.Equal(60, values.Count);
            Assert.Equal("port60", values[^1].AsText());
            Assert.True(agent.Requests[SnmpMessage.GetBulkRequest] <= 3);
            Assert.False(agent.Requests.ContainsKey(SnmpMessage.GetNextRequest));
        }
        using (var agent = new FakeSnmpAgent("public", table, bulk: false))
        {
            var values = await new SnmpClient(IPAddress.Loopback, "public", SnmpClient.V2c, TimeSpan.FromSeconds(2), agent.Port)
                .WalkAsync("1.3.6.1.2.1.31.1.1.1.1", 1000, CancellationToken.None);
            Assert.Equal(60, values.Count);
            Assert.True(agent.Requests[SnmpMessage.GetNextRequest] >= 60);
        }
        using (var agent = new FakeSnmpAgent("public", table, dropBulk: true))
        {
            var values = await new SnmpClient(IPAddress.Loopback, "public", SnmpClient.V2c, TimeSpan.FromMilliseconds(300), agent.Port)
                .WalkAsync("1.3.6.1.2.1.31.1.1.1.1", 1000, CancellationToken.None);
            Assert.Equal(60, values.Count);
        }
        using (var agent = new FakeSnmpAgent("public", table))
        {
            // SNMP v1 kennt kein GETBULK.
            var values = await new SnmpClient(IPAddress.Loopback, "public", SnmpClient.V1, TimeSpan.FromSeconds(2), agent.Port)
                .WalkAsync("1.3.6.1.2.1.31.1.1.1.1", 10, CancellationToken.None);
            Assert.Equal(10, values.Count);
            Assert.False(agent.Requests.ContainsKey(SnmpMessage.GetBulkRequest));
        }
    }

    /// <summary>Ein Switch mit LLDP-Nachbarn, Portnamen und MAC-Tabelle (Q-BRIDGE).</summary>
    private static Dictionary<string, (byte Type, byte[] Data)> SwitchTable()
    {
        static (byte, byte[]) Text(string text) => (SnmpValue.OctetString, System.Text.Encoding.UTF8.GetBytes(text));
        static (byte, byte[]) Number(long value) => (SnmpValue.Integer, Ber.EncodeInteger(value));
        static (byte, byte[]) Bytes(params byte[] data) => (SnmpValue.OctetString, data);
        const string rem = "1.0.8802.1.1.2.1.4.1.1";
        const string time = "3000000000"; // TimeTicks über int.MaxValue
        var table = new Dictionary<string, (byte Type, byte[] Data)>(SystemGroup)
        {
            ["1.3.6.1.2.1.17.1.2.0"] = Number(3), // dot1dBaseNumPorts: ein Switch
            ["1.0.8802.1.1.2.1.3.1.0"] = Number(4),
            ["1.0.8802.1.1.2.1.3.2.0"] = Bytes(0x94, 0x18, 0x82, 0, 0, 1),
            // Port 1: weiterer Switch mit Verwaltungsadresse; Port 2: Telefon, Chassis als Netzadresse, Port als MAC.
            [$"{rem}.4.{time}.1.1"] = Number(4), [$"{rem}.5.{time}.1.1"] = Bytes(0x94, 0x18, 0x82, 0, 0, 2),
            [$"{rem}.6.{time}.1.1"] = Number(5), [$"{rem}.7.{time}.1.1"] = Text("1/1/25"), [$"{rem}.8.{time}.1.1"] = Text("Uplink"),
            [$"{rem}.9.{time}.1.1"] = Text("sw-core"), [$"{rem}.10.{time}.1.1"] = Text("Core switch"),
            [$"{rem}.11.{time}.1.1"] = Bytes(0x28, 0), [$"{rem}.12.{time}.1.1"] = Bytes(0x20, 0),
            [$"{rem}.4.{time}.2.3"] = Number(5), [$"{rem}.5.{time}.2.3"] = Bytes(1, 192, 0, 2, 70),
            [$"{rem}.6.{time}.2.3"] = Number(3), [$"{rem}.7.{time}.2.3"] = Bytes(0x80, 0x5E, 0xC0, 0, 0, 0x70),
            [$"{rem}.9.{time}.2.3"] = Text("phone-1"), [$"{rem}.12.{time}.2.3"] = Bytes(0x24, 0),
            [$"1.0.8802.1.1.2.1.4.2.1.3.{time}.1.1.1.4.192.0.2.10"] = Number(2),
            // Port 105 ist kein Bridge-Port: manche Geräte zählen LLDP-Ports nach ifIndex.
            [$"{rem}.4.{time}.105.4"] = Number(4), [$"{rem}.5.{time}.105.4"] = Bytes(0x94, 0x18, 0x82, 0, 0, 3),
            [$"{rem}.9.{time}.105.4"] = Text("sw-edge"), [$"{rem}.12.{time}.105.4"] = Bytes(0x20, 0),
            ["1.3.6.1.2.1.31.1.1.1.1.105"] = Text("Te1/1/1"),
            // Bridge-Port 1, 2, 3 → ifIndex 101, 102, 103 → Namen.
            ["1.3.6.1.2.1.31.1.1.1.1.101"] = Text("Gi1/0/1"), ["1.3.6.1.2.1.31.1.1.1.1.102"] = Text("Gi1/0/2"), ["1.3.6.1.2.1.31.1.1.1.1.103"] = Text("Gi1/0/3"),
            ["1.3.6.1.2.1.17.1.4.1.2.1"] = Number(101), ["1.3.6.1.2.1.17.1.4.1.2.2"] = Number(102), ["1.3.6.1.2.1.17.1.4.1.2.3"] = Number(103),
            // Ports: drei Ethernet-Ports, ein Bündel, ein VLAN-Interface (zählt nicht); Port 3 ohne Link.
            ["1.3.6.1.2.1.2.2.1.3.101"] = Number(6), ["1.3.6.1.2.1.2.2.1.3.102"] = Number(6), ["1.3.6.1.2.1.2.2.1.3.103"] = Number(6),
            ["1.3.6.1.2.1.2.2.1.3.105"] = Number(6), ["1.3.6.1.2.1.2.2.1.3.200"] = Number(161), ["1.3.6.1.2.1.2.2.1.3.300"] = Number(136),
            // Das Bündel hat kein ifName: dafür ifDescr. Wo es ein ifName gibt, bleibt das.
            ["1.3.6.1.2.1.31.1.1.1.1.200"] = Text(""), ["1.3.6.1.2.1.31.1.1.1.1.300"] = Text("Vlan10"),
            ["1.3.6.1.2.1.2.2.1.2.200"] = Text("Po1"), ["1.3.6.1.2.1.2.2.1.2.101"] = Text("GigabitEthernet1/0/1"),
            ["1.3.6.1.2.1.2.2.1.8.101"] = Number(1), ["1.3.6.1.2.1.2.2.1.8.102"] = Number(1), ["1.3.6.1.2.1.2.2.1.8.103"] = Number(2),
            ["1.3.6.1.2.1.2.2.1.8.105"] = Number(1), ["1.3.6.1.2.1.2.2.1.8.200"] = Number(7), ["1.3.6.1.2.1.2.2.1.8.300"] = Number(1),
            ["1.3.6.1.2.1.31.1.1.1.15.101"] = (SnmpValue.Gauge32, Ber.EncodeInteger(1000)), ["1.3.6.1.2.1.31.1.1.1.15.102"] = (SnmpValue.Gauge32, Ber.EncodeInteger(0)),
            ["1.3.6.1.2.1.31.1.1.1.15.103"] = (SnmpValue.Gauge32, Ber.EncodeInteger(0)), ["1.3.6.1.2.1.31.1.1.1.15.105"] = (SnmpValue.Gauge32, Ber.EncodeInteger(10000)),
            // ifSpeed: Gi1/0/2 meldet keine ifHighSpeed, aber 100 Mbit/s hier; der inaktive Gi1/0/3 bleibt ohne Geschwindigkeit.
            ["1.3.6.1.2.1.2.2.1.5.102"] = (SnmpValue.Gauge32, Ber.EncodeInteger(100_000_000)), ["1.3.6.1.2.1.2.2.1.5.103"] = (SnmpValue.Gauge32, Ber.EncodeInteger(1_000_000_000)),
            ["1.3.6.1.2.1.31.1.1.1.18.101"] = Text("Uplink core "), ["1.3.6.1.2.1.31.1.1.1.18.102"] = Text(""),
            // MAU-MIB (Index ifIndex.MAU): 1000BASE-T an RJ45, 10GBASE-SR an LC, 100BASE-TX ohne Angabe der Buchse, ohne Link kein Typ (0.0).
            ["1.3.6.1.2.1.26.2.1.1.3.101.1"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.2.1.26.4.30")),
            ["1.3.6.1.2.1.26.2.1.1.3.102.1"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.2.1.26.4.16")),
            ["1.3.6.1.2.1.26.2.1.1.3.103.1"] = (SnmpValue.ObjectId, Ber.EncodeOid("0.0")),
            ["1.3.6.1.2.1.26.2.1.1.3.105.2"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.2.1.26.4.36")),
            ["1.3.6.1.2.1.26.2.2.1.2.101.1.1"] = Number(2), ["1.3.6.1.2.1.26.2.2.1.2.105.2.1"] = Number(14),
            // Te1/1/1 meldet zwei MAUs: zuerst einen abgeschalteten Kupfer-MAU (Status 5), aktiv ist der SFP-MAU (Status 3).
            ["1.3.6.1.2.1.26.2.1.1.3.105.1"] = (SnmpValue.ObjectId, Ber.EncodeOid("1.3.6.1.2.1.26.4.54")),
            ["1.3.6.1.2.1.26.2.2.1.2.105.1.1"] = Number(2),
            ["1.3.6.1.2.1.26.2.1.1.4.105.1"] = Number(5), ["1.3.6.1.2.1.26.2.1.1.4.105.2"] = Number(3),
        };
        // MAC-Tabelle (Q-BRIDGE, Index fdbId.mac): gelernt, eigene (4), Multicast und Port 0 fallen weg.
        void Fdb(int vlan, string mac, int port, int status)
        {
            var index = $"{vlan}.{string.Join(".", Convert.FromHexString(mac.Replace(":", "")))}";
            table[$"1.3.6.1.2.1.17.7.1.2.2.1.2.{index}"] = Number(port);
            table[$"1.3.6.1.2.1.17.7.1.2.2.1.3.{index}"] = Number(status);
        }
        Fdb(10, "D4:81:D7:00:00:01", 3, 3);
        Fdb(10, "80:5E:C0:00:00:70", 2, 3);
        Fdb(10, "94:18:82:00:00:02", 1, 3);
        Fdb(10, "94:18:82:00:00:01", 0, 4);
        Fdb(10, "01:00:5E:00:00:FB", 1, 3);
        Fdb(20, "D4:81:D7:00:00:09", 0, 3);
        // FASTPATH (UniFi): die eigenen Adressen an Bridge-Port 65, den der Switch keiner Schnittstelle zuordnet, oder an der
        // CPU-Schnittstelle. Beides ist keine Buchse und fällt weg.
        Fdb(10, "02:00:5E:00:00:65", 65, 3);
        table["1.3.6.1.2.1.17.1.4.1.2.4"] = Number(400);
        table["1.3.6.1.2.1.31.1.1.1.1.400"] = Text("CPU Interface:  5/1");
        Fdb(10, "02:00:5E:00:00:66", 4, 3);
        return table;
    }

    [Fact]
    public async Task Switches_report_lldp_neighbors_and_their_mac_table()
    {
        var table = SwitchTable();

        var user = new SnmpV3User("monitor", SnmpAuthProtocol.Sha512, "auth-pass-1", SnmpPrivProtocol.Aes256, "priv-pass-1");
        using var agent = new FakeSnmpAgent("public", table, [user]);
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, new SnmpCredentials([], [user]), CancellationToken.None, agent.Port);

        Assert.NotNull(facts);
        Assert.True(facts.LldpRead);
        Assert.True(facts.MacTableRead);
        Assert.Equal("94:18:82:00:00:01", facts.LldpChassisId);
        Assert.Equal(3, facts.Neighbors.Count);
        Assert.Equal(("Te1/1/1", "sw-edge"), (facts.Neighbors[2].LocalPort, facts.Neighbors[2].SystemName));
        var core = facts.Neighbors[0];
        Assert.Equal(("Gi1/0/1", "94:18:82:00:00:02", "1/1/25", "Uplink", "sw-core", "Core switch", "192.0.2.10", LldpCapabilities.Bridge),
            (core.LocalPort, core.ChassisId, core.PortId, core.PortDescription, core.SystemName, core.SystemDescription, core.ManagementAddress, core.Capabilities));
        var phone = facts.Neighbors[1];
        Assert.Equal(("Gi1/0/2", "192.0.2.70", "80:5E:C0:00:00:70", LldpCapabilities.Bridge | LldpCapabilities.Telephone),
            (phone.LocalPort, phone.ChassisId, phone.PortId, phone.Capabilities));
        Assert.Equal(
            [("Gi1/0/1", "94:18:82:00:00:02", 10), ("Gi1/0/2", "80:5E:C0:00:00:70", 10), ("Gi1/0/3", "D4:81:D7:00:00:01", 10)],
            facts.MacTable.Select(e => (e.Port, e.MacAddress, e.Vlan ?? 0)).OrderBy(e => e.Item1));
        Assert.True(facts.PortsRead);
        Assert.Equal(
            [new SwitchPortFacts("Gi1/0/1", 101, true, 1000, "Uplink core", false, PortMedium.Copper, "1000BASE-T"),
             new SwitchPortFacts("Gi1/0/2", 102, true, 100, null, false, PortMedium.Copper, "100BASE-TX"),
             new SwitchPortFacts("Gi1/0/3", 103, false, null, null, false), new SwitchPortFacts("Te1/1/1", 105, true, 10000, null, false, PortMedium.Fiber, "10GBASE-SR"),
             new SwitchPortFacts("Po1", 200, false, null, null, true)],
            facts.Ports.OrderBy(p => p.IfIndex));
    }

    [Fact]
    public async Task A_walk_without_answer_keeps_what_was_stored()
    {
        // Hängt das Gerät beim Status der MAC-Tabelle, gilt sie als nicht gelesen (nicht als leer); LLDP kam vollständig.
        using var agent = new FakeSnmpAgent("public", SwitchTable(), dropBelow: "1.3.6.1.2.1.17.7.1.2.2.1.3");
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, agent.Port);
        Assert.NotNull(facts);
        Assert.True(facts.LldpRead);
        Assert.Equal(3, facts.Neighbors.Count);
        Assert.False(facts.MacTableRead);
        Assert.Empty(facts.MacTable);
        Assert.True(facts.PortsRead);

        // Bricht die Liste der Port-Beschreibungen ab, bleibt die gespeicherte Portliste.
        using var noAliases = new FakeSnmpAgent("public", SwitchTable(), dropBelow: "1.3.6.1.2.1.31.1.1.1.18");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, noAliases.Port);
        Assert.Equal((true, false), (facts?.MacTableRead, facts?.PortsRead));

        using var silent = new FakeSnmpAgent("public", SwitchTable(), dropBelow: "1.0.8802.1.1.2.1.4.1.1");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, silent.Port);
        Assert.False(facts?.LldpRead);
        Assert.True(facts?.MacTableRead);

        // Fehlen die Verwaltungsadressen, bleiben die gespeicherten Nachbarn; ohne Portnamen auch die MAC-Tabelle.
        using var noAddresses = new FakeSnmpAgent("public", SwitchTable(), dropBelow: "1.0.8802.1.1.2.1.4.2.1.3");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, noAddresses.Port);
        Assert.Equal((false, true), (facts?.LldpRead, facts?.MacTableRead));
        // Kommt der MAU-Status nicht, bleibt das Medium des Ports mit zwei MAUs unbekannt; die übrigen Ports behalten ihres.
        using var noMauStatus = new FakeSnmpAgent("public", SwitchTable(), dropBelow: "1.3.6.1.2.1.26.2.1.1.4");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, noMauStatus.Port);
        Assert.True(facts?.PortsRead);
        Assert.Equal([("Gi1/0/1", PortMedium.Copper), ("Te1/1/1", PortMedium.Unknown)],
            facts!.Ports.Where(p => p.IfIndex is 101 or 105).OrderBy(p => p.IfIndex).Select(p => (p.Name, p.Medium)));
        using var noNames = new FakeSnmpAgent("public", SwitchTable(), dropBelow: "1.3.6.1.2.1.31.1.1.1.1");
        facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public"), CancellationToken.None, noNames.Port);
        Assert.Equal((false, false), (facts?.LldpRead, facts?.MacTableRead));
    }
}
