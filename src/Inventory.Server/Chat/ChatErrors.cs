using System.ClientModel;
using Microsoft.Extensions.Localization;

namespace Inventory.Server.Chat;

/// <summary>Fehler des KI-Endpunkts in Worten, für den Chat und die Auswertung der Fotos.</summary>
public static class ChatErrors
{
    /// <summary>null für Fehler, die nicht vom Endpunkt kommen.</summary>
    public static string? Describe(Exception ex, IStringLocalizer L) => ex switch
    {
        ClientResultException { Status: 401 or 403 } c => L["The AI endpoint refused the request ({0}). Check the API key.", c.Status].Value,
        ClientResultException { Status: 404 } => L["The AI endpoint or the model was not found (404). Check the address and the model name."].Value,
        ClientResultException { Status: 429 } => L["The AI endpoint is busy or the quota is used up (429). Try again later."].Value,
        ClientResultException c => L["The AI endpoint answered with an error ({0}): {1}", c.Status, c.Message].Value,
        HttpRequestException => L["The AI endpoint cannot be reached: {0}", ex.Message].Value,
        TaskCanceledException or TimeoutException => L["The AI endpoint did not answer in time."].Value,
        _ => null,
    };
}
