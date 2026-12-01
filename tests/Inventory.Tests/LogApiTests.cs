using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Inventory.Tests;

/// <summary>Protokolldateien über REST-API und MCP im echten Server (Simulationsmodus): Rollen, freie Pfade, Suche.</summary>
public sealed class LogApiTests(McpTests.App app) : IClassFixture<McpTests.App>
{
    private async Task<HttpClient> HttpAsync(AccessRole role)
    {
        var http = app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", await app.TokenAsync(role));
        return http;
    }

    private async Task<McpClient> ConnectAsync(AccessRole role)
    {
        await app.SetEnabledAsync(true);
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(app.Server.BaseAddress, McpSetup.Path),
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {await app.TokenAsync(role)}" },
        }, app.CreateClient(), ownsHttpClient: true);
        return await McpClient.CreateAsync(transport);
    }

    private static (JsonElement Root, bool Error, string Raw) Call(CallToolResult result)
    {
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
        return (result.IsError == true ? default : JsonDocument.Parse(text).RootElement, result.IsError == true, text);
    }

    [Fact]
    public async Task Viewers_list_and_read_files_of_sources_but_only_administrators_read_free_paths()
    {
        var pc = (await app.Services.GetRequiredService<ComputerService>().ImportAsync("LOG-API-01"))[0];
        using var viewer = await HttpAsync(AccessRole.Viewer);
        using var operatorHttp = await HttpAsync(AccessRole.Operator);
        using var admin = await HttpAsync(AccessRole.Admin);

        var list = await viewer.PostAsJsonAsync($"/api/computers/{pc.Id}/logs", new { });
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var root = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(root.GetProperty("success").GetBoolean(), root.ToString());
        var msi = root.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Windows Installer (MSI)");
        var file = msi.GetProperty("files").EnumerateArray().First().GetProperty("path").GetString()!;

        var read = await viewer.PostAsJsonAsync($"/api/computers/{pc.Id}/logs/read", new { sourceId = msi.GetProperty("sourceId").GetInt32(), file, lines = 10 });
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var lines = (await read.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(10, lines.Count);

        var free = new { path = @"C:\Windows\System32\drivers\etc\hosts", part = "Head" };
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/computers/{pc.Id}/logs/read", free)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorHttp.PostAsJsonAsync($"/api/computers/{pc.Id}/logs/read", free)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/computers/{pc.Id}/logs/read", free)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorHttp.PostAsJsonAsync($"/api/computers/{pc.Id}/logs", new { path = @"C:\Windows\Temp\*.log" })).StatusCode);

        var entries = await app.Services.GetRequiredService<AuditService>().ListAsync(50, filter: new AuditFilter(Search: "LOG-API-01"));
        Assert.Contains(entries, e => e.Action == "Log file read via API" && e.Details!.Contains(file));
        Assert.Contains(entries, e => e.Action == "Log file read via API (ad hoc)");
    }

    [Fact]
    public async Task Only_administrators_change_sources_and_standard_ones_are_not_deleted()
    {
        using var viewer = await HttpAsync(AccessRole.Viewer);
        using var operatorHttp = await HttpAsync(AccessRole.Operator);
        using var admin = await HttpAsync(AccessRole.Admin);
        var source = new { name = "Vendor App (API test)", paths = new[] { @"%ProgramData%\Vendor\Logs\*.log" } };

        var listed = await viewer.GetFromJsonAsync<JsonElement>("/api/log-sources");
        Assert.Contains(listed.EnumerateArray(), s => s.GetProperty("builtInKey").GetString() == "iis");
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorHttp.PostAsJsonAsync("/api/log-sources", source)).StatusCode);
        var created = await admin.PostAsJsonAsync("/api/log-sources", source);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/log-sources", new { name = "Bad", paths = new[] { @"..\x.log" } })).StatusCode);

        var iis = listed.EnumerateArray().Single(s => s.GetProperty("builtInKey").GetString() == "iis").GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync($"/api/log-sources/{iis}")).StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/log-sources/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_search_over_computers_groups_equal_lines()
    {
        var pcs = await app.Services.GetRequiredService<ComputerService>().ImportAsync("LOG-SEARCH-01 LOG-SEARCH-02");
        var msi = (await app.Services.GetRequiredService<LogSourceService>().ListAsync()).Single(s => s.BuiltInKey == "msi");
        using var viewer = await HttpAsync(AccessRole.Viewer);

        var response = await viewer.PostAsJsonAsync("/api/logs/search", new { sourceId = msi.Id, pattern = "1603", computerIds = pcs.Select(p => p.Id).ToArray() });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, root.GetProperty("computers").GetArrayLength());
        var group = root.GetProperty("groups").EnumerateArray().First();
        Assert.Equal(2, group.GetProperty("computers").GetArrayLength());
        Assert.Contains("1603", group.GetProperty("sample").GetString());
    }

    [Fact]
    public async Task Assistants_read_only_files_of_sources()
    {
        await app.Services.GetRequiredService<ComputerService>().ImportAsync("LOG-MCP-01 LOG-MCP-02");
        await using var client = await ConnectAsync(AccessRole.Viewer);
        var tools = (await client.ListToolsAsync()).ToDictionary(t => t.Name);
        Assert.True(new[] { "list_log_sources", "list_logs", "read_log", "search_logs" }.All(tools.ContainsKey));
        // Kein Parameter für einen freien Pfad, auch nicht für Administratoren.
        Assert.False(tools["read_log"].JsonSchema.GetProperty("properties").TryGetProperty("path", out _));

        var list = Call(await client.CallToolAsync("list_logs", new Dictionary<string, object?> { ["computer"] = "LOG-MCP-01" }));
        Assert.False(list.Error, list.Raw);
        var msi = list.Root.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("source").GetString() == "Windows Installer (MSI)");
        var file = msi.GetProperty("files").EnumerateArray().First().GetProperty("path").GetString();

        var read = Call(await client.CallToolAsync("read_log", new Dictionary<string, object?>
        {
            ["computer"] = "LOG-MCP-01", ["source"] = "Windows Installer (MSI)", ["file"] = file, ["lines"] = 5,
        }));
        Assert.False(read.Error, read.Raw);
        Assert.Equal(5, read.Root.GetProperty("lines").GetString()!.Trim().Split('\n').Length);

        var outside = Call(await client.CallToolAsync("read_log", new Dictionary<string, object?>
        {
            ["computer"] = "LOG-MCP-01", ["source"] = "Windows Installer (MSI)", ["file"] = @"C:\Windows\System32\config\SAM",
        }));
        Assert.False(outside.Root.GetProperty("success").GetBoolean());

        var search = Call(await client.CallToolAsync("search_logs", new Dictionary<string, object?>
        {
            ["source"] = "Windows Installer (MSI)", ["pattern"] = "Return value 3", ["computers"] = new[] { "LOG-MCP-01", "LOG-MCP-02" },
        }));
        Assert.False(search.Error, search.Raw);
        Assert.Equal(2, search.Root.GetProperty("groups").EnumerateArray().First().GetProperty("computers").GetArrayLength());
        Assert.Contains(">", search.Root.GetProperty("computers").EnumerateArray().First().GetProperty("lines").GetString());
    }
}
