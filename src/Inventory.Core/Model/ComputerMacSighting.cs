namespace Inventory.Core.Model;

/// <summary>
/// Eine Netzwerkkarte, die ein Scan beim Rechner gesehen hat. Der Scan meldet nur Karten mit IP-Adresse: Das Dock oder der
/// USB-Adapter eines Notebooks fehlt, wenn es zuletzt zu Hause gescannt wurde. Damit die Verkabelung den Rechner an seinem
/// Switch-Port trotzdem erkennt, merkt sich Inventory die Karten eine Weile.
/// </summary>
public class ComputerMacSighting
{
    /// <summary>So lange zählt eine Karte, die kein Scan mehr gesehen hat.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(180);
    /// <summary>So viele Karten je Rechner, die zuletzt gesehenen.</summary>
    public const int Limit = 20;

    public int Id { get; set; }
    public int ComputerId { get; set; }
    /// <summary>In der gemeinsamen Schreibweise (<see cref="WakeOnLan.NormalizeMac"/>).</summary>
    public required string MacAddress { get; set; }
    /// <summary>Name der Karte beim letzten Mal (z. B. "Realtek USB GbE Family Controller").</summary>
    public required string AdapterName { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
}
