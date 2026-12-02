using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Protokollquellen: Standardquellen, Gültigkeit je Rechner, Prüfung der Eingaben, und was der Lesedienst an den Runner schickt.</summary>
public sealed class LogSourceTests
{
    private static async Task<(TestDb Db, ComputerService Computers, LogSourceService Sources)> SetupAsync()
    {
        var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var sources = new LogSourceService(db, new CollectionService(db));
        await sources.EnsureDefaultsAsync();
        return (db, computers, sources);
    }

    private static async Task AddServiceAsync(TestDb db, int computerId, string service)
    {
        await using var context = db.CreateDbContext();
        context.Add(new ComputerWindowsService { ComputerId = computerId, Name = service, State = "Running" });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task Standard_sources_are_created_once_and_a_switched_off_one_stays_off()
    {
        var (db, _, sources) = await SetupAsync();
        using var _db = db;
        var all = await sources.ListAsync();
        Assert.Equal(LogSourceService.Defaults.Count, all.Count);
        Assert.All(all, s => Assert.NotNull(s.BuiltInKey));

        var iis = all.Single(s => s.BuiltInKey == "iis");
        await sources.SaveAsync(iis.Id, new LogSourceInput(iis.Name, iis.Description, [.. iis.Paths, @"D:\Weblogs\*.log"], iis.Rules, iis.MatchAll, null, null, 5, Enabled: false), "admin");
        await sources.EnsureDefaultsAsync();
        var again = await sources.ListAsync();
        Assert.Equal(all.Count, again.Count);
        var changed = again.Single(s => s.BuiltInKey == "iis");
        Assert.False(changed.Enabled);
        Assert.Contains(@"D:\Weblogs\*.log", changed.Paths);

        // Löschen geht nicht, zurücksetzen schon.
        await Assert.ThrowsAsync<InvalidOperationException>(() => sources.DeleteAsync(changed.Id));
        var reset = await sources.ResetAsync(changed.Id, "admin");
        Assert.True(reset.Enabled);
        Assert.DoesNotContain(@"D:\Weblogs\*.log", reset.Paths);
        Assert.Contains(LogQueries.IisToken, reset.Paths);
    }

    [Theory]
    [InlineData("<Event><Packet-Type data_type=\"0\">3</Packet-Type><Reason-Code data_type=\"0\">16</Reason-Code></Event>", true)]
    [InlineData("<Event><Packet-Type data_type=\"0\">2</Packet-Type></Event>", false)]
    [InlineData("10.0.0.5,CORP\\anna,12/02/2026,10:01:02,IAS,NPS01,4,10.0.0.1,4136,3,4142,16", true)]
    [InlineData("10.0.0.5,CORP\\anna,12/02/2026,10:01:02,IAS,NPS01,4,10.0.0.1,4136,2,4142,0", false)]
    [InlineData("10.0.0.5,CORP\\anna,12/02/2026,10:01:02,IAS,NPS01,4136,3", true)]
    public async Task Rejected_nps_requests_count_as_error_lines(string line, bool error)
    {
        var (db, _, sources) = await SetupAsync();
        using var _db = db;
        var nps = (await sources.ListAsync()).Single(s => s.BuiltInKey == "nps");
        Assert.Equal(error, LogReader.Pattern(nps.ErrorPattern!, isRegex: true).IsMatch(line));
        Assert.Equal(["%SystemRoot%\\System32\\LogFiles\\IN*.log"], nps.Paths);

        // Zurücksetzen bringt auch die eigene Fehlererkennung zurück.
        await sources.SaveAsync(nps.Id, new LogSourceInput(nps.Name, nps.Description, nps.Paths, nps.Rules, nps.MatchAll, "x", null, 5, true), "admin");
        Assert.Equal(nps.ErrorPattern, (await sources.ResetAsync(nps.Id, "admin")).ErrorPattern);
    }

    [Fact]
    public async Task A_standard_source_gets_a_suffix_when_its_name_is_taken()
    {
        using var db = new TestDb();
        var sources = new LogSourceService(db, new CollectionService(db));
        await sources.SaveAsync(null, new LogSourceInput("IIS", null, [@"D:\IIS\*.log"], [], true, null, null, 5, true), "admin");
        await sources.SaveAsync(null, new LogSourceInput("IIS (default)", null, [@"E:\IIS\*.log"], [], true, null, null, 5, true), "admin");

        await sources.EnsureDefaultsAsync();

        Assert.Contains(await sources.ListAsync(), s => s.Name == "IIS (default 2)" && s.BuiltInKey == "iis");
    }

    [Fact]
    public async Task Sources_apply_by_service_software_or_to_all_computers()
    {
        var (db, computers, sources) = await SetupAsync();
        using var _db = db;
        var pcs = await computers.ImportAsync("WEB-01 PC-01 NPS-01");
        await AddServiceAsync(db, pcs[0].Id, "W3SVC");
        await AddServiceAsync(db, pcs[2].Id, "IAS");
        await AddServiceAsync(db, pcs[0].Id, "MSSQL$SQLEXPRESS");
        var vendor = await sources.SaveAsync(null, new LogSourceInput("Vendor App", null, [@"%ProgramData%\Vendor\Logs\*.log"],
            [new CollectionRule { Field = RuleField.Service, Operator = RuleOperator.Equals, Value = "VendorSvc" }], true, null, null, 5, true), "admin");

        var web = (await sources.ForComputerAsync(pcs[0].Id)).Select(s => s.BuiltInKey ?? s.Name).ToList();
        var client = (await sources.ForComputerAsync(pcs[1].Id)).Select(s => s.BuiltInKey ?? s.Name).ToList();

        Assert.Contains("iis", web);
        Assert.Contains("sql-server", web);
        Assert.Contains("msi", web);
        Assert.DoesNotContain("iis", client);
        Assert.DoesNotContain("nps", client);
        Assert.DoesNotContain("nps", web);
        Assert.Contains("nps", (await sources.ForComputerAsync(pcs[2].Id)).Select(s => s.BuiltInKey));
        Assert.DoesNotContain("Vendor App", client);
        Assert.Contains("msi", client);
        Assert.Equal([pcs[0].Id, pcs[1].Id, pcs[2].Id], (await sources.ComputersAsync((await sources.ListAsync()).Single(s => s.BuiltInKey == "msi"))).Order());
        Assert.Empty(await sources.ComputersAsync(vendor));

        // Ein Mac hat keine Protokollquellen, auch keine für "alle".
        var mac = (await computers.ImportAsync("MAC-01"))[0];
        await using (var context = db.CreateDbContext())
            await context.Computers.Where(c => c.Id == mac.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Platform, OsPlatform.MacOS));
        Assert.Empty(await sources.ForComputerAsync(mac.Id));
        Assert.DoesNotContain(mac.Id, await sources.ComputersAsync((await sources.ListAsync()).Single(s => s.BuiltInKey == "msi")));
    }

    [Theory]
    [InlineData(@"%ProgramData%\Vendor\Logs\*.log", true)]
    [InlineData(@"C:\Logs\app.log", true)]
    [InlineData(@"\\fs01\logs\*.log", true)]
    [InlineData(@"{User}\AppData\Local\Vendor\client.log", true)]
    [InlineData("{IisLogDirs}", true)]
    [InlineData(@"Logs\app.log", false)]
    [InlineData(@"C:\Logs\..\Windows\System32\config\SAM", false)]
    [InlineData(@"C:\Logs\a|b.log", false)]
    [InlineData("", false)]
    public void Paths_are_checked(string path, bool valid) => Assert.Equal(valid, LogSourceService.IsValidPattern(path));

    [Fact]
    public void Invalid_input_is_rejected()
    {
        using var db = new TestDb();
        var sources = new LogSourceService(db, new CollectionService(db));
        LogSourceInput Input(string name = "App", string[]? paths = null, string? error = null, int mb = 5) =>
            new(name, null, paths ?? [@"C:\App\*.log"], [], true, error, null, mb, true);

        Assert.Null(sources.Validate(Input()));
        Assert.Contains("name", sources.Validate(Input(name: " ")));
        Assert.Contains("at least one path", sources.Validate(Input(paths: [])));
        Assert.Contains("not a valid path", sources.Validate(Input(paths: [@"..\x.log"])));
        Assert.Contains("regular expression", sources.Validate(Input(error: "(")));
        Assert.Contains("MB", sources.Validate(Input(mb: 500)));
    }

    [Fact]
    public async Task The_runner_gets_only_the_paths_of_the_source_and_a_free_path_as_the_only_pattern()
    {
        var (db, computers, sources) = await SetupAsync();
        using var _db = db;
        var pc = (await computers.ImportAsync("PC-LOG-01"))[0];
        var transport = new LogTransport();
        var files = new LogFileService(new RemoteJobService([transport], computers, new CredentialService(db, new ReversingProtector()), new SettingsService(db)), sources);
        var msi = (await sources.ListAsync()).Single(s => s.BuiltInKey == "msi");

        var (applicable, list) = await files.ListAsync(pc.Id);
        var listed = transport.Last!.Steps.Single().LogQuery!;
        Assert.Equal(LogAction.List, listed.Action);
        Assert.Equal(applicable.Select(s => s.Id.ToString()), listed.Sources.Select(s => s.Key));
        Assert.True(list.Success);

        await files.ReadAsync(pc.Id, msi, @"C:\Windows\Temp\setup.log", LogPart.Tail, 300);
        var read = transport.Last!.Steps.Single().LogQuery!;
        Assert.Equal((LogAction.Read, @"C:\Windows\Temp\setup.log", 300), (read.Action, read.File, read.Lines));
        Assert.Equal(msi.Paths, read.Paths);
        Assert.Equal(msi.MaxReadMb * 1024L * 1024, read.MaxBytes);

        await files.ReadAdHocAsync(pc.Id, @"D:\App\trace.txt", LogPart.Head, 50);
        var adHoc = transport.Last!.Steps.Single().LogQuery!;
        Assert.Equal([@"D:\App\trace.txt"], adHoc.Paths);
        Assert.Equal(@"D:\App\trace.txt", adHoc.File);
        Assert.Throws<ArgumentException>(() => { files.ReadAdHocAsync(pc.Id, @"D:\App\..\secret.txt", LogPart.Head, 50).GetAwaiter().GetResult(); });

        // Eine Seite hält die Quelle seit dem Laden; geändert hat sie ein Administrator inzwischen: es gelten die neuen Pfade.
        await sources.SaveAsync(msi.Id, new LogSourceInput(msi.Name, msi.Description, [@"%SystemRoot%\Temp\only-this.log"], msi.Rules, msi.MatchAll, null, null, 2, true), "admin");
        await files.ReadAsync(pc.Id, msi, @"C:\Windows\Temp\only-this.log", LogPart.Tail, 10);
        var fresh = transport.Last!.Steps.Single().LogQuery!;
        Assert.Equal([@"%SystemRoot%\Temp\only-this.log"], fresh.Paths);
        Assert.Equal(2L * 1024 * 1024, fresh.MaxBytes);

        // Eine Quelle, die nicht für den Rechner gilt, liest auch kein Viewer über deren Kennung.
        var iis = (await sources.ListAsync()).Single(s => s.BuiltInKey == "iis");
        await Assert.ThrowsAsync<InvalidOperationException>(() => files.ReadAsync(pc.Id, iis, @"C:\inetpub\logs\LogFiles\W3SVC1\u_ex.log", LogPart.Tail, 10));

        var searched = await files.SearchAsync([(pc.Id, null)], msi, "error 1603", false, 2, 50);
        Assert.Equal(LogAction.Search, transport.Last!.Steps.Single().LogQuery!.Action);
        Assert.True(searched.Single().Success);
        var skipped = await files.SearchAsync([(pc.Id, null)], iis, "500", false, 2, 50);
        Assert.False(skipped.Single().Success);
        Assert.Contains("does not apply", skipped.Single().Error);
    }

    [Fact]
    public void Equal_lines_are_grouped_with_numbers_paths_and_quotes_blanked_out()
    {
        LogLine Hit(string text) => new() { Text = text, Hit = true };
        var groups = LogFileService.Group(
        [
            ("PC-1", Hit("2026-12-01 07:58:13,021 ERROR [net] Connection to app.example.local:7071 failed: timeout after 10 s")),
            ("PC-2", Hit("2026-12-01 11:03:52,051 ERROR [net] Connection to app.example.local:7071 failed: timeout after 12 s")),
            ("PC-2", Hit(@"2026-12-01 11:12:30,777 ERROR [report] Template ""Monthly.tpl"" not found: C:\Users\a\Monthly.tpl")),
            ("PC-1", new LogLine { Text = "context only" }),
        ]);

        Assert.Equal(2, groups.Count);
        Assert.Equal(["PC-1", "PC-2"], groups[0].Computers);
        Assert.Equal("ERROR [net] Connection to app.example.local:n failed: timeout after n s", groups[0].Pattern);
        Assert.Equal("ERROR [report] Template \"…\" not found: <path>", groups[1].Pattern);
        Assert.Equal("MSI (s) (An:nC) Executing op", LogFileService.Normalize("MSI (s) (A4:2C) Executing op"));
        Assert.Equal("WnSVCn GET /api/orders", LogFileService.Normalize("2026-12-01T07:00:00Z W3SVC1 GET /api/orders"));
    }

    [Fact]
    public void The_simulation_answers_list_read_and_search()
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var list = SimulatedLogs.Create(new LogQuery { Action = LogAction.List, Sources = [new LogSourcePaths { Key = "7", Paths = [@"%ProgramData%\Vendor\Logs\*.log"] }] }, "pc-1", now);
        var file = Assert.Single(list.Files, f => f.Path.EndsWith("2026-12-01.log"));
        Assert.Equal("7", file.Source);

        var read = SimulatedLogs.Create(new LogQuery { Action = LogAction.Read, Paths = [@"%ProgramData%\Vendor\Logs\*.log"], File = file.Path, Lines = 20 }, "pc-1", now);
        Assert.Equal(20, read.Lines.Count);
        Assert.Throws<UnauthorizedAccessException>(() => SimulatedLogs.Create(new LogQuery { Action = LogAction.Read, Paths = [@"%ProgramData%\Vendor\Logs\*.log"], File = @"C:\secret.txt" }, "pc-1", now));

        var search = SimulatedLogs.Create(new LogQuery { Action = LogAction.Search, Paths = [@"%ProgramData%\Vendor\Logs\*.log"], Pattern = "ERROR", Context = 1 }, "pc-1", now);
        Assert.Throws<UnauthorizedAccessException>(() => SimulatedLogs.Create(new LogQuery { Action = LogAction.Search, Paths = [@"%ProgramData%\Vendor\Logs\*.log"], File = @"C:\secret.txt", Pattern = "x" }, "pc-1", now));
        Assert.All(search.Lines.Where(l => l.Hit), l => Assert.Contains("ERROR", l.Text));
    }

    /// <summary>Antwortet wie ein Runner mit leeren Protokolldaten und merkt sich den Auftrag.</summary>
    private sealed class LogTransport : IRemoteTransport
    {
        public TransportKind Kind => TransportKind.SmbService;
        public JobManifest? Last { get; private set; }

        public Task<JobResult> RunAsync(RemoteTarget target, JobManifest job, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress, CancellationToken ct)
        {
            Last = job;
            return Task.FromResult(new JobResult { JobId = job.JobId, Success = true, Logs = new LogData() });
        }
    }
}
