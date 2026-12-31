using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

public class NetworkPrinterTests
{
    private const string Anna = "S-1-5-21-1-2-3-1001", Ben = "S-1-5-21-1-2-3-1002", Gone = "S-1-5-21-1-2-3-1003";

    [Theory]
    [InlineData(",,srv-print,Floor 2", @"\\srv-print\Floor 2")]
    [InlineData(",,srv-print.corp.example,HP,left", @"\\srv-print.corp.example\HP,left")]
    [InlineData(",,srv-print,", null)]
    [InlineData("srv-print,Floor 2", null)]
    [InlineData("", null)]
    public void The_registry_key_of_a_connection_names_server_and_share(string key, string? path) => Assert.Equal(path, PrinterConnections.PathOf(key));

    [Theory]
    [InlineData(@"\\srv-print\Floor2", @"\\SRV-PRINT\floor2", true)]
    [InlineData(@"\\srv-print\Floor2", @"\\srv-print.corp.example\Floor2", true)]
    [InlineData(@"\\srv-print.a.example\Floor2", @"\\srv-print.b.example\Floor2", false)]
    [InlineData(@"\\srv-print\Floor2", @"\\srv-print-old\Floor2", false)]
    [InlineData(@"\\srv-print\Floor2", @"\\srv-print\Floor3", false)]
    [InlineData(@"\\srv-print\Floor2", null, false)]
    [InlineData("PDF", "PDF", false)]
    public void A_printer_is_the_same_with_and_without_the_domain_of_its_server(string a, string? b, bool same)
    {
        Assert.Equal(same, PrinterConnections.Same(a, b));
        Assert.Equal(same, PrinterConnections.Same(b, a));
    }

    [Fact]
    public void A_short_server_name_is_matched_only_if_it_is_clear_which_server_is_meant()
    {
        string[] assigned = [@"\\print.a.example\Floor2", @"\\print.b.example\Floor2", @"\\srv.a.example\Floor2"];

        Assert.Null(PrinterConnections.Match(@"\\print\Floor2", assigned));
        Assert.Equal(assigned[1], PrinterConnections.Match(@"\\PRINT.b.example\floor2", assigned));
        Assert.Equal(assigned[2], PrinterConnections.Match(@"\\srv\Floor2", [.. assigned, assigned[2]]));
        Assert.Equal(@"\\print\Floor2", PrinterConnections.Match(@"\\print\Floor2", [.. assigned, @"\\print\Floor2"]));
    }

    [Fact]
    public void A_user_name_that_cannot_be_resolved_is_no_change()
    {
        var stored = Stored(@"\\srv-print\Floor2", Ben);
        stored.UserName = @"CORP\ben";
        var computer = new Computer { Name = "PC-1", LastScanUtc = DateTime.UtcNow, PrinterConnectionsScanUtc = DateTime.UtcNow, PrinterConnections = [stored] };

        var changes = InventoryDiff.Compare(computer, Scan(new PrinterConnectionItem { Path = stored.Path, UserSid = Ben, UserName = "ben" }), DateTime.UtcNow);

        Assert.DoesNotContain(changes, c => c.Category == "Network printer");
    }

    [Theory]
    [InlineData(@"\\srv-print\Floor2,winspool,Ne01:", @"\\srv-print\Floor2")]
    [InlineData("Microsoft Print to PDF,winspool,Ne02:", "Microsoft Print to PDF")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_default_printer_is_read_without_driver_and_port(string? device, string? printer) => Assert.Equal(printer, PrinterConnections.DefaultOf(device));

    [Fact]
    public void Preferences_count_only_shared_printers_that_are_assigned()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <Printers clsid="{1F577D12-3D1B-471e-A1B7-060317597B9C}">
              <SharedPrinter name="Floor2"><Properties action="U" path="\\srv-print\Floor2" default="1"/><Filters><FilterGroup name="CORP\Floor2"/></Filters></SharedPrinter>
              <SharedPrinter name="Old"><Properties action="D" path="\\srv-print\Old"/></SharedPrinter>
              <SharedPrinter name="Off" disabled="1"><Properties action="C" path="\\srv-print\Off"/></SharedPrinter>
              <PortPrinter name="10.0.0.5"><Properties action="U" ipAddress="10.0.0.5" path="\\srv-print\Driver"/></PortPrinter>
              <SharedPrinter name="All"><Properties action="R" path=""/></SharedPrinter>
            </Printers>
            """;

        Assert.Equal([@"\\srv-print\Floor2"], PrinterConnections.PreferencePaths(new StringReader(xml)));
    }

    [Fact]
    public void Preferences_do_not_follow_document_types() =>
        Assert.ThrowsAny<System.Xml.XmlException>(() => PrinterConnections.PreferencePaths(new StringReader("<!DOCTYPE p [<!ENTITY x \"y\">]><Printers>&x;</Printers>")));

    [Fact]
    public void Connections_of_users_who_are_not_logged_on_are_kept()
    {
        var current = Scan(new PrinterConnectionItem { Path = @"\\srv-print\New", UserSid = Ben });

        var kept = NetworkPrinters.CarryOver([Stored(@"\\srv-print\A", Anna, "Floor 2"), Stored(@"\\srv-print\B", Ben), Stored(@"\\srv-print\C", Gone)], current);

        Assert.Equal(1, kept);
        Assert.Equal([(@"\\srv-print\New", Ben, false), (@"\\srv-print\A", Anna, true)], current.PrinterConnections!.Select(p => (p.Path, p.UserSid!, p.CarriedOver)));
        Assert.Equal((PrinterOrigin.DeployedPrinters, "Floor 2", false), (current.PrinterConnections![1].Origin, current.PrinterConnections[1].GpoName, current.PrinterConnections[1].FormerGpo));
        Assert.Equal(0, NetworkPrinters.CarryOver([Stored(@"\\srv-print\A", Anna)], new InventoryData()));
    }

    [Fact]
    public void The_history_shows_a_change_from_deployed_printers_to_preferences()
    {
        var computer = new Computer { Name = "PC-1", LastScanUtc = DateTime.UtcNow, PrinterConnectionsScanUtc = DateTime.UtcNow, PrinterConnections = [Stored(@"\\srv-print\Floor2", Ben, "Floor 2")] };

        var change = Assert.Single(InventoryDiff.Compare(computer, Scan(new PrinterConnectionItem
        {
            Path = @"\\srv-print\Floor2", UserSid = Ben, GpoName = "Floor 2", Origin = PrinterOrigin.Preferences,
        }), DateTime.UtcNow), c => c.Category == "Network printer");

        Assert.Equal(("Group Policy: Floor 2", "Group Policy: Floor 2 (preferences)"), (change.OldValue, change.NewValue));
    }

    [Fact]
    public void Without_the_list_of_profiles_nothing_is_dropped()
    {
        var current = Scan();
        current.UserProfiles = null;

        Assert.Equal(2, NetworkPrinters.CarryOver([Stored(@"\\srv-print\A", Anna), Stored(@"\\srv-print\C", Gone)], current));
    }

    [Fact]
    public async Task The_policy_a_connection_came_from_stays_known_after_it_ends()
    {
        using var db = new TestDb();
        int id;
        await using (var context = db.CreateDbContext())
        {
            var computer = new Computer { Name = "PC-1" };
            context.Computers.Add(computer);
            await context.SaveChangesAsync();
            id = computer.Id;
        }
        var store = new InventoryStore(db);
        PrinterConnectionItem Printer(string? gpo) => new()
        {
            Path = @"\\srv-print\Floor2", UserSid = Ben, UserName = @"CORP\ben", Default = true, GpoName = gpo, Origin = gpo is null ? PrinterOrigin.Other : PrinterOrigin.DeployedPrinters,
        };

        await store.SaveAsync(id, Scan(Printer("Floor 2")));
        Assert.Equal(("Floor 2", false, true), await StoredAsync());
        await store.SaveAsync(id, Scan(Printer(null)));
        Assert.Equal(("Floor 2", true, true), await StoredAsync());
        await store.SaveAsync(id, Scan(Printer(null)));
        Assert.Equal(("Floor 2", true, true), await StoredAsync());
        await using (var context = db.CreateDbContext())
        {
            var change = Assert.Single(await context.InventoryChanges.Where(c => c.Category == "Network printer").ToListAsync());
            Assert.Equal((@"\\srv-print\Floor2 (CORP\ben)", "Group Policy: Floor 2", "formerly Group Policy: Floor 2"), (change.Item, change.OldValue, change.NewValue));
        }
        // Getrennt und später selbst wieder verbunden: Damit hat die alte Richtlinie nichts mehr zu tun.
        await store.SaveAsync(id, Scan());
        await store.SaveAsync(id, Scan(Printer(null)));
        Assert.Equal((null, false, true), await StoredAsync());

        async Task<(string?, bool, bool)> StoredAsync()
        {
            await using var context = db.CreateDbContext();
            var printer = await context.PrinterConnections.SingleAsync();
            return (printer.GpoName, printer.FormerGpo, printer.Default);
        }
    }

    private static InventoryData Scan(params PrinterConnectionItem[] printers) => new()
    {
        UserProfiles = [new UserProfileState { Sid = Anna }, new UserProfileState { Sid = Ben, Loaded = true }], PrinterConnections = [.. printers],
    };

    private static ComputerPrinterConnection Stored(string path, string sid, string? gpo = null) =>
        new() { Path = path, UserSid = sid, GpoName = gpo, Origin = gpo is null ? PrinterOrigin.Other : PrinterOrigin.DeployedPrinters };
}
