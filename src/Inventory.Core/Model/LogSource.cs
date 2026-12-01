namespace Inventory.Core.Model;

/// <summary>
/// Protokollquelle: Muster für Logdateien eines Programms und für welche Rechner sie gelten. Viewer und Operatoren lesen nur
/// Dateien aus Quellen; Standardquellen (<see cref="BuiltInKey"/>) bringt Inventory selbst mit.
/// </summary>
public class LogSource
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    /// <summary>Muster, z. B. %ProgramData%\Acme\Logs\*.log; {User} für jedes Benutzerprofil, {IisLogDirs} für die Logordner der IIS-Sites.</summary>
    public List<string> Paths { get; set; } = [];
    /// <summary>Für welche Rechner die Quelle gilt, wie bei dynamischen Sammlungen; keine Regel = alle Windows-Rechner.</summary>
    public List<CollectionRule> Rules { get; set; } = [];
    /// <summary>true = alle Regeln müssen zutreffen, false = eine genügt.</summary>
    public bool MatchAll { get; set; } = true;
    /// <summary>Regex für Fehlerzeilen; leer = Vorgabe.</summary>
    public string? ErrorPattern { get; set; }
    public string? WarningPattern { get; set; }
    public int MaxReadMb { get; set; } = 5;
    public bool Enabled { get; set; } = true;
    /// <summary>Gesetzt = Standardquelle von Inventory; abschalten statt löschen, sonst legt der Server sie neu an.</summary>
    public string? BuiltInKey { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public string? ModifiedBy { get; set; }
}
