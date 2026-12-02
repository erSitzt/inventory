using System.Security.Claims;
using Inventory.Core;
using Inventory.Data.Services;
using Microsoft.AspNetCore.Authorization;

namespace Inventory.Server.Services;

/// <summary>
/// Die globale Suche für einen Benutzer: nur die Arten, deren Seiten er über diesen Weg (Oberfläche oder API) sehen darf.
/// Rechner zeigt sie wie die Rechnerliste alle; Bereiche von Operatoren beschränken nur Aktionen.
/// </summary>
public sealed class GlobalSearch(SearchService search, IAuthorizationService authorization)
{
    /// <summary>Arten, die eine eigene Funktion verlangen (Seite „Berechtigungen“); alle anderen sieht jeder mit Leserecht.</summary>
    private static readonly Dictionary<SearchKind, string> Required = new()
    {
        [SearchKind.LogSource] = Permissions.LogSources,
    };

    public async Task<List<SearchKind>> KindsAsync(ClaimsPrincipal user, PermissionChannel channel)
    {
        var kinds = new List<SearchKind>();
        foreach (var kind in Enum.GetValues<SearchKind>())
            if (!Required.TryGetValue(kind, out var key) || (await authorization.AuthorizeAsync(user, PermissionPolicies.Name(channel, key))).Succeeded)
                kinds.Add(kind);
        return kinds;
    }

    /// <param name="kinds">Nur diese Arten (soweit erlaubt); null = alle erlaubten.</param>
    /// <param name="maxAge">Siehe <see cref="SearchService.SearchAsync"/>: für die Suche beim Tippen.</param>
    public async Task<List<SearchGroup>> SearchAsync(ClaimsPrincipal user, PermissionChannel channel, string? query, IReadOnlyCollection<SearchKind>? kinds = null,
        int perKind = 5, TimeSpan? maxAge = null, CancellationToken ct = default)
    {
        var allowed = await KindsAsync(user, channel);
        return await search.SearchAsync(query, kinds is null ? allowed : [.. allowed.Where(kinds.Contains)], perKind, maxAge, ct);
    }
}
