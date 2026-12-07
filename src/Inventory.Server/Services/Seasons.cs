namespace Inventory.Server.Services;

/// <summary>Jahreszeitliche Deko der Oberfläche.</summary>
public static class Seasons
{
    /// <summary>Lichterkette und Schnee gibt es jedes Jahr den ganzen Dezember, nach dem Kalender des Browsers.</summary>
    public static bool IsChristmas(DateTime browserLocal) => browserLocal.Month == 12;
}
