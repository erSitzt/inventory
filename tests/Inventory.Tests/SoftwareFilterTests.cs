using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Die Filter der Softwareübersicht: Geräteklasse, Sammlung und Art der Installation.</summary>
public class SoftwareFilterTests
{
    /// <summary>pc-01 Desktop, pc-02 Laptop, pc-03 virtueller Server; Editor überall, auf dem Laptop nur pro Benutzer.</summary>
    private static async Task<TestDb> SeedAsync()
    {
        var db = new TestDb();
        await new ComputerService(db, new SimulatedHostProbe()).ImportAsync("pc-01 pc-02 pc-03");
        await using var context = db.CreateDbContext();
        var stored = await context.Computers.OrderBy(c => c.Name).ToListAsync();
        (stored[0].ChassisType, stored[0].Model, stored[0].OsName, stored[0].Location) = (3, "OptiPlex", "Microsoft Windows 11 Pro", "Büro");
        (stored[1].ChassisType, stored[1].Model, stored[1].OsName, stored[1].Location) = (10, "Latitude", "Microsoft Windows 11 Pro", "Büro");
        (stored[2].ChassisType, stored[2].Model, stored[2].OsName) = (1, "VMware Virtual Platform", "Microsoft Windows Server 2022 Standard");
        foreach (var computer in stored)
            context.Software.Add(new ComputerSoftware { ComputerId = computer.Id, Name = "Editor", Version = "1.0", PerUser = computer == stored[1] });
        context.Software.Add(new ComputerSoftware { ComputerId = stored[2].Id, Name = "Datenbank", Version = "5" });
        await context.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task The_overview_and_its_computers_follow_the_device_type()
    {
        using var db = await SeedAsync();
        var reports = new ReportService(db);

        async Task<(string Groups, string Computers)> With(params ChassisKind[] types)
        {
            var filter = new SoftwareFilter(types);
            return (string.Join(' ', (await reports.SoftwareGroupsAsync(filter: filter)).Select(g => $"{g.Name}:{g.Computers}")),
                string.Join(' ', (await reports.ComputersWithSoftwareAsync("Editor", "1.0", filter: filter)).Select(c => c.Computer.Name)));
        }

        Assert.Equal(("Datenbank:1 Editor:3", "pc-01 pc-02 pc-03"), await With());
        Assert.Equal(("Editor:2", "pc-01 pc-02"), await With(ChassisKind.Desktop, ChassisKind.Laptop));
        // Ein virtueller Server ist ein Server, wie in der Rechnerliste.
        Assert.Equal(("Datenbank:1 Editor:1", "pc-03"), await With(ChassisKind.Server));
        Assert.Equal(("", ""), await With(ChassisKind.VirtualMachine));
        Assert.Equal(new Dictionary<ChassisKind, int> { [ChassisKind.Desktop] = 1, [ChassisKind.Laptop] = 1, [ChassisKind.Server] = 1 }, await reports.SoftwareDeviceTypesAsync());
    }

    [Fact]
    public async Task Collection_installation_and_device_type_apply_together_and_to_the_export()
    {
        using var db = await SeedAsync();
        var reports = new ReportService(db);
        var office = await new CollectionService(db).SaveAsync(null, "Büro", null, true, true, [new CollectionRule { Field = RuleField.Location, Operator = RuleOperator.Equals, Value = "Büro" }]);

        async Task<string> Computers(SoftwareFilter filter)
        {
            var listed = string.Join(' ', (await reports.ComputersWithSoftwareAsync("Editor", "1.0", filter: filter)).Select(c => c.Computer.Name));
            // Der Export enthält dieselben Rechner.
            var csv = await reports.SoftwareCsvAsync(filter: filter);
            Assert.Equal(listed, string.Join(' ', csv.Split("\r\n").Where(l => l.Contains(";Editor;")).Select(l => l.Split(';')[0])));
            return listed;
        }

        Assert.Equal("pc-01 pc-02", await Computers(new(CollectionId: office.Id)));
        Assert.Equal("pc-02", await Computers(new(Scope: InstallScope.User)));
        Assert.Equal("pc-01 pc-03", await Computers(new(Scope: InstallScope.Machine)));
        Assert.Equal("pc-01", await Computers(new([ChassisKind.Desktop, ChassisKind.Server], office.Id, InstallScope.Machine)));
        Assert.Equal(2, (await reports.SoftwareDeviceTypesAsync(new(CollectionId: office.Id))).Values.Sum());
        // Die Zahlen je Geräteklasse folgen den übrigen Filtern, nicht der gewählten Klasse.
        Assert.Equal(new Dictionary<ChassisKind, int> { [ChassisKind.Laptop] = 1 }, await reports.SoftwareDeviceTypesAsync(new([ChassisKind.Server], Scope: InstallScope.User)));
        Assert.Equal(new Dictionary<ChassisKind, int> { [ChassisKind.Desktop] = 1, [ChassisKind.Server] = 1 }, await reports.SoftwareDeviceTypesAsync(new(Scope: InstallScope.Machine)));
        Assert.Equal(1, Assert.Single(await reports.SoftwareAsync(filter: new(Scope: InstallScope.User))).Computers);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("2.0")] // Deinstalliert wird nach Name: eine andere Version ist ebenso betroffen.
    public async Task Uninstalling_under_a_filter_knows_the_computers_where_it_also_removes_the_other_kind(string version)
    {
        using var db = await SeedAsync();
        int laptop, desktop;
        await using (var context = db.CreateDbContext())
        {
            (laptop, desktop) = ((await context.Computers.SingleAsync(c => c.Name == "pc-02")).Id, (await context.Computers.SingleAsync(c => c.Name == "pc-01")).Id);
            context.Software.Add(new ComputerSoftware { ComputerId = laptop, Name = "Editor", Version = version });
            await context.SaveChangesAsync();
        }
        var reports = new ReportService(db);

        Assert.Equal(1, await reports.AlsoInstalledOtherwiseAsync("Editor", InstallScope.User, [laptop]));
        Assert.Equal(1, await reports.AlsoInstalledOtherwiseAsync("Editor", InstallScope.Machine, [laptop, desktop]));
        Assert.Equal(0, await reports.AlsoInstalledOtherwiseAsync("Editor", InstallScope.Machine, [desktop]));
        Assert.Equal(0, await reports.AlsoInstalledOtherwiseAsync("Datenbank", InstallScope.User, [laptop, desktop]));
    }

    [Fact]
    public void The_address_round_trips_and_the_interface_rejects_what_it_does_not_know()
    {
        var filter = SoftwareFilter.Parse("Laptop, desktop,quatsch,3", 7, "USER", strict: false);
        Assert.Equal(("desktop,laptop", 7, "user"), filter.ToQuery());
        Assert.Equal((null, null, null), SoftwareFilter.Parse(null, null, "", strict: true).ToQuery());
        Assert.Throws<ArgumentException>(() => SoftwareFilter.Parse("quatsch", null, null, strict: true));
        Assert.Throws<ArgumentException>(() => SoftwareFilter.Parse(null, null, "alle", strict: true));
    }
}
