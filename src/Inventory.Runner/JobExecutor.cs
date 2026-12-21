using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Inventory.Contracts;

namespace Inventory.Runner
{
    /// <summary>Führt die Schritte eines Job-Manifests nacheinander aus und schreibt Fortschritt und Ergebnis ins Job-Verzeichnis.</summary>
    internal sealed class JobExecutor
    {
        private const int MaxOutputChars = 1_000_000;

        private readonly string _jobDir;
        private readonly object _sync = new object();
        private Process? _current;
        private volatile bool _cancelled;

        public JobExecutor(string jobDir) => _jobDir = jobDir;

        public JobResult Run()
        {
            var result = new JobResult { StartedUtc = DateTime.UtcNow };
            try
            {
                var manifest = JobJson.Deserialize<JobManifest>(File.ReadAllText(Path.Combine(_jobDir, JobFiles.Manifest), Encoding.UTF8))
                               ?? throw new InvalidDataException("Leeres Job-Manifest");
                result.JobId = manifest.JobId;
                if (!string.IsNullOrEmpty(manifest.ExpectedComputerName)
                    && !string.Equals(manifest.ExpectedComputerName, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Dieser Rechner heißt {Environment.MachineName}, erwartet wurde {manifest.ExpectedComputerName}. " +
                        "Es wurde nichts ausgeführt. Vermutlich zeigt ein veralteter DNS-Eintrag oder ein Alias auf diesen Rechner.");
                }
                result.BootTimeUtc = BootTimeUtc();
                // Fortsetzung nach einem Neustart: Dieselbe Uhr wie im vorigen Ergebnis, daher unabhängig von Zeitabweichungen zum Server.
                if (manifest.RequireBootAfterUtc is DateTime previousBoot && result.BootTimeUtc <= previousBoot.AddSeconds(5))
                {
                    result.Success = false;
                    result.NotRebootedYet = true;
                    result.Error = "The computer has not restarted yet; the remaining steps follow after the restart.";
                    manifest.Steps.Clear();
                }
                else
                {
                    result.Success = true;
                    // Bereits installiert: nichts ausführen, damit ein erneutes Deployment weder neu installiert noch neu startet.
                    result.AlreadyInstalled = manifest.SkipIfDetected && manifest.Detection is { IsEmpty: false } && ConditionEvaluator.WhyNot(manifest.Detection) == null;
                    // Erst nach der Erkennung: wer das Paket schon hat, wird nicht gefragt.
                    if (!result.AlreadyInstalled && manifest.UserPrompt is UserPrompt prompt && manifest.Steps.Count > 0
                        && UserSession.AskedToWait(prompt.Title, prompt.Text, prompt.CanDefer, prompt.TimeoutSeconds))
                    {
                        result.Success = false;
                        result.DeferredByUser = true;
                        result.Error = "Postponed by the user";
                    }
                }

                using (var progress = new StreamWriter(new FileStream(Path.Combine(_jobDir, JobFiles.Progress),
                           FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)))
                {
                    string? aborted = null;
                    var groups = new JobGroups(manifest, detection => ConditionEvaluator.WhyNot(detection));
                    // Endete eine Voraussetzung mit dem Neustart, zeigt sich erst jetzt, ob sie vorhanden ist.
                    if (manifest.Steps.Count > 0 && groups.VerifyFinished(manifest.FinishedGroups) is string unfinished)
                    {
                        result.Success = false;
                        result.Error = unfinished;
                        aborted = "Nicht ausgeführt: Eine Voraussetzung fehlt nach ihrer Installation";
                    }
                    for (var i = 0; i < manifest.Steps.Count; i++)
                    {
                        var step = manifest.Steps[i];
                        StepResult stepResult;
                        // Der Schritt war an der Reihe (ausgeführt oder wegen seiner eigenen Bedingung ausgelassen).
                        var reached = false;
                        if (result.ResumeFromStep != null)
                        {
                            stepResult = new StepResult { Index = i, Name = step.Name, Status = StepStatus.Deferred, Output = "Continues after the restart" };
                        }
                        else if (result.DeferredByUser)
                        {
                            stepResult = new StepResult { Index = i, Name = step.Name, Status = StepStatus.Deferred, Output = "Postponed by the user" };
                        }
                        else if (result.AlreadyInstalled)
                        {
                            stepResult = new StepResult { Index = i, Name = step.Name, Status = StepStatus.Skipped, Output = "Already installed" };
                        }
                        else if (aborted != null || _cancelled)
                        {
                            stepResult = new StepResult { Index = i, Name = step.Name, Status = StepStatus.Skipped, Output = aborted ?? "Abgebrochen" };
                        }
                        else if (groups.Present(step) is string present)
                        {
                            stepResult = new StepResult { Index = i, Name = step.Name, Status = StepStatus.Skipped, Output = "Prerequisite already installed: " + present };
                        }
                        else if (ConditionEvaluator.WhyNot(step.Conditions) is string reason)
                        {
                            reached = true;
                            stepResult = new StepResult { Index = i, Name = step.Name, Status = StepStatus.Skipped, Output = "Condition not met: " + reason };
                        }
                        else
                        {
                            reached = true;
                            var startedUtc = DateTime.UtcNow;
                            Write(progress, new ProgressEvent { Kind = ProgressKind.StepStarted, Step = i, Text = step.Name });
                            stepResult = Prepare(i, step, progress) ?? DispatchWithRetries(i, step, progress, result);
                            stepResult.StartedUtc = startedUtc;
                            // Die restlichen Schritte übernimmt der Server in einem Folgejob, sobald der Rechner wieder da ist.
                            if (step.Type == StepType.Reboot && stepResult.Status == StepStatus.Succeeded && i + 1 < manifest.Steps.Count)
                                result.ResumeFromStep = i + 1;
                        }
                        Write(progress, new ProgressEvent { Kind = ProgressKind.StepFinished, Step = i, Status = stepResult.Status, ExitCode = stepResult.ExitCode, Text = stepResult.Error });
                        result.Steps.Add(stepResult);

                        if (stepResult.Status == StepStatus.Failed)
                        {
                            result.Success = false;
                            if (!step.ContinueOnError)
                                aborted = "Nicht ausgeführt: Ein vorheriger Schritt ist fehlgeschlagen";
                        }
                        // Endet hier eine Voraussetzung, muss sie jetzt vorhanden sein. Steht ein Neustart aus, prüft der Folgejob.
                        else if (reached && aborted == null && result.ResumeFromStep == null
                                 && groups.VerifyFinished(step, i + 1 < manifest.Steps.Count ? manifest.Steps[i + 1] : null) is string unverified)
                        {
                            result.Success = false;
                            result.Error = unverified;
                            aborted = "Nicht ausgeführt: Eine Voraussetzung fehlt nach ihrer Installation";
                        }
                    }
                }
                if (_cancelled)
                {
                    result.Success = false;
                    result.Error = "Abgebrochen";
                }
                // Der Exitcode allein beweist nichts: nach dem letzten Schritt muss das Paket wirklich vorhanden sein.
                // Steht noch ein Neustart aus, prüft erst der Folgejob.
                else if (result.Success && !result.AlreadyInstalled && result.ResumeFromStep == null && manifest.VerifyAfterInstall
                         && manifest.Detection is { IsEmpty: false } && ConditionEvaluator.WhyNot(manifest.Detection) is string missing)
                {
                    result.Success = false;
                    result.Error = "Verification failed: " + missing;
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Error = ex.Message;
            }

            if (_userDir != null)
            {
                try { Directory.Delete(_userDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            result.FinishedUtc = DateTime.UtcNow;
            WriteResult(result);
            return result;
        }

        /// <summary>Bricht den laufenden Schritt ab; die restlichen werden übersprungen.</summary>
        public void Cancel()
        {
            _cancelled = true;
            Process? process;
            lock (_sync)
                process = _current;
            if (process != null)
                KillTree(process);
            if (_currentPid != 0)
                KillTree(_currentPid);
        }

        private string FilesDir => Path.Combine(_jobDir, JobFiles.FilesFolder);

        /// <summary>Was vor dem aktuellen Schritt geschah (z. B. geschlossene Programme); steht am Anfang seiner Ausgabe.</summary>
        private readonly StringBuilder _preparation = new StringBuilder();

        /// <summary>Prüfungen und Vorarbeiten vor einem Schritt; liefert ein Ergebnis nur, wenn der Schritt deshalb nicht laufen kann.</summary>
        private StepResult? Prepare(int index, JobStep step, StreamWriter progress)
        {
            _preparation.Clear();
            try
            {
                // Ein Setup, das mitten in der Installation am vollen Laufwerk scheitert, hinterlässt oft einen halben Stand.
                var required = step.MinFreeDiskMb > 0 ? step.MinFreeDiskMb * 1024L * 1024L : 0;
                if (required == 0 && step.Type == StepType.Install && !string.IsNullOrWhiteSpace(step.File))
                {
                    var installer = new FileInfo(Path.Combine(FilesDir, step.File!));
                    required = installer.Exists ? installer.Length * 2 : 0;
                }
                if (required > 0)
                {
                    var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                    if (drive.AvailableFreeSpace < required)
                    {
                        return new StepResult
                        {
                            Index = index, Name = step.Name, Status = StepStatus.Failed,
                            Error = $"Not enough free disk space on {drive.Name} ({drive.AvailableFreeSpace / 1024 / 1024} MB free, {required / 1024 / 1024} MB required)",
                        };
                    }
                }
                CloseProcesses(index, step, progress);
                // Ein Abbruch während der Vorbereitung darf den Schritt nicht mehr starten.
                return _cancelled ? new StepResult { Index = index, Name = step.Name, Status = StepStatus.Failed, Error = "Abgebrochen", Output = _preparation.ToString() } : null;
            }
            catch (Exception ex)
            {
                return new StepResult { Index = index, Name = step.Name, Status = StepStatus.Failed, Error = ex.Message, Output = _preparation.ToString() };
            }
        }

        /// <summary>Obergrenze für Wartezeiten aus dem Manifest; schützt vor Überlauf und vor Jobs, die praktisch nie enden.</summary>
        private const int MaxWaitSeconds = 3600;
        private const int MaxRetries = 20;

        /// <summary>Wartet abbrechbar; false, wenn der Job währenddessen abgebrochen wurde.</summary>
        private bool Wait(int seconds)
        {
            var watch = Stopwatch.StartNew();
            var limit = TimeSpan.FromSeconds(Math.Min(Math.Max(seconds, 0), MaxWaitSeconds));
            while (watch.Elapsed < limit && !_cancelled)
                Thread.Sleep(100);
            return !_cancelled;
        }

        private void CloseProcesses(int index, JobStep step, StreamWriter progress)
        {
            var names = (step.CloseProcesses ?? new List<string>())
                .Select(n => (n ?? "").Trim()).Where(n => n.Length > 0)
                .Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 4) : n)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Func<List<Process>> running = () => names.SelectMany(Process.GetProcessesByName).ToList();
            Action<string> say = line =>
            {
                _preparation.AppendLine(line);
                Write(progress, new ProgressEvent { Kind = ProgressKind.Output, Step = index, Text = line });
            };

            var found = running();
            if (found.Count == 0)
                return;
            if (step.CloseProcessesWarnSeconds > 0 && UserSession.ActiveSessionId() != null)
            {
                var seconds = Math.Min(step.CloseProcessesWarnSeconds, MaxWaitSeconds);
                var message = string.IsNullOrWhiteSpace(step.CloseProcessesMessage)
                    ? $"{string.Join(", ", found.Select(p => p.ProcessName).Distinct())} will be closed in {seconds} seconds for a software installation. Please save your work."
                    : step.CloseProcessesMessage!.Trim();
                try
                {
                    // msg.exe zeigt den Hinweis in allen Sitzungen; fehlt es (Home-Editionen), wird ohne Hinweis gewartet.
                    using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msg.exe"), $"* /TIME:{seconds} \"{message.Replace("\"", "'")}\"")
                           { UseShellExecute = false, CreateNoWindow = true })) { }
                    say($"Users were notified; closing in {seconds} s");
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is FileNotFoundException)
                {
                    say($"The notice could not be shown ({ex.Message}); closing in {seconds} s");
                }
                // Wird der Job während der Frist abgebrochen, bleiben die Programme der Benutzer offen.
                if (!Wait(seconds))
                    return;
                found = running();
            }
            if (_cancelled)
                return;
            var stillRunning = new List<string>();
            foreach (var process in found)
            {
                try
                {
                    say($"Closing {process.ProcessName} (PID {process.Id})");
                    KillTree(process);
                    if (!process.WaitForExit(10_000))
                        stillRunning.Add($"{process.ProcessName} (PID {process.Id})");
                }
                catch (InvalidOperationException)
                {
                    // Der Prozess hat sich inzwischen selbst beendet.
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    stillRunning.Add($"{process.ProcessName} ({ex.Message})");
                }
                finally
                {
                    process.Dispose();
                }
            }
            // Läuft das Programm weiter, fände das Setup seine Dateien in Benutzung vor: lieber klar scheitern als halb installieren.
            if (stillRunning.Count > 0)
                throw new InvalidOperationException("Could not close: " + string.Join(", ", stillRunning));
        }

        /// <summary>Wiederholt einen fehlgeschlagenen Schritt wie im Schritt eingestellt; die Ausgabe aller Versuche bleibt erhalten.</summary>
        private StepResult DispatchWithRetries(int index, JobStep step, StreamWriter progress, JobResult job)
        {
            var earlier = new StringBuilder(_preparation.ToString());
            var duration = 0d;
            for (var attempt = 1; ; attempt++)
            {
                var result = Dispatch(index, step, progress, job);
                duration += result.DurationSeconds;
                // 1618 = eine andere Installation läuft gerade; das erledigt sich fast immer von selbst.
                var busy = result.ExitCode == 1618 && (step.Type == StepType.Install || step.Type == StepType.Uninstall);
                var retries = Math.Max(Math.Min(Math.Max(step.Retries, 0), MaxRetries), busy ? 3 : 0);
                if (result.Status != StepStatus.Failed || _cancelled || attempt > retries)
                {
                    result.Output = earlier + result.Output;
                    result.DurationSeconds = Math.Round(duration, 2);
                    return result;
                }
                var delay = Math.Min(step.RetryDelaySeconds > 0 ? step.RetryDelaySeconds : 60, MaxWaitSeconds);
                var note = $"Attempt {attempt} failed ({result.Error}); retrying in {delay} s";
                earlier.Append(result.Output).AppendLine(note);
                Write(progress, new ProgressEvent { Kind = ProgressKind.Output, Step = index, Text = note });
                var waiting = Stopwatch.StartNew();
                if (!Wait(delay))
                {
                    // Abbruch während der Pause: keinen weiteren Versuch mehr starten.
                    result.Output = earlier.ToString();
                    result.Error = "Abgebrochen";
                    result.DurationSeconds = Math.Round(duration + waiting.Elapsed.TotalSeconds, 2);
                    return result;
                }
                duration += waiting.Elapsed.TotalSeconds;
            }
        }

        private StepResult Dispatch(int index, JobStep step, StreamWriter progress, JobResult job)
        {
            switch (step.Type)
            {
                case StepType.Command:
                case StepType.PowerShell:
                case StepType.Install:
                case StepType.Reboot:
                case StepType.WindowsFeature:
                case StepType.RemoveApp:
                    return RunStep(index, step, progress);
                case StepType.Registry:
                    return RunRegistry(index, step, progress);
                case StepType.Uninstall:
                    return RunUninstall(index, step, progress);
                case StepType.WindowsUpdate:
                    return RunWindowsUpdate(index, step, progress);
                case StepType.InventoryScan:
                    return RunInProcess(index, step, progress, () =>
                    {
                        job.Inventory = InventoryCollector.Collect();
                        return string.Join(Environment.NewLine, job.Inventory.Warnings);
                    });
                case StepType.EventLog:
                    return RunInProcess(index, step, progress, () =>
                    {
                        job.Events = EventLogCollector.Collect(step.EventQuery ?? new EventQuery());
                        return EventLogCollector.Describe(job.Events);
                    });
                case StepType.LogFiles:
                    return RunInProcess(index, step, progress, () =>
                    {
                        var query = step.LogQuery ?? new LogQuery();
                        job.Logs = LogFileStep.Run(query);
                        return LogFileStep.Describe(query, job.Logs);
                    });
                case StepType.FileCopy:
                    return RunInProcess(index, step, progress, () => CopyFiles(step));
                case StepType.Service:
                    return RunInProcess(index, step, progress, () => ControlService(step));
                case StepType.WakeOnLan:
                    return RunInProcess(index, step, progress, () => WakeSender.Send(step.Script));
                case StepType.UninstallAgent:
                    return RunInProcess(index, step, progress, () => AgentInstaller.ScheduleRemoval(job.JobId));
                case StepType.Sleep:
                    return RunInProcess(index, step, progress, () =>
                    {
                        for (var waited = 0; waited < step.Seconds * 10 && !_cancelled; waited++)
                            Thread.Sleep(100);
                        // Zeigt, wo der Job stand, als der Abbruch kam (RunInProcess macht daraus einen gescheiterten Schritt).
                        if (_cancelled)
                            throw new OperationCanceledException("Abgebrochen");
                        return $"{step.Seconds} s gewartet";
                    });
                default:
                    return new StepResult { Index = index, Name = step.Name, Status = StepStatus.Failed, Error = $"Schritt-Typ {step.Type} wird von diesem Runner nicht unterstützt" };
            }
        }

        /// <summary>Registrierungs-Schritt; für den angemeldeten Benutzer wird dessen Struktur unter HKEY_USERS angesprochen.</summary>
        private static StepResult RunRegistry(int index, JobStep step, StreamWriter progress)
        {
            if (step.RunAs != StepRunAs.LoggedOnUser)
                return RunInProcess(index, step, progress, () => RegistryStep.Run(step, null));
            // Vor der Suche nach einer Sitzung: ein Schritt, der nie laufen darf, soll scheitern und nicht "übersprungen" melden.
            if (!RegistryStep.IsUserKey(step))
                return RunInProcess(index, step, progress, () => RegistryStep.Run(step, ""));
            string? userName;
            try
            {
                using (var session = UserSession.Open())
                    userName = session?.UserName;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                return new StepResult { Index = index, Name = step.Name, Status = StepStatus.Failed, Error = ex.Message };
            }
            if (userName == null)
            {
                return new StepResult
                {
                    Index = index, Name = step.Name, Status = StepStatus.Skipped,
                    Output = "Kein Benutzer angemeldet; der Schritt läuft nur im Kontext eines angemeldeten Benutzers.",
                };
            }
            return RunInProcess(index, step, progress, () => $"[Für {userName}] " + RegistryStep.Run(step, userName));
        }

        /// <summary>Schritte ohne Kindprozess; die Rückgabe der Aktion wird zur Ausgabe des Schritts.</summary>
        private static StepResult RunInProcess(int index, JobStep step, StreamWriter progress, Func<string> action)
        {
            var result = new StepResult { Index = index, Name = step.Name };
            var watch = Stopwatch.StartNew();
            try
            {
                result.Output = action();
                result.Status = StepStatus.Succeeded;
                foreach (var line in result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    Write(progress, new ProgressEvent { Kind = ProgressKind.Output, Step = index, Text = line });
            }
            catch (Exception ex)
            {
                result.Status = StepStatus.Failed;
                result.Error = ex.Message;
            }
            result.DurationSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2);
            return result;
        }

        /// <summary>Entfernt den abschließenden Trenner, außer beim Stamm eines Laufwerks: aus "C:\" würde sonst "C:", das aktuelle Verzeichnis dort.</summary>
        internal static string SourceRoot(string path)
        {
            var trimmed = path.TrimEnd('\\');
            return trimmed.Length == 2 && trimmed[1] == ':' && trimmed.Length < path.Length ? trimmed + "\\" : trimmed;
        }

        private string CopyFiles(JobStep step)
        {
            var external = !string.IsNullOrWhiteSpace(step.SourcePath);
            if ((!external && string.IsNullOrWhiteSpace(step.File)) || string.IsNullOrWhiteSpace(step.Destination))
                throw new InvalidDataException("Quelle oder Ziel fehlt");
            // Eine Quelle außerhalb des Pakets (Freigabe oder Pfad auf dem Rechner) liest der Runner mit seinem eigenen Konto.
            var source = external ? SourceRoot(Environment.ExpandEnvironmentVariables(step.SourcePath!.Trim())) : Path.Combine(FilesDir, step.File!);
            var destination = Environment.ExpandEnvironmentVariables(step.Destination!);

            if (File.Exists(source))
            {
                // Endet das Ziel auf einen Trenner oder ist es ein vorhandener Ordner, bleibt der Dateiname erhalten.
                if (destination.EndsWith("\\", StringComparison.Ordinal) || Directory.Exists(destination))
                    destination = Path.Combine(destination, Path.GetFileName(source));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, overwrite: true);
                return $"1 Datei nach {destination} kopiert";
            }
            if (Directory.Exists(source))
            {
                var count = 0;
                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(destination, file.Substring(source.Length).TrimStart('\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: true);
                    count++;
                }
                return $"{count} Dateien nach {destination} kopiert";
            }
            throw new FileNotFoundException(external
                ? $"Quelle {step.SourcePath} nicht gefunden oder nicht lesbar (bei einer Freigabe braucht das Computerkonto des Rechners Leserechte)"
                : $"Paketdatei {step.File} nicht gefunden");
        }

        private static string ControlService(JobStep step)
        {
            if (string.IsNullOrWhiteSpace(step.ServiceName))
                throw new InvalidDataException("Dienstname fehlt");
            var timeout = TimeSpan.FromSeconds(step.TimeoutSeconds > 0 ? step.TimeoutSeconds : 60);
            using (var service = new ServiceController(step.ServiceName))
            {
                if (step.ServiceAction != ServiceAction.Start && service.Status != ServiceControllerStatus.Stopped)
                {
                    service.Stop();
                    service.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
                }
                if (step.ServiceAction != ServiceAction.Stop && service.Status != ServiceControllerStatus.Running)
                {
                    service.Start();
                    service.WaitForStatus(ServiceControllerStatus.Running, timeout);
                }
                service.Refresh();
                return $"Dienst {step.ServiceName}: {service.Status}";
            }
        }

        /// <summary>Deinstalliert alle passenden Programme nacheinander und prüft jeweils, dass der Eintrag danach fehlt.</summary>
        private StepResult RunWindowsUpdate(int index, JobStep step, StreamWriter progress)
        {
            var result = new StepResult { Index = index, Name = step.Name };
            var watch = Stopwatch.StartNew();
            var output = new StringBuilder();
            Action<string> say = line =>
            {
                lock (output)
                    output.AppendLine(line);
                Write(progress, new ProgressEvent { Kind = ProgressKind.Output, Step = index, Text = line });
            };
            var outcome = WindowsUpdateInstaller.Run(step, say, () => _cancelled);
            result.ExitCode = outcome.ExitCode;
            result.Error = outcome.Error;
            result.Status = outcome.Error == null ? StepStatus.Succeeded : StepStatus.Failed;
            lock (output)
                result.Output = output.ToString();
            result.DurationSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2);
            return result;
        }

        private StepResult RunUninstall(int index, JobStep step, StreamWriter progress)
        {
            var result = new StepResult { Index = index, Name = step.Name, Status = StepStatus.Succeeded };
            var watch = Stopwatch.StartNew();
            var output = new StringBuilder();
            Action<string> say = line =>
            {
                output.AppendLine(line);
                Write(progress, new ProgressEvent { Kind = ProgressKind.Output, Step = index, Text = line });
            };
            try
            {
                var entries = Uninstaller.Find(step);
                if (entries.Count == 0)
                    say("Not installed – nothing to do");
                foreach (var entry in entries)
                {
                    say($"Uninstalling {entry.Name} {entry.Version}".TrimEnd());
                    var perUser = entry.UserSid != null;
                    if (perUser)
                    {
                        // Ein nur für einen Benutzer installiertes Programm lässt sich nur in dessen Sitzung entfernen.
                        using (var session = UserSession.Open())
                        {
                            if (session == null || !string.Equals(Uninstaller.Sid(session.UserName), entry.UserSid, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidOperationException($"{entry.Name} is installed for one user only ({entry.UserSid}); it can only be removed while that user is logged on.");
                        }
                    }
                    var command = Uninstaller.Command(entry, step.Arguments);
                    say("> " + command);
                    var codes = step.SuccessCodes != null && step.SuccessCodes.Count > 0 ? step.SuccessCodes
                        // 1605 = Produkt ist nicht (mehr) installiert.
                        : entry.IsMsi ? new List<int> { 0, 3010, 1641, 1605 } : new List<int> { 0, 3010, 1641 };
                    var run = RunStep(index, new JobStep
                    {
                        Name = step.Name, Type = StepType.Command, Script = command, TimeoutSeconds = step.TimeoutSeconds, SuccessCodes = codes,
                        RunAs = perUser ? StepRunAs.LoggedOnUser : StepRunAs.System,
                    }, progress);
                    output.Append(run.Output);
                    result.ExitCode = run.ExitCode;
                    if (run.Status != StepStatus.Succeeded)
                    {
                        result.Status = StepStatus.Failed;
                        result.Error = run.Error ?? run.Output;
                        break;
                    }
                    if (!Uninstaller.WaitUntilGone(entry, 60, () => _cancelled))
                    {
                        result.Status = StepStatus.Failed;
                        result.Error = $"{entry.Name} is still installed although the uninstaller finished with exit code {run.ExitCode}";
                        break;
                    }
                    say($"{entry.Name} removed");
                }
            }
            catch (Exception ex)
            {
                result.Status = StepStatus.Failed;
                result.Error = ex.Message;
            }
            result.Output = output.ToString();
            result.DurationSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2);
            return result;
        }

        private StepResult RunStep(int index, JobStep step, StreamWriter progress)
        {
            if (step.RunAs == StepRunAs.LoggedOnUser && step.Type != StepType.Reboot)
                return RunStepAsUser(index, step, progress);
            if (step.RunAs == StepRunAs.CredentialsUser && step.Type != StepType.Reboot)
                return RunStepAsUser(index, step, progress, credentialsUser: true);

            var result = new StepResult { Index = index, Name = step.Name };
            var watch = Stopwatch.StartNew();
            try
            {
                var startInfo = CreateStartInfo(index, step, userContext: false);
                var output = new StringBuilder();
                using (var process = new Process { StartInfo = startInfo })
                {
                    DataReceivedEventHandler onLine = (_, e) =>
                    {
                        if (e.Data == null)
                            return;
                        lock (_sync)
                        {
                            if (output.Length < MaxOutputChars)
                                output.AppendLine(e.Data);
                            Write(progress, new ProgressEvent { Kind = ProgressKind.Output, Step = index, Text = e.Data });
                        }
                    };
                    process.OutputDataReceived += onLine;
                    process.ErrorDataReceived += onLine;

                    process.Start();
                    lock (_sync)
                        _current = process;
                    process.StandardInput.Close();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    var timeout = step.TimeoutSeconds > 0 ? step.TimeoutSeconds * 1000 : -1;
                    if (!process.WaitForExit(timeout))
                    {
                        KillTree(process);
                        process.WaitForExit(10_000);
                        result.Status = StepStatus.Failed;
                        result.Error = $"Zeitüberschreitung nach {step.TimeoutSeconds} s";
                    }
                    else
                    {
                        // Erst der parameterlose Aufruf wartet, bis auch die Ausgabe vollständig gelesen ist.
                        process.WaitForExit();
                        result.ExitCode = process.ExitCode;
                        var ok = SuccessCodes(step).Contains(process.ExitCode);
                        result.Status = ok ? StepStatus.Succeeded : StepStatus.Failed;
                        if (!ok)
                            result.Error = _cancelled ? "Abgebrochen" : $"Exitcode {process.ExitCode}";
                    }
                    lock (_sync)
                    {
                        _current = null;
                        result.Output = output.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                result.Status = StepStatus.Failed;
                result.Error = ex.Message;
            }
            result.DurationSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2);
            return result;
        }

        /// <summary>
        /// Führt den Schritt in der Sitzung des angemeldeten Benutzers aus; ohne Anmeldung wird er übersprungen.
        /// Mit <paramref name="credentialsUser"/> stattdessen als das Konto der Zugangsdaten, das der Runner selbst anmeldet.
        /// </summary>
        private StepResult RunStepAsUser(int index, JobStep step, StreamWriter progress, bool credentialsUser = false)
        {
            var result = new StepResult { Index = index, Name = step.Name };
            var watch = Stopwatch.StartNew();
            try
            {
                using (var session = credentialsUser ? LogOnCredentialsUser(step) : UserSession.Open())
                {
                    if (session == null)
                    {
                        result.Status = StepStatus.Skipped;
                        result.Output = "Kein Benutzer angemeldet; der Schritt läuft nur im Kontext eines angemeldeten Benutzers.";
                        return result;
                    }

                    var startInfo = CreateStartInfo(index, step, userContext: true);
                    var output = new StringBuilder();
                    Action<string> onLine = line =>
                    {
                        lock (_sync)
                        {
                            if (output.Length < MaxOutputChars)
                                output.AppendLine(line);
                            Write(progress, new ProgressEvent { Kind = ProgressKind.Output, Step = index, Text = line });
                        }
                    };
                    onLine($"[Läuft als {session.UserName}]");
                    if (session.Warning != null)
                        onLine(session.Warning);

                    var timeout = step.TimeoutSeconds > 0 ? step.TimeoutSeconds * 1000 : -1;
                    var exitCode = session.Run(startInfo.FileName, startInfo.Arguments, startInfo.WorkingDirectory, startInfo.StandardOutputEncoding,
                        onLine, timeout, pid => _currentPid = pid);
                    if (exitCode == null)
                    {
                        KillTree(_currentPid);
                        result.Status = StepStatus.Failed;
                        result.Error = $"Zeitüberschreitung nach {step.TimeoutSeconds} s";
                    }
                    else
                    {
                        result.ExitCode = exitCode;
                        var ok = SuccessCodes(step).Contains(exitCode.Value);
                        result.Status = ok ? StepStatus.Succeeded : StepStatus.Failed;
                        if (!ok)
                            result.Error = _cancelled ? "Abgebrochen" : $"Exitcode {exitCode}";
                    }
                    lock (_sync)
                        result.Output = output.ToString();
                }
            }
            catch (Exception ex)
            {
                result.Status = StepStatus.Failed;
                result.Error = ex.Message;
            }
            finally
            {
                _currentPid = 0;
                result.DurationSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2);
            }
            return result;
        }

        private volatile int _currentPid;
        private string? _userDir;
        /// <summary>Benutzer und Passwort je <see cref="JobStep.CredentialId"/>; die Zugangsdaten der Verbindung unter <see cref="ConnectionAccount"/>.</summary>
        private readonly Dictionary<int, (string User, string Password)> _secrets = new Dictionary<int, (string User, string Password)>();
        /// <summary>IDs der Zugangsdaten auf dem Server beginnen bei 1.</summary>
        private const int ConnectionAccount = 0;

        /// <summary>So lange wartet der Runner auf Benutzer und Passwort vom Server.</summary>
        internal static TimeSpan SecretTimeout = TimeSpan.FromSeconds(60);

        private UserSession LogOnCredentialsUser(JobStep step)
        {
            var (user, password) = Secret(step.CredentialId);
            return UserSession.LogOn(user, password);
        }

        /// <summary>
        /// Holt Benutzer und Passwort der Zugangsdaten, einmal je Job und Konto. Der private Schlüssel bleibt im Speicher; im
        /// Job-Verzeichnis stehen nur der öffentliche Schlüssel und die verschlüsselte Antwort, und beide nur kurz.
        /// </summary>
        /// <param name="credentialId">Die Zugangsdaten des Schritts; null = die, mit denen der Server den Rechner erreicht.</param>
        private (string User, string Password) Secret(int? credentialId)
        {
            if (_secrets.TryGetValue(credentialId ?? ConnectionAccount, out var known))
                return known;
            var requestPath = Path.Combine(_jobDir, JobFiles.SecretRequest);
            var answerPath = Path.Combine(_jobDir, JobFiles.SecretAnswer);
            using (var key = new RSACng(JobSecrets.KeySize))
            {
                try
                {
                    File.Delete(answerPath);
                    var temporary = requestPath + ".tmp";
                    var request = JobSecrets.CreateRequest(key);
                    request.CredentialId = credentialId;
                    File.WriteAllText(temporary, JobJson.Serialize(request), new UTF8Encoding(false));
                    File.Delete(requestPath);
                    File.Move(temporary, requestPath);

                    var deadline = DateTime.UtcNow + SecretTimeout;
                    while (!File.Exists(answerPath))
                    {
                        if (_cancelled)
                            throw new InvalidOperationException("Abgebrochen");
                        if (DateTime.UtcNow > deadline)
                            throw new InvalidOperationException(
                                $"Der Server hat Benutzer und Passwort der Zugangsdaten nicht innerhalb von {(int)SecretTimeout.TotalSeconds} s geliefert.");
                        Thread.Sleep(200);
                    }
                    var answer = JobJson.Deserialize<SecretAnswer>(File.ReadAllText(answerPath, Encoding.UTF8))
                                 ?? throw new InvalidDataException("Leere Antwort des Servers");
                    var secret = JobSecrets.Decrypt(key, answer);
                    _secrets[credentialId ?? ConnectionAccount] = secret;
                    return secret;
                }
                catch (CryptographicException)
                {
                    throw new InvalidOperationException("Die Antwort des Servers mit Benutzer und Passwort passt nicht zu diesem Job.");
                }
                finally
                {
                    TryDelete(answerPath);
                    TryDelete(requestPath);
                }
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Das Job-Verzeichnis wird am Ende ohnehin entfernt.
            }
        }

        /// <summary>
        /// Arbeitsordner für Schritte im Benutzerkontext. Das Job-Verzeichnis selbst ist nur für SYSTEM und Administratoren
        /// lesbar; ein normaler Benutzer käme weder an sein Skript noch an die Paketdateien. Unter ProgramData dürfen Benutzer lesen.
        /// </summary>
        private string UserDir()
        {
            if (_userDir != null)
                return _userDir;
            // Eigener Ordner neben (nicht unter) dem Datenverzeichnis des Servers: dessen Rechte sind bewusst auf SYSTEM und Administratoren beschränkt.
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "InventoryRunner", "UserJobs", Path.GetFileName(_jobDir));
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (UnauthorizedAccessException)
            {
                // Läuft der Runner selbst nur mit Benutzerrechten, genügt dessen Temp-Ordner.
                dir = Path.Combine(Path.GetTempPath(), "InventoryRunner", Path.GetFileName(_jobDir));
                Directory.CreateDirectory(dir);
            }
            if (Directory.Exists(FilesDir))
            {
                foreach (var file in Directory.GetFiles(FilesDir, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(dir, JobFiles.FilesFolder, file.Substring(FilesDir.Length).TrimStart('\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: true);
                }
            }
            return _userDir = dir;
        }

        private ProcessStartInfo CreateStartInfo(int index, JobStep step, bool userContext)
        {
            var baseDir = userContext ? UserDir() : _jobDir;
            var filesDir = Path.Combine(baseDir, JobFiles.FilesFolder);
            var system = Environment.SystemDirectory;
            string fileName, arguments;
            switch (step.Type)
            {
                case StepType.Command:
                    fileName = Path.Combine(system, "cmd.exe");
                    arguments = "/d /s /c \"" + step.Script + "\"";
                    break;
                case StepType.PowerShell:
                    var scriptPath = Path.Combine(baseDir, $"step-{index}.ps1");
                    // BOM, damit Windows PowerShell 5.1 Umlaute im Skript korrekt liest.
                    File.WriteAllText(scriptPath, step.Script, new UTF8Encoding(true));
                    fileName = Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
                    arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + scriptPath + "\"";
                    break;
                case StepType.Install:
                    CreateInstallCommand(step, filesDir, out fileName, out arguments);
                    break;
                case StepType.Reboot:
                    fileName = Path.Combine(system, "shutdown.exe");
                    // Nie sofort: das Ergebnis (und beim Agent der Folgeauftrag) muss abgelegt und abgeholt sein, bevor Windows herunterfährt.
                    arguments = $"/r /t {Math.Max(step.Seconds, MinRebootDelaySeconds)} /d p:4:1";
                    if (!string.IsNullOrWhiteSpace(step.Script))
                        arguments += " /c \"" + step.Script.Replace("\"", "'") + "\"";
                    break;
                case StepType.RemoveApp:
                    var removalPath = Path.Combine(baseDir, $"step-{index}.ps1");
                    // Das Skript prüft erst, was das Muster trifft, und entfernt nur bei wenigen, entfernbaren Apps.
                    File.WriteAllText(removalPath, AppNames.RemovalScript(step.AppName ?? "", step.AppKeepProvisioned), new UTF8Encoding(true));
                    fileName = Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
                    arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + removalPath + "\"";
                    break;
                case StepType.WindowsFeature:
                    if (step.FeatureNames == null || step.FeatureNames.Count == 0)
                        throw new InvalidDataException("Kein Feature angegeben");
                    fileName = Path.Combine(system, "dism.exe");
                    arguments = step.FeatureDisable ? "/online /disable-feature" : "/online /enable-feature /all";
                    foreach (var feature in step.FeatureNames)
                    {
                        // Der Name geht in eine Befehlszeile: nur, was ein Feature-Name sein kann.
                        if (!RegistryData.IsFeatureName(feature))
                            throw new InvalidDataException($"\"{feature}\" ist kein gültiger Feature-Name");
                        arguments += " /featurename:" + feature.Trim();
                    }
                    arguments += " /norestart";
                    break;
                default:
                    throw new NotSupportedException($"Schritt-Typ {step.Type} wird von diesem Runner nicht unterstützt");
            }

            var oem = Encoding.GetEncoding((int)GetOEMCP());
            // Aus PDQ importierte Installer starten in ihrem eigenen Ordner (files\p<Paket>\…), damit relative Angaben wie
            // TRANSFORMS=x.mst die Dateien daneben finden; alle anderen Schritte wie bisher im Dateiordner des Auftrags.
            var workingDir = step.Type == StepType.Install && step.StartInFileFolder ? Path.GetDirectoryName(Path.Combine(filesDir, step.File!)) : filesDir;
            return new ProcessStartInfo(fileName, arguments)
            {
                WorkingDirectory = Directory.Exists(workingDir) ? workingDir : Directory.Exists(filesDir) ? filesDir : baseDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = oem,
                StandardErrorEncoding = oem,
            };
        }

        private static void CreateInstallCommand(JobStep step, string filesDir, out string fileName, out string arguments)
        {
            if (string.IsNullOrWhiteSpace(step.File))
                throw new InvalidDataException("Keine Installationsdatei angegeben");
            var file = Path.Combine(filesDir, step.File!);
            if (!File.Exists(file))
                throw new FileNotFoundException($"Paketdatei {step.File} nicht gefunden");

            var system = Environment.SystemDirectory;
            var extra = string.IsNullOrWhiteSpace(step.Arguments) ? "" : " " + step.Arguments!.Trim();
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".msi":
                    fileName = Path.Combine(system, "msiexec.exe");
                    arguments = $"/i \"{file}\" /qn /norestart{extra}";
                    break;
                case ".msp":
                    fileName = Path.Combine(system, "msiexec.exe");
                    arguments = $"/p \"{file}\" /qn /norestart{extra}";
                    break;
                case ".msu":
                    fileName = Path.Combine(system, "wusa.exe");
                    arguments = $"\"{file}\" /quiet /norestart{extra}";
                    break;
                case ".cmd":
                case ".bat":
                    fileName = Path.Combine(system, "cmd.exe");
                    arguments = $"/d /s /c \"\"{file}\"{extra}\"";
                    break;
                case ".ps1":
                    fileName = Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
                    arguments = $"-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\"{extra}";
                    break;
                default:
                    fileName = file;
                    arguments = extra.TrimStart();
                    break;
            }
        }

        private static List<int> SuccessCodes(JobStep step)
        {
            if (step.SuccessCodes != null && step.SuccessCodes.Count > 0)
                return step.SuccessCodes;
            // 3010 = Neustart erforderlich, 1641 = Neustart eingeleitet: beides erfolgreiche Installationen.
            return step.Type == StepType.Install || step.Type == StepType.WindowsFeature ? new List<int> { 0, 3010, 1641 } : new List<int> { 0 };
        }

        private static void Write(StreamWriter progress, ProgressEvent e)
        {
            lock (progress)
            {
                progress.WriteLine(JobJson.Serialize(e));
                progress.Flush();
            }
        }

        private void WriteResult(JobResult result)
        {
            // Erst temporär schreiben und dann umbenennen: der Server darf nie eine halbe Datei sehen.
            var path = Path.Combine(_jobDir, JobFiles.Result);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JobJson.Serialize(result, indented: true), new UTF8Encoding(false));
            if (File.Exists(path))
                File.Delete(path);
            File.Move(temp, path);
        }

        private static void KillTree(Process process)
        {
            try
            {
                KillTree(process.Id);
            }
            catch (Exception)
            {
                try { process.Kill(); } catch (Exception) { /* Prozess ist bereits beendet */ }
            }
        }

        private static void KillTree(int processId)
        {
            if (processId == 0)
                return;
            // .NET Framework kennt kein Kill(entireProcessTree).
            using (var kill = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), $"/T /F /PID {processId}")
                   {
                       UseShellExecute = false,
                       CreateNoWindow = true,
                   }))
            {
                kill?.WaitForExit(10_000);
            }
        }

        /// <summary>Startzeit des Betriebssystems aus der Laufzeit seit dem Start; wrapfrei (64 Bit).</summary>
        /// <summary>Kürzeste Wartezeit vor dem Neustart, auch wenn der Schritt 0 Sekunden nennt.</summary>
        internal const int MinRebootDelaySeconds = 15;

        internal static DateTime BootTimeUtc() => DateTime.UtcNow - TimeSpan.FromMilliseconds(GetTickCount64());

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        [DllImport("kernel32.dll")]
        private static extern uint GetOEMCP();
    }
}
