using Inventory.Server.Services;

namespace Inventory.Tests;

public class SeasonsTests
{
    [Theory]
    [InlineData(2026, 12, 1, true)]
    [InlineData(2026, 12, 31, true)]
    [InlineData(2027, 12, 24, true)]
    [InlineData(2026, 11, 30, false)]
    [InlineData(2027, 1, 1, false)]
    public void Christmas_decoration_is_shown_all_of_December_every_year(int year, int month, int day, bool expected) =>
        Assert.Equal(expected, Seasons.IsChristmas(new DateTime(year, month, day, 23, 59, 0)));

    [Fact]
    public void December_starts_by_the_calendar_of_the_browser()
    {
        var time = new BrowserTime();
        time.Set("Europe/Berlin");
        // 30. November 23:30 UTC ist in Berlin schon der 1. Dezember, eine Stunde vorher noch nicht.
        Assert.True(Seasons.IsChristmas(time.ToLocal(new DateTime(2026, 11, 30, 23, 30, 0, DateTimeKind.Utc))));
        Assert.False(Seasons.IsChristmas(time.ToLocal(new DateTime(2026, 11, 30, 22, 30, 0, DateTimeKind.Utc))));
    }

    [Fact]
    public void Hiding_lasts_for_this_December_only()
    {
        var hiddenOn = new DateTime(2026, 12, 7);
        var stored = Seasons.HiddenValue(hiddenOn);
        Assert.Equal("off-2026", stored);
        Assert.True(Seasons.IsHidden(stored, new DateTime(2026, 12, 31, 23, 59, 0)));
        Assert.False(Seasons.IsHidden(stored, new DateTime(2027, 12, 1)));
        Assert.False(Seasons.IsHidden(null, hiddenOn));
        Assert.False(Seasons.IsHidden("something else", hiddenOn));
    }
}
