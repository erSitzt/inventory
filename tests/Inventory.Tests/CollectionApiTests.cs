using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Inventory.Core.Model;

namespace Inventory.Tests;

/// <summary>parentId der Sammlungen über die REST-API: anlegen, verschieben, Kreise und unbekannte Parents, Löschen.</summary>
public sealed class CollectionApiTests(McpTests.App app) : IClassFixture<McpTests.App>
{
    private async Task<HttpClient> HttpAsync()
    {
        var http = app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", await app.TokenAsync(AccessRole.Admin));
        return http;
    }

    private static async Task<int> CreateAsync(HttpClient http, string name, int? parentId = null)
    {
        var response = await http.PostAsJsonAsync("/api/collections", new { name, isDynamic = false, parentId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task<int?> ParentAsync(HttpClient http, int id) =>
        (await http.GetFromJsonAsync<JsonElement>($"/api/collections/{id}")).GetProperty("parentId") is { ValueKind: JsonValueKind.Number } p ? p.GetInt32() : null;

    [Fact]
    public async Task Parents_are_set_moved_kept_and_checked()
    {
        using var http = await HttpAsync();
        var server = await CreateAsync(http, "API tree: Server");
        var w2012 = await CreateAsync(http, "API tree: 2012", server);
        var r2 = await CreateAsync(http, "API tree: 2012 R2", w2012);
        Assert.Equal(server, await ParentAsync(http, w2012));

        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/collections", new { name = "API tree: orphan", parentId = 999999 })).StatusCode);

        // Ein PUT ohne parentId lässt die Sammlung im Baum, wo sie ist.
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync($"/api/collections/{r2}", new { name = "API tree: 2012 R2 (renamed)" })).StatusCode);
        Assert.Equal(w2012, await ParentAsync(http, r2));

        // Ein Kreis wird abgelehnt, ohne die übrigen Änderungen zu speichern.
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/collections/{server}", new { name = "API tree: must not stick", parentId = r2 })).StatusCode);
        var unchanged = await http.GetFromJsonAsync<JsonElement>($"/api/collections/{server}");
        Assert.Equal("API tree: Server", unchanged.GetProperty("name").GetString());
        Assert.Null(await ParentAsync(http, server));

        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/collections/{server}/parent", new { parentId = server })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/collections/{server}/parent", new { parentId = 999999 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsJsonAsync("/api/collections/999999/parent", new { parentId = (int?)null })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync($"/api/collections/{r2}/parent", new { parentId = server })).StatusCode);
        Assert.Equal(server, await ParentAsync(http, r2));
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync($"/api/collections/{r2}/parent", new { parentId = (int?)null })).StatusCode);
        Assert.Null(await ParentAsync(http, r2));

        // Beim Löschen rücken die Kinder eine Ebene nach oben.
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync($"/api/collections/{r2}/parent", new { parentId = w2012 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/collections/{w2012}")).StatusCode);
        Assert.Equal(server, await ParentAsync(http, r2));
    }
}
