using Inventory.Contracts;
using Inventory.Data.Services;

namespace Inventory.Server.Components.Shared;

/// <summary>Abfrage und Ergebnis des Reiters Ereignisse; lebt so lange wie die Rechnerseite.</summary>
public sealed class ComputerEventsState
{
    public enum Span { Hour, Day, Week, Custom }

    public HashSet<string> Logs { get; } = [.. EventQueries.DefaultLogs];
    public HashSet<EventLevel> Levels { get; } = [.. EventLogService.ProblemLevels];
    public string? ExtraLogs { get; set; }
    public Span Period { get; set; } = Span.Day;
    /// <summary>Ortszeit des Browsers, wie eingegeben.</summary>
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Sources { get; set; }
    public string? Ids { get; set; }
    public string? Text { get; set; }
    public int Max { get; set; } = EventQueries.DefaultMaxEvents;
    public bool Running { get; set; }
    /// <summary>Die Abfrage aus dem Link eines Deployments lief schon; beim Zurückkehren zum Reiter nicht noch einmal.</summary>
    public bool Started { get; set; }
    /// <summary>Der vorgegebene Zeitraum ist übernommen.</summary>
    public bool Initialized { get; set; }
    public EventLogOutcome? Outcome { get; set; }
    public DateTime QueriedUtc { get; set; }
    public string? Summary { get; set; }
    public List<EventRow> Rows { get; set; } = [];
}
