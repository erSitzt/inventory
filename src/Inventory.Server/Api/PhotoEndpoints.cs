using Inventory.Core;
using Inventory.Data.Services;
using Inventory.Server.Services;
using Microsoft.Net.Http.Headers;

namespace Inventory.Server.Api;

public static class PhotoEndpoints
{
    public static string ImageUrl(int id) => $"photos/{id}/image";
    public static string ThumbnailUrl(int id) => $"photos/{id}/thumbnail";

    /// <summary>Die Bilder für die Oberfläche; wer das Inventar sieht, sieht auch die Fotos.</summary>
    public static IEndpointRouteBuilder MapPhotoEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/photos/{id:int}/image", (int id, PhotoService photos, HttpContext http, CancellationToken ct) => SendAsync(id, false, photos, http, ct))
            .RequireAuthorization(PermissionPolicies.Ui(Permissions.InventoryRead)).ExcludeFromDescription();
        app.MapGet("/photos/{id:int}/thumbnail", (int id, PhotoService photos, HttpContext http, CancellationToken ct) => SendAsync(id, true, photos, http, ct))
            .RequireAuthorization(PermissionPolicies.Ui(Permissions.InventoryRead)).ExcludeFromDescription();
        return app;
    }

    private static async Task<IResult> SendAsync(int id, bool thumbnail, PhotoService photos, HttpContext http, CancellationToken ct)
    {
        if (await photos.FileAsync(id, thumbnail, ct) is not { } path)
            return Results.NotFound();
        // Der Browser fragt jedes Mal nach: Nach dem Abmelden oder ohne Berechtigung zeigt er nichts aus seinem Speicher. Der
        // Dateiname ist die Prüfsumme des Inhalts; unverändert kostet die Nachfrage nur ein 304.
        http.Response.Headers.CacheControl = "private, no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(path, "image/jpeg", entityTag: new EntityTagHeaderValue($"\"{Path.GetFileNameWithoutExtension(path)}\""));
    }
}
