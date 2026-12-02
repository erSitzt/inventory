using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

public class SearchServiceTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static SearchService Service(TestDb db) => new(db, new ReportService(db), new CustomValueService(db));

    private static async Task<List<Computer>> SeedAsync(TestDb db)
    {
        var computers = await new ComputerService(db, new SimulatedHostProbe()).ImportAsync("pc-1 old-pc-1 srv-db");
        await using var context = db.CreateDbContext();
        await context.Computers.Where(c => c.Name == "pc-1").ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, "10.0.1.21")
            .SetProperty(c => c.LoggedOnUser, @"CORP\m.mueller").SetProperty(c => c.DirectoryPath, "OU=Laptops,OU=Clients,DC=corp,DC=example")
            .SetProperty(c => c.SerialNumber, "5CG1234XYZ"));
        var server = computers.Single(c => c.Name == "srv-db");
        context.NetworkAdapters.Add(new ComputerNetworkAdapter { ComputerId = server.Id, Name = "Backup", IpAddresses = "192.168.50.5, fe80::1" });
        context.IpSubnets.Add(new IpSubnet { Name = "Clients", Cidr = "10.0.1.0/24", Vlan = 20 });
        context.IpSubnets.Add(new IpSubnet { Name = "Servers", Cidr = "10.0.2.0/24" });
        context.Packages.Add(new Package { Name = "7-Zip", Version = "24.08", Description = "Packer für Laptops" });
        context.Collections.Add(new Collection { Name = "Laptops Vertrieb", IsDynamic = true });
        await context.SaveChangesAsync();
        return computers;
    }

    [Fact]
    public async Task An_ip_finds_the_computer_and_its_subnet()
    {
        using var db = new TestDb();
        var computers = await SeedAsync(db);

        var groups = await Service(db).SearchAsync("10.0.1.21");

        Assert.Equal([SearchKind.Computer, SearchKind.Subnet], groups.Select(g => g.Kind));
        var computer = groups[0].Hits.Single();
        Assert.Equal(("pc-1", $"computers/{computers.Single(c => c.Name == "pc-1").Id}"), (computer.Title, computer.Href));
        // Die Kurzinfo zeigt die IP schon, ein Grund ist überflüssig.
        Assert.Equal(@"10.0.1.21 · CORP\m.mueller · Clients/Laptops", computer.Subtitle);
        Assert.Null(computer.Match);
        var subnet = groups[1].Hits.Single();
        Assert.Equal(("Clients", "10.0.1.0/24 · VLAN 20", "Contains 10.0.1.21"), (subnet.Title, subnet.Subtitle, subnet.Match));
    }

    [Fact]
    public async Task Hits_are_grouped_by_type_and_explain_fields_that_are_not_shown()
    {
        using var db = new TestDb();
        await SeedAsync(db);
        var service = Service(db);

        var groups = await service.SearchAsync("laptops");
        Assert.Equal([SearchKind.Computer, SearchKind.Package, SearchKind.Collection], groups.Select(g => g.Kind));
        Assert.Equal("Description: Packer für Laptops", groups[1].Hits.Single().Match);
        Assert.Equal("Dynamic collection", groups[2].Hits.Single().Subtitle);

        Assert.Equal("Serial number: 5CG1234XYZ", (await service.SearchAsync("1234xyz")).Single().Hits.Single().Match);
        // Die zweite Netzwerkkarte des Servers.
        var server = (await service.SearchAsync("192.168.50.5")).Single().Hits.Single();
        Assert.Equal(("srv-db", "IP address: 192.168.50.5"), (server.Title, server.Match));
    }

    [Fact]
    public async Task Exact_names_come_first_and_each_type_is_capped()
    {
        using var db = new TestDb();
        await SeedAsync(db);

        var computers = (await Service(db).SearchAsync("pc-1", perKind: 1)).Single();

        Assert.Equal(2, computers.Total);
        // Alphabetisch stünde old-pc-1 vorn, der genaue Name gewinnt.
        Assert.Equal("pc-1", computers.Hits.Single().Title);
    }

    [Fact]
    public async Task Typing_may_reuse_the_data_of_the_previous_search_for_a_short_time()
    {
        using var db = new TestDb();
        await SeedAsync(db);
        var clock = new Clock { Now = new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero) };
        var service = new SearchService(db, new ReportService(db), new CustomValueService(db), clock: clock);
        var maxAge = TimeSpan.FromSeconds(20);

        Assert.Single(await service.SearchAsync("pc-1", [SearchKind.Computer], maxAge: maxAge));
        await new ComputerService(db, new SimulatedHostProbe()).ImportAsync("pc-1-new");

        // Beim Tippen: der Bestand von eben, ohne neue Abfrage.
        Assert.Equal(2, (await service.SearchAsync("pc-1", [SearchKind.Computer], maxAge: maxAge)).Single().Total);
        // Ergebnisseite und API suchen frisch.
        Assert.Equal(3, (await service.SearchAsync("pc-1", [SearchKind.Computer])).Single().Total);
        // Nach Ablauf auch beim Tippen.
        clock.Now += TimeSpan.FromSeconds(21);
        Assert.Equal(3, (await service.SearchAsync("pc-1", [SearchKind.Computer], maxAge: maxAge)).Single().Total);
    }

    [Fact]
    public async Task Only_the_requested_types_and_nothing_for_a_single_character()
    {
        using var db = new TestDb();
        await SeedAsync(db);
        var service = Service(db);

        Assert.Equal([SearchKind.Subnet], (await service.SearchAsync("10.0.1.21", [SearchKind.Subnet, SearchKind.Package])).Select(g => g.Kind));
        Assert.Empty(await service.SearchAsync("p"));
        Assert.Empty(await service.SearchAsync("  "));
        Assert.Empty(await service.SearchAsync("nothing-like-this"));
    }
}
