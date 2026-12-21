namespace Inventory.Core.Model;

/// <summary>
/// Warum der letzte Scan eines Rechners nicht geklappt hat. Die meisten Gründe sind kein Fehler, sondern der Normalfall in
/// einem Netz mit Notebooks, DHCP und VPN (<see cref="ScanFailures.IsExpected"/>); nur die übrigen braucht jemand anzusehen.
/// </summary>
public enum ScanFailure
{
    /// <summary>Sonstiger Fehler: der Job lief auf dem Rechner nicht durch, keine Antwort in der Zeit, Konfiguration …</summary>
    Failed = 0,
    /// <summary>Der Rechner antwortet nicht (aus, unterwegs, nicht im Netz).</summary>
    Offline = 1,
    /// <summary>Der DNS kennt den Namen nicht, und unter der zuletzt bekannten Adresse meldet sich der Rechner nicht.</summary>
    NotInDns = 2,
    /// <summary>Der DNS-Eintrag ist veraltet: unter seiner Adresse antwortet inzwischen ein anderer Rechner.</summary>
    AddressTaken = 3,
    /// <summary>Der Rechner ist (oder war zuletzt) per VPN verbunden und dort ohne Agent nicht erreichbar.</summary>
    VpnUnreachable = 4,
    /// <summary>Der DNS-Eintrag zeigt auf eine VPN-Adresse, die inzwischen ein anderer Rechner hat.</summary>
    VpnAddressTaken = 5,
    /// <summary>Der Agent hat den Job nicht abgeholt: Rechner aus oder Agent nicht gestartet.</summary>
    AgentOffline = 6,
    /// <summary>Agentenloser Zugriff ist abgeschaltet, und der Rechner hat keinen Agenten.</summary>
    AgentOnly = 7,
    /// <summary>Der Rechner antwortet, verweigert aber den Zugriff (Zugangsdaten, Rechte).</summary>
    AccessDenied = 8,
    /// <summary>Der Rechner antwortet, aber ADMIN$, die Dienststeuerung oder WinRM sind gesperrt (Firewall, Endpunktschutz).</summary>
    Blocked = 9,
    /// <summary>Der Agent arbeitete länger an einem anderen Job, als dieser dauern darf; der Scan kam nicht an die Reihe.</summary>
    AgentBusy = 10,
}
