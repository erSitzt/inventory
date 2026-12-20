using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Smb;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>
/// Warum ein Scan nicht geklappt hat: aus dem, was der Transport meldet, und einer Prüfung danach, wer unter der Adresse
/// antwortet. Offline, ein veralteter DNS-Eintrag oder das VPN sind dabei kein Fehler.
/// </summary>
public class ScanFailureTests
{
    private const string Vpn = "198.51.100.0/24";

    private static readonly Computer Pc = new() { Name = "pc-01", IpAddress = "192.0.2.10" };

    private static ComputerProbeResult Answer(string address, string? name, bool online = true, bool notInDns = false) =>
        new(new ProbeResult(online, address, MachineName: name), notInDns, ViaKnownIp: notInDns);

    public static TheoryData<DeliveryFailure?, ComputerProbeResult?, ScanFailure, string?, string?> Cases => new()
    {
        // Zugestellt und auf dem Rechner gescheitert: ein echter Fehler, eine Prüfung braucht es nicht.
        { null, null, ScanFailure.Failed, null, null },
        { DeliveryFailure.AgentNotConnected, null, ScanFailure.AgentOffline, null, null },
        { DeliveryFailure.AgentBusy, null, ScanFailure.AgentBusy, null, null },
        { DeliveryFailure.AgentlessDisabled, null, ScanFailure.AgentOnly, null, null },
        // „Der Zielkontoname ist ungültig“: unter der Adresse aus dem DNS sitzt ein anderer Rechner.
        { DeliveryFailure.WrongTarget, Answer("192.0.2.11", "PC-02"), ScanFailure.AddressTaken, "192.0.2.11", "PC-02" },
        { DeliveryFailure.WrongTarget, Answer("192.0.2.11", null), ScanFailure.AddressTaken, "192.0.2.11", null },
        // Auch ohne passenden Fehlercode zählt, dass dort ein anderer antwortet.
        { DeliveryFailure.Unreachable, Answer("192.0.2.11", "PC-02"), ScanFailure.AddressTaken, "192.0.2.11", "PC-02" },
        { DeliveryFailure.Unreachable, Answer("192.0.2.10", null, online: false), ScanFailure.Offline, "192.0.2.10", null },
        { DeliveryFailure.Other, Answer("192.0.2.10", null, online: false), ScanFailure.Offline, "192.0.2.10", null },
        // Der Rechner selbst antwortet, lässt den Job aber nicht herein.
        { DeliveryFailure.Unreachable, Answer("192.0.2.10", "PC-01"), ScanFailure.Blocked, "192.0.2.10", null },
        { DeliveryFailure.Blocked, Answer("192.0.2.10", "PC-01"), ScanFailure.Blocked, "192.0.2.10", null },
        { DeliveryFailure.AccessDenied, Answer("192.0.2.10", "PC-01"), ScanFailure.AccessDenied, "192.0.2.10", null },
        { DeliveryFailure.Other, Answer("192.0.2.10", "PC-01"), ScanFailure.Failed, "192.0.2.10", null },
        // Der DNS kennt den Namen nicht; unter der zuletzt bekannten Adresse antwortet keiner oder ein anderer.
        { DeliveryFailure.NameNotInDns, Answer("192.0.2.10", "PC-02", online: false, notInDns: true), ScanFailure.NotInDns, "192.0.2.10", "PC-02" },
        { DeliveryFailure.NameNotInDns, Answer("192.0.2.10", null, online: false, notInDns: true), ScanFailure.NotInDns, "192.0.2.10", null },
        // Im VPN: nicht erreichbar oder die Adresse hat schon ein anderer.
        { DeliveryFailure.Unreachable, Answer("198.51.100.11", null, online: false), ScanFailure.VpnUnreachable, "198.51.100.11", null },
        { DeliveryFailure.Unreachable, Answer("198.51.100.11", "PC-01"), ScanFailure.VpnUnreachable, "198.51.100.11", null },
        { DeliveryFailure.WrongTarget, Answer("198.51.100.11", "PC-02"), ScanFailure.VpnAddressTaken, "198.51.100.11", "PC-02" },
        { DeliveryFailure.AccessDenied, Answer("198.51.100.11", "PC-01"), ScanFailure.AccessDenied, "198.51.100.11", null },
        // Ohne Prüfung zählt nur der Transport.
        { DeliveryFailure.Unreachable, null, ScanFailure.Offline, null, null },
        { DeliveryFailure.WrongTarget, null, ScanFailure.AddressTaken, null, null },
        { DeliveryFailure.AccessDenied, null, ScanFailure.AccessDenied, null, null },
        { DeliveryFailure.Other, null, ScanFailure.Failed, null, null },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_failed_scan_gets_its_cause(DeliveryFailure? delivery, ComputerProbeResult? probe, ScanFailure kind, string? address, string? name)
    {
        var failure = ScanFailures.Classify(Pc, delivery, probe, VpnRanges.Parse(Vpn));

        Assert.Equal(new ScanFailureInfo(kind, address, name), failure);
    }

    [Fact]
    public void Only_real_errors_count_as_problem_and_the_query_agrees_with_the_property()
    {
        var problem = ScanFailures.HasProblem.Compile();
        foreach (var kind in Enum.GetValues<ScanFailure>().Cast<ScanFailure?>().Append(null))
        {
            var computer = new Computer { Name = "pc-01", LastScanError = "x", LastScanFailure = kind };
            Assert.Equal(computer.ScanProblem, problem(computer));
            Assert.NotEqual(computer.ScanProblem, computer.ScanNotPossible);
            Assert.NotNull(ScanFailures.Label(computer, PassthroughLocalizer.Instance));
            Assert.NotNull(ScanFailures.Explanation(computer, PassthroughLocalizer.Instance));
        }
        Assert.Equal([ScanFailure.Failed, ScanFailure.AccessDenied, ScanFailure.Blocked],
            Enum.GetValues<ScanFailure>().Where(k => !ScanFailures.IsExpected(k)));
        // Ohne Fehler gibt es nichts zu erklären.
        var scanned = new Computer { Name = "pc-01", LastScanFailure = ScanFailure.Offline };
        Assert.False(scanned.ScanProblem || scanned.ScanNotPossible || problem(scanned));
        Assert.Null(ScanFailures.Label(scanned, PassthroughLocalizer.Instance));
    }

    [Fact]
    public void The_label_names_the_computer_that_has_the_address_now()
    {
        var computer = new Computer
        {
            Name = "pc-01", LastScanError = "x", LastScanFailure = ScanFailure.AddressTaken, LastScanFailureAddress = "192.0.2.11",
            LastScanFailureName = "pc-02.corp.example",
        };

        Assert.Equal("address now with pc-02", ScanFailures.Label(computer, PassthroughLocalizer.Instance));
        Assert.Contains("192.0.2.11", ScanFailures.Explanation(computer, PassthroughLocalizer.Instance));
    }

    [Theory]
    [InlineData("198.51.100.0/24", "198.51.100.200", true)]
    [InlineData("198.51.100.7/24", "198.51.100.200", true)]
    [InlineData("198.51.100.0/24, 203.0.113.5", "203.0.113.5", true)]
    [InlineData("198.51.100.0/24;\n203.0.113.0/25", "203.0.113.200", false)]
    [InlineData("2001:db8::/32", "2001:db8::1", true)]
    [InlineData("198.51.100.0/24", "::ffff:198.51.100.9", true)]
    [InlineData("", "198.51.100.9", false)]
    [InlineData("198.51.100.0/24", null, false)]
    [InlineData("198.51.100.0/24", "pc-01", false)]
    public void Vpn_ranges_match_addresses(string text, string? address, bool expected)
    {
        Assert.True(VpnRanges.TryParse(text, out var ranges, out _));
        Assert.Equal(expected, ranges.Contains(address));
    }

    [Theory]
    [InlineData("vpn")]
    [InlineData("198.51.100.0/33")]
    [InlineData("198.51.100.0/24, 300.1.1.1")]
    public void Invalid_vpn_ranges_are_named(string text)
    {
        Assert.False(VpnRanges.TryParse(text, out _, out var invalid));
        Assert.NotNull(invalid);
        // Was gespeichert ist, ordnet trotzdem ein, so weit es lesbar ist.
        Assert.Equal(text.StartsWith("198.51.100.0/24,", StringComparison.Ordinal), VpnRanges.Parse(text).Contains("198.51.100.1"));
    }

    [Fact]
    public void Vpn_ranges_are_stored_normalized()
    {
        Assert.True(VpnRanges.TryParse(" 198.51.100.9/24 ;203.0.113.5\n198.51.100.0/24", out var ranges, out _));
        Assert.Equal("198.51.100.0/24, 203.0.113.5/32", ranges.ToString());
        Assert.Equal(ranges.ToString(), VpnRanges.Parse(ranges.ToString()).ToString());
    }

    [Theory]
    [InlineData(1396, DeliveryFailure.WrongTarget)]
    [InlineData(53, DeliveryFailure.Unreachable)]
    [InlineData(64, DeliveryFailure.Unreachable)]
    [InlineData(5, DeliveryFailure.AccessDenied)]
    [InlineData(1326, DeliveryFailure.AccessDenied)]
    [InlineData(1722, DeliveryFailure.Blocked)]
    [InlineData(2, DeliveryFailure.Other)]
    public void Win32_errors_map_to_a_delivery_failure(int error, DeliveryFailure expected) =>
        Assert.Equal(expected, NativeMethods.Failure(error));

    [Theory]
    [InlineData(5, null, DeliveryFailure.AccessDenied)]
    [InlineData(unchecked((int)0x80070005), null, DeliveryFailure.AccessDenied)]
    [InlineData(unchecked((int)0x80338012), null, DeliveryFailure.Unreachable)]
    [InlineData(unchecked((int)0x80338126), null, DeliveryFailure.Unreachable)]
    [InlineData(unchecked((int)0x800706BA), null, DeliveryFailure.Blocked)]
    [InlineData(unchecked((int)0x8033809D), "Fehlercode 0x80090322 bei der Kerberos-Authentifizierung", DeliveryFailure.WrongTarget)]
    [InlineData(unchecked((int)0x8033809D), "error with errorcode 0x8009030C occurred while using Kerberos authentication", DeliveryFailure.AccessDenied)]
    [InlineData(unchecked((int)0x8033809D), "something else", DeliveryFailure.Other)]
    [InlineData(null, "The runner exited without a result", DeliveryFailure.Other)]
    public void WinRm_connection_errors_map_to_a_delivery_failure(int? code, string? error, DeliveryFailure expected)
    {
        Assert.Equal(expected, Inventory.Remoting.WinRm.WinRmTransport.Failure(code, error));
        Assert.Equal((Inventory.Remoting.WinRm.WinRmTransport.MessageKind.Failure, "5"), Inventory.Remoting.WinRm.WinRmTransport.Parse("F:5"));
    }

    [Fact]
    public async Task A_slow_failure_does_not_overwrite_a_later_success()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var store = new InventoryStore(db);
        var computer = (await computers.ImportAsync("pc-01"))[0];
        var started = DateTime.UtcNow;

        // Ein zweiter Scan, später gestartet, war schon erfolgreich, bevor der erste mit seinem Fehler fertig wurde.
        await store.SaveAsync(computer.Id, new InventoryData { ComputerName = "PC-01" });
        await store.SaveErrorAsync(computer.Id, "late", new ScanFailureInfo(ScanFailure.Offline), started.AddMinutes(-1));
        Assert.Null((await computers.GetAsync(computer.Id))!.LastScanError);

        // Ein danach gestarteter Scan hält seinen Fehler fest.
        await store.SaveErrorAsync(computer.Id, "now", new ScanFailureInfo(ScanFailure.Offline), DateTime.UtcNow.AddSeconds(1));
        Assert.Equal("now", (await computers.GetAsync(computer.Id))!.LastScanError);
    }

    [Fact]
    public async Task A_scan_that_meets_another_computer_at_the_dns_address_says_so_and_a_later_success_clears_it()
    {
        using var db = new TestDb();
        var probe = new FixedProbe(_ => new ProbeResult(true, "198.51.100.11", MachineName: "PC-02"));
        var computers = new ComputerService(db, probe);
        var settings = new SettingsService(db);
        var transport = new Failing(new RemoteException("Kerberos", failure: DeliveryFailure.WrongTarget));
        var jobs = new RemoteJobService([transport], computers, new CredentialService(db, new ReversingProtector()), settings);
        var scans = new ScanService(jobs, new InventoryStore(db), probe: probe, computers: computers, settings: settings);
        var computer = (await computers.ImportAsync("pc-01"))[0];

        var outcome = await scans.ScanAsync(computer.Id);

        Assert.Equal(new ScanFailureInfo(ScanFailure.AddressTaken, "198.51.100.11", "PC-02"), outcome.Failure);
        var stored = (await computers.GetAsync(computer.Id))!;
        Assert.Equal(("Kerberos", ScanFailure.AddressTaken, "198.51.100.11", "PC-02"),
            (stored.LastScanError, stored.LastScanFailure, stored.LastScanFailureAddress, stored.LastScanFailureName));
        Assert.True(stored.ScanNotPossible);
        Assert.NotNull(stored.LastScanAttemptUtc);
        Assert.Null(stored.LastScanUtc);

        // Mit dem VPN-Bereich eingestellt ist es die VPN-Adresse, die ein anderer bekommen hat.
        await settings.SetVpnRangesAsync(VpnRanges.Parse(Vpn));
        Assert.Equal(ScanFailure.VpnAddressTaken, (await scans.ScanAsync(computer.Id)).Failure!.Kind);

        // Klappt der nächste Scan, ist die Ursache weg.
        transport.Error = null;
        Assert.True((await scans.ScanAsync(computer.Id)).Success);
        stored = (await computers.GetAsync(computer.Id))!;
        Assert.Equal((null, null, null, null), (stored.LastScanError, stored.LastScanFailure, stored.LastScanFailureAddress, stored.LastScanFailureName));
        Assert.Equal(stored.LastScanUtc, stored.LastScanAttemptUtc);
    }

    [Fact]
    public async Task A_cancelled_scan_leaves_the_computer_as_it_was()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var jobs = new RemoteJobService([new Failing(new OperationCanceledException())], computers, new CredentialService(db, new ReversingProtector()), new SettingsService(db));
        var scans = new ScanService(jobs, new InventoryStore(db), computers: computers);
        var computer = (await computers.ImportAsync("pc-01"))[0];
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        var outcome = await scans.ScanAsync(computer.Id, cancel.Token);

        Assert.False(outcome.Success);
        var stored = (await computers.GetAsync(computer.Id))!;
        Assert.Equal((null, null), (stored.LastScanError, stored.LastScanAttemptUtc));
    }

    [Fact]
    public async Task Dashboard_counts_only_real_scan_errors()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        await computers.ImportAsync("pc-01\npc-02\npc-03\npc-04");
        await using (var context = db.CreateDbContext())
        {
            await context.Computers.Where(c => c.Name == "pc-01").ExecuteUpdateAsync(s => s.SetProperty(c => c.LastScanError, "x").SetProperty(c => c.LastScanFailure, ScanFailure.Offline));
            await context.Computers.Where(c => c.Name == "pc-02").ExecuteUpdateAsync(s => s.SetProperty(c => c.LastScanError, "x").SetProperty(c => c.LastScanFailure, ScanFailure.AccessDenied));
            // Aus einer älteren Version, noch ohne Ursache: zählt, bis ein Scan sie einordnet.
            await context.Computers.Where(c => c.Name == "pc-03").ExecuteUpdateAsync(s => s.SetProperty(c => c.LastScanError, "x"));
            Assert.Equal(["pc-02", "pc-03"], await context.Computers.Where(ScanFailures.HasProblem).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync());
        }

        Assert.Equal(2, (await new ReportService(db).DashboardAsync(includeAudit: false)).ScanErrors);
    }

    [Fact]
    public async Task Every_scan_goes_into_the_history_with_its_result_and_duration()
    {
        using var db = new TestDb();
        var probe = new FixedProbe(_ => new ProbeResult(true, "192.0.2.11", MachineName: "PC-02"));
        var computers = new ComputerService(db, probe);
        var settings = new SettingsService(db);
        var transport = new Failing(new RemoteException("Kerberos", failure: DeliveryFailure.WrongTarget));
        var jobs = new RemoteJobService([transport], computers, new CredentialService(db, new ReversingProtector()), settings);
        var store = new InventoryStore(db);
        var scans = new ScanService(jobs, store, probe: probe, computers: computers, settings: settings);
        var computer = (await computers.ImportAsync("pc-01"))[0];

        await scans.ScanAsync(computer.Id);
        transport.Error = null;
        await scans.ScanAsync(computer.Id);
        var scanned = (await computers.GetAsync(computer.Id))!.LastScanUtc;
        // Unter dem Namen antwortet ein anderer Rechner (umbenannt, veralteter DNS-Eintrag): sein Inventar gehört nicht hierher,
        // und der Scan zählt nicht als erfolgreich.
        transport.ReportedName = "PC-99";
        var outcome = await scans.ScanAsync(computer.Id);
        Assert.Equal((false, ScanFailure.AddressTaken, "PC-99"), (outcome.Success, outcome.Failure!.Kind, outcome.Failure.AnsweringName));
        var kept = (await computers.GetAsync(computer.Id))!;
        // Festgehalten wird nur, wer geantwortet hat: das zeigt die Liste als Namensauffälligkeit.
        Assert.Equal((scanned, "PC-99", "PC-99", false), (kept.LastScanUtc, kept.ReportedName, kept.LastScanFailureName, kept.IsOnline));
        Assert.True(kept.NameMismatch);
        // Ohne Namensprüfung bleibt es beim Alten: gespeichert, mit dem Hinweis, wer geantwortet hat.
        await settings.SetVerifyTargetNameAsync(false);
        await scans.ScanAsync(computer.Id);
        // Abgebrochen: sagt nichts über den Rechner, also auch kein Eintrag.
        using (var cancel = new CancellationTokenSource())
        {
            await cancel.CancelAsync();
            await scans.ScanAsync(computer.Id, cancel.Token);
        }

        var history = await store.ScanHistoryAsync(computer.Id);
        Assert.Equal([(true, "PC-99"), (false, "PC-99"), (true, null), (false, "PC-02")], history.Select(a => (a.Success, a.AnsweringName)));
        var failed = history[3];
        Assert.Equal((ScanFailure.AddressTaken, "192.0.2.11", "Kerberos"), (failed.Failure!.Value, failed.Address, failed.Error));
        Assert.Equal("Under the name pc-01 the computer PC-99 answered; its inventory was not stored.", history[1].Error);
        Assert.All(history, a => Assert.NotNull(a.Duration));
        Assert.Equal((await computers.GetAsync(computer.Id))!.LastScanUtc, history[0].FinishedUtc);
    }

    [Fact]
    public async Task What_the_agent_delivers_is_stored_even_under_another_name()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var settings = new SettingsService(db);
        var transport = new Failing(null!) { ReportedName = "PC-NEU", Kind = TransportKind.Agent };
        var jobs = new RemoteJobService([transport], computers, new CredentialService(db, new ReversingProtector()), settings);
        var scans = new ScanService(jobs, new InventoryStore(db), computers: computers, settings: settings);
        var computer = (await computers.ImportAsync("pc-01"))[0];
        using (var ctx = db.CreateDbContext())
        {
            ctx.Computers.Single().Transport = TransportKind.Agent;
            await ctx.SaveChangesAsync();
        }

        // Der Agent holt seine Jobs selbst ab: meldet er einen anderen Namen, wurde dieser Rechner umbenannt.
        var outcome = await scans.ScanAsync(computer.Id);
        Assert.Equal((true, "PC-NEU"), (outcome.Success, outcome.MismatchedName));
    }

    [Fact]
    public async Task The_history_keeps_the_last_scans_and_also_a_failure_that_came_too_late()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var store = new InventoryStore(db);
        var computer = (await computers.ImportAsync("pc-01"))[0];

        for (var i = 0; i < ScanAttempt.Limit + 5; i++)
            await store.SaveErrorAsync(computer.Id, $"error {i}", new ScanFailureInfo(ScanFailure.Offline));
        var history = await store.ScanHistoryAsync(computer.Id);
        Assert.Equal(ScanAttempt.Limit, history.Count);
        Assert.Equal(($"error {ScanAttempt.Limit + 4}", "error 5"), (history[0].Error, history[^1].Error));

        // Ein Erfolg, dann ein langsamer Fehlschlag, der vorher begann: der Rechner bleibt erfolgreich, der Verlauf zeigt beides.
        var started = DateTime.UtcNow.AddMinutes(-1);
        await store.SaveAsync(computer.Id, new InventoryData { ComputerName = "PC-01" });
        await store.SaveErrorAsync(computer.Id, "late", new ScanFailureInfo(ScanFailure.Offline), started);
        Assert.Null((await computers.GetAsync(computer.Id))!.LastScanError);
        Assert.Equal([(false, "late"), (true, null)], (await store.ScanHistoryAsync(computer.Id, 2)).Select(a => (a.Success, a.Error)));

        // Eine lange Meldung wird gekürzt, der Rechner selbst behält sie ganz.
        await store.SaveErrorAsync(computer.Id, new string('x', ScanAttempt.ErrorLength + 10));
        Assert.Equal(ScanAttempt.ErrorLength, (await store.ScanHistoryAsync(computer.Id, 1))[0].Error!.Length);
    }

    [Fact]
    public async Task A_result_delivered_twice_is_one_entry_and_parallel_failures_are_all_recorded()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var store = new InventoryStore(db);
        var computer = (await computers.ImportAsync("pc-01"))[0];
        var data = new InventoryData { ComputerName = "PC-01" };

        // Ein Agent liefert das Ergebnis eines Deployments erneut: im Verlauf bleibt es ein Eintrag.
        await store.SaveAsync(computer.Id, data, jobId: "job-1");
        await store.SaveAsync(computer.Id, data, jobId: "job-1");
        await store.SaveAsync(computer.Id, data, jobId: "job-1#1");
        Assert.Equal(["job-1#1", "job-1"], (await store.ScanHistoryAsync(computer.Id)).Select(a => a.JobId));

        // Viele Scans scheitern gleichzeitig (Alle scannen): jeder steht im Verlauf.
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => store.SaveErrorAsync(computer.Id, $"error {i}", new ScanFailureInfo(ScanFailure.Offline))));
        Assert.Equal(22, (await store.ScanHistoryAsync(computer.Id)).Count);
    }

    [Fact]
    public void A_scan_in_the_history_reads_like_the_list()
    {
        var display = new Inventory.Server.Components.Display(PassthroughLocalizer.Instance, new Inventory.Server.Services.BrowserTime());
        Assert.Equal("successful", display.ScanAttemptLabel(new ScanAttempt { Success = true }));
        Assert.Equal("scanned, but PC-99 answered", display.ScanAttemptLabel(new ScanAttempt { Success = true, AnsweringName = "PC-99.corp.example" }));
        Assert.Equal("address now with PC-02", display.ScanAttemptLabel(new ScanAttempt { Failure = ScanFailure.AddressTaken, AnsweringName = "PC-02" }));
        Assert.Equal("failed", display.ScanAttemptLabel(new ScanAttempt()));
        Assert.Null(display.ScanAttemptExplanation(new ScanAttempt { Success = true }));
        Assert.Contains("192.0.2.11", display.ScanAttemptExplanation(new ScanAttempt { Failure = ScanFailure.Offline, Address = "192.0.2.11" }));
        Assert.Equal(["–", "1 s", "42 s", "3:05 min", "1:02:03 h"],
            new TimeSpan?[] { null, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(42), new TimeSpan(0, 3, 5), new TimeSpan(1, 2, 3) }
                .Select(Inventory.Server.Components.Display.Duration));
    }

    private sealed class Failing(Exception error) : IRemoteTransport
    {
        public Exception? Error { get; set; } = error;
        public string ReportedName { get; set; } = "PC-01";
        public TransportKind Kind { get; init; } = TransportKind.SmbService;

        public Task<JobResult> RunAsync(RemoteTarget target, JobManifest job, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress, CancellationToken ct)
        {
            if (Error is not null)
                throw Error;
            return Task.FromResult(new JobResult
            {
                JobId = job.JobId, Success = true,
                Inventory = new InventoryData { ComputerName = ReportedName, OsName = "Windows 11 Enterprise" },
            });
        }
    }
}
