using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Chat;

namespace Inventory.Server.Photos;

/// <summary>Die Einstellungen der Fotoauswertung, wie die Seite sie zeigt; der Schlüssel selbst verlässt den Server nie.</summary>
/// <param name="Endpoint">Eigener Endpunkt; null = der des KI-Chats.</param>
/// <param name="Model">Modell; null = das des KI-Chats, nur ohne eigenen Endpunkt.</param>
/// <param name="Details">Jedes gefundene Gerät vergrößert ein zweites Mal lesen.</param>
public sealed record PhotoReadingSettings(bool Enabled, string? Endpoint, string? Model, bool HasApiKey, bool Details = true);

public sealed class PhotoReadingStore(SettingsService settings, ISecretProtector protector, ChatSettingsStore chat)
{
    public async Task<PhotoReadingSettings> LoadAsync(CancellationToken ct = default) => new(
        bool.TryParse(await settings.GetAsync(SettingKeys.PhotoReadingEnabled, ct), out var enabled) && enabled,
        Trimmed(await settings.GetAsync(SettingKeys.PhotoReadingEndpoint, ct)),
        Trimmed(await settings.GetAsync(SettingKeys.PhotoReadingModel, ct)),
        !string.IsNullOrEmpty(await settings.GetAsync(SettingKeys.PhotoReadingApiKey, ct)),
        !bool.TryParse(await settings.GetAsync(SettingKeys.PhotoReadingDetails, ct), out var details) || details);

    /// <param name="apiKey">null = unverändert, leer = entfernen. Ohne eigenen Endpunkt wird er immer entfernt.</param>
    public async Task SaveAsync(PhotoReadingSettings value, string? apiKey, CancellationToken ct = default)
    {
        var endpoint = Trimmed(value.Endpoint)?.TrimEnd('/');
        if (endpoint is not null && ChatSettingsStore.ParseEndpoint(endpoint) is null)
            throw new ArgumentException("The endpoint must be an absolute http or https address.", nameof(value));
        if (endpoint is null)
            apiKey = "";
        await settings.SetAsync(SettingKeys.PhotoReadingEndpoint, endpoint, ct);
        await settings.SetAsync(SettingKeys.PhotoReadingModel, Trimmed(value.Model), ct);
        await settings.SetAsync(SettingKeys.PhotoReadingDetails, value.Details ? bool.TrueString : bool.FalseString, ct);
        if (apiKey is not null)
            await settings.SetAsync(SettingKeys.PhotoReadingApiKey, apiKey.Trim() is { Length: > 0 } key ? protector.Protect(key) : null, ct);
        // Zuletzt: Eingeschaltet gilt erst, wenn die Werte schon gespeichert sind.
        await settings.SetAsync(SettingKeys.PhotoReadingEnabled, value.Enabled ? bool.TrueString : bool.FalseString, ct);
    }

    /// <summary>Wohin die Fotos gehen; null, solange ausgeschaltet oder unvollständig.</summary>
    public async Task<ChatEndpoint?> EndpointAsync(CancellationToken ct = default) =>
        await LoadAsync(ct) is { Enabled: true } current ? await ResolveAsync(current.Endpoint, current.Model, null, ct) : null;

    /// <summary>
    /// Endpunkt, Modell und Schlüssel zu den angegebenen Werten, auch zu noch nicht gespeicherten. Der Schlüssel des KI-Chats geht
    /// nur an den Endpunkt des KI-Chats, nie an einen eigenen.
    /// </summary>
    /// <param name="apiKey">null = der gespeicherte.</param>
    public async Task<ChatEndpoint?> ResolveAsync(string? endpoint, string? model, string? apiKey, CancellationToken ct = default)
    {
        if (Trimmed(endpoint) is not { } own)
            return await chat.EndpointAsync(ct) is { } shared ? shared with { Model = Trimmed(model) ?? shared.Model } : null;
        if (ChatSettingsStore.ParseEndpoint(own) is not { } url || Trimmed(model) is not { } name)
            return null;
        apiKey ??= await settings.GetAsync(SettingKeys.PhotoReadingApiKey, ct) is { Length: > 0 } stored ? protector.Unprotect(stored) : null;
        return new ChatEndpoint(url, name, string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim());
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
