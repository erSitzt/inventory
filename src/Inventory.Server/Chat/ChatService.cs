using System.ClientModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Localization;
using ModelContextProtocol;
using ModelContextProtocol.Client;

namespace Inventory.Server.Chat;

#pragma warning disable MEAI001 // Freigabe von Werkzeugaufrufen: in Microsoft.Extensions.AI noch als experimentell markiert.

/// <summary>Eine Unterhaltung, wie die Leiste sie hält: gespeicherte Nummer und alle Nachrichten ohne die Systemnachricht.</summary>
public sealed class ChatConversationState
{
    public int? Id { get; set; }
    public List<ChatMessage> Messages { get; } = [];
}

/// <summary>Was der Chat über die Umgebung der Frage weiß: die geöffnete Seite und die Sprache der Oberfläche.</summary>
public sealed record ChatContext(string Page, CultureInfo Culture);

/// <summary>Ein Fehler, den die Leiste so anzeigt, wie er ist.</summary>
public sealed class ChatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Der KI-Chat: schickt die Unterhaltung an den eingestellten Endpunkt und gibt dem Modell die Werkzeuge des eigenen
/// MCP-Servers, aufgerufen im Namen des angemeldeten Benutzers. Lesende Werkzeuge laufen direkt; alle anderen kommen als
/// Freigabeanfrage zurück und laufen erst, wenn der Benutzer zustimmt.
/// </summary>
public sealed class ChatService(ChatSwitch chatSwitch, ChatSettingsStore settings, IChatClientFactory clients, IMcpConnection mcp, ChatTokenStore tokens,
    ChatHistoryService history, ILoggerFactory loggers, IStringLocalizer<SharedResource> L)
{
    private static JsonSerializerOptions Json => AIJsonUtilities.DefaultOptions;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _titles = new(StringComparer.Ordinal);

    /// <summary>Lesbarer Name eines Werkzeugs (Titel aus dem MCP-Server), sobald der Chat die Werkzeuge einmal geladen hat.</summary>
    public string TitleOf(string tool) => _titles.GetValueOrDefault(tool, tool);

    /// <summary>
    /// Wem Unterhaltungen gehören: die unveränderliche Kennung des Kontos, nicht der Name (bei OIDC kann das ein Anzeigename
    /// sein, den zwei Konten teilen). null heißt, es wird nichts gespeichert: ohne Anmeldung (sonst sähe jeder Besucher die
    /// Fragen und Ergebnisse der anderen) und bei einer Sitzung von vor diesem Update, bis zur nächsten Anmeldung.
    /// </summary>
    public static string? OwnerOf(ClaimsPrincipal user)
    {
        if (user.Identity is not { IsAuthenticated: true } identity)
            return null;
        if (user.FindFirst(AccessControl.SubjectClaim)?.Value is { Length: > 0 } subject)
            return subject;
        // Reine Windows-Anmeldung ohne Sitzungs-Cookie: das Windows-Konto selbst.
        return identity.AuthenticationType is "Negotiate" or "Kerberos" or "NTLM" ? AccessControl.WindowsSubject(user) : null;
    }

    /// <summary>
    /// Schickt <paramref name="input"/> (eine Frage oder die Antworten auf Freigabeanfragen) und liefert die Antwort Stück für
    /// Stück. Danach stehen die neuen Nachrichten in <paramref name="conversation"/> und in der Datenbank, auch bei einem Abbruch.
    /// </summary>
    public async IAsyncEnumerable<ChatResponseUpdate> SendAsync(ClaimsPrincipal user, ChatConversationState conversation, ChatMessage input, ChatContext context,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        // Eine offene Leiste kann das Ausschalten überleben, bis ihr Fenster davon erfährt.
        if (!await chatSwitch.IsEnabledAsync(ct))
            throw new ChatException(L["The AI chat is switched off."]);
        var endpoint = await settings.EndpointAsync(ct) ?? throw new ChatException(L["The AI chat is not set up yet: an administrator enters the endpoint and the model under Settings > AI chat."]);
        var current = await settings.LoadAsync(ct);
        var owner = OwnerOf(user);
        if (owner is not null)
            conversation.Id ??= await history.CreateAsync(owner, input.Text is { Length: > 0 } text ? text : L["Conversation"], ct);
        var saved = conversation.Messages.Count;
        conversation.Messages.Add(input);
        var token = tokens.Issue(user);
        McpClient? client = null;
        var updates = new List<ChatResponseUpdate>();
        var complete = false;
        try
        {
            (client, var tools) = await ToolsAsync(token, ct);
            using var chat = new ChatClientBuilder(clients.Create(endpoint))
                .UseFunctionInvocation(loggers, invoking =>
                {
                    invoking.MaximumIterationsPerRequest = current.MaxToolRounds;
                    invoking.AllowConcurrentInvocation = false;
                })
                .Build();
            List<ChatMessage> messages = [new(ChatRole.System, SystemPrompt(user, context, current.Instructions)), .. ForModel(conversation.Messages)];
            var options = new ChatOptions { Tools = tools, ModelId = endpoint.Model };
            await using (var stream = Stream(chat, messages, options, ct).GetAsyncEnumerator(ct))
            {
                while (await stream.MoveNextAsync())
                {
                    updates.Add(stream.Current);
                    yield return stream.Current;
                }
            }
            conversation.Messages.AddRange(updates.ToChatResponse().Messages);
            complete = true;
        }
        finally
        {
            // Bricht die Antwort ab (Fehler des Endpunkts, Stopp), bleibt, was schon gelaufen ist: sonst fehlte ein ausgeführter
            // Aufruf im Verlauf, die Anzeige wüsste nichts davon, und eine Folgefrage könnte ihn wiederholen.
            if (!complete && updates.Count > 0)
                conversation.Messages.AddRange(Settled(updates.ToChatResponse().Messages));
            tokens.Revoke(token);
            if (client is not null)
                await client.DisposeAsync();
            // Auch nach einem Fehler: die Frage bleibt in der Unterhaltung, damit sie nach dem Neuladen nicht fehlt.
            if (owner is not null && conversation.Id is { } id)
                await history.AppendAsync(owner, id, conversation.Messages.Skip(saved).Select(Store), CancellationToken.None);
        }
    }

    /// <summary>
    /// Was von einer abgebrochenen Antwort bleibt: Text und Aufrufe mit Ergebnis. Ein Aufruf ohne Ergebnis (nicht gelaufen)
    /// und eine Freigabeanfrage ohne Antwort fallen weg; das Modell lehnte einen Verlauf mit offenem Aufruf sonst ab.
    /// </summary>
    public static IEnumerable<ChatMessage> Settled(IEnumerable<ChatMessage> messages)
    {
        var list = messages.ToList();
        var results = list.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet(StringComparer.Ordinal);
        foreach (var message in list)
        {
            var contents = message.Contents.Where(c => c switch
            {
                FunctionCallContent call => results.Contains(call.CallId),
                ToolApprovalRequestContent { ToolCall: FunctionCallContent call } => results.Contains(call.CallId),
                _ => true,
            }).ToList();
            if (contents.Count == message.Contents.Count)
                yield return message;
            else if (contents.Count > 0)
                yield return new ChatMessage(message.Role, contents) { AuthorName = message.AuthorName, MessageId = message.MessageId };
        }
    }

    /// <summary>
    /// Der Verlauf, wie er ans Modell geht: Freigabeanfragen und -antworten, deren Aufruf schon ein Ergebnis hat, fallen weg
    /// (der Aufruf und sein Ergebnis stehen danach im Verlauf). Sonst hält die Werkzeugschleife sie für offen und bricht ab.
    /// Die gespeicherten Nachrichten bleiben unverändert, damit die Anzeige zeigt, was bestätigt wurde.
    /// </summary>
    public static IEnumerable<ChatMessage> ForModel(IReadOnlyList<ChatMessage> messages)
    {
        var settled = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet(StringComparer.Ordinal);
        foreach (var message in messages)
        {
            var contents = message.Contents.Where(c => c switch
            {
                ToolApprovalRequestContent { ToolCall: FunctionCallContent call } => !settled.Contains(call.CallId),
                ToolApprovalResponseContent { ToolCall: FunctionCallContent call } => !settled.Contains(call.CallId),
                _ => true,
            }).ToList();
            if (contents.Count == message.Contents.Count)
                yield return message;
            else if (contents.Count > 0)
                yield return new ChatMessage(message.Role, contents) { AuthorName = message.AuthorName, MessageId = message.MessageId };
        }
    }

    /// <summary>Die Antwort des Endpunkts, mit verständlichen Fehlern statt der rohen Ausnahmen des SDK.</summary>
    private async IAsyncEnumerable<ChatResponseUpdate> Stream(IChatClient chat, List<ChatMessage> messages, ChatOptions options, [EnumeratorCancellation] CancellationToken ct)
    {
        var stream = chat.GetStreamingResponseAsync(messages, options, ct).GetAsyncEnumerator(ct);
        await using (stream)
        {
            while (true)
            {
                ChatResponseUpdate update;
                try
                {
                    if (!await stream.MoveNextAsync())
                        yield break;
                    update = stream.Current;
                }
                catch (Exception ex) when (Describe(ex) is { } message && !ct.IsCancellationRequested)
                {
                    throw new ChatException(message, ex);
                }
                yield return update;
            }
        }
    }

    private async Task<(McpClient Client, List<AITool> Tools)> ToolsAsync(string token, CancellationToken ct)
    {
        McpClient? client = null;
        try
        {
            client = await mcp.ConnectAsync(token, ct);
            var listed = await client.ListToolsAsync(cancellationToken: ct);
            foreach (var tool in listed)
                _titles[tool.Name] = tool.ProtocolTool.Title ?? tool.ProtocolTool.Annotations?.Title ?? tool.Name;
            var tools = listed.Select(Wrap).ToList();
            return (client, tools);
        }
        catch (Exception ex) when (ex is HttpRequestException or McpException or InvalidOperationException or IOException && !ct.IsCancellationRequested)
        {
            if (client is not null)
                await client.DisposeAsync();
            throw new ChatException(L["The chat cannot reach the Inventory MCP server: {0}", ex.Message], ex);
        }
    }

    /// <summary>
    /// Werkzeuge, die nichts ändern, aber nicht als ReadOnly markiert sind, weil sie die Rechner jetzt lesen (Protokolldateien,
    /// Ereignisse); sie schreiben nur einen Protokolleintrag über den Zugriff. Die Annotationen unterscheiden sie nicht von
    /// Scans oder Wecken; darum diese Liste. Nicht hierher gehören check_reachability (setzt den Online-Status) und
    /// find_free_ips (merkt sich antwortende Adressen als belegt): sie ändern Daten und brauchen die Bestätigung.
    /// </summary>
    public static readonly IReadOnlySet<string> ReadingTools = new HashSet<string>(StringComparer.Ordinal)
    {
        "list_logs", "read_log", "search_logs", "query_event_log",
    };

    /// <summary>Was nur liest, läuft ohne Rückfrage; alles andere (auch Werkzeuge aus Plugins) erst nach Zustimmung.</summary>
    public static AITool Wrap(McpClientTool tool) =>
        tool.ProtocolTool.Annotations?.ReadOnlyHint == true || ReadingTools.Contains(tool.Name) ? tool : new ApprovalRequiredAIFunction(tool);

    /// <summary>Freigabeanfragen der letzten Antwort, auf die noch keine Antwort folgt.</summary>
    public static List<ToolApprovalRequestContent> PendingApprovals(ChatConversationState conversation)
    {
        var answered = conversation.Messages.SelectMany(m => m.Contents).OfType<ToolApprovalResponseContent>().Select(r => r.RequestId).ToHashSet(StringComparer.Ordinal);
        var last = conversation.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant);
        return last is null || conversation.Messages[^1].Role != ChatRole.Assistant
            ? []
            : [.. conversation.Messages.SkipWhile(m => m != last).SelectMany(m => m.Contents).OfType<ToolApprovalRequestContent>().Where(r => !answered.Contains(r.RequestId))];
    }

    /// <summary>Die offenen Anfragen, die der Benutzer bestätigen muss (die übrigen gibt <see cref="Answer"/> mit frei).</summary>
    public static List<ToolApprovalRequestContent> Confirmations(ChatConversationState conversation) =>
        [.. PendingApprovals(conversation).Where(r => r.RequiresConfirmation)];

    /// <summary>
    /// Die Antwort auf die offenen Freigabeanfragen als nächste Nachricht. Anfragen, die keine Bestätigung brauchen (ein lesendes
    /// Werkzeug im selben Schritt wie ein schreibendes), werden zusammen mit den bestätigten freigegeben.
    /// </summary>
    public static ChatMessage Answer(IEnumerable<ToolApprovalRequestContent> pending, IReadOnlyDictionary<string, bool> decisions) =>
        new(ChatRole.User, [.. pending.Select(request => (AIContent)request.CreateResponse(
            !request.RequiresConfirmation || decisions.GetValueOrDefault(request.RequestId),
            request.RequiresConfirmation && !decisions.GetValueOrDefault(request.RequestId) ? "The user declined this action." : null))]);

    /// <summary>Eine gespeicherte Unterhaltung, wie die Leiste sie wieder aufnimmt; null, wenn sie dem Benutzer nicht gehört.</summary>
    public async Task<ChatConversationState?> LoadAsync(ClaimsPrincipal user, int id, CancellationToken ct = default)
    {
        if (OwnerOf(user) is not { } owner || await history.MessagesAsync(owner, id, ct) is not { } stored)
            return null;
        var conversation = new ChatConversationState { Id = id };
        conversation.Messages.AddRange(stored.Select(Restore).OfType<ChatMessage>());
        return conversation;
    }

    public static ChatStoredMessage Store(ChatMessage message) => new(message.Role.Value, JsonSerializer.Serialize(message, Json));

    public static ChatMessage? Restore(ChatStoredMessage stored)
    {
        try
        {
            return JsonSerializer.Deserialize<ChatMessage>(stored.Content, Json);
        }
        catch (JsonException)
        {
            // Eine Nachricht, die eine spätere Version anders schreibt, soll die übrige Unterhaltung nicht unlesbar machen.
            return null;
        }
    }

    /// <summary>Prüft Endpunkt und Modell mit einem Testwerkzeug: Antwortet es, und ruft es Werkzeuge auf?</summary>
    public async Task<ChatTestResult> TestAsync(ChatEndpoint endpoint, CancellationToken ct = default)
    {
        using var chat = clients.Create(endpoint);
        var called = false;
        var ping = AIFunctionFactory.Create(() => { called = true; return "pong"; }, "inventory_ping", "Answers pong. Call it when asked to test the connection.");
        try
        {
            var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "Call the tool inventory_ping once, then answer with the single word OK.")],
                new ChatOptions { Tools = [ping], ModelId = endpoint.Model }, ct);
            called |= response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Any(c => c.Name == "inventory_ping");
            return new ChatTestResult(true, called, called ? L["The endpoint answers and the model calls tools."].Value : L["The endpoint answers, but the model did not call the test tool. The chat needs a model with function calling."].Value);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Der Test läuft mit einer Frist: abgelaufen heißt, der Endpunkt hat nicht rechtzeitig geantwortet.
            return new ChatTestResult(false, false, L["The AI endpoint did not answer in time."].Value);
        }
        catch (Exception ex) when (Describe(ex) is { } message)
        {
            return new ChatTestResult(false, false, message);
        }
    }

    /// <summary>Verständliche Meldung zu einem Fehler des Endpunkts; null für Fehler, die nicht vom Endpunkt kommen.</summary>
    public string? Describe(Exception ex) => ex switch
    {
        ClientResultException { Status: 401 or 403 } c => L["The AI endpoint refused the request ({0}). Check the API key.", c.Status].Value,
        ClientResultException { Status: 404 } => L["The AI endpoint or the model was not found (404). Check the address and the model name."].Value,
        ClientResultException { Status: 429 } => L["The AI endpoint is busy or the quota is used up (429). Try again later."].Value,
        ClientResultException c => L["The AI endpoint answered with an error ({0}): {1}", c.Status, c.Message].Value,
        HttpRequestException => L["The AI endpoint cannot be reached: {0}", ex.Message].Value,
        TaskCanceledException or TimeoutException => L["The AI endpoint did not answer in time."].Value,
        _ => null,
    };

    private static string SystemPrompt(ClaimsPrincipal user, ChatContext context, string? instructions)
    {
        var role = AccessControl.RoleOf(user);
        var prompt = $"""
            You are the assistant built into Inventory, a web application for the inventory of Windows computers, software, updates,
            network devices and IP subnets, for software deployment, event logs and log files.
            Answer from what the tools return; never invent computers, devices, users or addresses. Look things up with the tools
            instead of guessing, and say so when a tool gives no answer or refuses.
            Tools that change something (scans, wake-up, deployments, reservations) are shown to the user for confirmation before
            they run. Propose such actions only when the user asks for them, and say clearly what will happen.
            Keep answers short. Use Markdown; lists of several items as tables.
            Answer in {context.Culture.EnglishName} unless the user writes in another language.
            {(user.Identity?.IsAuthenticated == true
                ? $"The user is signed in as {user.Identity.Name}{(role == AccessRole.None ? "" : $" with the role {role}")}."
                : "Sign-in is switched off on this server.")}
            The user is looking at the page /{context.Page.TrimStart('/')} (numbers in the path are ids of computers, devices, packages and so on).
            Today is {DateTime.Now.ToString("D", CultureInfo.InvariantCulture)}.
            """;
        return string.IsNullOrWhiteSpace(instructions) ? prompt : prompt + "\n\nInstructions from the administrator:\n" + instructions.Trim();
    }
}

public sealed record ChatTestResult(bool Reachable, bool CallsTools, string Message);
