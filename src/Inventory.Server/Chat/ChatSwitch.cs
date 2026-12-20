using Inventory.Core.Model;
using Inventory.Data.Services;
using Microsoft.Extensions.Options;

namespace Inventory.Server.Chat;

/// <summary>
/// Der Schalter des KI-Chats unter Einstellungen → KI-Chat. Ausgeschaltet ist der Chat unsichtbar: kein Knopf, keine Leiste,
/// keine Berechtigung, keine Hilfe, und der MCP-Server nimmt keine Chat-Tokens an. Zu sehen ist dann nur der Schalter selbst.
/// </summary>
public sealed class ChatSwitch(SettingsService settings, IOptions<InventoryOptions> options)
{
    /// <summary>Nach dem Umschalten: Knopf und Leiste erscheinen oder verschwinden in allen offenen Fenstern.</summary>
    public event Action? Changed;

    /// <summary>
    /// Was in der Oberfläche gespeichert ist; solange dort nichts steht, <c>Inventory:Chat:Enabled</c> aus der Konfiguration
    /// (so hieß der Schalter vor 0.58, Vorgabe aus).
    /// </summary>
    public async Task<bool> IsEnabledAsync(CancellationToken ct = default) =>
        bool.TryParse(await settings.GetAsync(SettingKeys.ChatEnabled, ct), out var enabled) ? enabled : options.Value.Chat.Enabled;

    public async Task SetAsync(bool enabled, CancellationToken ct = default)
    {
        await settings.SetAsync(SettingKeys.ChatEnabled, enabled ? bool.TrueString : bool.FalseString, ct);
        Changed?.Invoke();
    }
}
