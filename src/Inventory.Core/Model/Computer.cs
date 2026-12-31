namespace Inventory.Core.Model;

public class Computer
{
    public int Id { get; set; }
    /// <summary>Hostname oder FQDN, unter dem der Rechner im Netz erreichbar ist.</summary>
    public required string Name { get; set; }
    /// <summary>
    /// Voller DNS-Name (FQDN) aus dem Verzeichnis, vom Agenten oder aus dem Scan; null = nicht bekannt.
    /// Verbindungen laufen über <see cref="Address"/>, auch wenn der Eintrag nur den kurzen Namen trägt.
    /// </summary>
    public string? DnsName { get; set; }
    /// <summary>
    /// Unter diesem Namen wird der Rechner im Netz angesprochen (Scan, Erreichbarkeit, Deployment, Fernzugriff): die fest
    /// eingetragene Verbindungsadresse, sonst der Name.
    /// </summary>
    public string Address => ConnectAddress ?? MachineNames.Address(Name, DnsName);

    /// <summary>
    /// Von Hand eingetragene IP-Adresse oder DNS-Name, über die der Server den Rechner statt über seinen Namen anspricht,
    /// z. B. für Rechner, die der DNS der Domäne nicht kennt; null = über den Namen.
    /// </summary>
    public string? ConnectAddress { get; set; }

    /// <summary>Bei der letzten Erreichbarkeitsprüfung kannte der DNS den Namen nicht.</summary>
    public bool NameNotInDns { get; set; }

    /// <summary>
    /// Die zuletzt bekannte IP-Adresse, über die der Server den Rechner ersatzweise anspricht, wenn der DNS seinen Namen
    /// nicht kennt. Dort muss sich der Rechner dann mit seinem Namen melden. null, wenn das nicht in Frage kommt: eine
    /// Verbindungsadresse ist eingetragen, der Eintrag ist schon eine Adresse, es ist keine IP bekannt, oder es ist ein Mac.
    /// </summary>
    public string? FallbackAddress =>
        ConnectAddress is null && !IsMac && IpAddress is { } ip && System.Net.IPAddress.TryParse(ip, out _)
        && !System.Net.IPAddress.TryParse(Address, out _) && ExpectedMachineName is not null ? ip : null;
    public string? Description { get; set; }
    /// <summary>
    /// Die IP-Adresse, unter der der Rechner zuletzt selbst gesehen wurde: er hat dort mit seinem Namen geantwortet, sein
    /// Agent kam von dort, oder ein Mac hat sie gemeldet. Was der DNS gerade sagt, zählt nicht: eine Adresse aus dem DHCP
    /// kann längst ein anderer Rechner haben.
    /// </summary>
    public string? IpAddress { get; set; }
    /// <summary>Wann der Rechner zuletzt unter <see cref="IpAddress"/> gesehen wurde; null = nie bestätigt (ältere Version).</summary>
    public DateTime? IpSeenUtc { get; set; }

    /// <summary>So lange gilt eine bestätigte Adresse als aktuell; danach kann der DHCP sie neu vergeben haben (Windows: 8 Tage).</summary>
    public static readonly TimeSpan IpCurrentFor = TimeSpan.FromDays(7);

    /// <summary>Die Adresse ist nie oder vor mehr als <see cref="IpCurrentFor"/> bestätigt worden.</summary>
    public bool IpOutdated(DateTime now) => IpAddress is not null && (IpSeenUtc is not { } seen || now - seen > IpCurrentFor);
    public bool IsOnline { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public DateTime? LastProbeUtc { get; set; }
    public DateTime? LastScanUtc { get; set; }
    /// <summary>Fehler des letzten Scan-Versuchs; null, wenn er erfolgreich war.</summary>
    public string? LastScanError { get; set; }
    /// <summary>Warum der letzte Scan nicht geklappt hat; null bei Erfolg oder bei Fehlern aus älteren Versionen (siehe <see cref="ScanFailures.Of"/>).</summary>
    public ScanFailure? LastScanFailure { get; set; }
    /// <summary>Die Adresse, an der der letzte Scan scheiterte (aus dem DNS oder die zuletzt bekannte).</summary>
    public string? LastScanFailureAddress { get; set; }
    /// <summary>Der Rechner, der unter dieser Adresse stattdessen antwortete.</summary>
    public string? LastScanFailureName { get; set; }
    /// <summary>Wann zuletzt ein Scan versucht wurde, erfolgreich oder nicht (<see cref="LastScanUtc"/> zählt nur erfolgreiche).</summary>
    public DateTime? LastScanAttemptUtc { get; set; }
    /// <summary>Der letzte Scan ist an etwas gescheitert, um das sich jemand kümmern muss (siehe <see cref="ScanFailures.HasProblem"/>).</summary>
    public bool ScanProblem => LastScanError is not null && !ScanFailures.IsExpected(LastScanFailure);
    /// <summary>Der letzte Scan war aus einem erwarteten Grund nicht möglich: offline, veralteter DNS-Eintrag, VPN, Agent getrennt.</summary>
    public bool ScanNotPossible => LastScanError is not null && ScanFailures.IsExpected(LastScanFailure);
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Überschreibt den globalen Standard-Transport; null = Standard verwenden.</summary>
    public TransportKind? Transport { get; set; }

    /// <summary>Windows, bis sich ein Mac-Agent anmeldet oder ein Scan etwas anderes meldet.</summary>
    public OsPlatform Platform { get; set; }

    public bool IsMac => Platform == OsPlatform.MacOS;

    /// <summary>Überschreibt die Standard-Zugangsdaten; null = Standard verwenden.</summary>
    public int? CredentialId { get; set; }
    public Credential? Credential { get; set; }

    /// <summary>SHA-256 des Schlüssels, mit dem sich der Agent dieses Rechners ausweist; null = kein Agent angemeldet.</summary>
    public string? AgentKeyHash { get; set; }
    public string? AgentVersion { get; set; }
    public DateTime? AgentLastSeenUtc { get; set; }
    /// <summary>Ob der Agent zuletzt über HTTPS kam; null = noch nicht bekannt (oder kein Agent).</summary>
    public bool? AgentHttps { get; set; }

    /// <summary>
    /// MAC-Adresse für Wake-on-LAN, von Hand eingetragen; null = die Adapter des letzten Scans.
    /// Nötig, wenn der Rechner über eine andere Karte aufwacht als die zuletzt gesehenen (z. B. eine Dockingstation).
    /// </summary>
    public string? WakeMac { get; set; }

    // Von Hand gepflegte Bestandsangaben
    public string? Owner { get; set; }
    public string? Location { get; set; }
    public string? CostCenter { get; set; }
    public string? InventoryNumber { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    /// <summary>Durch ", " getrennt, siehe <see cref="AssetTags"/>.</summary>
    public string? Tags { get; set; }
    public string? Notes { get; set; }
    public IReadOnlyList<string> TagList => AssetTags.Parse(Tags);
    /// <summary>Tage bis zum Ende der Garantie (negativ = abgelaufen); null, wenn kein Datum eingetragen ist.</summary>
    public int? WarrantyDaysLeft(DateOnly today) => WarrantyUntil is { } until ? until.DayNumber - today.DayNumber : null;
    public AssetData Asset => new(Owner, Location, CostCenter, InventoryNumber, PurchaseDate, WarrantyUntil, Tags, Notes);

    /// <summary>
    /// Wer das Gerät überwiegend nutzt: der Benutzer, der in den letzten 30 Tagen an den meisten Tagen bei einem Scan
    /// interaktiv angemeldet war (Konsole oder Remotedesktop). Konten, mit denen der Server auf die Rechner zugreift,
    /// zählen nie; ohne Beobachtung null.
    /// </summary>
    public string? PrimaryUser { get; set; }

    // Active Directory
    /// <summary>Wann die Synchronisation das Computerkonto zuletzt gefunden hat; null = nie, der Eintrag ist von Hand gepflegt.</summary>
    public DateTime? DirectorySeenUtc { get; set; }
    /// <summary>Seit wann das Konto im Verzeichnis fehlt (oder deaktiviert ist und deaktivierte ausgeschlossen sind); null = vorhanden.</summary>
    public DateTime? DirectoryMissingSinceUtc { get; set; }
    /// <summary>Das Computerkonto ist im Verzeichnis deaktiviert.</summary>
    public bool DirectoryDisabled { get; set; }
    public bool MissingInDirectory => DirectoryMissingSinceUtc is not null;
    /// <summary>Container des Computerkontos als Distinguished Name, z. B. OU=Laptops,OU=Clients,DC=corp,DC=example.</summary>
    public string? DirectoryPath { get; set; }
    /// <summary>Lesbarer Pfad der Organisationseinheit, z. B. "Clients/Laptops".</summary>
    public string? DirectoryOu => DirectoryNames.Path(DirectoryPath);
    /// <summary>Namen der Gruppen, in denen das Konto direkt Mitglied ist, einer je Zeile.</summary>
    public string? DirectoryGroups { get; set; }
    public IEnumerable<string> DirectoryGroupNames => (DirectoryGroups ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
    /// <summary>Beschreibung des Computerkontos im Verzeichnis.</summary>
    public string? DirectoryDescription { get; set; }
    /// <summary>Letzte Anmeldung des Kontos an der Domäne; das Verzeichnis gleicht den Wert nur etwa alle zwei Wochen ab.</summary>
    public DateTime? DirectoryLastLogonUtc { get; set; }
    /// <summary>Vermutlich außer Betrieb: seit der eingestellten Frist weder an der Domäne angemeldet noch vom Inventory gesehen.</summary>
    public bool DirectoryInactive { get; set; }

    /// <summary>Wann das Inventory den Rechner zuletzt selbst gesehen hat: Erreichbarkeit, Scan oder Agent-Meldung.</summary>
    public DateTime? LastInventorySightingUtc => new[] { LastSeenUtc, AgentLastSeenUtc }.Max();

    /// <summary>Letztes Lebenszeichen: Anmeldung an der Domäne oder Sichtung durch das Inventory.</summary>
    public DateTime? LastSignOfLifeUtc => new[] { DirectoryLastLogonUtc, LastInventorySightingUtc }.Max();

    /// <summary>
    /// True, wenn das Konto eine Anmeldung kennt und weder sie noch eine eigene Sichtung jünger als <paramref name="days"/> Tage ist.
    /// Rechner ohne Anmeldewert (von Hand angelegt, nie im Verzeichnis) gelten nie als inaktiv; 0 Tage schaltet die Prüfung ab.
    /// </summary>
    public static bool IsInactive(Computer c, int days, DateTime nowUtc) =>
        days > 0 && c.DirectoryLastLogonUtc is not null && c.LastSignOfLifeUtc < nowUtc.AddDays(-days);

    // Aus dem letzten Inventar-Scan
    /// <summary>Name, den der Rechner selbst meldet; kann vom Eintrag abweichen (veralteter DNS-Eintrag, CNAME, IP-Adresse).</summary>
    public string? ReportedName { get; set; }

    /// <summary>Name laut Reverse-DNS der zuletzt aufgelösten Adresse; nur ein Hinweis.</summary>
    public string? ReverseDnsName { get; set; }

    /// <summary>true, wenn unter dem eingetragenen Namen ein Rechner mit anderem Namen geantwortet hat.</summary>
    public bool NameMismatch => Differs(ReportedName);

    /// <summary>true, wenn der Rechner sich noch nicht selbst gemeldet hat, Reverse-DNS aber einen anderen Namen nennt.</summary>
    public bool ReverseDnsMismatch => ReportedName is null && Differs(ReverseDnsName);

    /// <summary>Der Name, unter dem sich der Rechner melden müsste; null, wenn eine IP-Adresse eingetragen ist.</summary>
    public string? ExpectedMachineName => IsMac ? MachineNames.ExpectedHostName(Name) : MachineNames.Expected(Name);

    private bool Differs(string? actual) => MachineNames.Differs(Name, actual);

    public string? Domain { get; set; }
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? BiosVersion { get; set; }
    public string? OsName { get; set; }
    public string? OsVersion { get; set; }
    public string? OsRelease { get; set; }
    public string? OsArchitecture { get; set; }
    public DateTime? OsInstalledUtc { get; set; }
    public DateTime? LastBootUtc { get; set; }
    public string? CpuName { get; set; }
    public int? CpuCores { get; set; }
    public int? CpuLogicalProcessors { get; set; }
    public long? MemoryBytes { get; set; }
    public string? LoggedOnUser { get; set; }

    // Sicherheitsstatus aus dem letzten Scan; null = nicht ermittelt
    public bool? FirewallDomain { get; set; }
    public bool? FirewallPrivate { get; set; }
    public bool? FirewallPublic { get; set; }
    public bool? DefenderEnabled { get; set; }
    public bool? DefenderRealTime { get; set; }
    public bool? DefenderTamperProtected { get; set; }
    public string? DefenderSignatureVersion { get; set; }
    public DateTime? DefenderSignatureUpdatedUtc { get; set; }
    /// <summary>Betriebsart laut Defender ("Normal", "Passive Mode", …); null = nicht ermittelt.</summary>
    public string? DefenderMode { get; set; }
    public DateTime? DefenderLastQuickScanUtc { get; set; }
    /// <summary>Beim Sicherheitscenter registrierte und eingeschaltete Virenschutzprogramme, durch Komma getrennt.</summary>
    public string? AntivirusProducts { get; set; }
    /// <summary>Registrierte, aber ausgeschaltete Virenschutzprogramme, durch Komma getrennt.</summary>
    public string? AntivirusProductsInactive { get; set; }
    /// <summary>Ein aktives Virenschutzprogramm meldet veraltete Definitionen (Sicherheitscenter) bzw. die Defender-Signatur ist älter als eine Woche.</summary>
    public bool? AntivirusDefinitionsOutdated { get; set; }
    public DateTime? UpdateLastSearchUtc { get; set; }
    public DateTime? UpdateLastInstallUtc { get; set; }
    public bool? UpdateRebootRequired { get; set; }
    public int? UpdatePendingCount { get; set; }
    /// <summary>Davon sicherheitsrelevant, siehe <see cref="Core.PendingUpdates.IsSecurity"/>.</summary>
    public int? UpdatePendingSecurityCount { get; set; }
    /// <summary>Titel der ausstehenden Updates, einer je Zeile.</summary>
    public string? UpdatePending { get; set; }
    public string? UpdateServer { get; set; }

    // Sicherheitsrelevante Einstellungen des Betriebssystems; null = nicht ermittelt
    public bool? RdpEnabled { get; set; }
    public bool? RdpNla { get; set; }
    public bool? UacEnabled { get; set; }
    /// <summary>0 = nie benachrichtigen … 3 = immer benachrichtigen.</summary>
    public int? UacLevel { get; set; }
    public bool? Smb1Enabled { get; set; }
    public bool? CredentialGuard { get; set; }
    public bool? MemoryIntegrity { get; set; }
    public bool? LsaProtection { get; set; }
    public bool? BuiltinAdminEnabled { get; set; }
    public int? BuiltinAdminPasswordAgeDays { get; set; }
    public bool? WindowsActivated { get; set; }

    // Sicherheitseinstellungen eines Macs (FileVault steht in SystemDriveProtected); null = nicht ermittelt
    public bool? MacFirewall { get; set; }
    public bool? MacFirewallStealth { get; set; }
    public bool? MacGatekeeper { get; set; }
    public bool? MacSip { get; set; }
    public bool? MacAutoUpdateCheck { get; set; }

    /// <summary>true, sobald ein Scan mindestens eine dieser Einstellungen geliefert hat.</summary>
    public bool PostureKnown =>
        RdpEnabled is not null || RdpNla is not null || UacEnabled is not null || UacLevel is not null || Smb1Enabled is not null
        || CredentialGuard is not null || MemoryIntegrity is not null || LsaProtection is not null || BuiltinAdminEnabled is not null
        || BuiltinAdminPasswordAgeDays is not null || WindowsActivated is not null;

    // Hardware und Plattformsicherheit aus dem letzten Scan; null = nicht ermittelt
    /// <summary>Wann zuletzt ein Scan Hardware-Details geliefert hat; null = noch nie (älterer Runner oder nicht gescannt).</summary>
    public DateTime? HardwareScanUtc { get; set; }
    /// <summary>Gehäusetyp laut SMBIOS, siehe <see cref="Chassis"/>.</summary>
    public int? ChassisType { get; set; }
    /// <summary>"UEFI" oder "BIOS".</summary>
    public string? FirmwareType { get; set; }
    public bool? SecureBoot { get; set; }
    public DateTime? BiosDateUtc { get; set; }
    public bool? TpmPresent { get; set; }
    public string? TpmVersion { get; set; }
    public bool? TpmReady { get; set; }
    /// <summary>Namen der Grafikkarten, durch Komma getrennt.</summary>
    public string? Gpu { get; set; }
    public int? MemorySlots { get; set; }
    public bool? BatteryPresent { get; set; }
    public int? BatteryHealthPercent { get; set; }
    public int? BatteryCycleCount { get; set; }
    /// <summary>BitLocker-Schutz des Systemlaufwerks (beim Mac FileVault); null = nicht ermittelt.</summary>
    public bool? SystemDriveProtected { get; set; }

    /// <summary>Wann zuletzt ein Scan die Windows-Features geliefert hat; null = noch nie (älterer Runner, Mac oder nicht gescannt).</summary>
    public DateTime? FeaturesScanUtc { get; set; }
    /// <summary>Wann zuletzt ein Scan die Angaben zu WSL geliefert hat; null = noch nie.</summary>
    public DateTime? WslScanUtc { get; set; }
    /// <summary>Windows-Subsystem für Linux eingerichtet; null = nicht ermittelt.</summary>
    public bool? WslInstalled { get; set; }
    /// <summary>Version des WSL-Pakets (Store/MSI); null bei dem in Windows enthaltenen WSL oder ohne WSL.</summary>
    public string? WslVersion { get; set; }
    /// <summary>Wann zuletzt ein Scan die Netzwerkdrucker der Benutzer geliefert hat; null = noch nie.</summary>
    public DateTime? PrinterConnectionsScanUtc { get; set; }

    /// <summary>Wann zuletzt ein Scan die Windows-Update-Richtlinie geliefert hat; null = noch nie (älterer Runner, Mac oder nicht gescannt).</summary>
    public DateTime? UpdatePolicyScanUtc { get; set; }
    /// <summary>Ende der letzten Anwendung der Gruppenrichtlinie für den Computer, laut Rechner.</summary>
    public DateTime? GroupPolicyAppliedUtc { get; set; }
    /// <summary>
    /// Domänengruppen, mit denen der Computer die Gruppenrichtlinie zuletzt angewendet hat, verschachtelte eingeschlossen; eine
    /// je Zeile. Anders als <see cref="DirectoryGroups"/> (nur direkte Mitgliedschaften) entscheiden diese über die Filterung der GPOs.
    /// </summary>
    public string? PolicyGroups { get; set; }
    public IEnumerable<string> PolicyGroupNames => (PolicyGroups ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    // Angaben für die Lizenzberechnung aus dem letzten Scan; null = nicht ermittelt
    /// <summary>Wann zuletzt ein Scan diese Angaben geliefert hat; null = noch nie (älterer Runner oder nicht gescannt).</summary>
    public DateTime? LicensingScanUtc { get; set; }
    public int? CpuSockets { get; set; }
    /// <summary>Physische Kerne des größten Prozessors.</summary>
    public int? CpuCoresPerSocket { get; set; }
    /// <summary>SMBIOS-UUID, normalisiert (siehe <see cref="BiosUuids"/>); verbindet eine VM mit dem Eintrag auf ihrem Host.</summary>
    public string? BiosUuid { get; set; }
    public bool? HypervisorPresent { get; set; }
    /// <summary>Der Rechner meldet sich als Hyper-V-Gast.</summary>
    public bool? HyperVGuest { get; set; }
    /// <summary>Der Hyper-V-Host laut Gastdiensten.</summary>
    public string? ReportedHostName { get; set; }
    /// <summary>Win32_OperatingSystem.OperatingSystemSKU.</summary>
    public int? OsSku { get; set; }
    /// <summary>1 = Arbeitsplatz, 2 = Domänencontroller, 3 = Server.</summary>
    public int? OsProductType { get; set; }
    /// <summary>EditionID, z. B. ServerDatacenter, Professional.</summary>
    public string? OsEdition { get; set; }
    /// <summary>Lizenzkanal von Windows, siehe <see cref="Contracts.LicenseChannels"/>.</summary>
    public string? LicenseChannel { get; set; }
    /// <summary>Failover-Cluster, dem der Rechner angehört.</summary>
    public string? ClusterName { get; set; }
    /// <summary>Der Host, auf dem diese VM läuft; null = keine VM oder Host nicht gefunden.</summary>
    public int? HostComputerId { get; set; }
    /// <summary>Der Host aus dem vCenter, auf dem diese VM läuft; null = keine VMware-VM oder nicht zugeordnet.</summary>
    public int? HypervisorHostId { get; set; }
    /// <summary>Woran der Host erkannt wurde, siehe <see cref="HostSources"/>.</summary>
    public string? HostSource { get; set; }

    /// <summary>Virtuelle Maschine: Hyper-V-Gast oder an Hersteller und Modell als VM erkennbar.</summary>
    public bool IsVirtual => HyperVGuest == true || Chassis.Kind(ChassisType, Model) == ChassisKind.VirtualMachine;

    // Fernzugriff, aus dem letzten Scan
    /// <summary>Sitzungsnummer des beim Scan angemeldeten Benutzers, für die RDP-Spiegelung.</summary>
    public int? SessionId { get; set; }
    public string? TeamViewerId { get; set; }
    public string? AnyDeskId { get; set; }

    /// <summary>true, wenn mindestens ein Firewall-Profil abgeschaltet ist (beim Mac: die Firewall).</summary>
    public bool FirewallOff => FirewallDomain == false || FirewallPrivate == false || FirewallPublic == false || MacFirewall == false;

    /// <summary>true, wenn kein Echtzeitschutz läuft: weder Defender noch ein anderes registriertes und eingeschaltetes Virenschutzprogramm.</summary>
    public bool AntivirusProblem =>
        LastScanUtc is not null && DefenderEnabled is not null && DefenderRealTime != true && !HasThirdPartyAntivirus;

    public bool HasThirdPartyAntivirus =>
        (AntivirusProducts ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(p => !p.Contains("Defender", StringComparison.OrdinalIgnoreCase));

    public List<ComputerSoftware> Software { get; set; } = [];
    public List<ComputerHotfix> Hotfixes { get; set; } = [];
    public List<ComputerDisk> Disks { get; set; } = [];
    public List<ComputerNetworkAdapter> NetworkAdapters { get; set; } = [];
    public List<ComputerWindowsService> Services { get; set; } = [];
    public List<ComputerLocalUser> LocalUsers { get; set; } = [];
    public List<ComputerLocalAdmin> LocalAdmins { get; set; } = [];
    public List<ComputerPendingUpdate> PendingUpdates { get; set; } = [];
    public List<ComputerUserProfile> UserProfiles { get; set; } = [];
    public List<ComputerMemoryModule> MemoryModules { get; set; } = [];
    public List<ComputerPhysicalDisk> PhysicalDisks { get; set; } = [];
    public List<ComputerVolumeEncryption> Volumes { get; set; } = [];
    public List<ComputerMonitor> Monitors { get; set; } = [];
    public List<ComputerPrinter> Printers { get; set; } = [];
    public List<ComputerApp> Apps { get; set; } = [];
    public List<ComputerServerFeature> ServerFeatures { get; set; } = [];
    public List<ComputerSqlInstance> SqlInstances { get; set; } = [];
    /// <summary>Eingeschaltete optionale Windows-Features.</summary>
    public List<ComputerOptionalFeature> OptionalFeatures { get; set; } = [];
    /// <summary>WSL-Distributionen der Benutzer.</summary>
    public List<ComputerWslDistro> WslDistros { get; set; } = [];
    public List<ComputerPrinterConnection> PrinterConnections { get; set; } = [];
    /// <summary>Wirksame Werte der Windows-Update-Richtlinie (Gruppenrichtlinie und Intune).</summary>
    public List<ComputerUpdatePolicySetting> UpdatePolicySettings { get; set; } = [];
    /// <summary>Werte eigener Inventarfelder aus Plugins.</summary>
    public List<ComputerCustomValue> CustomValues { get; set; } = [];
    /// <summary>Auf diesem Hyper-V-Host gefundene virtuelle Maschinen.</summary>
    public List<HostedVirtualMachine> VirtualMachines { get; set; } = [];

    /// <summary>Statische Sammlungen, denen der Rechner fest zugeordnet ist.</summary>
    public List<Collection> Collections { get; set; } = [];
}
