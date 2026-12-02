using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Inventory.Server.Components.Shared;

/// <summary>
/// Hält die Ansicht einer Seite (Reiter, Suche, Filter, Auswahl) in der Adresse, ohne einen neuen Verlaufseintrag
/// anzulegen: So stellen Aktualisieren, Zurück und Vor und ein geteilter Link sie wieder her, und Zurück führt
/// trotzdem zur vorigen Seite statt durch jeden Reiterwechsel oder Buchstaben.
/// </summary>
/// <remarks>
/// Je Seite eine eigene Instanz (nicht aus der DI): Sie merkt sich, was sie selbst in die Adresse geschrieben hat.
/// Eine Seite liest ihre Query-Parameter in <c>OnParametersSet</c>; ein Wert, der nur das Echo einer eigenen Änderung ist,
/// kommt dort oft erst an, wenn schon weitergetippt wurde, und darf das Feld dann nicht zurücksetzen (<see cref="IsEcho"/>).
/// </remarks>
public sealed class QueryState(NavigationManager navigation)
{
    private const int Remembered = 32;
    private readonly Dictionary<string, List<string?>> _written = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Setzt Query-Parameter der aktuellen Adresse; null und leere Texte entfernen sie.</summary>
    public void Replace(params (string Key, object? Value)[] values)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
        {
            var normalized = value is string text && string.IsNullOrWhiteSpace(text) ? null : value;
            parameters[key] = normalized;
            if (!_written.TryGetValue(key, out var list))
                _written[key] = list = [];
            list.Add(Text(normalized));
            if (list.Count > Remembered)
                list.RemoveAt(0);
        }
        var target = navigation.GetUriWithQueryParameters(parameters);
        if (!string.Equals(target, navigation.Uri, StringComparison.Ordinal))
            navigation.NavigateTo(target, replace: true);
    }

    /// <summary>
    /// Stammt der Wert aus der Adresse von einer eigenen Änderung? Dann gilt, was auf der Seite steht. Werte, die die Seite
    /// nie selbst geschrieben hat, kommen von einem Link, von Zurück/Vor oder vom Aktualisieren.
    /// </summary>
    public bool IsEcho(string key, object? value) => _written.TryGetValue(key, out var list) && list.Contains(Text(value));

    private static string? Text(object? value) => value switch
    {
        null => null,
        string text => string.IsNullOrWhiteSpace(text) ? null : text,
        IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}

/// <summary>
/// Der gewählte Reiter einer <see cref="MudTabs"/> als Query-Parameter (Standard <c>tab</c>). Jeder Reiter braucht dafür eine
/// <c>ID</c>; der erste (<paramref name="defaultId"/>) steht nicht in der Adresse.
/// </summary>
/// <remarks>
/// Ablauf: <see cref="FromUrl"/> in <c>OnParametersSet</c>, <see cref="ApplyAsync"/> in <c>OnAfterRenderAsync</c> (erst dann gibt
/// es die Reiter), <see cref="Changed"/> an <c>ActivePanelIndexChanged</c>.
/// </remarks>
public sealed class UrlTabs(QueryState query, string defaultId, string key = "tab")
{
    private string? _pending;
    private string _current = defaultId;

    public MudTabs? Tabs { get; set; }

    /// <summary>Der Reiter, der gerade gezeigt wird (bzw. gleich gezeigt werden soll).</summary>
    public string Current => _pending ?? _current;

    /// <summary>Übernimmt den Reiter aus der Adresse, außer es ist nur das Echo eines eigenen Wechsels.</summary>
    public void FromUrl(string? tab)
    {
        if (query.IsEcho(key, tab))
            return;
        var wanted = string.IsNullOrWhiteSpace(tab) ? defaultId : tab;
        if (wanted != _current)
            _pending = wanted;
    }

    /// <summary>Wählt den Reiter erneut, z. B. nachdem die Seite einen anderen Datensatz geladen hat.</summary>
    public void Reset(string? tab)
    {
        _current = "";
        _pending = string.IsNullOrWhiteSpace(tab) ? defaultId : tab;
    }

    /// <summary>Aktiviert einen angeforderten Reiter, sobald es ihn gibt; fehlt er (keine Berechtigung, Mac), bleibt der aktuelle.</summary>
    public async Task ApplyAsync()
    {
        if (_pending is not { } wanted || Tabs is null)
            return;
        _pending = null;
        if (Tabs.Panels.Any(p => Equals(p.ID, wanted)))
        {
            _current = wanted;
            await Tabs.ActivatePanelAsync(wanted);
        }
        else
            _current = Tabs.ActivePanel?.ID as string ?? defaultId;
    }

    /// <summary>Der Benutzer hat einen Reiter gewählt: in die Adresse, ohne neuen Verlaufseintrag.</summary>
    public void Changed(int index, params (string Key, object? Value)[] alsoSet)
    {
        if (_pending is not null || Tabs is null || index < 0 || index >= Tabs.Panels.Count)
            return;
        var id = Tabs.Panels[index].ID as string ?? defaultId;
        if (id == _current && alsoSet.Length == 0)
            return;
        _current = id;
        query.Replace([(key, id == defaultId ? null : id), .. alsoSet]);
    }
}
