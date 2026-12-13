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
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? Firmware { get; set; }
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
    public bool SnmpResponded { get; set; }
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
    public string? Notes { get; set; }

    public DateTime FirstSeenUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    public List<DeviceSupply> Supplies { get; set; } = [];

    public IEnumerable<int> Ports => (OpenPorts ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse);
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
}

/// <summary>
/// Eine MAC-Adresse, die ein Switch an einem Port gelernt hat. Je Scan des Switches neu geschrieben; zeigt, an welchem Port ein
/// Rechner oder Gerät hängt.
/// </summary>
public class DevicePortMac
{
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
