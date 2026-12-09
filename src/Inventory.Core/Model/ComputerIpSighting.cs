namespace Inventory.Core.Model;

/// <summary>Woher eine IP-Adresse eines Rechners stammt.</summary>
public enum IpSource
{
    /// <summary>Die Erreichbarkeitsprüfung: dort hat der Rechner mit seinem Namen geantwortet.</summary>
    Probe = 0,
    /// <summary>Der Agent hat sich von dort beim Server gemeldet (im Homeoffice z. B. aus dem VPN).</summary>
    Agent = 1,
    /// <summary>Der Scan hat sie gemeldet (Mac-Agent).</summary>
    Scan = 2,
    /// <summary>Der Gerätescan hat den Rechner dort mit seinem Namen gefunden.</summary>
    DeviceScan = 3,
}

/// <summary>
/// Eine IP-Adresse, unter der ein Rechner gesehen wurde. Je Rechner bleiben die letzten <see cref="Limit"/> Adressen; neu
/// geschrieben wird nur, wenn sich die Adresse ändert.
/// </summary>
public class ComputerIpSighting
{
    public const int Limit = 10;

    public int Id { get; set; }
    public int ComputerId { get; set; }
    public required string Address { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    /// <summary>Zuletzt dort gesehen; für die aktuelle Adresse gilt <see cref="Computer.IpSeenUtc"/>, das öfter fortgeschrieben wird.</summary>
    public DateTime LastSeenUtc { get; set; }
    /// <summary>Wie die Adresse gesehen wurde, als sie zur aktuellen wurde.</summary>
    public IpSource Source { get; set; }
}
