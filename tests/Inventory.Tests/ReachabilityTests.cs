using System.Net;
using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>
/// Rechner erreicht der Server über ihren Namen. Die IP-Adresse aus dem DHCP ist nur ein Hinweis, wo der Rechner zuletzt
/// selbst gesehen wurde: im Büro, im VPN oder im Heimnetz, und morgen vielleicht unter einer anderen.
/// </summary>
public class ReachabilityTests
{
    private sealed class Clock(DateTime now) : TimeProvider
    {
        private DateTimeOffset _now = new(now, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private static readonly DateTime Start = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_reachability_check_remembers_only_an_address_where_the_computer_itself_answered()
    {
        using var db = new TestDb();
        var answer = new ProbeResult(false, "10.0.0.7", "Ports 445/5985 unreachable");
        var computers = new ComputerService(db, new FixedProbe(_ => answer));
        var pc = (await computers.ImportAsync("pc-01"))[0];

        // Der DNS zeigt auf eine Adresse, unter der niemand antwortet, dann auf einen anderen Rechner, dann auf einen, der
        // keinen Namen nennt.
        await computers.ProbeAsync([pc.Id]);
        answer = new ProbeResult(true, "10.0.0.7", null, "PC-99");
        await computers.ProbeAsync([pc.Id]);
        answer = new ProbeResult(true, "10.0.0.7", null);
        await computers.ProbeAsync([pc.Id]);
        Assert.Null((await computers.GetAsync(pc.Id))!.IpAddress);
        Assert.Empty(await computers.IpHistoryAsync(pc.Id));

        answer = new ProbeResult(true, "10.0.0.8", null, "PC-01");
        await computers.ProbeAsync([pc.Id]);
        var seen = (await computers.GetAsync(pc.Id))!;
        Assert.Equal("10.0.0.8", seen.IpAddress);
        Assert.False(seen.IpOutdated(DateTime.UtcNow));
        var entry = Assert.Single(await computers.IpHistoryAsync(pc.Id));
        Assert.Equal(("10.0.0.8", IpSource.Probe), (entry.Address, entry.Source));

        // Ist der Rechner wieder weg, bleibt die Adresse, unter der er zuletzt war; der DNS sagt inzwischen etwas anderes.
        answer = new ProbeResult(false, "10.0.0.50", "Ports 445/5985 unreachable");
        await computers.ProbeAsync([pc.Id]);
        Assert.Equal("10.0.0.8", (await computers.GetAsync(pc.Id))!.IpAddress);
    }

    [Fact]
    public async Task The_history_keeps_the_last_ten_addresses_and_until_when_each_was_seen()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var pc = (await computers.ImportAsync("pc-01"))[0];
        async Task See(string ip, int hours, IpSource source = IpSource.Probe)
        {
            await using var context = db.CreateDbContext();
            var computer = context.Computers.Single(c => c.Id == pc.Id);
            await IpSightings.RecordAsync(context, [new IpSightings.Sighting(computer, ip, source, Start.AddHours(hours))], default);
            await context.SaveChangesAsync();
        }

        await See("10.0.0.5", 0);
        await See("10.0.0.5", 2);
        await See("10.8.0.20", 10, IpSource.Agent);
        await See("10.0.0.9", 30);
        await See("10.0.0.9", 35);

        var history = await computers.IpHistoryAsync(pc.Id);
        Assert.Equal(["10.0.0.9", "10.8.0.20", "10.0.0.5"], history.Select(h => h.Address));
        // Die alte Adresse galt bis zu ihrer letzten Bestätigung, die aktuelle bis jetzt.
        Assert.Equal((Start, Start.AddHours(2)), (history[2].FirstSeenUtc, history[2].LastSeenUtc));
        Assert.Equal((Start.AddHours(30), Start.AddHours(35)), (history[0].FirstSeenUtc, history[0].LastSeenUtc));
        Assert.Equal(IpSource.Agent, history[1].Source);
        // Zurück unter einer früheren Adresse: kein zweiter Eintrag, sie rückt nach vorn.
        await See("10.0.0.5", 40);
        Assert.Equal(["10.0.0.5", "10.0.0.9", "10.8.0.20"], (await computers.IpHistoryAsync(pc.Id)).Select(h => h.Address));

        for (var i = 0; i < 12; i++)
            await See($"10.1.0.{i}", 50 + i);
        history = await computers.IpHistoryAsync(pc.Id);
        Assert.Equal(ComputerIpSighting.Limit, history.Count);
        Assert.Equal("10.1.0.11", history[0].Address);
        Assert.DoesNotContain(history, h => h.Address == "10.0.0.5");
        await using var check = db.CreateDbContext();
        Assert.Equal(ComputerIpSighting.Limit, await check.ComputerIpSightings.CountAsync());
    }

    [Fact]
    public async Task Duplicates_from_simultaneous_sightings_are_merged()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var pc = (await computers.ImportAsync("pc-01"))[0];
        await using (var context = db.CreateDbContext())
        {
            // Agent und Prüfung haben dieselbe neue Adresse gleichzeitig eingetragen.
            context.ComputerIpSightings.AddRange(
                new ComputerIpSighting { ComputerId = pc.Id, Address = "10.0.0.5", FirstSeenUtc = Start, LastSeenUtc = Start, Source = IpSource.Agent },
                new ComputerIpSighting { ComputerId = pc.Id, Address = "10.0.0.5", FirstSeenUtc = Start.AddSeconds(1), LastSeenUtc = Start.AddSeconds(1) });
            await context.SaveChangesAsync();
            await context.Computers.Where(c => c.Id == pc.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, "10.0.0.5").SetProperty(c => c.IpSeenUtc, Start));
        }
        Assert.Single(await computers.IpHistoryAsync(pc.Id));

        await using (var context = db.CreateDbContext())
        {
            var computer = context.Computers.Single(c => c.Id == pc.Id);
            await IpSightings.RecordAsync(context, [new IpSightings.Sighting(computer, "10.0.0.9", IpSource.Probe, Start.AddHours(1))], default);
            await IpSightings.RecordAsync(context, [new IpSightings.Sighting(computer, "10.0.0.5", IpSource.Probe, Start.AddHours(2))], default);
            await context.SaveChangesAsync();
        }
        await using var check = db.CreateDbContext();
        Assert.Equal(["10.0.0.5", "10.0.0.9"], (await check.ComputerIpSightings.OrderBy(s => s.Address).ToListAsync()).Select(s => s.Address));
    }

    [Fact]
    public async Task A_sighting_saved_meanwhile_by_someone_else_wins_if_it_is_newer()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var pc = (await computers.ImportAsync("pc-01"))[0];
        // Die Prüfung hat den Rechner geladen und braucht eine Weile; inzwischen meldet sich der Agent aus dem VPN.
        await using var probe = db.CreateDbContext();
        var loaded = probe.Computers.Single(c => c.Id == pc.Id);
        await using (var agent = db.CreateDbContext())
        {
            await IpSightings.RecordAsync(agent, [new IpSightings.Sighting(agent.Computers.Single(c => c.Id == pc.Id), "10.8.0.20", IpSource.Agent, Start.AddMinutes(1))], default);
            await agent.SaveChangesAsync();
        }

        await IpSightings.RecordAsync(probe, [new IpSightings.Sighting(loaded, "10.0.0.8", IpSource.Probe, Start)], default);
        await probe.SaveChangesAsync();
        var stored = (await computers.GetAsync(pc.Id))!;
        Assert.Equal(("10.8.0.20", (DateTime?)Start.AddMinutes(1)), (stored.IpAddress, stored.IpSeenUtc));

        // Eine spätere Sichtung gilt dagegen, und der Verlauf kennt beide.
        await IpSightings.RecordAsync(probe, [new IpSightings.Sighting(loaded, "10.0.0.8", IpSource.Probe, Start.AddMinutes(2))], default);
        await probe.SaveChangesAsync();
        Assert.Equal("10.0.0.8", (await computers.GetAsync(pc.Id))!.IpAddress);
        Assert.Equal(["10.0.0.8", "10.8.0.20"], (await computers.IpHistoryAsync(pc.Id)).Select(h => h.Address));
    }

    [Fact]
    public async Task The_first_agent_check_in_confirms_an_address_from_before_the_update()
    {
        using var db = new TestDb();
        var agents = new AgentService(db, new SettingsService(db), new Clock(Start));
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var key = await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = await agents.GetEnrollmentTokenAsync(), HostName = "PC-01", Version = "1.0" });
        await using (var context = db.CreateDbContext())
            await context.Computers.ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, "10.0.0.8").SetProperty(c => c.IpSeenUtc, (DateTime?)null));

        await agents.AuthenticateAsync(key, null, from: IPAddress.Parse("10.0.0.8"));
        Assert.Equal((DateTime?)Start, (await computers.ListAsync()).Single().IpSeenUtc);
    }

    [Fact]
    public async Task The_agent_brings_the_address_it_came_from_unless_several_agents_share_it()
    {
        using var db = new TestDb();
        var clock = new Clock(Start);
        var agents = new AgentService(db, new SettingsService(db), clock);
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var token = await agents.GetEnrollmentTokenAsync();
        var home = await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = token, HostName = "PC-HOME", Version = "1.0" });
        var other = await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = token, HostName = "PC-OTHER", Version = "1.0" });
        async Task<Computer> Stored(string name) => (await computers.ListAsync()).Single(c => c.Name == name);

        // Im Homeoffice über das VPN; Kestrel meldet IPv4 oft als IPv6-Adresse.
        await agents.AuthenticateAsync(home, null, from: IPAddress.Parse("::ffff:10.8.0.20"));
        Assert.Equal(("10.8.0.20", (DateTime?)Start), ((await Stored("PC-HOME")).IpAddress, (await Stored("PC-HOME")).IpSeenUtc));
        Assert.Equal(IpSource.Agent, Assert.Single(await computers.IpHistoryAsync((await Stored("PC-HOME")).Id)).Source);

        // Der Server selbst und IPv6 sind keine Adressen des Rechners.
        await agents.AuthenticateAsync(other, null, from: IPAddress.Loopback);
        await agents.AuthenticateAsync(other, null, from: IPAddress.Parse("fd00::5"));
        Assert.Null((await Stored("PC-OTHER")).IpAddress);

        // Ein Reverse Proxy: alle Agenten kommen von derselben Adresse. Dann zählt sie für keinen mehr.
        clock.Advance(TimeSpan.FromMinutes(2));
        await agents.AuthenticateAsync(other, null, from: IPAddress.Parse("10.8.0.20"));
        clock.Advance(TimeSpan.FromMinutes(2));
        await agents.AuthenticateAsync(home, null, from: IPAddress.Parse("10.8.0.20"));
        Assert.Null((await Stored("PC-OTHER")).IpAddress);
        Assert.Equal((DateTime?)Start, (await Stored("PC-HOME")).IpSeenUtc);
    }

    [Fact]
    public async Task While_the_agent_confirms_an_address_the_dns_does_not_replace_it()
    {
        using var db = new TestDb();
        var agents = new AgentService(db, new SettingsService(db), TimeProvider.System);
        // Der DNS kennt noch die Adresse aus dem Büro, und dort antwortet der Rechner sogar (zweiter Adapter).
        var computers = new ComputerService(db, new FixedProbe(_ => new ProbeResult(true, "10.0.0.8", null, "PC-HOME")));
        var key = await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = await agents.GetEnrollmentTokenAsync(), HostName = "PC-HOME", Version = "1.0" });
        await agents.AuthenticateAsync(key, null, from: IPAddress.Parse("10.8.0.20"));
        var id = (await computers.ListAsync()).Single().Id;

        await computers.ProbeAsync([id]);
        Assert.Equal("10.8.0.20", (await computers.GetAsync(id))!.IpAddress);

        // Ist der Agent still, zählt wieder, wo der Rechner auf die Prüfung antwortet.
        await using (var context = db.CreateDbContext())
            await context.Computers.ExecuteUpdateAsync(s => s.SetProperty(c => c.AgentLastSeenUtc, DateTime.UtcNow.AddHours(-1))
                .SetProperty(c => c.IpSeenUtc, DateTime.UtcNow.AddHours(-1)));
        await computers.ProbeAsync([id]);
        Assert.Equal("10.0.0.8", (await computers.GetAsync(id))!.IpAddress);
    }

    [Fact]
    public async Task A_mac_reports_its_own_address_unless_its_agent_just_came_from_another()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var store = new InventoryStore(db);
        var id = (await computers.ImportAsync("MAC-03")).Single().Id;
        var data = SimulatedInventory.Create("MAC-03");
        data.PrimaryIpAddress = "192.168.178.23";
        await using (var context = db.CreateDbContext())
            await context.Computers.ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, "10.8.0.20").SetProperty(c => c.IpSeenUtc, DateTime.UtcNow));

        // Im Heimnetz mit VPN: der Standard-Adapter hat die Adresse vom Router zu Hause, der Agent kam aus dem VPN.
        await store.SaveAsync(id, data);
        Assert.Equal("10.8.0.20", (await computers.GetAsync(id))!.IpAddress);

        await using (var context = db.CreateDbContext())
            await context.Computers.ExecuteUpdateAsync(s => s.SetProperty(c => c.IpSeenUtc, DateTime.UtcNow.AddHours(-1)));
        await store.SaveAsync(id, data);
        var mac = (await computers.GetAsync(id))!;
        Assert.Equal("192.168.178.23", mac.IpAddress);
        Assert.Equal(IpSource.Scan, (await computers.IpHistoryAsync(id))[0].Source);
    }

    [Fact]
    public async Task The_device_scan_links_by_address_only_while_it_is_fresh()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        await computers.ImportAsync("pc-fresh\npc-old");
        await using (var context = db.CreateDbContext())
        {
            await context.Computers.Where(c => c.Name == "pc-fresh").ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, "10.0.0.11").SetProperty(c => c.IpSeenUtc, DateTime.UtcNow));
            // Vor Wochen gesehen: der DHCP kann die Adresse längst einem anderen Rechner gegeben haben.
            await context.Computers.Where(c => c.Name == "pc-old").ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, "10.0.0.12").SetProperty(c => c.IpSeenUtc, DateTime.UtcNow.AddDays(-20)));
        }
        var devices = new DeviceService(db, new SimulatedDeviceProbe(), new ReversingProtector());
        var range = await devices.SaveRangeAsync(null, "Office", "10.0.0.0/24", true, null, null);

        // Beide antworten ohne Namen (SMB zu), sehen aber nach Windows aus.
        await devices.StoreAsync(range.Id, [
            new DeviceObservation { IpAddress = "10.0.0.11", PingReply = true, OpenPorts = [135, 3389] },
            new DeviceObservation { IpAddress = "10.0.0.12", PingReply = true, OpenPorts = [135, 3389] },
        ], default);

        var stored = await devices.ListAsync();
        Assert.Equal(DeviceKind.Windows, stored.Single(d => d.IpAddress == "10.0.0.11").Kind);
        var linked = (await computers.ListAsync()).ToDictionary(c => c.Name, c => c.Id);
        Assert.Equal(linked["pc-fresh"], stored.Single(d => d.IpAddress == "10.0.0.11").ComputerId);
        Assert.Null(stored.Single(d => d.IpAddress == "10.0.0.12").ComputerId);
    }
}
