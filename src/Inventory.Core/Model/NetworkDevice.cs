namespace Inventory.Core.Model;

/// <summary>Art eines Netzwerkgeräts. Werte nur anhängen, nie umsortieren.</summary>
public enum DeviceKind
{
    Unknown = 0,
    Printer = 1,
    Switch = 2,
    Router = 3,
    Firewall = 4,
    AccessPoint = 5,
    Storage = 6,
    /// <summary>Linux-/Unix-Rechner (Server oder Appliance ohne genauere Einordnung).</summary>
    Linux = 7,
    Windows = 8,
    Hypervisor = 9,
    Camera = 10,
    Phone = 11,
    Ups = 12,
    /// <summary>Verwaltungsschnittstelle eines Servers (iLO, iDRAC, IPMI).</summary>
    Management = 13,
    /// <summary>Kleingeräte wie Sensoren, Steckdosen, Mediengeräte.</summary>
    Iot = 14,
    Apple = 15,
}

/// <summary>Ein IP-Bereich, den der Server nach Geräten absucht.</summary>
public class NetworkRange
{
    public int Id { get; set; }
    public required string Name { get; set; }
    /// <summary>CIDR (10.0.0.0/24), Bereich (10.0.0.10-10.0.0.50 oder 10.0.0.10-50) oder einzelne Adressen; mehrere durch Komma oder Zeilenumbruch.</summary>
    public required string Addresses { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Über <see cref="Abstractions.ISecretProtector"/> verschlüsselte SNMP-Communities (eine je Zeile); null = die allgemeine Einstellung.</summary>
    public string? ProtectedCommunities { get; set; }
    /// <summary>Eigenes Zeitlimit je SNMP-Anfrage in Millisekunden; null = die allgemeine Einstellung.</summary>
    public int? SnmpTimeoutMs { get; set; }
    public string? Notes { get; set; }
    public DateTime? LastScanUtc { get; set; }
    public string? LastResult { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Ein Gerät im Netz, gefunden durch den Gerätescan. Die Adresse ist der Schlüssel; wandert ein Gerät mit bekannter MAC auf eine andere Adresse, zieht der Eintrag mit.</summary>
public class NetworkDevice
{
    public int Id { get; set; }
    public required string IpAddress { get; set; }
    public string? MacAddress { get; set; }
    /// <summary>Hersteller laut MAC-Adresse.</summary>
    public string? MacVendor { get; set; }
    /// <summary>Vom Benutzer vergebener Name; sonst gilt <see cref="DiscoveredName"/>.</summary>
    public string? Name { get; set; }
    /// <summary>sysName, Windows-Name oder Reverse-DNS.</summary>
    public string? DiscoveredName { get; set; }
    public string DisplayName => Name ?? DiscoveredName ?? IpAddress;

    public DeviceKind DetectedKind { get; set; }
    /// <summary>Vom Benutzer festgelegte Art; überstimmt die Erkennung.</summary>
    public DeviceKind? KindOverride { get; set; }
    public DeviceKind Kind => KindOverride ?? DetectedKind;
    /// <summary>Woran die Art erkannt wurde, für die Anzeige.</summary>
    public string? KindReason { get; set; }

    public string? Manufacturer { get; set; }
    /// <summary>Modellname, z. B. "HPE 1950 48G 2SFP+ 2XGT PoE+".</summary>
    public string? Model { get; set; }
    /// <summary>Artikelnummer des Herstellers, z. B. "JG963A".</summary>
    public string? PartNumber { get; set; }
    public string? SerialNumber { get; set; }
    public string? Firmware { get; set; }
    /// <summary>
    /// Woher <see cref="Model"/> stammt (<see cref="DeviceModels"/>, <see cref="DeviceFactSource.Manual"/> = von Hand);
    /// null bei Werten aus Versionen vor der Quellenangabe.
    /// </summary>
    public DeviceFactSource? ModelSource { get; set; }
    public DeviceFactSource? PartNumberSource { get; set; }
    public DeviceFactSource? SerialNumberSource { get; set; }
    public DeviceFactSource? FirmwareSource { get; set; }
    /// <summary>Was der Scan für <see cref="Model"/> erkannt hat, auch wenn ein Wert von Hand gilt; daraus „auf Scan-Wert zurücksetzen“.</summary>
    public string? ScannedModel { get; set; }
    public DeviceFactSource? ScannedModelSource { get; set; }
    public string? ScannedPartNumber { get; set; }
    public DeviceFactSource? ScannedPartNumberSource { get; set; }
    public string? ScannedSerialNumber { get; set; }
    public DeviceFactSource? ScannedSerialNumberSource { get; set; }
    public string? ScannedFirmware { get; set; }
    public DeviceFactSource? ScannedFirmwareSource { get; set; }

    /// <summary>Modell, Artikelnummer, Seriennummer und Firmware, je mit Quelle und dem Wert des letzten Scans.</summary>
    public IReadOnlyList<DeviceFactView> Facts() =>
    [
        new(DeviceFactField.Model, Model, ModelSource, ScannedModel, ScannedModelSource),
        new(DeviceFactField.PartNumber, PartNumber, PartNumberSource, ScannedPartNumber, ScannedPartNumberSource),
        new(DeviceFactField.SerialNumber, SerialNumber, SerialNumberSource, ScannedSerialNumber, ScannedSerialNumberSource),
        new(DeviceFactField.Firmware, Firmware, FirmwareSource, ScannedFirmware, ScannedFirmwareSource),
    ];

    /// <summary>Setzt einen Wert von Hand; leer = wieder der Wert des letzten Scans.</summary>
    public void SetFact(DeviceFactField field, string? value)
    {
        var manual = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        switch (field)
        {
            case DeviceFactField.Model:
                (Model, ModelSource) = manual is null ? (ScannedModel, ScannedModelSource) : (manual, DeviceFactSource.Manual);
                break;
            case DeviceFactField.PartNumber:
                (PartNumber, PartNumberSource) = manual is null ? (ScannedPartNumber, ScannedPartNumberSource) : (manual, DeviceFactSource.Manual);
                break;
            case DeviceFactField.SerialNumber:
                (SerialNumber, SerialNumberSource) = manual is null ? (ScannedSerialNumber, ScannedSerialNumberSource) : (manual, DeviceFactSource.Manual);
                break;
            default:
                (Firmware, FirmwareSource) = manual is null ? (ScannedFirmware, ScannedFirmwareSource) : (manual, DeviceFactSource.Manual);
                break;
        }
    }
    /// <summary>Modellname und Artikelnummer zusammen ("HPE 1950 48G 2SFP+ 2XGT PoE+ (JG963A)"), für die Anzeige und die Suche nach Port-Layouts.</summary>
    public string? ModelText => Model is null ? PartNumber
        : PartNumber is null || Model.Contains(PartNumber, StringComparison.OrdinalIgnoreCase) ? Model : $"{Model} ({PartNumber})";
    /// <summary>Geschätztes Betriebssystem (z. B. aus dem SSH-Banner oder sysDescr).</summary>
    public string? OsGuess { get; set; }

    /// <summary>Eigene Adressen eines Routers als "ip/präfix", kommagetrennt (per SNMP); null bei anderen Geräten.</summary>
    public string? InterfaceAddresses { get; set; }

    /// <summary>Eigene Chassis-ID aus LLDP; daran erkennen die Nachbarn das Gerät.</summary>
    public string? LldpChassisId { get; set; }
    /// <summary>SNMP-Version der letzten Antwort (0 = v1, 1 = v2c, 3 = v3).</summary>
    public int? SnmpVersion { get; set; }
    /// <summary>Der SNMPv3-Benutzer der letzten Antwort.</summary>
    public string? SnmpUser { get; set; }

    /// <summary>Offene TCP-Ports, kommagetrennt und aufsteigend.</summary>
    public string? OpenPorts { get; set; }
    public bool PingReply { get; set; }
    /// <summary>Hat irgendwann auf SNMP geantwortet; bleibt gesetzt, auch wenn es das nicht mehr tut (siehe <see cref="SnmpSilent"/>).</summary>
    public bool SnmpResponded { get; set; }
    /// <summary>Wann SNMP zuletzt geantwortet hat; null = nicht, seit Inventory das festhält.</summary>
    public DateTime? SnmpSeenUtc { get; set; }

    /// <summary>Ab so langer Zeit ohne SNMP-Antwort, während das Gerät sonst antwortet, gilt SNMP als verstummt: Ein einzelner verlorener Scan zählt nicht.</summary>
    public static readonly TimeSpan SnmpSilentAfter = TimeSpan.FromHours(12);

    /// <summary>
    /// Hat früher auf SNMP geantwortet, in den Scans der letzten Zeit aber nicht mehr, obwohl es erreichbar war (Zugang am Gerät geändert,
    /// Community oder Benutzer falsch). Was SNMP geliefert hat (Ports, MAC-Tabelle, LLDP), ist dann alt oder fehlt.
    /// </summary>
    public bool SnmpSilent => SnmpResponded && (SnmpSeenUtc is not { } snmp || LastSeenUtc - snmp > SnmpSilentAfter);

    /// <summary>
    /// Der letzte Scan seines Bereichs hat das Gerät nicht mehr gesehen (ausgeschaltet, abgebaut, andere Adresse). Eine halbe Stunde
    /// Spielraum: Der Scan eines großen Bereichs dauert, und sein Zeitpunkt steht erst am Ende fest.
    /// </summary>
    public bool Missed => NetworkRange?.LastScanUtc is { } scanned && LastSeenUtc < scanned.AddMinutes(-30);
    public string? SysDescr { get; set; }
    public string? SysObjectId { get; set; }
    public string? SysLocation { get; set; }
    public string? SysContact { get; set; }
    public long? UptimeSeconds { get; set; }
    public long? PageCount { get; set; }
    public string? SshBanner { get; set; }
    public string? Banner { get; set; }
    public string? HttpServer { get; set; }
    public string? HttpTitle { get; set; }
    public string? TlsSubject { get; set; }
    /// <summary>SHA-256 des Zertifikats der Weboberfläche (Hex): Beleg für Vorschläge, dass Adressen ein Gerät sind.</summary>
    public string? TlsFingerprint { get; set; }
    /// <summary>DNS-Namen aus dem Subject Alternative Name des Zertifikats, kommagetrennt.</summary>
    public string? TlsNames { get; set; }
    /// <summary>snmpEngineID (Hex): auf allen Adressen eines SNMP-Agenten gleich.</summary>
    public string? SnmpEngineId { get; set; }
    public string? ReverseName { get; set; }
    /// <summary>Name, den ein Windows-Rechner (oder Samba) über SMB nennt.</summary>
    public string? WindowsName { get; set; }

    /// <summary>Ein Windows-Rechner, der (noch) nicht in der Rechnerliste steht und sich übernehmen lässt.</summary>
    public bool CanAdopt => Kind == DeviceKind.Windows && ComputerId is null;

    /// <summary>Der inventarisierte Rechner unter dieser Adresse, wenn es einer ist.</summary>
    public int? ComputerId { get; set; }
    public Computer? Computer { get; set; }
    public int? NetworkRangeId { get; set; }
    public NetworkRange? NetworkRange { get; set; }
    /// <summary>Eigene Inventarnummer (Aufkleber); trägt der Benutzer ein, der Scan kennt sie nicht.</summary>
    public string? InventoryNumber { get; set; }
    public string? Notes { get; set; }

    public DateTime FirstSeenUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    public List<DeviceSupply> Supplies { get; set; } = [];

    /// <summary>Der Switch ist ein Stack aus mehreren Geräten; die Mitglieder stehen in <see cref="StackMember"/>.</summary>
    public StackKind StackKind { get; set; }

    public IEnumerable<int> Ports => (OpenPorts ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse);
}

/// <summary>Wie mehrere Switches zu einem verbunden sind. Werte nur anhängen.</summary>
public enum StackKind
{
    /// <summary>Kein Stack (oder einer mit nur einem Mitglied).</summary>
    None = 0,
    /// <summary>Stacking über eigene Stacking-Ports, z. B. bei HPE 2920 und Aruba 2930M (HP-STACK-MIB); der Leiter heißt Commander.</summary>
    Backplane = 1,
    /// <summary>IRF bei Comware: Switches verbunden über normale Ports, die zu IRF-Ports gebunden sind (HH3C-STACK-MIB).</summary>
    Irf = 2,
}

/// <summary>Rolle eines Mitglieds im Stack. Werte nur anhängen.</summary>
public enum StackRole
{
    Unknown = 0,
    /// <summary>Leitet den Stack (Commander bei HPE, Master bei IRF).</summary>
    Master = 1,
    /// <summary>Übernimmt, wenn der Leiter ausfällt.</summary>
    Standby = 2,
    Member = 3,
    /// <summary>Eingetragen, aber gerade nicht bereit: startet, abgeschaltet, ohne Verbindung oder mit unpassender Firmware.</summary>
    NotReady = 4,
    /// <summary>Im Stack eingetragen, aber nicht vorhanden.</summary>
    Missing = 5,
}

/// <summary>Ein Gerät in einem Stack. Je Scan des Stacks neu geschrieben.</summary>
public class StackMember
{
    public int Id { get; set; }
    /// <summary>Der Stack (das Gerät unter seiner Verwaltungsadresse).</summary>
    public int NetworkDeviceId { get; set; }
    /// <summary>Mitgliedsnummer, wie sie in den Portnamen steht (1/0/1, 2/1).</summary>
    public int Number { get; set; }
    public StackRole Role { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? Firmware { get; set; }
    public string? MacAddress { get; set; }
    /// <summary>Priorität bei der Wahl des Leiters; höher gewinnt.</summary>
    public int? Priority { get; set; }
}

/// <summary>
/// Standort eines Stack-Mitglieds, in Inventory gepflegt: Der Switch meldet nur eine sysLocation für den ganzen Stack, die Mitglieder können
/// aber in verschiedenen Räumen stehen. Anders als <see cref="StackMember"/> bleibt er über Scans erhalten.
/// </summary>
public class StackMemberLocation
{
    public int Id { get; set; }
    public int NetworkDeviceId { get; set; }
    /// <summary>Mitgliedsnummer wie in <see cref="StackMember.Number"/>.</summary>
    public int Member { get; set; }
    /// <summary>„Gebäude / Raum / Schrank“ wie eine sysLocation, z. B. „AB / Serverraum / S03“ (siehe <see cref="Locations"/>).</summary>
    public required string Location { get; set; }
    /// <summary>Oberste Höheneinheit im Schrank; ordnet die Mitglieder eines Standorts.</summary>
    public int? RackUnit { get; set; }
    public DateTime ChangedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Ein Stacking-Port eines Mitglieds (HPE: Port 1 oder 2 des Stacking-Moduls; IRF: IRF-Port 1 oder 2). Je Scan des Stacks neu
/// geschrieben; zwei Ports, die einander als Nachbarn nennen, sind ein Stacking-Kabel.
/// </summary>
public class StackPort
{
    public int Id { get; set; }
    public int NetworkDeviceId { get; set; }
    public int Member { get; set; }
    public int Port { get; set; }
    /// <summary>Link aktiv; null = unbekannt.</summary>
    public bool? Up { get; set; }
    /// <summary>Mitglied am anderen Ende; null = nichts angeschlossen.</summary>
    public int? NeighborMember { get; set; }
    /// <summary>Port am anderen Ende, wenn der Switch ihn nennt (HPE); bei IRF nur das Mitglied.</summary>
    public int? NeighborPort { get; set; }
    /// <summary>Die Ports, die zu diesem IRF-Port gebunden sind, kommagetrennt (FortyGigE1/0/52); leer bei HPE.</summary>
    public string? Interfaces { get; set; }
}

/// <summary>Der Weg vom Server zu einem Ziel (Traceroute), gemessen beim Gerätescan; zeigt, welche Router die Netze verbinden.</summary>
public class NetworkTrace
{
    public int Id { get; set; }
    public required string Target { get; set; }
    /// <summary>Antwortende Router der Reihe nach, kommagetrennt; "*" = dieser Hop hat nicht geantwortet. Ohne das Ziel selbst.</summary>
    public string Hops { get; set; } = "";
    /// <summary>Das Ziel hat geantwortet; nur dann ist der letzte Hop sicher das Gateway seines Netzes.</summary>
    public bool Reached { get; set; }
    public DateTime TracedUtc { get; set; } = DateTime.UtcNow;

    public IReadOnlyList<string?> HopList => Hops.Length == 0 ? [] : [.. Hops.Split(',').Select(h => h == "*" ? null : h)];
}

/// <summary>Fähigkeiten eines LLDP-Nachbarn (LldpSystemCapabilitiesMap). Werte nur anhängen.</summary>
[Flags]
public enum LldpCapabilities
{
    None = 0,
    Other = 1,
    Repeater = 2,
    Bridge = 4,
    AccessPoint = 8,
    Router = 16,
    Telephone = 32,
    Docsis = 64,
    Station = 128,
}

/// <summary>Ein Nachbar, den ein Gerät per LLDP an einem seiner Ports meldet.</summary>
public class DeviceNeighbor
{
    public int Id { get; set; }
    /// <summary>Das Gerät, das den Nachbarn meldet.</summary>
    public int NetworkDeviceId { get; set; }
    /// <summary>Der eigene Port, an dem der Nachbar hängt.</summary>
    public required string LocalPort { get; set; }
    public string? ChassisId { get; set; }
    /// <summary>Port des Nachbarn, an dem die Verbindung ankommt.</summary>
    public string? PortId { get; set; }
    public string? PortDescription { get; set; }
    public string? SystemName { get; set; }
    public string? SystemDescription { get; set; }
    public string? ManagementAddress { get; set; }
    public LldpCapabilities Capabilities { get; set; }
    /// <summary>Der Nachbar als gescanntes Gerät, wenn er sich zuordnen ließ (Adresse, Chassis-ID oder Name).</summary>
    public int? NeighborDeviceId { get; set; }
    public NetworkDevice? NeighborDevice { get; set; }

    /// <summary>Hinter dem Port liegt ein weiterer Switch oder Router; die dort gelernten Adressen ziehen nur durch.</summary>
    public bool LeadsToInfrastructure => Capabilities.HasFlag(LldpCapabilities.Router)
        || (Capabilities.HasFlag(LldpCapabilities.Bridge) && (Capabilities & (LldpCapabilities.Telephone | LldpCapabilities.AccessPoint | LldpCapabilities.Station)) == 0);

    /// <summary>Anzeigename: Systemname, sonst Verwaltungsadresse, sonst Chassis-ID.</summary>
    public string DisplayName => SystemName ?? ManagementAddress ?? ChassisId ?? "?";

    /// <summary>Flache Kopie, z. B. um sie in der Verkabelung einem anderen Gerät zuzuordnen, ohne das Original zu ändern.</summary>
    public DeviceNeighbor Copy() => (DeviceNeighbor)MemberwiseClone();
}

/// <summary>
/// Eine MAC-Adresse, die ein Switch an einem Port gelernt hat. Je Scan des Switches neu geschrieben; zeigt, an welchem Port ein
/// Rechner oder Gerät hängt.
/// </summary>
public class DevicePortMac
{
    /// <summary>Flache Kopie, z. B. um sie in der Verkabelung einem anderen Gerät zuzuordnen, ohne das Original zu ändern.</summary>
    public DevicePortMac Copy() => (DevicePortMac)MemberwiseClone();

    public int Id { get; set; }
    /// <summary>Der Switch.</summary>
    public int NetworkDeviceId { get; set; }
    public required string Port { get; set; }
    public required string MacAddress { get; set; }
    public int? Vlan { get; set; }
    /// <summary>Der Port führt zu einem weiteren Switch oder Router (LLDP oder dessen MAC dort); Adressen hier ziehen nur durch.</summary>
    public bool Uplink { get; set; }
    /// <summary>So viele Adressen hat der Switch an diesem Port gelernt; je weniger, desto näher sitzt das Gerät.</summary>
    public int PortMacCount { get; set; }
}

/// <summary>Ein Ethernet-Port oder Port-Bündel eines Switches (IF-MIB). Je Scan des Switches neu geschrieben; zeigt auch die freien Ports.</summary>
public class DevicePort
{
    /// <summary>Flache Kopie, z. B. um sie in der Verkabelung einem anderen Gerät zuzuordnen, ohne das Original zu ändern.</summary>
    public DevicePort Copy() => (DevicePort)MemberwiseClone();

    public int Id { get; set; }
    /// <summary>Der Switch.</summary>
    public int NetworkDeviceId { get; set; }
    /// <summary>Name wie in der MAC-Tabelle und bei LLDP (ifName, sonst ifDescr).</summary>
    public required string Name { get; set; }
    public int IfIndex { get; set; }
    /// <summary>Link aktiv (ifOperStatus up); null = unbekannt.</summary>
    public bool? Up { get; set; }
    public int? SpeedMbps { get; set; }
    /// <summary>Beschreibung, die am Switch für den Port eingetragen ist (ifAlias).</summary>
    public string? Alias { get; set; }
    /// <summary>Ein Bündel mehrerer Ports (LACP, Trunk).</summary>
    public bool Aggregate { get; set; }
    /// <summary>Was gerade aktiv ist (MAU-MIB): bei Dual-Personality-Ports die Buchse oder der SFP-Schacht.</summary>
    public PortMedium Medium { get; set; }
    /// <summary>Ethernet-Typ laut MAU-MIB, z. B. 1000BASE-T oder 10GBASE-SR; zeigt bei SFP-Ports das eingesteckte Modul.</summary>
    public string? MauType { get; set; }
    /// <summary>Das Bündel, zu dem der Port gehört: der Name des Bündel-Ports, etwa Trk2 oder Bridge-Aggregation1020. null = keinem.</summary>
    public string? Bundle { get; set; }
    /// <summary>
    /// Der Port trägt im Bündel Verkehr (bei LACP: sammelt und verteilt). false = er gehört dazu, ist aber nicht ausgewählt (kein
    /// Link, Partner antwortet nicht); null = unbekannt, etwa bei statischen Bündeln: Dann zählt der Link.
    /// </summary>
    public bool? BundleActive { get; set; }
    /// <summary>Beim Bündel-Port selbst: mit LACP ausgehandelt oder statisch.</summary>
    public PortBundleMode BundleMode { get; set; }
}

/// <summary>Wie ein Port-Bündel zustande kommt. Werte nur anhängen.</summary>
public enum PortBundleMode
{
    Unknown = 0,
    /// <summary>Fest eingestellt, ohne Absprache mit der Gegenstelle (Trunk, statische Aggregation).</summary>
    Static = 1,
    /// <summary>Mit der Gegenstelle über LACP ausgehandelt.</summary>
    Lacp = 2,
}

/// <summary>Medium eines Ports. Werte nur anhängen.</summary>
public enum PortMedium
{
    Unknown = 0,
    /// <summary>Kupfer: RJ45-Buchse.</summary>
    Copper = 1,
    /// <summary>Glasfaser: ein Transceiver im SFP-/QSFP-Schacht.</summary>
    Fiber = 2,
    /// <summary>Direct-Attach-Kupferkabel im SFP-/QSFP-Schacht.</summary>
    DirectAttach = 3,
}

/// <summary>Art eines Hardware-Teils. Werte nur anhängen.</summary>
public enum DevicePartKind
{
    PowerSupply = 1,
    Fan = 2,
    /// <summary>Steckmodul (Erweiterungs-, Stacking- oder Port-Modul).</summary>
    Module = 3,
}

/// <summary>Zustand eines Hardware-Teils. Werte nur anhängen.</summary>
public enum DevicePartState
{
    Unknown = 0,
    Ok = 1,
    /// <summary>Der Switch meldet einen Fehler oder Alarm.</summary>
    Faulty = 2,
    /// <summary>Schacht leer bzw. Teil nicht vorhanden.</summary>
    Missing = 3,
}

/// <summary>Woher Modell, Artikelnummer, Seriennummer oder Firmware eines Geräts stammen. Werte nur anhängen.</summary>
public enum DeviceFactSource
{
    /// <summary>Eine MIB des Geräts selbst (Drucker, USV, NAS).</summary>
    DeviceMib = 1,
    /// <summary>Der Gehäuse-Eintrag der ENTITY-MIB.</summary>
    EntityMib = 2,
    /// <summary>Die sysObjectID-Tabelle (models/*.json).</summary>
    SysObjectId = 3,
    /// <summary>Ein Muster für die sysDescr einer Gerätefamilie.</summary>
    SysDescr = 4,
    /// <summary>Von Hand eingetragen; der Scan überschreibt den Wert nicht.</summary>
    Manual = 5,
}

/// <summary>Die Werte eines Geräts, die man von Hand festlegen kann.</summary>
public enum DeviceFactField
{
    Model,
    PartNumber,
    SerialNumber,
    Firmware,
}

/// <summary>
/// Ein Wert, wie Inventory ihn zeigt (von Hand oder vom Scan), dazu der Wert des letzten Scans. Weicht der Scan von einem
/// Wert von Hand ab (etwa nach einem Firmware-Update), ist <see cref="Deviates"/> gesetzt.
/// </summary>
public sealed record DeviceFactView(DeviceFactField Field, string? Value, DeviceFactSource? Source, string? Scanned, DeviceFactSource? ScannedSource)
{
    public bool Manual => Source == DeviceFactSource.Manual;
    public bool Deviates => Manual && Scanned is not null && !string.Equals(Scanned, Value, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Netzteil, Lüfter oder Modul eines Switches (ENTITY-MIB), auch leere Schächte. Je Scan des Switches neu geschrieben.</summary>
public class DevicePart
{
    public int Id { get; set; }
    public int NetworkDeviceId { get; set; }
    /// <summary>Stack-Mitglied, in dem das Teil steckt; null bei einem einzelnen Switch.</summary>
    public int? Member { get; set; }
    public DevicePartKind Kind { get; set; }
    /// <summary>Name, den der Switch nennt (Power Supply 2, FAN 1, A, STK); bei einem leeren Schacht der Name des Schachts.</summary>
    public required string Name { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public DevicePartState State { get; set; }
}

/// <summary>Verbrauchsmaterial eines Druckers (Toner, Trommel, Resttonerbehälter) aus der Drucker-MIB.</summary>
public class DeviceSupply
{
    public int Id { get; set; }
    public int NetworkDeviceId { get; set; }
    public required string Description { get; set; }
    public int Level { get; set; }
    public int Capacity { get; set; }

    /// <summary>Füllstand in Prozent; null, wenn das Gerät keine Menge meldet.</summary>
    public int? Percent => Capacity > 0 && Level >= 0 ? Math.Clamp(Level * 100 / Capacity, 0, 100) : null;
}

/// <summary>
/// Eine in Inventory angelegte Vorlage für die Port-Anordnung eines Switch-Modells (<see cref="SwitchLayout"/>), als JSON im Format
/// der Dateien in layouts/switches. Gilt vor den mitgelieferten; jedes Modell steht in höchstens einer eigenen.
/// </summary>
public class OwnSwitchLayout
{
    public int Id { get; set; }
    public required string Json { get; set; }
    public DateTime ChangedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>Wer sie zuletzt geändert hat.</summary>
    public string? ChangedBy { get; set; }
}
