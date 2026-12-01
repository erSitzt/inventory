using System.Text.RegularExpressions;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <param name="Data">Nur bei Erfolg gesetzt.</param>
public sealed record LogFilesOutcome(int ComputerId, bool Success, string? Error, LogData? Data, double Seconds);

/// <summary>Gleiche Zeilen über mehrere Rechner, mit Zahlen, Pfaden und Text in Anführungszeichen ausgeblendet.</summary>
public sealed record LogLineGroup(string Pattern, string Sample, int Count, IReadOnlyList<string> Computers);

/// <summary>
/// Liest Protokolldateien auf Rechnern: auflisten, eine Datei lesen, über viele Rechner suchen. Je Aufruf ein Job mit einem
/// <see cref="StepType.LogFiles"/>-Schritt über den üblichen Weg; gespeichert wird nichts. Gelesen wird nur, was zu den Mustern
/// einer Quelle passt (oder, nur für Administratoren, zu einem freien Pfad); das prüft auch der Runner.
/// </summary>
public sealed class LogFileService(RemoteJobService jobs, LogSourceService sources, IStringLocalizer<SharedResource>? localizer = null)
{
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;

    public const int MaxComputers = 50;
    public const int MaxParallel = 8;
    public const int StepTimeoutSeconds = 180;
    public const int MaxPatternLength = 500;
    /// <summary>Freie Pfade lesen höchstens so viel wie die größte Quelle.</summary>
    public const int AdHocMaxReadMb = LogSourceService.MaxReadMbLimit;

    /// <summary>Alle Quellen, die für den Rechner gelten, in einem Job; die Dateien tragen die Kennung ihrer Quelle als Schlüssel.</summary>
    public async Task<(List<LogSource> Sources, LogFilesOutcome Outcome)> ListAsync(int computerId, CancellationToken ct = default)
    {
        var applicable = await sources.ForComputerAsync(computerId, ct);
        if (applicable.Count == 0)
            return (applicable, new LogFilesOutcome(computerId, true, null, new LogData(), 0));
        var query = new LogQuery
        {
            Action = LogAction.List,
            Sources = [.. applicable.Select(s => new LogSourcePaths { Key = s.Id.ToString(), Paths = [.. s.Paths], ErrorPattern = s.ErrorPattern, WarningPattern = s.WarningPattern })],
        };
        return (applicable, await RunAsync(computerId, query, ct));
    }

    /// <summary>Dateien zu noch nicht gespeicherten Mustern (Quelle bearbeiten → "Auf Rechner testen"); nur für Administratoren.</summary>
    public Task<LogFilesOutcome> TestAsync(int computerId, IReadOnlyList<string> paths, string? errorPattern, string? warningPattern, CancellationToken ct = default) =>
        RunAsync(computerId, new LogQuery { Action = LogAction.List, Paths = [.. paths], ErrorPattern = errorPattern, WarningPattern = warningPattern }, ct);

    /// <summary>Eine Datei einer Quelle lesen, die für den Rechner gilt.</summary>
    /// <exception cref="InvalidOperationException">Die Quelle ist abgeschaltet oder gilt nicht für diesen Rechner.</exception>
    public async Task<LogFilesOutcome> ReadAsync(int computerId, LogSource source, string file, LogPart part, int lines, CancellationToken ct = default)
    {
        source = await CurrentAsync(source, ct);
        await RequireApplicableAsync(computerId, source, ct);
        return await RunAsync(computerId, new LogQuery
        {
            Action = LogAction.Read, Paths = [.. source.Paths], File = file, Part = part, Lines = lines, MaxBytes = source.MaxReadMb * 1024L * 1024,
        }, ct);
    }

    /// <summary>
    /// Eine Datei über einen freien Pfad lesen; nur für Administratoren (das prüfen die Aufrufer). Der Pfad ist zugleich das
    /// einzige Muster, also liest der Runner nur genau diese Datei bzw. was zu diesem Muster passt.
    /// </summary>
    public Task<LogFilesOutcome> ReadAdHocAsync(int computerId, string path, LogPart part, int lines, CancellationToken ct = default)
    {
        if (!LogSourceService.IsValidPattern(path))
            throw new ArgumentException(L["\"{0}\" is not a valid path. It must start with a drive, \\\\server, an environment variable such as %ProgramData%, {{User}} or {{IisLogDirs}}, and may not contain \"..\".", path]);
        return RunAsync(computerId, new LogQuery
        {
            Action = LogAction.Read, Paths = [path.Trim()], File = path.Trim(), Part = part, Lines = lines, MaxBytes = AdHocMaxReadMb * 1024L * 1024,
        }, ct);
    }

    /// <summary>Dateien zu einem freien Muster auflisten, z. B. einem Ordner mit *.log; nur für Administratoren.</summary>
    public Task<LogFilesOutcome> ListAdHocAsync(int computerId, string pattern, CancellationToken ct = default)
    {
        if (!LogSourceService.IsValidPattern(pattern))
            throw new ArgumentException(L["\"{0}\" is not a valid path. It must start with a drive, \\\\server, an environment variable such as %ProgramData%, {{User}} or {{IisLogDirs}}, and may not contain \"..\".", pattern]);
        return RunAsync(computerId, new LogQuery { Action = LogAction.List, Paths = [pattern.Trim()] }, ct);
    }

    /// <summary>Prüft Suchbegriff und Regex; null = in Ordnung.</summary>
    public string? ValidatePattern(string? pattern, bool isRegex)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return L["Enter what to search for."];
        if (pattern.Length > MaxPatternLength)
            return L["The search may have at most {0} characters.", MaxPatternLength];
        return isRegex && !LogSourceService.IsValidRegex(pattern) ? L["\"{0}\" is not a valid regular expression.", pattern] : null;
    }

    /// <summary>
    /// Sucht in den Dateien einer Quelle auf mehreren Rechnern, jeder mit eigenem Zeitpunkt "Dateien geändert seit" (etwa dem
    /// Start seiner Installation). Rechner, für die die Quelle nicht gilt, werden übersprungen.
    /// </summary>
    public async Task<List<LogFilesOutcome>> SearchAsync(IReadOnlyList<(int ComputerId, DateTime? ModifiedSinceUtc)> targets, LogSource source, string pattern, bool isRegex,
        int context, int maxHitsPerComputer, string? file = null, CancellationToken ct = default)
    {
        if (ValidatePattern(pattern, isRegex) is { } invalid)
            throw new ArgumentException(invalid);
        if (targets.Count > MaxComputers)
            throw new ArgumentException(L["At most {0} computers per search.", MaxComputers]);
        source = await CurrentAsync(source, ct);
        if (!source.Enabled)
            throw new InvalidOperationException(L["The log source \"{0}\" is switched off.", source.Name]);
        var applies = await sources.ComputersAsync(source, ct);
        var outcomes = new LogFilesOutcome[targets.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, targets.Count), new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct }, async (i, token) =>
        {
            var (computerId, since) = targets[i];
            outcomes[i] = !applies.Contains(computerId)
                ? new LogFilesOutcome(computerId, false, L["The log source \"{0}\" does not apply to this computer.", source.Name], null, 0)
                : await RunAsync(computerId, new LogQuery
                {
                    Action = LogAction.Search, Paths = [.. source.Paths], File = file, Pattern = pattern, IsRegex = isRegex, Context = context,
                    MaxHits = maxHitsPerComputer, ModifiedSinceUtc = since,
                }, token);
        });
        return [.. outcomes];
    }

    /// <summary>
    /// Fasst gleiche Trefferzeilen zusammen: Zahlen, Pfade, GUIDs und Text in Anführungszeichen werden ausgeblendet, so werden
    /// "Zeitüberschreitung nach 10 s" auf zwei Rechnern zu einer Gruppe. Die verbreitetsten zuerst.
    /// </summary>
    public static List<LogLineGroup> Group(IEnumerable<(string Computer, LogLine Line)> hits) =>
        [.. hits.Where(h => h.Line.Hit)
            .GroupBy(h => Normalize(h.Line.Text))
            .Select(g => new LogLineGroup(g.Key, g.First().Line.Text, g.Count(),
                [.. g.Select(h => h.Computer).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)]))
            .OrderByDescending(g => g.Computers.Count)
            .ThenByDescending(g => g.Count)
            .ThenBy(g => g.Pattern, StringComparer.Ordinal)];

    public static string Normalize(string line)
    {
        // Der Zeitstempel vorne unterscheidet jede Zeile und sagt nichts über die Meldung.
        var text = Regex.Replace(line, @"^\W*\d{2,4}[-./]\d{1,2}[-./]\d{1,4}[ T]?\d{1,2}:\d{2}(:\d{2})?([.,:]\d+)?(Z|[+-]\d{2}:?\d{2})?\s*", "");
        text = Regex.Replace(text, @"\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?", "<guid>");
        text = Regex.Replace(text, "\"[^\"]*\"|'[^']*'", "\"…\"");
        text = Regex.Replace(text, @"(?:[A-Za-z]:\\|\\\\)[^\s""']*", "<path>");
        text = Regex.Replace(text, @"0x[0-9a-fA-F]+|\d+", "n");
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    /// <summary>
    /// Die Quelle, wie sie jetzt gespeichert ist: Eine Seite hält sie womöglich seit dem Laden; hat ein Administrator Pfade oder
    /// Grenzen inzwischen geändert, gelten die neuen.
    /// </summary>
    private async Task<LogSource> CurrentAsync(LogSource source, CancellationToken ct) =>
        await sources.GetAsync(source.Id, ct) ?? throw new InvalidOperationException(L["The log source \"{0}\" no longer exists.", source.Name]);

    private async Task RequireApplicableAsync(int computerId, LogSource source, CancellationToken ct)
    {
        if (!source.Enabled)
            throw new InvalidOperationException(L["The log source \"{0}\" is switched off.", source.Name]);
        if (!(await sources.ForComputerAsync(computerId, ct)).Any(s => s.Id == source.Id))
            throw new InvalidOperationException(L["The log source \"{0}\" does not apply to this computer.", source.Name]);
    }

    private async Task<LogFilesOutcome> RunAsync(int computerId, LogQuery query, CancellationToken ct)
    {
        var job = new JobManifest
        {
            Steps = [new JobStep { Name = L["Log files"], Type = StepType.LogFiles, TimeoutSeconds = StepTimeoutSeconds, LogQuery = query }],
        };
        var started = DateTime.UtcNow;
        var result = await jobs.RunAsync(computerId, job, null, ct);
        var seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1);
        if (result is { Success: true, Logs: { } logs })
            return new LogFilesOutcome(computerId, true, null, logs, seconds);
        var error = result.Error ?? result.Steps.FirstOrDefault(s => s.Error is not null)?.Error
            ?? L["The computer returned no log data. Its runner or agent may be too old: update the agent."];
        return new LogFilesOutcome(computerId, false, error, null, seconds);
    }
}
