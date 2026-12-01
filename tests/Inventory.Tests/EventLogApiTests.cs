using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Inventory.Core.Model;
using Inventory.Data;
using Inventory.Data.Services;
using Inventory.Server.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Inventory.Tests;

/// <summary>Ereignisprotokolle über REST-API und MCP im echten Server (Simulationsmodus, Anmeldung per API-Token).</summary>
public sealed class EventLogApiTests(McpTests.App app) : IClassFixture<McpTests.App>
{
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

    private async Task<HttpClient> HttpAsync(AccessRole role)
    {
        var http = app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", await app.TokenAsync(role));
        return http;
    }

    private static (JsonElement Root, bool Error, string Raw) Call(CallToolResult result)
    {
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
        return (result.IsError == true ? default : JsonDocument.Parse(text).RootElement, result.IsError == true, text);
    }

    [Fact]
    public async Task Operators_query_event_logs_through_the_api_and_viewers_may_not()
    {
        var pc = (await app.Services.GetRequiredService<ComputerService>().ImportAsync("EV-API-01"))[0];
        using var viewer = await HttpAsync(AccessRole.Viewer);
        using var operatorHttp = await HttpAsync(AccessRole.Operator);
        var body = new { levels = new[] { "Error", "Warning" }, hours = 6 };

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/computers/{pc.Id}/events", body)).StatusCode);

        var response = await operatorHttp.PostAsJsonAsync($"/api/computers/{pc.Id}/events", body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = (await response.Content.ReadFromJsonAsync<JsonElement>());
        Assert.True(root.GetProperty("success").GetBoolean(), root.ToString());
        Assert.Equal("EV-API-01", root.GetProperty("computer").GetString());
        var events = root.GetProperty("events").EnumerateArray().ToList();
        Assert.NotEmpty(events);
        // Ebenen als Namen, wie überall in der API.
        Assert.All(events, e => Assert.Contains(e.GetProperty("level").GetString(), new[] { "Error", "Warning" }));
        var from = root.GetProperty("fromUtc").GetDateTime();
        Assert.InRange(DateTime.UtcNow - from, TimeSpan.FromHours(5.9), TimeSpan.FromHours(6.1));

        Assert.Equal(HttpStatusCode.BadRequest, (await operatorHttp.PostAsJsonAsync($"/api/computers/{pc.Id}/events", new { logs = new[] { "Sys'tem" } })).StatusCode);
        // null-Einträge zählen wie leere, statt einen Serverfehler auszulösen.
        Assert.Equal(HttpStatusCode.OK, (await operatorHttp.PostAsJsonAsync($"/api/computers/{pc.Id}/events", new { sources = new string?[] { null, "MsiInstaller" }, logs = new string?[] { null } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await operatorHttp.PostAsJsonAsync("/api/computers/999999/events", new { })).StatusCode);

        var entries = await app.Services.GetRequiredService<AuditService>().ListAsync(20, filter: new AuditFilter(Action: "Event logs queried via API"));
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Details!.StartsWith("EV-API-01: System, Application · Error, Warning"));
    }

    [Fact]
    public async Task The_security_log_needs_an_administrator()
    {
        var pc = (await app.Services.GetRequiredService<ComputerService>().ImportAsync("EV-SEC-01"))[0];
        using var operatorHttp = await HttpAsync(AccessRole.Operator);
        using var admin = await HttpAsync(AccessRole.Admin);
        var body = new { logs = new[] { "Security" } };

        Assert.Equal(HttpStatusCode.Forbidden, (await operatorHttp.PostAsJsonAsync($"/api/computers/{pc.Id}/events", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/computers/{pc.Id}/events", body)).StatusCode);

        await using var client = await ConnectAsync(AccessRole.Operator);
        var denied = Call(await client.CallToolAsync("query_event_log", new Dictionary<string, object?> { ["computers"] = new[] { "EV-SEC-01" }, ["logs"] = new[] { "Security" } }));
        Assert.True(denied.Error);
        Assert.Contains("administrators", denied.Raw);
    }

    [Fact]
    public async Task The_mcp_tool_lists_one_computer_and_groups_several()
    {
        await app.Services.GetRequiredService<ComputerService>().ImportAsync("EV-MCP-01 EV-MCP-02");
        await using var viewer = await ConnectAsync(AccessRole.Viewer);
        Assert.DoesNotContain("query_event_log", (await viewer.ListToolsAsync()).Select(t => t.Name));
        await using var client = await ConnectAsync(AccessRole.Operator);

        var neither = Call(await client.CallToolAsync("query_event_log"));
        Assert.True(neither.Error);
        Assert.Contains("either computers or a deployment", neither.Raw);

        var one = Call(await client.CallToolAsync("query_event_log", new Dictionary<string, object?> { ["computers"] = new[] { "EV-MCP-01" }, ["max"] = 5 }));
        Assert.False(one.Error, one.Raw);
        var single = Assert.Single(one.Root.GetProperty("computers").EnumerateArray());
        Assert.True(single.GetProperty("success").GetBoolean(), single.ToString());
        var events = single.GetProperty("events").EnumerateArray().ToList();
        Assert.InRange(events.Count, 1, 5);
        Assert.All(events, e => Assert.Contains(e.GetProperty("level").GetString(), new[] { "Critical", "Error", "Warning" }));
        Assert.False(one.Root.TryGetProperty("groups", out _));

        var two = Call(await client.CallToolAsync("query_event_log", new Dictionary<string, object?>
        {
            ["computers"] = new[] { "EV-MCP-01", "EV-MCP-02" }, ["sources"] = new[] { "MsiInstaller" }, ["levels"] = new[] { "Error" },
        }));
        Assert.False(two.Error, two.Raw);
        Assert.All(two.Root.GetProperty("computers").EnumerateArray(), c => Assert.False(c.TryGetProperty("events", out _)));
        var groups = two.Root.GetProperty("groups").EnumerateArray().ToList();
        Assert.NotEmpty(groups);
        Assert.All(groups, g => Assert.Equal(("Error", "MsiInstaller"), (g.GetProperty("level").GetString(), g.GetProperty("source").GetString())));

        var entries = await app.Services.GetRequiredService<AuditService>().ListAsync(20, filter: new AuditFilter(Action: "Event logs queried via MCP"));
        Assert.Contains(entries, e => e.Details!.StartsWith("EV-MCP-01, EV-MCP-02: System, Application · Error · ") && e.Source == AuditSource.Mcp);
    }

    [Fact]
    public async Task For_a_deployment_each_computer_is_read_for_the_time_of_its_installation()
    {
        var pcs = await app.Services.GetRequiredService<ComputerService>().ImportAsync("EV-DEP-01 EV-DEP-02");
        var started = DateTime.UtcNow.AddHours(-2);
        int id;
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<InventoryDbContext>>().CreateDbContextAsync())
        {
            var deployment = new Deployment
            {
                PackageName = "CP-Suite Client x64",
                Targets =
                [
                    // Die Uhr des Rechners geht 30 s vor: die Schritte laut Runner bestimmen den Zeitraum, nicht die Zeiten des Servers.
                    new DeploymentTarget
                    {
                        ComputerId = pcs[0].Id, ComputerName = "EV-DEP-01", Status = TargetStatus.Succeeded, StartedUtc = started, FinishedUtc = started.AddMinutes(4),
                        Steps = [new Inventory.Contracts.StepResult { Name = "Setup", Status = Inventory.Contracts.StepStatus.Succeeded, StartedUtc = started.AddSeconds(30), DurationSeconds = 120 }],
                    },
                    new DeploymentTarget { ComputerId = pcs[1].Id, ComputerName = "EV-DEP-02", Status = TargetStatus.WaitingOffline },
                ],
            };
            db.Deployments.Add(deployment);
            await db.SaveChangesAsync();
            id = deployment.Id;
        }
        await using var client = await ConnectAsync(AccessRole.Operator);

        var result = Call(await client.CallToolAsync("query_event_log", new Dictionary<string, object?> { ["deployment"] = id }));

        Assert.False(result.Error, result.Raw);
        var computer = Assert.Single(result.Root.GetProperty("computers").EnumerateArray());
        Assert.Equal("EV-DEP-01", computer.GetProperty("computer").GetString());
        Assert.Equal(started.AddSeconds(30) - OperatorTools.DeploymentMargin, computer.GetProperty("fromUtc").GetDateTime().ToUniversalTime(), TimeSpan.FromSeconds(1));
        Assert.Equal(started.AddSeconds(150) + OperatorTools.DeploymentMargin, computer.GetProperty("toUtc").GetDateTime().ToUniversalTime(), TimeSpan.FromSeconds(1));
        var skipped = Assert.Single(result.Root.GetProperty("skipped").EnumerateArray());
        Assert.Equal(("EV-DEP-02", "not started yet"), (skipped.GetProperty("computer").GetString(), skipped.GetProperty("reason").GetString()));
        Assert.StartsWith($"deployment #{id}", result.Root.GetProperty("query").GetString());
    }
}
