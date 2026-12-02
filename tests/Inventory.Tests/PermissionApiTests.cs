using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Mcp;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Inventory.Tests;

/// <summary>
/// Die Seite „Berechtigungen“ im echten Server: geänderte Mindestrollen wirken sofort auf REST-API und MCP. Dazu Wächter,
/// die verhindern, dass ein Endpunkt oder Werkzeug ohne Funktion entsteht oder ein einstellbares Feld nichts bewirkt.
/// </summary>
public sealed class PermissionApiTests(McpTests.App app) : IClassFixture<McpTests.App>
{
    private static readonly AuditActor Admin = new("admin", AccessRole.Admin, AuditSource.Web);

    private PermissionService Permissions => app.Services.GetRequiredService<PermissionService>();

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

    private Task SetAsync(string key, PermissionChannel channel, AccessRole role) =>
        Permissions.SaveAsync([KeyValuePair.Create((key, channel), role)], Admin);

    [Fact]
    public async Task A_viewer_token_gets_the_event_log_tool_once_it_is_allowed_for_viewers()
    {
        await app.Services.GetRequiredService<ComputerService>().ImportAsync("PERM-EV-01");
        try
        {
            await using (var before = await ConnectAsync(AccessRole.Viewer))
                Assert.DoesNotContain(await before.ListToolsAsync(), t => t.Name == "query_event_log");

            await SetAsync(Inventory.Core.Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer);

            await using var viewer = await ConnectAsync(AccessRole.Viewer);
            Assert.Contains(await viewer.ListToolsAsync(), t => t.Name == "query_event_log");
            var result = await viewer.CallToolAsync("query_event_log", new Dictionary<string, object?> { ["computers"] = new[] { "PERM-EV-01" }, ["hours"] = 6 });
            Assert.NotEqual(true, result.IsError);
            // Nur der Weg MCP: die API bleibt bei Operator, das Sicherheitsprotokoll bei Administrator.
            using var http = await HttpAsync(AccessRole.Viewer);
            var pc = (await app.Services.GetRequiredService<ComputerService>().ListAsync()).Single(c => c.Name == "PERM-EV-01");
            Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync($"/api/computers/{pc.Id}/events", new { hours = 6 })).StatusCode);
            var security = await viewer.CallToolAsync("query_event_log", new Dictionary<string, object?> { ["computers"] = new[] { "PERM-EV-01" }, ["logs"] = new[] { "Security" } });
            Assert.True(security.IsError);
        }
        finally
        {
            await Permissions.ResetAsync(Admin);
        }
    }

    [Fact]
    public async Task Stored_credentials_stay_with_administrators_when_remote_commands_and_packages_are_lowered()
    {
        await SetAsync(Inventory.Core.Permissions.RemoteCommand, PermissionChannel.Api, AccessRole.Operator);
        await SetAsync(Inventory.Core.Permissions.PackagesEdit, PermissionChannel.Api, AccessRole.Operator);
        var computers = app.Services.GetRequiredService<ComputerService>();
        await computers.ImportAsync("PERM-CRED-01");
        var pc = (await computers.ListAsync()).Single(c => c.Name == "PERM-CRED-01");
        using var http = await HttpAsync(AccessRole.Operator);
        try
        {
            var asCredentials = await http.PostAsJsonAsync($"/api/computers/{pc.Id}/run", new { type = "PowerShell", script = "whoami", runAs = "CredentialsUser" });
            Assert.Equal(HttpStatusCode.Forbidden, asCredentials.StatusCode);
            var withCredentials = await http.PostAsJsonAsync($"/api/computers/{pc.Id}/run", new { type = "PowerShell", script = "whoami", credentialId = 1 });
            Assert.Equal(HttpStatusCode.Forbidden, withCredentials.StatusCode);

            object Step(string runAs) => new { definition = new { name = "Step", type = "PowerShell", script = "whoami", runAs } };
            Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync("/api/packages", new { name = "PERM-CRED pkg 1", steps = new[] { Step("CredentialsUser") } })).StatusCode);
            var created = await http.PostAsJsonAsync("/api/packages", new { name = "PERM-CRED pkg 2", steps = new[] { Step("System") } });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var package = (await app.Services.GetRequiredService<PackageService>().ListAsync()).Single(p => p.Name == "PERM-CRED pkg 2");
            Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync($"/api/packages/{package.Id}/steps", Step("CredentialsUser"))).StatusCode);

            // Einen Schritt, den ein Administrator als Zugangsdaten-Benutzer angelegt hat, darf ein Operator nicht umschreiben.
            using var admin = await HttpAsync(AccessRole.Admin);
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/packages/{package.Id}/steps", Step("CredentialsUser"))).StatusCode);
            var step = (await app.Services.GetRequiredService<PackageService>().GetAsync(package.Id))!.Steps.Single(s => s.Definition.RunAs == StepRunAs.CredentialsUser);
            Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync($"/api/packages/{package.Id}/steps/{step.Id}", Step("System"))).StatusCode);
            await app.Services.GetRequiredService<PackageService>().DeleteAsync(package.Id);
        }
        finally
        {
            await Permissions.ResetAsync(Admin);
        }
    }

    [Fact]
    public async Task A_switched_off_api_channel_refuses_even_administrators_and_leaves_mcp_alone()
    {
        using var operatorHttp = await HttpAsync(AccessRole.Operator);
        using var admin = await HttpAsync(AccessRole.Admin);
        Assert.Equal(HttpStatusCode.NotFound, (await operatorHttp.PostAsync("/api/deployments/999999/cancel", null)).StatusCode);
        try
        {
            await SetAsync(Inventory.Core.Permissions.DeployStart, PermissionChannel.Api, AccessRole.None);
            Assert.Equal(HttpStatusCode.Forbidden, (await operatorHttp.PostAsync("/api/deployments/999999/cancel", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync("/api/deployments/999999/cancel", null)).StatusCode);
            // Lesen gehört zu „Inventar lesen“ und bleibt.
            Assert.Equal(HttpStatusCode.OK, (await operatorHttp.GetAsync("/api/deployments")).StatusCode);

            await using var mcp = await ConnectAsync(AccessRole.Operator);
            Assert.Contains(await mcp.ListToolsAsync(), t => t.Name == "cancel_deployment");
        }
        finally
        {
            await Permissions.ResetAsync(Admin);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await operatorHttp.PostAsync("/api/deployments/999999/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task Raising_a_minimum_role_takes_tools_away()
    {
        try
        {
            await SetAsync(Inventory.Core.Permissions.ComputersScan, PermissionChannel.Mcp, AccessRole.Admin);
            await using var operatorClient = await ConnectAsync(AccessRole.Operator);
            Assert.DoesNotContain(await operatorClient.ListToolsAsync(), t => t.Name == "scan_computers");
            await using var adminClient = await ConnectAsync(AccessRole.Admin);
            Assert.Contains(await adminClient.ListToolsAsync(), t => t.Name == "scan_computers");
        }
        finally
        {
            await Permissions.ResetAsync(Admin);
        }
    }

    /// <summary>Endpunkte unter /api mit dem Grundzugang, weil ein Plugin die Mindestrolle seiner Aktion selbst festlegt (geprüft beim Ausführen).</summary>
    private static readonly string[] PluginDefined = ["/api/plugins/actions/{id}"];

    /// <summary>Die API-Beschreibung: keine Daten, darum mit dem Grundzugang (Rückfallregel) bzw. die Skripte der Doku-Seite ohne Anmeldung.</summary>
    private static bool Documentation(string route) =>
        route.Equals("/api/openapi.json", StringComparison.OrdinalIgnoreCase) || route.StartsWith("/api/docs/", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Every_api_endpoint_requires_a_function_or_stays_with_administrators()
    {
        _ = app.Server;
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => ("/" + e.RoutePattern.RawText!.TrimStart('/')).StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(endpoints);

        var problems = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var route = "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
            var methods = string.Join(",", endpoint.Metadata.OfType<Microsoft.AspNetCore.Routing.HttpMethodMetadata>().SelectMany(m => m.HttpMethods));
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).Where(p => p is not null).ToList();
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var inHandler = endpoint.Metadata.OfType<PermissionMetadata>().Any(m => m.CheckedInHandler);
            var permissions = policies.Count(p => p!.StartsWith("perm:api:", StringComparison.Ordinal));
            var ok = anonymous && route.StartsWith("/api/agent", StringComparison.OrdinalIgnoreCase)
                || Documentation(route) && policies.Count == 0
                || permissions == 1
                || permissions == 0 && (policies.Contains(AccessControl.AdminPolicy) || inHandler)
                || PluginDefined.Contains(route) && policies.SequenceEqual([AccessControl.ViewerPolicy]);
            if (!ok || policies.Any(p => p!.StartsWith("perm:ui:", StringComparison.Ordinal) || p.StartsWith("perm:mcp:", StringComparison.Ordinal)))
                problems.Add($"{methods} {route}: {string.Join(", ", policies)}{(anonymous ? " (anonymous)" : "")}");
        }
        Assert.True(problems.Count == 0, "Ohne Funktion oder doppelt:\n" + string.Join("\n", problems));
    }

    private static IEnumerable<MethodInfo> BuiltInTools() => McpSetup.BuiltInToolTypes
        .SelectMany(t => t.GetMethods())
        .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null);

    [Fact]
    public void Every_built_in_mcp_tool_has_exactly_one_function()
    {
        Assert.All(McpSetup.BuiltInToolTypes, type => Assert.Null(type.GetCustomAttribute<AuthorizeAttribute>()));
        var tools = BuiltInTools().ToList();
        Assert.True(tools.Count > 20);
        Assert.All(tools, tool =>
        {
            var attributes = tool.GetCustomAttributes<AuthorizeAttribute>().ToList();
            Assert.True(attributes is [McpPermissionAttribute], $"{tool.Name}: {string.Join(", ", attributes.Select(a => a.Policy))}");
        });
        Assert.Equal(tools.Count, McpSetup.ToolsByPermission.Values.Sum(v => v.Length));
        // Ein festes MCP-Feld hat kein Werkzeug.
        var locked = Inventory.Core.Permissions.All.Where(d => d.IsLocked(PermissionChannel.Mcp)).Select(d => d.Key);
        Assert.Empty(McpSetup.ToolsByPermission.Keys.Intersect(locked));
    }

    private static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inventory.sln")))
                dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Inventory.sln nicht gefunden");
        }
    }

    private static string Sources(string folder, string pattern, params string[] except) => string.Concat(
        Directory.EnumerateFiles(Path.Combine(Root, "src", "Inventory.Server", folder), pattern, SearchOption.AllDirectories)
            .Where(f => !except.Contains(Path.GetFileName(f)))
            .Select(File.ReadAllText));

    /// <summary>Name der Konstante je Funktion, z. B. events.read → EventsRead.</summary>
    private static readonly Dictionary<string, string> Constants = typeof(Inventory.Core.Permissions)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .ToDictionary(f => (string)f.GetRawConstantValue()!, f => f.Name);

    [Fact]
    public void Every_adjustable_field_is_checked_somewhere_and_locked_api_and_mcp_fields_nowhere()
    {
        var api = Sources("Api", "*.cs");
        var mcp = Sources("Mcp", "*.cs", "McpSetup.cs");
        var ui = Sources("Components", "*.razor", "PermissionSettings.razor") + Sources("Services", "*.cs", "PermissionPolicies.cs", "AccessControl.cs");
        var problems = new List<string>();
        foreach (var def in Inventory.Core.Permissions.All)
        {
            var used = $"Permissions.{Constants[def.Key]}";
            foreach (var (channel, text) in new[] { (PermissionChannel.Ui, ui), (PermissionChannel.Api, api), (PermissionChannel.Mcp, mcp) })
            {
                var found = text.Contains(used + ")") || text.Contains(used + ",") || text.Contains(used + "]") || text.Contains(used + "\"");
                if (!def.IsLocked(channel) && !found)
                    problems.Add($"{def.Key} {channel}: einstellbar, aber nirgends geprüft");
                if (def.Lock(channel) is PermissionLock.NoApi or PermissionLock.NoTool && found)
                    problems.Add($"{def.Key} {channel}: fest aus, aber geprüft");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
