using System.Globalization;
using System.Net;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;

namespace Inventory.Remoting.Devices;

/// <summary>Liest per SNMP die Angaben, aus denen sich Art, Modell und Zustand eines Geräts ergeben.</summary>
public static class SnmpCollector
{
    private const string SysDescr = "1.3.6.1.2.1.1.1.0";
    private const string SysObjectId = "1.3.6.1.2.1.1.2.0";
    private const string SysUpTime = "1.3.6.1.2.1.1.3.0";
    private const string SysContact = "1.3.6.1.2.1.1.4.0";
    private const string SysName = "1.3.6.1.2.1.1.5.0";
    private const string SysLocation = "1.3.6.1.2.1.1.6.0";
    private const string IfNumber = "1.3.6.1.2.1.2.1.0";
    private const string IpForwarding = "1.3.6.1.2.1.4.1.0";
    private const string BridgePorts = "1.3.6.1.2.1.17.1.2.0";
    // Drucker-MIB (RFC 3805) und Host-Resources-MIB.
    private const string PrinterSerial = "1.3.6.1.2.1.43.5.1.1.17.1";
    private const string PrinterLifeCount = "1.3.6.1.2.1.43.10.2.1.4.1.1";
    private const string FirstDeviceDescr = "1.3.6.1.2.1.25.3.2.1.3.1";
    private const string SupplyDescr = "1.3.6.1.2.1.43.11.1.1.6.1";
    private const string SupplyMax = "1.3.6.1.2.1.43.11.1.1.8.1";
    private const string SupplyLevel = "1.3.6.1.2.1.43.11.1.1.9.1";
    // USV-MIB (RFC 1628).
    private const string UpsManufacturer = "1.3.6.1.2.1.33.1.1.1.0";
    private const string UpsModel = "1.3.6.1.2.1.33.1.1.2.0";
    private const string UpsFirmware = "1.3.6.1.2.1.33.1.1.3.0";
    // ENTITY-MIB: Spalten von entPhysicalTable.
    private const string EntityTable = "1.3.6.1.2.1.47.1.1.1.1";
    private const string ArpTable = "1.3.6.1.2.1.4.22.1.2";
    // ipAddrTable: eigene Adressen und Masken.
    private const string AddressTable = "1.3.6.1.2.1.4.20.1.1";
    private const string MaskTable = "1.3.6.1.2.1.4.20.1.3";
    // Herstellereigene Angaben für Geräte, deren Standard-MIBs kein Modell nennen.
    private const string SynologyModel = "1.3.6.1.4.1.6574.1.5.1.0";
    private const string SynologySerial = "1.3.6.1.4.1.6574.1.5.2.0";
    private const string SynologyVersion = "1.3.6.1.4.1.6574.1.5.3.0";
    private const string ApcModel = "1.3.6.1.4.1.318.1.1.1.1.1.1.0";
    private const string ApcSerial = "1.3.6.1.4.1.318.1.1.1.1.2.3.0";
    private const string ApcFirmware = "1.3.6.1.4.1.318.1.1.1.1.2.1.0";
    // LLDP-MIB (IEEE 802.1AB): eigene Chassis-ID, eigene Ports, Nachbarn und deren Verwaltungsadressen.
    private const string LldpLocChassisIdSubtype = "1.0.8802.1.1.2.1.3.1.0";
    private const string LldpLocChassisId = "1.0.8802.1.1.2.1.3.2.0";
    private const string LldpLocPortTable = "1.0.8802.1.1.2.1.3.7.1";
    private const string LldpRemTable = "1.0.8802.1.1.2.1.4.1.1";
    private const string LldpRemManAddrIfSubtype = "1.0.8802.1.1.2.1.4.2.1.3";
    // IF-MIB: Namen der Schnittstellen; BRIDGE-MIB: Bridge-Port → Schnittstelle, MAC-Tabelle; Q-BRIDGE-MIB: MAC-Tabelle je VLAN.
    private const string IfName = "1.3.6.1.2.1.31.1.1.1.1";
    private const string IfDescr = "1.3.6.1.2.1.2.2.1.2";
    private const string IfType = "1.3.6.1.2.1.2.2.1.3";
    private const string IfSpeed = "1.3.6.1.2.1.2.2.1.5";
    private const string IfOperStatus = "1.3.6.1.2.1.2.2.1.8";
    private const string IfHighSpeed = "1.3.6.1.2.1.31.1.1.1.15";
    private const string IfAlias = "1.3.6.1.2.1.31.1.1.1.18";
    private const string BasePortIfIndex = "1.3.6.1.2.1.17.1.4.1.2";
    private const string FdbPort = "1.3.6.1.2.1.17.4.3.1.2";
    private const string FdbStatus = "1.3.6.1.2.1.17.4.3.1.3";
    private const string QFdbPort = "1.3.6.1.2.1.17.7.1.2.2.1.2";
    private const string QFdbStatus = "1.3.6.1.2.1.17.7.1.2.2.1.3";
    /// <summary>So viele Einträge liest der Scan höchstens aus einer Tabelle; große Switches lernen einige Tausend Adressen.</summary>
    private const int MaxTableValues = 32768;

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(1200);

    /// <summary>
    /// Versucht erst die SNMPv3-Benutzer, dann die Communities (v2c, dann v1); null, wenn keine Antwort kommt. Antwortet an der
    /// Adresse niemand auf die Entdeckung von SNMPv3, entfallen die übrigen Benutzer.
    /// </summary>
    public static async Task<SnmpFacts?> CollectAsync(IPAddress address, SnmpCredentials credentials, CancellationToken ct, int port = 161)
    {
        SnmpClient? engine = null;
        foreach (var user in credentials.Users.Where(Usable))
        {
            var client = new SnmpClient(address, user, Timeout, port);
            if (engine is null)
            {
                if (!await client.DiscoverAsync(ct))
                    break;
                engine = client;
            }
            else
            {
                client.AdoptEngine(engine);
            }
            var system = await client.GetAsync([SysDescr, SysObjectId, SysUpTime, SysContact, SysName, SysLocation], ct);
            if (system is { Count: > 0 })
                return await DetailsAsync(client, system, ct);
        }
        foreach (var community in credentials.Communities.Where(c => c.Length > 0))
        {
            foreach (var version in new[] { SnmpClient.V2c, SnmpClient.V1 })
            {
                var client = new SnmpClient(address, community, version, Timeout, port);
                var system = await client.GetAsync([SysDescr, SysObjectId, SysUpTime, SysContact, SysName, SysLocation], ct);
                if (system is null || system.Count == 0)
                    continue;
                return await DetailsAsync(client, system, ct);
            }
        }
        return null;
    }

    /// <summary>Ein Benutzer mit den Passwörtern, die seine Sicherheitsstufe braucht (USM verlangt mindestens 8 Zeichen).</summary>
    public static bool Usable(SnmpV3User user) =>
        !string.IsNullOrWhiteSpace(user.Name)
        && (user.Auth == SnmpAuthProtocol.None ? user.Privacy == SnmpPrivProtocol.None : user.AuthPassword is { Length: >= 8 })
        && (user.Privacy == SnmpPrivProtocol.None || user.PrivacyPassword is { Length: >= 8 });

    private static async Task<SnmpFacts> DetailsAsync(SnmpClient client, Dictionary<string, SnmpValue> system, CancellationToken ct)
    {
        var facts = new SnmpFacts
        {
            Community = client.Community,
            User = client.User,
            Version = client.Version,
            SysDescr = Text(system, SysDescr),
            SysObjectId = Text(system, SysObjectId),
            SysName = Text(system, SysName),
            SysContact = Text(system, SysContact),
            SysLocation = Text(system, SysLocation),
            UptimeSeconds = system.GetValueOrDefault(SysUpTime)?.AsNumber() / 100,
        };

        var more = await client.GetAsync([IfNumber, IpForwarding, BridgePorts, PrinterSerial, PrinterLifeCount, FirstDeviceDescr, UpsManufacturer, UpsModel, UpsFirmware], ct) ?? [];
        facts.InterfaceCount = (int?)more.GetValueOrDefault(IfNumber)?.AsNumber();
        facts.Forwarding = more.GetValueOrDefault(IpForwarding)?.AsNumber() is { } forwarding ? forwarding == 1 : null;
        facts.BridgePorts = (int?)more.GetValueOrDefault(BridgePorts)?.AsNumber();

        if (more.ContainsKey(PrinterLifeCount) || more.ContainsKey(PrinterSerial))
        {
            facts.IsPrinter = true;
            facts.SerialNumber = Text(more, PrinterSerial);
            facts.PageCount = more.GetValueOrDefault(PrinterLifeCount)?.AsNumber();
            facts.Model = Text(more, FirstDeviceDescr);
            facts.Supplies = await SuppliesAsync(client, ct);
        }
        if (Text(more, UpsManufacturer) is { } upsMaker)
        {
            facts.IsUps = true;
            facts.Manufacturer = upsMaker;
            facts.Model = Text(more, UpsModel);
            facts.Firmware = Text(more, UpsFirmware);
        }

        var enterprise = DeviceClassifier.Enterprise(facts.SysObjectId);
        if (enterprise == 6574)
            await VendorAsync(client, facts, SynologyModel, SynologySerial, SynologyVersion, ct);
        else if (enterprise == 318)
            await VendorAsync(client, facts, ApcModel, ApcSerial, ApcFirmware, ct);
        if (facts.Model is null || facts.SerialNumber is null)
            await EntityAsync(client, facts, ct);
        if (facts.Forwarding == true)
        {
            facts.ArpTable = await ArpAsync(client, ct);
            facts.InterfaceAddresses = await InterfacesAsync(client, ct);
        }
        await TopologyAsync(client, facts, ct);
        return facts;
    }

    /// <summary>
    /// LLDP-Nachbarn (alle Geräte, die die LLDP-MIB beantworten) und bei Switches die MAC-Tabelle. Ports heißen in beiden wie
    /// in der IF-MIB (ifName), damit sich Nachbarn und gelernte Adressen demselben Port zuordnen lassen.
    /// </summary>
    private static async Task TopologyAsync(SnmpClient client, SnmpFacts facts, CancellationToken ct)
    {
        var own = await client.GetAsync([LldpLocChassisIdSubtype, LldpLocChassisId], ct) ?? [];
        if (own.GetValueOrDefault(LldpLocChassisId) is { } chassis)
            facts.LldpChassisId = Identifier(own.GetValueOrDefault(LldpLocChassisIdSubtype)?.AsNumber(), chassis);
        // Bricht ein Walk ab (keine Antwort), bleibt das Gespeicherte stehen: Read nur, wenn alle Tabellen dafür vollständig kamen,
        // auch Portnamen und Verwaltungsadressen; sonst würden gute Einträge durch solche mit bloßen Nummern ersetzt.
        var remote = await client.TryWalkAsync(LldpRemTable, MaxTableValues, ct);
        var isSwitch = facts.BridgePorts > 0;
        if (remote is not { Count: > 0 } && !isSwitch && facts.LldpChassisId is null)
            return;

        var names = new Lazy<Task<PortNames?>>(() => PortNamesAsync(client, isSwitch, ct));
        if (remote is not null && (facts.LldpChassisId is not null || remote.Count > 0))
        {
            if (remote.Count == 0)
                facts.LldpRead = true;
            else if (await names.Value is { } ports
                && await client.TryWalkAsync(LldpLocPortTable, MaxTableValues, ct) is { } local
                && await client.TryWalkAsync(LldpRemManAddrIfSubtype, MaxTableValues, ct) is { } addresses)
            {
                facts.Neighbors = Lldp.Neighbors(remote, local, addresses, ports.Lldp);
                facts.LldpRead = true;
            }
        }
        if (isSwitch && await names.Value is { } switchPorts && await MacTableAsync(client, switchPorts, ct) is { } table)
        {
            facts.MacTable = table;
            facts.MacTableRead = true;
        }
        if (isSwitch && await names.Value is { } named && await PortsAsync(client, named, ct) is { } list)
        {
            facts.Ports = list;
            facts.PortsRead = true;
        }
    }

    /// <summary>Ethernet (6, 62, 69, 117) und Bündel (161 LACP, 54 Trunk bei HP/Aruba).</summary>
    private static readonly HashSet<long> PortTypes = [6, 62, 69, 117, 161, 54];

    /// <summary>
    /// Die Ethernet-Ports und Bündel des Switches mit Link-Status, Geschwindigkeit und Beschreibung (IF-MIB), auch die freien.
    /// null, wenn eine der Tabellen nicht vollständig kam.
    /// </summary>
    private static async Task<List<SwitchPortFacts>?> PortsAsync(SnmpClient client, PortNames names, CancellationToken ct)
    {
        if (await client.TryWalkAsync(IfType, MaxTableValues, ct) is not { } types
            || await client.TryWalkAsync(IfOperStatus, MaxTableValues, ct) is not { } states
            || await client.TryWalkAsync(IfHighSpeed, MaxTableValues, ct) is not { } speeds
            || await client.TryWalkAsync(IfAlias, MaxTableValues, ct) is not { } aliases)
            return null;
        var speed = speeds.ToDictionary(v => Index(v.Oid), v => v.AsNumber());
        var state = states.ToDictionary(v => Index(v.Oid), v => v.AsNumber());
        // Ohne ifXTable (SNMP v1, ältere Geräte) oder wo sie für einen aktiven Port nichts meldet, die Geschwindigkeit aus
        // ifSpeed in Bit/s, je Port. Nur für aktive Ports: Für inaktive meldet ifSpeed oft die höchste mögliche.
        bool Missing(string index) => state.GetValueOrDefault(index) == 1 && speed.GetValueOrDefault(index) is not > 0;
        if (types.Any(t => Missing(Index(t.Oid))) && await client.TryWalkAsync(IfSpeed, MaxTableValues, ct) is { } bits)
            foreach (var bit in bits.Where(b => Missing(Index(b.Oid))))
                speed[Index(bit.Oid)] = bit.AsNumber() / 1_000_000;
        var alias = aliases.ToDictionary(v => Index(v.Oid), v => v.AsText());
        return [.. types
            .Select(t => (Index: Index(t.Oid), Type: t.AsNumber() ?? 0))
            .Where(t => PortTypes.Contains(t.Type) && names.Interfaces.TryGetValue(t.Index, out var name) && name.Length > 0
                && int.TryParse(t.Index, CultureInfo.InvariantCulture, out _))
            .Select(t => new SwitchPortFacts(names.Interfaces[t.Index], int.Parse(t.Index, CultureInfo.InvariantCulture),
                state.GetValueOrDefault(t.Index) switch { 1 => true, null => null, _ => false },
                speed.GetValueOrDefault(t.Index) is > 0 and < int.MaxValue and var mbps ? (int)mbps : null,
                alias.GetValueOrDefault(t.Index) is { Length: > 0 } text ? text.Trim() : null,
                t.Type is 161 or 54))];
    }

    /// <summary>Namen der Ports: Bridge-Port bzw. LLDP-Portnummer → ifIndex → ifName (sonst ifDescr).</summary>
    private sealed record PortNames(Func<int, string?> Bridge, Func<int, string?> Lldp, IReadOnlyDictionary<string, string> Interfaces);

    /// <returns>null, wenn eine der Tabellen nicht vollständig kam.</returns>
    private static async Task<PortNames?> PortNamesAsync(SnmpClient client, bool isSwitch, CancellationToken ct)
    {
        if (await client.TryWalkAsync(IfName, MaxTableValues, ct) is not { } nameValues)
            return null;
        var ifNames = Table(nameValues, IfName);
        // Ohne ifName (ältere Geräte) oder wo es für einzelne Interfaces leer ist: ifDescr, je Interface.
        if (ifNames.Count == 0 || ifNames.Values.Any(n => n.Length == 0))
        {
            if (await client.TryWalkAsync(IfDescr, MaxTableValues, ct) is { } descriptions)
            {
                foreach (var (index, description) in Table(descriptions, IfDescr))
                    if (description.Length > 0 && ifNames.GetValueOrDefault(index) is not { Length: > 0 })
                        ifNames[index] = description;
            }
            else if (ifNames.Count == 0)
                return null;
        }
        Dictionary<string, string> bridge = [];
        if (isSwitch)
        {
            if (await client.TryWalkAsync(BasePortIfIndex, MaxTableValues, ct) is not { } bridgeValues)
                return null;
            bridge = bridgeValues.ToDictionary(v => Index(v.Oid), v => v.AsNumber()?.ToString(CultureInfo.InvariantCulture) ?? "");
        }
        string? ByIfIndex(string ifIndex) => ifNames.GetValueOrDefault(ifIndex) is { Length: > 0 } name ? name : null;
        string? Bridge(int port) => bridge.TryGetValue(port.ToString(CultureInfo.InvariantCulture), out var ifIndex) ? ByIfIndex(ifIndex) : null;
        // LLDP zählt seine Ports wie die Bridge (802.1AB); manche Geräte nehmen den ifIndex.
        string? Lldp(int port) => Bridge(port) ?? ByIfIndex(port.ToString(CultureInfo.InvariantCulture));
        return new PortNames(Bridge, Lldp, ifNames);
    }

    /// <summary>
    /// Gelernte Adressen aus der Q-BRIDGE-MIB (mit VLAN), sonst aus der BRIDGE-MIB; eigene und ungültige Einträge fallen weg.
    /// null, wenn das Gerät beim Lesen nicht mehr antwortete.
    /// </summary>
    private static async Task<List<MacTableEntry>?> MacTableAsync(SnmpClient client, PortNames names, CancellationToken ct)
    {
        var withVlan = true;
        var ports = await client.TryWalkAsync(QFdbPort, MaxTableValues, ct);
        var statusRoot = QFdbStatus;
        if (ports is { Count: 0 })
        {
            withVlan = false;
            ports = await client.TryWalkAsync(FdbPort, MaxTableValues, ct);
            statusRoot = FdbStatus;
        }
        if (ports is null)
            return null;
        if (ports.Count == 0)
            return [];
        var portRoot = withVlan ? QFdbPort : FdbPort;
        if (await client.TryWalkAsync(statusRoot, MaxTableValues, ct) is not { } statusValues)
            return null;
        var status = statusValues.ToDictionary(v => v.Oid[(statusRoot.Length + 1)..], v => v.AsNumber());
        return Lldp.MacTable(ports.Select(p => (p.Oid[(portRoot.Length + 1)..], p.AsNumber(), status.GetValueOrDefault(p.Oid[(portRoot.Length + 1)..]))), withVlan, names.Bridge);
    }

    private static Dictionary<string, string> Table(List<SnmpValue> values, string root) =>
        values.ToDictionary(v => v.Oid[(root.Length + 1)..], v => v.AsText() ?? "");

    /// <summary>Chassis- oder Port-ID je nach Untertyp: MAC-Adresse (4 bzw. 3), Netzadresse (5 bzw. 4), sonst Text.</summary>
    internal static string? Identifier(long? subtype, SnmpValue value, bool port = false)
    {
        var bytes = value.AsBytes();
        var mac = port ? 3 : 4;
        var network = port ? 4 : 5;
        if (subtype == mac && bytes.Length == 6)
            return WakeOnLan.Format(bytes);
        if (subtype == network && bytes.Length == 5 && bytes[0] == 1)
            return string.Join(".", bytes[1..]);
        return value.AsText() is { Length: > 0 } text ? text : null;
    }

    private static async Task VendorAsync(SnmpClient client, SnmpFacts facts, string model, string serial, string firmware, CancellationToken ct)
    {
        var values = await client.GetAsync([model, serial, firmware], ct) ?? [];
        facts.Model ??= Text(values, model);
        facts.SerialNumber ??= Text(values, serial);
        facts.Firmware ??= Text(values, firmware);
    }

    private static async Task<List<SupplyFacts>> SuppliesAsync(SnmpClient client, CancellationToken ct)
    {
        var descriptions = await client.WalkAsync(SupplyDescr, 32, ct);
        if (descriptions.Count == 0)
            return [];
        var max = (await client.WalkAsync(SupplyMax, 32, ct)).ToDictionary(v => Index(v.Oid), v => (int)(v.AsNumber() ?? -1));
        var level = (await client.WalkAsync(SupplyLevel, 32, ct)).ToDictionary(v => Index(v.Oid), v => (int)(v.AsNumber() ?? -1));
        return [.. descriptions
            .Where(d => !string.IsNullOrWhiteSpace(d.AsText()))
            .Select(d => new SupplyFacts(d.AsText()!, level.GetValueOrDefault(Index(d.Oid), -1), max.GetValueOrDefault(Index(d.Oid), -1)))];
    }

    /// <summary>Modell, Seriennummer, Hersteller und Firmware des Gehäuses (entPhysicalClass = chassis) oder des ersten Eintrags.</summary>
    private static async Task EntityAsync(SnmpClient client, SnmpFacts facts, CancellationToken ct)
    {
        var classes = await client.WalkAsync(EntityTable + ".5", 64, ct);
        if (classes.Count == 0)
            return;
        var index = (classes.FirstOrDefault(c => c.AsNumber() == 3) ?? classes[0]).Oid[(EntityTable.Length + 3)..];
        string Column(int column) => $"{EntityTable}.{column}.{index}";
        var values = await client.GetAsync([Column(2), Column(10), Column(11), Column(12), Column(13)], ct) ?? [];
        facts.Model ??= Text(values, Column(13)) ?? Text(values, Column(2));
        facts.SerialNumber ??= Text(values, Column(11));
        facts.Manufacturer ??= Text(values, Column(12));
        facts.Firmware ??= Text(values, Column(10));
    }

    /// <summary>ipNetToMediaPhysAddress: Schlüssel ifIndex.a.b.c.d, Wert die MAC-Adresse.</summary>
    private static async Task<Dictionary<string, string>> ArpAsync(SnmpClient client, CancellationToken ct)
    {
        var table = new Dictionary<string, string>();
        foreach (var entry in await client.WalkAsync(ArpTable, IpRanges.MaxAddresses, ct))
        {
            var parts = entry.Oid[(ArpTable.Length + 1)..].Split('.');
            if (parts.Length != 5 || entry.AsBytes().Length != 6)
                continue;
            if (WakeOnLan.NormalizeMac(Convert.ToHexString(entry.AsBytes())) is { } mac)
                table[string.Join(".", parts[1..])] = mac;
        }
        return table;
    }

    /// <summary>Die eigenen Adressen als "ip/präfix"; der Index der Tabelle ist die Adresse selbst.</summary>
    private static async Task<List<string>> InterfacesAsync(SnmpClient client, CancellationToken ct)
    {
        var masks = (await client.WalkAsync(MaskTable, 256, ct)).ToDictionary(v => v.Oid[(MaskTable.Length + 1)..], v => v.AsText());
        var result = new List<string>();
        foreach (var entry in await client.WalkAsync(AddressTable, 256, ct))
        {
            var ip = entry.AsText();
            if (!IpRanges.IsUsable(ip) || IpRanges.PrefixLength(masks.GetValueOrDefault(entry.Oid[(AddressTable.Length + 1)..])) is not { } prefix)
                continue;
            result.Add($"{ip}/{prefix}");
        }
        return result;
    }

    private static string Index(string oid) => oid[(oid.LastIndexOf('.') + 1)..];

    private static string? Text(Dictionary<string, SnmpValue> values, string oid) =>
        values.GetValueOrDefault(oid)?.AsText() is { Length: > 0 } text ? text : null;
}
