using Inventory.Core;
using Inventory.Data.Services;
using Inventory.Server.Services;

namespace Inventory.Server.Api;

public static class SearchEndpoints
{
    public static void MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/search", async (string? q, string? types, int? limit, GlobalSearch search, HttpContext http, CancellationToken ct) =>
            {
                List<SearchKind>? kinds = null;
                if (!string.IsNullOrWhiteSpace(types))
                {
                    kinds = [];
                    foreach (var name in types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (!Enum.TryParse<SearchKind>(name, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
                            return Results.Problem($"Unknown type '{name}'. Known: {string.Join(", ", Enum.GetNames<SearchKind>().Select(JsonName))}.", statusCode: 400);
                        kinds.Add(kind);
                    }
                }
                var groups = await search.SearchAsync(http.User, PermissionChannel.Api, q, kinds, Math.Clamp(limit ?? 20, 1, 200), ct);
                return Results.Ok(groups.Select(g => new SearchGroupDto(JsonName(g.Kind.ToString()), g.Total,
                    [.. g.Hits.Select(h => new SearchHitDto(h.Id, h.Title, h.Subtitle, h.Href, h.Match, h.Utc))])));
            })
            .WithTags("Search").WithSummary("Search everything")
            .WithDescription("The global search of the web interface: computers (same fields as the computer list search), devices, subnets (also by an IP inside), "
                + "software, pending updates, packages, deployments, collections, reports, schedules, licences, virtual hosts and log sources. "
                + $"q needs at least {SearchService.MinLength} characters; several words must all match, * is a wildcard for the whole value. "
                + "types: comma-separated list such as computer,subnet (default all). limit: hits per type (default 20, max 200); total has the full count. "
                + "href is the path of the page in the web interface, relative to the server address. Log sources only for callers allowed to manage them.")
            .Produces<List<SearchGroupDto>>();
    }

    /// <summary>"VirtualHost" → "virtualHost", wie die Arten auch im JSON heißen.</summary>
    private static string JsonName(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    public sealed record SearchGroupDto(string Type, int Total, List<SearchHitDto> Hits);

    public sealed record SearchHitDto(int? Id, string Title, string? Subtitle, string Href, string? Match, DateTime? Utc);
}
