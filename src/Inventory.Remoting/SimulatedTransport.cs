using Inventory.Contracts;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;

namespace Inventory.Remoting;

/// <summary>Führt nichts aus, sondern liefert plausible Ergebnisse; für die Entwicklung ohne Zielrechner (z. B. unter WSL).</summary>
public sealed class SimulatedTransport(TransportKind kind) : IRemoteTransport
{
    public TransportKind Kind => kind;

    public async Task<JobResult> RunAsync(RemoteTarget target, JobManifest job, IReadOnlyList<JobFile> files, IProgress<ProgressEvent>? progress, CancellationToken ct)
    {
        var result = new JobResult { JobId = job.JobId, Success = true, StartedUtc = DateTime.UtcNow, BootTimeUtc = SimulatedBootTime(job) };
        var aborted = false;
        // Erkennung gegen das simulierte Inventar: so lässt sich "bereits installiert" ohne Zielrechner ausprobieren.
        result.AlreadyInstalled = job.SkipIfDetected && Detected(job.Detection, target.Host);
        // Zum Ausprobieren: Rechner mit "defer" im Namen verschieben, solange sie dürfen.
        result.DeferredByUser = !result.AlreadyInstalled && job.UserPrompt is { CanDefer: true } && target.Host.Contains("defer", StringComparison.OrdinalIgnoreCase);
        if (result.DeferredByUser)
        {
            result.Success = false;
            result.Error = "Postponed by the user";
            result.Steps.AddRange(job.Steps.Select((step, i) => new StepResult { Index = i, Name = step.Name, Status = StepStatus.Deferred, Output = "Postponed by the user" }));
            result.FinishedUtc = DateTime.UtcNow;
            return result;
        }
        var groups = new JobGroups(job, detection => Detected(detection, target.Host) ? null : "not installed");
        // Die Simulation installiert nichts; wie beim Paket selbst scheitert die Nachprüfung nur bei "fail" oder "fehler" im Namen.
        var verifier = new JobGroups(job, detection => FailsVerification(detection) ? "not installed" : null);
        if (job.Steps.Count > 0 && verifier.VerifyFinished(job.FinishedGroups) is { } unfinished)
        {
            result.Success = false;
            result.Error = unfinished;
            aborted = true;
        }
        for (var i = 0; i < job.Steps.Count; i++)
        {
            var step = job.Steps[i];
            if (result.ResumeFromStep != null)
            {
                result.Steps.Add(new StepResult { Index = i, Name = step.Name, Status = StepStatus.Deferred, Output = "Continues after the restart" });
                continue;
            }
            if (result.AlreadyInstalled)
            {
                result.Steps.Add(new StepResult { Index = i, Name = step.Name, Status = StepStatus.Skipped, Output = "Already installed" });
                continue;
            }
            if (aborted)
            {
                result.Steps.Add(new StepResult { Index = i, Name = step.Name, Status = StepStatus.Skipped, Output = "Not executed: a previous step failed" });
                continue;
            }
            if (groups.Present(step) is { } present)
            {
                result.Steps.Add(new StepResult { Index = i, Name = step.Name, Status = StepStatus.Skipped, Output = "Prerequisite already installed: " + present });
                continue;
            }

            var startedUtc = DateTime.UtcNow;
            progress?.Report(new ProgressEvent { Kind = ProgressKind.StepStarted, Step = i, Text = step.Name });
            var lines = new List<string>
            {
                $"[Simulation] {target.Host} via {kind} as {target.Credential?.UserName ?? "service account"}",
                $"[Simulation] {step.Type}{step.RunAs switch { StepRunAs.LoggedOnUser => " as logged-on user", StepRunAs.CredentialsUser => $" as credentials user {target.RunAsAccount(step.CredentialId)?.UserName}", _ => "" }}: {Describe(step)}",
            };
            // Ein Skript kann seine Antwort für die Simulation vorgeben ("# simulate: <Ausgabe>"), etwa das JSON eines Inventarskripts.
            if (step.Type == StepType.PowerShell && step.Script.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("# simulate:", StringComparison.OrdinalIgnoreCase)) is { } simulated)
                lines.Add(simulated["# simulate:".Length..].Trim());
            foreach (var line in lines)
            {
                await Task.Delay(300, ct);
                progress?.Report(new ProgressEvent { Kind = ProgressKind.Output, Step = i, Text = line });
            }

            // Schritte, deren Name "fail" oder "fehler" enthält, schlagen fehl: so lässt sich das Fehlerverhalten ohne Zielrechner ausprobieren.
            var fails = step.Name.Contains("fail", StringComparison.OrdinalIgnoreCase) || step.Name.Contains("fehler", StringComparison.OrdinalIgnoreCase);
            var status = fails ? StepStatus.Failed : StepStatus.Succeeded;
            progress?.Report(new ProgressEvent { Kind = ProgressKind.StepFinished, Step = i, Status = status, ExitCode = fails ? 1 : 0 });
            result.Steps.Add(new StepResult
            {
                Index = i, Name = step.Name, Status = status, ExitCode = fails ? 1 : 0, Error = fails ? "Exitcode 1" : null,
                Output = string.Join(Environment.NewLine, lines) + Environment.NewLine, DurationSeconds = 0.6, StartedUtc = startedUtc,
            });
            if (fails)
            {
                result.Success = false;
                aborted = !step.ContinueOnError;
            }
            else if (step.Type == StepType.InventoryScan)
            {
                // Über eine IP-Adresse antwortet der simulierte Rechner, der dort zuletzt gesehen wurde.
                result.Inventory = SimulatedInventory.Create(SimulatedHostProbe.MachineAt(target.Host) ?? target.Host);
            }
            else if (step.Type == StepType.LogFiles)
            {
                try
                {
                    result.Logs = SimulatedLogs.Create(step.LogQuery ?? new LogQuery(), SimulatedHostProbe.MachineAt(target.Host) ?? target.Host, DateTime.UtcNow);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException)
                {
                    // Wie beim Runner: eine Datei außerhalb der Quelle oder ein ungültiger Regex lässt den Schritt scheitern.
                    result.Success = false;
                    result.Steps[^1].Status = StepStatus.Failed;
                    result.Steps[^1].Error = ex.Message;
                }
            }
            else if (step.Type == StepType.EventLog)
            {
                result.Events = SimulatedEvents.Create(step.EventQuery ?? new EventQuery(), SimulatedHostProbe.MachineAt(target.Host) ?? target.Host, DateTime.UtcNow);
            }
            else if (step.Type == StepType.Reboot && i + 1 < job.Steps.Count)
            {
                result.ResumeFromStep = i + 1;
            }
            if (!fails && result.ResumeFromStep is null && verifier.VerifyFinished(step, i + 1 < job.Steps.Count ? job.Steps[i + 1] : null) is { } unverified)
            {
                result.Success = false;
                result.Error = unverified;
                aborted = true;
            }
        }
        // Die Simulation installiert nichts; die Prüfung schlägt nur fehl, wenn der gesuchte Name "fail" oder "fehler" enthält.
        if (result.Success && !result.AlreadyInstalled && result.ResumeFromStep is null && job.VerifyAfterInstall && FailsVerification(job.Detection))
        {
            result.Success = false;
            result.Error = $"Verification failed: {job.Detection!.SoftwareInstalled} is not installed";
        }
        result.FinishedUtc = DateTime.UtcNow;
        return result;
    }

    /// <summary>Die Simulation "startet" sofort neu: eine Fortsetzung sieht immer eine jüngere Startzeit als zuvor.</summary>
    private static DateTime SimulatedBootTime(JobManifest job) =>
        job.RequireBootAfterUtc is { } previous && previous > DateTime.UtcNow.AddHours(-1) ? previous.AddMinutes(1) : DateTime.UtcNow.AddHours(-1);

    private static bool FailsVerification(StepConditions? detection) =>
        detection?.SoftwareInstalled is { } wanted && (wanted.Contains("fail", StringComparison.OrdinalIgnoreCase) || wanted.Contains("fehler", StringComparison.OrdinalIgnoreCase));

    private static bool Detected(StepConditions? detection, string host) =>
        detection is { IsEmpty: false } && !string.IsNullOrWhiteSpace(detection.SoftwareInstalled)
        && SimulatedInventory.Create(host).Software.Any(s => SoftwareMatcher.Matches(detection.SoftwareInstalled, detection.SoftwareMinVersion, s.Name, s.Version));

    private static string Describe(JobStep step) => step.Type switch
    {
        StepType.Install => $"{step.File} {step.Arguments}".Trim(),
        StepType.FileCopy => $"{step.SourcePath ?? step.File} → {step.Destination}",
        StepType.Registry => $"{step.RegistryAction} {step.RegistryKey}\\{step.RegistryValueName}",
        StepType.RemoveApp => $"remove app {step.AppName}",
        StepType.WindowsFeature => $"{(step.FeatureDisable ? "disable" : "enable")} {string.Join(", ", step.FeatureNames)}",
        StepType.Service => $"{step.ServiceAction} {step.ServiceName}",
        StepType.Uninstall => $"{step.ProductCode ?? step.SoftwareName} {step.Arguments}".Trim(),
        StepType.Sleep or StepType.Reboot => $"{step.Seconds} s",
        StepType.EventLog => "event logs " + string.Join(", ", EventQueries.LogsOf(step.EventQuery ?? new EventQuery())),
        StepType.LogFiles => $"log files ({step.LogQuery?.Action}) " + string.Join(", ", step.LogQuery is { Sources.Count: > 0 } q ? q.Sources.SelectMany(s => s.Paths) : step.LogQuery?.Paths ?? []),
        StepType.WindowsUpdate => step.UpdateKbIds.Count > 0 ? string.Join(", ", step.UpdateKbIds) : step.UpdateSecurityOnly ? "security updates" : "all updates",
        _ => step.Script.Split('\n')[0].Trim(),
    };
}
