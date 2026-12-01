using System.Globalization;
using Inventory.Contracts;
using Inventory.Core;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <param name="Data">Nur bei Erfolg gesetzt.</param>
/// <param name="FromUtc">Der abgefragte Zeitraum, damit die Antwort ihn nennen kann.</param>
public sealed record EventLogOutcome(int ComputerId, bool Success, string? Error, EventLogData? Data, DateTime? FromUtc, DateTime? ToUtc, double Seconds);

/// <summary>Meldungen mit gleicher Ebene, Quelle und ID über mehrere Rechner, z. B. die Zielrechner eines Deployments.</summary>
/// <param name="Sample">Text des ersten Vorkommens.</param>
/// <param name="Variants">Wie viele verschiedene Texte es unter dieser Quelle und ID gab.</param>
public sealed record EventGroup(EventLevel Level, string Source, int EventId, int Count, IReadOnlyList<string> Computers, DateTime FirstUtc, DateTime LastUtc,
    string? Sample, int Variants);

/// <summary>
/// Fragt die Ereignisprotokolle von Rechnern auf Anforderung ab: ein Job mit einem <see cref="StepType.EventLog"/>-Schritt
/// über den üblichen Weg (Transport, Zugangsdaten, Richtlinie für agentenlosen Zugriff). Gespeichert wird nichts.
/// </summary>
public sealed class EventLogService(RemoteJobService jobs, IStringLocalizer<SharedResource>? localizer = null)
{
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;

    /// <summary>Höchstens so viele Rechner je Aufruf: jeder Aufruf wartet auf alle Ergebnisse.</summary>
    public const int MaxComputers = 20;
    public const int MaxParallel = 8;
    public const int StepTimeoutSeconds = 120;
    public const int MaxTextLength = 200;
    public const int DefaultHours = 24;

    /// <summary>Ebenen, nach denen meist gesucht wird; die Vorgabe der Oberfläche, der API und des MCP-Werkzeugs.</summary>
    public static readonly IReadOnlyList<EventLevel> ProblemLevels = [EventLevel.Critical, EventLevel.Error, EventLevel.Warning];

    /// <summary>
    /// Baut die Abfrage aus den Angaben von API und MCP. Ohne Zeitraum gelten die letzten <paramref name="hours"/> Stunden
    /// (Vorgabe 24), ohne Ebenen kritisch, Fehler und Warnung.
    /// </summary>
    public static EventQuery Build(IEnumerable<string>? logs, IEnumerable<EventLevel>? levels, DateTime? fromUtc, DateTime? toUtc, int? hours,
        IEnumerable<string>? sources, IEnumerable<int>? eventIds, string? text, int? max, DateTime nowUtc)
    {
        var query = new EventQuery
        {
            Logs = [.. (logs ?? []).OfType<string>().Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim())],
            Levels = [.. levels ?? []],
            // Aus JSON können auch null-Einträge kommen; die fallen weg wie leere.
            Sources = [.. (sources ?? []).OfType<string>().SelectMany(s => s.Split(',')).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())],
            EventIds = [.. eventIds ?? []],
            Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            MaxEvents = max ?? EventQueries.DefaultMaxEvents,
            FromUtc = fromUtc,
            ToUtc = toUtc,
        };
        if (query.Levels.Count == 0)
            query.Levels = [.. ProblemLevels];
        if (query.FromUtc is null && query.ToUtc is null)
            query.FromUtc = nowUtc.AddHours(-Math.Clamp(hours ?? DefaultHours, 1, 24 * 90));
        return query;
    }

    /// <summary>Prüft die Abfrage; null = in Ordnung, sonst die Meldung für den Benutzer.</summary>
    public string? Validate(EventQuery query)
    {
        if (query.Logs.Count > EventQueries.MaxLogs)
            return L["At most {0} event logs per query.", EventQueries.MaxLogs];
        if (query.Logs.FirstOrDefault(l => !EventQueries.IsValidLogName(l)) is { } log)
            return L["\"{0}\" is not a valid event log name.", log];
        if (query.Sources.Count > EventQueries.MaxSources)
            return L["At most {0} sources per query.", EventQueries.MaxSources];
        if (query.Sources.FirstOrDefault(s => !EventQueries.IsValidSource(s)) is { } source)
            return L["\"{0}\" is not a valid source name (quotation marks are not allowed).", source];
        if (query.EventIds.Count > EventQueries.MaxEventIds)
            return L["At most {0} event IDs per query.", EventQueries.MaxEventIds];
        if (query.EventIds.Any(id => id is < 0 or > ushort.MaxValue))
            return L["Event IDs are numbers from 0 to 65535."];
        if (query.Levels.Any(l => !Enum.IsDefined(l)))
            return L["Unknown level. Possible: Critical, Error, Warning, Information, Verbose."];
        if (query.FromUtc is { } from && query.ToUtc is { } to && from > to)
            return L["The start of the period is after its end."];
        if (query.Text?.Length > MaxTextLength)
            return L["The search text may have at most {0} characters.", MaxTextLength];
        return null;
    }

    /// <summary>Das Sicherheitsprotokoll zeigt Anmeldungen aller Benutzer: das dürfen nur Administratoren lesen.</summary>
    public static bool ReadsSecurityLog(EventQuery query) =>
        EventQueries.LogsOf(query).Any(l => string.Equals(l, EventQueries.SecurityLog, StringComparison.OrdinalIgnoreCase));

    /// <summary>Kurzfassung für das Protokoll und die Antworten, ohne Meldungstexte.</summary>
    /// <param name="withTime">false, wenn jeder Rechner seinen eigenen Zeitraum hat (Deployment).</param>
    public static string Describe(EventQuery query, bool withTime = true)
    {
        var parts = new List<string>
        {
            string.Join(", ", EventQueries.LogsOf(query)),
            query.Levels.Count == 0 ? "all levels" : string.Join(", ", query.Levels.Distinct().Order()),
        };
        if (withTime)
            parts.Add($"{Time(query.FromUtc)} – {Time(query.ToUtc)} UTC");
        if (query.Sources.Count > 0)
            parts.Add("source " + string.Join(", ", query.Sources));
        if (query.EventIds.Count > 0)
            parts.Add("IDs " + string.Join(", ", query.EventIds));
        if (query.Text is { } text)
            parts.Add($"text \"{text}\"");
        return string.Join(" · ", parts);

        static string Time(DateTime? value) => value?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "…";
    }

    /// <summary>Liefert immer ein Ergebnis; ist der Rechner nicht erreichbar, steht das in <see cref="EventLogOutcome.Error"/>.</summary>
    /// <exception cref="ArgumentException">Die Abfrage ist ungültig (<see cref="Validate"/>).</exception>
    public async Task<EventLogOutcome> QueryAsync(int computerId, EventQuery query, CancellationToken ct = default)
    {
        if (Validate(query) is { } invalid)
            throw new ArgumentException(invalid, nameof(query));
        query.MaxEvents = EventQueries.Limit(query.MaxEvents);
        // Zeiten aus der Datenbank kommen ohne Art zurück; als UTC gekennzeichnet nennen API und MCP sie mit "Z".
        query.FromUtc = AsUtc(query.FromUtc);
        query.ToUtc = AsUtc(query.ToUtc);
        var job = new JobManifest
        {
            Steps = [new JobStep { Name = L["Event logs"], Type = StepType.EventLog, TimeoutSeconds = StepTimeoutSeconds, EventQuery = query }],
        };
        var started = DateTime.UtcNow;
        var result = await jobs.RunAsync(computerId, job, null, ct);
        var seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1);
        if (result is { Success: true, Events: { } events })
            return new EventLogOutcome(computerId, true, null, events, query.FromUtc, query.ToUtc, seconds);
        var error = result.Error ?? result.Steps.FirstOrDefault(s => s.Error is not null)?.Error ?? L["The computer returned no events. Its runner or agent may be too old: update the agent."];
        return new EventLogOutcome(computerId, false, error, null, query.FromUtc, query.ToUtc, seconds);
    }

    private static DateTime? AsUtc(DateTime? time) => time switch
    {
        null => null,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
        { } other => DateTime.SpecifyKind(other, DateTimeKind.Utc),
    };

    /// <summary>Mehrere Rechner parallel, jeder mit seiner eigenen Abfrage (etwa dem Zeitraum seiner Installation).</summary>
    public async Task<List<EventLogOutcome>> QueryAsync(IReadOnlyList<(int ComputerId, EventQuery Query)> requests, CancellationToken ct = default)
    {
        if (requests.Count > MaxComputers)
            throw new ArgumentException(L["At most {0} computers per query.", MaxComputers]);
        if (requests.Select(r => Validate(r.Query)).FirstOrDefault(e => e is not null) is { } invalid)
            throw new ArgumentException(invalid);
        var outcomes = new EventLogOutcome[requests.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, requests.Count), new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct },
            async (i, token) => outcomes[i] = await QueryAsync(requests[i].ComputerId, requests[i].Query, token));
        return [.. outcomes];
    }

    /// <summary>
    /// Fasst gleiche Meldungen (Ebene, Quelle, ID) über alle Rechner zusammen: die verbreitetsten und schwersten zuerst.
    /// </summary>
    public static List<EventGroup> Group(IEnumerable<(string Computer, EventEntry Entry)> events) =>
        [.. events
            .GroupBy(e => (e.Entry.Level, Source: e.Entry.Source.ToUpperInvariant(), e.Entry.EventId))
            .Select(g =>
            {
                var ordered = g.OrderBy(e => e.Entry.TimeUtc).ToList();
                return new EventGroup(g.Key.Level, ordered[0].Entry.Source, g.Key.EventId, ordered.Count,
                    [.. ordered.Select(e => e.Computer).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
                    ordered[0].Entry.TimeUtc, ordered[^1].Entry.TimeUtc, ordered[0].Entry.Message,
                    ordered.Select(e => e.Entry.Message ?? "").Distinct().Count());
            })
            .OrderBy(g => g.Level)
            .ThenByDescending(g => g.Computers.Count)
            .ThenByDescending(g => g.Count)
            .ThenBy(g => g.Source, StringComparer.OrdinalIgnoreCase)];
}
