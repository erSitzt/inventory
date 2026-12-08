using System.Text.Json;
using Inventory.Contracts;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Prüfungen über Netzwerkgeräte, Subnetze und Hosts, und die tägliche Sammelmail.</summary>
public partial class AlertTests
{
    [Fact]
    public async Task Network_checks_find_missing_devices_low_supplies_full_subnets_and_disconnected_hosts()
    {
        using var rig = new Rig();
        await rig.ChannelAsync();
        var now = rig.Time.GetUtcNow().UtcDateTime;
        var addresses = new IpAddressService(rig.Db, new SimulatedAddressProbe(), new SimulatedDnsZoneSource(), new SettingsService(rig.Db),
            new CredentialService(rig.Db, new ReversingProtector()), rig.Time);
        var alerts = new AlertService(rig.Db, rig.Collections, rig.Notifications, rig.Queue, new SettingsService(rig.Db), rig.Time, addresses: addresses);
        await addresses.SaveSubnetAsync(null, "Klein", "10.9.9.0/29", null, null, null, null, false, 24);
        await addresses.SaveSubnetAsync(null, "Groß", "10.8.0.0/24", null, null, null, null, false, 24);
        await using (var db = rig.Db.CreateDbContext())
        {
            var range = new NetworkRange { Name = "Büro", Addresses = "10.9.9.0/24", LastScanUtc = now.AddHours(-1) };
            var unscanned = new NetworkRange { Name = "Lager", Addresses = "10.7.0.0/24", LastScanUtc = now.AddHours(-6) };
            db.NetworkRanges.AddRange(range, unscanned);
            NetworkDevice Device(string ip, string name, DeviceKind kind, double hoursAgo, NetworkRange? at) => new()
            {
                IpAddress = ip, Name = name, DetectedKind = kind, LastSeenUtc = now.AddHours(-hoursAgo), FirstSeenUtc = now.AddDays(-30), NetworkRange = at,
            };
            var printer = Device("10.9.9.1", "Drucker", DeviceKind.Printer, 0, range);
            printer.Supplies.Add(new DeviceSupply { Description = "Black Toner", Level = 5, Capacity = 100 });
            printer.Supplies.Add(new DeviceSupply { Description = "Cyan Toner", Level = 50, Capacity = 100 });
            // Früher ein Drucker, jetzt als Switch eingestuft: Sein alter Tonerstand zählt nicht mehr.
            var former = Device("10.9.9.20", "Ex-Drucker", DeviceKind.Printer, 0, range);
            former.KindOverride = DeviceKind.Switch;
            former.Supplies.Add(new DeviceSupply { Description = "Black Toner", Level = 1, Capacity = 100 });
            db.NetworkDevices.AddRange(printer, former,
                Device("10.9.9.2", "Switch weg", DeviceKind.Switch, 5, range),
                Device("10.9.9.3", "Switch da", DeviceKind.Switch, 0.5, range),
                Device("10.9.9.4", "Kamera weg", DeviceKind.Camera, 5, range),
                Device("10.9.9.5", "Ohne Bereich", DeviceKind.Switch, 5, null),
                Device("10.7.0.2", "Seit Scan nicht geprüft", DeviceKind.Switch, 5, unscanned));
            var manager = new HypervisorManager { Name = "vcenter", Url = "https://vcenter.example.test" };
            db.HypervisorManagers.Add(manager);
            await db.SaveChangesAsync();
            // Zwei Verwaltungen mit je einem "esx01": gleicher Name, zwei Hosts.
            var other = new HypervisorManager { Name = "vcenter2", Url = "https://vcenter2.example.test" };
            db.HypervisorManagers.Add(other);
            await db.SaveChangesAsync();
            db.HypervisorHosts.AddRange(new HypervisorHost { ManagerId = manager.Id, ExternalId = "host-1", Name = "esx01", Connected = false, SeenUtc = now },
                new HypervisorHost { ManagerId = manager.Id, ExternalId = "host-2", Name = "esx02", Connected = true, SeenUtc = now },
                new HypervisorHost { ManagerId = other.Id, ExternalId = "host-1", Name = "esx01", Connected = false, SeenUtc = now });
            await db.SaveChangesAsync();
        }

        async Task<string[]> FindAsync(AlertKind kind, AlertCheckSettings? check = null) =>
            (await alerts.PreviewAsync(new AlertRule { Name = "", Kind = kind, Check = check })).Findings.Select(f => $"{f.Subject}|{f.Detail}").ToArray();

        // Nur die Switch-Art aus der Vorgabe, im gescannten Bereich und lange genug weg.
        Assert.Equal(["Switch weg|10.9.9.2"], await FindAsync(AlertKind.DeviceUnreachable));
        Assert.Equal(["Drucker|Black Toner"], await FindAsync(AlertKind.SupplyLow));
        Assert.Equal(["esx01|", "esx01|"], await FindAsync(AlertKind.HostDisconnected));
        // Im /29 sind fünf von sechs Adressen belegt, im /24 alles frei.
        Assert.Equal(["Klein|10.9.9.0/29"], await FindAsync(AlertKind.SubnetFull, new AlertCheckSettings { Percent = 50, Addresses = 3 }));
        Assert.Empty(await FindAsync(AlertKind.SubnetFull));

        var preview = await alerts.PreviewAsync(new AlertRule { Name = "", Kind = AlertKind.HostDisconnected });
        Assert.Equal((null, null), (preview.InScope, preview.NotScanned));
        await Assert.ThrowsAsync<ArgumentException>(() => alerts.SaveAsync(
            new AlertRule { Name = "Geräte", Kind = AlertKind.DeviceUnreachable, Check = new AlertCheckSettings { Hours = 2 } }, []));

        // Der Titel zählt die Hosts, nicht ihre Namen.
        await alerts.SaveAsync(new AlertRule { Name = "Hosts", Kind = AlertKind.HostDisconnected }, []);
        Assert.Equal(1, await alerts.EvaluateAsync());
        Assert.Equal(["Hosts: Host not connected: 2 hosts"], rig.Titles);
    }

    [Fact]
    public async Task Summaries_keep_their_hour_through_the_clock_change_and_after_downtime()
    {
        using var rig = new Rig();
        await rig.ChannelAsync();
        // Mitteleuropäische Zeit, selbst gebaut, damit der Test nicht von den Zeitzonen des Systems abhängt.
        rig.Time.Zone = TimeZoneInfo.CreateCustomTimeZone("Test/CET", TimeSpan.FromHours(1), "CET", "CET", "CEST",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
        ]);
        rig.Time.Set(new DateTimeOffset(2040, 10, 27, 12, 0, 0, TimeSpan.Zero));
        var (pc, _) = await TwoComputersAsync(rig);
        await UpdateAsync(rig, pc, c => (c.FirewallPublic, c.SystemDriveProtected) = (false, false));
        await rig.Alerts.SaveAsync(new AlertRule { Name = "Firewall", Kind = AlertKind.FirewallOff, DigestMinutes = 2 * 60 }, []);
        await rig.Alerts.EvaluateAsync();

        // 28.10.2040: Um 03:00 Sommerzeit gehen die Uhren auf 02:00 zurück; 02:10 gibt es zweimal, um 00:10 und um 01:10 UTC.
        rig.Time.Set(new DateTimeOffset(2040, 10, 28, 0, 10, 0, TimeSpan.Zero));
        Assert.Equal(1, await rig.Alerts.EvaluateAsync());
        Assert.Equal(0, await rig.NextAsync());
        rig.Time.Set(new DateTimeOffset(2040, 10, 28, 1, 10, 0, TimeSpan.Zero));
        Assert.Equal(0, await rig.Alerts.EvaluateAsync());
        // Am Tag danach um 02:00 Winterzeit, 01:00 UTC.
        rig.Time.Set(new DateTimeOffset(2040, 10, 29, 0, 50, 0, TimeSpan.Zero));
        Assert.Equal(0, await rig.Alerts.EvaluateAsync());
        rig.Time.Set(new DateTimeOffset(2040, 10, 29, 1, 5, 0, TimeSpan.Zero));
        Assert.Equal(1, await rig.Alerts.EvaluateAsync());

        // Eine zweite Regel um 03:00; der Server ist bis 05:00 aus: Beide Uhrzeiten sind fällig, jede bekommt ihre eigene Sammelmail.
        await rig.Alerts.SaveAsync(new AlertRule { Name = "BitLocker", Kind = AlertKind.EncryptionOff, DigestMinutes = 3 * 60 }, []);
        await rig.Alerts.EvaluateAsync();
        rig.Time.Set(new DateTimeOffset(2040, 10, 30, 4, 0, 0, TimeSpan.Zero));
        Assert.Equal(2, await rig.Alerts.EvaluateAsync());

        // Die Firewall ist wieder an, aber neun Tage lang nimmt kein Kanal an: Die Entwarnung wartet und kommt mit der nächsten Sammelmail.
        await UpdateAsync(rig, pc, c => c.FirewallPublic = true);
        rig.Webhook.Fail = "HTTP 503";
        for (var day = 0; day < 9; day++)
        {
            rig.Time.Advance(TimeSpan.FromDays(1));
            Assert.Equal(0, await rig.Alerts.EvaluateAsync());
        }
        rig.Webhook.Fail = null;
        rig.Time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(2, await rig.Alerts.EvaluateAsync());
        var firewall = rig.Webhook.Sent.Select(s => JsonDocument.Parse(s.Json).RootElement)
            .Last(m => m.GetProperty("items")[0].GetProperty("name").GetString() == "Firewall").GetProperty("items")[0];
        Assert.Equal(("Firewall off (1 resolved)", "0 open"), (firewall.GetProperty("detail").GetString(), firewall.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task Stopped_automatic_services_are_reported_unless_they_rest_on_purpose()
    {
        using var rig = new Rig();
        var (pc, scanned) = await TwoComputersAsync(rig);
        await UpdateAsync(rig, pc, c =>
        {
            ComputerWindowsService Service(string name, string state = "Stopped", string mode = "Auto", bool? delayed = false, bool? trigger = false, int? exit = 1)
                => new() { Name = name, DisplayName = name == "Spooler" ? "Druckwarteschlange" : name, State = state, StartMode = mode, DelayedStart = delayed, TriggerStart = trigger, ExitCode = exit };
            c.Services.Add(Service("Spooler", exit: 1067));
            c.Services.Add(Service("gupdate", delayed: true, exit: 0));
            c.Services.Add(Service("MyAgent", delayed: true));
            c.Services.Add(Service("TrigSvc", trigger: true, exit: 0));
            c.Services.Add(Service("CleanSvc", exit: 0));
            c.Services.Add(Service("NeverSvc", exit: 1077));
            // NTSTATUS-artig: höchstes Bit gesetzt, als int negativ.
            c.Services.Add(Service("NtSvc", exit: unchecked((int)0xC0000005)));
            // Ein älterer Agent liefert keine Startdetails: Dann zählt nur die Ausnahmeliste.
            c.Services.Add(Service("OldAgentSvc", delayed: null, trigger: null, exit: null));
            c.Services.Add(Service("ManualSvc", mode: "Manual"));
            c.Services.Add(Service("RunningSvc", state: "Running"));
        });

        async Task<string[]> FindAsync(AlertCheckSettings? check = null) =>
            (await rig.Alerts.PreviewAsync(new AlertRule { Name = "", Kind = AlertKind.ServiceStopped, Check = check })).Findings
                .Select(f => $"{f.Detail}|{f.Value}|{f.Level}").Order().ToArray();

        Assert.Equal(["Druckwarteschlange (Spooler)|stopped, exit 1067|Error", "NeverSvc|stopped, exit 1077|Warning", "NtSvc|stopped, exit 0xC0000005|Error",
            "OldAgentSvc|stopped|Warning"], await FindAsync());
        var spooler = (await rig.Alerts.PreviewAsync(new AlertRule { Name = "", Kind = AlertKind.ServiceStopped })).Findings.First(f => f.Key.EndsWith("/Spooler"));
        Assert.Equal($"computers/{pc}?tab=services", spooler.Path);
        // Eigene Liste: Auch verzögerte und sauber beendete Dienste zählen, Platzhalter und Anzeigenamen gehen.
        Assert.Equal(["CleanSvc|stopped|Warning", "MyAgent|stopped, exit 1|Error"], await FindAsync(new AlertCheckSettings { Services = "my*, cleansvc" }));
        Assert.Equal(["Druckwarteschlange (Spooler)|stopped, exit 1067|Error"], await FindAsync(new AlertCheckSettings { Services = "Druck*" }));
        Assert.Equal(["NeverSvc|stopped, exit 1077|Warning"], await FindAsync(new AlertCheckSettings { Exclude = "Spooler; old*; nt*" }));

        // Gespeichert wird die Liste einheitlich.
        var rule = await rig.Alerts.SaveAsync(new AlertRule { Name = "Dienste", Kind = AlertKind.ServiceStopped,
            Check = new AlertCheckSettings { Services = " Spooler ;\nMy*,, spooler", Exclude = "" } }, []);
        Assert.Equal(("Spooler, My*", null), (rule.Check!.Services, rule.Check.Exclude));
        Assert.Equal(AlertCheckSettings.DefaultServiceExclusions, AlertCheckSettings.Default(AlertKind.ServiceStopped).Exclude);

        // Was der Agent liefert, kommt über die Speicherung des Scans bei der Prüfung an.
        await new InventoryStore(rig.Db).SaveAsync(scanned, new InventoryData
        {
            ComputerName = "PC-02",
            Services =
            [
                new ServiceItem { Name = "Crash", State = "Stopped", StartMode = "Auto", DelayedStart = false, TriggerStart = false, ExitCode = 1067 },
                new ServiceItem { Name = "Later", State = "Stopped", StartMode = "Auto", DelayedStart = true, TriggerStart = false, ExitCode = 1067 },
                new ServiceItem { Name = "OnDemand", State = "Stopped", StartMode = "Auto", DelayedStart = false, TriggerStart = true, ExitCode = 0 },
            ],
        });
        var fromScan = (await rig.Alerts.PreviewAsync(new AlertRule { Name = "", Kind = AlertKind.ServiceStopped })).Findings.Where(f => f.ComputerId == scanned);
        Assert.Equal(["Crash|stopped, exit 1067|Error"], fromScan.Select(f => $"{f.Detail}|{f.Value}|{f.Level}").ToArray());
    }

    [Fact]
    public async Task Daily_rules_report_together_in_one_summary_at_their_time()
    {
        using var rig = new Rig();
        await rig.ChannelAsync();
        await new SettingsService(rig.Db).SetAsync(SettingKeys.AgentServerUrl, "https://inventory.example.local:5100/");
        var (pc, other) = await TwoComputersAsync(rig);
        await DisksAsync(rig, pc, ("C:", null, 100, 3), ("D:", null, 100, 8));
        await UpdateAsync(rig, other, c => c.FirewallPublic = false);
        // Die Uhr steht auf 08:00 UTC; die Sammelmail kommt um 07:00.
        var disks = await rig.Alerts.SaveAsync(new AlertRule { Name = "Platten", Kind = AlertKind.DiskFull, DigestMinutes = 7 * 60 }, []);
        await rig.Alerts.SaveAsync(new AlertRule { Name = "Firewall", Kind = AlertKind.FirewallOff, DigestMinutes = 7 * 60 }, []);
        await rig.Alerts.SaveAsync(new AlertRule { Name = "Sofort", Kind = AlertKind.EncryptionOff }, []);

        // Tagesregeln melden nicht sofort.
        Assert.Equal(0, await rig.Alerts.EvaluateAsync());
        Assert.Equal(3, (await rig.Alerts.ListProblemsAsync()).Count);
        rig.Time.Advance(TimeSpan.FromHours(22));
        Assert.Equal(0, await rig.NextAsync());

        // 07:05 am nächsten Tag: eine Nachricht für beide Regeln, die schwerere zuerst.
        rig.Time.Advance(TimeSpan.FromMinutes(55));
        Assert.Equal(1, await rig.NextAsync());
        var digest = Last(rig);
        Assert.Equal("What needs attention today", digest.GetProperty("title").GetString());
        Assert.Equal(["Platten", "Firewall"], digest.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ToArray());
        Assert.Equal(["Disk almost full (2 new)", "Firewall off (1 new)"], digest.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("detail").GetString()).ToArray());
        Assert.Equal(["2 open", "1 open"], digest.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("value").GetString()).ToArray());
        Assert.Equal("New since the last summary: 3 · resolved: 0", digest.GetProperty("note").GetString());
        Assert.EndsWith($"tab=problems&rule={disks.Id}", digest.GetProperty("items")[0].GetProperty("link").GetString());
        Assert.Equal(0, await rig.NextAsync());

        // Am nächsten Tag: D: ist aufgeräumt.
        await DisksAsync(rig, pc, ("C:", null, 100, 3), ("D:", null, 100, 60));
        rig.Time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(1, await rig.NextAsync());
        digest = Last(rig);
        Assert.Equal("Disk almost full (1 resolved)", digest.GetProperty("items")[0].GetProperty("detail").GetString());
        Assert.Equal("New since the last summary: 0 · resolved: 1", digest.GetProperty("note").GetString());
        Assert.Equal(["What needs attention today", "What needs attention today"], rig.Titles.Where(t => !t.StartsWith("Sofort")).ToArray());
    }

    [Fact]
    public async Task A_summary_no_channel_accepts_comes_again_and_rules_with_other_channels_get_their_own()
    {
        using var rig = new Rig();
        var mail = await rig.ChannelAsync("Mail");
        await rig.ChannelAsync("Chat");
        var (pc, _) = await TwoComputersAsync(rig);
        await UpdateAsync(rig, pc, c => (c.FirewallPublic, c.SystemDriveProtected) = (false, false));
        await rig.Alerts.SaveAsync(new AlertRule { Name = "Firewall", Kind = AlertKind.FirewallOff, DigestMinutes = 7 * 60 }, []);
        await rig.Alerts.SaveAsync(new AlertRule { Name = "BitLocker", Kind = AlertKind.EncryptionOff, DigestMinutes = 7 * 60 }, [mail.Id]);
        await rig.Alerts.EvaluateAsync();

        rig.Webhook.Fail = "HTTP 503";
        rig.Time.Advance(TimeSpan.FromHours(23));
        Assert.Equal(0, await rig.NextAsync());
        rig.Webhook.Fail = null;
        // Zwei Kanalwahlen, zwei Sammelmails; die an alle Kanäle geht über beide.
        Assert.Equal(2, await rig.NextAsync());
        Assert.Equal(3, rig.Webhook.Sent.Count);
        Assert.Equal(0, await rig.NextAsync());

        // Was in der Sammelmail stand, gilt als gemeldet: Auf "sofort" umgestellt, kommt es nicht noch einmal.
        var rule = (await rig.Alerts.ListAsync()).Single(r => r.Name == "Firewall");
        await rig.Alerts.SaveAsync(new AlertRule { Id = rule.Id, Name = "Firewall", Kind = AlertKind.FirewallOff }, []);
        Assert.Equal(0, await rig.NextAsync());
        await using var db = rig.Db.CreateDbContext();
        Assert.All(await db.AlertProblems.ToListAsync(), p => Assert.NotNull(p.NotifiedUtc));
    }
}
