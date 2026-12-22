using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Inventory.Agent;
using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Remoting.Agent;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Tests;

/// <summary>
/// Die Agent-Schleife gegen den echten Server (Simulationsmodus): anmelden, Scan-Job abholen, Ergebnis abliefern. Die Plattform
/// ist nachgebildet; so gilt der Test für jeden Agenten, der die Schleife nutzt.
/// </summary>
public sealed class AgentLoopTests : IClassFixture<AgentLoopTests.App>
{
    private readonly App _app;

    public AgentLoopTests(App app) => _app = app;

    public sealed class App : WebApplicationFactory<Program>
    {
        public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), $"inventory-agentloop-{Guid.NewGuid():N}");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Inventory:DataDirectory", DataDirectory);
            builder.UseSetting("Inventory:Simulate", "true");
            builder.UseSetting("Inventory:Update:Enabled", "false");
            // Kein eingebautes HTTPS: es hinge sonst davon ab, ob Port 5101 auf dem Testrechner frei ist.
            builder.UseSetting("Inventory:Https:Enabled", "false");
            builder.UseEnvironment("Development");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ein Temp-Verzeichnis darf keinen Test scheitern lassen.
            }
        }
    }

    private static readonly TimeSpan SilentStep = TimeSpan.FromMilliseconds(2500);

    /// <summary>Beantwortet einen Inventar-Scan mit festen Daten.</summary>
    private sealed class FakePlatform(string directory, string hostName, string runtime) : IAgentPlatform
    {
        public string Directory { get; } = directory;
        public string Version => "9.9.9";
        public string Runtime { get; } = runtime;
        public string HostName { get; } = hostName;
        public string? DnsName() => null;
        public DateTime BootTimeUtc() => DateTime.UtcNow.AddHours(-1);
        public void PrepareUpdatedFile(string path) { }
        public void Describe(AgentEnrollRequest request) { }

        public IAgentJob CreateJob(string jobDir)
        {
            var files = Path.Combine(jobDir, JobFiles.FilesFolder);
            if (System.IO.Directory.Exists(files))
                foreach (var file in System.IO.Directory.GetFiles(files))
                    Received[Path.GetFileName(file)] = File.ReadAllBytes(file);
            return new Job(jobDir, HostName, Log);
        }

        /// <summary>Die heruntergeladenen Dateien, wie sie beim Start des Jobs lagen.</summary>
        public ConcurrentDictionary<string, byte[]> Received { get; } = new();

        /// <summary>Wann welcher Job (nach seinem ersten Schritt) begann und endete.</summary>
        public ConcurrentQueue<(string Step, bool Start, DateTime At)> Log { get; } = new();

        private sealed class Job(string jobDir, string hostName, ConcurrentQueue<(string Step, bool Start, DateTime At)> log) : IAgentJob
        {
            private readonly ManualResetEventSlim _cancelled = new();

            public JobResult Run()
            {
                var manifest = JobJson.Deserialize<JobManifest>(File.ReadAllText(Path.Combine(jobDir, JobFiles.Manifest), Encoding.UTF8))!;
                if (manifest.Steps.Any(s => s.RunAs == StepRunAs.CredentialsUser))
                    return AsCredentialsUser(manifest);
                // Der erste Schritt bestimmt, was der Job tut; weitere (ein Neustart am Ende) zählen nur für die Spur.
                var step = manifest.Steps[0];
                log.Enqueue((step.Name, true, DateTime.UtcNow));
                try
                {
                    return Run(manifest, step);
                }
                finally
                {
                    log.Enqueue((step.Name, false, DateTime.UtcNow));
                }
            }

            private JobResult Run(JobManifest manifest, JobStep step)
            {
                // Ein langer Schritt, der nichts ausgibt (wie eine große MSI-Installation), oder ein Scan, der eine Weile liest; wie der
                // Runner abbrechbar.
                var waits = step.Type == StepType.Sleep || step.Type == StepType.InventoryScan && step.Seconds > 0;
                if (waits && _cancelled.Wait(step.Seconds > 0 ? TimeSpan.FromSeconds(step.Seconds) : SilentStep))
                    return new JobResult
                    {
                        JobId = manifest.JobId, Error = "Abgebrochen", StartedUtc = DateTime.UtcNow, FinishedUtc = DateTime.UtcNow,
                        Steps = [new StepResult { Index = 0, Name = step.Name, Status = StepStatus.Failed, Error = "Abgebrochen" }],
                    };
                return new JobResult
                {
                    JobId = manifest.JobId, Success = step.Type is StepType.InventoryScan or StepType.UninstallAgent or StepType.Sleep, StartedUtc = DateTime.UtcNow, FinishedUtc = DateTime.UtcNow,
                    Steps = [new StepResult { Index = 0, Name = step.Name, Status = StepStatus.Succeeded }],
                    Inventory = step.Type == StepType.InventoryScan
                        ? new InventoryData { ComputerName = hostName, OsName = "Test OS 1.0", Manufacturer = "Test Inc.", MemoryBytes = 8L << 30 }
                        : null,
                };
            }

            /// <summary>Wie der Runner: je Schritt einen Schlüssel ablegen, auf die Antwort warten, entschlüsseln, beides löschen.</summary>
            private JobResult AsCredentialsUser(JobManifest manifest)
            {
                var steps = new List<StepResult>();
                foreach (var (step, index) in manifest.Steps.Select((s, i) => (s, i)))
                {
                    using var key = System.Security.Cryptography.RSA.Create(JobSecrets.KeySize);
                    var request = JobSecrets.CreateRequest(key);
                    request.CredentialId = step.CredentialId;
                    var requestPath = Path.Combine(jobDir, JobFiles.SecretRequest);
                    File.WriteAllText(requestPath + ".tmp", JobJson.Serialize(request));
                    File.Move(requestPath + ".tmp", requestPath, overwrite: true);
                    var answerPath = Path.Combine(jobDir, JobFiles.SecretAnswer);
                    for (var i = 0; i < 300 && !File.Exists(answerPath); i++)
                        Thread.Sleep(50);
                    var output = File.Exists(answerPath)
                        ? JobSecrets.Decrypt(key, JobJson.Deserialize<SecretAnswer>(File.ReadAllText(answerPath, Encoding.UTF8))!) is var (user, password) ? $"{user} / {password}" : null
                        : null;
                    File.Delete(answerPath);
                    File.Delete(requestPath);
                    steps.Add(new StepResult { Index = index, Name = step.Name, Status = output == null ? StepStatus.Failed : StepStatus.Succeeded, Output = output });
                }
                var success = steps.All(s => s.Status == StepStatus.Succeeded);
                return new JobResult
                {
                    JobId = manifest.JobId, Success = success, Error = success ? null : "no answer", StartedUtc = DateTime.UtcNow, FinishedUtc = DateTime.UtcNow, Steps = steps,
                };
            }

            public void Cancel() => _cancelled.Set();
        }
    }

    [Fact]
    public async Task A_step_as_the_credentials_user_gets_user_and_password_through_the_agent_once()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent-secret");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);

        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-04", RunnerRuntimes.Framework), _app.Server.CreateHandler());
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            int? id = null;
            for (var i = 0; i < 100 && id is null; i++)
            {
                await using (var db = await factory.CreateDbContextAsync())
                    id = (await db.Computers.FirstOrDefaultAsync(c => c.Name == "AGENT-04" && c.AgentKeyHash != null))?.Id;
                if (id is null)
                    await Task.Delay(100);
            }
            Assert.NotNull(id);
            var chosen = await _app.Services.GetRequiredService<CredentialService>().SaveAsync(null, "Deploy (agent test)", @"CORP\deploy", "Pässwort", null);

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var job = new JobManifest { Steps = [new JobStep { Name = "whoami", Type = StepType.PowerShell, Script = "whoami", RunAs = StepRunAs.CredentialsUser, TimeoutSeconds = 60 }] };
            var result = await _app.Services.GetRequiredService<RemoteJobService>().RunAsync(id.Value, job, null, timeout.Token, credentialId: chosen.Id);
            Assert.True(result.Success, result.Error);
            Assert.Equal(@"CORP\deploy / Pässwort", result.Steps[0].Output);
            Assert.False(File.Exists(Path.Combine(directory, JobFiles.JobsFolder, job.JobId, JobFiles.SecretAnswer)));

            // Ein Paket, dessen zweiter Schritt als eigenes Konto läuft: Der Agent fragt je Konto einmal.
            var backup = await _app.Services.GetRequiredService<CredentialService>().SaveAsync(null, "Backup (agent test)", @"CORP\backup", "Sicher", null);
            job = new JobManifest
            {
                Steps =
                [
                    new JobStep { Name = "first", Type = StepType.PowerShell, Script = "whoami", RunAs = StepRunAs.CredentialsUser, TimeoutSeconds = 60 },
                    new JobStep { Name = "second", Type = StepType.PowerShell, Script = "whoami", RunAs = StepRunAs.CredentialsUser, CredentialId = backup.Id, TimeoutSeconds = 60 },
                ],
            };
            result = await _app.Services.GetRequiredService<RemoteJobService>().RunAsync(id.Value, job, null, timeout.Token, credentialId: chosen.Id);
            Assert.True(result.Success, result.Error);
            Assert.Equal([@"CORP\deploy / Pässwort", @"CORP\backup / Sicher"], result.Steps.Select(s => s.Output));
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    [Fact]
    public async Task An_agent_enrolls_picks_up_a_scan_and_delivers_the_inventory()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        // Auf dem Stand des Servers: sonst bekäme der Agent zuerst ein Update angeboten.
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);

        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-01", RunnerRuntimes.Framework), _app.Server.CreateHandler());
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            int? id = null;
            for (var i = 0; i < 100 && id is null; i++)
            {
                await using (var db = await factory.CreateDbContextAsync())
                    id = (await db.Computers.FirstOrDefaultAsync(c => c.Name == "AGENT-01" && c.AgentKeyHash != null))?.Id;
                if (id is null)
                    await Task.Delay(100);
            }
            Assert.NotNull(id);

            // Kommt das Ergebnis nicht an, wartet der Server sonst bis zum Ablauf des Jobs.
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var outcome = await _app.Services.GetRequiredService<ScanService>().ScanAsync(id.Value, timeout.Token);
            Assert.True(outcome.Success, outcome.Error);
            await using var check = await factory.CreateDbContextAsync();
            var computer = await check.Computers.SingleAsync(c => c.Id == id);
            Assert.Equal(("Test OS 1.0", "Test Inc."), (computer.OsName, computer.Manufacturer));
            Assert.Equal("9.9.9", computer.AgentVersion?.Split(' ')[0]);
        }
        finally
        {
            loop.Stop();
            // Läuft die Schleife weiter, arbeitete sie im Datenordner, den der Testaufbau gleich löscht.
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    [Fact]
    public async Task During_a_long_silent_step_the_agent_shows_it_still_works_on_the_job()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent-heartbeat");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);

        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-05", RunnerRuntimes.Framework), _app.Server.CreateHandler())
        {
            HeartbeatInterval = TimeSpan.FromMilliseconds(200),
        };
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            var enrolled = false;
            for (var i = 0; i < 100 && !enrolled; i++)
            {
                await using (var db = await factory.CreateDbContextAsync())
                    enrolled = await db.Computers.AnyAsync(c => c.Name == "AGENT-05" && c.AgentKeyHash != null);
                if (!enrolled)
                    await Task.Delay(100);
            }
            Assert.True(enrolled);

            var hub = _app.Services.GetRequiredService<Inventory.Remoting.Agent.AgentHub>();
            var job = hub.Enqueue("AGENT-05", new JobManifest { Steps = [new JobStep { Type = StepType.Sleep, Name = "Wait", TimeoutSeconds = 60, Seconds = 4 }] }, [], null);
            await job.PickedUp.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var pickedUp = job.PickedUpUtc!.Value;
            // Unter Last beginnt der Job später als gedacht; das Lebenszeichen kommt trotzdem, solange der Schritt läuft.
            for (var i = 0; i < 35 && !(job.LastSignUtc > pickedUp + TimeSpan.FromMilliseconds(800)); i++)
                await Task.Delay(100);

            // Der Schritt schreibt keine Zeile, trotzdem kamen Lebenszeichen: weitere Jobs warten auf diesen Agenten.
            Assert.True(job.LastSignUtc > pickedUp + TimeSpan.FromMilliseconds(800), $"last sign {job.LastSignUtc:O}, picked up {pickedUp:O}");
            Assert.Same(job, hub.Running("AGENT-05"));
            Assert.True((await job.Completion.Task.WaitAsync(TimeSpan.FromSeconds(30))).Success);
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    [Fact]
    public async Task Cancelling_a_job_stops_the_running_step_on_the_agent()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent-cancel");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);

        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-06", RunnerRuntimes.Framework), _app.Server.CreateHandler())
        {
            HeartbeatInterval = TimeSpan.FromMilliseconds(200),
        };
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            var enrolled = false;
            for (var i = 0; i < 100 && !enrolled; i++)
            {
                await using (var db = await factory.CreateDbContextAsync())
                    enrolled = await db.Computers.AnyAsync(c => c.Name == "AGENT-06" && c.AgentKeyHash != null);
                if (!enrolled)
                    await Task.Delay(100);
            }
            Assert.True(enrolled);

            var hub = _app.Services.GetRequiredService<Inventory.Remoting.Agent.AgentHub>();
            var transport = new Inventory.Remoting.Agent.AgentTransport(hub);
            using var cancel = new CancellationTokenSource();
            // Ein Schritt, der zehn Minuten still arbeitet.
            var manifest = new JobManifest { Steps = [new JobStep { Type = StepType.Sleep, Name = "Wait", Seconds = 600, TimeoutSeconds = 900 }] };
            var running = transport.RunAsync(new Inventory.Core.Abstractions.RemoteTarget("AGENT-06", null), manifest, [], null, cancel.Token);
            for (var i = 0; i < 300 && hub.Running("AGENT-06") is null; i++)
                await Task.Delay(100);
            Assert.NotNull(hub.Running("AGENT-06"));

            var watch = System.Diagnostics.Stopwatch.StartNew();
            await cancel.CancelAsync();
            var result = await running.WaitAsync(TimeSpan.FromSeconds(30));

            // Der Agent hat den Abbruch mit seinem Lebenszeichen erfahren, den Schritt beendet und sein Ergebnis gemeldet.
            Assert.Equal("Abgebrochen", result.Error);
            Assert.Equal(StepStatus.Failed, Assert.Single(result.Steps).Status);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"took {watch.Elapsed}");
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    [Fact]
    public async Task A_scan_runs_next_to_a_long_job_and_a_second_long_job_waits_for_the_first()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent-lanes");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);

        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-07", RunnerRuntimes.Framework), _app.Server.CreateHandler())
        {
            HeartbeatInterval = TimeSpan.FromMilliseconds(200),
        };
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            var enrolled = false;
            for (var i = 0; i < 100 && !enrolled; i++)
            {
                await using (var db = await factory.CreateDbContextAsync())
                    enrolled = await db.Computers.AnyAsync(c => c.Name == "AGENT-07" && c.AgentKeyHash != null);
                if (!enrolled)
                    await Task.Delay(100);
            }
            Assert.True(enrolled);

            var hub = _app.Services.GetRequiredService<Inventory.Remoting.Agent.AgentHub>();
            var transport = new Inventory.Remoting.Agent.AgentTransport(hub);
            var target = new Inventory.Core.Abstractions.RemoteTarget("AGENT-07", null);
            using var cancel = new CancellationTokenSource();
            // Eine lange, stille Installation.
            var install = transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Type = StepType.Sleep, Name = "Install", Seconds = 600, TimeoutSeconds = 900 }] },
                [], null, cancel.Token);
            for (var i = 0; i < 300 && hub.Running("AGENT-07") is null; i++)
                await Task.Delay(100);
            var long1 = hub.Running("AGENT-07");
            Assert.NotNull(long1);

            // Ein zweiter schwerer Job wartet auf die Installation …
            var waiting = new List<string>();
            var second = transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Type = StepType.Sleep, Name = "Second", Seconds = 1, TimeoutSeconds = 60 }] },
                [], new SyncProgress(e => { lock (waiting) waiting.Add(e.Text ?? ""); }), CancellationToken.None);

            // … ein Scan läuft daneben sofort.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var scan = await transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Type = StepType.InventoryScan, Name = "Inventory", TimeoutSeconds = 60 }] },
                [], null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(scan.Success, scan.Error);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"took {watch.Elapsed}");
            Assert.Same(long1, hub.Running("AGENT-07"));
            Assert.False(second.IsCompleted);
            lock (waiting)
                Assert.Contains(waiting, t => t.Contains("busy", StringComparison.OrdinalIgnoreCase) || t.Contains("beschäftigt", StringComparison.OrdinalIgnoreCase));

            // Ist die Installation zu Ende, kommt der zweite schwere Job dran.
            await cancel.CancelAsync();
            Assert.Equal("Abgebrochen", (await install.WaitAsync(TimeSpan.FromSeconds(30))).Error);
            Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(30))).Success);
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    [Fact]
    public async Task A_restart_waits_for_a_running_scan_and_nothing_runs_next_to_it()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent-exclusive");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);

        var platform = new FakePlatform(directory, "AGENT-08", RunnerRuntimes.Framework);
        var loop = new AgentLoop(platform, _app.Server.CreateHandler()) { HeartbeatInterval = TimeSpan.FromMilliseconds(200) };
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            var enrolled = false;
            for (var i = 0; i < 100 && !enrolled; i++)
            {
                await using (var db = await factory.CreateDbContextAsync())
                    enrolled = await db.Computers.AnyAsync(c => c.Name == "AGENT-08" && c.AgentKeyHash != null);
                if (!enrolled)
                    await Task.Delay(100);
            }
            Assert.True(enrolled);

            var hub = _app.Services.GetRequiredService<Inventory.Remoting.Agent.AgentHub>();
            var transport = new Inventory.Remoting.Agent.AgentTransport(hub);
            var target = new Inventory.Core.Abstractions.RemoteTarget("AGENT-08", null);
            // Ein Scan, der einige Sekunden liest.
            var scan = transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Type = StepType.InventoryScan, Name = "Scan", Seconds = 3, TimeoutSeconds = 60 }] },
                [], null, CancellationToken.None);
            for (var i = 0; i < 300 && hub.Running("AGENT-08") is null; i++)
                await Task.Delay(100);
            Assert.NotNull(hub.Running("AGENT-08"));

            // Eine Installation mit Neustart am Ende beginnt erst, wenn der Scan fertig ist …
            using var cancel = new CancellationTokenSource();
            var restart = transport.RunAsync(target, new JobManifest
            {
                Steps = [new JobStep { Type = StepType.Sleep, Name = "Install", Seconds = 600, TimeoutSeconds = 900 }, new JobStep { Type = StepType.Reboot, Name = "Restart" }],
            }, [], null, cancel.Token);
            Assert.True((await scan.WaitAsync(TimeSpan.FromSeconds(30))).Success);
            for (var i = 0; i < 300 && !platform.Log.Any(e => e is { Step: "Install", Start: true }); i++)
                await Task.Delay(100);
            var scanEnd = platform.Log.Single(e => e is { Step: "Scan", Start: false }).At;
            Assert.True(platform.Log.Single(e => e is { Step: "Install", Start: true }).At >= scanEnd);

            // … und solange sie läuft, nimmt der Agent keinen Scan daneben.
            var second = transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Type = StepType.InventoryScan, Name = "Second", TimeoutSeconds = 60 }] },
                [], null, CancellationToken.None);
            await Task.Delay(TimeSpan.FromSeconds(3));
            Assert.False(second.IsCompleted);
            Assert.DoesNotContain(platform.Log, e => e.Step == "Second");

            await cancel.CancelAsync();
            Assert.Equal("Abgebrochen", (await restart.WaitAsync(TimeSpan.FromSeconds(30))).Error);
            Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(30))).Success);

            // Hat ein Job den Neustart angestoßen, holt der Agent bis dahin nichts mehr ab: Der Neustart bräche es ab.
            var reboot = await transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Type = StepType.Reboot, Name = "Reboot", Seconds = 1 }] },
                [], null, CancellationToken.None);
            Assert.True(reboot.Steps.Single().Status == StepStatus.Succeeded);
            using var gaveUp = new CancellationTokenSource();
            var third = transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Type = StepType.InventoryScan, Name = "Third", TimeoutSeconds = 60 }] },
                [], null, gaveUp.Token);
            await Task.Delay(TimeSpan.FromSeconds(3));
            Assert.DoesNotContain(platform.Log, e => e.Step == "Third");
            await gaveUp.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => third.WaitAsync(TimeSpan.FromSeconds(30)));
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    /// <summary>Meldet sofort auf dem Thread des Aufrufers, anders als <see cref="Progress{T}"/>.</summary>
    private sealed class SyncProgress(Action<ProgressEvent> report) : IProgress<ProgressEvent>
    {
        public void Report(ProgressEvent value) => report(value);
    }

    [Fact]
    public async Task Removing_an_agent_forgets_it_and_it_does_not_enroll_again()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent-removed");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);

        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-02", RunnerRuntimes.Framework), _app.Server.CreateHandler());
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            async Task<Inventory.Core.Model.Computer?> Load()
            {
                await using var db = await factory.CreateDbContextAsync();
                return await db.Computers.AsNoTracking().FirstOrDefaultAsync(c => c.Name == "AGENT-02");
            }
            for (var i = 0; i < 100 && (await Load())?.AgentKeyHash is null; i++)
                await Task.Delay(100);
            var id = (await Load())!.Id;

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var result = await agents.RemoveAsync(id, _app.Services.GetRequiredService<RemoteJobService>(), timeout.Token);
            Assert.True(result.Success, result.Error);
            Assert.Null((await Load())!.AgentKeyHash);
            // Nach dem Entfernen fragt der Agent keine Jobs mehr ab: mit dem verworfenen Schlüssel meldete er sich sonst neu an.
            await Task.Delay(TimeSpan.FromSeconds(4));
            var after = (await Load())!;
            Assert.Equal((null, (Inventory.Core.Model.TransportKind?)null), (after.AgentKeyHash, after.Transport));
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    [Fact]
    public async Task An_agent_switches_to_the_offered_https_address_after_a_job_and_keeps_the_installed_one()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var runner = _app.Services.GetRequiredService<RunnerPackage>();
        var directory = Path.Combine(_app.DataDirectory, "agent-https");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), runner.For(RunnerRuntimes.Framework)!.Hash);
        // Wie der Mac-Installer: agent.json nur für root lesbar, das bleibt auch nach dem Umschreiben so.
        const UnixFileMode Protected = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(Path.Combine(directory, AgentProtocol.ConfigFile), Protected);
        // Der Testserver beantwortet jede Adresse; über https:// gilt die Anfrage als HTTPS.
        agents.OfferHttps("https://inventory.example.test:5101", ["cGlu"]);

        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-03", RunnerRuntimes.Framework), _app.Server.CreateHandler());
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            var factory = _app.Services.GetRequiredService<IDbContextFactory<Inventory.Data.InventoryDbContext>>();
            async Task<Inventory.Core.Model.Computer?> Load()
            {
                await using var db = await factory.CreateDbContextAsync();
                return await db.Computers.AsNoTracking().FirstOrDefaultAsync(c => c.Name == "AGENT-03" && c.AgentKeyHash != null);
            }
            // Die erste Abfrage kommt über die Adresse aus der Installation, also HTTP.
            for (var i = 0; i < 100 && (await Load())?.AgentHttps is null; i++)
                await Task.Delay(100);
            var computer = (await Load())!;
            Assert.False(computer.AgentHttps);

            // Nach dem Job prüft der Agent die angebotene Adresse und wechselt.
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            Assert.True((await _app.Services.GetRequiredService<ScanService>().ScanAsync(computer.Id, timeout.Token)).Success);
            for (var i = 0; i < 100 && (await Load())!.AgentHttps != true; i++)
                await Task.Delay(100);
            Assert.True((await Load())!.AgentHttps);
            var config = JobJson.Deserialize<AgentConfig>(File.ReadAllText(Path.Combine(directory, AgentProtocol.ConfigFile)))!;
            Assert.Equal(("http://localhost", "https://inventory.example.test:5101"), (config.ServerUrl, config.SecureUrl));
            Assert.Equal(["cGlu"], config.CertificatePins!);
            if (!OperatingSystem.IsWindows())
                Assert.Equal(Protected, File.GetUnixFileMode(Path.Combine(directory, AgentProtocol.ConfigFile)));
            Assert.Contains("Verbindung zum Server jetzt über https://inventory.example.test:5101.", File.ReadAllText(Path.Combine(directory, "agent.log")));

            // Über HTTPS weiter Jobs.
            Assert.True((await _app.Services.GetRequiredService<ScanService>().ScanAsync(computer.Id, timeout.Token)).Success);
        }
        finally
        {
            agents.OfferHttps(null, []);
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    [Fact]
    public void The_https_address_is_used_until_it_fails_repeatedly_then_both_take_turns()
    {
        var config = new AgentConfig { ServerUrl = "http://inventory:5100/", SecureUrl = "https://inventory:5101/" };
        Assert.Equal(["https://inventory:5101", "https://inventory:5101", "https://inventory:5101", "http://inventory:5100", "http://inventory:5100",
            "http://inventory:5100", "https://inventory:5101"], Enumerable.Range(0, 7).Select(f => AgentLoop.ChooseUrl(config, f)));
        Assert.Equal("http://inventory:5100", AgentLoop.ChooseUrl(new AgentConfig { ServerUrl = "http://inventory:5100" }, 0));

        // Nach einem Erfolg bleibt der Agent in der Runde, die gerade gilt: über HTTPS bei HTTPS, im Rückfall bei der installierten Adresse.
        Assert.Equal([0, 0, 0, 3, 3, 3, 0], Enumerable.Range(0, 7).Select(AgentLoop.AfterSuccess));
        Assert.Equal("http://inventory:5100", AgentLoop.ChooseUrl(config, AgentLoop.AfterSuccess(4) + 1));
    }

    [Fact]
    public void Once_the_agent_knows_https_it_only_asks_the_installed_http_address_for_the_https_address()
    {
        var config = new AgentConfig { ServerUrl = "http://inventory:5100/", SecureUrl = "https://inventory:5101/" };
        Assert.True(AgentLoop.OnlyAsks(config, AgentLoop.ChooseUrl(config, AgentLoop.FailuresBeforeFallback)));
        Assert.False(AgentLoop.OnlyAsks(config, AgentLoop.ChooseUrl(config, 0)));
        // Ohne HTTPS bleibt HTTP der Weg; eine installierte HTTPS-Adresse ist geprüft wie die gelernte.
        Assert.False(AgentLoop.OnlyAsks(new AgentConfig { ServerUrl = "http://inventory:5100" }, "http://inventory:5100"));
        Assert.False(AgentLoop.OnlyAsks(new AgentConfig { ServerUrl = "https://inventory:5101", SecureUrl = "https://inventory:5102" }, "https://inventory:5101"));
    }

    [Fact]
    public async Task While_a_job_continues_after_a_restart_the_agent_stays_in_touch_and_other_jobs_wait_for_it()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var hub = _app.Services.GetRequiredService<AgentHub>();
        var directory = Path.Combine(_app.DataDirectory, "agent-continues");
        const string jobId = "0f0e0d0c0b0a";
        var jobDir = Path.Combine(directory, JobFiles.JobsFolder, jobId);
        Directory.CreateDirectory(jobDir);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), _app.Services.GetRequiredService<RunnerPackage>().For(RunnerRuntimes.Framework)!.Hash);
        // Vor dem Neustart abgelegt; der Rechner ist seither neu gestartet (FakePlatform: vor einer Stunde).
        var rest = new JobManifest
        {
            JobId = jobId, RequireBootAfterUtc = DateTime.UtcNow.AddHours(-2),
            Steps = [new JobStep { Name = "configure", Type = StepType.Sleep, Seconds = 8, TimeoutSeconds = 60 }],
        };
        File.WriteAllText(Path.Combine(jobDir, "resume.json"), JobJson.Serialize(new { Manifest = rest, Sequence = 1, SavedUtc = DateTime.UtcNow }));

        var platform = new FakePlatform(directory, "AGENT-09", RunnerRuntimes.Framework);
        var loop = new AgentLoop(platform, _app.Server.CreateHandler()) { HeartbeatInterval = TimeSpan.FromMilliseconds(200) };
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            for (var i = 0; i < 150 && hub.Running("AGENT-09") is null; i++)
                await Task.Delay(50);
            Assert.Equal("configure", hub.Running("AGENT-09")?.Description);

            // Die Frist zum Abholen ist viel kürzer als die Fortsetzung: Der schwere Job wartet auf sie, der Scan läuft daneben.
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var transport = new AgentTransport(hub) { PickupTimeout = TimeSpan.FromSeconds(3), BusyCheckInterval = TimeSpan.FromMilliseconds(200) };
            var target = new RemoteTarget("AGENT-09", null);
            var install = transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Name = "install", Type = StepType.Sleep, Seconds = 1, TimeoutSeconds = 60 }] }, [], null, timeout.Token);
            var scan = await transport.RunAsync(target, new JobManifest { Steps = [new JobStep { Name = "scan", Type = StepType.InventoryScan, TimeoutSeconds = 60 }] }, [], null, timeout.Token);
            Assert.True(scan.Success, scan.Error);
            Assert.DoesNotContain(platform.Log, e => e.Step == "configure" && !e.Start);
            Assert.True((await install).Success);
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
        DateTime At(string step, bool start) => Assert.Single(platform.Log, e => e.Step == step && e.Start == start).At;
        Assert.True(At("install", true) >= At("configure", false));
        // Nach dem Ergebnis kehrt die Abfrage gleich zurück, statt den wartenden Job bis zum Ende der langen Abfrage liegen zu lassen.
        Assert.InRange(At("install", true) - At("configure", false), TimeSpan.Zero, TimeSpan.FromSeconds(15));
        Assert.False(Directory.Exists(jobDir));
    }

    /// <summary>Eine Leitung, die einmal mitten im Download verstummt und einmal die Antwort mit den Zugangsdaten verliert.</summary>
    private sealed class FlakyLine(HttpMessageHandler server, int cutAt) : DelegatingHandler(server)
    {
        public ConcurrentQueue<string?> Ranges { get; } = new();
        public int Secrets;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var response = await base.SendAsync(request, cancellationToken);
            if (path.EndsWith("/secret", StringComparison.Ordinal) && Interlocked.Increment(ref Secrets) == 1)
            {
                response.Dispose();
                throw new HttpRequestException("connection lost");
            }
            if (path.Contains("/files/", StringComparison.Ordinal))
            {
                Ranges.Enqueue(request.Headers.Range?.ToString());
                if (Ranges.Count == 1)
                {
                    var whole = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                    var cut = new StreamContent(new SilentAfter(whole[..cutAt]));
                    foreach (var (name, values) in response.Content.Headers)
                        cut.Headers.TryAddWithoutValidation(name, values);
                    response.Content = cut;
                }
            }
            return response;
        }

        /// <summary>Liefert den Anfang und dann nichts mehr, ohne zu enden – auch nicht auf einen Abbruch hin.</summary>
        private sealed class SilentAfter(byte[] start) : MemoryStream(start)
        {
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                Position < Length ? base.ReadAsync(buffer, offset, count, CancellationToken.None) : new TaskCompletionSource<int>().Task;

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                Position < Length ? base.ReadAsync(buffer, CancellationToken.None) : new ValueTask<int>(new TaskCompletionSource<int>().Task);
        }
    }

    [Fact]
    public async Task A_download_that_goes_silent_continues_where_it_stopped_and_a_lost_answer_with_credentials_comes_again()
    {
        var agents = _app.Services.GetRequiredService<AgentService>();
        var directory = Path.Combine(_app.DataDirectory, "agent-flaky");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, AgentProtocol.ConfigFile),
            JobJson.Serialize(new AgentConfig { ServerUrl = "http://localhost", EnrollmentToken = await agents.GetEnrollmentTokenAsync() }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.VersionFile), _app.Services.GetRequiredService<RunnerPackage>().For(RunnerRuntimes.Framework)!.Hash);
        var content = new byte[300_000];
        new Random(1).NextBytes(content);
        var package = Path.Combine(_app.DataDirectory, "flaky.msi");
        File.WriteAllBytes(package, content);

        var platform = new FakePlatform(directory, "AGENT-08", RunnerRuntimes.Framework);
        var line = new FlakyLine(_app.Server.CreateHandler(), cutAt: 100_000);
        var loop = new AgentLoop(platform, line) { RetryDelay = TimeSpan.FromMilliseconds(50), DownloadStall = TimeSpan.FromSeconds(1) };
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var job = new JobManifest { Steps = [new JobStep { Name = "setup", Type = StepType.PowerShell, Script = "whoami", RunAs = StepRunAs.CredentialsUser, TimeoutSeconds = 60 }] };
            var result = await new AgentTransport(_app.Services.GetRequiredService<AgentHub>()).RunAsync(
                new RemoteTarget("AGENT-08", new NetworkCredential(@"CORP\deploy", "pw")), job, [new JobFile(package, "flaky.msi")], null, timeout.Token);
            Assert.True(result.Success, result.Error);
            Assert.Equal(@"CORP\deploy / pw", result.Steps[0].Output);
            Assert.Equal(2, line.Secrets);
            Assert.Equal([null, "bytes=100000-"], line.Ranges);
            Assert.True(content.AsSpan().SequenceEqual(platform.Received["flaky.msi"]));
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
    }

    /// <summary>Ein Server, der nur in Teilen antwortet: HTTPS unter dem alten Port ist weg, unter der installierten Adresse antwortet jemand.</summary>
    private sealed class OffNetwork : HttpMessageHandler
    {
        public string Offer { get; set; } = "https://elsewhere.example:443";
        public List<(string Method, string Url, bool Key)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            // Wie die lange Abfrage des Servers, nur kürzer: sonst fragte der Agent ohne Pause.
            if (url.EndsWith(AgentProtocol.PollPath, StringComparison.Ordinal))
                await Task.Delay(200, cancellationToken);
            lock (Requests)
                Requests.Add((request.Method.Method, url, request.Headers.Contains(AgentProtocol.KeyHeader)));
            if (url.StartsWith("https://inventory:5101/", StringComparison.Ordinal))
                throw new HttpRequestException("unreachable");
            var response = new HttpResponseMessage(url.StartsWith("http://", StringComparison.Ordinal) && !url.EndsWith(AgentProtocol.HttpsPath, StringComparison.Ordinal)
                ? HttpStatusCode.InternalServerError : HttpStatusCode.NoContent);
            if (url.EndsWith(AgentProtocol.HttpsPath, StringComparison.Ordinal))
            {
                response.Headers.Add(AgentProtocol.HttpsHeader, Offer);
                response.Headers.Add(AgentProtocol.PinsHeader, "b2ZmZXJlZA==");
            }
            return response;
        }
    }

    [Fact]
    public async Task Without_its_https_address_the_agent_sends_nothing_over_http_and_follows_only_a_new_port_of_its_server()
    {
        var directory = Path.Combine(_app.DataDirectory, "agent-offnet");
        Directory.CreateDirectory(directory);
        var configPath = Path.Combine(directory, AgentProtocol.ConfigFile);
        File.WriteAllText(configPath, JobJson.Serialize(new AgentConfig
        {
            ServerUrl = "http://inventory:5100", SecureUrl = "https://inventory:5101", CertificatePins = ["cGlu"], EnrollmentToken = "token",
        }));
        File.WriteAllText(Path.Combine(directory, AgentProtocol.KeyFile), "agent-key");
        var network = new OffNetwork();
        var loop = new AgentLoop(new FakePlatform(directory, "AGENT-07", RunnerRuntimes.Framework), network) { RetryDelay = TimeSpan.FromMilliseconds(20) };
        var thread = new Thread(loop.Run) { IsBackground = true };
        thread.Start();
        try
        {
            bool Asked(int times) { lock (network.Requests) return network.Requests.Count(r => r.Url.EndsWith(AgentProtocol.HttpsPath, StringComparison.Ordinal)) >= times; }
            // Ein anderer Rechner: nicht übernommen.
            for (var i = 0; i < 200 && !Asked(2); i++)
                await Task.Delay(50);
            Assert.True(Asked(2));
            Assert.Equal("https://inventory:5101", JobJson.Deserialize<AgentConfig>(File.ReadAllText(configPath))!.SecureUrl);

            // Derselbe Server unter neuem Port: geprüft mit dem bisherigen Pin, nicht dem angebotenen, dann gewechselt.
            network.Offer = "https://inventory:5102";
            for (var i = 0; i < 200 && JobJson.Deserialize<AgentConfig>(File.ReadAllText(configPath))!.SecureUrl != "https://inventory:5102"; i++)
                await Task.Delay(50);
            var config = JobJson.Deserialize<AgentConfig>(File.ReadAllText(configPath))!;
            Assert.Equal(("http://inventory:5100", "https://inventory:5102"), (config.ServerUrl, config.SecureUrl));
            Assert.Equal(["cGlu"], config.CertificatePins!);
            bool Polled() { lock (network.Requests) return network.Requests.Any(r => r.Url == "https://inventory:5102/" + AgentProtocol.PollPath && r.Key); }
            for (var i = 0; i < 100 && !Polled(); i++)
                await Task.Delay(50);
            Assert.True(Polled());
            Assert.Contains("liegt auf einem anderen Rechner", File.ReadAllText(Path.Combine(directory, "agent.log")));
        }
        finally
        {
            loop.Stop();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The agent loop did not stop.");
        }
        // Über HTTP nur die Frage nach der Adresse, ohne Schlüssel: keine Abfrage, keine Anmeldung, kein Update.
        lock (network.Requests)
        {
            var plain = network.Requests.Where(r => r.Url.StartsWith("http://", StringComparison.Ordinal)).ToList();
            Assert.NotEmpty(plain);
            Assert.All(plain, r => Assert.Equal(("GET", "http://inventory:5100/" + AgentProtocol.HttpsPath, false), (r.Method, r.Url, r.Key)));
        }
    }

    [Fact]
    public void The_agent_log_starts_over_when_it_gets_too_big()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, AgentLoop.LogFile);
            foreach (var line in new[] { "first", "second", "third" })
                AgentLoop.AppendLog(path, line, maxBytes: 10);
            Assert.Equal(["third"], File.ReadAllLines(path));
            Assert.Equal(["first", "second"], File.ReadAllLines(path + ".1"));
            // Es bleibt bei einem älteren Protokoll.
            foreach (var line in new[] { "fourth", "fifth" })
                AgentLoop.AppendLog(path, line, maxBytes: 10);
            Assert.Equal(["fifth"], File.ReadAllLines(path));
            Assert.Equal(["third", "fourth"], File.ReadAllLines(path + ".1"));
            Assert.Equal(2, folder.GetFiles().Length);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
