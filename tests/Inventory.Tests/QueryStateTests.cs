using Inventory.Server.Components.Shared;
using Microsoft.AspNetCore.Components;

namespace Inventory.Tests;

public class QueryStateTests
{
    /// <summary>Merkt sich jede Navigation statt sie auszuführen.</summary>
    private sealed class FakeNavigation : NavigationManager
    {
        public List<(string Uri, bool Replace)> Calls { get; } = [];

        public FakeNavigation(string uri) => Initialize("http://localhost/", uri);

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Calls.Add((uri, options.ReplaceHistoryEntry));
            Uri = ToAbsoluteUri(uri).ToString();
        }
    }

    [Fact]
    public void View_state_replaces_the_history_entry_and_drops_empty_values()
    {
        var navigation = new FakeNavigation("http://localhost/computers?filter=online");
        var query = new QueryState(navigation);

        query.Replace(("q", "pc-01"), ("type", null));
        Assert.Equal(("http://localhost/computers?filter=online&q=pc-01", true), Assert.Single(navigation.Calls));

        // Leerer Text entfernt den Parameter wieder.
        query.Replace(("q", "  "));
        Assert.Equal("http://localhost/computers?filter=online", navigation.Uri);

        // Unverändert: keine weitere Navigation.
        query.Replace(("q", null));
        Assert.Equal(2, navigation.Calls.Count);
    }

    [Fact]
    public void Only_values_the_page_wrote_itself_count_as_echo()
    {
        var query = new QueryState(new FakeNavigation("http://localhost/software"));
        Assert.False(query.IsEcho("q", "office"));

        // Beim Tippen kommen die Echos verspätet an; jedes eigene Zwischenergebnis ist eins, ein fremder Wert nicht.
        query.Replace(("q", "o"));
        query.Replace(("q", "of"));
        query.Replace(("q", "off"));
        Assert.True(query.IsEcho("q", "o"));
        Assert.True(query.IsEcho("Q", "of"));
        Assert.False(query.IsEcho("q", "visio"));

        // Zahlen werden wie in der Adresse verglichen.
        query.Replace(("collection", 3));
        Assert.True(query.IsEcho("collection", "3"));
        Assert.True(query.IsEcho("collection", 3));

        // Ein geleertes Feld ist das Echo eines fehlenden Parameters.
        query.Replace(("q", ""));
        Assert.True(query.IsEcho("q", null));
    }
}
