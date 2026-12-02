using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using MudBlazor;

namespace Inventory.Server.Components.Shared;

/// <summary>
/// Hält die Ansicht einer Seite (Reiter, Suche, Filter, Auswahl) in der Adresse, ohne einen neuen Verlaufseintrag
/// anzulegen: So stellen Aktualisieren, Zurück und Vor und ein geteilter Link sie wieder her, und Zurück führt
/// trotzdem zur vorigen Seite statt durch jeden Reiterwechsel oder Buchstaben.
/// </summary>
/// <remarks>
/// Je Seite eine eigene Instanz (nicht aus der DI): Sie merkt sich, welche Adressen sie selbst erzeugt hat.
/// Eine Seite liest ihre Query-Parameter in <c>OnParametersSet</c>. Die Adresse einer eigenen Änderung kommt dort oft erst an,
/// wenn schon weitergetippt wurde, und darf das Feld dann nicht zurücksetzen (<see cref="IsEcho"/>). Entschieden wird je
/// Adresse, nicht je Wert: Dieselbe Suche kann nach Zurück/Vor wieder ankommen und gilt dann als neu.
/// </remarks>
public sealed class QueryState(NavigationManager navigation)
{
    /// <summary>Ab so vielen Einträgen werden die schon angekommenen vergessen.</summary>
    private const int Remembered = 64;
    /// <summary>Adressen (normalisiert), die die Seite seit der letzten fremden Navigation selbst angesteuert hat, in dieser Reihenfolge.</summary>
    private readonly List<string> _own = [];
    /// <summary>Index des zuletzt angekommenen Echos in <see cref="_own"/>; Echos kommen in der Reihenfolge der Änderungen an.</summary>
    private int _seen;
    /// <summary>Die zuletzt selbst angesteuerte Adresse; Grundlage der nächsten Änderung, auch wenn ihr Echo noch aussteht.</summary>
    private string? _latest;

    /// <summary>Setzt Query-Parameter der aktuellen Adresse; null und leere Texte entfernen sie.</summary>
    public void Replace(params (string Key, object? Value)[] values)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
            parameters[key] = value is string text && string.IsNullOrWhiteSpace(text) ? null : value;
        // Die eigene, noch nicht angekommene Adresse, solange es dieselbe Seite ist (nicht schon ein anderer Rechner).
        var current = _latest is { } latest && SamePath(latest, navigation.Uri) ? latest : navigation.Uri;
        var target = navigation.GetUriWithQueryParameters(current, parameters);
        // Die Ausgangsadresse wird bewusst nicht gemerkt: Ein Link auf die Seite ohne Parameter (Menü) soll die Ansicht zurücksetzen.
        if (Normalize(target) == Normalize(current))
            return;
        Remember(target);
        _latest = target;
        navigation.NavigateTo(target, replace: true);
    }

    /// <summary>
    /// Stammt die aktuelle Adresse von einer eigenen Änderung? Dann gilt, was auf der Seite steht. Eine Adresse, die die Seite
    /// nicht selbst erzeugt hat, kommt von einem Link, von Zurück/Vor oder vom Aktualisieren; ihre Werte sind zu übernehmen.
    /// Mehrfach innerhalb eines <c>OnParametersSet</c> aufrufbar, das Ergebnis bleibt dasselbe.
    /// </summary>
    public bool IsEcho()
    {
        // Nur das zuletzt angekommene Echo oder ein späteres: Eine ältere eigene Adresse kommt dann von einem Link (Menü).
        var here = Normalize(navigation.Uri);
        var index = _own.FindIndex(_seen, address => address == here);
        if (index >= 0)
        {
            _seen = index;
            return true;
        }
        // Fremde Navigation: Echos eigener Änderungen kommen nur vorher an, nie danach.
        _own.Clear();
        _seen = 0;
        _latest = null;
        return false;
    }

    private void Remember(string uri)
    {
        _own.Add(Normalize(uri));
        // Nur bereits angekommene Adressen vergessen; was noch unterwegs ist (ab dem letzten Echo), muss erkannt werden.
        if (_own.Count > Remembered && _seen > 0)
        {
            _own.RemoveRange(0, _seen);
            _seen = 0;
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(new Uri(a, UriKind.Absolute).AbsolutePath, new Uri(b, UriKind.Absolute).AbsolutePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Pfad und Parameter (dekodiert, sortiert), damit unterschiedliche Kodierung derselben Adresse nicht zählt.</summary>
    private static string Normalize(string uri)
    {
        var parsed = new Uri(uri, UriKind.Absolute);
        var query = QueryHelpers.ParseQuery(parsed.Query)
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => $"{p.Key.ToLowerInvariant()}={string.Join(",", p.Value.ToArray())}");
        return Uri.UnescapeDataString(parsed.AbsolutePath).TrimEnd('/') + "?" + string.Join("&", query);
    }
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

    /// <summary>Übernimmt den Reiter aus der Adresse, außer sie ist nur das Echo eines eigenen Wechsels.</summary>
    public void FromUrl(string? tab)
    {
        if (query.IsEcho())
            return;
        var wanted = string.IsNullOrWhiteSpace(tab) ? defaultId : tab;
        // Verlangt die Adresse den gezeigten Reiter, ist ein noch nicht angewandter Wunsch überholt.
        _pending = wanted == _current ? null : wanted;
    }

    /// <summary>Wählt den Reiter erneut, z. B. nachdem die Seite einen anderen Datensatz geladen hat.</summary>
    public void Reset(string? tab)
    {
        // Hält die Echo-Erkennung auf dem Stand der neuen Adresse.
        query.IsEcho();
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
    public void Changed(int index)
    {
        if (_pending is not null || Tabs is null || index < 0 || index >= Tabs.Panels.Count)
            return;
        var id = Tabs.Panels[index].ID as string ?? defaultId;
        if (id == _current)
            return;
        _current = id;
        query.Replace((key, id == defaultId ? null : id));
    }
}
