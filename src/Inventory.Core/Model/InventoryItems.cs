using Inventory.Contracts;

namespace Inventory.Core.Model;

public class ComputerSoftware
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Name { get; set; }
    public string? Version { get; set; }
    public string? Publisher { get; set; }
    public string? InstallDate { get; set; }
    public bool Is64Bit { get; set; }
    public bool PerUser { get; set; }
    public string? UninstallString { get; set; }
    /// <summary>Bei <see cref="PerUser"/>: SID des Benutzers, in dessen Profil das Programm eingetragen ist.</summary>
    public string? UserSid { get; set; }
    /// <summary>Aus einem früheren Scan übernommen: der Benutzer war beim letzten Scan nicht angemeldet, sein Profil daher nicht lesbar.</summary>
    public bool CarriedOver { get; set; }
    /// <summary>Mac: Herkunft laut Signatur (<see cref="Contracts.SoftwareOrigins"/>).</summary>
    public string? Origin { get; set; }
    /// <summary>Mac: Prozessorarchitektur (<see cref="Contracts.SoftwareArchitectures"/>).</summary>
    public string? Architecture { get; set; }
}

public class ComputerHotfix
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string HotfixId { get; set; }
    public string? Description { get; set; }
    public string? InstalledOn { get; set; }
}

public class ComputerDisk
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Drive { get; set; }
    public string? Label { get; set; }
    public string? FileSystem { get; set; }
    public long SizeBytes { get; set; }
    public long FreeBytes { get; set; }
}

public class ComputerNetworkAdapter
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Name { get; set; }
    public string? MacAddress { get; set; }
    /// <summary>Mehrere Werte durch Komma getrennt.</summary>
    public string? IpAddresses { get; set; }
    /// <summary>Je Adresse in <see cref="IpAddresses"/> die Subnetzmaske, in derselben Reihenfolge; null bei Scans älterer Runner.</summary>
    public string? SubnetMasks { get; set; }
    public string? Gateways { get; set; }
    public string? DnsServers { get; set; }
    public bool DhcpEnabled { get; set; }
}

public class ComputerWindowsService
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Name { get; set; }
    public string? DisplayName { get; set; }
    public string? State { get; set; }
    public string? StartMode { get; set; }
    public string? Account { get; set; }
    /// <summary>Automatisch, aber verzögert; null, wenn der Agent es nicht liefert.</summary>
    public bool? DelayedStart { get; set; }
    /// <summary>Startet auf ein Ereignis hin; null, wenn der Agent es nicht liefert.</summary>
    public bool? TriggerStart { get; set; }
    /// <summary>Exit-Code des letzten Laufs (UInt32 mit allen Bits, hohe Werte also negativ); 0 = sauber beendet.</summary>
    public int? ExitCode { get; set; }

    /// <summary>Ein Exit-Code zum Anzeigen: Win32-Codes dezimal, NTSTATUS-artige (höchstes Bit gesetzt) als Hex wie 0xC0000005.</summary>
    public static string ExitCodeText(int code) => code < 0 ? $"0x{unchecked((uint)code):X8}" : code.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public class ComputerLocalUser
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Name { get; set; }
    public string? FullName { get; set; }
    public string? Description { get; set; }
    public bool Disabled { get; set; }
    public string? Sid { get; set; }
    public int? PasswordAgeDays { get; set; }
    public DateTime? LastLogonUtc { get; set; }
}

/// <summary>Mitglied der lokalen Administratorengruppe.</summary>
public class ComputerLocalAdmin
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Name { get; set; }
    public bool IsGroup { get; set; }
    public string? Sid { get; set; }
}

/// <summary>Update, das laut letzter Suche des Rechners noch nicht installiert ist.</summary>
public class ComputerPendingUpdate
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Title { get; set; }
    /// <summary>KB-Nummern mit Präfix, durch Komma getrennt; null, wenn das Update keine nennt.</summary>
    public string? KbIds { get; set; }
    /// <summary>Englische Bezeichnung, z. B. "Security Updates"; null, wenn unbekannt.</summary>
    public string? Classification { get; set; }
    /// <summary>"Critical", "Important", "Moderate", "Low" oder null.</summary>
    public string? Severity { get; set; }
    public bool IsDownloaded { get; set; }
    public long SizeBytes { get; set; }

    /// <summary>Unter diesem Schlüssel wird dasselbe Update über Rechner hinweg zusammengefasst: die KB-Nummern, sonst der Titel.</summary>
    public string Key => string.IsNullOrEmpty(KbIds) ? Title : KbIds;
    public bool IsSecurity => PendingUpdates.IsSecurity(Classification, Severity, Title);
}

public class ComputerMemoryModule
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Slot { get; set; }
    public string? Manufacturer { get; set; }
    public string? PartNumber { get; set; }
    public string? SerialNumber { get; set; }
    public long CapacityBytes { get; set; }
    public int? SpeedMhz { get; set; }
    public string? Type { get; set; }
}

public class ComputerPhysicalDisk
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Model { get; set; }
    public string? SerialNumber { get; set; }
    /// <summary>"SSD", "HDD" oder null.</summary>
    public string? MediaType { get; set; }
    public string? BusType { get; set; }
    public long SizeBytes { get; set; }
    /// <summary>"Healthy", "Warning" oder "Unhealthy".</summary>
    public string? Health { get; set; }
}

/// <summary>BitLocker-Zustand eines Laufwerks.</summary>
public class ComputerVolumeEncryption
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Drive { get; set; }
    public bool? Protected { get; set; }
    public int? EncryptedPercent { get; set; }
    public string? Method { get; set; }
}

public class ComputerMonitor
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public string? Manufacturer { get; set; }
    public required string Model { get; set; }
    public string? SerialNumber { get; set; }
    public int? Year { get; set; }
}

/// <summary>App-Paket (MSIX/AppX, auch aus dem Store) auf dem Rechner.</summary>
public class ComputerApp
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    /// <summary>Name aus der Paketidentität, z. B. Microsoft.BingWeather.</summary>
    public required string Name { get; set; }
    public string? DisplayName { get; set; }
    public string? Version { get; set; }
    public string? Publisher { get; set; }
    public string? Architecture { get; set; }
    /// <summary>Für neue Benutzer vorgesehen (im Abbild bereitgestellt).</summary>
    public bool Provisioned { get; set; }
    /// <summary>Mac: Installer-Paket oder Homebrew (<see cref="Contracts.AppKinds"/>); null bei MSIX/AppX.</summary>
    public string? Kind { get; set; }
}

/// <summary>Eingeschaltetes optionales Windows-Feature (Win32_OptionalFeature).</summary>
public class ComputerOptionalFeature
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    /// <summary>Name wie bei DISM, z. B. Microsoft-Windows-Subsystem-Linux.</summary>
    public required string Name { get; set; }
    /// <summary>Anzeigename in der Sprache des Rechners.</summary>
    public string? Caption { get; set; }
}

/// <summary>WSL-Distribution eines Benutzers.</summary>
public class ComputerWslDistro
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Name { get; set; }
    public string? UserSid { get; set; }
    public string? UserName { get; set; }
    /// <summary>1 oder 2.</summary>
    public int? WslVersion { get; set; }
    /// <summary>Letzte Änderung der virtuellen Festplatte (WSL 2), ungefähr die letzte Nutzung.</summary>
    public DateTime? LastUsedUtc { get; set; }
    public long? SizeBytes { get; set; }
    /// <summary>Aus einem früheren Scan übernommen, weil der Benutzer nicht angemeldet war.</summary>
    public bool CarriedOver { get; set; }
}

/// <summary>Netzwerkdrucker, mit dem ein Benutzer verbunden ist.</summary>
public class ComputerPrinterConnection
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    /// <summary>\\server\freigabe.</summary>
    public required string Path { get; set; }
    public string? UserSid { get; set; }
    public string? UserName { get; set; }
    /// <summary>Standarddrucker des Benutzers.</summary>
    public bool Default { get; set; }
    public PrinterOrigin Origin { get; set; }
    /// <summary>Richtlinie, aus der die Verbindung kommt oder (<see cref="FormerGpo"/>) früher kam.</summary>
    public string? GpoName { get; set; }
    public bool FormerGpo { get; set; }
    /// <summary>Aus einem früheren Scan übernommen, weil der Benutzer nicht angemeldet war.</summary>
    public bool CarriedOver { get; set; }
}

/// <summary>Wirksamer Wert der Windows-Update-Richtlinie.</summary>
public class ComputerUpdatePolicySetting
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    /// <summary>Siehe <see cref="Contracts.UpdatePolicySources"/>.</summary>
    public required string Source { get; set; }
    /// <summary>Siehe <see cref="Contracts.UpdatePolicyKeys"/>.</summary>
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string? Value { get; set; }
    /// <summary>Die GPO, deren Wert gilt; null = nicht aus einer GPO.</summary>
    public string? Gpo { get; set; }
    /// <summary>Überstimmte GPOs, die den Wert auch setzen: je Zeile "GPO\tWert".</summary>
    public string? AlsoSetBy { get; set; }

    public IEnumerable<(string Gpo, string? Value)> Overrides => (AlsoSetBy ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line.Split('\t', 2) is [var gpo, var value] ? (gpo, (string?)value) : (line, null));
}

public class ComputerPrinter
{
    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Name { get; set; }
    public string? Driver { get; set; }
    public string? Port { get; set; }
    public bool Network { get; set; }
    public bool Shared { get; set; }
}

public enum ChangeKind
{
    Added,
    Removed,
    Changed,
}

/// <summary>Unterschied zwischen zwei aufeinanderfolgenden Scans eines Rechners.</summary>
public class InventoryChange
{
    public long Id { get; set; }
    public int ComputerId { get; set; }
    public DateTime TimeUtc { get; set; }
    /// <summary>Bereich, z. B. "Software" oder "Lokale Administratoren".</summary>
    public required string Category { get; set; }
    public ChangeKind Kind { get; set; }
    public required string Item { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}
