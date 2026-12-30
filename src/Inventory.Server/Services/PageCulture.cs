using System.Globalization;

namespace Inventory.Server.Services;

/// <summary>
/// Die Sprache der Seite, festgehalten beim Aufbau. Löst ein Hintergrunddienst das Neuzeichnen aus, läuft es mit dessen Sprache
/// (der des Servers) statt mit der des Benutzers; <see cref="Apply"/> am Anfang des Aufrufs stellt sie wieder her.
/// </summary>
public sealed class PageCulture
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

    public void Apply() => (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (_culture, _uiCulture);
}
