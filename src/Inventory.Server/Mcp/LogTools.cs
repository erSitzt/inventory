using Inventory.Core;
using System.ComponentModel;
using System.Text;
using Inventory.Contracts;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Components.Shared;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Inventory.Server.Mcp;

/// <summary>
/// Protokolldateien für KI-Assistenten, für jede Rolle: nur Dateien aus Protokollquellen, auch mit Administrator-Token. Freie
/// Pfade gibt es hier bewusst nicht: ein Assistent soll sich nicht durch einen manipulierten Text zu beliebigen Dateien lenken lassen.
/// </summary>
[McpServerToolType]
public sealed class LogTools(McpCaller caller, LogSourceService sources, LogFileService files, CollectionService collections, DeploymentService deployments)
{
    /// <summary>Antworten mit Zeilen werden auf so viele Zeichen gekürzt; mehr liest kein Modell sinnvoll.</summary>
    public const int MaxTextLength = 64 * 1024;
    public const int MaxSearchComputers = 20;

    [McpPermission(Permissions.LogsRead)]
    [McpServerTool(Name = "list_log_sources", Title = "List log sources", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The log sources: named sets of log file paths (e.g. IIS, SQL Server, Intune Management Extension, or third-party software set up by an administrator) "
        + "and for which computers they apply. Only files of these sources can be read.")]
    public async Task<object> ListLogSources(CancellationToken ct = default) =>
        (await sources.ListAsync(ct)).Where(s => s.Enabled).Select(s => new { s.Id, s.Name, s.Description, s.Paths, appliesTo = AppliesTo(s) });

    [McpPermission(Permissions.LogsRead)]
    [McpServerTool(Name = "list_logs", Title = "List log files of a computer", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lists the log files of all log sources that apply to the computer (reads the computer now, seconds), newest first, with the number of error "
        + "and warning lines in the end of the newest files. Use read_log or search_logs next.")]
    public async Task<object> ListLogs([Description("Computer name or id.")] string computer, CancellationToken ct = default)
    {
        var target = await caller.ComputerAsync(computer, ct);
        await caller.RequireScopeAsync([target.Id], ct);
        await caller.LogAsync("Log files listed via MCP", target.Name, ct);
        var (applicable, outcome) = await files.ListAsync(target.Id, ct);
        return new
        {
            computer = target.Name,
            outcome.Success,
            outcome.Error,
            sources = applicable.Select(s => new
            {
                source = s.Name,
                files = (outcome.Data?.Files ?? []).Where(f => f.Source == s.Id.ToString())
                    .Select(f => new { f.Path, sizeKb = f.Size / 1024, modifiedUtc = DeploymentTimeline.Utc(f.ModifiedUtc), errors = f.Errors, warnings = f.WarningLines }),
            }),
            warnings = outcome.Data?.Warnings is { Count: > 0 } w ? w : null,
            truncated = outcome.Data?.Truncated == true ? true : (bool?)null,
        };
    }

    [McpPermission(Permissions.LogsRead)]
    [McpServerTool(Name = "read_log", Title = "Read a log file", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Reads a log file of a log source on the computer: the end (default), the start or all of it. With filter only the matching lines with context. "
        + "The file must be one of list_logs. Lines come as '<line number>: <text>'.")]
    public async Task<object> ReadLog(
        [Description("Computer name or id.")] string computer,
        [Description("Log source name or id (see list_logs).")] string source,
        [Description("Full path of the file, as list_logs returns it.")] string file,
        [Description("Tail (end, default), Head (start) or All.")] LogPart part = LogPart.Tail,
        [Description("How many lines (default 200, at most 5000).")] int lines = 200,
        [Description("Only lines containing this text (case-insensitive), or a regex with regex = true.")] string? filter = null,
        [Description("filter is a regular expression.")] bool regex = false,
        [Description("Lines of context around each match of filter (default 2).")] int context = 2,
        CancellationToken ct = default)
    {
        var target = await caller.ComputerAsync(computer, ct);
        await caller.RequireScopeAsync([target.Id], ct);
        var logSource = await SourceAsync(source, ct);
        await caller.LogAsync("Log file read via MCP", $"{target.Name}: {file}", ct);
        try
        {
            if (!string.IsNullOrWhiteSpace(filter))
            {
                var found = (await files.SearchAsync([(target.Id, null)], logSource, filter, regex, LogQueries.LimitContext(context), LogQueries.LimitHits(lines), file, ct))[0];
                return Lines(target.Name, file, found);
            }
            return Lines(target.Name, file, await files.ReadAsync(target.Id, logSource, file, part, LogQueries.LimitLines(lines), ct));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new McpException(ex.Message);
        }
    }

    [McpPermission(Permissions.LogsRead)]
    [McpServerTool(Name = "search_logs", Title = "Search log files on computers", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Searches the files of one log source on several computers at once (reads them now): either computers, a collection or a deployment (its started target "
        + "computers, only files changed since 5 minutes before their installation). Returns equal lines grouped across computers (numbers, paths and quoted text "
        + "blanked out) and the hits with context per computer.")]
    public async Task<object> SearchLogs(
        [Description("Log source name or id (see list_log_sources).")] string source,
        [Description("Text to search for (case-insensitive), or a regex with regex = true, e.g. 'ERROR|FATAL'.")] string pattern,
        [Description("Computer names or ids (at most 20).")] string[]? computers = null,
        [Description("Collection name or id; its members (at most 20).")] string? collection = null,
        [Description("Deployment id: its started target computers.")] int? deployment = null,
        [Description("pattern is a regular expression.")] bool regex = false,
        [Description("Only files changed in the last n hours; ignored with deployment.")] int? hours = null,
        [Description("Lines of context around each hit (default 2).")] int context = 2,
        [Description("At most this many hits per computer (default 50).")] int maxHitsPerComputer = 50,
        CancellationToken ct = default)
    {
        var logSource = await SourceAsync(source, ct);
        var given = new[] { computers is { Length: > 0 }, collection is not null, deployment is not null }.Count(x => x);
        if (given != 1)
            throw new McpException("Give exactly one of computers, collection or deployment.");
        var since = hours is { } h ? DateTime.UtcNow.AddHours(-Math.Clamp(h, 1, 24 * 90)) : (DateTime?)null;
        var targets = new List<(int Id, string Name, DateTime? Since)>();
        if (deployment is { } deploymentId)
        {
            var found = await deployments.GetAsync(deploymentId, ct) ?? throw new McpException($"Deployment {deploymentId} not found.");
            await caller.RequireScopeAsync(found.Targets.Where(t => t.ComputerId is not null).Select(t => t.ComputerId!.Value), ct);
            foreach (var t in found.Targets.Where(t => t.ComputerId is not null && t.StartedUtc is not null))
                targets.Add((t.ComputerId!.Value, t.ComputerName, DeploymentTimeline.Of(t, DateTime.UtcNow).StartUtc - OperatorTools.DeploymentMargin));
        }
        else if (collection is not null)
        {
            var match = McpCaller.Pick(await collections.ListAsync(ct), collection, s => s.Collection.Id, s => s.Collection.Name, "collection");
            var members = await collections.GetMemberIdsAsync(match.Collection.Id, ct);
            foreach (var c in await caller.ComputersAsync([.. members.Select(m => m.ToString())], ct))
                targets.Add((c.Id, c.Name, since));
        }
        else
        {
            foreach (var c in await caller.ComputersAsync(computers!, ct))
                targets.Add((c.Id, c.Name, since));
        }
        if (targets.Count > MaxSearchComputers)
            throw new McpException($"{targets.Count} computers; at most {MaxSearchComputers} per call. Name the computers or use a smaller collection.");
        await caller.RequireScopeAsync(targets.Select(t => t.Id), ct);
        await caller.LogAsync("Log files searched via MCP", $"{logSource.Name} on {string.Join(", ", targets.Select(t => t.Name))}: {pattern}", ct);
        List<LogFilesOutcome> outcomes;
        try
        {
            outcomes = await files.SearchAsync([.. targets.Select(t => (t.Id, t.Since))], logSource, pattern, regex, LogQueries.LimitContext(context),
                Math.Clamp(maxHitsPerComputer, 1, LogQueries.MaxHits), ct: ct);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new McpException(ex.Message);
        }
        var names = targets.ToDictionary(t => t.Id, t => t.Name);
        var groups = LogFileService.Group(outcomes.SelectMany(o => (o.Data?.Lines ?? []).Select(l => (names[o.ComputerId], l))));
        var budget = MaxTextLength;
        return new
        {
            source = logSource.Name,
            pattern,
            groups = groups.Take(30).Select(g => new { g.Pattern, g.Count, g.Computers }),
            computers = outcomes.Select(o => new
            {
                computer = names[o.ComputerId],
                o.Success,
                o.Error,
                hits = o.Data?.Lines.Count(l => l.Hit),
                lines = o.Data is { Lines.Count: > 0 } data ? Text(data.Lines, ref budget, withFile: true) : null,
                truncated = o.Data?.Truncated == true ? true : (bool?)null,
            }).ToList(),
        };
    }

    private async Task<LogSource> SourceAsync(string source, CancellationToken ct)
    {
        var found = McpCaller.Pick((await sources.ListAsync(ct)).Where(s => s.Enabled), source, s => s.Id, s => s.Name, "log source");
        return found;
    }

    private static object Lines(string computer, string file, LogFilesOutcome outcome)
    {
        if (!outcome.Success)
            return new { computer, file, outcome.Success, outcome.Error };
        var budget = MaxTextLength;
        var info = outcome.Data!.Files.FirstOrDefault();
        return new
        {
            computer,
            file,
            encoding = info?.Encoding,
            sizeKb = info is null ? (long?)null : info.Size / 1024,
            truncated = outcome.Data.Truncated,
            lines = Text(outcome.Data.Lines, ref budget, withFile: false),
            warnings = outcome.Data.Warnings is { Count: > 0 } w ? w : null,
        };
    }

    /// <summary>Zeilen als "&lt;Nummer&gt;: &lt;Text&gt;" (Treffer mit "&gt;"), bis das Budget an Zeichen aufgebraucht ist.</summary>
    private static string Text(IEnumerable<LogLine> lines, ref int budget, bool withFile)
    {
        var text = new StringBuilder();
        string? file = null;
        foreach (var line in lines)
        {
            if (withFile && line.File != file)
            {
                file = line.File;
                text.Append("== ").Append(file).Append('\n');
            }
            var entry = $"{(line.Hit ? ">" : " ")}{line.Number?.ToString() ?? "?"}: {line.Text}\n";
            if (entry.Length > budget)
            {
                text.Append("… (cut, ask for fewer lines or a narrower filter)\n");
                budget = 0;
                break;
            }
            text.Append(entry);
            budget -= entry.Length;
        }
        return text.ToString();
    }

    private static string AppliesTo(LogSource source) =>
        source.Rules.Count == 0 ? "all Windows computers"
            : string.Join(source.MatchAll ? " and " : " or ", source.Rules.Select(r => $"{r.Field} {r.Operator} {r.Value}"));
}
