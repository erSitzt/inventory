namespace Inventory.Core.Model;

/// <summary>
/// Ein Problem, das eine Prüfregel gefunden hat, z. B. ein fast volles Laufwerk. Es bleibt offen, bis die Prüfung es nicht
/// mehr findet; gemeldet wird es einmal, beim Beheben noch einmal, dazwischen nur als Erinnerung.
/// </summary>
public class AlertProblem
{
    public int Id { get; set; }
    public int RuleId { get; set; }
    public AlertRule? Rule { get; set; }
    /// <summary>Was das Problem innerhalb der Regel ausmacht, z. B. "c12/D:" für Laufwerk D: von Rechner 12.</summary>
    public required string Key { get; set; }
    public int? ComputerId { get; set; }
    public Computer? Computer { get; set; }
    /// <summary>Bei Prüfungen über Netzwerkgeräte das Gerät.</summary>
    public int? DeviceId { get; set; }
    /// <summary>Wo Inventory das Betroffene zeigt, relativ zur Adresse des Servers, z. B. "computers/12?tab=disks".</summary>
    public string? Path { get; set; }
    /// <summary>Name des Betroffenen (Rechner, Gerät, Subnetz, Host) beim letzten Fund.</summary>
    public required string Subject { get; set; }
    /// <summary>Was genau, z. B. "D: Daten"; in der Sprache des Servers.</summary>
    public string? Detail { get; set; }
    /// <summary>Messwert beim letzten Fund, z. B. "18 GB von 500 GB".</summary>
    public string? Value { get; set; }
    public NotificationSeverity Level { get; set; }
    /// <summary>Für einen Balken in der Nachricht, z. B. belegter Platz in Prozent.</summary>
    public double? UsedPercent { get; set; }
    /// <summary>Stand der Daten: letzter Scan des Rechners.</summary>
    public DateTime? DataUtc { get; set; }

    public DateTime OpenedUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    /// <summary>Gemeldet; null = noch nicht (oder kein Kanal hat angenommen).</summary>
    public DateTime? NotifiedUtc { get; set; }
    public DateTime? RemindedUtc { get; set; }
    /// <summary>Nicht mehr gefunden; null = offen.</summary>
    public DateTime? ResolvedUtc { get; set; }
    public DateTime? ResolvedNotifiedUtc { get; set; }
}
