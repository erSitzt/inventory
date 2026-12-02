using Inventory.Core;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Authorization;

namespace Inventory.Server.Api;

internal static class RoleConventions
{
    /// <summary>
    /// Ändernde Aufrufe (alles außer GET) einer Gruppe verlangen diese Funktion, sofern der Endpunkt keine eigene nennt
    /// (<see cref="RequirePermission{TBuilder}"/>). So kann kein neuer schreibender Endpunkt versehentlich ohne Prüfung entstehen.
    /// </summary>
    public static RouteGroupBuilder WritesRequire(this RouteGroupBuilder group, string permission)
    {
        ((IEndpointConventionBuilder)group).Finally(endpoint =>
        {
            var methods = endpoint.Metadata.OfType<IHttpMethodMetadata>().SelectMany(m => m.HttpMethods);
            if (methods.Any(method => !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) && !endpoint.Metadata.OfType<PermissionMetadata>().Any())
                AddPermission(endpoint, permission);
        });
        return group;
    }

    /// <summary>
    /// Für alle Endpunkte unter /api ohne eigene Regel: lesende verlangen „Inventar lesen“. Läuft zuletzt, nachdem
    /// Gruppen und Endpunkte ihre Regeln gesetzt haben.
    /// </summary>
    public static TBuilder ReadsRequireInventory<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.Finally(endpoint =>
        {
            if (endpoint is not RouteEndpointBuilder { RoutePattern.RawText: { } route } || !route.TrimStart('/').StartsWith("api/", StringComparison.OrdinalIgnoreCase))
                return;
            if (endpoint.Metadata.OfType<PermissionMetadata>().Any() || endpoint.Metadata.OfType<IAuthorizeData>().Any() || endpoint.Metadata.OfType<IAllowAnonymous>().Any())
                return;
            var methods = endpoint.Metadata.OfType<IHttpMethodMetadata>().SelectMany(m => m.HttpMethods).ToList();
            if (methods.Count > 0 && methods.All(method => HttpMethods.IsGet(method) || HttpMethods.IsHead(method)))
                AddPermission(endpoint, Core.Permissions.InventoryRead);
        });
        return builder;
    }

    /// <summary>Der Endpunkt verlangt diese Funktion über den Weg API (Seite „Berechtigungen“).</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder
    {
        builder.Add(endpoint => AddPermission(endpoint, permission));
        return builder;
    }

    /// <summary>
    /// Der Endpunkt prüft die Funktion selbst, weil sie vom Inhalt abhängt (z. B. Dateien für Pakete eines KI-Assistenten).
    /// Angemeldet sein muss der Aufrufer trotzdem; die Markierung dient dem Wächtertest und der Übersicht.
    /// </summary>
    public static TBuilder RequirePermissionInHandler<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder
    {
        builder.Add(endpoint => endpoint.Metadata.Add(new PermissionMetadata(permission, CheckedInHandler: true)));
        return builder.RequireAuthorization(AccessControl.ViewerPolicy);
    }

    /// <summary>Wie <see cref="WritesRequire"/>, aber fest bei den Administratoren (Einstellungen).</summary>
    public static RouteGroupBuilder WritesRequireAdmin(this RouteGroupBuilder group)
    {
        ((IEndpointConventionBuilder)group).Finally(endpoint =>
        {
            var methods = endpoint.Metadata.OfType<IHttpMethodMetadata>().SelectMany(m => m.HttpMethods);
            if (methods.Any(method => !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)))
                endpoint.Metadata.Add(new AuthorizeAttribute(AccessControl.AdminPolicy));
        });
        return group;
    }

    private static void AddPermission(EndpointBuilder endpoint, string permission)
    {
        endpoint.Metadata.Add(new PermissionMetadata(permission));
        endpoint.Metadata.Add(new AuthorizeAttribute(PermissionPolicies.Api(permission)));
    }

    /// <summary>Fest bei den Administratoren (Zugangsdaten, Tokens, Einstellungen, Plugins …); nicht einstellbar.</summary>
    public static TBuilder RequireAdmin<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(AccessControl.AdminPolicy);
}
