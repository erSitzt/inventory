using Inventory.Contracts;
using Inventory.Core.Model;
using Inventory.Data.Services;

namespace Inventory.Server.Components.Shared;

/// <summary>Abfrage und Ergebnis des Reiters Ereignisse eines Deployments; lebt so lange wie die Seite.</summary>
public sealed class DeploymentEventsState
{
    public HashSet<string> Logs { get; } = [.. EventQueries.DefaultLogs];
    public HashSet<EventLevel> Levels { get; } = [.. EventLogService.ProblemLevels];
    public int MarginMinutes { get; set; } = 5;
    public bool Running { get; set; }
    public DateTime QueriedUtc { get; set; }
    /// <summary>Der Rand der letzten Abfrage; danach richtet sich die Zeitleiste, nicht nach der Auswahl für die nächste.</summary>
    public int QueriedMarginMinutes { get; set; } = 5;
    public List<TargetEvents> Targets { get; set; } = [];
    /// <summary>Zielrechner, die nicht abgefragt wurden: noch nicht gestartet, nicht mehr im Inventar oder über der Grenze.</summary>
    public int NotQueried { get; set; }
    /// <summary>Gewählter Rechner; null = alle.</summary>
    public string? Computer { get; set; }
    /// <summary>Gewählter Zeitabschnitt der Zeitleiste; null = alle.</summary>
    public int? Bucket { get; set; }
}

/// <summary>Ein abgefragter Zielrechner mit seinem Zeitraum und seinen Schritten, alles nach der Uhr des Rechners.</summary>
/// <param name="StartUtc">Beginn der Installation: Start des ersten Schritts laut Runner, sonst laut Server.</param>
/// <param name="Steps">Beginn und Ende je ausgeführtem Schritt in Sekunden seit <paramref name="StartUtc"/>.</param>
public sealed record TargetEvents(DeploymentTarget Target, DateTime StartUtc, double DurationSeconds, IReadOnlyList<TargetStep> Steps, EventLogOutcome Outcome)
{
    public string Computer => Target.ComputerName;
}

public sealed record TargetStep(int Number, string Name, double From, double To)
{
    public string Label => $"{Number} · {Name}";
}
