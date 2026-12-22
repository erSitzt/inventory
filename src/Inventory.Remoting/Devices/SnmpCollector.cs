using System.Text.RegularExpressions;
using System.Globalization;
using System.Net;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;

namespace Inventory.Remoting.Devices;

/// <summary>Liest per SNMP die Angaben, aus denen sich Art, Modell und Zustand eines Geräts ergeben.</summary>
public static partial class SnmpCollector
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
    /// <summary>snmpEngineID (SNMP-FRAMEWORK-MIB): auch über v2c lesbar, je Agent eindeutig.</summary>
    private const string SnmpEngineId = "1.3.6.1.6.3.10.2.1.1.0";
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
    // SFOS-FIREWALL-MIB (Sophos Firewall): Gerätetyp ("XGS128_XN01_SFOS"), Firmware, Appliance Key (= Seriennummer) und die
    // Laufzeit des Geräts. Die sysDescr sagt dort nur "Linux localhost …", sysUpTime zählt nur die Laufzeit des SNMP-Agenten.
    private const string SophosDeviceType = "1.3.6.1.4.1.2604.5.1.1.2.0";
    private const string SophosFirmware = "1.3.6.1.4.1.2604.5.1.1.3.0";
    private const string SophosApplianceKey = "1.3.6.1.4.1.2604.5.1.1.4.0";
    private const string SophosUptime = "1.3.6.1.4.1.2604.5.1.2.2.0";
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
    // HP-STACK-MIB (HPE 2920, Aruba 2930M): Mitglieder (Index Mitglied) und Stacking-Ports (Index Mitglied.Port.Typ).
    private const string HpStackMembers = "1.3.6.1.4.1.11.2.14.11.5.1.69.1.3.1";
    private const string HpStackPorts = "1.3.6.1.4.1.11.2.14.11.5.1.69.1.5.1";
    // HH3C-STACK-MIB (Comware IRF): Mitglieder und Rollen je Gehäuse bzw. Board (Index entPhysicalIndex), IRF-Ports (Index
    // Mitglied.IRF-Port) und je physischem Port der IRF-Port, zu dem er gebunden ist (Index entPhysicalIndex, 0 = keiner).
    private const string IrfMembers = "1.3.6.1.4.1.25506.2.91.2.1";
    private const string IrfBoards = "1.3.6.1.4.1.25506.2.91.3.1";
    private const string IrfPorts = "1.3.6.1.4.1.25506.2.91.4.1";
    private const string IrfBindings = "1.3.6.1.4.1.25506.2.91.5.1.1";
    // Zustand der Hardware-Teile: ENTITY-STATE-MIB (RFC 4268) entStateAlarm, bei Comware hh3cEntityExtErrorStatus (Index entPhysicalIndex).
    private const string EntityStateAlarm = "1.3.6.1.2.1.131.1.1.1.5";
    private const string ComwareErrorStatus = "1.3.6.1.4.1.25506.2.6.1.1.1.1.19";
    // MAU-MIB (RFC 4836): Ethernet-Typ je Port (Index ifIndex.MAU, Wert eine OID unter dot3MauType) und Art der Buchse (Index ifIndex.MAU.Buchse).
    private const string IfMauType = "1.3.6.1.2.1.26.2.1.1.3";
    // ifMauStatus: operational(3) ist der aktive MAU eines Ports, wenn er mehrere meldet.
    private const string IfMauStatus = "1.3.6.1.2.1.26.2.1.1.4";
    private const string IfJackType = "1.3.6.1.2.1.26.2.2.1.2";
    private const string MauTypes = "1.3.6.1.2.1.26.4";
    // IEEE8023-LAG-MIB dot3adAggPortTable (Index ifIndex des Ports): das Bündel (sein ifIndex), das der Port gewählt hat bzw. an dem
    // er hängt, und der LACP-Zustand als Bits (lacpActivity zuerst). Comware meldet unter Attached das eingestellte Bündel auch für
    // Ports ohne Link; gewählt (Selected) sind nur die Ports, die darin Verkehr tragen.
    private const string LagPortSelected = "1.2.840.10006.300.43.1.2.1.1.12";
    private const string LagPortAttached = "1.2.840.10006.300.43.1.2.1.1.13";
    private const string LagPortActorState = "1.2.840.10006.300.43.1.2.1.1.21";
    // IF-MIB ifStackStatus (Index höhere.niedrigere Schicht, active(1)): für Bündel, die die LAG-MIB nicht führt.
    private const string IfStackStatus = "1.3.6.1.2.1.31.1.2.1.3";
    // HH3C-LAG-MIB hh3cAggLinkMode (Index Nummer der Aggregation): manual(1) und static(2) fest eingestellt, dynamic(3) mit LACP.
    private const string ComwareAggMode = "1.3.6.1.4.1.25506.8.25.1.1.1.3";
    // LACP-Zustand, erstes Byte: lacpActivity (aktiv statt passiv), collecting und distributing (trägt Verkehr).
    private const byte LacpActivity = 0x80, LacpCollectingDistributing = 0x0C;
    /// <summary>So viele Einträge liest der Scan höchstens aus einer Tabelle; große Switches lernen einige Tausend Adressen.</summary>
    private const int MaxTableValues = 32768;

    /// <summary>
    /// Versucht erst die SNMPv3-Benutzer, dann die Communities (v2c, dann v1); null, wenn keine Antwort kommt. Antwortet an der
    /// Adresse niemand auf die Entdeckung von SNMPv3, entfallen die übrigen Benutzer.
    /// </summary>
    public static async Task<SnmpFacts?> CollectAsync(IPAddress address, SnmpCredentials credentials, CancellationToken ct, int port = 161)
    {
        SnmpClient? engine = null;
        foreach (var user in credentials.Users.Where(Usable))
        {
            var client = new SnmpClient(address, user, credentials.Timeout, port);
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
                var client = new SnmpClient(address, community, version, credentials.Timeout, port);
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

        var more = await client.GetAsync([IfNumber, IpForwarding, BridgePorts, SnmpEngineId, PrinterSerial, PrinterLifeCount, FirstDeviceDescr, UpsManufacturer, UpsModel, UpsFirmware], ct) ?? [];
        facts.InterfaceCount = (int?)more.GetValueOrDefault(IfNumber)?.AsNumber();
        facts.Forwarding = more.GetValueOrDefault(IpForwarding)?.AsNumber() is { } forwarding ? forwarding == 1 : null;
        facts.BridgePorts = (int?)more.GetValueOrDefault(BridgePorts)?.AsNumber();
        facts.EngineId = EngineIdHex(more.GetValueOrDefault(SnmpEngineId));
        // Manche Switches melden dot1dBaseNumPorts = 0, obwohl ihre Bridge-Port-Tabelle gefüllt ist (HPE 5710, Comware 7.1.070
        // R2612): Dann zählen deren Zeilen, sonst fehlen Ports, MAC-Tabelle, Stack und Teile. Nur bei 0, nicht bei jedem Gerät ohne BRIDGE-MIB.
        if (facts.BridgePorts == 0 && await client.TryWalkAsync(BasePortIfIndex, MaxTableValues, ct) is { Count: > 0 } basePorts)
            facts.BridgePorts = basePorts.Count;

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
        else if (enterprise == 2604)
            await SophosAsync(client, facts, ct);
        // Immer: auch wo die MIB des Geräts Modell und Seriennummer liefert, kann das Gehäuse Artikelnummer oder Firmware
        // beitragen; welche Quelle je Wert gilt, entscheidet DeviceModels.
        await EntityAsync(client, facts, ct);
        if (facts.Forwarding == true)
        {
            facts.ArpTable = await ArpAsync(client, ct);
            facts.InterfaceAddresses = await InterfacesAsync(client, ct);
        }
        await TopologyAsync(client, facts, ct);
        if (facts.BridgePorts > 0)
        {
            var chassis = await StackAsync(client, facts, enterprise, ct);
            // Ohne vollständige Stack-Tabellen fehlt die Zuordnung zu den Mitgliedern: dann bleiben die gespeicherten Teile stehen.
            if (facts.StackRead || enterprise is not (11 or 25506))
                await PartsAsync(client, facts, enterprise, chassis, ct);
            if (facts.PartsRead && facts.PortsRead)
                facts.Parts = ModuleStates.Infer(facts.Parts, facts.Ports, facts.Stack);
        }
        return facts;
    }

    /// <summary>
    /// Mitglieder und Stacking-Ports, bei HPE/Aruba (Enterprise 11) aus der HP-STACK-MIB, bei Comware (25506) aus der HH3C-STACK-MIB.
    /// Bricht ein Walk ab, gilt der Stack als nicht gelesen und das Gespeicherte bleibt.
    /// </summary>
    /// <returns>Gehäuse (entPhysicalIndex) → Mitgliedsnummer; leer ohne Stack.</returns>
    private static async Task<IReadOnlyDictionary<string, int>> StackAsync(SnmpClient client, SnmpFacts facts, int? enterprise, CancellationToken ct)
    {
        var (read, stack, chassis) = enterprise switch
        {
            11 => await BackplaneStackAsync(client, ct),
            25506 => await IrfAsync(client, ct),
            _ => (false, null, NoChassis),
        };
        facts.StackRead = read;
        facts.Stack = stack;
        return chassis;
    }

    private static readonly IReadOnlyDictionary<string, int> NoChassis = new Dictionary<string, int>();

    private static async Task<(bool Read, StackFacts? Stack, IReadOnlyDictionary<string, int> Chassis)> BackplaneStackAsync(SnmpClient client, CancellationToken ct)
    {
        if (await client.TryWalkAsync(HpStackMembers, 1024, ct) is not { } memberValues)
            return (false, null, NoChassis);
        var members = Columns(memberValues, HpStackMembers);
        // Spalte 9 ist der Zustand; 0 = freie Nummer.
        var states = members.GetValueOrDefault(9, []).Where(s => s.Value.AsNumber() is > 0 && Number(s.Key) is not null).ToList();
        if (states.Count < 2)
            return (true, null, NoChassis);
        if (await client.TryWalkAsync(HpStackPorts, 1024, ct) is not { } portValues)
            return (false, null, NoChassis);
        string? Cell(int column, string index) => members.GetValueOrDefault(column)?.GetValueOrDefault(index)?.AsText() is { Length: > 0 } text ? text.Trim() : null;
        var list = states.Select(s => new StackMemberFacts(Number(s.Key)!.Value, BackplaneRole(s.Value.AsNumber()), Cell(10, s.Key) ?? Cell(2, s.Key),
            Cell(14, s.Key), Cell(19, s.Key), members.GetValueOrDefault(3)?.GetValueOrDefault(s.Key)?.AsBytes() is { Length: 6 } mac ? WakeOnLan.Format(mac) : null,
            (int?)members.GetValueOrDefault(6)?.GetValueOrDefault(s.Key)?.AsNumber())).OrderBy(m => m.Number).ToList();

        var ports = Columns(portValues, HpStackPorts);
        var stackPorts = new List<StackPortFacts>();
        foreach (var (index, status) in ports.GetValueOrDefault(3, []))
        {
            // Index Mitglied.Port.Typ, nur Typ 1 (Backplane); der Nachbar steht als "Mitglied.Port", "0" = nichts angeschlossen.
            var parts = index.Split('.');
            if (parts is not [var memberText, var portText, "1"] || Number(memberText) is not { } member || Number(portText) is not { } port)
                continue;
            var neighbor = ports.GetValueOrDefault(4)?.GetValueOrDefault(index)?.AsText()?.Trim().Split('.');
            var (toMember, toPort) = neighbor is [var m, var p] && Number(m) is > 0 and var nm && Number(p) is > 0 and var np ? (nm, np) : ((int?)null, (int?)null);
            stackPorts.Add(new StackPortFacts(member, port, status.AsNumber() switch { 1 => true, null => null, _ => false }, toMember, toPort, null));
        }
        // Spalte 8 nennt das Gehäuse des Mitglieds in der ENTITY-MIB.
        var chassis = new Dictionary<string, int>();
        foreach (var member in list)
            if (members.GetValueOrDefault(8)?.GetValueOrDefault(member.Number.ToString(CultureInfo.InvariantCulture))?.AsNumber() is > 0 and var index)
                chassis[index.ToString(CultureInfo.InvariantCulture)] = member.Number;
        return (true, new StackFacts(StackKind.Backplane, list, [.. stackPorts.OrderBy(p => p.Member).ThenBy(p => p.Port)]), chassis);
    }

    /// <summary>hpStackMemberState: missing(1), provision(2), commander(3), standby(4), member(5), shutdown(6), booting(7), …</summary>
    private static StackRole BackplaneRole(long? state) => state switch
    {
        3 => StackRole.Master,
        4 => StackRole.Standby,
        5 => StackRole.Member,
        1 or 2 => StackRole.Missing,
        6 or 7 or 8 or 9 or 11 => StackRole.NotReady,
        _ => StackRole.Unknown,
    };

    private static async Task<(bool Read, StackFacts? Stack, IReadOnlyDictionary<string, int> Chassis)> IrfAsync(SnmpClient client, CancellationToken ct)
    {
        if (await client.TryWalkAsync(IrfMembers, 1024, ct) is not { } deviceValues)
            return (false, null, NoChassis);
        var devices = Columns(deviceValues, IrfMembers);
        // Gehäuse (entPhysicalIndex) → Mitgliedsnummer.
        var chassis = devices.GetValueOrDefault(1, []).Where(d => d.Value.AsNumber() is > 0).ToDictionary(d => d.Key, d => (int)d.Value.AsNumber()!.Value);
        if (chassis.Count < 2)
            return (true, null, NoChassis);
        if (await client.TryWalkAsync(IrfBoards, 1024, ct) is not { } boardValues
            || await client.TryWalkAsync(IrfPorts, 1024, ct) is not { } portValues
            || await client.TryWalkAsync(IrfBindings, MaxTableValues, ct) is not { } bindingValues)
            return (false, null, NoChassis);

        // hh3cStackBoardRole: slave(1), master(2), loading(3), other(4); je Board, Spalte 2 nennt das Mitglied.
        var boards = Columns(boardValues, IrfBoards);
        var roles = new Dictionary<int, StackRole>();
        foreach (var (index, role) in boards.GetValueOrDefault(1, []))
        {
            if (boards.GetValueOrDefault(2)?.GetValueOrDefault(index)?.AsNumber() is not { } member)
                continue;
            // Wie "display irf": außer dem Master sind alle Standby. Hat ein Mitglied mehrere Boards, zählt der Master.
            var value = role.AsNumber() switch { 2 => StackRole.Master, 1 => StackRole.Standby, 3 => StackRole.NotReady, _ => StackRole.Unknown };
            if (value == StackRole.Master || !roles.ContainsKey((int)member))
                roles[(int)member] = value;
        }

        // Gebundene Ports: entPhysicalIndex → IRF-Port; Name und Mitglied aus entPhysicalName (FortyGigE3/0/51 gehört zu Mitglied 3).
        var bound = bindingValues.Where(b => b.AsNumber() is > 0).ToDictionary(b => Index(b.Oid), b => (int)b.AsNumber()!.Value);
        var entity = await GetChunkedAsync(client, [
            .. chassis.Keys.SelectMany(i => new[] { $"{EntityTable}.13.{i}", $"{EntityTable}.11.{i}", $"{EntityTable}.10.{i}" }),
            .. bound.Keys.Select(i => $"{EntityTable}.7.{i}")], ct);
        if (entity is null)
            return (false, null, NoChassis);
        string? Entity(int column, string index) => Text(entity, $"{EntityTable}.{column}.{index}")?.Trim();
        var interfaces = bound
            .Select(b => (Name: Entity(7, b.Key), Port: b.Value))
            .Where(b => b.Name is not null && IrfMember(b.Name) is not null)
            .GroupBy(b => (Member: IrfMember(b.Name!)!.Value, b.Port))
            .ToDictionary(g => g.Key, g => string.Join(",", g.Select(b => b.Name).Order(StringComparer.Ordinal)));

        var members = chassis.Select(c => new StackMemberFacts(c.Value, roles.GetValueOrDefault(c.Value), Entity(13, c.Key), Entity(11, c.Key) is { Length: > 0 } serial ? serial : null,
            Entity(10, c.Key) is { Length: > 0 } version ? version : null, null, (int?)devices.GetValueOrDefault(3)?.GetValueOrDefault(c.Key)?.AsNumber()))
            .OrderBy(m => m.Number).ToList();

        // hh3cStackPortStatus: up(1), down(2), silent(3), disabled(4); hh3cStackNeighbor: Mitglied am anderen Ende, 0 = keins.
        var ports = Columns(portValues, IrfPorts);
        var irfPorts = new List<StackPortFacts>();
        foreach (var (index, status) in ports.GetValueOrDefault(3, []))
        {
            var parts = index.Split('.');
            if (parts.Length != 2 || Number(parts[0]) is not { } member || Number(parts[1]) is not { } port)
                continue;
            var neighbor = ports.GetValueOrDefault(4)?.GetValueOrDefault(index)?.AsNumber() is > 0 and var n ? (int?)n : null;
            irfPorts.Add(new StackPortFacts(member, port, status.AsNumber() switch { 1 => true, null => null, _ => false }, neighbor, null,
                interfaces.GetValueOrDefault((member, port))));
        }
        return (true, new StackFacts(StackKind.Irf, members, [.. irfPorts.OrderBy(p => p.Member).ThenBy(p => p.Port)]), chassis);
    }

    /// <summary>Mitglied aus einem Comware-Portnamen im IRF: die erste Zahl von Typ{Mitglied}/{Steckplatz}/{Port}.</summary>
    internal static int? IrfMember(string name) =>
        System.Text.RegularExpressions.Regex.Match(name, @"(\d+)/\d+/\d+$") is { Success: true } match ? Number(match.Groups[1].Value) : null;

    /// <summary>GET in Portionen, damit die Antwort in ein Paket passt; null, wenn eine Portion unbeantwortet blieb.</summary>
    private static async Task<Dictionary<string, SnmpValue>?> GetChunkedAsync(SnmpClient client, IReadOnlyList<string> oids, CancellationToken ct)
    {
        var result = new Dictionary<string, SnmpValue>();
        foreach (var chunk in oids.Chunk(16))
        {
            if (await client.GetAsync(chunk, ct) is not { } values)
                return null;
            foreach (var (oid, value) in values)
                result[oid] = value;
        }
        return result;
    }

    /// <summary>Spalten einer Tabelle: Spaltennummer → Index (Rest der OID) → Wert.</summary>
    private static Dictionary<int, Dictionary<string, SnmpValue>> Columns(List<SnmpValue> values, string root)
    {
        var columns = new Dictionary<int, Dictionary<string, SnmpValue>>();
        foreach (var value in values)
        {
            var rest = value.Oid[(root.Length + 1)..];
            var dot = rest.IndexOf('.');
            if (dot <= 0 || Number(rest[..dot]) is not { } column)
                continue;
            if (!columns.TryGetValue(column, out var cells))
                columns[column] = cells = [];
            cells[rest[(dot + 1)..]] = value;
        }
        return columns;
    }

    private static int? Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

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
        var media = await MediaAsync(client, ct);
        List<SwitchPortFacts> ports = [.. types
            .Select(t => (Index: Index(t.Oid), Type: t.AsNumber() ?? 0))
            .Where(t => PortTypes.Contains(t.Type) && names.Interfaces.TryGetValue(t.Index, out var name) && name.Length > 0
                && int.TryParse(t.Index, CultureInfo.InvariantCulture, out _))
            .Select(t => new SwitchPortFacts(names.Interfaces[t.Index], int.Parse(t.Index, CultureInfo.InvariantCulture),
                state.GetValueOrDefault(t.Index) switch { 1 => true, null => null, _ => false },
                speed.GetValueOrDefault(t.Index) is > 0 and < int.MaxValue and var mbps ? (int)mbps : null,
                alias.GetValueOrDefault(t.Index) is { Length: > 0 } text ? text.Trim() : null,
                t.Type is 161 or 54, media.GetValueOrDefault(t.Index).Medium, media.GetValueOrDefault(t.Index).Type))];
        return await BundledAsync(client, ports, ct);
    }

    /// <summary>
    /// Zu welchem Bündel ein Port gehört, ob er darin Verkehr trägt und ob das Bündel LACP nutzt. Nur bei Switches mit Bündeln; fehlt
    /// eine Tabelle, bleibt die Angabe leer und die Ports bleiben, wie sie sind.
    /// </summary>
    private static async Task<List<SwitchPortFacts>> BundledAsync(SnmpClient client, List<SwitchPortFacts> ports, CancellationToken ct)
    {
        if (!ports.Any(p => p.Aggregate))
            return ports;
        async Task<List<SnmpValue>> Walk(string oid) => await client.TryWalkAsync(oid, MaxTableValues, ct) ?? [];
        var byIndex = ports.GroupBy(p => p.IfIndex).ToDictionary(g => g.Key, g => g.First());
        string? BundleOf(int port, long? aggregate) => aggregate is { } index && index != port && index is > 0 and <= int.MaxValue
            && byIndex.TryGetValue((int)index, out var bundle) && bundle.Aggregate ? bundle.Name : null;
        static Dictionary<int, SnmpValue> ByPort(List<SnmpValue> values) => values
            .Select(v => (Ok: int.TryParse(Index(v.Oid), NumberStyles.None, CultureInfo.InvariantCulture, out var index), Index: index, Value: v))
            .Where(v => v.Ok).GroupBy(v => v.Index).ToDictionary(g => g.Key, g => g.First().Value);

        var selected = ByPort(await Walk(LagPortSelected));
        var attached = ByPort(await Walk(LagPortAttached));
        var states = ByPort(await Walk(LagPortActorState));
        var text = LacpStatesAsText(states.Values);
        var members = new Dictionary<int, (string Bundle, bool? Active)>();
        foreach (var port in ports.Where(p => !p.Aggregate))
        {
            var chosen = BundleOf(port.IfIndex, selected.GetValueOrDefault(port.IfIndex)?.AsNumber());
            if ((BundleOf(port.IfIndex, attached.GetValueOrDefault(port.IfIndex)?.AsNumber()) ?? chosen) is not { } bundle)
                continue;
            var state = LacpState(states.GetValueOrDefault(port.IfIndex), text);
            var carries = state is { } value ? (value & LacpCollectingDistributing) == LacpCollectingDistributing : (bool?)null;
            // Nicht gewählt: trägt nicht. Gewählt: sammelnd und verteilend laut Zustand, ohne Zustand unbekannt (die Ansicht geht
            // dann nach dem Link). Meldet der Switch gar keine Wahl, entscheidet der Zustand allein.
            members[port.IfIndex] = (bundle, selected.Count > 0 && chosen != bundle ? false : carries);
        }
        // Bündel ohne Mitglieder in der LAG-MIB (statische, andere Hersteller): Mitglieder aus dem Interface-Stapel, ohne Zustand.
        if (ports.Any(p => p.Aggregate && !members.Values.Any(m => m.Bundle == p.Name)))
            foreach (var entry in await Walk(IfStackStatus))
            {
                var parts = entry.Oid.Split('.');
                if (entry.AsNumber() == 1 && parts.Length > 2
                    && int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var higher)
                    && int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var lower)
                    && byIndex.TryGetValue(lower, out var port) && !port.Aggregate && !members.ContainsKey(lower)
                    && BundleOf(lower, higher) is { } bundle)
                    members[lower] = (bundle, null);
            }

        // LACP oder statisch: Comware sagt es je Nummer der Aggregation (Bridge-Aggregation1020 = 1020), sonst ein Mitglied mit
        // aktivem LACP.
        var comware = (await Walk(ComwareAggMode)).GroupBy(v => Index(v.Oid)).ToDictionary(g => g.Key, g => g.First().AsNumber());
        var numbers = ports.Where(p => p.Aggregate).GroupBy(p => TrailingNumber(p.Name)).Where(g => g.Key is not null && g.Count() == 1)
            .ToDictionary(g => g.Single().Name, g => g.Key!);
        var lacp = members.Where(m => LacpState(states.GetValueOrDefault(m.Key), text) is { } bits && (bits & LacpActivity) != 0)
            .Select(m => m.Value.Bundle).ToHashSet();
        PortBundleMode Mode(string bundle) =>
            (numbers.TryGetValue(bundle, out var number) ? comware.GetValueOrDefault(number) : null) switch
            {
                3 => PortBundleMode.Lacp,
                1 or 2 => PortBundleMode.Static,
                _ => lacp.Contains(bundle) ? PortBundleMode.Lacp : PortBundleMode.Unknown,
            };
        return [.. ports.Select(p => p.Aggregate ? p with { BundleMode = Mode(p.Name) }
            : members.TryGetValue(p.IfIndex, out var member) ? p with { Bundle = member.Bundle, BundleActive = member.Active } : p)];
    }

    /// <summary>
    /// ProCurve/ArubaOS-Switch meldet den LACP-Zustand als Text: die Dezimalzahl des Oktetts, wie es im LACPDU steht („61“ = aktiv,
    /// im Bündel, sammelnd und verteilend). Ein Wert der MIB (BITS) ist genau ein Oktett: Sind alle Werte Ziffern und einer
    /// mehrstellig, ist es dieser Text.
    /// </summary>
    private static bool LacpStatesAsText(IEnumerable<SnmpValue> states)
    {
        var values = states.Select(v => v.AsBytes()).Where(b => b.Length > 0).ToList();
        return values.Count > 0 && values.All(b => b.All(c => c is >= (byte)'0' and <= (byte)'9')) && values.Any(b => b.Length > 1);
    }

    /// <summary>
    /// LACP-Zustand eines Ports in der Bitfolge der MIB (lacpActivity = 0x80, collecting = 0x08, distributing = 0x04); null, wenn er
    /// fehlt. Im LACPDU ist die Aktivität das niedrigste Bit: Der Text von ProCurve wird dafür umgedreht.
    /// </summary>
    private static byte? LacpState(SnmpValue? value, bool text)
    {
        if (value?.AsBytes() is not [var first, ..] bytes)
            return null;
        if (!text)
            return first;
        if (!byte.TryParse(System.Text.Encoding.ASCII.GetString(bytes), NumberStyles.None, CultureInfo.InvariantCulture, out var wire))
            return null;
        byte bits = 0;
        for (var i = 0; i < 8; i++)
            if ((wire & (1 << i)) != 0)
                bits |= (byte)(0x80 >> i);
        return bits;
    }

    /// <summary>„1020“ aus „Bridge-Aggregation1020“; null ohne Ziffern am Ende.</summary>
    private static string? TrailingNumber(string name)
    {
        var start = name.Length;
        while (start > 0 && char.IsAsciiDigit(name[start - 1]))
            start--;
        return start < name.Length ? name[start..].TrimStart('0') is { Length: > 0 } digits ? digits : "0" : null;
    }

    /// <summary>
    /// Aktives Medium je ifIndex aus der MAU-MIB: die Art der Buchse (RJ45, LC …), sonst der Ethernet-Typ. Bei einem Dual-Personality-Port
    /// meldet der Switch die gerade aktive Hälfte. Ohne MAU-MIB oder bei Abbruch leer: das Medium bleibt dann unbekannt.
    /// </summary>
    private static async Task<Dictionary<string, (PortMedium Medium, string? Type)>> MediaAsync(SnmpClient client, CancellationToken ct)
    {
        var result = new Dictionary<string, (PortMedium Medium, string? Type)>();
        if (await client.TryWalkAsync(IfMauType, MaxTableValues, ct) is not { Count: > 0 } types)
            return result;
        // Je MAU (Index ifIndex.MAU) der Typ; die Buchse gehört zum selben MAU (Index ifIndex.MAU.Buchse).
        var maus = types.Select(t => (Key: t.Oid[(IfMauType.Length + 1)..], Value: t)).Where(t => t.Key.Split('.').Length == 2).ToList();
        var jacks = new Dictionary<string, long>();
        foreach (var jack in await client.TryWalkAsync(IfJackType, MaxTableValues, ct) ?? [])
            if (jack.Oid[(IfJackType.Length + 1)..].Split('.') is [var ifIndex, var mau, _] && jack.AsNumber() is { } kind)
                jacks.TryAdd($"{ifIndex}.{mau}", kind);
        // Meldet ein Port mehrere MAUs (Kupfer und SFP getrennt), zählt der aktive; der Status wird nur dann gelesen. Ist keiner
        // als aktiv gemeldet (oder kam der Status nicht), bleibt das Medium unbekannt statt geraten.
        var operational = new HashSet<string>();
        if (maus.GroupBy(m => m.Key.Split('.')[0]).Any(g => g.Count() > 1))
            foreach (var status in await client.TryWalkAsync(IfMauStatus, MaxTableValues, ct) ?? [])
                if (status.AsNumber() == 3)
                    operational.Add(status.Oid[(IfMauStatus.Length + 1)..]);
        foreach (var port in maus.GroupBy(m => m.Key.Split('.')[0]))
        {
            var candidates = port.Count() == 1 ? port.ToList() : port.Where(m => operational.Contains(m.Key)).ToList();
            if (candidates.Count != 1)
                continue;
            var (key, type) = candidates[0];
            var arc = type.AsText() is { } oid && oid.TrimStart('.').StartsWith(MauTypes + ".", StringComparison.Ordinal)
                && Number(oid.TrimStart('.')[(MauTypes.Length + 1)..]) is { } number ? number : 0;
            var (name, byType) = Mau(arc);
            var medium = jacks.GetValueOrDefault(key) switch
            {
                2 or 3 => PortMedium.Copper,
                8 or 9 or 10 or 12 or 14 => PortMedium.Fiber,
                15 or 16 => PortMedium.DirectAttach,
                _ => byType,
            };
            if (name is not null || medium != PortMedium.Unknown)
                result[port.Key] = (medium, name);
        }
        return result;
    }

    /// <summary>Name und Medium der gängigen dot3MauType-Werte (IANA-MAU-MIB); halb und voll duplex heißen gleich.</summary>
    internal static (string? Name, PortMedium Medium) Mau(int arc) => arc switch
    {
        5 or 10 or 11 => ("10BASE-T", PortMedium.Copper),
        15 or 16 => ("100BASE-TX", PortMedium.Copper),
        17 or 18 => ("100BASE-FX", PortMedium.Fiber),
        21 or 22 => ("1000BASE-X", PortMedium.Unknown),
        23 or 24 => ("1000BASE-LX", PortMedium.Fiber),
        25 or 26 => ("1000BASE-SX", PortMedium.Fiber),
        27 or 28 => ("1000BASE-CX", PortMedium.DirectAttach),
        29 or 30 => ("1000BASE-T", PortMedium.Copper),
        31 => ("10GBASE-X", PortMedium.Unknown),
        33 => ("10GBASE-R", PortMedium.Unknown),
        34 => ("10GBASE-ER", PortMedium.Fiber),
        35 => ("10GBASE-LR", PortMedium.Fiber),
        36 => ("10GBASE-SR", PortMedium.Fiber),
        41 => ("10GBASE-CX4", PortMedium.DirectAttach),
        46 => ("100BASE-LX10", PortMedium.Fiber),
        47 or 48 => ("1000BASE-BX10", PortMedium.Fiber),
        49 => ("1000BASE-LX10", PortMedium.Fiber),
        54 => ("10GBASE-T", PortMedium.Copper),
        55 => ("10GBASE-LRM", PortMedium.Fiber),
        71 => ("40GBASE-CR4", PortMedium.DirectAttach),
        72 => ("40GBASE-SR4", PortMedium.Fiber),
        73 => ("40GBASE-FR", PortMedium.Fiber),
        74 => ("40GBASE-LR4", PortMedium.Fiber),
        _ => (null, PortMedium.Unknown),
    };

    /// <summary>
    /// Netzteile, Lüfter und Module aus der ENTITY-MIB mit dem Mitglied, in dessen Gehäuse sie stecken, dazu leere Schächte (HPE nennt sie
    /// "Power Supply Bay 1" usw.). Zustand bei Comware aus hh3cEntityExtErrorStatus, sonst aus den Alarmen der ENTITY-STATE-MIB; deren
    /// Betriebszustand zählt nicht, weil HPE einen stehenden, aber gesunden Lüfter als "disabled" meldet.
    /// </summary>
    private static async Task PartsAsync(SnmpClient client, SnmpFacts facts, int? enterprise, IReadOnlyDictionary<string, int> chassisMembers, CancellationToken ct)
    {
        // entPhysicalClass: chassis(3), container(5), powerSupply(6), fan(7), module(9).
        if (await client.TryWalkAsync(EntityTable + ".5", MaxTableValues, ct) is not { } classValues)
            return;
        var classes = classValues.ToDictionary(v => Index(v.Oid), v => v.AsNumber() ?? 0);
        var parts = classes.Where(c => c.Value is 6 or 7 or 9).Select(c => c.Key).OrderBy(i => Number(i) ?? int.MaxValue).ToList();
        var containers = classes.Where(c => c.Value == 5).Select(c => c.Key).ToList();
        var values = await GetChunkedAsync(client, [
            .. parts.SelectMany(i => new[] { $"{EntityTable}.7.{i}", $"{EntityTable}.13.{i}", $"{EntityTable}.11.{i}", $"{EntityTable}.4.{i}" }),
            .. containers.Select(i => $"{EntityTable}.7.{i}")], ct);
        if (values is null)
            return;
        string? Cell(int column, string index) => Text(values, $"{EntityTable}.{column}.{index}")?.Trim() is { Length: > 0 } text ? text : null;

        // Namenlose Teile heißen wie ihre Beschreibung (entPhysicalDescr).
        var unnamed = parts.Where(i => Cell(7, i) is null).ToList();
        if (unnamed.Count > 0)
        {
            if (await GetChunkedAsync(client, [.. unnamed.Select(i => $"{EntityTable}.2.{i}")], ct) is not { } descriptions)
                return;
            foreach (var (oid, value) in descriptions)
                values[oid] = value;
        }
        string Name(string index) => Cell(7, index) ?? Cell(2, index) ?? $"#{index}";

        var parent = new Dictionary<string, string>();
        foreach (var part in parts)
            if (values.GetValueOrDefault($"{EntityTable}.4.{part}")?.AsNumber() is > 0 and var up)
                parent[part] = up.ToString(CultureInfo.InvariantCulture);
        var candidates = containers.Where(c => Cell(7, c) is { } name && BayKind(name) is not null).ToList();

        // Wo jedes Teil steckt: entPhysicalContainedIn bis zum Gehäuse, je Runde die Eltern der noch offenen Einträge.
        var open = candidates.Concat(parent.Values).Where(i => classes.GetValueOrDefault(i) != 3 && !parent.ContainsKey(i)).Distinct().ToList();
        for (var round = 0; round < 8 && open.Count > 0; round++)
        {
            if (await GetChunkedAsync(client, [.. open.Select(i => $"{EntityTable}.4.{i}")], ct) is not { } more)
                return;
            var next = new List<string>();
            foreach (var index in open)
                if (more.GetValueOrDefault($"{EntityTable}.4.{index}")?.AsNumber() is > 0 and var up)
                {
                    var key = up.ToString(CultureInfo.InvariantCulture);
                    parent[index] = key;
                    if (classes.GetValueOrDefault(key) != 3 && !parent.ContainsKey(key))
                        next.Add(key);
                }
            open = [.. next.Distinct()];
        }
        // Ein Schacht ist leer, wenn nichts in ihm steckt; der "Power supply bay pseudocontainer" enthält die Schächte selbst.
        var filled = parent.Values.ToHashSet();
        var bays = candidates.Where(c => !filled.Contains(c)).ToList();
        int? Member(string index)
        {
            for (var depth = 0; depth < 10; depth++)
            {
                if (classes.GetValueOrDefault(index) == 3)
                    return chassisMembers.TryGetValue(index, out var member) ? member : null;
                if (!classes.ContainsKey(index))
                    return SchemeMember(index, chassisMembers);
                if (parent.GetValueOrDefault(index) is not { } up)
                    return null;
                index = up;
            }
            return null;
        }

        var stateRoot = enterprise == 25506 ? ComwareErrorStatus : EntityStateAlarm;
        if (await GetChunkedAsync(client, [.. parts.Select(i => $"{stateRoot}.{i}")], ct) is not { } states)
            return;
        DevicePartState State(string index) => states.GetValueOrDefault($"{stateRoot}.{index}") is not { } value ? DevicePartState.Unknown
            : enterprise == 25506 ? value.AsNumber() switch { 2 => DevicePartState.Ok, 4 => DevicePartState.Missing, 1 or null => DevicePartState.Unknown, _ => DevicePartState.Faulty }
            : Alarmed(value.AsBytes()) ? DevicePartState.Faulty : DevicePartState.Ok;

        facts.Parts = [.. parts.Select(i => new DevicePartFacts(Member(i), classes[i] switch { 6 => DevicePartKind.PowerSupply, 7 => DevicePartKind.Fan, _ => DevicePartKind.Module },
                Name(i), Cell(13, i), Cell(11, i), State(i)))
            .Concat(bays.Select(b => new DevicePartFacts(Member(b), BayKind(Cell(7, b)!)!.Value, Cell(7, b)!, null, null, DevicePartState.Missing)))
            .OrderBy(p => p.Member ?? 0).ThenBy(p => p.Kind)];
        facts.PartsRead = true;
    }

    /// <summary>
    /// Mitglied zu einem Eintrag, den die ENTITY-MIB als Elternteil nennt, aber nicht enthält (die 2920 nennt für Modul A den Schacht
    /// 121001, den sie nicht meldet). HPE zählt die Einträge je Mitglied als Mitglied·100000 + Typ·1000 + Nummer, das Gehäuse von
    /// Mitglied 1 ist 101001: gleiche Stellen vor den letzten fünf, gleiche Länge.
    /// </summary>
    internal static int? SchemeMember(string index, IReadOnlyDictionary<string, int> chassisMembers)
    {
        if (index.Length <= 5)
            return null;
        var matches = chassisMembers.Where(c => c.Key.Length == index.Length && c.Key[..^5] == index[..^5]).ToList();
        return matches.Count == 1 ? matches[0].Value : null;
    }

    /// <summary>Was in einen leeren Schacht gehört, nach seinem Namen ("Power Supply Bay 1", "Expansion Module A Bay").</summary>
    internal static DevicePartKind? BayKind(string name) =>
        !name.Contains("Bay", StringComparison.OrdinalIgnoreCase) ? null
        : name.Contains("Power", StringComparison.OrdinalIgnoreCase) ? DevicePartKind.PowerSupply
        : name.Contains("Fan", StringComparison.OrdinalIgnoreCase) ? DevicePartKind.Fan
        : name.Contains("Module", StringComparison.OrdinalIgnoreCase) ? DevicePartKind.Module
        : null;

    /// <summary>entStateAlarm (BITS, Bit 0 = höchstes Bit des ersten Bytes): critical(2), major(3), minor(4) oder warning(5) gesetzt.</summary>
    internal static bool Alarmed(byte[] bits) => bits.Length > 0 && (bits[0] & 0x3C) != 0;

    /// <summary>Namen der Ports: Bridge-Port bzw. LLDP-Portnummer → ifIndex → ifName (sonst ifDescr).</summary>
    /// <param name="Mapped">Der Switch ordnet seine Bridge-Ports Schnittstellen zu (dot1dBasePortIfIndex).</param>
    private sealed record PortNames(Func<int, string?> Bridge, Func<int, string?> Lldp, IReadOnlyDictionary<string, string> Interfaces, bool Mapped = false);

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
        return new PortNames(Bridge, Lldp, ifNames, bridge.Count > 0);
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
        // Die CPU-Schnittstelle (FASTPATH: "CPU Interface:  5/1") ist keine Buchse; an ihr lernt der Switch seine eigenen Adressen.
        string? Port(int port) => names.Bridge(port) is { } name && !CpuInterface().IsMatch(name) ? name : null;
        return Lldp.MacTable(ports.Select(p => (p.Oid[(portRoot.Length + 1)..], p.AsNumber(), status.GetValueOrDefault(p.Oid[(portRoot.Length + 1)..]))), withVlan,
            Port, keepUnnamed: !names.Mapped);
    }

    [GeneratedRegex(@"^\s*CPU Interface", RegexOptions.IgnoreCase)]
    private static partial Regex CpuInterface();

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

    /// <summary>
    /// Sophos Firewall (SFOS): das Modell aus dem Gerätetyp, die Seriennummer aus dem Appliance Key und die Laufzeit des Geräts
    /// statt der des Agenten. "Not Available" ist kein Wert, eine Laufzeit von 0 Ticks ebenso wenig: Das Gerät läuft mindestens
    /// so lange wie der Agent, der gerade antwortet; dann bleibt dessen Laufzeit die bessere Schätzung.
    /// </summary>
    private static async Task SophosAsync(SnmpClient client, SnmpFacts facts, CancellationToken ct)
    {
        var values = await client.GetAsync([SophosDeviceType, SophosFirmware, SophosApplianceKey, SophosUptime], ct) ?? [];
        string? Available(string oid) => Text(values, oid)?.Trim() is { Length: > 0 } text && !text.Equals("Not Available", StringComparison.OrdinalIgnoreCase) ? text : null;
        facts.Model ??= DeviceModels.SophosModel(Available(SophosDeviceType));
        facts.SerialNumber ??= Available(SophosApplianceKey);
        facts.Firmware ??= Available(SophosFirmware);
        if (values.GetValueOrDefault(SophosUptime)?.AsNumber() is long ticks and > 0)
            facts.UptimeSeconds = ticks / 100;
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

    /// <summary>
    /// Beschreibung, Modellname, Seriennummer, Hersteller und Firmware des Gehäuses (entPhysicalClass = chassis) oder des
    /// ersten Eintrags; was davon Modell und Artikelnummer ist, entscheidet der Server (<see cref="DeviceModels"/>).
    /// </summary>
    private static async Task EntityAsync(SnmpClient client, SnmpFacts facts, CancellationToken ct)
    {
        var classes = await client.WalkAsync(EntityTable + ".5", 64, ct);
        if (classes.Count == 0)
            return;
        var index = (classes.FirstOrDefault(c => c.AsNumber() == 3) ?? classes[0]).Oid[(EntityTable.Length + 3)..];
        string Column(int column) => $"{EntityTable}.{column}.{index}";
        if (await client.GetAsync([Column(2), Column(10), Column(11), Column(12), Column(13)], ct) is not { } values)
            return;
        facts.Entity = new EntityFacts(Text(values, Column(2)), Text(values, Column(13)), Text(values, Column(11)), Text(values, Column(10)), Text(values, Column(12)));
        facts.Manufacturer ??= facts.Entity.Manufacturer;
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

    /// <summary>Die Engine-ID als Hex; null, wenn sie fehlt oder nichts unterscheidet (RFC 3411: 5 bis 32 Bytes, nicht nur Nullen).</summary>
    internal static string? EngineIdHex(SnmpValue? value) =>
        value is { Missing: false, Type: SnmpValue.OctetString } && value.AsBytes() is { Length: >= 5 and <= 32 } bytes && bytes.Any(b => b != 0)
            ? Convert.ToHexString(bytes)
            : null;

    private static string Index(string oid) => oid[(oid.LastIndexOf('.') + 1)..];

    private static string? Text(Dictionary<string, SnmpValue> values, string oid) =>
        values.GetValueOrDefault(oid)?.AsText() is { Length: > 0 } text ? text : null;
}
