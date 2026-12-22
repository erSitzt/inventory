using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Agent;

namespace Inventory.Tests;

public class AgentTests
{
    private static readonly JobManifest Job = new() { Steps = [new JobStep { Type = StepType.Command, Script = "whoami", TimeoutSeconds = 60 }] };

    [Fact]
    public async Task New_installations_get_the_https_address_and_pins_the_server_offers()
    {
        using var db = new TestDb();
        var agents = new AgentService(db, new SettingsService(db), TimeProvider.System);
        await agents.SetServerUrlAsync("http://inventory.example.local:5100");
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var runner = Path.Combine(dir, JobFiles.RunnerExe);
            File.WriteAllText(runner, "exe");
            async Task<AgentConfig> SetupConfigAsync()
            {
                using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await agents.BuildSetupAsync([runner], "abc123")));
                using var reader = new StreamReader(zip.GetEntry(AgentProtocol.ConfigFile)!.Open());
                return JobJson.Deserialize<AgentConfig>(reader.ReadToEnd())!;
            }

            // Ohne HTTPS bleibt agent.json, wie es war.
            var plain = await SetupConfigAsync();
            Assert.Equal(("http://inventory.example.local:5100", null, null), (plain.ServerUrl, plain.SecureUrl, plain.CertificatePins));

            agents.OfferHttps("https://inventory.example.local:5101/", ["cGlu"]);
            var secure = await SetupConfigAsync();
            Assert.Equal(("http://inventory.example.local:5100", "https://inventory.example.local:5101"), (secure.ServerUrl, secure.SecureUrl));
            Assert.Equal(["cGlu"], secure.CertificatePins!);
            Assert.Contains("\"secureUrl\":\"https://inventory.example.local:5101\"", (await agents.BuildInstallJobAsync()).Manifest.Steps.Single().Script);
            // Macs: Installationsskript und Paket nehmen dasselbe agent.json.
            Assert.Contains("\"secureUrl\":\"https://inventory.example.local:5101\"", await agents.BuildMacInstallScriptAsync());

            // Ist die eingetragene Adresse schon die HTTPS-Adresse, braucht es keine zweite; die Pins kommen trotzdem mit.
            await agents.SetServerUrlAsync("https://inventory.example.local:5101");
            var same = await SetupConfigAsync();
            Assert.Equal(("https://inventory.example.local:5101", null), (same.ServerUrl, same.SecureUrl));
            Assert.Equal(["cGlu"], same.CertificatePins!);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Setup_package_carries_runner_configuration_and_start_script()
    {
        using var db = new TestDb();
        var agents = new AgentService(db, new SettingsService(db), TimeProvider.System);
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var runner = Path.Combine(dir, JobFiles.RunnerExe);
            File.WriteAllText(runner, "exe");
            await Assert.ThrowsAsync<InvalidOperationException>(() => agents.BuildSetupAsync([runner], "abc123"));

            await agents.SetServerUrlAsync("https://inventory.example.local:5100/");
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await agents.BuildSetupAsync([runner], "abc123")));
            string Read(string name)
            {
                using var reader = new StreamReader(zip.GetEntry(name)!.Open());
                return reader.ReadToEnd();
            }

            Assert.Equal([AgentService.SetupScript, JobFiles.RunnerExe, "README.txt", AgentProtocol.ConfigFile, AgentProtocol.VersionFile],
                zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
            var config = JobJson.Deserialize<AgentConfig>(Read(AgentProtocol.ConfigFile))!;
            Assert.Equal(("https://inventory.example.local:5100", await agents.GetEnrollmentTokenAsync()), (config.ServerUrl, config.EnrollmentToken));
            Assert.Equal("abc123", Read(AgentProtocol.VersionFile));
            Assert.Contains($"\"%~dp0{JobFiles.RunnerExe}\" {RunnerModes.InstallAgent} %*", Read(AgentService.SetupScript));

            // Mit eigenständigem Runner: eigener Ordner mit Konfiguration und Version, Auswahl nach der .NET-Version.
            var large = Path.Combine(dir, "large");
            Directory.CreateDirectory(large);
            File.WriteAllText(Path.Combine(large, JobFiles.RunnerExe), "net10");
            using var both = new System.IO.Compression.ZipArchive(new MemoryStream(
                await agents.BuildSetupAsync([runner], "abc123", default, [Path.Combine(large, JobFiles.RunnerExe)], "def456")));
            string ReadBoth(string name)
            {
                using var reader = new StreamReader(both.GetEntry(name)!.Open());
                return reader.ReadToEnd();
            }
            Assert.Equal("def456", ReadBoth($"{AgentService.SelfContainedFolder}/{AgentProtocol.VersionFile}"));
            Assert.Equal(Read(AgentProtocol.ConfigFile), ReadBoth($"{AgentService.SelfContainedFolder}/{AgentProtocol.ConfigFile}"));
            Assert.Equal("net10", ReadBoth($"{AgentService.SelfContainedFolder}/{JobFiles.RunnerExe}"));
            var script = ReadBoth(AgentService.SetupScript);
            Assert.Contains("/v Release", script);
            Assert.Contains("/v CurrentBuildNumber", script);
            Assert.Contains("if %build% geq 9200 if %build% lss 10240 set large=1", script);
            Assert.Contains($@"if %release% lss 528040 if %large%==1 if defined ProgramFiles(x86) set ""runner=%~dp0{AgentService.SelfContainedFolder}\{JobFiles.RunnerExe}""", script);
            Assert.Contains($@"set ""runner=%~dp0{JobFiles.RunnerExe}""", script);
            Assert.Contains($"\"%runner%\" {RunnerModes.InstallAgent} %*", script);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task The_public_download_is_closed_by_default_and_closes_again_after_its_period()
    {
        using var db = new TestDb();
        var clock = new MovingClock(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
        var agents = new AgentService(db, new SettingsService(db), clock);

        Assert.Null(await agents.GetPublicDownloadUntilAsync());

        await agents.SetPublicDownloadAsync(TimeSpan.FromHours(1));
        Assert.Equal(new DateTime(2026, 10, 12, 9, 0, 0, DateTimeKind.Utc), await agents.GetPublicDownloadUntilAsync());
        Assert.False(await agents.CloseExpiredPublicDownloadAsync());
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Null(await agents.GetPublicDownloadUntilAsync());
        // Der Ablauf wird genau einmal gemeldet.
        Assert.True(await agents.CloseExpiredPublicDownloadAsync());
        Assert.False(await agents.CloseExpiredPublicDownloadAsync());

        await agents.SetPublicDownloadAsync(Timeout.InfiniteTimeSpan);
        clock.Advance(TimeSpan.FromDays(3650));
        Assert.Equal(AgentService.PublicDownloadForever, await agents.GetPublicDownloadUntilAsync());
        await agents.SetPublicDownloadAsync(null);
        Assert.Null(await agents.GetPublicDownloadUntilAsync());

        // Das Skript holt das Setup von der Adresse, die auch die Agenten verwenden, und braucht nur Cmdlets.
        await Assert.ThrowsAsync<InvalidOperationException>(() => agents.BuildInstallScriptAsync());
        await agents.SetServerUrlAsync("https://inventory.example.local:5100/");
        var script = await agents.BuildInstallScriptAsync();
        Assert.Contains("Invoke-WebRequest -Uri 'https://inventory.example.local:5100/agent/setup.zip'", script);
        Assert.Contains($"& $runner {RunnerModes.InstallAgent}", script);
        Assert.Contains($@"'{AgentService.SelfContainedFolder}\{JobFiles.RunnerExe}'", script);
        Assert.Contains("$supported = ($build -ge 9200 -and $build -lt 10240) -or $build -ge 14393", script);
        Assert.DoesNotContain("::", script);
        Assert.DoesNotContain("New-Object", script);
        // Aufgeräumt wird auch nach einem Fehler.
        Assert.Matches(@"(?s)finally \{\s+Remove-Item -Path \$folder, \$zip", script);
    }

    private sealed class MovingClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    [Fact]
    public async Task Enrollment_requires_the_token_links_existing_computers_and_switches_them_to_the_agent()
    {
        using var db = new TestDb();
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var agents = new AgentService(db, new SettingsService(db), TimeProvider.System);
        await computers.ImportAsync("pc-01.corp.local");
        var token = await agents.GetEnrollmentTokenAsync();

        Assert.Null(await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = "falsch", HostName = "PC-01" }));
        var key = await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = token, HostName = "PC-01", Version = "1.0" });
        var newKey = await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = token, HostName = "NEU-02", Version = "1.0" });

        var stored = await computers.ListAsync();
        Assert.Equal(["NEU-02", "pc-01.corp.local"], stored.Select(c => c.Name));
        Assert.All(stored, c => Assert.Equal(TransportKind.Agent, c.Transport));
        Assert.DoesNotContain(stored, c => c.AgentKeyHash == key);
        Assert.Equal("pc-01.corp.local", (await agents.AuthenticateAsync(key, "1.1"))!.Name);
        Assert.Equal("1.1", (await computers.ListAsync()).Single(c => c.Name.StartsWith("pc-01")).AgentVersion);
        Assert.Equal("NEU-02", (await agents.AuthenticateAsync(newKey, null))!.Name);
        Assert.Null(await agents.AuthenticateAsync("unbekannt", null));

        // Ein erneuertes Geheimnis sperrt neue Anmeldungen, nicht vorhandene Agenten.
        await agents.RenewEnrollmentTokenAsync();
        Assert.Null(await agents.EnrollAsync(new AgentEnrollRequest { EnrollmentToken = token, HostName = "PC-03" }));
        Assert.NotNull(await agents.AuthenticateAsync(key, null));

        await agents.ForgetAsync(stored[1].Id);
        Assert.Null(await agents.AuthenticateAsync(key, null));
    }

    [Fact]
    public async Task Job_travels_through_the_hub_to_the_agent_and_back()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub);
        var events = new List<string?>();
        var running = transport.RunAsync(new RemoteTarget("PC-01", null), Job, [new JobFile("/tmp/a.msi", @"p1\a.msi")], new ListProgress(events), CancellationToken.None);

        Assert.Null(await hub.DequeueAsync("pc-02", TimeSpan.FromMilliseconds(50), CancellationToken.None));
        var offered = await hub.DequeueAsync("pc-01", TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Same(Job, offered!.Manifest);
        Assert.Null(hub.Find(Job.JobId, "pc-02"));

        var found = hub.Find(Job.JobId, "PC-01")!;
        found.Progress!.Report(new ProgressEvent { Kind = ProgressKind.Output, Text = "nt authority\\system" });
        hub.Complete(found, new JobResult { JobId = Job.JobId, Success = true });

        Assert.True((await running).Success);
        Assert.Equal(["nt authority\\system"], events);
        Assert.Null(hub.Find(Job.JobId, "PC-01"));
    }

    [Fact]
    public async Task A_job_whose_answer_never_reached_the_agent_waits_for_it_again()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub);
        var events = new List<string?>();
        var running = transport.RunAsync(new RemoteTarget("PC-01", null), Job, [], new ListProgress(events), CancellationToken.None);

        // Die Antwort mit dem Job geht unterwegs verloren (VPN verbindet neu); ein älterer Agent sagt nicht, was er hat: nichts ändert sich.
        Assert.NotNull(await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.Null(await hub.DequeueAsync("PC-01", TimeSpan.FromMilliseconds(50), CancellationToken.None));
        Assert.NotNull(hub.Find(Job.JobId, "PC-01"));

        // Der Agent fragt wieder und hat ihn nicht: Er bekommt ihn noch einmal.
        var again = await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None, holds: []);
        Assert.Same(Job, again!.Manifest);
        // Erst die Meldung abwarten: Läge das Ergebnis schon vor, wenn der Transport weiterläuft, nähme er gleich dieses.
        bool Told() { lock (events) return events.Any(e => e!.Contains("did not reach the agent")); }
        for (var i = 0; i < 200 && !Told(); i++)
            await Task.Delay(50);
        var job = hub.Find(Job.JobId, "PC-01")!;
        hub.Complete(job, new JobResult { JobId = Job.JobId, Success = true });

        Assert.True((await running).Success);
        Assert.True(Told());
    }

    [Fact]
    public async Task A_job_returned_right_after_the_pickup_falls_back_to_the_pickup_timeout_and_a_cancel_just_withdraws_it()
    {
        var hub = new AgentHub();
        // Die Verbindung war schon weg, als die Abfrage den Job nahm: gleich wieder eingestellt, und der Agent kommt nicht wieder.
        var transport = new AgentTransport(hub) { PickupTimeout = TimeSpan.FromMilliseconds(300) };
        var running = transport.RunAsync(new RemoteTarget("PC-01", null), Job, [], null, CancellationToken.None);
        Assert.True(hub.Return((await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!));
        var error = await Assert.ThrowsAsync<RemoteException>(() => running.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(DeliveryFailure.AgentNotConnected, error.Failure);

        // Abgebrochen, während er wieder wartet: zurückgezogen, ohne auf den Agenten zu warten, und nicht mehr ausgegeben.
        using var cancel = new CancellationTokenSource();
        var second = new AgentTransport(hub).RunAsync(new RemoteTarget("PC-02", null), Job, [], null, cancel.Token);
        var job = (await hub.DequeueAsync("PC-02", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        Assert.True(hub.Return(job));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Null(await hub.DequeueAsync("PC-02", TimeSpan.FromMilliseconds(50), CancellationToken.None, holds: []));
    }

    [Fact]
    public async Task A_job_the_agent_has_or_reported_on_is_not_handed_out_twice()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub);
        var running = transport.RunAsync(new RemoteTarget("PC-01", null), Job, [], null, CancellationToken.None);
        var job = (await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None, holds: []))!;

        // Er hat ihn: bleibt bei ihm.
        Assert.Null(await hub.DequeueAsync("PC-01", TimeSpan.FromMilliseconds(50), CancellationToken.None, holds: [Job.JobId]));
        // Er meldete sich schon dazu (Datei, Fortschritt), fehlt aber in der Liste: Er lief dort, also nicht noch einmal.
        await Task.Delay(20);
        job.Touch();
        Assert.Null(await hub.DequeueAsync("PC-01", TimeSpan.FromMilliseconds(50), CancellationToken.None, holds: []));
        Assert.Same(job, hub.Find(Job.JobId, "PC-01"));

        hub.Complete(job, new JobResult { JobId = Job.JobId, Success = true });
        Assert.True((await running).Success);
    }

    [Fact]
    public async Task Job_fails_when_no_agent_picks_it_up_and_is_not_delivered_later()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub) { PickupTimeout = TimeSpan.FromMilliseconds(100) };

        var error = await Assert.ThrowsAsync<RemoteException>(() => transport.RunAsync(new RemoteTarget("PC-01", null), Job, [], null, CancellationToken.None));

        Assert.Contains("did not pick up", error.Message);
        Assert.Null(await hub.DequeueAsync("PC-01", TimeSpan.FromMilliseconds(50), CancellationToken.None));
    }

    private static JobManifest Install(int timeoutSeconds) =>
        new() { Steps = [new JobStep { Type = StepType.Install, Name = "7-Zip", TimeoutSeconds = timeoutSeconds }] };

    private static JobManifest Scan() => new() { Steps = [new JobStep { Type = StepType.InventoryScan, Name = "Inventory", TimeoutSeconds = 60 }] };

    /// <summary>
    /// Für den ersten Job, den der Test selbst abholt: mit der üblichen Frist, damit er unter Last nicht schon vorher als „nicht
    /// abgeholt“ zurückgezogen ist (und der Test dann den wartenden Job abholt).
    /// </summary>
    private static AgentTransport Unhurried(AgentHub hub) => new(hub);

    private static JobManifest Command() => new() { Steps = [new JobStep { Type = StepType.Command, Name = "Command", Script = "whoami", TimeoutSeconds = 60 }] };

    [Fact]
    public async Task A_job_waits_while_the_agent_works_on_another_and_runs_after_it()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub) { PickupTimeout = TimeSpan.FromMilliseconds(200), BusyCheckInterval = TimeSpan.FromMilliseconds(50) };
        var (first, second) = (Install(600), Command());
        var target = new RemoteTarget("PC-01", null);
        var events = new List<string?>();
        var running = Unhurried(hub).RunAsync(target, first, [], null, CancellationToken.None);
        var install = (await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        var waiting = transport.RunAsync(target, second, [], new ListProgress(events), CancellationToken.None);

        // Viel länger als die Frist zum Abholen; der Agent meldet sich währenddessen zu seinem Job.
        for (var i = 0; i < 8; i++)
        {
            install.Touch();
            await Task.Delay(100);
        }
        Assert.False(waiting.IsCompleted);
        Assert.Contains(events, e => e!.Contains("busy with another job (7-Zip"));

        hub.Complete(install, new JobResult { JobId = first.JobId, Success = true });
        Assert.True((await running).Success);
        var command = (await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        Assert.Same(second, command.Manifest);
        hub.Complete(command, new JobResult { JobId = second.JobId, Success = true });
        Assert.True((await waiting).Success);
    }

    [Fact]
    public async Task A_scan_does_not_wait_long_for_a_busy_agent_and_names_the_reason()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub) { PickupTimeout = TimeSpan.FromMilliseconds(200), BusyCheckInterval = TimeSpan.FromMilliseconds(50) };
        var target = new RemoteTarget("PC-01", null);
        _ = Unhurried(hub).RunAsync(target, Install(600), [], null, CancellationToken.None);
        var install = (await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        using var stop = new CancellationTokenSource();
        var touching = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                install.Touch();
                await Task.Delay(30);
            }
        });

        var error = await Assert.ThrowsAsync<RemoteException>(() => transport.RunAsync(target, Scan(), [], null, CancellationToken.None));
        await stop.CancelAsync();
        await touching;

        Assert.Equal(DeliveryFailure.AgentBusy, error.Failure);
        Assert.Contains("still busy with another job (7-Zip", error.Message);
    }

    [Fact]
    public async Task A_job_gives_up_as_agent_busy_once_the_other_job_ran_past_its_limit()
    {
        var hub = new AgentHub { Slack = TimeSpan.FromMilliseconds(400), MinimumStepTime = TimeSpan.Zero };
        var transport = new AgentTransport(hub) { PickupTimeout = TimeSpan.FromMilliseconds(100), BusyCheckInterval = TimeSpan.FromMilliseconds(50) };
        var target = new RemoteTarget("PC-01", null);
        var running = Unhurried(hub).RunAsync(target, Install(0), [], null, CancellationToken.None);
        var install = (await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        var waiting = transport.RunAsync(target, Command(), [], null, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var touching = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                install.Touch();
                await Task.Delay(30);
            }
        });

        var error = await Assert.ThrowsAsync<RemoteException>(() => waiting);
        await stop.CancelAsync();
        await touching;

        Assert.Equal(DeliveryFailure.AgentBusy, error.Failure);
        Assert.True(error.NoFallback);
        Assert.Contains("still busy with another job (7-Zip", error.Message);
        Assert.Null(await hub.DequeueAsync("PC-01", TimeSpan.FromMilliseconds(50), CancellationToken.None));
        Assert.True((await Assert.ThrowsAsync<RemoteException>(() => running)).ResultMayFollow);
    }

    [Fact]
    public async Task A_job_without_signs_from_its_agent_does_not_keep_others_waiting()
    {
        var hub = new AgentHub { LiveWithin = TimeSpan.FromMilliseconds(100) };
        var transport = new AgentTransport(hub) { PickupTimeout = TimeSpan.FromMilliseconds(200), BusyCheckInterval = TimeSpan.FromMilliseconds(50) };
        var target = new RemoteTarget("PC-01", null);
        _ = Unhurried(hub).RunAsync(target, Install(600), [], null, CancellationToken.None);
        Assert.NotNull(await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None));

        // Der Agent ist mitten im Job verschwunden: der nächste Job gilt nach der üblichen Frist als nicht abgeholt.
        var error = await Assert.ThrowsAsync<RemoteException>(() => transport.RunAsync(target, Scan(), [], null, CancellationToken.None));

        Assert.Equal(DeliveryFailure.AgentNotConnected, error.Failure);
    }

    [Fact]
    public async Task An_agent_with_lanes_takes_a_light_job_next_to_a_heavy_one_and_only_from_the_lanes_it_names()
    {
        var hub = new AgentHub();
        var install = hub.Enqueue("PC-09", Install(600), [], null);
        var scan = hub.Enqueue("PC-09", Scan(), [], null);

        // Nichts läuft: der ältere Job zuerst, auch über die Spuren hinweg.
        Assert.Same(install, await hub.DequeueAsync("PC-09", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
        // Die Installation läuft: Der Agent fragt nur nach einem leichten Job und bekommt den Scan.
        Assert.Same(scan, await hub.DequeueAsync("PC-09", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Light));

        // Ein weiterer Scan wartet nur auf den laufenden Scan, ein weiterer schwerer Job nur auf die Installation.
        var second = hub.Enqueue("PC-09", Scan(), [], null);
        var command = hub.Enqueue("PC-09", Command(), [], null);
        Assert.Same(scan, hub.Running("PC-09", second));
        Assert.Same(install, hub.Running("PC-09", command));
        hub.Complete(scan, new JobResult { JobId = scan.Manifest.JobId, Success = true });
        Assert.Null(hub.Running("PC-09", second));
        Assert.Same(install, hub.Running("PC-09", command));

        // Keine Spur (ein Agent, der erst ein Update braucht): gar keinen Job, und ein leichter wartet wieder auf den schweren.
        Assert.Null(await hub.DequeueAsync("PC-09", TimeSpan.FromMilliseconds(50), CancellationToken.None, AgentLaneSet.None));
        Assert.Same(install, hub.Running("PC-09", second));
        // Wer nur leichte nimmt, bekommt keinen schweren.
        Assert.Same(second, await hub.DequeueAsync("PC-09", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Light));
        Assert.Null(await hub.DequeueAsync("PC-09", TimeSpan.FromMilliseconds(50), CancellationToken.None, AgentLaneSet.Light));
        Assert.Same(command, await hub.DequeueAsync("PC-09", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Heavy));
    }

    [Fact]
    public async Task Jobs_leave_in_the_order_they_came_also_across_the_lanes()
    {
        var hub = new AgentHub();
        var install = hub.Enqueue("PC-12", Install(600), [], null);
        var scan = hub.Enqueue("PC-12", Scan(), [], null);
        var command = hub.Enqueue("PC-12", Command(), [], null);
        // Ein älterer Agent arbeitet eine Warteschlange ab wie bisher: Spätere Scans überholen keine frühere Installation.
        foreach (var expected in new[] { install, scan, command })
            Assert.Same(expected, await hub.DequeueAsync("PC-12", TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    [Fact]
    public async Task A_job_that_restarts_the_computer_holds_up_light_jobs_too()
    {
        var hub = new AgentHub();
        var restart = hub.Enqueue("PC-13", new JobManifest
        {
            Steps = [new JobStep { Type = StepType.Sleep, Name = "Install", Seconds = 600, TimeoutSeconds = 900 }, new JobStep { Type = StepType.Reboot, Name = "Restart" }],
        }, [], null);
        Assert.Same(restart, await hub.DequeueAsync("PC-13", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
        // Der Agent kennt die Spuren, doch der Neustart bräche den Scan ab: Der Scan wartet auf ihn wie hinter einem älteren Agenten.
        var scan = hub.Enqueue("PC-13", Scan(), [], null);
        Assert.Same(restart, hub.Running("PC-13", scan));
        Assert.True(AgentLanes.IsExclusive(restart.Manifest));
        Assert.False(AgentLanes.IsExclusive(Install(600)));
        Assert.True(AgentLanes.IsExclusive(new JobManifest { Steps = [new JobStep { Type = StepType.UninstallAgent, Name = "Remove" }] }));
    }

    [Fact]
    public async Task An_agent_without_lanes_holds_up_a_light_job_behind_a_heavy_one()
    {
        var hub = new AgentHub();
        var install = hub.Enqueue("PC-10", Install(600), [], null);
        Assert.Same(install, await hub.DequeueAsync("PC-10", TimeSpan.FromSeconds(1), CancellationToken.None));
        // Ein älterer Agent fragt erst nach seinem Job wieder: der Scan wartet auf die Installation.
        var scan = hub.Enqueue("PC-10", Scan(), [], null);
        Assert.Same(install, hub.Running("PC-10", scan));
    }

    [Fact]
    public async Task A_poll_for_one_lane_returns_when_a_job_of_the_computer_ends()
    {
        var hub = new AgentHub();
        var install = hub.Enqueue("PC-11", Install(600), [], null);
        Assert.Same(install, await hub.DequeueAsync("PC-11", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));

        // Während der Installation fragt der Agent nur nach leichten Jobs, lange. Endet sie, kehrt die Abfrage gleich zurück,
        // und der Agent fragt mit beiden Spuren.
        var waiting = hub.DequeueAsync("PC-11", TimeSpan.FromSeconds(30), CancellationToken.None, AgentLaneSet.Light);
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        hub.Complete(install, new JobResult { JobId = install.Manifest.JobId, Success = true });
        Assert.Null(await waiting.WaitAsync(TimeSpan.FromSeconds(2)));

        // Eine Abfrage für alles wartet dagegen auf einen Job.
        var any = hub.DequeueAsync("PC-11", TimeSpan.FromSeconds(3), CancellationToken.None, AgentLaneSet.Any);
        hub.Complete(install, new JobResult { JobId = install.Manifest.JobId, Success = true });
        await Task.Delay(100);
        Assert.False(any.IsCompleted);
        Assert.Null(await any);
    }

    [Fact]
    public async Task A_poll_sent_before_the_job_ended_returns_at_once()
    {
        var hub = new AgentHub();
        var scan = hub.Enqueue("PC-14", Scan(), [], null);
        Assert.Same(scan, await hub.DequeueAsync("PC-14", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));

        // Der Agent schickte die Abfrage noch mit dem Scan, der Server hatte dessen Ergebnis da schon: gleich zurück, statt lange
        // auf einen schweren Job zu warten.
        hub.Complete(scan, new JobResult { JobId = scan.Manifest.JobId, Success = true });
        var stale = hub.DequeueAsync("PC-14", TimeSpan.FromSeconds(30), CancellationToken.None, AgentLaneSet.Heavy, [scan.Manifest.JobId]);
        Assert.Null(await stale.WaitAsync(TimeSpan.FromSeconds(2)));

        // Ein Job, den der Server nicht beendet hat (etwa nach seinem Neustart), hält die Abfrage dagegen nicht auf.
        var unknown = hub.DequeueAsync("PC-14", TimeSpan.FromSeconds(3), CancellationToken.None, AgentLaneSet.Heavy, ["other"]);
        await Task.Delay(100);
        Assert.False(unknown.IsCompleted);
        Assert.Null(await unknown);
    }

    [Fact]
    public async Task A_job_that_restarts_the_computer_goes_only_to_an_agent_doing_nothing_else()
    {
        var hub = new AgentHub();
        var scan = hub.Enqueue("PC-15", Scan(), [], null);
        Assert.Same(scan, await hub.DequeueAsync("PC-15", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
        var restart = hub.Enqueue("PC-15", new JobManifest
        {
            Steps = [new JobStep { Type = StepType.Sleep, Name = "Install", Seconds = 600, TimeoutSeconds = 900 }, new JobStep { Type = StepType.Reboot, Name = "Restart" }],
        }, [], null);
        var install = hub.Enqueue("PC-15", Install(600), [], null);

        // Der Scan läuft: Der Agent fragt nach schweren Jobs, bekommt aber weder den Neustart noch die spätere Installation.
        // Beide warten auf den Scan, statt als „nicht abgeholt“ zu scheitern; die Installation, weil der Neustart vor ihr dran ist.
        Assert.Same(scan, hub.Running("PC-15", restart));
        Assert.Same(scan, hub.Running("PC-15", install));
        var held = hub.DequeueAsync("PC-15", TimeSpan.FromSeconds(30), CancellationToken.None, AgentLaneSet.Heavy);
        await Task.Delay(300);
        Assert.False(held.IsCompleted);
        // Endet der Scan, kehrt die Abfrage zurück, und mit beiden Spuren bekommt der Agent den Neustart, danach die Installation.
        hub.Complete(scan, new JobResult { JobId = scan.Manifest.JobId, Success = true });
        Assert.Null(await held.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Same(restart, await hub.DequeueAsync("PC-15", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
        Assert.Same(restart, hub.Running("PC-15", install));
        hub.Complete(restart, new JobResult { JobId = restart.Manifest.JobId, Success = true });
        Assert.Null(hub.Running("PC-15", install));
        Assert.Same(install, await hub.DequeueAsync("PC-15", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
    }

    [Fact]
    public async Task A_read_only_job_runs_next_to_an_install_also_before_a_waiting_restart()
    {
        var hub = new AgentHub();
        var install = hub.Enqueue("PC-17", Install(600), [], null);
        Assert.Same(install, await hub.DequeueAsync("PC-17", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
        var restart = hub.Enqueue("PC-17", new JobManifest { Steps = [new JobStep { Type = StepType.Reboot, Name = "Restart" }] }, [], null);
        var scan = hub.Enqueue("PC-17", Scan(), [], null);

        // Der Neustart wartet ohnehin auf die Installation; der Scan läuft daneben und hält den Neustart danach nur noch kurz auf.
        Assert.Same(install, hub.Running("PC-17", restart));
        Assert.Null(hub.Running("PC-17", scan));
        Assert.Same(scan, await hub.DequeueAsync("PC-17", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Light));

        // Danach geht der Neustart vor jedem späteren Scan.
        var later = hub.Enqueue("PC-17", Scan(), [], null);
        hub.Complete(install, new JobResult { JobId = install.Manifest.JobId, Success = true });
        hub.Complete(scan, new JobResult { JobId = scan.Manifest.JobId, Success = true });
        Assert.Same(restart, await hub.DequeueAsync("PC-17", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
        Assert.Same(restart, hub.Running("PC-17", later));
    }

    [Fact]
    public async Task A_withdrawn_restart_holds_up_nothing()
    {
        var hub = new AgentHub();
        var scan = hub.Enqueue("PC-16", Scan(), [], null);
        Assert.Same(scan, await hub.DequeueAsync("PC-16", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Any));
        var restart = hub.Enqueue("PC-16", new JobManifest { Steps = [new JobStep { Type = StepType.Reboot, Name = "Restart" }] }, [], null);
        var install = hub.Enqueue("PC-16", Install(600), [], null);
        Assert.Same(scan, hub.Running("PC-16", install));

        // Der Server wartet nicht mehr auf den Neustart (abgebrochen): Die Installation läuft neben dem Scan wie sonst.
        hub.Withdraw(restart);
        Assert.Null(hub.Running("PC-16", install));
        Assert.Same(install, await hub.DequeueAsync("PC-16", TimeSpan.FromSeconds(1), CancellationToken.None, AgentLaneSet.Heavy));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("light", AgentLaneSet.Light)]
    [InlineData("heavy", AgentLaneSet.Heavy)]
    [InlineData("any", AgentLaneSet.Any)]
    [InlineData("something new", AgentLaneSet.Any)]
    public void The_lanes_an_agent_names_when_it_polls(string? accepts, AgentLaneSet? lanes) =>
        Assert.Equal(lanes, Inventory.Server.Api.AgentEndpoints.Lanes(accepts));

    [Fact]
    public async Task A_job_whose_result_is_still_arriving_counts_as_running()
    {
        var hub = new AgentHub { LiveWithin = TimeSpan.FromMilliseconds(50) };
        var job = hub.Enqueue("PC-01", Install(600), [], null);
        Assert.Same(job, await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(1), CancellationToken.None));

        // Ein großes Ergebnis über eine langsame Leitung: währenddessen meldet sich der Agent sonst nicht.
        job.ReceivingResult(true);
        await Task.Delay(150);
        Assert.Same(job, hub.Running("PC-01"));

        job.ReceivingResult(false);
        await Task.Delay(150);
        Assert.Null(hub.Running("PC-01"));
    }

    [Fact]
    public async Task Cancelling_a_waiting_job_withdraws_it_so_it_never_starts()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub);
        using var cancel = new CancellationTokenSource();
        var running = transport.RunAsync(new RemoteTarget("PC-01", null), Command(), [], null, cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Null(await hub.DequeueAsync("PC-01", TimeSpan.FromMilliseconds(50), CancellationToken.None));
    }

    [Fact]
    public async Task Cancelling_a_running_job_tells_the_agent_and_returns_how_far_it_got()
    {
        var hub = new AgentHub();
        var transport = new AgentTransport(hub);
        var events = new List<string?>();
        using var cancel = new CancellationTokenSource();
        var running = transport.RunAsync(new RemoteTarget("PC-01", null), Install(600), [], new ListProgress(events), cancel.Token);
        var job = (await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        Assert.False(job.CancelRequested);

        await cancel.CancelAsync();
        for (var i = 0; i < 100 && !job.CancelRequested; i++)
            await Task.Delay(20);
        Assert.True(job.CancelRequested);
        Assert.False(running.IsCompleted);
        // Der Agent bricht den Schritt ab und meldet sein Ergebnis wie sonst.
        hub.Complete(job, new JobResult
        {
            JobId = job.Manifest.JobId, Error = "Abgebrochen",
            Steps = [new StepResult { Index = 0, Name = "7-Zip", Status = StepStatus.Failed, Error = "Abgebrochen" }],
        });

        var result = await running;
        Assert.Equal("Abgebrochen", result.Error);
        Assert.Equal(StepStatus.Failed, Assert.Single(result.Steps).Status);
        Assert.Contains(events, e => e!.Contains("stops the job"));
    }

    [Fact]
    public async Task A_cancelled_job_does_not_wait_long_for_an_agent_that_does_not_answer()
    {
        // Ein Agent, der den Abbruch nicht kennt (ältere Version), arbeitet weiter: nur kurz auf sein Ergebnis warten.
        var hub = new AgentHub();
        var transport = new AgentTransport(hub) { CancelGrace = TimeSpan.FromMilliseconds(200) };
        using var cancel = new CancellationTokenSource();
        var running = transport.RunAsync(new RemoteTarget("PC-01", null), Install(600), [], null, cancel.Token);
        var job = (await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(job.CancelRequested);

        // Ohne Lebenszeichen arbeitet der Agent gar nicht mehr an dem Job: dann sofort.
        var silent = new AgentHub { LiveWithin = TimeSpan.FromMilliseconds(50) };
        var gone = new AgentTransport(silent) { CancelGrace = TimeSpan.FromMinutes(5) };
        using var stop = new CancellationTokenSource();
        var abandoned = gone.RunAsync(new RemoteTarget("PC-01", null), Install(600), [], null, stop.Token);
        var left = (await silent.DequeueAsync("PC-01", TimeSpan.FromSeconds(5), CancellationToken.None))!;
        await Task.Delay(150);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(left.CancelRequested);
    }

    [Fact]
    public async Task A_job_the_agent_took_cannot_be_withdrawn_and_a_withdrawn_one_is_never_handed_out()
    {
        var hub = new AgentHub();
        var taken = hub.Enqueue("PC-01", Scan(), [], null);
        Assert.Same(taken, await hub.DequeueAsync("PC-01", TimeSpan.FromSeconds(1), CancellationToken.None));
        Assert.False(AgentHub.TryWithdraw(taken));
        Assert.NotNull(taken.PickedUpUtc);

        var withdrawn = hub.Enqueue("PC-01", Scan(), [], null);
        Assert.True(AgentHub.TryWithdraw(withdrawn));
        Assert.Null(await hub.DequeueAsync("PC-01", TimeSpan.FromMilliseconds(50), CancellationToken.None));
        Assert.Null(withdrawn.PickedUpUtc);
    }

    [Fact]
    public async Task Install_job_needs_a_server_url_and_installs_the_running_runner_with_config()
    {
        using var db = new TestDb();
        var agents = new AgentService(db, new SettingsService(db), TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() => agents.BuildInstallJobAsync());

        await agents.SetServerUrlAsync("https://inventory.corp.local:5100/");
        var job = await agents.BuildInstallJobAsync();

        // Kein eigenes Paket: der Agent wird der Runner, den der Transport für diesen Rechner gewählt hat.
        Assert.Empty(job.Files);
        var script = Assert.Single(job.Manifest.Steps).Script;
        Assert.Contains("\"serverUrl\":\"https://inventory.corp.local:5100\"", script);
        Assert.Contains(await agents.GetEnrollmentTokenAsync(), script);
        Assert.Contains("--agent", script);
        Assert.Contains("$source = $env:INVENTORY_RUNNER_DIR", script);
        Assert.Contains("agent.version') -Value (Split-Path -Leaf $source)", script);
        Assert.Equal("0.1.0.0 (abc123)", AgentService.DescribeVersion("0.1.0.0", "abc123"));
        Assert.Equal("0.1.0.0", AgentService.DescribeVersion("0.1.0.0", ""));
        Assert.DoesNotContain("\n            $", script);
    }

    private sealed class ListProgress(List<string?> events) : IProgress<ProgressEvent>
    {
        public void Report(ProgressEvent value)
        {
            lock (events)
                events.Add(value.Text);
        }
    }

    [Fact]
    public async Task An_enrolling_agent_reports_its_dns_name_and_keeps_the_name_of_its_entry()
    {
        using var db = new TestDb();
        var agents = new AgentService(db, new SettingsService(db), TimeProvider.System);
        var computers = new ComputerService(db, new SimulatedHostProbe());
        var token = await agents.GetEnrollmentTokenAsync();
        await computers.ImportAsync("alt-01");
        AgentEnrollRequest Request(string host, string? dns) => new() { EnrollmentToken = token, HostName = host, DnsName = dns, Version = "1.0" };

        await agents.EnrollAsync(Request("PC-01", "pc-01.corp.example"));
        await agents.EnrollAsync(Request("ALT-01", "alt-01.corp.example."));
        // Kein Suffix, ein fremder Name und Zeichen, die in keinem Hostnamen stehen: kein DNS-Name.
        await agents.EnrollAsync(Request("PC-03", null));
        await agents.EnrollAsync(Request("PC-04", "server.corp.example"));
        await agents.EnrollAsync(Request("PC-05", "pc-05.corp.example/../x"));

        // Den Namen aus dem Verzeichnis überschreibt ein Agent nicht.
        await using (var context = db.CreateDbContext())
        {
            var known = context.Computers.Single(c => c.Name == "PC-01");
            (known.DnsName, known.DirectorySeenUtc) = ("pc-01.corp.example", DateTime.UtcNow);
            await context.SaveChangesAsync();
        }
        await agents.EnrollAsync(Request("PC-01", "pc-01.branch.example"));
        await agents.EnrollAsync(Request("ALT-01", "alt-01.branch.example"));

        var stored = (await computers.ListAsync()).ToDictionary(c => c.Name, c => c.DnsName);
        Assert.Equal("pc-01.corp.example", stored["PC-01"]);
        Assert.Equal("alt-01.branch.example", stored["alt-01"]);
        Assert.Null(stored["PC-03"]);
        Assert.Null(stored["PC-04"]);
        Assert.Null(stored["PC-05"]);
    }
}
