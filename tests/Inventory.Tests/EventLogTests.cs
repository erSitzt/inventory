using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Ereignisprotokolle auf Anforderung: Abfrage, Prüfung, Weg über den Transport, Gruppierung und Simulation.</summary>
public sealed class EventLogTests
{
    private static readonly DateTime Noon = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Without_conditions_the_reader_gets_everything()
    {
        Assert.Equal("*", EventQueries.XPath(new EventQuery()));
        // Alle fünf Ebenen sind dasselbe wie keine.
        Assert.Equal("*", EventQueries.XPath(new EventQuery { Levels = [.. Enum.GetValues<EventLevel>()] }));
    }

    [Fact]
    public void The_xpath_combines_levels_period_sources_and_ids()
    {
        var query = new EventQuery
        {
            Levels = [EventLevel.Warning, EventLevel.Error, EventLevel.Information],
            FromUtc = new DateTime(2026, 12, 1, 9, 54, 33, DateTimeKind.Utc),
            ToUtc = new DateTime(2026, 12, 1, 10, 8, 1, 500, DateTimeKind.Utc),
            Sources = ["MsiInstaller", "Service Control Manager"],
            EventIds = [11707, 1015, 1015],
        };

        Assert.Equal("*[System[(Level=2 or Level=3 or Level=0 or Level=4)"
            + " and TimeCreated[@SystemTime>='2026-12-01T09:54:33.000Z' and @SystemTime<='2026-12-01T10:08:01.500Z']"
            + " and Provider[@Name='MsiInstaller' or @Name='Service Control Manager']"
            + " and (EventID=1015 or EventID=11707)]]", EventQueries.XPath(query));
    }

    [Fact]
    public void Local_times_become_utc_in_the_query()
    {
        var local = new DateTime(2026, 12, 1, 11, 0, 0, DateTimeKind.Local);
        var xpath = EventQueries.XPath(new EventQuery { FromUtc = local });
        Assert.Contains($"@SystemTime>='{local.ToUniversalTime():yyyy-MM-dd'T'HH:mm:ss}.000Z'", xpath);
    }

    [Fact]
    public void A_quote_in_a_source_cannot_break_out_of_the_query()
    {
        Assert.False(EventQueries.IsValidSource("x' or @Name='y"));
        Assert.False(EventQueries.IsValidSource("say \"hi\""));
        Assert.True(EventQueries.IsValidSource("MSSQL$SQLEXPRESS"));
        Assert.Throws<ArgumentException>(() => EventQueries.XPath(new EventQuery { Sources = ["x' or '1'='1"] }));
    }

    [Theory]
    [InlineData("System", true)]
    [InlineData("Microsoft-Windows-PowerShell/Operational", true)]
    [InlineData("Windows PowerShell", true)]
    [InlineData("Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", true)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("System']", false)]
    [InlineData("/Operational", false)]
    [InlineData("C:\\Windows\\System32\\winevt\\Logs\\System.evtx", false)]
    public void Log_names_are_checked(string name, bool valid) => Assert.Equal(valid, EventQueries.IsValidLogName(name));

    [Fact]
    public void Level_zero_counts_as_information_like_in_the_event_viewer()
    {
        Assert.Equal(EventLevel.Information, EventQueries.LevelOf(0));
        Assert.Equal(EventLevel.Information, EventQueries.LevelOf(null));
        Assert.Equal(EventLevel.Critical, EventQueries.LevelOf(1));
        Assert.Equal(EventLevel.Verbose, EventQueries.LevelOf(5));
    }

    [Fact]
    public void Messages_are_clipped_and_text_matches_message_or_source()
    {
        var clipped = EventQueries.Clip(new string('x', EventQueries.MaxMessageLength + 10) + "\r\n");
        Assert.Equal(EventQueries.MaxMessageLength + 2, clipped!.Length);
        Assert.Equal("a\nb", EventQueries.Clip("a\r\nb\r\n"));

        var entry = new EventEntry { Source = "MsiInstaller", Message = "Fehler: 0x80070005" };
        Assert.True(EventQueries.TextMatches(entry, "0X80070005"));
        Assert.True(EventQueries.TextMatches(entry, "msiinstaller"));
        Assert.True(EventQueries.TextMatches(entry, null));
        Assert.False(EventQueries.TextMatches(entry, "1603"));
    }

    [Fact]
    public void The_defaults_are_problem_levels_of_system_and_application_for_one_day()
    {
        var query = EventLogService.Build(null, null, null, null, null, ["MsiInstaller, Service Control Manager"], null, "  ", null, Noon);

        Assert.Equal(["System", "Application"], EventQueries.LogsOf(query));
        Assert.Equal(EventLogService.ProblemLevels, query.Levels);
        Assert.Equal(Noon.AddHours(-24), query.FromUtc);
        Assert.Null(query.ToUtc);
        Assert.Equal(["MsiInstaller", "Service Control Manager"], query.Sources);
        Assert.Null(query.Text);
        Assert.Equal(Noon.AddHours(-2), EventLogService.Build(null, null, null, null, 2, null, null, null, null, Noon).FromUtc);
        // Ein angegebener Zeitraum hat Vorrang vor den Stunden.
        Assert.Equal(Noon.AddHours(-1), EventLogService.Build(null, null, Noon.AddHours(-1), null, 2, null, null, null, null, Noon).FromUtc);
    }

    [Theory]
    [InlineData("System'", null, null, "not a valid event log name")]
    [InlineData(null, "x'y", null, "quotation marks")]
    [InlineData(null, null, 70000, "0 to 65535")]
    public void Invalid_queries_are_rejected(string? log, string? source, int? id, string expected)
    {
        var service = new EventLogService(null!);
        var query = new EventQuery
        {
            Logs = log is null ? [] : [log],
            Sources = source is null ? [] : [source],
            EventIds = id is null ? [] : [id.Value],
        };
        Assert.Contains(expected, service.Validate(query));
    }

    [Fact]
    public void A_period_that_ends_before_it_starts_is_rejected()
    {
        var service = new EventLogService(null!);
        Assert.Contains("after its end", service.Validate(new EventQuery { FromUtc = Noon, ToUtc = Noon.AddMinutes(-1) }));
        Assert.Null(service.Validate(new EventQuery { FromUtc = Noon, ToUtc = Noon }));
        Assert.Contains("At most", service.Validate(new EventQuery { Logs = [.. Enumerable.Range(0, 11).Select(i => $"Log{i}")] }));
    }

    [Fact]
    public void Only_the_security_log_needs_an_administrator()
    {
        Assert.True(EventLogService.ReadsSecurityLog(new EventQuery { Logs = ["System", "security"] }));
        Assert.False(EventLogService.ReadsSecurityLog(new EventQuery()));
    }

    [Fact]
    public async Task A_query_is_one_event_log_step_through_the_computers_transport()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var transport = new EventTransport();
        var jobs = new RemoteJobService([transport], computers, new CredentialService(db, new ReversingProtector()), new SettingsService(db));
        var service = new EventLogService(jobs);
        var pc = (await computers.ImportAsync("pc-ev-01"))[0];
        var query = new EventQuery { Logs = ["Application"], Levels = [EventLevel.Error], FromUtc = Noon.AddHours(-1), MaxEvents = 99999 };

        var outcome = await service.QueryAsync(pc.Id, query);

        var step = Assert.Single(transport.Last!.Steps);
        Assert.Equal(StepType.EventLog, step.Type);
        Assert.Equal(EventLogService.StepTimeoutSeconds, step.TimeoutSeconds);
        Assert.Equal(["Application"], step.EventQuery!.Logs);
        // Mehr als die Obergrenze verlangt niemand vom Runner.
        Assert.Equal(EventQueries.MaxEvents, step.EventQuery.MaxEvents);
        Assert.True(outcome.Success);
        Assert.Equal("MsiInstaller", Assert.Single(outcome.Data!.Entries).Source);
        Assert.Equal(Noon.AddHours(-1), outcome.FromUtc);

        // Liefert der Rechner keine Ereignisse (alter Runner), sagt die Meldung, was zu tun ist.
        transport.Answer = null;
        var old = await service.QueryAsync(pc.Id, query);
        Assert.False(old.Success);
        Assert.Contains("update the agent", old.Error);

        await Assert.ThrowsAsync<ArgumentException>(() => service.QueryAsync(pc.Id, new EventQuery { Logs = ["bad'name"] }));
    }

    [Fact]
    public async Task Macs_have_no_event_logs_to_read()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var transport = new EventTransport();
        var service = new EventLogService(new RemoteJobService([transport], computers, new CredentialService(db, new ReversingProtector()), new SettingsService(db)));
        var mac = (await computers.ImportAsync("mac-ev-01"))[0];
        await using (var context = db.CreateDbContext())
            await context.Computers.Where(c => c.Id == mac.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Platform, OsPlatform.MacOS));

        var outcome = await service.QueryAsync(mac.Id, new EventQuery());

        Assert.False(outcome.Success);
        Assert.Contains("macOS", outcome.Error);
        Assert.Null(transport.Last);
    }

    [Fact]
    public async Task Several_computers_are_queried_each_with_its_own_query()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var transport = new EventTransport();
        var service = new EventLogService(new RemoteJobService([transport], computers, new CredentialService(db, new ReversingProtector()), new SettingsService(db)));
        var pcs = await computers.ImportAsync("pc-ev-11 pc-ev-12");

        var outcomes = await service.QueryAsync([(pcs[0].Id, new EventQuery { FromUtc = Noon }), (pcs[1].Id, new EventQuery { FromUtc = Noon.AddHours(1) })]);

        Assert.Equal([pcs[0].Id, pcs[1].Id], outcomes.Select(o => o.ComputerId));
        Assert.Equal([Noon, Noon.AddHours(1)], outcomes.Select(o => o.FromUtc!.Value));
        await Assert.ThrowsAsync<ArgumentException>(() => service.QueryAsync([.. Enumerable.Range(0, 21).Select(i => (i, new EventQuery()))]));
    }

    [Fact]
    public void Equal_events_are_grouped_across_computers_the_most_widespread_first()
    {
        EventEntry E(EventLevel level, string source, int id, int minute, string message) =>
            new() { Level = level, Source = source, EventId = id, TimeUtc = Noon.AddMinutes(minute), Message = message };
        var groups = EventLogService.Group(
        [
            ("PC-2", E(EventLevel.Warning, "Microsoft-Windows-DistributedCOM", 10016, 1, "dcom")),
            ("PC-1", E(EventLevel.Error, "MsiInstaller", 1015, 5, "0x80070005")),
            ("PC-2", E(EventLevel.Error, "msiinstaller", 1015, 3, "0x80070005")),
            ("PC-1", E(EventLevel.Error, "MsiInstaller", 1015, 6, "0x80070005")),
            ("PC-1", E(EventLevel.Error, "Application Error", 1000, 2, "teams")),
            ("PC-1", E(EventLevel.Warning, "MsiInstaller", 1004, 4, "a")),
            ("PC-1", E(EventLevel.Warning, "MsiInstaller", 1004, 7, "b")),
        ]);

        Assert.Equal(["msiinstaller 1015", "Application Error 1000", "MsiInstaller 1004", "Microsoft-Windows-DistributedCOM 10016"],
            groups.Select(g => $"{g.Source} {g.EventId}"));
        var msi = groups[0];
        Assert.Equal((3, 1), (msi.Count, msi.Variants));
        Assert.Equal(["PC-1", "PC-2"], msi.Computers);
        Assert.Equal((Noon.AddMinutes(3), Noon.AddMinutes(6)), (msi.FirstUtc, msi.LastUtc));
        Assert.Equal("msiinstaller", msi.Source);
        Assert.Equal(2, groups[2].Variants);
    }

    [Fact]
    public void The_simulation_filters_like_the_runner()
    {
        var all = SimulatedEvents.Create(new EventQuery { FromUtc = Noon.AddHours(-24), MaxEvents = 2000 }, "pc-1", Noon);
        Assert.NotEmpty(all.Entries);
        Assert.All(all.Entries, e => Assert.InRange(e.TimeUtc, Noon.AddHours(-24), Noon));
        Assert.Equal(all.Entries.OrderByDescending(e => e.TimeUtc).Select(e => e.TimeUtc), all.Entries.Select(e => e.TimeUtc));
        Assert.Equal(["System", "Application"], all.Entries.Select(e => e.Log).Distinct().Order().Reverse());

        var errors = SimulatedEvents.Create(new EventQuery { Levels = [EventLevel.Error], Sources = ["MsiInstaller"], FromUtc = Noon.AddHours(-24) }, "pc-1", Noon);
        Assert.All(errors.Entries, e => Assert.Equal((EventLevel.Error, "MsiInstaller"), (e.Level, e.Source)));

        var unknown = SimulatedEvents.Create(new EventQuery { Logs = ["Gibt-es-nicht"], FromUtc = Noon.AddHours(-1) }, "pc-1", Noon);
        Assert.Empty(unknown.Entries);
        Assert.Contains("Gibt-es-nicht", Assert.Single(unknown.Warnings));

        var few = SimulatedEvents.Create(new EventQuery { FromUtc = Noon.AddHours(-24), MaxEvents = 3 }, "pc-1", Noon);
        Assert.Equal(3, few.Entries.Count);
        Assert.True(few.Truncated);
    }

    [Fact]
    public async Task Event_logs_are_not_a_package_step()
    {
        using var db = new TestDb();
        var repo = Directory.CreateTempSubdirectory("inventory-events-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repo));
            var package = await packages.SaveAsync(null, "Events", null, null);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                packages.SaveStepAsync(package.Id, null, new JobStep { Name = "Events", Type = StepType.EventLog }, null));
            Assert.Contains("computer page", error.Message);
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact]
    public void The_timeline_of_a_target_follows_the_clock_of_its_runner()
    {
        // Der Server startet um 12:00, der Runner (Uhr des Rechners 20 s voraus) beginnt den ersten Schritt um 12:00:30.
        var runner = Noon.AddSeconds(30);
        var target = new DeploymentTarget
        {
            ComputerName = "PC-1", StartedUtc = DateTime.SpecifyKind(Noon, DateTimeKind.Unspecified), FinishedUtc = Noon.AddMinutes(5),
            Steps =
            [
                new StepResult { Index = 0, Name = "CLR x64", Status = StepStatus.Succeeded, StartedUtc = runner, DurationSeconds = 19 },
                new StepResult { Index = 1, Name = "Report Viewer", Status = StepStatus.Skipped },
                new StepResult { Index = 2, Name = "CP-Suite.msi", Status = StepStatus.Failed, StartedUtc = runner.AddSeconds(20), DurationSeconds = 100 },
            ],
        };

        var (start, duration, steps) = Inventory.Server.Components.Shared.DeploymentTimeline.Of(target, Noon.AddHours(1));

        Assert.Equal(runner, start);
        Assert.Equal(120, duration);
        Assert.Equal(["1 · CLR x64", "3 · CP-Suite.msi"], steps.Select(s => s.Label));
        Assert.Equal("3 · CP-Suite.msi", Inventory.Server.Components.Shared.DeploymentTimeline.StepAt(steps, 60)!.Label);
        Assert.Null(Inventory.Server.Components.Shared.DeploymentTimeline.StepAt(steps, -30));
    }

    [Fact]
    public void Without_step_times_the_steps_follow_each_other_from_the_server_start()
    {
        var target = new DeploymentTarget
        {
            ComputerName = "PC-1", StartedUtc = Noon,
            Steps = [new StepResult { Name = "a", Status = StepStatus.Succeeded, DurationSeconds = 10 }, new StepResult { Name = "b", Status = StepStatus.Succeeded, DurationSeconds = 5 }],
        };

        var (start, duration, steps) = Inventory.Server.Components.Shared.DeploymentTimeline.Of(target, Noon.AddHours(1));

        Assert.Equal(Noon, start);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
        Assert.Equal(15, duration);
        Assert.Equal([(0d, 10d), (10d, 15d)], steps.Select(s => (s.From, s.To)));
        // Ohne Schritte (läuft noch): bis jetzt.
        Assert.Equal(600, Inventory.Server.Components.Shared.DeploymentTimeline.Of(new DeploymentTarget { ComputerName = "PC-2", StartedUtc = Noon }, Noon.AddMinutes(10)).DurationSeconds);
    }

    [Theory]
    [InlineData(1200, 30, 300)]
    [InlineData(810, 30, 120)]
    [InlineData(7200, 300, 900)]
    public void Bars_and_ticks_use_round_lengths(double span, int bucket, int tick)
    {
        Assert.Equal(bucket, Inventory.Server.Components.Shared.DeploymentTimeline.BucketSeconds(span));
        Assert.Equal(tick, Inventory.Server.Components.Shared.DeploymentTimeline.TickSeconds(span));
    }

    /// <summary>Antwortet wie ein aktueller Runner mit einem Ereignis, oder mit <see cref="Answer"/> = null wie ein alter ohne den Schritt.</summary>
    private sealed class EventTransport : IRemoteTransport
    {
        public TransportKind Kind => TransportKind.SmbService;
        public JobManifest? Last { get; private set; }
        public EventLogData? Answer { get; set; } = new()
        {
            Entries = [new EventEntry { Log = "Application", Level = EventLevel.Error, Source = "MsiInstaller", EventId = 1015, TimeUtc = Noon, Message = "0x80070005" }],
        };

        public Task<JobResult> RunAsync(RemoteTarget target, JobManifest job, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress, CancellationToken ct)
        {
            Last = job;
            return Task.FromResult(new JobResult { JobId = job.JobId, Success = true, Events = Answer });
        }
    }
}
