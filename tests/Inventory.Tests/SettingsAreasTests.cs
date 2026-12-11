using System.Text.RegularExpressions;
using System.Xml.Linq;
using Inventory.Server.Components.Settings;

namespace Inventory.Tests;

/// <summary>Die Einstellungsseite ist in Bereiche mit eigener Adresse geteilt (/settings/agents).</summary>
public class SettingsAreasTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inventory.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Inventory.sln nicht gefunden");
    }

    [Fact]
    public void Areas_have_unique_addresses_and_german_titles()
    {
        Assert.Equal(SettingsAreas.All.Count, SettingsAreas.All.Select(a => a.Id).Distinct().Count());
        Assert.All(SettingsAreas.All, a => Assert.Matches("^[a-z]+(-[a-z]+)*$", a.Id));

        // Titel und Gruppen stehen nicht als L["…"] im Quelltext, deshalb prüft der allgemeine Übersetzungstest sie nicht.
        var resx = Path.Combine(Root, "src", "Inventory.Core", "Resources", "SharedResource.de.resx");
        var german = XDocument.Load(resx).Root!.Elements("data").Select(e => e.Attribute("name")!.Value).ToHashSet();
        var missing = SettingsAreas.All.SelectMany(a => new[] { a.Title, a.Group }).Distinct().Where(k => !german.Contains(k)).ToList();
        Assert.True(missing.Count == 0, "Ohne deutsche Übersetzung: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("updates", SettingsAreas.Updates)]
    [InlineData("#defender", SettingsAreas.EndpointProtection)]
    [InlineData("reports", SettingsAreas.Reports)]
    [InlineData("virtualization", SettingsAreas.Virtualization)]
    [InlineData("transfer", SettingsAreas.Export)]
    [InlineData("", null)]
    [InlineData("unknown", null)]
    public void Anchors_of_the_former_long_page_lead_to_their_area(string fragment, string? area)
    {
        Assert.Equal(area, SettingsAreas.FromFragment(fragment));
        if (area is not null)
            Assert.NotNull(SettingsAreas.Find(area));
    }

    /// <summary>Links und Hinweise, die in einen Bereich führen, nennen einen, den es gibt.</summary>
    [Fact]
    public void Links_into_the_settings_name_existing_areas()
    {
        var link = new Regex(@"""/?settings/([a-z-]+)""");
        var targets = new[] { "src/Inventory.Server", "src/Inventory.Data" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(Root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => link.Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Area: m.Groups[1].Value)))
            .ToList();

        Assert.Contains(targets, t => t.Area == SettingsAreas.Updates);
        Assert.All(targets, t => Assert.True(SettingsAreas.Find(t.Area) is not null, $"{t.File}: settings/{t.Area} gibt es nicht"));
    }
}
