using Inventory.Core;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using MudBlazor;

namespace Inventory.Server.Services;

/// <summary>
/// Kopiert Text in die Zwischenablage des Browsers (wwwroot/js/clipboard.js) und meldet das Ergebnis. Ohne HTTPS greift
/// das Skript auf eine unsichtbare Textauswahl zurück, damit Kopieren auch dann geht.
/// </summary>
public sealed class Clipboard(IJSRuntime js, ISnackbar snackbar, IStringLocalizer<SharedResource> L)
{
    /// <param name="text">Der Text für die Zwischenablage.</param>
    /// <param name="message">Meldung bei Erfolg; ohne Angabe "Kopiert.".</param>
    public async Task<bool> CopyAsync(string text, string? message = null)
    {
        bool copied;
        try
        {
            copied = await js.InvokeAsync<bool>("inventoryCopy", text);
        }
        catch (JSException)
        {
            copied = false;
        }
        if (copied)
            snackbar.Add(message ?? L["Copied."], Severity.Success);
        else
            snackbar.Add(L["The browser does not allow copying here."], Severity.Warning);
        return copied;
    }
}
