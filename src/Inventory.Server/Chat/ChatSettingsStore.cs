using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;

namespace Inventory.Server.Chat;

/// <summary>Die Einstellungen des Chats, wie die Seite sie zeigt; der Schlüssel selbst verlässt den Server nie.</summary>
public sealed record ChatSettings(string? Endpoint, string? Model, bool HasApiKey, int MaxToolRounds, int RetentionDays, string? McpUrl, string? Instructions)
{
    /// <summary>Endpunkt und Modell eingetragen: erst dann erscheint der Chat.</summary>
    public bool Configured => !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(Model);
}

/// <summary>Was der Chat für eine Anfrage an den Endpunkt braucht, samt entschlüsseltem Schlüssel.</summary>
public sealed record ChatEndpoint(Uri Url, string Model, string? ApiKey);

public sealed class ChatSettingsStore(SettingsService settings, ISecretProtector protector)
{
    /// <summary>Nach dem Speichern: der Knopf in der Kopfleiste erscheint oder verschwindet ohne Neuladen.</summary>
    public event Action? Changed;

    public async Task<ChatSettings> LoadAsync(CancellationToken ct = default) => new(
        Trimmed(await settings.GetAsync(SettingKeys.ChatEndpoint, ct)),
        Trimmed(await settings.GetAsync(SettingKeys.ChatModel, ct)),
        !string.IsNullOrEmpty(await settings.GetAsync(SettingKeys.ChatApiKey, ct)),
        await settings.GetChatMaxToolRoundsAsync(ct),
        await settings.GetChatRetentionDaysAsync(ct),
        Trimmed(await settings.GetAsync(SettingKeys.ChatMcpUrl, ct)),
        Trimmed(await settings.GetAsync(SettingKeys.ChatInstructions, ct)));

    /// <param name="apiKey">null = unverändert, leer = entfernen.</param>
    public async Task SaveAsync(ChatSettings value, string? apiKey, CancellationToken ct = default)
    {
        if (Trimmed(value.Endpoint) is { } endpoint && ParseEndpoint(endpoint) is null)
            throw new ArgumentException("The endpoint must be an absolute http or https address.", nameof(value));
        if (Trimmed(value.McpUrl) is { } mcp && ParseEndpoint(mcp) is null)
            throw new ArgumentException("The MCP address must be an absolute http or https address.", nameof(value));
        await settings.SetAsync(SettingKeys.ChatEndpoint, Trimmed(value.Endpoint)?.TrimEnd('/'), ct);
        await settings.SetAsync(SettingKeys.ChatModel, Trimmed(value.Model), ct);
        await settings.SetChatMaxToolRoundsAsync(value.MaxToolRounds, ct);
        await settings.SetChatRetentionDaysAsync(value.RetentionDays, ct);
        await settings.SetAsync(SettingKeys.ChatMcpUrl, Trimmed(value.McpUrl), ct);
        await settings.SetAsync(SettingKeys.ChatInstructions, Trimmed(value.Instructions), ct);
        if (apiKey is not null)
            await settings.SetAsync(SettingKeys.ChatApiKey, apiKey.Trim() is { Length: > 0 } key ? protector.Protect(key) : null, ct);
        Changed?.Invoke();
    }

    /// <summary>Endpunkt, Modell und Schlüssel für eine Anfrage; null, solange nicht beides eingetragen ist.</summary>
    public async Task<ChatEndpoint?> EndpointAsync(CancellationToken ct = default)
    {
        var current = await LoadAsync(ct);
        if (!current.Configured || ParseEndpoint(current.Endpoint!) is not { } url)
            return null;
        var stored = await settings.GetAsync(SettingKeys.ChatApiKey, ct);
        return new ChatEndpoint(url, current.Model!, string.IsNullOrEmpty(stored) ? null : protector.Unprotect(stored));
    }

    /// <summary>Der gespeicherte Schlüssel, entschlüsselt; für den Verbindungstest mit Werten, die noch nicht gespeichert sind.</summary>
    public async Task<string?> ApiKeyAsync(CancellationToken ct = default) =>
        await settings.GetAsync(SettingKeys.ChatApiKey, ct) is { Length: > 0 } stored ? protector.Unprotect(stored) : null;

    /// <summary>
    /// Eine Adresse fürs Protokoll: ohne Benutzerinfo (https://name:geheim@…) und ohne die Werte der Abfrage, in denen
    /// manche Anbieter Schlüssel erwarten.
    /// </summary>
    public static string? ForLog(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped) + (uri.Query.Length > 1 ? "?…" : "")
            : url;

    public static Uri? ParseEndpoint(string value) =>
        Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? uri : null;

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
