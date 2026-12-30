using Inventory.Core;
using Inventory.Data.Services;
using Inventory.Server.Services;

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
        // Das Bild zu einer Nummer ändert sich nie; "private", weil es nur Angemeldete sehen.
        http.Response.Headers.CacheControl = "private, max-age=86400";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(path, "image/jpeg");
    }
}
