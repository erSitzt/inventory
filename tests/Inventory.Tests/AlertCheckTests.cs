using System.Text.Json;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Prüfungen: Funde je Rechner, offene Probleme, Erinnerung und Entwarnung.</summary>
public partial class AlertTests
{
    private const long Gb = 1L << 30;

    [Fact]
    public async Task A_full_disk_is_reported_once_reminded_and_reported_again_when_resolved()
    {
        using var rig = new Rig();
        await rig.ChannelAsync();
        var (pc, big) = await TwoComputersAsync(rig);
        await DisksAsync(rig, pc, ("C:", "System", 237, 19), ("D:", "Daten", 500, 18));
        // 300 GB frei sind nur 7 % von 4 TB, aber reichlich Platz: Beide Grenzen müssen unterschritten sein.
        await DisksAsync(rig, big, ("C:", null, 4000, 300));
        var rule = await rig.Alerts.SaveAsync(new AlertRule { Name = "Platten", Kind = AlertKind.DiskFull, ReminderHours = 24 }, []);
        Assert.Equal(new AlertCheckSettings { Percent = 10, Gigabytes = 20 }, rule.Check);

        Assert.Equal(1, await rig.Alerts.EvaluateAsync());
        var sent = Last(rig);
        Assert.Equal("Platten: Disk almost full: pc-01", sent.GetProperty("title").GetString());
        Assert.Equal("error", sent.GetProperty("severity").GetString());
        // Das kritischere Laufwerk zuerst; die Nachricht nennt den Stand der Daten und führt zur Liste der offenen Probleme.
        Assert.Equal(["D: Daten", "C: System"], sent.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("detail").GetString()).ToArray());
        Assert.Equal(["error", "warning"], sent.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("level").GetString()).ToArray());
        Assert.StartsWith("18 GB of 500 GB free (3", sent.GetProperty("items")[0].GetProperty("value").GetString());
        Assert.StartsWith("As of the last scan", sent.GetProperty("note").GetString());
        Assert.Equal("All computers", sent.GetProperty("facts")[0].GetProperty("value").GetString());

        // Solange das Problem besteht, keine Wiederholung; nach einem Tag eine Erinnerung.
        Assert.Equal(0, await rig.NextAsync());
        Assert.Equal(2, (await rig.Alerts.ListProblemsAsync()).Count);
        Assert.Equal(2, (await rig.Alerts.OpenCountsAsync())[rule.Id]);
        rig.Time.Advance(TimeSpan.FromHours(24));
        Assert.Equal(1, await rig.NextAsync());
        Assert.Equal("Platten: Disk almost full: pc-01 – still open", Last(rig).GetProperty("title").GetString());
        Assert.Equal(0, await rig.NextAsync());

        // D: wird aufgeräumt: Entwarnung nur für D:, C: bleibt offen.
        await DisksAsync(rig, pc, ("C:", "System", 237, 19), ("D:", "Daten", 500, 200));
        Assert.Equal(1, await rig.NextAsync());
        var resolved = Last(rig);
        Assert.Equal(("Platten: Disk almost full: pc-01 – resolved", "resolved"), (resolved.GetProperty("title").GetString(), resolved.GetProperty("severity").GetString()));
        Assert.Equal(["D: Daten"], resolved.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("detail").GetString()).ToArray());
        Assert.Equal(["C: System"], (await rig.Alerts.ListProblemsAsync()).Select(p => p.Detail).ToArray());
        Assert.Equal(0, await rig.NextAsync());

        // Behobene bleiben eine Woche gespeichert, dann sind sie weg.
        rig.Time.Advance(TimeSpan.FromDays(8));
        await rig.NextAsync();
        await using var db = rig.Db.CreateDbContext();
        Assert.Equal(["C: System"], await db.AlertProblems.Select(p => p.Detail).ToListAsync());
    }

    [Fact]
    public async Task Every_check_finds_the_bad_computer_and_not_the_good_one_and_the_preview_stores_nothing()
    {
        using var rig = new Rig();
        var (bad, good) = await TwoComputersAsync(rig);
        var now = rig.Time.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        await UpdateAsync(rig, bad, c =>
        {
            (c.LastScanUtc, c.LastSeenUtc, c.DefenderEnabled, c.DefenderRealTime) = (now.AddDays(-30), now.AddDays(-30), true, false);
            (c.FirewallDomain, c.FirewallPrivate, c.FirewallPublic, c.SystemDriveProtected) = (true, true, false, false);
            (c.UpdatePendingSecurityCount, c.UpdateLastInstallUtc, c.UpdateRebootRequired, c.LastBootUtc) = (3, now.AddDays(-20), true, now.AddDays(-10));
            (c.BatteryPresent, c.BatteryHealthPercent, c.WarrantyUntil) = (true, 40, today.AddDays(10));
            c.PhysicalDisks.Add(new ComputerPhysicalDisk { Model = "Disk A", SerialNumber = "S1", SizeBytes = 500 * Gb, Health = "Unhealthy" });
            c.Services.Add(new ComputerWindowsService { Name = "Spooler", State = "Stopped", StartMode = "Auto", ExitCode = 1067 });
        });
        await UpdateAsync(rig, good, c =>
        {
            (c.LastScanUtc, c.LastSeenUtc, c.DefenderEnabled, c.DefenderRealTime) = (now.AddDays(-1), now.AddDays(-1), true, true);
            (c.FirewallDomain, c.FirewallPrivate, c.FirewallPublic, c.SystemDriveProtected) = (true, true, true, true);
            (c.UpdatePendingSecurityCount, c.UpdateLastInstallUtc, c.UpdateRebootRequired, c.LastBootUtc) = (3, now.AddDays(-2), true, now.AddDays(-1));
            (c.BatteryPresent, c.BatteryHealthPercent, c.WarrantyUntil) = (true, 80, today.AddDays(100));
            c.PhysicalDisks.Add(new ComputerPhysicalDisk { Model = "Disk B", SerialNumber = "S2", SizeBytes = 500 * Gb, Health = "Healthy" });
        });

        foreach (var kind in Enum.GetValues<AlertKind>().Where(AlertRule.IsComputerCheck).Except([AlertKind.DiskFull]))
        {
            var preview = await rig.Alerts.PreviewAsync(new AlertRule { Name = "", Kind = kind });
            Assert.True(preview.Findings.Select(f => f.Subject).SequenceEqual(["pc-01"]), $"{kind}: {string.Join(", ", preview.Findings.Select(f => f.Subject))}");
            Assert.Equal((2, 1), (preview.InScope, preview.NotScanned));
        }

        // Grenzfälle: ein anderer Virenschutz schützt; veraltete Definitionen sind eine Warnung; eine abgelaufene Garantie zählt.
        await UpdateAsync(rig, bad, c => (c.AntivirusProducts, c.WarrantyUntil) = ("Sophos Endpoint", today.AddDays(-1)));
        await UpdateAsync(rig, good, c => c.AntivirusDefinitionsOutdated = true);
        var antivirus = (await rig.Alerts.PreviewAsync(new AlertRule { Name = "", Kind = AlertKind.AntivirusProblem })).Findings.Single();
        Assert.Equal(("pc-02", "Definitions outdated", NotificationSeverity.Warning), (antivirus.Subject, antivirus.Value, antivirus.Level));
        var warranty = (await rig.Alerts.PreviewAsync(new AlertRule { Name = "", Kind = AlertKind.WarrantyEnding })).Findings.Single();
        Assert.StartsWith("ended on", warranty.Value);
        // Zwei baugleiche Platten ohne Seriennummer bleiben zwei Probleme.
        await UpdateAsync(rig, good, c =>
        {
            c.PhysicalDisks.Add(new ComputerPhysicalDisk { Model = "Disk C", SizeBytes = 500 * Gb, Health = "Warning" });
            c.PhysicalDisks.Add(new ComputerPhysicalDisk { Model = "Disk C", SerialNumber = "", SizeBytes = 500 * Gb, Health = "Warning" });
        });
        var health = (await rig.Alerts.PreviewAsync(new AlertRule { Name = "", Kind = AlertKind.DiskHealth })).Findings;
        Assert.Equal([$"c{good}/Disk C", $"c{good}/Disk C#2"], health.Where(f => f.Subject == "pc-02").Select(f => f.Key).Order().ToArray());

        await using var db = rig.Db.CreateDbContext();
        Assert.Empty(await db.AlertProblems.ToListAsync());
    }

    [Fact]
    public async Task A_check_only_looks_at_its_collection_and_closes_silently_when_a_computer_leaves()
    {
        using var rig = new Rig();
        await rig.ChannelAsync();
        var (inside, outside) = await TwoComputersAsync(rig);
        await UpdateAsync(rig, inside, c => c.FirewallPublic = false);
        await UpdateAsync(rig, outside, c => c.FirewallPublic = false);
        var collection = await rig.Collections.SaveAsync(null, "Server", null, false, true, []);
        await rig.Collections.AddMembersAsync(collection.Id, [inside]);
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Alerts.SaveAsync(
            new AlertRule { Name = "Firewall", Kind = AlertKind.FirewallOff, Check = new AlertCheckSettings { InCollection = true } }, []));
        await rig.Alerts.SaveAsync(new AlertRule { Name = "Firewall", Kind = AlertKind.FirewallOff, CollectionId = collection.Id, Check = new AlertCheckSettings { InCollection = true } }, []);

        Assert.Equal(1, await rig.Alerts.EvaluateAsync());
        Assert.Equal("Firewall: Firewall off: pc-01", rig.Titles.Single());
        Assert.Equal("Server", Last(rig).GetProperty("facts")[0].GetProperty("value").GetString());

        // Verlässt der Rechner die Sammlung, ist das keine Entwarnung.
        await rig.Collections.RemoveMembersAsync(collection.Id, [inside]);
        Assert.Equal(0, await rig.NextAsync());
        Assert.Empty(await rig.Alerts.ListProblemsAsync());

        // Ohne ihre Sammlung ruht die Regel, statt plötzlich für alle Rechner zu gelten.
        await rig.Collections.DeleteAsync(collection.Id);
        Assert.Equal(0, await rig.NextAsync());
        Assert.True((await rig.Alerts.ListAsync()).Single().CollectionMissing);
    }

    [Fact]
    public async Task Existing_problems_can_be_the_starting_point_and_undelivered_ones_come_again()
    {
        using var rig = new Rig();
        await rig.ChannelAsync();
        var (first, second) = await TwoComputersAsync(rig);
        await UpdateAsync(rig, first, c => c.SystemDriveProtected = false);
        await rig.Alerts.SaveAsync(new AlertRule { Name = "BitLocker", Kind = AlertKind.EncryptionOff, ReportExisting = false }, []);

        // Was beim Start schon zutrifft, ist offen, aber gilt als gemeldet.
        Assert.Equal(0, await rig.Alerts.EvaluateAsync());
        Assert.Single(await rig.Alerts.ListProblemsAsync());

        rig.Webhook.Fail = "HTTP 503";
        await UpdateAsync(rig, second, c => c.SystemDriveProtected = false);
        Assert.Equal(0, await rig.NextAsync());
        rig.Webhook.Fail = null;
        Assert.Equal(1, await rig.NextAsync());
        Assert.Equal(["BitLocker: System drive not encrypted: pc-02"], rig.Titles);

        // Ein Problem, das nie gemeldet wurde, verschwindet ohne Entwarnung.
        rig.Webhook.Fail = "HTTP 503";
        await UpdateAsync(rig, second, c => c.SystemDriveProtected = null);
        await UpdateAsync(rig, first, c => c.SystemDriveProtected = true);
        var third = (await rig.Computers.ImportAsync("pc-03"))[0].Id;
        await UpdateAsync(rig, third, c => c.SystemDriveProtected = false);
        await rig.NextAsync();
        await UpdateAsync(rig, third, c => c.SystemDriveProtected = true);
        rig.Webhook.Fail = null;
        Assert.Equal(1, await rig.NextAsync());
        Assert.Equal("BitLocker: System drive not encrypted: 2 computers – resolved", rig.Titles[^1]);
        Assert.Equal(["pc-01", "pc-02"], Last(rig).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).ToArray());
    }

    [Fact]
    public async Task Changing_a_check_starts_over_without_false_resolutions()
    {
        using var rig = new Rig();
        await rig.ChannelAsync();
        var (pc, _) = await TwoComputersAsync(rig);
        await DisksAsync(rig, pc, ("C:", null, 100, 8));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Alerts.SaveAsync(
            new AlertRule { Name = "Platten", Kind = AlertKind.DiskFull, Check = new AlertCheckSettings { Percent = 0, Gigabytes = 0 } }, []));
        var rule = await rig.Alerts.SaveAsync(new AlertRule { Name = "Platten", Kind = AlertKind.DiskFull }, []);
        Assert.Equal(1, await rig.Alerts.EvaluateAsync());

        // Strengere Grenze: Das Problem fällt heraus, aber nicht als "behoben".
        await rig.Alerts.SaveAsync(new AlertRule { Id = rule.Id, Name = "Platten", Kind = AlertKind.DiskFull, Check = new AlertCheckSettings { Percent = 5 } }, []);
        Assert.Equal(0, await rig.NextAsync());
        Assert.Empty(await rig.Alerts.ListProblemsAsync());

        // Zurück: wieder ein neues Problem.
        await rig.Alerts.SaveAsync(new AlertRule { Id = rule.Id, Name = "Platten", Kind = AlertKind.DiskFull }, []);
        Assert.Equal(1, await rig.NextAsync());
        // Behoben, aber die Entwarnung kommt nicht an; nach einer Änderung kommt sie nicht mehr.
        await DisksAsync(rig, pc, ("C:", null, 100, 60));
        rig.Webhook.Fail = "HTTP 503";
        Assert.Equal(0, await rig.NextAsync());
        rig.Webhook.Fail = null;
        await rig.Alerts.SaveAsync(new AlertRule { Id = rule.Id, Name = "Platten", Kind = AlertKind.DiskFull, Check = new AlertCheckSettings { Percent = 9, Gigabytes = 20 } }, []);
        Assert.Equal(0, await rig.NextAsync());
        await DisksAsync(rig, pc, ("C:", null, 100, 8));
        await rig.Alerts.SaveAsync(new AlertRule { Id = rule.Id, Name = "Platten", Kind = AlertKind.DiskFull }, []);
        Assert.Equal(1, await rig.NextAsync());
        // Eine andere Art übernimmt keine Probleme der alten.
        await rig.Alerts.SaveAsync(new AlertRule { Id = rule.Id, Name = "Platten", Kind = AlertKind.FirewallOff }, []);
        Assert.Empty(await rig.Alerts.ListProblemsAsync());
        Assert.Equal(0, await rig.NextAsync());
        Assert.Equal(3, rig.Titles.Count);
    }

    private static JsonElement Last(Rig rig) => JsonDocument.Parse(rig.Webhook.Sent[^1].Json).RootElement;

    private static async Task<(int, int)> TwoComputersAsync(Rig rig)
    {
        var added = await rig.Computers.ImportAsync("pc-01 pc-02");
        return (added[0].Id, added[1].Id);
    }

    private static async Task UpdateAsync(Rig rig, int id, Action<Computer> change)
    {
        await using var db = rig.Db.CreateDbContext();
        var computer = await db.Computers.Include(c => c.PhysicalDisks).SingleAsync(c => c.Id == id);
        change(computer);
        await db.SaveChangesAsync();
    }

    /// <summary>Ersetzt die Laufwerke eines Rechners wie ein Scan; Größen in GB.</summary>
    private static async Task DisksAsync(Rig rig, int id, params (string Drive, string? Label, long Size, long Free)[] disks)
    {
        await using var db = rig.Db.CreateDbContext();
        var computer = await db.Computers.Include(c => c.Disks).SingleAsync(c => c.Id == id);
        computer.LastScanUtc = rig.Time.GetUtcNow().UtcDateTime.AddHours(-1);
        computer.Disks.Clear();
        computer.Disks.AddRange(disks.Select(d => new ComputerDisk { Drive = d.Drive, Label = d.Label, SizeBytes = d.Size * Gb, FreeBytes = d.Free * Gb }));
        await db.SaveChangesAsync();
    }
}
