using System;
using System.Collections.Generic;
using System.Linq;

namespace Inventory.Contracts
{
    /// <summary>Ergebnis eines Inventar-Scans, wie es der Runner auf dem Zielrechner erfasst.</summary>
    public sealed class InventoryData
    {
        /// <summary><see cref="AgentPlatforms"/>; null = Windows (auch alle älteren Runner).</summary>
        public string? Platform { get; set; }
        public string? ComputerName { get; set; }
        public string? Domain { get; set; }
        public string? Manufacturer { get; set; }
        public string? Model { get; set; }
        public string? SerialNumber { get; set; }
        public string? BiosVersion { get; set; }
        public string? OsName { get; set; }
        /// <summary>Vollständige Version inklusive Update-Stand, z. B. 10.0.26100.4349.</summary>
        public string? OsVersion { get; set; }
        /// <summary>Funktionsupdate, z. B. 24H2.</summary>
        public string? OsRelease { get; set; }
        public string? OsArchitecture { get; set; }
        public DateTime? OsInstalledUtc { get; set; }
        public DateTime? LastBootUtc { get; set; }
        public string? CpuName { get; set; }
        public int CpuCores { get; set; }
        public int CpuLogicalProcessors { get; set; }
        public long MemoryBytes { get; set; }
        public string? LoggedOnUser { get; set; }
        /// <summary>
        /// Die IP-Adresse der Schnittstelle mit der Standardroute, wie sie der Rechner selbst sieht. Bisher nur vom Mac-Agenten;
        /// bei Windows kommt die Adresse aus der Erreichbarkeitsprüfung.
        /// </summary>
        public string? PrimaryIpAddress { get; set; }
        /// <summary>
        /// Benutzer mit einer interaktiven Sitzung (Konsole oder Remotedesktop) zum Zeitpunkt des Scans, als DOMÄNE\name.
        /// Dienste, geplante Aufgaben und Netzwerkanmeldungen zählen nicht. null bei Runnern, die das noch nicht erfassen.
        /// </summary>
        public List<string>? InteractiveUsers { get; set; }

        public List<SoftwareItem> Software { get; set; } = new List<SoftwareItem>();
        /// <summary>App-Pakete; null = der Runner hat sie nicht gelesen (ältere Version).</summary>
        public List<AppItem>? Apps { get; set; }
        public List<HotfixItem> Hotfixes { get; set; } = new List<HotfixItem>();
        public List<DiskItem> Disks { get; set; } = new List<DiskItem>();
        public List<NetworkAdapterItem> NetworkAdapters { get; set; } = new List<NetworkAdapterItem>();
        public List<ServiceItem> Services { get; set; } = new List<ServiceItem>();
        public List<LocalUserItem> LocalUsers { get; set; } = new List<LocalUserItem>();
        /// <summary>Mitglieder der lokalen Gruppe "Administratoren" (lokale Konten, Domänenkonten und -gruppen).</summary>
        public List<LocalAdminItem> LocalAdmins { get; set; } = new List<LocalAdminItem>();

        /// <summary>Firewall, Virenschutz und Windows Update; null bei Runnern, die das noch nicht erfassen.</summary>
        public SecurityStatus? Security { get; set; }

        /// <summary>Angaben für den Fernzugriff; null bei Runnern, die das noch nicht erfassen.</summary>
        public RemoteAccessInfo? RemoteAccess { get; set; }

        /// <summary>Hardware-Details und Plattformsicherheit; null bei Runnern, die das noch nicht erfassen.</summary>
        public HardwareInfo? Hardware { get; set; }

        /// <summary>Angaben für die Berechnung des Lizenzbedarfs; null bei Runnern, die das noch nicht erfassen.</summary>
        public LicensingInfo? Licensing { get; set; }

        /// <summary>Sicherheitseinstellungen eines Macs; null unter Windows.</summary>
        public MacOsInfo? MacOs { get; set; }

        /// <summary>
        /// Eingeschaltete optionale Windows-Features (Win32_OptionalFeature, wie DISM sie nennt); null = nicht gelesen
        /// (ältere Runner, Mac, oder die Abfrage ist gescheitert).
        /// </summary>
        public List<OptionalFeatureItem>? OptionalFeatures { get; set; }

        /// <summary>Windows-Subsystem für Linux; null = nicht gelesen (ältere Runner, Mac).</summary>
        public WslInfo? Wsl { get; set; }

        /// <summary>Netzwerkdrucker der Benutzer, deren Profil geladen war; null = nicht gelesen (ältere Runner, Mac).</summary>
        public List<PrinterConnectionItem>? PrinterConnections { get; set; }

        /// <summary>Wirksame Windows-Update-Richtlinie aus Gruppenrichtlinie und Intune; null = nicht gelesen (ältere Runner, Mac).</summary>
        public UpdatePolicyInfo? UpdatePolicy { get; set; }

        /// <summary>Bereiche, die nicht gelesen werden konnten; der Rest des Scans ist trotzdem gültig.</summary>
        public List<string> Warnings { get; set; } = new List<string>();
        /// <summary>
        /// Benutzerprofile des Rechners und ob ihre Registry beim Scan geladen war. Nur aus geladenen Profilen sind pro Benutzer
        /// installierte Programme sichtbar; null = der Runner meldet das noch nicht.
        /// </summary>
        public List<UserProfileState>? UserProfiles { get; set; }
    }

    public sealed class UserProfileState
    {
        public string Sid { get; set; } = "";
        public bool Loaded { get; set; }
        /// <summary>DOMÄNE\\name; lässt sich die SID nicht auflösen, der Name des Profilordners. null bei Runnern, die das noch nicht erfassen.</summary>
        public string? Name { get; set; }
        /// <summary>Letzte Nutzung des Profils laut Windows.</summary>
        public DateTime? LastUseUtc { get; set; }
    }

    /// <summary>App-Paket (MSIX/AppX, auch aus dem Store), das auf dem Rechner registriert ist; ohne Bestandteile von Windows und Laufzeitbibliotheken.</summary>
    public sealed class AppItem
    {
        /// <summary>Name aus der Paketidentität, z. B. Microsoft.BingWeather; ihn erwartet der Entfernen-Schritt.</summary>
        public string Name { get; set; } = "";
        /// <summary>Anzeigename aus dem Manifest, soweit er dort im Klartext steht.</summary>
        public string? DisplayName { get; set; }
        public string? Version { get; set; }
        public string? Publisher { get; set; }
        public string? Architecture { get; set; }
        /// <summary>Für neue Benutzer vorgesehen (im Abbild bereitgestellt).</summary>
        public bool Provisioned { get; set; }
        /// <summary>Mac: Installer-Paket oder Homebrew, siehe <see cref="AppKinds"/>; null bei MSIX/AppX unter Windows.</summary>
        public string? Kind { get; set; }
    }

    /// <summary>Arten von Paketen auf dem Mac, die keine Programme in /Applications sind.</summary>
    public static class AppKinds
    {
        /// <summary>Beleg eines Installer-Pakets (.pkg) laut pkgutil.</summary>
        public const string InstallerPackage = "pkg";
        public const string HomebrewFormula = "brew";
        public const string HomebrewCask = "cask";
    }

    public sealed class SoftwareItem
    {
        public string Name { get; set; } = "";
        public string? Version { get; set; }
        public string? Publisher { get; set; }
        /// <summary>Wie in der Registry abgelegt (meist yyyyMMdd).</summary>
        public string? InstallDate { get; set; }
        public bool Is64Bit { get; set; }
        /// <summary>true = nur für einen Benutzer installiert (HKCU).</summary>
        public bool PerUser { get; set; }
        public string? UninstallString { get; set; }
        /// <summary>Bei <see cref="PerUser"/>: SID des Benutzers, in dessen Profil das Programm eingetragen ist.</summary>
        public string? UserSid { get; set; }
        /// <summary>Setzt der Server: aus dem vorigen Scan übernommen, weil der Benutzer diesmal nicht angemeldet war.</summary>
        public bool CarriedOver { get; set; }
        /// <summary>Mac: woher das Programm stammt, siehe <see cref="SoftwareOrigins"/>; null unter Windows.</summary>
        public string? Origin { get; set; }
        /// <summary>Mac: für welche Prozessoren es gebaut ist, siehe <see cref="SoftwareArchitectures"/>; null unter Windows.</summary>
        public string? Architecture { get; set; }
    }

    /// <summary>Herkunft eines Mac-Programms laut Signatur.</summary>
    public static class SoftwareOrigins
    {
        public const string Apple = "Apple";
        public const string AppStore = "AppStore";
        public const string IdentifiedDeveloper = "IdentifiedDeveloper";
        /// <summary>Weder von Apple noch von einem verifizierten Entwickler signiert.</summary>
        public const string Unknown = "Unknown";
    }

    /// <summary>Prozessoren, für die ein Mac-Programm gebaut ist.</summary>
    public static class SoftwareArchitectures
    {
        /// <summary>Apple Silicon und Intel.</summary>
        public const string Universal = "Universal";
        public const string AppleSilicon = "AppleSilicon";
        /// <summary>Nur Intel: auf Apple Silicon nur mit Rosetta.</summary>
        public const string Intel = "Intel";
        /// <summary>iPhone-/iPad-App auf Apple Silicon.</summary>
        public const string IOS = "iOS";
    }

    public sealed class HotfixItem
    {
        public string Id { get; set; } = "";
        public string? Description { get; set; }
        public string? InstalledOn { get; set; }
    }

    public sealed class DiskItem
    {
        public string Drive { get; set; } = "";
        public string? Label { get; set; }
        public string? FileSystem { get; set; }
        public long SizeBytes { get; set; }
        public long FreeBytes { get; set; }
    }

    public sealed class NetworkAdapterItem
    {
        public string Name { get; set; } = "";
        public string? MacAddress { get; set; }
        public List<string> IpAddresses { get; set; } = new List<string>();
        /// <summary>Je Adresse in <see cref="IpAddresses"/> die Subnetzmaske (IPv4) bzw. Präfixlänge (IPv6); leer bei älteren Runnern.</summary>
        public List<string> SubnetMasks { get; set; } = new List<string>();
        public List<string> Gateways { get; set; } = new List<string>();
        public List<string> DnsServers { get; set; } = new List<string>();
        public bool DhcpEnabled { get; set; }
    }

    public sealed class ServiceItem
    {
        public string Name { get; set; } = "";
        public string? DisplayName { get; set; }
        public string? State { get; set; }
        public string? StartMode { get; set; }
        public string? Account { get; set; }
        /// <summary>Automatisch, aber verzögert gestartet; null bei älteren Agenten.</summary>
        public bool? DelayedStart { get; set; }
        /// <summary>Startet auf ein Ereignis hin (TriggerInfo); läuft daher oft nicht. Null bei älteren Agenten.</summary>
        public bool? TriggerStart { get; set; }
        /// <summary>Exit-Code des letzten Laufs (UInt32 mit allen Bits, hohe Werte also negativ); 0 = sauber beendet. Null bei älteren Agenten.</summary>
        public int? ExitCode { get; set; }
    }

    public sealed class LocalUserItem
    {
        public string Name { get; set; } = "";
        public string? FullName { get; set; }
        public string? Description { get; set; }
        public bool Disabled { get; set; }
        public string? Sid { get; set; }
        /// <summary>Alter des Kennworts in Tagen; null, wenn nicht ermittelt.</summary>
        public int? PasswordAgeDays { get; set; }
        /// <summary>Letzte Anmeldung an diesem Rechner; null = nie oder nicht ermittelt.</summary>
        public DateTime? LastLogonUtc { get; set; }
    }

    public sealed class LocalAdminItem
    {
        /// <summary>DOMÄNE\name bzw. RECHNER\name; bei nicht auflösbaren Konten die SID.</summary>
        public string Name { get; set; } = "";
        /// <summary>true = Gruppe, false = Benutzer.</summary>
        public bool IsGroup { get; set; }
        public string? Sid { get; set; }
    }

    /// <summary>Werte sind null, wenn sie sich auf dem Rechner nicht ermitteln ließen.</summary>
    /// <param name="Enabled">Das Produkt ist laut Sicherheitscenter eingeschaltet (Echtzeitschutz aktiv).</param>
    /// <param name="UpToDate">Die Definitionen sind laut Sicherheitscenter aktuell.</param>
    public sealed class AntivirusProductItem
    {
        public string Name { get; set; } = "";
        public bool Enabled { get; set; }
        public bool UpToDate { get; set; }
    }

    public sealed class SecurityStatus
    {
        // Windows-Firewall je Netzwerkprofil (Gruppenrichtlinie berücksichtigt)
        public bool? FirewallDomain { get; set; }
        public bool? FirewallPrivate { get; set; }
        public bool? FirewallPublic { get; set; }

        // Microsoft Defender
        public bool? DefenderEnabled { get; set; }
        public bool? DefenderRealTime { get; set; }
        public bool? DefenderTamperProtected { get; set; }
        public string? DefenderSignatureVersion { get; set; }
        public DateTime? DefenderSignatureUpdatedUtc { get; set; }
        /// <summary>Betriebsart laut Defender: "Normal", "Passive Mode" (anderer Virenschutz aktiv), "EDR Block Mode", "SxS Passive Mode".</summary>
        public string? DefenderMode { get; set; }
        public DateTime? DefenderLastQuickScanUtc { get; set; }
        /// <summary>Beim Windows-Sicherheitscenter registrierte Virenschutzprogramme (nur Client-Betriebssysteme), Namen aller Produkte.</summary>
        public List<string> AntivirusProducts { get; set; } = new List<string>();
        /// <summary>Dieselben Produkte mit dem Zustand aus dem Sicherheitscenter.</summary>
        public List<AntivirusProductItem> AntivirusProductDetails { get; set; } = new List<AntivirusProductItem>();

        // Windows Update
        public DateTime? UpdateLastSearchUtc { get; set; }
        public DateTime? UpdateLastInstallUtc { get; set; }
        public bool? UpdateRebootRequired { get; set; }
        /// <summary>Ausstehende Updates laut letzter Suche des Rechners (es wird keine neue Online-Suche ausgelöst).</summary>
        public List<string>? UpdatePending { get; set; }
        /// <summary>Dieselben Updates mit KB-Nummern, Klassifizierung und Schweregrad; null bei Runnern, die das noch nicht erfassen.</summary>
        public List<UpdateItem>? UpdatePendingDetails { get; set; }
        /// <summary>WSUS-Server aus der Richtlinie; leer = Microsoft Update.</summary>
        public string? UpdateServer { get; set; }

        /// <summary>Sicherheitsrelevante Einstellungen des Betriebssystems; null bei Runnern, die das noch nicht erfassen.</summary>
        public SecurityPosture? Posture { get; set; }
    }

    public sealed class UpdateItem
    {
        public string Title { get; set; } = "";
        /// <summary>KB-Nummern mit Präfix, z. B. "KB5066835".</summary>
        public List<string> KbIds { get; set; } = new List<string>();
        /// <summary>Englische Bezeichnung der Klassifizierung, z. B. "Security Updates"; null, wenn unbekannt.</summary>
        public string? Classification { get; set; }
        /// <summary>Schweregrad laut MSRC: "Critical", "Important", "Moderate", "Low"; null, wenn keiner angegeben ist.</summary>
        public string? Severity { get; set; }
        public bool IsDownloaded { get; set; }
        public long SizeBytes { get; set; }
    }

    /// <summary>Jeder Wert ist null, wenn er sich bei diesem Scan nicht ermitteln ließ; der Server behält dann den vorigen.</summary>
    public sealed class SecurityPosture
    {
        /// <summary>Remotedesktop-Verbindungen sind erlaubt (Richtlinie berücksichtigt).</summary>
        public bool? RdpEnabled { get; set; }
        /// <summary>Remotedesktop verlangt die Anmeldung auf Netzwerkebene (NLA).</summary>
        public bool? RdpNla { get; set; }
        public bool? UacEnabled { get; set; }
        /// <summary>Stufe wie im Schieberegler der Systemsteuerung: 0 = nie benachrichtigen … 3 = immer benachrichtigen.</summary>
        public int? UacLevel { get; set; }
        /// <summary>SMB 1 ist als Server oder Client nutzbar.</summary>
        public bool? Smb1Enabled { get; set; }
        public bool? CredentialGuard { get; set; }
        /// <summary>Speicherintegrität (HVCI) läuft.</summary>
        public bool? MemoryIntegrity { get; set; }
        /// <summary>LSA läuft als geschützter Prozess (RunAsPPL).</summary>
        public bool? LsaProtection { get; set; }
        /// <summary>Das vordefinierte Administratorkonto (RID 500) ist aktiv.</summary>
        public bool? BuiltinAdminEnabled { get; set; }
        public int? BuiltinAdminPasswordAgeDays { get; set; }
        public bool? WindowsActivated { get; set; }
    }

    public sealed class RemoteAccessInfo
    {
        /// <summary>Sitzungsnummer des angemeldeten Benutzers (für die RDP-Spiegelung); null, wenn niemand angemeldet ist.</summary>
        public int? SessionId { get; set; }
        public string? TeamViewerId { get; set; }
        public string? AnyDeskId { get; set; }
    }

    /// <summary>Werte sind null bzw. Listen leer, wenn sie sich auf dem Rechner nicht ermitteln ließen.</summary>
    public sealed class HardwareInfo
    {
        /// <summary>
        /// Bereiche (Konstanten aus <see cref="HardwareAreas"/>), die sich bei diesem Scan nicht lesen ließen. Ihre Werte sind
        /// leer, aber nicht "nicht vorhanden": der Server behält dafür den vorigen Stand.
        /// </summary>
        public List<string> Failed { get; set; } = new List<string>();

        /// <summary>Gehäusetyp laut SMBIOS (Win32_SystemEnclosure.ChassisTypes, erster Eintrag), z. B. 3 = Desktop, 10 = Notebook.</summary>
        public int? ChassisType { get; set; }
        /// <summary>"UEFI" oder "BIOS".</summary>
        public string? FirmwareType { get; set; }
        public bool? SecureBoot { get; set; }
        public DateTime? BiosDateUtc { get; set; }

        public bool? TpmPresent { get; set; }
        /// <summary>Spezifikationsversion, z. B. "2.0".</summary>
        public string? TpmVersion { get; set; }
        /// <summary>Eingeschaltet, aktiviert und in Besitz genommen.</summary>
        public bool? TpmReady { get; set; }

        public List<GpuItem> Gpus { get; set; } = new List<GpuItem>();
        /// <summary>Anzahl der Speichersteckplätze der Hauptplatine.</summary>
        public int? MemorySlots { get; set; }
        public List<MemoryModuleItem> MemoryModules { get; set; } = new List<MemoryModuleItem>();
        public List<PhysicalDiskItem> PhysicalDisks { get; set; } = new List<PhysicalDiskItem>();
        public List<VolumeEncryptionItem> Volumes { get; set; } = new List<VolumeEncryptionItem>();
        public List<MonitorItem> Monitors { get; set; } = new List<MonitorItem>();
        public List<PrinterItem> Printers { get; set; } = new List<PrinterItem>();

        /// <summary>false = kein Akku verbaut.</summary>
        public bool? BatteryPresent { get; set; }
        /// <summary>Volle Ladung im Verhältnis zur Kapazität im Neuzustand, in Prozent.</summary>
        public int? BatteryHealthPercent { get; set; }
        public int? BatteryCycleCount { get; set; }
    }

    public static class HardwareAreas
    {
        public const string Firmware = "Firmware";
        public const string Tpm = "Tpm";
        public const string Graphics = "Graphics";
        public const string Memory = "Memory";
        public const string Disks = "Disks";
        public const string Volumes = "Volumes";
        public const string Battery = "Battery";
        public const string Monitors = "Monitors";
        public const string Printers = "Printers";
    }

    public sealed class GpuItem
    {
        public string Name { get; set; } = "";
        public string? DriverVersion { get; set; }
    }

    public sealed class MemoryModuleItem
    {
        /// <summary>Bezeichnung des Steckplatzes, z. B. "DIMM 1".</summary>
        public string Slot { get; set; } = "";
        public string? Manufacturer { get; set; }
        public string? PartNumber { get; set; }
        public string? SerialNumber { get; set; }
        public long CapacityBytes { get; set; }
        public int? SpeedMhz { get; set; }
        /// <summary>Z. B. "DDR4".</summary>
        public string? Type { get; set; }
    }

    public sealed class PhysicalDiskItem
    {
        public string Model { get; set; } = "";
        public string? SerialNumber { get; set; }
        /// <summary>"SSD", "HDD" oder null, wenn Windows es nicht weiß.</summary>
        public string? MediaType { get; set; }
        /// <summary>Anschluss, z. B. "NVMe", "SATA", "USB".</summary>
        public string? BusType { get; set; }
        public long SizeBytes { get; set; }
        /// <summary>"Healthy", "Warning" oder "Unhealthy".</summary>
        public string? Health { get; set; }
    }

    public sealed class VolumeEncryptionItem
    {
        public string Drive { get; set; } = "";
        /// <summary>BitLocker-Schutz ist eingeschaltet; null = Zustand unbekannt (z. B. gesperrtes Laufwerk).</summary>
        public bool? Protected { get; set; }
        /// <summary>Anteil der verschlüsselten Daten in Prozent.</summary>
        public int? EncryptedPercent { get; set; }
        /// <summary>Z. B. "XTS-AES 256".</summary>
        public string? Method { get; set; }
    }

    public sealed class MonitorItem
    {
        public string? Manufacturer { get; set; }
        public string Model { get; set; } = "";
        public string? SerialNumber { get; set; }
        public int? Year { get; set; }
    }

    public sealed class PrinterItem
    {
        public string Name { get; set; } = "";
        public string? Driver { get; set; }
        public string? Port { get; set; }
        public bool Network { get; set; }
        public bool Shared { get; set; }
    }

    /// <summary>
    /// Was die Lizenzberechnung über den Rechner wissen muss: Sockel und Kerne, ob er virtuell ist und wo er läuft, Edition und
    /// Lizenzkanal, Serverrollen, SQL-Server-Instanzen und, auf einem Hyper-V-Host, seine virtuellen Maschinen.
    /// Jeder Wert ist null, wenn er sich nicht lesen ließ.
    /// </summary>
    public sealed class LicensingInfo
    {
        /// <summary>Anzahl der Prozessorsockel (Instanzen von Win32_Processor).</summary>
        public int? CpuSockets { get; set; }
        /// <summary>Physische Kerne des größten Prozessors; Hyperthreading zählt nicht.</summary>
        public int? CpuCoresPerSocket { get; set; }
        /// <summary>UUID aus dem SMBIOS (Win32_ComputerSystemProduct); bei einer VM dieselbe, die der Hypervisor für sie führt.</summary>
        public string? BiosUuid { get; set; }
        /// <summary>Win32_ComputerSystem.HypervisorPresent: auf einer VM und auf einem Host mit aktivem Hypervisor true.</summary>
        public bool? HypervisorPresent { get; set; }
        /// <summary>true, wenn der Rechner sich als Hyper-V-Gast zu erkennen gibt (Gastdienste mit Host-Angaben).</summary>
        public bool? HyperVGuest { get; set; }
        /// <summary>Der Hyper-V-Host laut Gastdiensten (PhysicalHostNameFullyQualified, sonst PhysicalHostName).</summary>
        public string? ReportedHostName { get; set; }
        /// <summary>Win32_OperatingSystem.OperatingSystemSKU, z. B. 7 = Server Standard, 8 = Server Datacenter.</summary>
        public int? OsSku { get; set; }
        /// <summary>Win32_OperatingSystem.ProductType: 1 = Arbeitsplatz, 2 = Domänencontroller, 3 = Server.</summary>
        public int? OsProductType { get; set; }
        /// <summary>EditionID aus der Registry, z. B. ServerDatacenter, Professional, EnterpriseS.</summary>
        public string? OsEdition { get; set; }
        /// <summary>
        /// Lizenzkanal der aktiven Windows-Lizenz, z. B. OEM:DM, OEM:SLP, Retail, Volume:MAK, Volume:GVLK;
        /// auf älteren Systemen aus der Beschreibung abgeleitet (OEM, Retail, Volume:MAK, Volume:KMS).
        /// </summary>
        public string? LicenseChannel { get; set; }
        /// <summary>Installierte Serverrollen und -features (Win32_ServerFeature); null auf Arbeitsplatzsystemen.</summary>
        public List<ServerFeatureItem>? ServerFeatures { get; set; }
        /// <summary>SQL-Server-Instanzen laut Registry.</summary>
        public List<SqlInstanceItem>? SqlInstances { get; set; }
        /// <summary>Name des Failover-Clusters, dem der Rechner angehört; leer = keinem, null = nicht lesbar.</summary>
        public string? ClusterName { get; set; }
        /// <summary>false, wenn der Rechner sicher kein Hyper-V-Host ist (kein Namensraum root\virtualization\v2); null = unbekannt.</summary>
        public bool? HyperVHost { get; set; }
        /// <summary>Virtuelle Maschinen eines Hyper-V-Hosts; null, wenn er keiner ist oder die Liste nicht lesbar war.</summary>
        public List<HostedVmItem>? VirtualMachines { get; set; }
    }

    public sealed class ServerFeatureItem
    {
        /// <summary>ID laut Win32_ServerFeature, z. B. 20 = Hyper-V, 130 = Remote Desktop Session Host.</summary>
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class SqlInstanceItem
    {
        /// <summary>Name der Instanz, z. B. MSSQLSERVER oder SQLEXPRESS.</summary>
        public string Name { get; set; } = "";
        /// <summary>Interner Schlüssel, z. B. MSSQL16.MSSQLSERVER.</summary>
        public string? InstanceId { get; set; }
        /// <summary>Edition laut Setup, z. B. "Enterprise Edition: Core-based Licensing (64-bit)".</summary>
        public string? Edition { get; set; }
        public string? Version { get; set; }
        public string? PatchLevel { get; set; }
        /// <summary>Die Instanz ist eine Failover-Cluster-Instanz.</summary>
        public bool Clustered { get; set; }
    }

    public sealed class HostedVmItem
    {
        public string Name { get; set; } = "";
        /// <summary>BIOS-GUID der VM, wie sie der Gast als SMBIOS-UUID meldet.</summary>
        public string? BiosUuid { get; set; }
        public int? VirtualCpus { get; set; }
        public bool Running { get; set; }
        /// <summary>Rechnername laut Integrationsdiensten des Gasts, meist voll qualifiziert; null = aus oder nicht gemeldet.</summary>
        public string? GuestHostName { get; set; }
        /// <summary>Betriebssystem laut Integrationsdiensten, z. B. "Windows Server 2022 Datacenter" oder "Ubuntu 24.04".</summary>
        public string? GuestOs { get; set; }
        /// <summary>IPv4-Adressen laut Integrationsdiensten, mit Präfix ("10.0.1.5/24"), wenn bekannt; null = keine gemeldet.</summary>
        public List<string>? GuestAddresses { get; set; }
    }

    public sealed class OptionalFeatureItem
    {
        /// <summary>Name wie bei DISM, z. B. Microsoft-Windows-Subsystem-Linux.</summary>
        public string Name { get; set; } = "";
        /// <summary>Anzeigename in der Sprache des Rechners, z. B. "Windows-Subsystem für Linux".</summary>
        public string? Caption { get; set; }
    }

    public sealed class WslInfo
    {
        /// <summary>WSL ist eingerichtet: als Paket (Store/MSI), als Windows-Feature oder mit registrierten Distributionen.</summary>
        public bool Installed { get; set; }
        /// <summary>Version des WSL-Pakets, z. B. 2.3.26.0; null = nur das in Windows enthaltene WSL (oder keins).</summary>
        public string? Version { get; set; }
        /// <summary>
        /// Distributionen der Benutzer, deren Registry beim Scan geladen war (wie bei der Software pro Benutzer, siehe
        /// <see cref="InventoryData.UserProfiles"/>).
        /// </summary>
        public List<WslDistroItem> Distros { get; set; } = new List<WslDistroItem>();
    }

    public sealed class WslDistroItem
    {
        public string Name { get; set; } = "";
        /// <summary>Der Benutzer, der sie eingerichtet hat; jeder Benutzer hat seine eigenen Distributionen.</summary>
        public string? UserSid { get; set; }
        public string? UserName { get; set; }
        /// <summary>1 oder 2 (WSL 1 übersetzt Systemaufrufe, WSL 2 läuft in einer leichten VM).</summary>
        public int? WslVersion { get; set; }
        /// <summary>
        /// Letzte Änderung der virtuellen Festplatte (nur WSL 2): Solange die Distribution läuft, schreibt sie darauf, das
        /// Datum zeigt also ungefähr die letzte Nutzung.
        /// </summary>
        public DateTime? LastUsedUtc { get; set; }
        /// <summary>Größe der virtuellen Festplatte (nur WSL 2).</summary>
        public long? SizeBytes { get; set; }
        /// <summary>Aus einem früheren Scan übernommen: Die Registry des Benutzers war diesmal nicht geladen.</summary>
        public bool CarriedOver { get; set; }
    }

    /// <summary>Gemeinsame Regeln zu WSL für Runner und Server.</summary>
    public static class WslNames
    {
        /// <summary>Das in Windows enthaltene WSL (für WSL 1 nötig, früher auch für WSL 2).</summary>
        public const string Feature = "Microsoft-Windows-Subsystem-Linux";
        /// <summary>Dienst des in Windows enthaltenen WSL; es gibt ihn, sobald das Feature eingeschaltet ist.</summary>
        public const string LegacyService = "LxssManager";
        /// <summary>Dienst des WSL-Pakets (MSI, seit WSL 2.0).</summary>
        public const string PackageService = "WSLService";
        /// <summary>App-Paket des WSL aus dem Store (vor der Umstellung auf MSI).</summary>
        public const string StorePackage = "MicrosoftCorporationII.WindowsSubsystemForLinux";

        /// <summary>
        /// Pfad der virtuellen Festplatte einer WSL-2-Distribution: BasePath aus der Registry (oft mit \\?\ davor) plus
        /// VhdFileName, ohne diesen Wert ext4.vhdx. Nur auf einem Laufwerk (X:\…): Den Pfad bestimmt der Benutzer, und ein
        /// Netzwerkpfad brächte den Runner (Lokales System) dazu, sich mit dem Computerkonto bei einem fremden Server anzumelden.
        /// </summary>
        public static string? DiskPath(string? basePath, string? vhdFileName)
        {
            if (string.IsNullOrWhiteSpace(basePath))
                return null;
            var folder = basePath!.Trim();
            if (folder.StartsWith(@"\\?\", StringComparison.Ordinal))
                folder = folder.Substring(4);
            if (folder.Length < 3 || !char.IsLetter(folder[0]) || folder[1] != ':' || folder[2] != '\\')
                return null;
            var file = string.IsNullOrWhiteSpace(vhdFileName) ? "ext4.vhdx" : vhdFileName!.Trim();
            // Nur ein Dateiname: Ein Pfad (auch . oder ..) führte sonst aus dem Ordner der Distribution hinaus.
            if (file == "." || file == ".." || file.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
                return null;
            return folder.TrimEnd('\\') + "\\" + file;
        }
    }

    public sealed class UpdatePolicyInfo
    {
        /// <summary>Die wirksamen Werte; leer = keine Update-Richtlinie (Windows-Standard).</summary>
        public List<UpdatePolicySetting> Settings { get; set; } = new List<UpdatePolicySetting>();
        /// <summary>Ende der letzten Anwendung der Gruppenrichtlinie für den Computer; null = unbekannt.</summary>
        public DateTime? GroupPolicyAppliedUtc { get; set; }
        /// <summary>
        /// Die Domänengruppen, mit denen der Computer die Gruppenrichtlinie zuletzt angewendet hat, verschachtelte eingeschlossen
        /// (aus RSoP); null = nicht lesbar.
        /// </summary>
        public List<string>? Groups { get; set; }
        /// <summary>Die RSoP-Daten waren lesbar, die Herkunft der Werte ist also bekannt.</summary>
        public bool RsopRead { get; set; }
    }

    public sealed class UpdatePolicySetting
    {
        /// <summary>Siehe <see cref="UpdatePolicySources"/>.</summary>
        public string Source { get; set; } = UpdatePolicySources.Registry;
        /// <summary>Siehe <see cref="UpdatePolicyKeys"/>.</summary>
        public string Key { get; set; } = UpdatePolicyKeys.WindowsUpdate;
        public string Name { get; set; } = "";
        public string? Value { get; set; }
        /// <summary>Die GPO, deren Wert gilt; null = nicht aus einer GPO.</summary>
        public string? Gpo { get; set; }
        /// <summary>GPOs mit niedrigerem Rang, die denselben Wert auch setzen und überstimmt werden.</summary>
        public List<UpdatePolicyOverride> AlsoSetBy { get; set; } = new List<UpdatePolicyOverride>();
    }

    public sealed class UpdatePolicyOverride
    {
        public string Gpo { get; set; } = "";
        public string? Value { get; set; }
    }

    /// <summary>Woher ein Wert der Update-Richtlinie stammt.</summary>
    public static class UpdatePolicySources
    {
        /// <summary>Aus einer administrativen Vorlage einer GPO (laut RSoP).</summary>
        public const string Gpo = "gpo";
        /// <summary>Aus Intune bzw. einer anderen MDM-Verwaltung (PolicyManager).</summary>
        public const string Mdm = "mdm";
        /// <summary>Steht im Richtlinienschlüssel, ohne passende GPO: Einstellung (Preference), Skript, von Hand oder RSoP nicht lesbar.</summary>
        public const string Registry = "registry";
    }

    /// <summary>Die gelesenen Schlüssel der Update-Richtlinie.</summary>
    public static class UpdatePolicyKeys
    {
        /// <summary>HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate</summary>
        public const string WindowsUpdate = "WindowsUpdate";
        /// <summary>HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU</summary>
        public const string AutoUpdate = "AU";
        /// <summary>HKLM\SOFTWARE\Microsoft\PolicyManager\current\device\Update (Intune).</summary>
        public const string Mdm = "Update";

        public const string PolicyPath = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        public const string MdmPath = @"SOFTWARE\Microsoft\PolicyManager\current\device\Update";

        /// <summary>Der Schlüssel zu einem Registry-Pfad, wie RSoP ihn nennt (Software\Policies\…\WindowsUpdate\AU); null = anderer Pfad.</summary>
        public static string? FromPolicyPath(string? path)
        {
            var key = path?.Trim().TrimEnd('\\');
            if (string.Equals(key, PolicyPath, StringComparison.OrdinalIgnoreCase))
                return WindowsUpdate;
            if (string.Equals(key, PolicyPath + "\\" + AutoUpdate, StringComparison.OrdinalIgnoreCase))
                return AutoUpdate;
            return null;
        }
    }

    /// <summary>Werte aus RSOP_RegistryPolicySetting: die Rohdaten (uint8[]) mit dem Registry-Typ.</summary>
    public static class RsopValues
    {
        /// <summary>Höchstlänge eines Werts in der Anzeige.</summary>
        public const int MaxLength = 512;

        /// <summary>In derselben Schreibweise wie ein aus der Registry gelesener Wert, siehe <see cref="Format(object?)"/>.</summary>
        public static string? Decode(byte[]? data, uint type)
        {
            if (data == null)
                return null;
            switch (type)
            {
                case 1: // REG_SZ
                case 2: // REG_EXPAND_SZ
                    return Limit(Utf16(data).TrimEnd('\0'));
                case 4 when data.Length >= 4: // REG_DWORD
                    return BitConverter.ToUInt32(data, 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                case 11 when data.Length >= 8: // REG_QWORD
                    return BitConverter.ToUInt64(data, 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                case 7: // REG_MULTI_SZ
                    return Format(Utf16(data).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries));
                default:
                    return Format(data);
            }
        }

        /// <summary>Ein Registry-Wert als Text: Zahlen dezimal, Listen mit "; ", Binärdaten als Hex.</summary>
        public static string? Format(object? value)
        {
            switch (value)
            {
                case null:
                    return null;
                case string text:
                    return Limit(text);
                case string[] list:
                    return Limit(string.Join("; ", list));
                case byte[] bytes:
                    return Limit(BitConverter.ToString(bytes).Replace("-", ""));
                case int number:
                    // DWORDs liest .NET als int; ein Wert über 2^31 wäre sonst negativ.
                    return unchecked((uint)number).ToString(System.Globalization.CultureInfo.InvariantCulture);
                case long number:
                    return unchecked((ulong)number).ToString(System.Globalization.CultureInfo.InvariantCulture);
                default:
                    return Limit(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        private static string Utf16(byte[] data) => System.Text.Encoding.Unicode.GetString(data, 0, data.Length - data.Length % 2);

        private static string? Limit(string? text) => text == null || text.Length <= MaxLength ? text : text.Substring(0, MaxLength);
    }

    /// <summary>Ein Eintrag aus RSOP_RegistryPolicySetting: welche GPO einen Wert der Update-Richtlinie setzt oder löscht.</summary>
    public sealed class RsopEntry
    {
        /// <summary>Siehe <see cref="UpdatePolicyKeys"/>; null = anderer Schlüssel.</summary>
        public string? Key { get; set; }
        public string? Name { get; set; }
        public string? Value { get; set; }
        /// <summary>Die GPO löscht den Wert ("**del.Name"), statt ihn zu setzen.</summary>
        public bool Deleted { get; set; }
        public string? GpoId { get; set; }
        /// <summary>1 gewinnt.</summary>
        public int Precedence { get; set; }
    }

    /// <summary>Ordnet den Werten der Update-Richtlinie ihre GPO aus RSoP zu.</summary>
    public static class RsopOrigins
    {
        /// <summary>
        /// Rang 1 gewinnt, die übrigen GPOs gelten als überstimmt, jede einmal mit ihrem stärksten Eintrag. Löschungen zählen
        /// nicht: Der Editor schreibt sie auch neben den Wert selbst in dieselbe GPO, die sonst als Konflikt mit sich selbst
        /// erschiene. Aus demselben Grund ist die gewinnende GPO nie zugleich überstimmt. Verglichen wird die ID, denn zwei
        /// GPOs können gleich heißen. Ein Wert ohne Eintrag behält seine Quelle.
        /// </summary>
        public static void Assign(IEnumerable<UpdatePolicySetting> settings, IEnumerable<RsopEntry> entries, IReadOnlyDictionary<string, string> gpoNames)
        {
            var set = entries.Where(e => e.Key != null && e.Name != null && e.GpoId != null && !e.Deleted
                    && !e.Name.StartsWith("**", StringComparison.Ordinal))
                .ToList();
            string GpoName(string id) => gpoNames.TryGetValue(id, out var name) ? name : id;
            foreach (var setting in settings.Where(s => s.Source == UpdatePolicySources.Registry))
            {
                var matches = set.Where(e => e.Key == setting.Key && string.Equals(e.Name, setting.Name, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.Precedence).ToList();
                if (matches.Count == 0)
                    continue;
                var winner = matches[0].GpoId!;
                setting.Source = UpdatePolicySources.Gpo;
                setting.Gpo = GpoName(winner);
                setting.AlsoSetBy = matches.Skip(1)
                    .Where(e => !string.Equals(e.GpoId, winner, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(e => e.GpoId!, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new UpdatePolicyOverride { Gpo = GpoName(g.Key), Value = g.First().Value })
                    .ToList();
            }
        }
    }

    /// <summary>Sicherheitseinstellungen eines Macs. FileVault steht wie BitLocker in <see cref="HardwareInfo.Volumes"/>.</summary>
    public sealed class MacOsInfo
    {
        /// <summary>Firewall des Programms (Application Firewall); null = nicht ermittelt.</summary>
        public bool? FirewallEnabled { get; set; }
        /// <summary>Tarnmodus: der Mac antwortet nicht auf Ping und Portscans.</summary>
        public bool? FirewallStealth { get; set; }
        /// <summary>Gatekeeper: nur geprüfte Programme starten.</summary>
        public bool? GatekeeperEnabled { get; set; }
        /// <summary>System Integrity Protection.</summary>
        public bool? SipEnabled { get; set; }
        /// <summary>Automatische Suche nach macOS-Updates.</summary>
        public bool? AutomaticUpdateCheck { get; set; }
    }
}
