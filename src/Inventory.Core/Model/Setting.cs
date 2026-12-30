namespace Inventory.Core.Model;

public class Setting
{
    public required string Key { get; set; }
    public string? Value { get; set; }
}

public static class SettingKeys
{
    public const string DefaultTransport = "DefaultTransport";
    public const string TransportFallback = "TransportFallback";
    /// <summary><see cref="AgentlessPolicy"/>; leer = immer erlaubt.</summary>
    public const string AgentlessPolicy = "Transport.AgentlessPolicy";
    public const string SkipTargetNameCheck = "SkipTargetNameCheck";
    /// <summary>Adressbereiche des VPN in CIDR-Schreibweise, durch Komma getrennt (<see cref="Inventory.Core.VpnRanges"/>); leer = keine.</summary>
    public const string VpnRanges = "Network.VpnRanges";
    /// <summary>So viele Minuten darf ein Rechner nach einem Neustart-Schritt brauchen, bis er wieder erreichbar ist.</summary>
    public const string RebootWaitMinutes = "Deployment.RebootWaitMinutes";
    /// <summary>Wartungsfenster (JSON) für Rechner, die in keiner Sammlung mit eigenem Fenster sind; leer = keine Einschränkung.</summary>
    public const string MaintenanceDefaultWindow = "Maintenance.DefaultWindow";
    /// <summary>So viele Rechner werden über alle Deployments hinweg gleichzeitig bedient.</summary>
    public const string MaxParallelTargets = "Deployment.MaxParallelTargets";
    /// <summary>"True" = automatisch übernommene Bibliotheks-Updates behalten die Freigabe des Pakets.</summary>
    public const string AutoApproveLibraryUpdates = "Packages.AutoApproveLibraryUpdates";
    /// <summary>Protokolleinträge werden so viele Tage aufbewahrt; "0" = unbegrenzt.</summary>
    public const string AuditRetentionDays = "Audit.RetentionDays";
    /// <summary>Abgeschlossene Deployments, die älter sind, werden täglich entfernt; 0 = unbegrenzt.</summary>
    public const string DeploymentRetentionDays = "Deployment.RetentionDays";
    /// <summary>Mandant und Anwendung (öffentlicher Client) für die Freigabe des Runners in Microsoft Defender.</summary>
    public const string DefenderTenant = "Defender.Tenant";
    public const string DefenderClientId = "Defender.ClientId";
    /// <summary>SHA-256 der Runner, die zuletzt in Defender freigegeben wurden (durch Komma getrennt).</summary>
    public const string DefenderAllowedHash = "Defender.AllowedHash";
    public const string AgentServerUrl = "Agent.ServerUrl";
    public const string AgentEnrollmentToken = "Agent.EnrollmentToken";
    /// <summary>Port für HTTPS; leer = <c>HttpsEndpoint.DefaultPort</c>. Eine Änderung wirkt nach einem Neustart.</summary>
    public const string ServerHttpsPort = "Server.HttpsPort";
    /// <summary>Adresse, unter der Browser den Server über HTTPS erreichen; leer = aus <see cref="AgentServerUrl"/> und dem Zertifikat abgeleitet.</summary>
    public const string ServerHttpsAddress = "Server.HttpsAddress";
    /// <summary>"True"/"False": Browser von HTTP auf HTTPS umleiten; leer = ja, außer beim selbstsignierten Zertifikat.</summary>
    public const string ServerHttpsRedirect = "Server.HttpsRedirect";
    /// <summary>Die HTTPS-Adresse, unter der der Server gerade erreichbar ist; setzt der Server selbst beim Start, leer = ohne HTTPS.</summary>
    public const string ServerHttpsActiveUrl = "Server.HttpsActiveUrl";
    /// <summary>Herkunft des HTTPS-Zertifikats (Name aus <c>ServerCertificateSource</c>); leer = selbstsigniert.</summary>
    public const string ServerCertificateSource = "Server.Certificate.Source";
    /// <summary>Zertifikatspeicher des Computers: der DNS-Name, für den das jeweils neueste gültige Zertifikat gilt.</summary>
    public const string ServerCertificateStoreName = "Server.Certificate.StoreName";
    /// <summary>Datei auf dem Server: PFX oder PEM mit Zertifikat (und Kette).</summary>
    public const string ServerCertificateFile = "Server.Certificate.File";
    /// <summary>Datei auf dem Server: Schlüsseldatei zur PEM-Datei; leer = der Schlüssel steht in derselben Datei.</summary>
    public const string ServerCertificateKeyFile = "Server.Certificate.KeyFile";
    /// <summary>Passwort der Zertifikatsdatei, verschlüsselt über <see cref="Abstractions.ISecretProtector"/>.</summary>
    public const string ServerCertificatePassword = "Server.Certificate.Password";
    /// <summary>Let's Encrypt: Namen des Zertifikats (Komma oder Leerzeichen), z. B. "inventory.firma.de".</summary>
    public const string ServerAcmeNames = "Server.Acme.Names";
    /// <summary>Let's Encrypt: Kontakt für das ACME-Konto; leer = ohne.</summary>
    public const string ServerAcmeEmail = "Server.Acme.Email";
    /// <summary>"True" = Testumgebung von Let's Encrypt (Zertifikate ohne Vertrauen, großzügige Grenzen).</summary>
    public const string ServerAcmeStaging = "Server.Acme.Staging";
    public const string ServerAcmeAzureTenant = "Server.Acme.Azure.TenantId";
    public const string ServerAcmeAzureClientId = "Server.Acme.Azure.ClientId";
    /// <summary>Geheimnis der App-Registrierung, verschlüsselt über <see cref="Abstractions.ISecretProtector"/>.</summary>
    public const string ServerAcmeAzureSecret = "Server.Acme.Azure.ClientSecret";
    public const string ServerAcmeAzureSubscription = "Server.Acme.Azure.SubscriptionId";
    public const string ServerAcmeAzureResourceGroup = "Server.Acme.Azure.ResourceGroup";
    public const string ServerAcmeAzureZone = "Server.Acme.Azure.Zone";
    /// <summary>Ergebnis des letzten Antrags (Text für die Oberfläche).</summary>
    public const string ServerAcmeLastResult = "Server.Acme.LastResult";
    public const string ServerAcmeLastRunUtc = "Server.Acme.LastRunUtc";
    /// <summary>SNMP-Communities für den Gerätescan (eine je Zeile), verschlüsselt über <see cref="Abstractions.ISecretProtector"/>; leer = "public".</summary>
    public const string DeviceSnmpCommunities = "Devices.SnmpCommunities";
    /// <summary>SNMPv3-Benutzer für den Gerätescan als JSON-Liste, verschlüsselt über <see cref="Abstractions.ISecretProtector"/>.</summary>
    public const string DeviceSnmpV3Users = "Devices.SnmpV3Users";
    /// <summary>Zeitlimit je SNMP-Anfrage in Millisekunden; fehlt = <see cref="Abstractions.SnmpCredentials.DefaultTimeout"/>.</summary>
    public const string DeviceSnmpTimeout = "Devices.SnmpTimeoutMs";
    /// <summary>Kürzel für Gebäude oder Standorte in Standortangaben, als JSON-Objekt {"AB": "Altbau"}.</summary>
    public const string LocationAbbreviations = "Locations.Abbreviations";
    /// <summary>Eigene Einträge der sysObjectID-Tabelle, als JSON-Array im Format von models/*.json; gelten vor den mitgelieferten.</summary>
    public const string DeviceModels = "Devices.Models";
    /// <summary>Relevante Netze (CIDR, kommagetrennt): Netzwerkkarte, Traceroute und Gateway-Prüfung beschränken sich darauf; leer = alle.</summary>
    public const string NetworkMapNetworks = "NetworkMap.Networks";
    /// <summary>Namen von Gateways ohne gescanntes Gerät (JSON: Adresse → Name).</summary>
    public const string NetworkMapGatewayNames = "NetworkMap.GatewayNames";
    /// <summary>Von Hand zusammengeführte Gateways und Router: JSON-Liste von Adresslisten, je Liste ein Gerät.</summary>
    public const string NetworkMapGatewayGroups = "NetworkMap.GatewayGroups";
    /// <summary>Als "nicht dasselbe Gerät" abgelehnte Vorschläge: JSON-Liste von Adresslisten, je Liste ein Vorschlag.</summary>
    public const string NetworkMapNotSameDevice = "NetworkMap.NotSameDevice";
    /// <summary>Die eigenen Adressen des Servers bei der letzten Wegmessung ("ip/prefix", kommagetrennt).</summary>
    public const string NetworkMapServerAddresses = "NetworkMap.ServerAddresses";
    /// <summary>Bis zu diesem Zeitpunkt (UTC, ISO 8601) ist die Download-Seite für den Agenten ohne Anmeldung erreichbar; leer = geschlossen.</summary>
    public const string AgentPublicDownloadUntilUtc = "Agent.PublicDownloadUntilUtc";
    /// <summary>Gesetzt, sobald die Beispiel-Zeitpläne einmal angelegt wurden; gelöschte Beispiele kommen nicht wieder.</summary>
    public const string ExampleSchedulesCreated = "Examples.SchedulesCreated";
    /// <summary>Abweichende Mindestrollen je Funktion und Weg (JSON, siehe <see cref="PermissionMatrix"/>); leer = Vorgaben.</summary>
    public const string Permissions = "Access.Permissions";
    /// <summary>Gesetzt, sobald die Beispiel-Berichte einmal angelegt wurden.</summary>
    public const string ExampleReportsCreated = "Examples.ReportsAdded";
    /// <summary>Name der Organisation im Kopf der PDF-Berichte.</summary>
    public const string ReportOrganization = "Reports.Organization";
    /// <summary>Logo im Kopf der PDF-Berichte: PNG oder JPEG, Base64.</summary>
    public const string ReportLogo = "Reports.Logo";
    /// <summary>Gesetzt, sobald der später hinzugekommene Beispiel-Bericht „vermutlich außer Betrieb“ samt Sammlung angelegt wurde.</summary>
    public const string ExampleDecommissionedReportCreated = "Examples.DecommissionedReportAdded";
    public const string HeartbeatEnabled = "Heartbeat.Enabled";
    public const string HeartbeatIntervalMinutes = "Heartbeat.IntervalMinutes";
    public const string HeartbeatLastRunUtc = "Heartbeat.LastRunUtc";
    public const string HeartbeatLastResult = "Heartbeat.LastResult";
    /// <summary>"True"/"False": nach der Prüfung Rechner scannen, die online sind und deren letzter erfolgreicher Scan zu alt ist.</summary>
    public const string HeartbeatScanStale = "Heartbeat.ScanStale";
    /// <summary>Ab wie vielen Stunden seit dem letzten erfolgreichen Scan der Heartbeat einen Rechner scannt.</summary>
    public const string HeartbeatScanStaleHours = "Heartbeat.ScanStaleHours";
    /// <summary>MCP-Server unter /mcp eingeschaltet (bool); aus, solange nicht gesetzt.</summary>
    public const string McpEnabled = "Mcp.Enabled";
    /// <summary>Interne Hosts (Namen, Adressen, CIDR), von denen KI-Assistenten Paketdateien laden lassen dürfen; je Zeile einer.</summary>
    public const string McpDownloadHosts = "Mcp.DownloadHosts";
    /// <summary>KI-Chat eingeschaltet (bool); solange nicht gesetzt, gilt Inventory:Chat:Enabled aus der Konfiguration.</summary>
    public const string ChatEnabled = "Chat.Enabled";
    /// <summary>Basis-URL eines OpenAI-kompatiblen Endpunkts für den KI-Chat, z. B. https://api.openai.com/v1.</summary>
    public const string ChatEndpoint = "Chat.Endpoint";
    /// <summary>Modellname, wie ihn der Endpunkt erwartet.</summary>
    public const string ChatModel = "Chat.Model";
    /// <summary>API-Schlüssel des Endpunkts, verschlüsselt über <see cref="Abstractions.ISecretProtector"/>; leer = ohne Schlüssel (lokale Server).</summary>
    public const string ChatApiKey = "Chat.ApiKey";
    /// <summary>Höchstzahl der Runden mit Werkzeugaufrufen je Frage.</summary>
    public const string ChatMaxToolRounds = "Chat.MaxToolRounds";
    /// <summary>Aufbewahrungsfrist der Unterhaltungen in Tagen; 0 = unbegrenzt.</summary>
    public const string ChatRetentionDays = "Chat.RetentionDays";
    /// <summary>Adresse des eigenen MCP-Servers für den Chat; leer = aus den Adressen, auf denen der Server lauscht.</summary>
    public const string ChatMcpUrl = "Chat.McpUrl";
    /// <summary>Zusätzliche Anweisungen an das Modell (Freitext), angehängt an die eingebauten.</summary>
    public const string ChatInstructions = "Chat.Instructions";
    /// <summary>KI liest Fotos aus (bool); aus, solange nicht gesetzt.</summary>
    public const string PhotoReadingEnabled = "PhotoReading.Enabled";
    /// <summary>Eigener Endpunkt für die Fotos; leer = der des KI-Chats samt dessen Schlüssel.</summary>
    public const string PhotoReadingEndpoint = "PhotoReading.Endpoint";
    /// <summary>Modell für die Fotos; leer = das des KI-Chats (nur ohne eigenen Endpunkt).</summary>
    public const string PhotoReadingModel = "PhotoReading.Model";
    /// <summary>API-Schlüssel des eigenen Endpunkts, verschlüsselt wie <see cref="ChatApiKey"/>.</summary>
    public const string PhotoReadingApiKey = "PhotoReading.ApiKey";
    /// <summary>Jedes gefundene Gerät vergrößert ein zweites Mal lesen (bool); an, solange nicht gesetzt.</summary>
    public const string PhotoReadingDetails = "PhotoReading.Details";
    public const string AdSyncEnabled = "AdSync.Enabled";
    public const string AdSyncServer = "AdSync.Server";
    public const string AdSyncBaseDns = "AdSync.BaseDns";
    public const string AdSyncExclusions = "AdSync.Exclusions";
    public const string AdSyncCredentialId = "AdSync.CredentialId";
    public const string AdSyncIntervalHours = "AdSync.IntervalHours";
    public const string AdSyncExcludeDisabled = "AdSync.ExcludeDisabled";
    public const string AdSyncMissingAction = "AdSync.MissingAction";
    public const string AdSyncMissingDays = "AdSync.MissingDays";
    public const string AdSyncInactiveDays = "AdSync.InactiveDays";
    public const string AdSyncLastRunUtc = "AdSync.LastRunUtc";
    public const string AdSyncLastResult = "AdSync.LastResult";
    // vCenter und XCP-ng: Schlüssel "VCenter.*" bzw. "XcpNg.*", siehe HypervisorSyncService.
    /// <summary>Eigene Preise je 2-Kern-Paket als JSON {Produktschlüssel: Preis}; fehlende Produkte rechnen mit dem Listenpreis der Regeldatei.</summary>
    public const string LicensingPrices = "Licensing.Prices";
    /// <summary>"False" = jeder Host nur für seine eigenen VMs; sonst für alle Windows-VMs seines Clusters.</summary>
    public const string LicensingClusterWide = "Licensing.ClusterWide";
    /// <summary>Je Cluster (Schlüssel wie LicensingHost.ClusterKey), ob seine VMs zwischen den Hosts wandern; JSON-Objekt Schlüssel → true/false.</summary>
    public const string LicensingClusterMobility = "Licensing.ClusterMobility";
}
