using Inventory.Server.Components.Shared;
using Microsoft.AspNetCore.Components;

namespace Inventory.Tests;

public class QueryStateTests
{
    /// <summary>
    /// Wie Blazor Server: Eine Navigation ändert die Adresse erst, wenn der Browser sie zurückmeldet (<see cref="Arrive"/>);
    /// bis dahin gilt noch die alte.
    /// </summary>
    private sealed class FakeNavigation : NavigationManager
    {
        public List<(string Uri, bool Replace)> Calls { get; } = [];
        private readonly Queue<string> _inFlight = new();

        public FakeNavigation(string uri) => Initialize("http://localhost/", uri);

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Calls.Add((uri, options.ReplaceHistoryEntry));
            _inFlight.Enqueue(ToAbsoluteUri(uri).ToString());
        }

        /// <summary>Die nächste eigene Navigation kommt an.</summary>
        public void Arrive() => Uri = _inFlight.Dequeue();

        /// <summary>Eine fremde Navigation: Link, Zurück/Vor, Aktualisieren.</summary>
        public void Visit(string uri) => Uri = uri;
    }

    [Fact]
    public void View_state_replaces_the_history_entry_and_drops_empty_values()
    {
        var navigation = new FakeNavigation("http://localhost/computers?filter=online");
        var query = new QueryState(navigation);

        query.Replace(("q", "pc-01"), ("type", null));
        Assert.Equal(("http://localhost/computers?filter=online&q=pc-01", true), Assert.Single(navigation.Calls));
        navigation.Arrive();

        // Leerer Text entfernt den Parameter wieder.
        query.Replace(("q", "  "));
        navigation.Arrive();
        Assert.Equal("http://localhost/computers?filter=online", navigation.Uri);

        // Unverändert: keine weitere Navigation.
        query.Replace(("q", null));
        Assert.Equal(2, navigation.Calls.Count);
    }

    [Fact]
    public void Late_echoes_of_typing_do_not_count_as_new_addresses()
    {
        var navigation = new FakeNavigation("http://localhost/software");
        var query = new QueryState(navigation);
        Assert.False(query.IsEcho());

        // Schneller getippt, als die Adressen zurückkommen: Jede baut auf der vorigen eigenen auf, nicht auf der alten Adresse.
        query.Replace(("program", "7-Zip"));
        query.Replace(("q", "o"));
        query.Replace(("q", "of"));
        Assert.EndsWith("software?program=7-Zip&q=of", navigation.Calls[^1].Uri);

        navigation.Arrive();
        Assert.True(query.IsEcho());
        // Mehrfach im selben OnParametersSet: dasselbe Ergebnis.
        Assert.True(query.IsEcho());
        navigation.Arrive();
        Assert.True(query.IsEcho());
        navigation.Arrive();
        Assert.True(query.IsEcho());
    }

    [Fact]
    public void Echoes_still_in_flight_are_never_forgotten()
    {
        var navigation = new FakeNavigation("http://localhost/changes");
        var query = new QueryState(navigation);
        Assert.False(query.IsEcho());

        // Mehr Änderungen unterwegs, als die Liste sonst behält: keine darf als fremde Adresse ankommen.
        for (var i = 0; i < 150; i++)
            query.Replace(("q", $"text{i}"));
        for (var i = 0; i < 150; i++)
        {
            navigation.Arrive();
            Assert.True(query.IsEcho(), $"echo {i}");
        }
    }

    [Fact]
    public void Back_and_links_to_an_earlier_own_address_restore_it()
    {
        var navigation = new FakeNavigation("http://localhost/devices");
        var query = new QueryState(navigation);
        Assert.False(query.IsEcho());

        query.Replace(("kind", "printer"));
        navigation.Arrive();
        Assert.True(query.IsEcho());

        // Ein Link auf dieselbe Seite mit anderem Filter (neuer Verlaufseintrag), dann Zurück auf den eigenen Stand von vorher.
        navigation.Visit("http://localhost/devices?kind=switch");
        Assert.False(query.IsEcho());
        Assert.False(query.IsEcho());
        navigation.Visit("http://localhost/devices?kind=printer");
        Assert.False(query.IsEcho());

        // Erst zurück auf alles, dann weiter gefiltert; der Menülink auf /devices kommt danach und gilt als fremd.
        query.Replace(("kind", null));
        query.Replace(("kind", "router"));
        navigation.Arrive();
        navigation.Arrive();
        Assert.True(query.IsEcho());
        navigation.Visit("http://localhost/devices");
        Assert.False(query.IsEcho());
    }

    [Fact]
    public void A_different_record_on_the_same_page_starts_from_its_own_address()
    {
        var navigation = new FakeNavigation("http://localhost/computers/1");
        var query = new QueryState(navigation);
        query.Replace(("tab", "hardware"));

        // Link auf einen anderen Rechner, bevor das Echo des Reiterwechsels ankam.
        navigation.Visit("http://localhost/computers/2");
        query.Replace(("tab", "software"));
        Assert.Equal("http://localhost/computers/2?tab=software", navigation.Calls[^1].Uri);
    }

    [Fact]
    public void Encoding_differences_are_the_same_address()
    {
        var navigation = new FakeNavigation("http://localhost/logs");
        var query = new QueryState(navigation);
        query.Replace(("q", "ERROR|FATAL äö"));
        // Der Browser meldet die Adresse anders kodiert zurück.
        navigation.Visit("http://localhost/logs?q=ERROR%7cFATAL+%C3%A4%C3%B6");
        Assert.True(query.IsEcho());
    }
}
