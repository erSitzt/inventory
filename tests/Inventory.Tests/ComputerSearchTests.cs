using Inventory.Core;
using Inventory.Core.Model;

namespace Inventory.Tests;

public class ComputerSearchTests
{
    private static Computer Pc(string name, string? ip = null, string? user = null, string? primary = null, string? path = null, string? serial = null) => new()
    {
        Name = name,
        IpAddress = ip,
        LoggedOnUser = user,
        PrimaryUser = primary,
        DirectoryPath = path,
        SerialNumber = serial,
    };

    private static ComputerSearch.Hit? HitOf(Computer computer, string query, IReadOnlyDictionary<string, string>? custom = null, IEnumerable<string>? addresses = null)
    {
        Assert.True(ComputerSearch.Matches(computer, SearchTerms.Parse(query), custom, out var hit, addresses), $"'{query}' should match {computer.Name}");
        return hit;
    }

    [Fact]
    public void Finds_a_computer_by_ip_user_ou_and_serial_and_names_the_field()
    {
        var pc = Pc("PC-0815", "10.0.1.21", @"CORP\m.mueller", @"CORP\a.schmidt", "OU=Laptops,OU=Clients,DC=corp,DC=example", "5CG1234XYZ");

        Assert.Equal(new ComputerSearch.Hit("IP address", "10.0.1.21"), HitOf(pc, "10.0.1.21"));
        Assert.Equal(new ComputerSearch.Hit("Logged-on user", @"CORP\m.mueller"), HitOf(pc, "mueller"));
        Assert.Equal(new ComputerSearch.Hit("Primary user", @"CORP\a.schmidt"), HitOf(pc, "SCHMIDT"));
        Assert.Equal(new ComputerSearch.Hit("AD organizational unit", "Clients/Laptops"), HitOf(pc, "laptops"));
        // Auch der Distinguished Name, wie er im AD steht.
        Assert.Equal("AD organizational unit", HitOf(pc, "OU=Laptops")!.Label);
        Assert.Equal(new ComputerSearch.Hit("Serial number", "5CG1234XYZ"), HitOf(pc, "1234xyz"));
        // Ein Treffer nur im Namen braucht keine Erklärung.
        Assert.Null(HitOf(pc, "pc-08"));
    }

    [Fact]
    public void A_match_in_the_name_still_reports_another_field_but_not_one_repeating_the_name()
    {
        var pc = Pc("PC-4711", serial: "SN-4711");
        pc.DnsName = "pc-4711.corp.example";

        Assert.Equal(new ComputerSearch.Hit("Serial number", "SN-4711"), HitOf(pc, "4711"));
        // Der DNS-Name wiederholt nur den Namen; ohne Treffer im Namen ist er aber ein Grund.
        Assert.Null(HitOf(pc, "pc-47"));
        pc.SerialNumber = null;
        Assert.Null(HitOf(pc, "4711"));
        Assert.Equal(new ComputerSearch.Hit("DNS name", "pc-4711.corp.example"), HitOf(pc, "corp.example"));
    }

    [Fact]
    public void Several_words_must_all_match_in_any_field()
    {
        var pc = Pc("PC-0815", "10.0.1.21", @"CORP\m.mueller");
        var terms = SearchTerms.Parse("pc-08  MUELLER");

        Assert.True(ComputerSearch.Matches(pc, terms));
        Assert.Equal(["pc-08", "MUELLER"], terms!.Terms);
        Assert.False(ComputerSearch.Matches(pc, SearchTerms.Parse("pc-08 schmidt")));
        // Der Grund nennt das erste Feld außerhalb des Namens.
        Assert.Equal("Logged-on user", HitOf(pc, "pc-08 mueller")!.Label);
    }

    [Fact]
    public void A_star_matches_the_whole_value_like_in_collection_rules()
    {
        var pc = Pc("PC-0815", "10.0.1.21");

        Assert.True(ComputerSearch.Matches(pc, SearchTerms.Parse("10.0.1.*")));
        Assert.False(ComputerSearch.Matches(Pc("PC-2", "10.0.10.5"), SearchTerms.Parse("10.0.1.*")));
        Assert.True(ComputerSearch.Matches(pc, SearchTerms.Parse("*0815")));
        // Mit * muss der ganze Wert passen: "0815*" passt nicht auf "PC-0815".
        Assert.False(ComputerSearch.Matches(pc, SearchTerms.Parse("0815*")));
        // Sonderzeichen gelten wörtlich, nicht als regulärer Ausdruck.
        Assert.False(ComputerSearch.Matches(Pc("PC-0815", "10a0b1c21"), SearchTerms.Parse("10.0.1.*")));
    }

    [Fact]
    public void Plugin_fields_and_further_addresses_count_too()
    {
        var pc = Pc("SRV-01", "10.0.1.5");
        var custom = new Dictionary<string, string> { ["asset-tag"] = "AT-4711" };

        Assert.Equal(new ComputerSearch.Hit("asset-tag", "AT-4711", Custom: true), HitOf(pc, "4711", custom));
        // Die zweite Netzwerkkarte eines Servers.
        Assert.Equal(new ComputerSearch.Hit("IP address", "192.168.50.5"), HitOf(pc, "192.168.50.5", addresses: ["10.0.1.5", "192.168.50.5"]));
        Assert.False(ComputerSearch.Matches(pc, SearchTerms.Parse("192.168.50.5")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("* **")]
    public void Without_a_term_everything_matches(string? query)
    {
        Assert.Null(SearchTerms.Parse(query));
        Assert.True(ComputerSearch.Matches(Pc("PC-1"), SearchTerms.Parse(query)));
    }

    [Fact]
    public void Repeated_words_count_once()
    {
        Assert.Equal(["pc", "lap"], SearchTerms.Parse("pc PC lap")!.Terms);
    }
}
