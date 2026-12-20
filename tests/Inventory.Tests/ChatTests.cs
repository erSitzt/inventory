using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Chat;
using Inventory.Server.Mcp;
using Inventory.Server.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

namespace Inventory.Tests;

#pragma warning disable MEAI001 // Freigabe von Werkzeugaufrufen (experimentell in Microsoft.Extensions.AI)

/// <summary>
/// Der KI-Chat gegen den echten MCP-Server der Test-Anwendung. Das Modell ist ein Skript: es antwortet mit festgelegten
/// Werkzeugaufrufen und Texten, damit kein externer Endpunkt nötig ist.
/// </summary>
public sealed class ChatTests : IClassFixture<ChatTests.App>
{
    private readonly App _app;

    public ChatTests(App app) => _app = app;

    public class App : WebApplicationFactory<Program>
    {
        public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), $"inventory-chat-{Guid.NewGuid():N}");
        public ScriptedChatClient Model { get; } = new();
        protected virtual bool ChatEnabled => true;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Inventory:DataDirectory", DataDirectory);
            builder.UseSetting("Inventory:Simulate", "true");
            // Wie in McpTests: OIDC statt Windows, ohne dass je eine Browser-Anmeldung stattfindet.
            builder.UseSetting("Inventory:Authentication", "Oidc");
            builder.UseSetting("Inventory:Oidc:Authority", "https://login.example.invalid");
            builder.UseSetting("Inventory:Oidc:ClientId", "inventory-tests");
            builder.UseSetting("Inventory:Oidc:AllowedGroups:0", "inventory-admins");
            builder.UseSetting("Inventory:Update:Enabled", "false");
            builder.UseSetting("Inventory:Https:Enabled", "false");
            builder.UseSetting("Inventory:Chat:Enabled", ChatEnabled ? "true" : "false");
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IChatClientFactory>(new ScriptedFactory(Model));
                services.AddSingleton<IMcpConnection>(new TestMcpConnection(this));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ein Temp-Verzeichnis darf keinen Test scheitern lassen.
            }
        }
    }

    /// <summary>Wie <see cref="App"/>, aber ohne den alten Schalter in der Konfiguration: wie jede neue Installation.</summary>
    public sealed class DisabledApp : App
    {
        protected override bool ChatEnabled => false;
    }

    private sealed class TestMcpConnection(App app) : IMcpConnection
    {
        public async Task<McpClient> ConnectAsync(string bearerToken, CancellationToken ct)
        {
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(app.Server.BaseAddress, McpSetup.Path),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {bearerToken}" },
            }, app.CreateClient(), ownsHttpClient: true);
            return await McpClient.CreateAsync(transport, cancellationToken: ct);
        }
    }

    private sealed class ScriptedFactory(ScriptedChatClient client) : IChatClientFactory
    {
        public IChatClient Create(ChatEndpoint endpoint) => client;
    }

    /// <summary>Antwortet der Reihe nach mit den Antworten aus <see cref="Script"/> und merkt sich, was es bekam.</summary>
    public sealed class ScriptedChatClient : IChatClient
    {
        public Queue<Func<IReadOnlyList<ChatMessage>, ChatResponse>> Script { get; } = new();
        public List<(List<ChatMessage> Messages, ChatOptions? Options)> Requests { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            lock (Requests)
                Requests.Add((list, options));
            return Task.FromResult(Script.Dequeue()(list));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
                yield return update;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    /// <summary>Wie eine OIDC-Sitzung: Name, Rolle, Bereich und die Kennung des Kontos (standardmäßig aus dem Namen).</summary>
    internal static ClaimsPrincipal User(string name, AccessRole role, params string[] scope) => User(name, $"oidc:https://login.example.invalid|{name}", role, scope);

    private static ClaimsPrincipal User(string name, string? subject, AccessRole role, params string[] scope) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.Name, name), new Claim(AccessControl.AccessClaim, "oidc"), new Claim(AccessControl.RoleClaim, role.ToString()),
        .. subject is null ? [] : (Claim[])[new Claim(AccessControl.SubjectClaim, subject)],
        .. scope.Length == 0 ? [] : (Claim[])[new Claim(AccessControl.ScopedClaim, "1"), .. scope.Select(s => new Claim(AccessControl.ScopeClaim, s))],
    ], "Test"));

    private static ChatResponse Call(string id, string tool, Dictionary<string, object?>? arguments = null) =>
        new(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(id, tool, arguments ?? [])]));

    private static ChatResponse Say(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    private async Task SetUpAsync()
    {
        _app.Model.Script.Clear();
        _app.Model.Requests.Clear();
        await _app.Services.GetRequiredService<ChatSettingsStore>().SaveAsync(
            new ChatSettings("http://model.example.invalid/v1", "test-model", false, 10, 90, null, "Call computers PCs."), apiKey: "secret-key");
    }

    private async Task<ChatConversationState> AskAsync(ClaimsPrincipal user, ChatConversationState conversation, ChatMessage input)
    {
        var chat = _app.Services.GetRequiredService<ChatService>();
        await foreach (var _ in chat.SendAsync(user, conversation, input, new ChatContext("computers/7", CultureInfo.GetCultureInfo("de-DE"))))
        {
        }
        return conversation;
    }

    private Task<HttpStatusCode> PostAsync(string token) => PostAsync(_app, token);

    /// <summary>tools/list mit dem Token, wie ein MCP-Client.</summary>
    internal static async Task<HttpStatusCode> PostAsync(App app, string token)
    {
        using var http = app.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, McpSetup.Path)
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new("Bearer", token);
        return (await http.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task The_chat_gets_the_tools_of_the_users_role_also_with_mcp_switched_off()
    {
        await _app.Services.GetRequiredService<SettingsService>().SetAsync(SettingKeys.McpEnabled, null);
        var tokens = _app.Services.GetRequiredService<ChatTokenStore>();
        var connection = _app.Services.GetRequiredService<IMcpConnection>();

        await using (var viewer = await connection.ConnectAsync(tokens.Issue(User("vera", AccessRole.Viewer)), default))
        {
            var tools = (await viewer.ListToolsAsync()).Select(t => t.Name).ToHashSet();
            Assert.Contains("list_devices", tools);
            Assert.DoesNotContain("start_device_scan", tools);
        }
        await using (var op = await connection.ConnectAsync(tokens.Issue(User("otto", AccessRole.Operator)), default))
            Assert.Contains("start_device_scan", (await op.ListToolsAsync()).Select(t => t.Name));
    }

    [Fact]
    public async Task The_old_configuration_switch_counts_until_the_switch_in_the_app_is_saved()
    {
        var chatSwitch = _app.Services.GetRequiredService<ChatSwitch>();
        var token = _app.Services.GetRequiredService<ChatTokenStore>().Issue(User("otto", AccessRole.Operator));
        Assert.True(await chatSwitch.IsEnabledAsync());
        try
        {
            // Ausgeschaltet in der Oberfläche gilt vor Inventory:Chat:Enabled = true.
            await chatSwitch.SetAsync(false);
            Assert.False(await chatSwitch.IsEnabledAsync());
            Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(token));
        }
        finally
        {
            await chatSwitch.SetAsync(true);
        }
        Assert.Equal(HttpStatusCode.OK, await PostAsync(token));
    }

    [Fact]
    public async Task Unknown_and_revoked_chat_tokens_are_refused()
    {
        var tokens = _app.Services.GetRequiredService<ChatTokenStore>();
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync("chat_unknown"));
        var token = tokens.Issue(User("otto", AccessRole.Operator));
        Assert.Equal(HttpStatusCode.OK, await PostAsync(token));
        tokens.Revoke(token);
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(token));
    }

    [Fact]
    public async Task A_reading_tool_runs_directly_and_the_conversation_is_kept_for_its_owner_only()
    {
        await SetUpAsync();
        _app.Model.Script.Enqueue(_ => Call("c1", "list_subnets"));
        _app.Model.Script.Enqueue(messages => Say(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Any(r => r.CallId == "c1") ? "Two subnets." : "no result"));

        var conversation = await AskAsync(User("alice", AccessRole.Operator), new ChatConversationState(), new ChatMessage(ChatRole.User, "Which subnets are there?"));

        Assert.Equal("Two subnets.", conversation.Messages[^1].Text);
        Assert.Contains(conversation.Messages.SelectMany(m => m.Contents), c => c is FunctionResultContent { CallId: "c1" });
        // Die Systemnachricht nennt Sprache, Seite und die Anweisungen des Administrators; gespeichert wird sie nicht.
        var system = _app.Model.Requests[0].Messages[0];
        Assert.Equal(ChatRole.System, system.Role);
        Assert.Contains("German", system.Text);
        Assert.Contains("/computers/7", system.Text);
        Assert.Contains("Call computers PCs.", system.Text);
        Assert.DoesNotContain(conversation.Messages, m => m.Role == ChatRole.System);
        // Lesende Werkzeuge direkt, schreibende nur mit Freigabe.
        var tools = _app.Model.Requests[0].Options!.Tools!;
        Assert.IsNotType<ApprovalRequiredAIFunction>(tools.Single(t => t.Name == "list_subnets"));
        Assert.IsNotType<ApprovalRequiredAIFunction>(tools.Single(t => t.Name == "read_log"));
        // Diese beiden lesen nicht nur: Online-Status und als belegt gemerkte Adressen.
        Assert.IsType<ApprovalRequiredAIFunction>(tools.Single(t => t.Name == "check_reachability"));
        Assert.IsType<ApprovalRequiredAIFunction>(tools.Single(t => t.Name == "find_free_ips"));
        Assert.IsType<ApprovalRequiredAIFunction>(tools.Single(t => t.Name == "start_device_scan"));

        var chat = _app.Services.GetRequiredService<ChatService>();
        var history = _app.Services.GetRequiredService<ChatHistoryService>();
        var saved = Assert.Single(await history.ListAsync(ChatService.OwnerOf(User("alice", AccessRole.Operator))!));
        Assert.Equal("Which subnets are there?", saved.Title);
        var restored = await chat.LoadAsync(User("alice", AccessRole.Operator), saved.Id);
        Assert.NotNull(restored);
        Assert.Equal(conversation.Messages.Select(m => m.Role), restored.Messages.Select(m => m.Role));
        Assert.Equal(conversation.Messages.SelectMany(m => m.Contents).Select(c => c.GetType()), restored.Messages.SelectMany(m => m.Contents).Select(c => c.GetType()));
        Assert.Equal("Two subnets.", restored.Messages[^1].Text);
        Assert.Null(await chat.LoadAsync(User("bob", AccessRole.Admin), saved.Id));
        Assert.Empty(await history.ListAsync(ChatService.OwnerOf(User("bob", AccessRole.Admin))!));
        Assert.True(await history.DeleteAsync(ChatService.OwnerOf(User("alice", AccessRole.Operator))!, saved.Id));
    }

    [Fact]
    public async Task Two_accounts_with_the_same_name_do_not_see_each_others_conversations()
    {
        await SetUpAsync();
        // Ohne preferred_username und email ist der Name bei OIDC der Anzeigename, den zwei Konten teilen können.
        var first = User("Max Muster", "oidc:https://login.example.invalid|sub-1", AccessRole.Operator);
        var second = User("Max Muster", "oidc:https://login.example.invalid|sub-2", AccessRole.Operator);
        _app.Model.Script.Enqueue(_ => Say("Hi."));
        var conversation = await AskAsync(first, new ChatConversationState(), new ChatMessage(ChatRole.User, "Mine"));

        var chat = _app.Services.GetRequiredService<ChatService>();
        Assert.NotNull(await chat.LoadAsync(first, conversation.Id!.Value));
        Assert.Null(await chat.LoadAsync(second, conversation.Id!.Value));
        Assert.Empty(await _app.Services.GetRequiredService<ChatHistoryService>().ListAsync(ChatService.OwnerOf(second)!));
    }

    [Fact]
    public async Task The_chat_token_only_goes_to_addresses_of_this_machine()
    {
        Assert.NotEmpty(await LoopbackMcpConnection.ThisMachineAsync("localhost", default));
        Assert.NotEmpty(await LoopbackMcpConnection.ThisMachineAsync("127.0.0.1", default));
        Assert.NotEmpty(await LoopbackMcpConnection.ThisMachineAsync("[::1]", default));
        // TEST-NET (RFC 5737) gehört nie zu diesem Rechner; ein Name, der nicht aufgelöst wird, auch nicht.
        Assert.Empty(await LoopbackMcpConnection.ThisMachineAsync("192.0.2.10", default));
        Assert.Empty(await LoopbackMcpConnection.ThisMachineAsync("inventory.example.invalid", default));

        // Eine fremde Adresse in der Einstellung: kein Verbindungsversuch, also auch kein Token, sondern eine lesbare Meldung.
        await SetUpAsync();
        var store = _app.Services.GetRequiredService<ChatSettingsStore>();
        var saved = await store.LoadAsync();
        await store.SaveAsync(saved with { McpUrl = "http://192.0.2.10:5100/mcp" }, apiKey: null);
        try
        {
            var connection = ActivatorUtilities.CreateInstance<LoopbackMcpConnection>(_app.Services);
            var error = await Assert.ThrowsAnyAsync<Exception>(() => connection.ConnectAsync("chat_test", new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token));
            Assert.Contains("http://192.0.2.10:5100 is not an MCP address of this server", Flatten(error));
        }
        finally
        {
            await store.SaveAsync(saved, apiKey: null);
        }

        static string Flatten(Exception? e)
        {
            var text = "";
            for (; e is not null; e = e.InnerException)
                text += e.Message + " | ";
            return text;
        }
    }

    [Theory]
    [InlineData("http://[::]:5100", "http://localhost:5100/mcp", true)]
    [InlineData("http://[::]:5100", "http://127.0.0.1:5100/mcp/", true)]
    [InlineData("http://+:5100", "http://localhost:5100/MCP", true)]
    [InlineData("https://localhost:5101", "https://127.0.0.1:5101/mcp", true)]
    [InlineData("http://127.0.0.1:5100", "http://127.0.0.1:5100/mcp", true)]
    [InlineData("http://0.0.0.0:5100", "http://127.0.0.1:5100/mcp", true)]
    // Ein anderer Dienst auf diesem Rechner: anderer Port, anderes Schema, andere Adresse als die gebundene.
    [InlineData("http://[::]:5100", "http://localhost:1234/mcp", false)]
    [InlineData("http://[::]:5100", "https://localhost:5100/mcp", false)]
    [InlineData("http://127.0.0.1:5100", "http://[::1]:5100/mcp", false)]
    [InlineData("http://0.0.0.0:5100", "http://[::1]:5100/mcp", false)]
    // Ein anderer Pfad, Zugangsdaten in der Adresse, ein anderer Rechner.
    [InlineData("http://[::]:5100", "http://localhost:5100/api", false)]
    [InlineData("http://[::]:5100", "http://user:pw@localhost:5100/mcp", false)]
    [InlineData("http://[::]:5100", "http://localhost:5100/mcp?token=x", false)]
    [InlineData("http://[::]:5100", "http://192.0.2.10:5100/mcp", false)]
    public async Task The_chat_token_only_goes_to_an_endpoint_the_server_listens_on(string listening, string endpoint, bool allowed) =>
        Assert.Equal(allowed, (await LoopbackMcpConnection.TargetsAsync(new Uri(endpoint), [listening], default)).Length > 0);

    [Theory]
    [InlineData("https://user:secret@api.example.org/v1", "https://api.example.org/v1")]
    [InlineData("https://api.example.org/v1?api-key=secret", "https://api.example.org/v1?…")]
    [InlineData("http://ollama.example.local:11434/v1", "http://ollama.example.local:11434/v1")]
    [InlineData(null, null)]
    public void Addresses_in_the_audit_log_carry_no_credentials(string? url, string? logged) =>
        Assert.Equal(logged, ChatSettingsStore.ForLog(url));

    [Fact]
    public void The_loopback_connection_trusts_a_valid_certificate_or_exactly_its_own()
    {
        using var own = SelfSigned("CN=inventory.example.invalid");
        using var other = SelfSigned("CN=inventory.example.invalid");
        // Selbstsigniert und auf einen anderen Namen als localhost: das eigene Zertifikat gilt trotzdem.
        Assert.True(LoopbackMcpConnection.Trusted(own, SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors, own));
        // Ein fremdes mit demselben Namen nicht, auch kein fehlendes, und ohne eigenes Zertifikat nur ein gültiges.
        Assert.False(LoopbackMcpConnection.Trusted(other, SslPolicyErrors.RemoteCertificateChainErrors, own));
        Assert.False(LoopbackMcpConnection.Trusted(null, SslPolicyErrors.RemoteCertificateNotAvailable, own));
        Assert.False(LoopbackMcpConnection.Trusted(other, SslPolicyErrors.RemoteCertificateNameMismatch, null));
        Assert.True(LoopbackMcpConnection.Trusted(other, SslPolicyErrors.None, null));

        static X509Certificate2 SelfSigned(string subject)
        {
            using var key = RSA.Create(2048);
            return new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        }
    }

    [Fact]
    public void The_owner_is_the_account_id_not_the_name()
    {
        Assert.Equal("oidc:https://issuer.example|abc", ChatService.OwnerOf(User("Max", "oidc:https://issuer.example|abc", AccessRole.Viewer)));
        // Eine Sitzung von vor dem Update hat keine Kennung: nichts speichern statt nach dem Namen zu gehen.
        Assert.Null(ChatService.OwnerOf(User("Max", null, AccessRole.Viewer)));
        // Reine Windows-Anmeldung ohne Sitzung: die SID, sonst der Kontoname.
        var windows = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, @"CORP\max"), new Claim(ClaimTypes.PrimarySid, "S-1-5-21-1-2-3-1001")], "Negotiate"));
        Assert.Equal("windows:S-1-5-21-1-2-3-1001", ChatService.OwnerOf(windows));
        var kerberos = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, @"corp\max")], "Kerberos"));
        Assert.Equal(@"windows:CORP\MAX", ChatService.OwnerOf(kerberos));
        // Die OIDC-Kennung nimmt den Aussteller mit, sub allein ist nur je Aussteller eindeutig.
        var oidc = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "abc", ClaimValueTypes.String, "https://issuer.example")], "oidc"));
        Assert.Equal("oidc:https://issuer.example|abc", AccessControl.OidcSubject(oidc));
    }

    [Fact]
    public async Task A_write_tool_waits_for_approval_runs_after_it_and_is_logged_as_chat()
    {
        await SetUpAsync();
        var audit = _app.Services.GetRequiredService<AuditService>();
        var user = User("carla", AccessRole.Operator);
        _app.Model.Script.Enqueue(_ => Call("s1", "start_device_scan"));

        var conversation = await AskAsync(user, new ChatConversationState(), new ChatMessage(ChatRole.User, "Scan the network devices."));

        var pending = Assert.Single(ChatService.PendingApprovals(conversation));
        Assert.Equal("start_device_scan", ((FunctionCallContent)pending.ToolCall).Name);
        Assert.DoesNotContain(conversation.Messages.SelectMany(m => m.Contents), c => c is FunctionResultContent);
        Assert.DoesNotContain(await audit.ListAsync(), e => e.Action == "Device scan started via MCP" && e.User == "carla");

        _app.Model.Script.Enqueue(messages => Say(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single(r => r.CallId == "s1").Result?.ToString() ?? ""));
        await AskAsync(user, conversation, ChatService.Answer([pending], new Dictionary<string, bool> { [pending.RequestId] = true }));

        Assert.Contains("Device scan started", conversation.Messages[^1].Text);
        Assert.Empty(ChatService.PendingApprovals(conversation));
        var entry = Assert.Single(await audit.ListAsync(), e => e.Action == "Device scan started via MCP" && e.User == "carla");
        Assert.Equal(AuditSource.Chat, entry.Source);
        Assert.Equal(AccessRole.Operator, entry.Role);

        // Die nächste Frage in derselben Unterhaltung führt die bestätigte Aktion nicht noch einmal aus, auch nicht nach dem Neuladen.
        _app.Model.Script.Enqueue(_ => Say("Nothing else to do."));
        await AskAsync(user, conversation, new ChatMessage(ChatRole.User, "Anything else?"));
        var reloaded = (await _app.Services.GetRequiredService<ChatService>().LoadAsync(user, conversation.Id!.Value))!;
        _app.Model.Script.Enqueue(_ => Say("Still nothing."));
        await AskAsync(user, reloaded, new ChatMessage(ChatRole.User, "And now?"));
        Assert.Equal("Still nothing.", reloaded.Messages[^1].Text);
        Assert.Single(await audit.ListAsync(), e => e.Action == "Device scan started via MCP" && e.User == "carla");
    }

    [Fact]
    public async Task A_declined_action_does_not_run()
    {
        await SetUpAsync();
        var audit = _app.Services.GetRequiredService<AuditService>();
        var user = User("dora", AccessRole.Operator);
        _app.Model.Script.Enqueue(_ => Call("s2", "start_device_scan"));
        var conversation = await AskAsync(user, new ChatConversationState(), new ChatMessage(ChatRole.User, "Scan the network devices."));
        var pending = Assert.Single(ChatService.PendingApprovals(conversation));

        _app.Model.Script.Enqueue(_ => Say("Not scanned."));
        await AskAsync(user, conversation, ChatService.Answer([pending], new Dictionary<string, bool>()));

        Assert.Equal("Not scanned.", conversation.Messages[^1].Text);
        Assert.DoesNotContain(await audit.ListAsync(), e => e.Action == "Device scan started via MCP" && e.User == "dora");

        _app.Model.Script.Enqueue(_ => Say("Fine."));
        await AskAsync(user, conversation, new ChatMessage(ChatRole.User, "Thanks."));
        Assert.Equal("Fine.", conversation.Messages[^1].Text);
        Assert.DoesNotContain(await audit.ListAsync(), e => e.Action == "Device scan started via MCP" && e.User == "dora");
    }

    [Fact]
    public async Task Without_sign_in_nothing_is_stored()
    {
        await SetUpAsync();
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var conversation = new ChatConversationState();

        // Mit eingerichteter Anmeldung bekommt ein anonymer Chat keine Werkzeuge; gespeichert wird so oder so nichts.
        var error = await Assert.ThrowsAsync<ChatException>(() => AskAsync(anonymous, conversation, new ChatMessage(ChatRole.User, "Hello?")));

        Assert.Contains("403", error.Message);
        Assert.Equal("Hello?", Assert.Single(conversation.Messages).Text);
        Assert.Null(conversation.Id);
        Assert.Null(ChatService.OwnerOf(anonymous));
        Assert.Null(await _app.Services.GetRequiredService<ChatService>().LoadAsync(anonymous, 1));
    }

    [Fact]
    public async Task Endpoint_errors_become_readable_messages()
    {
        await SetUpAsync();
        _app.Model.Script.Enqueue(_ => throw new HttpRequestException("connection refused"));
        var conversation = new ChatConversationState();
        var error = await Assert.ThrowsAsync<ChatException>(() => AskAsync(User("erik", AccessRole.Viewer), conversation, new ChatMessage(ChatRole.User, "Hello?")));
        Assert.Contains("connection refused", error.Message);
        // Die Frage bleibt in der Unterhaltung und in der Datenbank.
        Assert.Equal("Hello?", Assert.Single(conversation.Messages).Text);
        Assert.Single(await _app.Services.GetRequiredService<ChatHistoryService>().ListAsync(ChatService.OwnerOf(User("erik", AccessRole.Viewer))!));
    }

    [Fact]
    public async Task A_tool_call_that_ran_stays_when_the_answer_fails()
    {
        await SetUpAsync();
        var user = User("fritz", AccessRole.Operator);
        _app.Model.Script.Enqueue(_ => Call("f1", "list_subnets"));
        _app.Model.Script.Enqueue(_ => throw new HttpRequestException("connection reset"));
        var conversation = new ChatConversationState();
        await Assert.ThrowsAsync<ChatException>(() => AskAsync(user, conversation, new ChatMessage(ChatRole.User, "Subnets?")));

        // Der Aufruf ist gelaufen: er steht mit seinem Ergebnis im Verlauf, auch nach dem Neuladen.
        var contents = conversation.Messages.SelectMany(m => m.Contents).ToList();
        Assert.Contains(contents, c => c is FunctionCallContent { CallId: "f1" });
        Assert.Contains(contents, c => c is FunctionResultContent { CallId: "f1" });
        var restored = (await _app.Services.GetRequiredService<ChatService>().LoadAsync(user, conversation.Id!.Value))!;
        Assert.Contains(restored.Messages.SelectMany(m => m.Contents), c => c is FunctionResultContent { CallId: "f1" });

        // Die Folgefrage schickt den Aufruf als erledigt mit, statt ihn noch einmal auszulösen.
        _app.Model.Script.Enqueue(messages => Say(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Any(r => r.CallId == "f1") ? "known" : "missing"));
        await AskAsync(user, restored, new ChatMessage(ChatRole.User, "And?"));
        Assert.Equal("known", restored.Messages[^1].Text);
    }

    [Fact]
    public void An_aborted_answer_keeps_only_calls_with_a_result()
    {
        List<ChatMessage> partial =
        [
            new(ChatRole.Assistant, [new FunctionCallContent("done", "list_subnets"), new FunctionCallContent("open", "list_devices")]),
            new(ChatRole.Tool, [new FunctionResultContent("done", "[]")]),
            new(ChatRole.Assistant, "Half an ans"),
        ];
        var kept = ChatService.Settled(partial).ToList();
        Assert.Equal(["done"], kept.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Select(c => c.CallId));
        Assert.Equal("Half an ans", kept[^1].Text);
    }

    [Fact]
    public async Task The_connection_test_reports_a_timeout_instead_of_throwing()
    {
        await SetUpAsync();
        using var expired = new CancellationTokenSource();
        expired.Cancel();
        _app.Model.Script.Enqueue(_ => throw new TaskCanceledException());
        var endpoint = (await _app.Services.GetRequiredService<ChatSettingsStore>().EndpointAsync())!;

        var result = await _app.Services.GetRequiredService<ChatService>().TestAsync(endpoint, expired.Token);

        Assert.False(result.Reachable);
        Assert.Equal("The AI endpoint did not answer in time.", result.Message);
    }

    [Fact]
    public async Task The_api_key_is_stored_encrypted_and_never_shown()
    {
        await SetUpAsync();
        var settings = _app.Services.GetRequiredService<SettingsService>();
        var store = _app.Services.GetRequiredService<ChatSettingsStore>();
        Assert.NotEqual("secret-key", await settings.GetAsync(SettingKeys.ChatApiKey));
        Assert.True((await store.LoadAsync()).HasApiKey);
        Assert.Equal("secret-key", (await store.EndpointAsync())!.ApiKey);
        // null = unverändert, leer = entfernen.
        await store.SaveAsync(await store.LoadAsync(), apiKey: null);
        Assert.Equal("secret-key", (await store.EndpointAsync())!.ApiKey);
        await store.SaveAsync(await store.LoadAsync(), apiKey: "");
        Assert.Null((await store.EndpointAsync())!.ApiKey);
        var current = await store.LoadAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(current with { Endpoint = "ftp://x" }, null));
    }

    [Fact]
    public void The_reading_tools_exist_and_do_not_change_anything()
    {
        var tools = McpSetup.BuiltInToolTypes.SelectMany(t => t.GetMethods())
            .Select(m => m.GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false).OfType<ModelContextProtocol.Server.McpServerToolAttribute>().FirstOrDefault())
            .OfType<ModelContextProtocol.Server.McpServerToolAttribute>()
            .ToDictionary(a => a.Name!);
        foreach (var name in ChatService.ReadingTools)
        {
            Assert.True(tools.TryGetValue(name, out var tool), name);
            Assert.False(tool.Destructive, name);
        }
    }

    [Fact]
    public void The_token_carries_name_role_and_area_but_nothing_else()
    {
        var copy = ChatTokenStore.Copy(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, "otto"), new Claim(AccessControl.RoleClaim, "Operator"), new Claim(AccessControl.ScopedClaim, "1"),
            new Claim(AccessControl.ScopeClaim, "Büro"), new Claim("groups", "secret-group"),
        ], "Test")));
        Assert.Equal("otto", copy.Identity!.Name);
        Assert.Equal(AccessRole.Operator, AccessControl.RoleOf(copy));
        Assert.Equal(["Büro"], AccessControl.ScopeOf(copy));
        Assert.Equal(ChatTokenStore.AccessMethod, copy.FindFirst(AccessControl.AccessClaim)!.Value);
        Assert.Null(copy.FindFirst("groups"));
    }

    [Fact]
    public void A_token_expires()
    {
        var time = new ManualTime();
        var tokens = new ChatTokenStore(time);
        var token = tokens.Issue(User("otto", AccessRole.Operator));
        Assert.NotNull(tokens.Validate(token));
        time.Now += ChatTokenStore.Lifetime;
        Assert.Null(tokens.Validate(token));
    }

    [Theory]
    [InlineData("http://[::]:5100", "http://localhost:5100/")]
    [InlineData("http://0.0.0.0:5100", "http://localhost:5100/")]
    [InlineData("http://+:5100", "http://localhost:5100/")]
    [InlineData("http://*:5100", "http://localhost:5100/")]
    [InlineData("https://192.0.2.5:5101", "https://192.0.2.5:5101/")]
    [InlineData("unix:/tmp/inventory.sock", null)]
    public void Server_addresses_become_loopback_addresses(string address, string? expected) =>
        Assert.Equal(expected, LoopbackMcpConnection.Loopback(address)?.ToString());

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

/// <summary>Der Schalter unter Einstellungen → KI-Chat: aus, bis ihn ein Administrator einschaltet, und ohne Neustart.</summary>
public sealed class ChatSwitchTests(ChatTests.DisabledApp app) : IClassFixture<ChatTests.DisabledApp>
{
    [Fact]
    public async Task The_switch_in_the_app_turns_the_chat_on_and_off_without_a_restart()
    {
        var chatSwitch = app.Services.GetRequiredService<ChatSwitch>();
        var user = ChatTests.User("otto", AccessRole.Operator);
        var token = app.Services.GetRequiredService<ChatTokenStore>().Issue(user);
        var switched = 0;
        chatSwitch.Changed += () => switched++;

        // Aus: Chat-Tokens gelten nicht, und der Chat antwortet nicht, auch wenn eine Leiste noch offen ist.
        Assert.False(await chatSwitch.IsEnabledAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await ChatTests.PostAsync(app, "chat_anything"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ChatTests.PostAsync(app, token));
        var chat = app.Services.GetRequiredService<ChatService>();
        var error = await Assert.ThrowsAsync<ChatException>(async () =>
        {
            await foreach (var _ in chat.SendAsync(user, new ChatConversationState(), new ChatMessage(ChatRole.User, "Hello?"), new ChatContext("", CultureInfo.InvariantCulture)))
            {
            }
        });
        Assert.Equal("The AI chat is switched off.", error.Message);

        await chatSwitch.SetAsync(true);
        Assert.True(await chatSwitch.IsEnabledAsync());
        Assert.Equal(HttpStatusCode.OK, await ChatTests.PostAsync(app, token));

        await chatSwitch.SetAsync(false);
        Assert.Equal(HttpStatusCode.Unauthorized, await ChatTests.PostAsync(app, token));
        // Offene Fenster erfahren beides sofort: Knopf und Leiste erscheinen oder verschwinden.
        Assert.Equal(2, switched);
    }
}

/// <summary>Der Verlauf in der Datenbank: Besitzer, Reihenfolge, Aufbewahrung.</summary>
public sealed class ChatHistoryTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Conversations_belong_to_their_owner_and_old_ones_are_removed()
    {
        using var db = new TestDb();
        var time = new ManualTime();
        var history = new ChatHistoryService(db, time);
        var old = await history.CreateAsync("alice", "  first\n question  ");
        Assert.True(await history.AppendAsync("alice", old, [new("user", "{}"), new("assistant", "{}")]));
        Assert.False(await history.AppendAsync("bob", old, [new("user", "{}")]));
        Assert.Null(await history.MessagesAsync("bob", old));
        Assert.Equal(["user", "assistant"], (await history.MessagesAsync("alice", old))!.Select(m => m.Role));
        Assert.Equal("first question", (await history.ListAsync("alice")).Single().Title);

        time.Now = time.Now.AddDays(100);
        var recent = await history.CreateAsync("alice", new string('x', 200));
        Assert.Equal(ChatHistoryService.MaxTitleLength, (await history.ListAsync("alice")).First().Title.Length);
        Assert.Equal(1, await history.CleanupAsync(90));
        Assert.Equal([recent], (await history.ListAsync("alice")).Select(c => c.Id));
        Assert.Equal(0, await history.CleanupAsync(0));
        Assert.Equal(1, await history.DeleteAllAsync("alice"));
    }

    [Fact]
    public async Task Simultaneous_answers_get_their_own_numbers()
    {
        using var db = new TestDb();
        var history = new ChatHistoryService(db, TimeProvider.System);
        var id = await history.CreateAsync("alice", "two tabs");

        var appended = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => history.AppendAsync("alice", id, [new("user", $"{{\"n\":{i}}}"), new("assistant", "{}")]))));

        Assert.All(appended, Assert.True);
        Assert.Equal(40, (await history.MessagesAsync("alice", id))!.Count);
    }
}
