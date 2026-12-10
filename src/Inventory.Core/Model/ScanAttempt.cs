namespace Inventory.Core.Model;

/// <summary>
/// Ein Scan eines Rechners: wann, ob er geklappt hat und sonst warum nicht. Je Rechner bleiben die letzten
/// <see cref="Limit"/>; abgebrochene Läufe zählen nicht.
/// </summary>
public class ScanAttempt
{
    public const int Limit = 100;

    /// <summary>Länger wird eine Meldung nicht gespeichert.</summary>
    public const int ErrorLength = 2000;

    public int Id { get; set; }
    public int ComputerId { get; set; }
    /// <summary>Unbekannt, wenn das Inventar nicht aus einem Scan des Servers kam (z. B. aus einem Deployment).</summary>
    public DateTime? StartedUtc { get; set; }
    public DateTime FinishedUtc { get; set; }
    public bool Success { get; set; }
    /// <summary>Warum der Scan scheiterte; bei Erfolg leer.</summary>
    public ScanFailure? Failure { get; set; }
    /// <summary>Die Adresse, an der es scheiterte.</summary>
    public string? Address { get; set; }
    /// <summary>
    /// Der Rechner, der stattdessen antwortete: bei einem Fehlschlag unter der Adresse des DNS-Eintrags, bei Erfolg der
    /// gemeldete Name, wenn er nicht zum Eintrag passt.
    /// </summary>
    public string? AnsweringName { get; set; }
    public string? Error { get; set; }
    /// <summary>Der Job, der das Ergebnis lieferte (Scan oder Deployment); dasselbe Ergebnis wird nur einmal eingetragen.</summary>
    public string? JobId { get; set; }

    public TimeSpan? Duration => StartedUtc is { } started && FinishedUtc >= started ? FinishedUtc - started : null;
}
