using Inventory.Core.Model;

namespace Inventory.Core.Abstractions;

/// <summary>Antwort eines Geräts auf SNMP (v1, v2c oder v3); nur die Werte, die das Gerät tatsächlich geliefert hat.</summary>
public sealed class SnmpFacts
{
    /// <summary>Die Community, mit der das Gerät geantwortet hat; wird nicht gespeichert.</summary>
    public string? Community { get; set; }
    /// <summary>Der SNMPv3-Benutzer, mit dem das Gerät geantwortet hat.</summary>
    public string? User { get; set; }
    /// <summary>0 = v1, 1 = v2c, 3 = v3 (wie im SNMP-Paket); null = unbekannt.</summary>
    public int? Version { get; set; }
    public string? SysDescr { get; set; }
    public string? SysObjectId { get; set; }
    /// <summary>snmpEngineID als Hex: je SNMP-Agent eindeutig, auf allen Adressen eines Geräts gleich.</summary>
    public string? EngineId { get; set; }
    public string? SysName { get; set; }
    public string? SysContact { get; set; }
    public string? SysLocation { get; set; }
    public long? UptimeSeconds { get; set; }
    /// <summary>ipForwarding: true = das Gerät leitet IP-Pakete weiter (Router, Firewall, Layer-3-Switch).</summary>
    public bool? Forwarding { get; set; }
    /// <summary>Anzahl der Bridge-Ports (BRIDGE-MIB); mehr als null deutet auf einen Switch.</summary>
    public int? BridgePorts { get; set; }
    public int? InterfaceCount { get; set; }
    /// <summary>Modell, Seriennummer und Firmware aus einer MIB des Geräts selbst (Drucker, USV, Synology, APC).</summary>
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? Firmware { get; set; }
    public string? Manufacturer { get; set; }
    /// <summary>Der Gehäuse-Eintrag der ENTITY-MIB; null, wenn das Gerät sie nicht beantwortet.</summary>
    public EntityFacts? Entity { get; set; }
    /// <summary>Das Gerät beantwortet die Drucker-MIB.</summary>
    public bool IsPrinter { get; set; }
    public long? PageCount { get; set; }
    public List<SupplyFacts> Supplies { get; set; } = [];
    /// <summary>Das Gerät beantwortet die USV-MIB.</summary>
    public bool IsUps { get; set; }
    /// <summary>ARP-Tabelle des Geräts (IP → MAC), wenn es routet; liefert MAC-Adressen für Geräte hinter dem Router.</summary>
    public Dictionary<string, string> ArpTable { get; set; } = [];
    /// <summary>Eigene Adressen eines Routers als "ip/präfix" (ipAddrTable); verbinden in der Netzwerkkarte seine Subnetze.</summary>
    public List<string> InterfaceAddresses { get; set; } = [];
    /// <summary>Eigene Chassis-ID aus LLDP (meist die Grund-MAC des Geräts); daran erkennen es die Nachbarn.</summary>
    public string? LldpChassisId { get; set; }
    /// <summary>Die LLDP-Tabelle wurde gelesen; nur dann ersetzen <see cref="Neighbors"/> die gespeicherten (auch durch keine).</summary>
    public bool LldpRead { get; set; }
    /// <summary>Nachbarn, die das Gerät per LLDP an seinen Ports sieht.</summary>
    public List<LldpNeighborFacts> Neighbors { get; set; } = [];
    /// <summary>Die MAC-Tabelle wurde gelesen (nur bei Switches); nur dann ersetzt <see cref="MacTable"/> die gespeicherte.</summary>
    public bool MacTableRead { get; set; }
    /// <summary>Gelernte MAC-Adressen je Port (BRIDGE-MIB bzw. Q-BRIDGE-MIB).</summary>
    public List<MacTableEntry> MacTable { get; set; } = [];
    /// <summary>Die Portliste wurde gelesen (nur bei Switches); nur dann ersetzt <see cref="Ports"/> die gespeicherte.</summary>
    public bool PortsRead { get; set; }
    /// <summary>Ethernet-Ports und Port-Bündel des Switches (IF-MIB), auch die freien.</summary>
    public List<SwitchPortFacts> Ports { get; set; } = [];
    /// <summary>Die Stack-Tabellen wurden gelesen (nur bei Switches); nur dann ersetzt <see cref="Stack"/> den gespeicherten Stack.</summary>
    public bool StackRead { get; set; }
    /// <summary>Mitglieder und Stacking-Ports, wenn der Switch ein Stack mit mindestens zwei Mitgliedern ist; null = kein Stack.</summary>
    public StackFacts? Stack { get; set; }
    /// <summary>Die Hardware-Teile wurden gelesen (nur bei Switches); nur dann ersetzt <see cref="Parts"/> die gespeicherten.</summary>
    public bool PartsRead { get; set; }
    /// <summary>Netzteile, Lüfter und Module (ENTITY-MIB), auch leere Schächte.</summary>
    public List<DevicePartFacts> Parts { get; set; } = [];
}

/// <summary>Ein Netzteil, Lüfter oder Modul; <paramref name="Member"/> ist das Stack-Mitglied, null bei einem einzelnen Switch.</summary>
/// <summary>
/// Der Gehäuse-Eintrag (entPhysicalClass = chassis) der ENTITY-MIB, Wert für Wert. Was davon Modellname und was
/// Artikelnummer ist, entscheidet <see cref="DeviceModels"/>: bei HPE 1950 steht in entPhysicalModelName "JG963A",
/// beim 5900AF "HPE 5900AF-48XG-4QSFP+ Switch".
/// </summary>
public sealed record EntityFacts(string? Description, string? ModelName, string? SerialNumber, string? SoftwareRevision, string? Manufacturer);

public sealed record DevicePartFacts(int? Member, DevicePartKind Kind, string Name, string? Model, string? SerialNumber, DevicePartState State);

/// <summary>Ein Stack (HPE-Stacking oder Comware-IRF) mit seinen Mitgliedern und Stacking-Ports.</summary>
public sealed record StackFacts(StackKind Kind, List<StackMemberFacts> Members, List<StackPortFacts> Ports);

/// <summary>Ein Mitglied eines Stacks.</summary>
public sealed record StackMemberFacts(int Number, StackRole Role, string? Model, string? SerialNumber, string? Firmware, string? MacAddress, int? Priority);

/// <summary>Ein Stacking- bzw. IRF-Port eines Mitglieds.</summary>
/// <param name="NeighborMember">Mitglied am anderen Ende; null = nichts angeschlossen.</param>
/// <param name="NeighborPort">Port am anderen Ende, wenn der Switch ihn nennt (HPE); IRF nennt nur das Mitglied.</param>
/// <param name="Interfaces">Die zum IRF-Port gebundenen Ports, kommagetrennt; null bei HPE.</param>
public sealed record StackPortFacts(int Member, int Port, bool? Up, int? NeighborMember, int? NeighborPort, string? Interfaces);

/// <summary>Ein Port eines Switches.</summary>
/// <param name="Up">ifOperStatus: true = Link aktiv; null = nicht gemeldet.</param>
/// <param name="Alias">ifAlias, die am Switch eingetragene Beschreibung.</param>
/// <param name="Aggregate">Ein Bündel (LACP, Trunk) statt eines einzelnen Ports.</param>
/// <param name="Medium">Aktives Medium laut MAU-MIB.</param>
/// <param name="MauType">Ethernet-Typ laut MAU-MIB (1000BASE-T, 10GBASE-SR).</param>
/// <param name="Bundle">Name des Bündel-Ports, zu dem der Port gehört; siehe <see cref="DevicePort.Bundle"/>.</param>
/// <param name="BundleActive">Siehe <see cref="DevicePort.BundleActive"/>.</param>
/// <param name="BundleMode">Beim Bündel-Port: LACP oder statisch.</param>
public sealed record SwitchPortFacts(string Name, int IfIndex, bool? Up, int? SpeedMbps, string? Alias, bool Aggregate,
    PortMedium Medium = PortMedium.Unknown, string? MauType = null, string? Bundle = null, bool? BundleActive = null,
    PortBundleMode BundleMode = PortBundleMode.Unknown);

/// <summary>Ein LLDP-Nachbar an einem eigenen Port.</summary>
/// <param name="LocalPort">Name des eigenen Ports.</param>
/// <param name="ChassisId">Chassis-ID des Nachbarn, MAC-Adressen als AA:BB:…</param>
/// <param name="ManagementAddress">Verwaltungsadresse (IPv4), wenn der Nachbar eine nennt.</param>
public sealed record LldpNeighborFacts(string LocalPort, string? ChassisId, string? PortId, string? PortDescription, string? SystemName,
    string? SystemDescription, string? ManagementAddress, LldpCapabilities Capabilities);

/// <summary>Eine gelernte MAC-Adresse in der Tabelle eines Switches.</summary>
public sealed record MacTableEntry(string Port, string MacAddress, int? Vlan);

/// <param name="Level">Füllstand in Einheiten von <paramref name="Capacity"/>; negativ = unbekannt (-3 = vorhanden, Menge unbekannt).</param>
public sealed record SupplyFacts(string Description, int Level, int Capacity);

/// <summary>Was die Prüfung einer Adresse ohne Anmeldung ergeben hat.</summary>
public sealed class DeviceObservation
{
    public required string IpAddress { get; init; }
    public bool PingReply { get; set; }
    public SortedSet<int> OpenPorts { get; set; } = [];
    public string? ReverseName { get; set; }
    public string? MacAddress { get; set; }
    /// <summary>NetBIOS- oder DNS-Name, den ein Windows-Rechner über SMB selbst nennt.</summary>
    public string? WindowsName { get; set; }
    public string? SshBanner { get; set; }
    /// <summary>Erste Zeile eines FTP-, Telnet- oder SMTP-Grußes.</summary>
    public string? Banner { get; set; }
    public string? HttpServer { get; set; }
    public string? HttpTitle { get; set; }
    /// <summary>Realm einer HTTP-Anmeldung (Basic/Digest); nennt bei Geräten oft das Modell.</summary>
    public string? HttpRealm { get; set; }
    /// <summary>Subjekt und Aussteller des TLS-Zertifikats (Port 443 oder ein anderer HTTPS-Port).</summary>
    public string? TlsSubject { get; set; }
    public string? TlsIssuer { get; set; }
    /// <summary>SHA-256 des ersten gelesenen Zertifikats, Hex ohne Trenner: gleiche Fingerabdrücke deuten auf dasselbe Gerät.</summary>
    public string? TlsFingerprint { get; set; }
    /// <summary>DNS-Namen aus dem Subject Alternative Name des Zertifikats, kommagetrennt: Ein Wildcard-Name steht oft nur dort.</summary>
    public string? TlsNames { get; set; }
    public SnmpFacts? Snmp { get; set; }

    public bool Responded => PingReply || OpenPorts.Count > 0 || Snmp is not null;
}

/// <param name="Reached">Das Ziel hat geantwortet.</param>
public sealed record TraceResult(IReadOnlyList<string?> Hops, bool Reached);

/// <summary>Prüft eine einzelne Adresse ohne Anmeldung: Ping, Standardports, Banner, SNMP.</summary>
public interface IDeviceProbe
{
    /// <param name="snmp">SNMPv3-Benutzer und Communities in der Reihenfolge, in der sie versucht werden; keine = kein SNMP.</param>
    Task<DeviceObservation> ProbeAsync(System.Net.IPAddress address, SnmpCredentials snmp, CancellationToken ct = default);

    /// <summary>Traceroute per Ping mit steigender TTL: die antwortenden Router der Reihe nach (null = keine Antwort), ohne das Ziel.</summary>
    Task<TraceResult> TraceAsync(System.Net.IPAddress target, CancellationToken ct = default);

    /// <summary>MAC-Adressen aus der ARP-Tabelle des Servers (nur Geräte im selben Netzsegment); Schlüssel = IP.</summary>
    IReadOnlyDictionary<string, string> LocalNeighbors();

    /// <summary>Die eigenen IPv4-Adressen des Servers mit Präfixlänge: zeigen der Netzwerkkarte, in welchen Netzen er selbst steht.</summary>
    IReadOnlyList<(string Ip, int Prefix)> LocalAddresses() => [];
}
