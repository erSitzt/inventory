using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

public class ComputerInfoTests
{
    [Fact]
    public async Task Info_for_the_card_comes_from_one_query_and_matches_the_full_computer()
    {
        using var db = new TestDb();
        var service = new ComputerService(db, new SimulatedHostProbe());
        var ids = (await service.ImportAsync("pc-01 pc-02")).Select(c => c.Id).ToList();
        var seen = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);
        await using (var context = db.CreateDbContext())
        {
            await context.Computers.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.IpAddress, "10.0.1.21")
                .SetProperty(c => c.DnsName, "pc-01.corp.example")
                .SetProperty(c => c.LoggedOnUser, @"CORP\m.mueller")
                .SetProperty(c => c.PrimaryUser, @"CORP\a.schmidt")
                .SetProperty(c => c.DirectoryPath, "OU=Laptops,OU=Clients,DC=corp,DC=example")
                .SetProperty(c => c.OsName, "Microsoft Windows 11 Pro")
                .SetProperty(c => c.OsRelease, "24H2")
                .SetProperty(c => c.Model, "Latitude 5440")
                .SetProperty(c => c.IsOnline, true)
                .SetProperty(c => c.AgentKeyHash, "hash")
                .SetProperty(c => c.LastSeenUtc, seen)
                // Der Agent hat sich später gemeldet als die letzte Erreichbarkeitsprüfung: das zählt als zuletzt gesehen.
                .SetProperty(c => c.AgentLastSeenUtc, seen.AddHours(2)));
        }

        var infos = await service.InfoAsync([ids[0], ids[1], ids[0], 999]);

        // Doppelte Ids zählen einmal, unbekannte fehlen.
        Assert.Equal(ids.Order(), infos.Keys.Order());
        var info = infos[ids[0]];
        Assert.Equal(("10.0.1.21", @"CORP\m.mueller", @"CORP\a.schmidt", "Clients/Laptops"), (info.IpAddress, info.LoggedOnUser, info.PrimaryUser, info.DirectoryOu));
        Assert.Equal("Windows 11 Pro 24H2", info.Os);
        Assert.True(info.HasAgent);
        Assert.Equal(seen.AddHours(2), info.LastSeenUtc);
        // Seiten, die den Rechner schon geladen haben, bauen dieselben Daten selbst.
        Assert.Equal(info, ComputerInfo.From((await service.GetAsync(ids[0]))!));

        var bare = infos[ids[1]];
        Assert.Equal(("pc-02", null, null, null, false), (bare.Name, bare.IpAddress, bare.DirectoryOu, bare.Os, bare.HasAgent));
        Assert.Empty(await service.InfoAsync([]));
    }
}
