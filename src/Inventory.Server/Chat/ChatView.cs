using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Inventory.Server.Chat;

#pragma warning disable MEAI001 // Freigabe von Werkzeugaufrufen (experimentell in Microsoft.Extensions.AI)

/// <summary>Was die Chat-Leiste aus Werkzeugaufrufen, Ergebnissen und Freigaben anzeigt.</summary>
public static class ChatView
{
    public const int MaxResultLength = 4000;

    /// <summary>Ergebnisse nach Aufruf, damit jede Werkzeugzeile ihr Ergebnis findet.</summary>
    public static Dictionary<string, FunctionResultContent> Results(IEnumerable<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().GroupBy(r => r.CallId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

    /// <summary>Aufrufe, die der Benutzer abgelehnt hat.</summary>
    public static HashSet<string> Declined(IEnumerable<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents).OfType<ToolApprovalResponseContent>()
            .Where(r => !r.Approved && r.ToolCall is FunctionCallContent).Select(r => ((FunctionCallContent)r.ToolCall).CallId).ToHashSet(StringComparer.Ordinal);

    /// <summary>Aufrufe, die erst nach einer Bestätigung liefen.</summary>
    public static HashSet<string> Approved(IEnumerable<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents).OfType<ToolApprovalResponseContent>()
            .Where(r => r.Approved && r.ToolCall is FunctionCallContent).Select(r => ((FunctionCallContent)r.ToolCall).CallId).ToHashSet(StringComparer.Ordinal);

    public static IEnumerable<(string Name, string Value)> Arguments(FunctionCallContent call) =>
        (call.Arguments ?? new Dictionary<string, object?>()).Select(a => (a.Key, Value(a.Value)));

    public static string Value(object? value) => value switch
    {
        null => "–",
        string s => s,
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() ?? "",
        JsonElement e => e.GetRawText(),
        _ => JsonSerializer.Serialize(value, AIJsonUtilities.DefaultOptions),
    };

    /// <summary>Der Text eines Ergebnisses: die Textteile der MCP-Antwort, sonst das JSON; gekürzt.</summary>
    public static string Text(FunctionResultContent result)
    {
        var text = result.Result switch
        {
            JsonElement { ValueKind: JsonValueKind.Object } e when e.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array =>
                string.Join("\n", content.EnumerateArray()
                    .Where(c => c.ValueKind == JsonValueKind.Object && c.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                    .Select(c => c.GetProperty("text").GetString())),
            var other => Value(other),
        };
        return text.Length > MaxResultLength ? text[..MaxResultLength] + " …" : text;
    }

    public static bool IsError(FunctionResultContent result) =>
        result.Exception is not null
        || result.Result is JsonElement { ValueKind: JsonValueKind.Object } e && e.TryGetProperty("isError", out var error) && error.ValueKind == JsonValueKind.True;
}
