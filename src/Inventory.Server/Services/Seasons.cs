namespace Inventory.Server.Services;

/// <summary>Jahreszeitliche Deko der Oberfläche.</summary>
public static class Seasons
{
    /// <summary>Lichterkette und Schnee gibt es jedes Jahr den ganzen Dezember, nach dem Kalender des Browsers.</summary>
    public static bool IsChristmas(DateTime browserLocal) => browserLocal.Month == 12;

    /// <summary>
    /// Was der Browser beim Ausblenden speichert: das Jahr. Es gilt nur für diesen Dezember, im nächsten ist die Deko wieder da.
    /// </summary>
    public static string HiddenValue(DateTime browserLocal) => $"off-{browserLocal.Year}";

    public static bool IsHidden(string? stored, DateTime browserLocal) => stored == HiddenValue(browserLocal);
}
