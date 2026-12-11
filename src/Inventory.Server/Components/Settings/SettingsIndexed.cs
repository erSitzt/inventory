using Microsoft.AspNetCore.Components;

namespace Inventory.Server.Components.Settings;

/// <summary>
/// Grundlage für Zeilen und Karten: meldet sich bei der Suche der Seite an, solange es angezeigt wird.
/// Den Bereich gibt die Seite über <see cref="SettingsCascade.AreaId"/> weiter.
/// </summary>
public abstract class SettingsIndexed : ComponentBase, ISettingsSearchable, IDisposable
{
    [CascadingParameter] public ISettingsHost? Host { get; set; }

    [CascadingParameter(Name = SettingsCascade.AreaId)] public string? AreaId { get; set; }

    public abstract string? SearchLabel { get; }

    public abstract IEnumerable<string?> SearchTexts { get; }

    protected override void OnInitialized()
    {
        if (AreaId is not null)
            Host?.Index(AreaId, this);
    }

    public void Dispose()
    {
        if (AreaId is not null)
            Host?.Unindex(AreaId, this);
    }
}
