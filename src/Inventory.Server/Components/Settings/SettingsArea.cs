using Microsoft.AspNetCore.Components;

namespace Inventory.Server.Components.Settings;

/// <summary>
/// Ein Bereich der Einstellungsseite. Die Seite hält alle Bereiche gleichzeitig (nur der gewählte ist sichtbar), damit
/// Änderungen beim Wechsel erhalten bleiben und eine gemeinsame Leiste sie zählt, speichert oder verwirft.
/// Bereiche ohne eigene Eingaben (Aktionen, die sofort wirken) lassen <see cref="Changes"/> bei 0.
/// </summary>
public abstract class SettingsArea : ComponentBase
{
    [CascadingParameter] public ISettingsHost? Host { get; set; }

    /// <summary>Kennung aus <see cref="SettingsAreas"/>, zugleich der letzte Teil der Adresse.</summary>
    public abstract string Id { get; }

    /// <summary>Zahl der geänderten, noch nicht gespeicherten Werte.</summary>
    public virtual int Changes => 0;

    /// <summary>Kurzer Stand für die Navigation, aus den gespeicherten Werten.</summary>
    public virtual string? Status => null;

    /// <summary>
    /// Weitere Begriffe für die Suche. Zeilen und Karten melden ihre Beschriftungen und Erklärungen selbst an; das hier
    /// brauchen nur Bereiche, deren Inhalt aus gemeinsamen Abschnitten ohne <see cref="SettingRow"/> kommt.
    /// </summary>
    public virtual IEnumerable<string> SearchTerms => [];

    /// <summary>Prüft und speichert die geänderten Werte; false, wenn eine Eingabe ungültig ist (nichts gespeichert).</summary>
    public virtual Task<bool> SaveAsync() => Task.FromResult(true);

    /// <summary>Setzt die Eingaben auf die gespeicherten Werte zurück.</summary>
    public virtual void Discard()
    {
    }

    protected override void OnInitialized() => Host?.Register(this);

    /// <summary>Nach jeder Eingabe: die Seite zählt die Änderungen neu.</summary>
    protected void Edited() => Host?.Refresh();

    /// <summary>Nach Laden, Speichern oder Verwerfen von außen neu zeichnen.</summary>
    public void Redraw() => InvokeAsync(StateHasChanged);

    protected static int Count(params bool[] differs) => differs.Count(d => d);
}

/// <summary>Die Einstellungsseite aus Sicht ihrer Bereiche.</summary>
public interface ISettingsHost
{
    void Register(SettingsArea area);

    void Refresh();

    /// <summary>Nimmt eine Zeile oder Karte in die Suche auf, solange sie angezeigt wird.</summary>
    void Index(string area, ISettingsSearchable entry);

    void Unindex(string area, ISettingsSearchable entry);
}

/// <summary>Etwas, das die Suche findet: über seinen Namen oder seine Erklärungen, angezeigt unter dem Namen.</summary>
public interface ISettingsSearchable
{
    string? SearchLabel { get; }

    IEnumerable<string?> SearchTexts { get; }
}

/// <summary>Name, unter dem die Seite einen Bereich an die Zeilen darin weitergibt.</summary>
public static class SettingsCascade
{
    public const string AreaId = "SettingsAreaId";
}
