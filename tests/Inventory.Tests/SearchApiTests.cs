using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Inventory.Core.Model;
using Inventory.Data;
using Inventory.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Tests;

/// <summary>Globale Suche und Rechnersuche über die REST-API im echten Server (Simulationsmodus).</summary>
public sealed class SearchApiTests(McpTests.App app) : IClassFixture<McpTests.App>
{
    private async Task<HttpClient> HttpAsync(AccessRole role)
    {
        var http = app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", await app.TokenAsync(role));
        return http;
    }

    private async Task<Computer> ComputerAsync(string name, string ip, string user)
    {
        var pc = (await app.Services.GetRequiredService<ComputerService>().ImportAsync(name))[0];
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<InventoryDbContext>>().CreateDbContextAsync();
        await db.Computers.Where(c => c.Id == pc.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, ip).SetProperty(c => c.LoggedOnUser, user));
        return pc;
    }

    [Fact]
    public async Task Search_returns_groups_by_type_with_links()
    {
        var pc = await ComputerAsync("SEARCH-API-01", "10.77.1.21", @"CORP\search.api");
        using var viewer = await HttpAsync(AccessRole.Viewer);

        var response = await viewer.GetAsync("/api/search?q=search.api");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var group = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single();
        Assert.Equal(("computer", 1), (group.GetProperty("type").GetString(), group.GetProperty("total").GetInt32()));
        var hit = group.GetProperty("hits")[0];
        Assert.Equal((pc.Id, "SEARCH-API-01", $"computers/{pc.Id}"), (hit.GetProperty("id").GetInt32(), hit.GetProperty("title").GetString(), hit.GetProperty("href").GetString()));

        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.GetAsync("/api/search?q=search.api&types=computer,nonsense")).StatusCode);
        // Nur Namen, keine Zahlen der Aufzählung.
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.GetAsync("/api/search?q=search.api&types=0")).StatusCode);
        Assert.Single((await viewer.GetFromJsonAsync<JsonElement>("/api/search?q=search.api&types=Computer")).EnumerateArray());
        Assert.Empty((await viewer.GetFromJsonAsync<JsonElement>("/api/search?q=search.api&types=device")).EnumerateArray());
        Assert.Empty((await viewer.GetFromJsonAsync<JsonElement>("/api/search?q=s")).EnumerateArray());
    }

    [Fact]
    public async Task Log_sources_only_for_callers_allowed_to_manage_them()
    {
        using var viewer = await HttpAsync(AccessRole.Viewer);
        using var admin = await HttpAsync(AccessRole.Admin);
        static async Task<List<string?>> TypesAsync(HttpClient http) =>
            [.. (await http.GetFromJsonAsync<JsonElement>("/api/search?q=Windows Installer")).EnumerateArray().Select(g => g.GetProperty("type").GetString())];

        Assert.Contains("logSource", await TypesAsync(admin));
        Assert.DoesNotContain("logSource", await TypesAsync(viewer));
    }

    [Fact]
    public async Task Computer_list_filters_with_the_search_of_the_web_interface()
    {
        await ComputerAsync("SEARCH-API-02", "10.78.1.5", @"CORP\k.weber");
        await ComputerAsync("SEARCH-API-03", "10.78.2.5", @"CORP\k.weber");
        using var viewer = await HttpAsync(AccessRole.Viewer);

        async Task<List<string?>> NamesAsync(string search) =>
            [.. (await viewer.GetFromJsonAsync<JsonElement>($"/api/computers?search={Uri.EscapeDataString(search)}")).EnumerateArray().Select(c => c.GetProperty("name").GetString())];

        Assert.Equal(["SEARCH-API-02"], await NamesAsync("10.78.1.*"));
        Assert.Equal(["SEARCH-API-02", "SEARCH-API-03"], await NamesAsync("weber search-api"));
        Assert.Equal(["SEARCH-API-03"], await NamesAsync("weber 10.78.2"));
    }
}
