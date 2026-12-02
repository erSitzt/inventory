using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Components.Shared;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Localization;

namespace Inventory.Server.Api;

/// <summary>
/// Protokolldateien: Quellen verwalten (Administratoren), Dateien auflisten, lesen und über Rechner durchsuchen (alle Rollen,
/// nur aus Quellen). Freie Pfade nur für Administratoren. Jeder Zugriff steht im Protokoll.
/// </summary>
public static class LogEndpoints
{
    public sealed record LogSourceDto(int Id, string Name, string? Description, IReadOnlyList<string> Paths, IReadOnlyList<CollectionRule> Rules, bool MatchAll,
        string? ErrorPattern, string? WarningPattern, int MaxReadMb, bool Enabled, string? BuiltInKey, DateTime ModifiedUtc);

    public sealed record LogSourceRequest(string Name, string? Description, string[] Paths, List<CollectionRule>? Rules = null, bool MatchAll = true,
        string? ErrorPattern = null, string? WarningPattern = null, int MaxReadMb = 5, bool Enabled = true);

    public sealed record LogTestRequest(int ComputerId, string[] Paths, string? ErrorPattern = null, string? WarningPattern = null);

    public sealed record LogSourceFilesDto(int? SourceId, string Name, IReadOnlyList<LogFileInfo> Files);

    public sealed record LogListDto(int ComputerId, string Computer, bool Success, string? Error, IReadOnlyList<LogSourceFilesDto> Sources, bool Truncated, IReadOnlyList<string> Warnings);

    /// <param name="Path">Nur für Administratoren: ein freier Pfad oder ein Muster (dann werden dessen Dateien aufgelistet).</param>
    public sealed record LogListRequest(string? Path = null);

    /// <param name="SourceId">Quelle der Datei; oder <paramref name="Path"/> (nur Administratoren).</param>
    public sealed record LogReadRequest(int? SourceId, string? File, string? Path = null, LogPart Part = LogPart.Tail, int? Lines = null);

    public sealed record LogReadDto(int ComputerId, string Computer, bool Success, string? Error, LogFileInfo? File, IReadOnlyList<LogLine> Lines, bool Truncated, IReadOnlyList<string> Warnings);

    /// <param name="Hours">Nur Dateien, die in den letzten Stunden geändert wurden; ohne Angabe alle.</param>
    public sealed record LogSearchRequest(int SourceId, string Pattern, int[]? ComputerIds = null, int? CollectionId = null, bool Regex = false, int? Hours = null,
        int Context = 2, int MaxHitsPerComputer = 100);

    public sealed record LogSearchComputerDto(int ComputerId, string Computer, bool Success, string? Error, int Hits, IReadOnlyList<LogFileInfo> Files, IReadOnlyList<LogLine> Lines, bool Truncated);

    public sealed record LogSearchDto(string Source, string Pattern, IReadOnlyList<LogLineGroup> Groups, IReadOnlyList<LogSearchComputerDto> Computers);

    public static IEndpointRouteBuilder MapLogEndpoints(this IEndpointRouteBuilder app)
    {
        var sources = app.MapGroup("/api/log-sources").WithTags("Log files").AddEndpointFilter(MapErrors);

        sources.MapGet("", async (LogSourceService service, CancellationToken ct) => (await service.ListAsync(ct)).Select(ToDto))
            .RequirePermission(Permissions.LogsRead)
            .WithSummary("Log sources").WithDescription("Which log files exist and for which computers (rules as for dynamic collections; none = all Windows computers). "
                + "Standard sources (builtInKey) come with Inventory and apply when the scan finds the matching service, role or agent.")
            .Produces<IEnumerable<LogSourceDto>>();

        sources.MapPost("", async (LogSourceRequest request, LogSourceService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var source = await service.SaveAsync(null, Input(request), http.User.Identity?.Name, ct);
            await audit.LogAsync(http.Actor(), "Log source created via API", source.Name, ct);
            return Results.Created($"/api/log-sources/{source.Id}", ToDto(source));
        }).RequirePermission(Permissions.LogSources).WithSummary("Create log source").WithDescription("Paths: one pattern each, with environment variables, * and ? in any segment, {User} for every user profile, {IisLogDirs} for the IIS site log folders.")
            .Produces<LogSourceDto>(201).Produces(400);

        sources.MapPut("{id:int}", async (int id, LogSourceRequest request, LogSourceService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var source = await service.SaveAsync(id, Input(request), http.User.Identity?.Name, ct);
            await audit.LogAsync(http.Actor(), "Log source changed via API", source.Name, ct);
            return Results.Ok(ToDto(source));
        }).RequirePermission(Permissions.LogSources).WithSummary("Change log source").Produces<LogSourceDto>().Produces(400).Produces(404);

        sources.MapDelete("{id:int}", async (int id, LogSourceService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var source = await service.GetAsync(id, ct) ?? throw new KeyNotFoundException($"Log source {id} not found.");
            await service.DeleteAsync(id, ct);
            await audit.LogAsync(http.Actor(), "Log source deleted via API", source.Name, ct);
            return Results.NoContent();
        }).RequirePermission(Permissions.LogSources).WithSummary("Delete log source").WithDescription("Standard sources cannot be deleted (400); switch them off with enabled = false.").Produces(204).Produces(400).Produces(404);

        sources.MapPost("{id:int}/reset", async (int id, LogSourceService service, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var source = await service.ResetAsync(id, http.User.Identity?.Name, ct);
            await audit.LogAsync(http.Actor(), "Log source reset via API", source.Name, ct);
            return Results.Ok(ToDto(source));
        }).RequirePermission(Permissions.LogSources).WithSummary("Reset standard log source").Produces<LogSourceDto>().Produces(400).Produces(404);

        sources.MapPost("test", async (LogTestRequest request, LogFileService files, ComputerService computers, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await ComputerScope.ForbiddenAsync(http, [request.ComputerId]) is { } forbidden)
                return forbidden;
            var computer = await computers.GetAsync(request.ComputerId, ct) ?? throw new KeyNotFoundException($"Computer {request.ComputerId} not found.");
            if (request.Paths.FirstOrDefault(p => !LogSourceService.IsValidPattern(p)) is { } invalid)
                throw new ArgumentException($"\"{invalid}\" is not a valid path.");
            await audit.LogAsync(http.Actor(), "Log source tested via API", $"{computer.Name}: {string.Join(", ", request.Paths)}", ct);
            var outcome = await files.TestAsync(computer.Id, request.Paths, request.ErrorPattern, request.WarningPattern, ct);
            return Results.Ok(ToListDto(computer.Name, outcome, [new LogSourceFilesDto(null, "test", outcome.Data?.Files ?? [])]));
        }).RequirePermission(Permissions.LogSources).WithSummary("Test log paths on a computer").WithDescription("Lists the files the (unsaved) paths find on the computer.").Produces<LogListDto>();

        var computersGroup = app.MapGroup("/api/computers").WithTags("Log files").AddEndpointFilter(MapErrors);

        computersGroup.MapPost("{id:int}/logs", async (int id, LogListRequest? request, LogFileService files, ComputerService computers, AuditService audit,
            IAuthorizationService authorization, HttpContext http, CancellationToken ct) =>
        {
            if (await ComputerScope.ForbiddenAsync(http, [id]) is { } forbidden)
                return forbidden;
            var computer = await computers.GetAsync(id, ct) ?? throw new KeyNotFoundException($"Computer {id} not found.");
            if (request?.Path is { Length: > 0 } path)
            {
                if (!await http.AllowsAsync(Permissions.LogsFree))
                    return Results.Problem("Your role may not read free paths (Settings > Permissions); read the files of log sources instead.", statusCode: StatusCodes.Status403Forbidden);
                await audit.LogAsync(http.Actor(), "Log files listed via API (ad hoc)", $"{computer.Name}: {path}", ct);
                var adHoc = await files.ListAdHocAsync(id, path, ct);
                return Results.Ok(ToListDto(computer.Name, adHoc, [new LogSourceFilesDto(null, path, adHoc.Data?.Files ?? [])]));
            }
            await audit.LogAsync(http.Actor(), "Log files listed via API", computer.Name, ct);
            var (applicable, outcome) = await files.ListAsync(id, ct);
            return Results.Ok(ToListDto(computer.Name, outcome, Group(applicable, outcome)));
        }).RequirePermission(Permissions.LogsRead).WithSummary("List log files")
            .WithDescription("Lists the files of all enabled log sources that apply to the computer, newest first, with error and warning lines in the end of the newest. "
                + "path (needs the function Read free paths, by default administrators): list the files of a free path or pattern instead. Logged.")
            .Produces<LogListDto>().Produces(403).Produces(404);

        computersGroup.MapPost("{id:int}/logs/read", async (int id, LogReadRequest request, LogFileService files, LogSourceService sources, ComputerService computers,
            AuditService audit, IAuthorizationService authorization, HttpContext http, CancellationToken ct) =>
        {
            if (await ComputerScope.ForbiddenAsync(http, [id]) is { } forbidden)
                return forbidden;
            var computer = await computers.GetAsync(id, ct) ?? throw new KeyNotFoundException($"Computer {id} not found.");
            var lines = request.Lines ?? LogQueries.DefaultLines;
            LogFilesOutcome outcome;
            if (request.SourceId is { } sourceId)
            {
                var source = await sources.GetAsync(sourceId, ct) ?? throw new KeyNotFoundException($"Log source {sourceId} not found.");
                if (string.IsNullOrWhiteSpace(request.File))
                    throw new ArgumentException("file is required");
                await audit.LogAsync(http.Actor(), "Log file read via API", $"{computer.Name}: {request.File}", ct);
                outcome = await files.ReadAsync(id, source, request.File, request.Part, lines, ct);
            }
            else if (request.Path is { Length: > 0 } path)
            {
                if (!await http.AllowsAsync(Permissions.LogsFree))
                    return Results.Problem("Your role may not read free paths (Settings > Permissions); read the files of log sources instead.", statusCode: StatusCodes.Status403Forbidden);
                await audit.LogAsync(http.Actor(), "Log file read via API (ad hoc)", $"{computer.Name}: {path}", ct);
                outcome = await files.ReadAdHocAsync(id, path, request.Part, lines, ct);
            }
            else
            {
                throw new ArgumentException("sourceId and file, or path, are required");
            }
            return Results.Ok(new LogReadDto(id, computer.Name, outcome.Success, outcome.Error, outcome.Data?.Files.FirstOrDefault(), outcome.Data?.Lines ?? [],
                outcome.Data?.Truncated ?? false, outcome.Data?.Warnings ?? []));
        }).RequirePermission(Permissions.LogsRead).WithSummary("Read a log file")
            .WithDescription("Reads the end (Tail), the start (Head) or all (up to the source's size limit) of a file of a log source; the file must match one of the source's paths. "
                + "path (needs the function Read free paths, by default administrators): any file. Logged.")
            .Produces<LogReadDto>().Produces(400).Produces(403).Produces(404);

        app.MapPost("/api/logs/search", async (LogSearchRequest request, LogFileService files, LogSourceService sources, ComputerService computers, CollectionService collections,
            AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var source = await sources.GetAsync(request.SourceId, ct) ?? throw new KeyNotFoundException($"Log source {request.SourceId} not found.");
            var ids = (request.ComputerIds ?? []).ToHashSet();
            if (request.CollectionId is { } collectionId)
                ids.UnionWith(await collections.GetMemberIdsAsync(collectionId, ct));
            if (ids.Count == 0)
                throw new ArgumentException("computerIds or collectionId is required");
            if (await ComputerScope.ForbiddenAsync(http, ids) is { } forbidden)
                return forbidden;
            var names = await computers.NamesAsync(ids, ct);
            var since = request.Hours is { } hours ? DateTime.UtcNow.AddHours(-Math.Clamp(hours, 1, 24 * 90)) : (DateTime?)null;
            await audit.LogAsync(http.Actor(), "Log files searched via API", $"{source.Name} on {ids.Count} computers: {request.Pattern}", ct);
            var outcomes = await files.SearchAsync([.. ids.Select(i => (i, since))], source, request.Pattern, request.Regex, LogQueries.LimitContext(request.Context),
                Math.Clamp(request.MaxHitsPerComputer, 1, LogQueries.MaxHits), ct: ct);
            return Results.Ok(ToSearchDto(source.Name, request.Pattern, outcomes, names));
        }).AddEndpointFilter(MapErrors).RequirePermission(Permissions.LogsRead).WithTags("Log files").WithSummary("Search log files on several computers")
            .WithDescription("Searches the files of one log source on the given computers (at most 50) in parallel; returns equal lines grouped across computers and the hits "
                + "with context per computer. Computers the source does not apply to are reported with an error. Logged.")
            .Produces<LogSearchDto>().Produces(400).Produces(403).Produces(404);

        return app;
    }

    internal static LogSourceDto ToDto(LogSource s) =>
        new(s.Id, s.Name, s.Description, s.Paths, s.Rules, s.MatchAll, s.ErrorPattern, s.WarningPattern, s.MaxReadMb, s.Enabled, s.BuiltInKey, DeploymentTimeline.Utc(s.ModifiedUtc));

    internal static LogSearchDto ToSearchDto(string source, string pattern, List<LogFilesOutcome> outcomes, IReadOnlyDictionary<int, string> names)
    {
        string Name(int id) => names.TryGetValue(id, out var name) ? name : $"#{id}";
        var groups = LogFileService.Group(outcomes.SelectMany(o => (o.Data?.Lines ?? []).Select(l => (Name(o.ComputerId), l))));
        return new LogSearchDto(source, pattern, groups, [.. outcomes.Select(o => new LogSearchComputerDto(o.ComputerId, Name(o.ComputerId), o.Success, o.Error,
            o.Data?.Lines.Count(l => l.Hit) ?? 0, o.Data?.Files ?? [], o.Data?.Lines ?? [], o.Data?.Truncated ?? false))]);
    }

    private static List<LogSourceFilesDto> Group(List<LogSource> sources, LogFilesOutcome outcome) =>
        [.. sources.Select(s => new LogSourceFilesDto(s.Id, s.Name, [.. (outcome.Data?.Files ?? []).Where(f => f.Source == s.Id.ToString())]))];

    private static LogListDto ToListDto(string computer, LogFilesOutcome outcome, List<LogSourceFilesDto> sources) =>
        new(outcome.ComputerId, computer, outcome.Success, outcome.Error, sources, outcome.Data?.Truncated ?? false, outcome.Data?.Warnings ?? []);

    private static LogSourceInput Input(LogSourceRequest r) =>
        new(r.Name, r.Description, r.Paths ?? [], r.Rules ?? [], r.MatchAll, r.ErrorPattern, r.WarningPattern, r.MaxReadMb, r.Enabled);

    private static async ValueTask<object?> MapErrors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
