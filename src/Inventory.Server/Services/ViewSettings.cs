using System.Text.Json;
using Microsoft.JSInterop;

namespace Inventory.Server.Services;

/// <summary>
/// Ansichtseinstellungen des Benutzers (z. B. Zeilen pro Seite) im localStorage des Browsers, je Schlüssel als JSON.
/// Ohne Browserspeicher (Prerendering, gesperrter Speicher) gibt es den Standard und Speichern entfällt still.
/// </summary>
public sealed class ViewSettings(IJSRuntime js)
{
    private const string Prefix = "inventory.view.";

    public async Task<T?> GetAsync<T>(string key)
    {
        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", Prefix + key);
            return json is null ? default : JsonSerializer.Deserialize<T>(json);
        }
        catch (Exception e) when (e is JSException or JsonException or InvalidOperationException)
        {
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value)
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", Prefix + key, JsonSerializer.Serialize(value));
        }
        catch (Exception e) when (e is JSException or InvalidOperationException or JSDisconnectedException)
        {
        }
    }
}
