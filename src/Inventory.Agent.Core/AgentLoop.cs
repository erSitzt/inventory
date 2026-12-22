using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Inventory.Contracts;

namespace Inventory.Agent
{
    /// <summary>
    /// Dauerbetrieb als Agent: meldet sich einmalig beim Server an, fragt dann fortlaufend nach Jobs,
    /// führt sie über die <see cref="IAgentPlatform"/> aus (unter Windows mit demselben Runner wie im agentenlosen Betrieb) und
    /// liefert Fortschritt und Ergebnis.
    /// </summary>
    public sealed class AgentLoop
    {
        /// <summary>So lange wartet der Agent nach einem Fehlschlag, ehe er es wieder versucht (Tests kürzer).</summary>
        public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(30);

        private readonly IAgentPlatform _platform;
        private readonly HttpMessageHandler? _handler;
        private readonly string _baseDir;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly string _version;
        /// <summary>Neu, wenn die Verbindung scheitert oder die Adresse wechselt; laufende Jobs nehmen bei jeder Meldung die aktuelle.</summary>
        private volatile HttpClient _http = null!;
        /// <summary>
        /// Die Jobs vom Server, an denen der Agent gerade arbeitet: höchstens ein schwerer und ein leichter (<see cref="AgentLanes"/>),
        /// jeder auf einem eigenen Thread. Ein Scan oder das Lesen eines Protokolls wartet so nicht, bis eine lange Installation fertig ist.
        /// </summary>
        private readonly List<RunningJob> _jobs = new List<RunningJob>();
        /// <summary>Die Threads der Jobs, bis ihr Ergebnis abgelegt ist: Beim Beenden wartet <see cref="Run"/> auf sie.</summary>
        private readonly List<Thread> _threads = new List<Thread>();
        private readonly object _jobLock = new object();
        /// <summary>Ein Job ist zu Ende: Die Abfrage-Schleife wartet darauf, solange beide Spuren belegt sind.</summary>
        private readonly AutoResetEvent _laneFreed = new AutoResetEvent(false);
        /// <summary>Ergebnisse meldet immer nur einer: sonst ginge dasselbe zweimal an den Server.</summary>
        private readonly object _deliverLock = new object();
        /// <summary>
        /// Der Agent entfernt sich gerade selbst: keine Jobs mehr abfragen (der Server hat den Schlüssel dann schon verworfen,
        /// eine Abfrage führte zur erneuten Anmeldung), nur noch abgelegte Ergebnisse abliefern.
        /// </summary>
        private volatile bool _removing;
        private DateTime _removingSince;
        /// <summary>
        /// Ist der Agent so lange nach dem Entfernen-Auftrag noch da, ist das Entfernen gescheitert: er arbeitet weiter und meldet
        /// sich (mit verworfenem Schlüssel) neu an, statt unbemerkt stillzustehen.
        /// </summary>
        private static readonly TimeSpan RemovalLimit = TimeSpan.FromMinutes(10);
        /// <summary>
        /// Ein Job hat den Neustart angestoßen: Bis dahin (Wartezeit des Schritts plus <see cref="RestartGrace"/>) keine Jobs mehr
        /// abfragen, der Neustart bräche sie ab. Kommt er nicht (abgebrochen), arbeitet der Agent danach weiter. Ticks in UTC.
        /// </summary>
        private long _restartingUntil;
        private static readonly TimeSpan RestartGrace = TimeSpan.FromMinutes(5);
        /// <summary>Ein abgeholter Job, der noch auf eine freie Spur wartet (nur mit einem Server, der die Spuren nicht kennt).</summary>
        private RunningJob? _waiting;
        /// <summary>
        /// Die Jobs, die der Agent angenommen hat, bis ihr Ergebnis abgelegt ist (<see cref="AgentPollRequest.Holds"/>, mit den
        /// abgelegten): Fehlt ein Job dort, stellt der Server ihn wieder ein. Länger als <see cref="_jobs"/>, das die Spur schon
        /// freigibt, ehe das Ergebnis liegt.
        /// </summary>
        private readonly HashSet<string> _held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// So oft hintereinander darf die HTTPS-Adresse scheitern, dann versucht der Agent es mit der Adresse aus der Installation
        /// (und nach weiteren Fehlschlägen wieder mit HTTPS). So bleibt er erreichbar, wenn sich Port oder Zertifikat ändern.
        /// </summary>
        public const int FailuresBeforeFallback = 3;
        /// <summary>Eine angebotene HTTPS-Adresse, die nicht ging, prüft der Agent erst nach dieser Zeit wieder.</summary>
        private static readonly TimeSpan ProbeInterval = TimeSpan.FromHours(1);
        private int _failures;
        private AgentConfig _config = null!;
        private string _baseUrl = "";
        private string _key = "";
        private string? _probedUrl;
        private DateTime _probedUtc;
        /// <summary>
        /// Ohne Server (ein Notebook unterwegs) scheitert jeder Versuch gleich: dieselbe Meldung steht nur einmal je Stunde im
        /// Protokoll, sonst bestünde es nach Wochen nur noch aus ihr.
        /// </summary>
        private static readonly TimeSpan RepeatedErrorInterval = TimeSpan.FromHours(1);
        private string? _lastError;
        private DateTime _lastErrorLogged;

        /// <param name="handler">Nur für Tests: statt einer echten Verbindung zum Server.</param>
        public AgentLoop(IAgentPlatform platform, HttpMessageHandler? handler = null)
        {
            _platform = platform;
            _handler = handler;
            _baseDir = platform.Directory;
            _version = platform.Version;
        }

        public void Stop()
        {
            _stop.Cancel();
            List<IAgentJob> running;
            lock (_jobLock)
            {
                running = _jobs.Where(j => j.Executor != null).Select(j => j.Executor!).ToList();
                // Ein Job, der noch auf seine Spur wartet, beginnt nicht mehr (Start sieht es sofort).
                Monitor.PulseAll(_jobLock);
            }
            foreach (var job in running)
                job.Cancel();
        }

        public void Run()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            RemoveReplacedFiles();
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    var config = JobJson.Deserialize<AgentConfig>(File.ReadAllText(Path.Combine(_baseDir, AgentProtocol.ConfigFile), Encoding.UTF8))
                                 ?? throw new InvalidDataException("agent.json ist leer");
                    _config = config;
                    _baseUrl = ChooseUrl(config, _failures);
                    if (OnlyAsks(config, _baseUrl))
                    {
                        // Seit der Agent HTTPS kennt, geht sein Schlüssel nicht mehr unverschlüsselt hinaus: Unter der installierten
                        // Adresse kann außerhalb des Firmennetzes (VPN noch nicht verbunden) jemand anderes antworten.
                        if (!AskForHttpsAddress(config))
                            throw new InvalidOperationException($"{config.SecureUrl!.Trim().TrimEnd('/')} nicht erreichbar");
                        continue;
                    }
                    // Der Server hält die Anfrage offen, bis ein Job da ist; das Zeitlimit muss darüber liegen.
                    var http = _handler == null ? new HttpClient(AgentTls.Handler(config.CertificatePins)) : new HttpClient(_handler, disposeHandler: false);
                    http.BaseAddress = new Uri(_baseUrl + "/");
                    http.Timeout = TimeSpan.FromMinutes(2);
                    _key = GetOrCreateKey(config, http);
                    http.DefaultRequestHeaders.Add(AgentProtocol.KeyHeader, _key);
                    var old = _http;
                    _http = http;
                    // Ein laufender Job meldet sich womöglich gerade über die alte Verbindung: dann bleibt sie offen.
                    if (!Busy())
                        old?.Dispose();
                    // Vor der ersten Abfrage: eine Fortsetzung nach dem Neustart braucht den Server nicht. Der Schlüssel liegt
                    // dann schon vor (ohne Anmeldung gibt es keinen Job und damit nichts fortzusetzen).
                    ContinueAfterRestart();
                    PollUntilStopped();
                }
                catch (Exception ex) when (!_stop.IsCancellationRequested)
                {
                    _failures++;
                    var error = Describe(ex);
                    if (error != _lastError || DateTime.UtcNow - _lastErrorLogged >= RepeatedErrorInterval)
                    {
                        Log("Fehler: " + error);
                        _lastError = error;
                        _lastErrorLogged = DateTime.UtcNow;
                    }
                    _stop.Token.WaitHandle.WaitOne(RetryDelay);
                }
                catch (Exception) when (_stop.IsCancellationRequested)
                {
                    // Beim Beenden bricht die laufende Abfrage ab; das ist kein Fehler.
                }
            }
            // Die laufenden Jobs sind abgebrochen; ihr Ergebnis wird noch abgelegt, ehe der Dienst endet.
            Thread[] threads;
            lock (_jobLock)
                threads = _threads.ToArray();
            foreach (var thread in threads)
                thread.Join();
        }

        private bool Busy()
        {
            lock (_jobLock)
                return _jobs.Count > 0;
        }

        /// <summary>
        /// Welche Jobs der Agent noch nimmt (<see cref="AgentPollRequest.Accepts"/>); null, wenn beide Spuren belegt sind. Dazu, aus
        /// demselben Stand, die Jobs, an denen er arbeitet (<see cref="AgentPollRequest.Running"/>).
        /// </summary>
        private string? Accepts(out List<string> running)
        {
            lock (_jobLock)
            {
                running = _jobs.Select(j => j.Id).ToList();
                var heavy = _jobs.Any(j => !j.Light);
                var light = _jobs.Any(j => j.Light);
                // Ein Job, der Agent oder Rechner beendet, läuft allein.
                return heavy && light || _jobs.Any(j => j.Exclusive) ? null : heavy ? AgentLanes.Light : light ? AgentLanes.Heavy : AgentLanes.Any;
            }
        }

        private string GetOrCreateKey(AgentConfig config, HttpClient http)
        {
            var keyPath = Path.Combine(_baseDir, AgentProtocol.KeyFile);
            if (File.Exists(keyPath))
                return File.ReadAllText(keyPath).Trim();

            var request = new AgentEnrollRequest { EnrollmentToken = config.EnrollmentToken, HostName = _platform.HostName, DnsName = _platform.DnsName(), Version = _version };
            _platform.Describe(request);
            using (var response = http.PostAsync(AgentProtocol.EnrollPath, Json(request)).GetAwaiter().GetResult())
            {
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Anmeldung am Server abgelehnt ({(int)response.StatusCode})");
                var key = JobJson.Deserialize<AgentEnrollResponse>(response.Content.ReadAsStringAsync().GetAwaiter().GetResult())!.AgentKey;
                File.WriteAllText(keyPath, key);
                Log("Am Server angemeldet.");
                return key;
            }
        }

        private void PollUntilStopped()
        {
            while (!_stop.IsCancellationRequested)
            {
                if (_removing && DateTime.UtcNow - _removingSince > RemovalLimit && !HasPending())
                {
                    Log("Das Entfernen ist nicht geschehen; arbeite weiter.");
                    _removing = false;
                }
                if (_removing || DateTime.UtcNow.Ticks < Interlocked.Read(ref _restartingUntil))
                {
                    DeliverPending();
                    _stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
                    continue;
                }
                var accepts = Accepts(out var running);
                if (accepts == null)
                {
                    // Beide Spuren belegt: erst wieder fragen, wenn eine frei wird. Abgelegte Ergebnisse gehen derweil an den Server.
                    WaitHandle.WaitAny(new[] { _stop.Token.WaitHandle, _laneFreed }, TimeSpan.FromSeconds(30));
                    DeliverPending();
                    continue;
                }
                // Fortsetzen, das Update und der Wechsel der Adresse nur, wenn kein Job läuft. Nach einem Job kehrt die Abfrage
                // zurück, sobald sein Ergebnis angekommen ist: der Wechsel folgt dann gleich.
                var idle = accepts == AgentLanes.Any;
                if (idle && _offer != null && SwitchToOfferedAddress(_offer))
                    return;
                if (idle)
                    ContinueAfterRestart();
                DeliverPending();
                var poll = new AgentPollRequest
                {
                    Version = _version, RunnerHash = InstalledHash(), Runtime = _platform.Runtime, Accepts = accepts, Running = running.Count > 0 ? running : null,
                    Holds = Holds(),
                };
                using (var response = _http.PostAsync(AgentProtocol.PollPath, Json(poll), _stop.Token).GetAwaiter().GetResult())
                {
                    if (response.StatusCode == HttpStatusCode.NoContent)
                    {
                        _failures = AfterSuccess(_failures);
                        _lastError = null;
                        _offer = Offered(response);
                        continue;
                    }
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        // Der Server kennt den Schlüssel nicht mehr (Rechner dort gelöscht): neu anmelden.
                        File.Delete(Path.Combine(_baseDir, AgentProtocol.KeyFile));
                        throw new InvalidOperationException("Schlüssel vom Server abgelehnt, melde neu an");
                    }
                    response.EnsureSuccessStatusCode();
                    _failures = AfterSuccess(_failures);
                    _lastError = null;
                    _offer = Offered(response);
                    var offer = JobJson.Deserialize<AgentJobOffer>(response.Content.ReadAsStringAsync().GetAwaiter().GetResult())!;
                    // Der Server bietet ein Update nur an, wenn nichts läuft; sonst kommt es mit einer späteren Abfrage wieder.
                    if (offer.Update != null)
                    {
                        if (idle)
                            ApplyUpdate(offer.Update);
                    }
                    else
                        Start(offer);
                }
            }
        }

        private string InstalledHash()
        {
            var path = Path.Combine(_baseDir, AgentProtocol.VersionFile);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
        }

        /// <summary>
        /// Tauscht die eigenen Programmdateien aus. Laufende Dateien lassen sich unter Windows nicht überschreiben,
        /// aber umbenennen: die alte wird zu *.old, die neue nimmt ihren Platz ein. Danach beendet sich der Prozess
        /// mit Fehlercode, woraufhin die Wiederherstellung des Dienstes (unter macOS launchd) ihn mit den neuen Dateien neu startet.
        /// </summary>
        private void ApplyUpdate(AgentUpdateOffer update)
        {
            Log($"Aktualisiere auf {update.Hash} ...");
            var staging = Path.Combine(_baseDir, "update");
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);

            // Erst alles herunterladen: bricht die Verbindung ab, bleibt die laufende Installation unberührt.
            for (var i = 0; i < update.Files.Count; i++)
            {
                var name = Path.GetFileName(update.Files[i]);
                Download($"{AgentProtocol.UpdatePath}/{i}?{AgentProtocol.RuntimeQuery}={_platform.Runtime}", Path.Combine(staging, name), _stop.Token);
                _platform.PrepareUpdatedFile(Path.Combine(staging, name));
            }

            foreach (var source in Directory.GetFiles(staging))
            {
                var target = Path.Combine(_baseDir, Path.GetFileName(source));
                if (File.Exists(target))
                {
                    var old = target + OldSuffix;
                    if (File.Exists(old))
                        File.Delete(old);
                    File.Move(target, old);
                }
                File.Move(source, target);
            }
            Directory.Delete(staging, true);
            File.WriteAllText(Path.Combine(_baseDir, AgentProtocol.VersionFile), update.Hash);
            Log("Aktualisiert, starte neu.");
            Environment.Exit(RestartExitCode);
        }

        /// <summary>Kommt beim Herunterladen so lange nichts mehr an, gilt die Verbindung als tot (Tests kürzer).</summary>
        public TimeSpan DownloadStall { get; set; } = TimeSpan.FromSeconds(60);
        /// <summary>So lange nach den letzten empfangenen Daten versucht der Agent, einen Download fortzusetzen; danach scheitert er.</summary>
        public TimeSpan DownloadPatience { get; set; } = TimeSpan.FromMinutes(10);

        /// <summary>
        /// Lädt eine Datei vom Server. Fällt etwa das VPN mitten darin aus, meldet das niemand: Die Verbindung schweigt nur, und
        /// ohne Frist wartete der Agent für immer. Nach <see cref="DownloadStall"/> fragt er deshalb neu, ab dem Byte, bis zu dem
        /// die Datei schon da ist.
        /// </summary>
        /// <exception cref="HttpRequestException">Der Server lehnt ab, oder innerhalb von <see cref="DownloadPatience"/> kam nichts mehr an.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> wurde ausgelöst.</exception>
        private void Download(string url, string target, CancellationToken cancel)
        {
            using (var file = File.Create(target))
            {
                DateTimeOffset? version = null;
                var received = DateTime.UtcNow;
                while (true)
                {
                    var before = file.Position;
                    var failure = TryDownload(url, file, ref version, cancel);
                    if (failure == null)
                        return;
                    cancel.ThrowIfCancellationRequested();
                    if (file.Position > before)
                        received = DateTime.UtcNow;
                    else if (DateTime.UtcNow - received > DownloadPatience)
                        throw new HttpRequestException("Download abgebrochen: " + failure.Message, failure);
                    Log($"Download unterbrochen bei {file.Position} Bytes ({Describe(failure)}), setze fort.");
                    if (cancel.WaitHandle.WaitOne(RetryDelay))
                        cancel.ThrowIfCancellationRequested();
                }
            }
        }

        /// <summary>Ein Versuch, die Datei ab ihrer jetzigen Länge zu Ende zu laden; null = vollständig, sonst weshalb er abbrach.</summary>
        /// <param name="version">Stand der Datei auf dem Server; hat er sich inzwischen geändert, schickt der Server sie ganz.</param>
        private Exception? TryDownload(string url, FileStream file, ref DateTimeOffset? version, CancellationToken cancel)
        {
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    // Ohne bekannten Stand ließe sich nicht erkennen, ob der Rest noch zum Anfang passt: dann von vorn.
                    if (file.Position > 0 && version is DateTimeOffset known)
                    {
                        request.Headers.Range = new RangeHeaderValue(file.Position, null);
                        request.Headers.IfRange = new RangeConditionHeaderValue(known);
                    }
                    using (var response = _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).GetAwaiter().GetResult())
                    {
                        var status = (int)response.StatusCode;
                        if (status >= 500 || status == 408 || status == 429)
                            return new HttpRequestException($"HTTP {status}");
                        // Schon alles da, nur das Ende der Antwort fehlte: Hinter dem letzten Byte gibt es nichts mehr.
                        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && response.Content.Headers.ContentRange?.Length == file.Position)
                            return null;
                        if (!response.IsSuccessStatusCode)
                            throw new DownloadRefusedException($"HTTP {status}");
                        if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != file.Position)
                        {
                            if (response.StatusCode == HttpStatusCode.PartialContent)
                                throw new DownloadRefusedException("Unerwarteter Teil der Datei");
                            file.SetLength(0);
                        }
                        version = response.Content.Headers.LastModified;
                        var expected = file.Position + response.Content.Headers.ContentLength;
                        using (var source = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                        {
                            var buffer = new byte[81920];
                            int count;
                            while ((count = Read(source, buffer, cancel)) > 0)
                                Write(file, buffer, count);
                        }
                        return expected is long length && file.Position != length ? new IOException("Verbindung zu früh beendet") : null;
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                return ex;
            }
        }

        /// <summary>
        /// Liest mit Frist. Das Lesen selbst lässt sich nicht überall abbrechen (.NET Framework): Der Aufrufer schließt die
        /// Antwort, und das beendet auch den verlassenen Lesevorgang.
        /// </summary>
        private int Read(Stream source, byte[] buffer, CancellationToken cancel)
        {
            var read = source.ReadAsync(buffer, 0, buffer.Length, cancel);
            if (Task.WaitAny(new Task[] { read }, (int)DownloadStall.TotalMilliseconds, cancel) < 0)
            {
                _ = read.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                throw new IOException($"seit {DownloadStall.TotalSeconds:0} s keine Daten");
            }
            return read.GetAwaiter().GetResult();
        }

        /// <summary>Ein Fehler beim Schreiben (Platte voll) ist keiner der Verbindung: nicht wiederholen.</summary>
        private static void Write(FileStream file, byte[] buffer, int count)
        {
            try
            {
                file.Write(buffer, 0, count);
            }
            catch (IOException ex)
            {
                throw new DownloadRefusedException(ex.Message, ex);
            }
        }

        /// <summary>Ein neuer Versuch hülfe nicht: Der Server gibt die Datei nicht heraus, oder sie lässt sich nicht ablegen.</summary>
        private sealed class DownloadRefusedException : Exception
        {
            public DownloadRefusedException(string message, Exception? inner = null) : base(message, inner) { }
        }

        private const string OldSuffix = ".old";
        /// <summary>Ungleich 0, damit der Dienststeuerungs-Manager das Ende als Fehler wertet und den Dienst neu startet.</summary>
        private const int RestartExitCode = 3;

        /// <summary>Räumt die beim letzten Update umbenannten Dateien weg; jetzt hält sie kein Prozess mehr offen.</summary>
        private void RemoveReplacedFiles()
        {
            foreach (var old in Directory.GetFiles(_baseDir, "*" + OldSuffix))
            {
                try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>
        /// Ein Job vom Server, an dem der Agent arbeitet: mit eigenem Abbruch (<see cref="AgentProtocol.CancelHeader"/>, gilt schon
        /// beim Herunterladen der Paketdateien), eigenem Fortschritt und eigener Rückfrage nach Zugangsdaten.
        /// </summary>
        private sealed class RunningJob
        {
            public RunningJob(string id, string dir, bool light, bool exclusive, CancellationTokenSource cancel)
            {
                Id = id;
                Dir = dir;
                Light = light;
                Exclusive = exclusive;
                Cancel = cancel;
            }

            public string Id { get; }
            public string Dir { get; }
            public bool Light { get; }
            /// <summary>Beendet Agent oder Rechner: läuft allein (<see cref="AgentLanes.IsExclusive"/>).</summary>
            public bool Exclusive { get; }
            public CancellationTokenSource Cancel { get; }
            /// <summary>Unter der Sperre der Jobs: vom Server abgebrochen, und der Schritt, der gerade läuft.</summary>
            public bool Cancelled { get; set; }
            public IAgentJob? Executor { get; set; }

            public readonly object ProgressLock = new object();
            public long ProgressOffset;
            public DateTime ProgressSentUtc = DateTime.MinValue;
            /// <summary>Die zuletzt behandelte Anfrage: Sie liegt noch da, bis der Runner die Antwort gelesen hat.</summary>
            public readonly object SecretLock = new object();
            public string? SecretRequest;
        }

        /// <summary>
        /// Startet den Job auf einem eigenen Thread. Der Server schickt nur Jobs für eine freie Spur (<see cref="AgentPollRequest.Accepts"/>);
        /// käme doch einer für eine belegte (ein Server, der die Spuren nicht kennt), wartet er hier, bis sie frei ist. Ein Job, der
        /// Agent oder Rechner beendet (<see cref="AgentLanes.IsExclusive"/>), wartet, bis auch die andere Spur frei ist.
        /// </summary>
        private void Start(AgentJobOffer offer)
        {
            var jobId = offer.Manifest.JobId;
            lock (_jobLock)
                _held.Add(jobId);
            var job = new RunningJob(jobId, Path.Combine(_baseDir, JobFiles.JobsFolder, jobId), AgentLanes.IsLight(offer.Manifest),
                AgentLanes.IsExclusive(offer.Manifest), CancellationTokenSource.CreateLinkedTokenSource(_stop.Token));
            while (true)
            {
                lock (_jobLock)
                {
                    // Vom Server abgebrochen oder der Agent endet: Er beginnt nicht, sein Ergebnis sagt es (beim Beenden geht es mit dem
                    // nächsten Start an den Server, wie das der laufenden Jobs).
                    if (job.Cancelled || _stop.IsCancellationRequested)
                    {
                        _waiting = null;
                        break;
                    }
                    if (!_jobs.Any(j => j.Light == job.Light || job.Exclusive || j.Exclusive))
                    {
                        _waiting = null;
                        _jobs.Add(job);
                        var thread = new Thread(() => RunJob(job, offer)) { IsBackground = true, Name = "Job " + jobId };
                        _threads.Add(thread);
                        thread.Start();
                        return;
                    }
                    _waiting = job;
                    Monitor.Wait(_jobLock, TimeSpan.FromSeconds(1));
                }
                // Auch beim Warten ein Lebenszeichen: Der Server hält den Job für abgeholt, andere warten so auf ihn, und ein Abbruch
                // erreicht ihn, bevor er beginnt.
                SendProgress(job);
            }
            Log($"Job {jobId} wurde abgebrochen, bevor er begann.");
            Finish(jobId, job.Dir, offer.Manifest, JobResult.Failed(jobId, "Abgebrochen"), 0);
            Release(jobId);
            job.Cancel.Dispose();
        }

        private void RunJob(RunningJob job, AgentJobOffer offer)
        {
            try
            {
                Finish(job.Id, job.Dir, offer.Manifest, Execute(job, offer), 0);
                Release(job.Id);
            }
            catch (Exception ex)
            {
                // Das Ergebnis ließ sich nicht ablegen: Der Server wartet bis zur Frist und meldet dann, dass keines kam. Der Job
                // bleibt festgehalten, sonst stellte ihn der Server wieder ein und er liefe ein zweites Mal.
                Log($"Job {job.Id}: " + Describe(ex));
            }
            finally
            {
                lock (_jobLock)
                    _threads.Remove(Thread.CurrentThread);
            }
        }

        private JobResult Execute(RunningJob job, AgentJobOffer offer)
        {
            var cancel = job.Cancel;
            try
            {
                Directory.CreateDirectory(job.Dir);
                // Schon während des Herunterladens: ein großes Paket über eine langsame Leitung braucht Minuten, und der Server
                // soll auch dann wissen, dass der Agent an diesem Job arbeitet (und ihm einen Abbruch mitteilen können).
                JobResult result;
                using (var pump = new Timer(_ =>
                       {
                           AnswerSecret(job);
                           SendProgress(job);
                       }, null, 1000, 1000))
                {
                    for (var i = 0; i < offer.Files.Count; i++)
                    {
                        var target = Path.Combine(job.Dir, JobFiles.FilesFolder, offer.Files[i]);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        Download($"{AgentProtocol.JobsPath}/{job.Id}/files/{i}", target, cancel.Token);
                    }
                    File.WriteAllText(Path.Combine(job.Dir, JobFiles.Manifest), JobJson.Serialize(offer.Manifest), new UTF8Encoding(false));

                    var executor = _platform.CreateJob(job.Dir);
                    lock (_jobLock)
                    {
                        // Abgebrochen (vom Server oder weil der Agent endet), bevor der erste Schritt begann: er beginnt nicht.
                        cancel.Token.ThrowIfCancellationRequested();
                        job.Executor = executor;
                    }
                    result = executor.Run();
                    pump.Change(Timeout.Infinite, Timeout.Infinite);
                }
                SendProgress(job);
                // Vor dem Freigeben der Spur (finally): Die Abfrage-Schleife sieht beides schon, wenn sie wieder fragen könnte.
                ExpectRestart(offer.Manifest, result);
                if (result.Success && offer.Manifest.Steps.Any(s => s.Type == StepType.UninstallAgent))
                {
                    Log("Wird entfernt; frage keine Jobs mehr ab.");
                    _removingSince = DateTime.UtcNow;
                    _removing = true;
                }
                return result;
            }
            catch (OperationCanceledException) when (CancelledByServer(job))
            {
                return JobResult.Failed(job.Id, "Abgebrochen");
            }
            catch (Exception ex)
            {
                return JobResult.Failed(job.Id, "Agent: " + ex.Message);
            }
            finally
            {
                // Die Spur ist frei, ehe das Ergebnis an den Server geht: Seine Antwort weckt die Abfrage, und die fragt dann schon mit ihr.
                lock (_jobLock)
                {
                    _jobs.Remove(job);
                    Monitor.PulseAll(_jobLock);
                }
                cancel.Dispose();
                _laneFreed.Set();
            }
        }

        /// <summary>Hat der Job einen Neustart angestoßen, fragt der Agent bis dahin keine Jobs mehr ab.</summary>
        private void ExpectRestart(JobManifest manifest, JobResult result)
        {
            var reboot = result.Steps.Where(s => s.Status == StepStatus.Succeeded && s.Index >= 0 && s.Index < manifest.Steps.Count
                                                 && manifest.Steps[s.Index].Type == StepType.Reboot)
                .Select(s => (int?)manifest.Steps[s.Index].Seconds).FirstOrDefault();
            if (reboot is int seconds)
            {
                Log("Neustart steht bevor; frage bis dahin keine Jobs mehr ab.");
                Interlocked.Exchange(ref _restartingUntil, (DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(seconds, 0)) + RestartGrace).Ticks);
            }
        }

        /// <summary>Das Ergebnis des Jobs liegt ab (oder ist schon beim Server): Er zählt jetzt über die Ablage.</summary>
        private void Release(string jobId)
        {
            lock (_jobLock)
                _held.Remove(jobId);
        }

        /// <summary>
        /// Die Jobs, die der Agent hat (<see cref="AgentPollRequest.Holds"/>): angenommene, deren Ergebnis noch nicht abgelegt ist,
        /// und abgelegte, die noch nicht beim Server sind. In dieser Reihenfolge gelesen: Ein Job, der dazwischen freigegeben wird,
        /// liegt dann schon in der Ablage.
        /// </summary>
        private List<string> Holds()
        {
            List<string> held;
            lock (_jobLock)
                held = _held.ToList();
            if (Directory.Exists(PendingDir))
                held.AddRange(Directory.GetFiles(PendingDir, "*.json").Select(path => ParsePendingName(path).JobId));
            return held.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private bool CancelledByServer(RunningJob job)
        {
            lock (_jobLock)
                return job.Cancelled;
        }

        /// <summary>
        /// Der Server hat den Job abgebrochen: das Herunterladen endet, der laufende Schritt wird abgebrochen, die übrigen
        /// übersprungen. Das Ergebnis geht wie sonst an den Server und zeigt, wie weit der Job kam. Ein anderer Job, der daneben
        /// läuft, läuft weiter.
        /// </summary>
        private void CancelJob(string jobId)
        {
            IAgentJob? running;
            lock (_jobLock)
            {
                var job = _jobs.FirstOrDefault(j => j.Id == jobId) ?? (_waiting is { } waiting && waiting.Id == jobId ? waiting : null);
                if (job == null || job.Cancelled)
                    return;
                job.Cancelled = true;
                job.Cancel.Cancel();
                running = job.Executor;
            }
            Log($"Job {jobId} wurde auf dem Server abgebrochen.");
            // Außerhalb der Sperre: das Beenden eines Prozessbaums kann Sekunden dauern.
            running?.Cancel();
        }

        /// <summary>
        /// Legt das Ergebnis ab und meldet es. Steht nach einem Neustart noch etwas aus, bleibt das Job-Verzeichnis mit einem
        /// Folgeauftrag liegen: <see cref="ContinueAfterRestart"/> setzt dort fort, sobald der Rechner neu gestartet ist.
        /// </summary>
        /// <param name="sequence">0 = Ergebnis des Jobs selbst, 1, 2 … = Ergebnisse der Fortsetzungen nach je einem Neustart.</param>
        private void Finish(string jobId, string jobDir, JobManifest manifest, JobResult result, int sequence)
        {
            Queue(jobId, result, sequence, resumes: result.Success && result.ResumeFromStep != null && !_stop.IsCancellationRequested);
            Advance(jobId, jobDir, manifest, result, sequence);
            DeliverPending();
        }

        /// <summary>
        /// Erst das Ergebnis ablegen, dann den Folgeauftrag: so läuft keine Fortsetzung, deren Vorgänger nicht zur Meldung
        /// bereitliegt. Bricht der Agent dazwischen ab, wartet der Server vergeblich und gibt nach der Frist mit einer Meldung auf.
        /// </summary>
        private void Queue(string jobId, JobResult result, int sequence, bool resumes)
        {
            // Scheitert der Runner, bevor er das Manifest gelesen hat, fehlt dem Ergebnis die Kennung des Jobs.
            if (string.IsNullOrEmpty(result.JobId))
                result.JobId = jobId;
            result.Sequence = sequence;
            result.ResumesLocally = resumes;
            Directory.CreateDirectory(PendingDir);
            WriteAtomically(PendingPath(jobId, sequence), JobJson.Serialize(result));
        }

        /// <summary>Nach dem Ablegen: den nächsten Folgeauftrag hinterlegen oder das Job-Verzeichnis aufräumen.</summary>
        private void Advance(string jobId, string jobDir, JobManifest manifest, JobResult result, int sequence)
        {
            if (result.ResumesLocally && result.ResumeFromStep is int next)
            {
                try
                {
                    var state = new ResumeState { Manifest = manifest.ContinueFrom(next, result.BootTimeUtc), Sequence = sequence + 1, SavedUtc = DateTime.UtcNow };
                    // Ersetzt auch den Folgeauftrag, der gerade gelaufen ist (zweiter Neustart in der Fortsetzung).
                    WriteAtomically(Path.Combine(jobDir, ResumeFile), JobJson.Serialize(state));
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Der Server wartet schon auf die Fortsetzung: ihm gleich als deren Ergebnis melden, dass sie nicht kommt.
                    Log("Fortsetzung nach dem Neustart nicht ablegbar: " + ex.Message);
                    Queue(jobId, JobResult.Failed(jobId, "Agent: the continuation after the restart could not be stored: " + ex.Message), sequence + 1, resumes: false);
                }
            }
            try { Directory.Delete(jobDir, true); } catch (IOException) { /* wird beim nächsten Job nicht stören */ }
        }

        private string PendingPath(string jobId, int sequence) => Path.Combine(PendingDir, sequence == 0 ? jobId + ".json" : $"{jobId}.{sequence}.json");

        /// <summary>Job-ID und Folgenummer aus dem Namen einer abgelegten Ergebnisdatei (ohne Nummer = 0).</summary>
        internal static (string JobId, int Sequence) ParsePendingName(string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            var dot = name.IndexOf('.');
            if (dot < 0)
                return (name, 0);
            return int.TryParse(name.Substring(dot + 1), out var sequence) ? (name.Substring(0, dot), sequence) : (name.Substring(0, dot), 0);
        }

        /// <summary>Über eine Zwischendatei: ein Abbruch mitten im Schreiben hinterlässt so keine halbe Datei unter dem endgültigen Namen.</summary>
        private static void WriteAtomically(string path, string content)
        {
            var temp = path + ".tmp";
            if (File.Exists(temp))
                File.Delete(temp);
            // Eine Kopie übernimmt die Rechte der Datei (unter macOS den Modus 600); neu angelegt gälte die umask des Dienstes.
            if (File.Exists(path))
                File.Copy(path, temp);
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            // Ersetzen in einem Schritt: zu keinem Zeitpunkt fehlt die Datei.
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }

        private const string ResumeFile = "resume.json";

        /// <summary>Folgeauftrag nach einem Neustart, im Job-Verzeichnis neben den Paketdateien.</summary>
        private sealed class ResumeState
        {
            public JobManifest Manifest { get; set; } = new JobManifest();
            /// <summary>Folgenummer des Ergebnisses dieser Fortsetzung (1 = erste).</summary>
            public int Sequence { get; set; }
            public DateTime SavedUtc { get; set; }
            /// <summary>true = die Fortsetzung hat begonnen; findet sie sich so wieder, wurde sie unterbrochen.</summary>
            public bool Started { get; set; }
        }

        /// <summary>So lange wartet ein Folgeauftrag auf den Neustart, danach meldet er einen Fehler und verfällt.</summary>
        private static readonly TimeSpan ResumeLimit = TimeSpan.FromDays(PendingDays);

        /// <summary>
        /// Setzt Jobs fort, die mit einem Neustart endeten, sobald der Rechner tatsächlich neu gestartet ist – ohne den Server zu
        /// fragen, damit auch ein Notebook ohne Verbindung zum Server weitermacht. Das Ergebnis geht über die Ablage an den Server.
        /// Eine Fortsetzung belegt wie jeder Job ihre Spur und läuft auf einem eigenen Thread: Der Agent bleibt in Verbindung und
        /// nimmt daneben, was die andere Spur erlaubt. Es läuft immer nur eine; die nächste beginnt, wenn wieder alles frei ist.
        /// </summary>
        private void ContinueAfterRestart()
        {
            // Neben einem anderen Job (die Verbindung brach mitten darin ab) erst danach; ebenso, solange schon eine Fortsetzung läuft.
            if (Busy())
                return;
            var jobsDir = Path.Combine(_baseDir, JobFiles.JobsFolder);
            if (!Directory.Exists(jobsDir))
                return;
            foreach (var jobDir in Directory.GetDirectories(jobsDir))
            {
                if (_stop.IsCancellationRequested)
                    return;
                var statePath = Path.Combine(jobDir, ResumeFile);
                if (!File.Exists(statePath))
                    continue;
                var jobId = Path.GetFileName(jobDir);
                ResumeState? state;
                try
                {
                    state = JobJson.Deserialize<ResumeState>(File.ReadAllText(statePath, Encoding.UTF8));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is FormatException
                                           || ex is System.Text.Json.JsonException)
                {
                    state = null;
                }
                // Lesbar, aber unvollständig (etwa von Hand bearbeitet): wie unlesbar behandeln, nichts ausführen.
                if (state != null && (state.Manifest == null || state.Sequence < 1))
                    state = null;
                if (state == null)
                {
                    // Die Folgenummer ist unbekannt; meist ist es die erste Fortsetzung. Passt sie nicht, lehnt der Server ab und gibt nach der Frist auf.
                    Finish(jobId, jobDir, new JobManifest { JobId = jobId }, JobResult.Failed(jobId, "Agent: the continuation after the restart could not be read"), 1);
                    continue;
                }
                if (state.Started)
                {
                    if (File.Exists(PendingPath(jobId, state.Sequence)))
                    {
                        // Die Fortsetzung war fertig und ihr Ergebnis abgelegt; nur der nächste Schritt danach fehlte noch.
                        JobResult? queued;
                        try
                        {
                            queued = JobJson.Deserialize<JobResult>(File.ReadAllText(PendingPath(jobId, state.Sequence), Encoding.UTF8));
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                        {
                            // Vorübergehend nicht lesbar: beim nächsten Durchlauf erneut, die übrigen Jobs laufen weiter.
                            continue;
                        }
                        catch (System.Text.Json.JsonException)
                        {
                            queued = null;
                        }
                        if (queued == null)
                        {
                            // Abgelegtes Ergebnis unbrauchbar: als fehlgeschlagene Fortsetzung melden, nichts wiederholen.
                            Finish(jobId, jobDir, state.Manifest, JobResult.Failed(jobId, "Agent: the result of the continuation after the restart could not be read"), state.Sequence);
                            continue;
                        }
                        Advance(jobId, jobDir, state.Manifest, queued, state.Sequence);
                    }
                    else
                    {
                        // Der Agent oder der Rechner wurde mitten in der Fortsetzung beendet: nicht blind wiederholen. War das
                        // Ergebnis schon zugestellt, lehnt der Server diese Meldung anhand der Folgenummer ab.
                        Finish(jobId, jobDir, state.Manifest, JobResult.Failed(jobId, "Agent: the continuation after the restart was interrupted"), state.Sequence);
                    }
                    continue;
                }
                var previousBoot = state.Manifest.RequireBootAfterUtc;
                if (previousBoot is DateTime boot && _platform.BootTimeUtc() <= boot.AddSeconds(5))
                {
                    if (DateTime.UtcNow - state.SavedUtc > ResumeLimit)
                        Finish(jobId, jobDir, state.Manifest, JobResult.Failed(jobId, "Agent: the computer did not restart"), state.Sequence);
                    continue;
                }

                Log($"Setze {jobId} nach dem Neustart fort.");
                state.Started = true;
                WriteAtomically(statePath, JobJson.Serialize(state));
                WriteAtomically(Path.Combine(jobDir, JobFiles.Manifest), JobJson.Serialize(state.Manifest));
                File.Delete(Path.Combine(jobDir, JobFiles.Progress));
                var job = new RunningJob(AgentContinuation.IdOf(jobId, state.Sequence), jobDir, AgentLanes.IsLight(state.Manifest), AgentLanes.IsExclusive(state.Manifest),
                    CancellationTokenSource.CreateLinkedTokenSource(_stop.Token));
                var current = state;
                lock (_jobLock)
                {
                    _jobs.Add(job);
                    var thread = new Thread(() => RunContinuation(job, jobId, current)) { IsBackground = true, Name = "Job " + job.Id };
                    _threads.Add(thread);
                    thread.Start();
                }
                return;
            }
        }

        private void RunContinuation(RunningJob job, string jobId, ResumeState state)
        {
            try
            {
                JobResult result;
                using (new Timer(_ => SendContinuing(job, jobId, state), null, TimeSpan.Zero, HeartbeatInterval))
                {
                    try
                    {
                        var executor = _platform.CreateJob(job.Dir);
                        lock (_jobLock)
                        {
                            job.Cancel.Token.ThrowIfCancellationRequested();
                            job.Executor = executor;
                        }
                        result = executor.Run();
                    }
                    catch (Exception ex)
                    {
                        result = JobResult.Failed(jobId, "Agent: " + ex.Message);
                    }
                }
                ExpectRestart(state.Manifest, result);
                // Erst ablegen, dann die Spur freigeben: Der Folgeauftrag bleibt so lange als begonnen markiert liegen, und die
                // Abfrage-Schleife hielte ihn sonst für unterbrochen. Advance ersetzt oder entfernt ihn.
                Queue(jobId, result, state.Sequence, resumes: result.Success && result.ResumeFromStep != null && !_stop.IsCancellationRequested);
                Advance(jobId, job.Dir, state.Manifest, result, state.Sequence);
            }
            catch (Exception ex)
            {
                // Nicht ablegbar: Der nächste Durchlauf findet den Folgeauftrag begonnen vor und meldet ihn als unterbrochen.
                Log($"Job {job.Id}: " + Describe(ex));
            }
            finally
            {
                lock (_jobLock)
                {
                    _jobs.Remove(job);
                    Monitor.PulseAll(_jobLock);
                }
                _laneFreed.Set();
            }
            try
            {
                // Nach dem Freigeben: Die Antwort des Servers weckt die Abfrage, und die fragt dann schon mit beiden Spuren.
                DeliverPending();
            }
            catch (Exception ex)
            {
                // Das Ergebnis liegt; die Abfrage-Schleife liefert es später.
                Log($"Job {job.Id}: " + Describe(ex));
            }
            finally
            {
                job.Cancel.Dispose();
                lock (_jobLock)
                    _threads.Remove(Thread.CurrentThread);
            }
        }

        /// <summary>Sagt dem Server, dass die Fortsetzung läuft: Andere Jobs warten dann auf sie, statt als „nicht abgeholt“ zu scheitern.</summary>
        private void SendContinuing(RunningJob job, string jobId, ResumeState state)
        {
            if (!Monitor.TryEnter(job.ProgressLock))
                return;
            try
            {
                var sign = new AgentContinuation
                {
                    Sequence = state.Sequence,
                    Steps = state.Manifest.Steps.Select(s => new JobStep { Name = s.Name, Type = s.Type, TimeoutSeconds = s.TimeoutSeconds }).ToList(),
                };
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    timeout.CancelAfter(ProgressPostTimeout);
                    _http.PostAsync($"{AgentProtocol.JobsPath}/{jobId}/continuing", Json(sign), timeout.Token).GetAwaiter().GetResult().Dispose();
                }
            }
            catch (Exception)
            {
                // Ohne Verbindung läuft die Fortsetzung trotzdem; ein älterer Server kennt die Meldung nicht.
            }
            finally
            {
                Monitor.Exit(job.ProgressLock);
            }
        }

        private string PendingDir => Path.Combine(_baseDir, AgentProtocol.PendingFolder);

        private bool HasPending() => Directory.Exists(PendingDir) && Directory.GetFiles(PendingDir, "*.json").Length > 0;

        /// <summary>
        /// Meldet abgelegte Ergebnisse. Ein Ergebnis bleibt liegen, bis der Server es angenommen oder als unbekannt abgelehnt
        /// hat – also auch über einen Neustart des Servers oder des Rechners hinweg –, höchstens aber <see cref="PendingDays"/> Tage.
        /// Je Job in der Reihenfolge der Folgenummern, und ein späteres erst, wenn das vorige angenommen oder endgültig abgelehnt ist.
        /// </summary>
        private void DeliverPending()
        {
            lock (_deliverLock)
                DeliverPendingOnce();
        }

        private void DeliverPendingOnce()
        {
            if (!Directory.Exists(PendingDir))
                return;
            var files = Directory.GetFiles(PendingDir, "*.json")
                .Select(path => new { Path = path, Name = ParsePendingName(path) })
                .OrderBy(f => f.Name.JobId, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Name.Sequence)
                .ToList();
            var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var expired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var jobId = file.Name.JobId;
                if (blocked.Contains(jobId))
                    continue;
                try
                {
                    // Verfällt ein Ergebnis, verfallen die späteren desselben Jobs mit: ohne Vorgänger nähme der Server sie nicht an.
                    if (expired.Contains(jobId) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file.Path) > TimeSpan.FromDays(PendingDays))
                    {
                        expired.Add(jobId);
                        File.Delete(file.Path);
                        continue;
                    }
                    using (var content = new StringContent(File.ReadAllText(file.Path, Encoding.UTF8), Encoding.UTF8, "application/json"))
                    using (var response = _http.PostAsync($"{AgentProtocol.JobsPath}/{jobId}/result", content, _stop.Token).GetAwaiter().GetResult())
                    {
                        var status = (int)response.StatusCode;
                        // Angenommen, oder der Server will es nicht (Job unbekannt, Ergebnis unlesbar, Rechner gelöscht): beides ist endgültig.
                        if (response.IsSuccessStatusCode || (status >= 400 && status < 500 && status != 408 && status != 429))
                            File.Delete(file.Path);
                        else
                            blocked.Add(jobId);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is IOException || ex is UnauthorizedAccessException || ex is OperationCanceledException)
                {
                    // Server nicht erreichbar: beim nächsten Durchlauf erneut.
                    return;
                }
            }
        }

        private const int PendingDays = 7;

        /// <summary>
        /// Während eines Jobs meldet sich der Agent mindestens so oft, auch ohne neue Zeilen (ein langer Schritt schreibt oft
        /// minutenlang nichts): Der Server sieht daran, dass der Agent noch am Job arbeitet, und lässt weitere Jobs warten statt
        /// sie als „nicht abgeholt“ aufzugeben; die Anzeige „Agent verbunden“ bleibt dabei aktuell. Mit der Antwort erfährt der
        /// Agent von einem Abbruch.
        /// </summary>
        public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(15);

        /// <summary>Höchstens so lange wartet eine Fortschrittsmeldung auf den Server (der Job gilt dort nach einer Minute als verlassen).</summary>
        private static readonly TimeSpan ProgressPostTimeout = TimeSpan.FromSeconds(30);
        /// <summary>
        /// Leitet die Bitte des Runners um Benutzer und Passwort (Schritt als Konto der Zugangsdaten) an den Server weiter und
        /// legt dessen verschlüsselte Antwort ins Job-Verzeichnis. Der Server antwortet je Job und Konto nur einem
        /// Schlüssel (demselben auch wiederholt, falls die Antwort unterwegs verloren ging); fragt der Runner nach einem weiteren Konto, bringt er einen neuen Schlüssel mit, also eine neue Anfrage.
        /// </summary>
        private void AnswerSecret(RunningJob job)
        {
            var requestPath = Path.Combine(job.Dir, JobFiles.SecretRequest);
            if (!File.Exists(requestPath) || !Monitor.TryEnter(job.SecretLock))
                return;
            try
            {
                var request = File.ReadAllText(requestPath, Encoding.UTF8);
                if (request == job.SecretRequest)
                    return;
                using (var content = new StringContent(request, Encoding.UTF8, "application/json"))
                using (var response = _http.PostAsync($"{AgentProtocol.JobsPath}/{job.Id}/secret", content, _stop.Token).GetAwaiter().GetResult())
                {
                    var status = (int)response.StatusCode;
                    if (!response.IsSuccessStatusCode)
                    {
                        // Endgültig (Job unbekannt, Zugangsdaten schon abgeholt): Der Runner wartet bis zu seiner Frist und meldet
                        // dann, dass nichts kam. Vorübergehende Fehler (5xx, 408, 429) im nächsten Takt erneut.
                        if (status >= 400 && status < 500 && status != 408 && status != 429)
                            job.SecretRequest = request;
                        return;
                    }
                    var answerPath = Path.Combine(job.Dir, JobFiles.SecretAnswer);
                    File.WriteAllText(answerPath + ".tmp", response.Content.ReadAsStringAsync().GetAwaiter().GetResult(), new UTF8Encoding(false));
                    if (File.Exists(answerPath))
                        File.Delete(answerPath);
                    File.Move(answerPath + ".tmp", answerPath);
                    job.SecretRequest = request;
                }
            }
            catch (Exception)
            {
                // Server gerade nicht erreichbar oder Anfrage noch nicht lesbar: im nächsten Takt erneut.
            }
            finally
            {
                Monitor.Exit(job.SecretLock);
            }
        }

        /// <summary>
        /// Schickt neu hinzugekommene vollständige Zeilen der Fortschrittsdatei an den Server. Die Antwort sagt, ob der Job
        /// abgebrochen wurde.
        /// </summary>
        private void SendProgress(RunningJob job)
        {
            if (!Monitor.TryEnter(job.ProgressLock))
                return;
            var cancelled = false;
            try
            {
                var events = new List<ProgressEvent>();
                var end = ReadProgress(Path.Combine(job.Dir, JobFiles.Progress), job.ProgressOffset, events);
                // Nichts Neues: nur als Lebenszeichen, wenn das letzte zu lange her ist.
                if (events.Count == 0 && DateTime.UtcNow - job.ProgressSentUtc < HeartbeatInterval)
                    return;
                // Kürzer als die Zeit, nach der der Server den Job für verlassen hält: Hängt eine Meldung, versucht es der nächste
                // Takt neu (mit denselben Zeilen), statt das Lebenszeichen zwei Minuten lang zu blockieren.
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    timeout.CancelAfter(ProgressPostTimeout);
                    using (var response = _http.PostAsync($"{AgentProtocol.JobsPath}/{job.Id}/progress", Json(events), timeout.Token).GetAwaiter().GetResult())
                        cancelled = response.Headers.Contains(AgentProtocol.CancelHeader);
                }
                job.ProgressOffset += end;
                job.ProgressSentUtc = DateTime.UtcNow;
            }
            catch (Exception)
            {
                // Fortschritt ist nur Komfort; das Ergebnis wird am Ende unabhängig davon gemeldet.
            }
            finally
            {
                Monitor.Exit(job.ProgressLock);
            }
            if (cancelled)
                CancelJob(job.Id);
        }

        /// <summary>
        /// Liest die vollständigen neuen Zeilen der Fortschrittsdatei ab <paramref name="offset"/>; liefert, wie viele Bytes
        /// sie umfassen (0, wenn die Datei fehlt oder noch keine ganze Zeile dazukam).
        /// </summary>
        private static long ReadProgress(string path, long offset, List<ProgressEvent> events)
        {
            if (!File.Exists(path))
                return 0;
            byte[] buffer;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length <= offset)
                    return 0;
                stream.Seek(offset, SeekOrigin.Begin);
                buffer = new byte[stream.Length - offset];
                stream.Read(buffer, 0, buffer.Length);
            }
            var end = Array.LastIndexOf(buffer, (byte)'\n') + 1;
            if (end == 0)
                return 0;
            foreach (var line in Encoding.UTF8.GetString(buffer, 0, end).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var e = JobJson.Deserialize<ProgressEvent>(line);
                if (e != null)
                    events.Add(e);
            }
            return end;
        }

        /// <summary>
        /// Die HTTPS-Adresse, solange sie nicht wiederholt scheitert; dann abwechselnd die Adresse aus der Installation. Ist die
        /// eine HTTP-Adresse, fragt der Agent dort nur nach der aktuellen HTTPS-Adresse (<see cref="OnlyAsks"/>).
        /// </summary>
        public static string ChooseUrl(AgentConfig config, int failures) =>
            !string.IsNullOrWhiteSpace(config.SecureUrl) && failures / FailuresBeforeFallback % 2 == 0
                ? config.SecureUrl!.Trim().TrimEnd('/')
                : config.ServerUrl.Trim().TrimEnd('/');

        /// <summary>
        /// Über diese Adresse fragt der Agent nur nach der HTTPS-Adresse, ohne Schlüssel, Jobs, Updates oder Anmeldung: Er kennt
        /// schon eine HTTPS-Adresse, und diese ist keine. Was dort antwortet, ist nicht geprüft.
        /// </summary>
        public static bool OnlyAsks(AgentConfig config, string url) =>
            !string.IsNullOrWhiteSpace(config.SecureUrl) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Fragt die installierte HTTP-Adresse ohne Schlüssel nach der aktuellen HTTPS-Adresse (<see cref="AgentProtocol.HttpsPath"/>)
        /// und wechselt dorthin, wenn sie auf demselben Rechner liegt wie die bisherige oder die installierte und ihr Zertifikat
        /// mit den Pins geht, die der Agent schon hat, oder dem System vertraut ist; die angebotenen Pins kamen unverschlüsselt und
        /// zählen nicht. So findet der Agent einen neuen Port, aber keinen fremden Server. true, wenn er gewechselt hat.
        /// </summary>
        private bool AskForHttpsAddress(AgentConfig config)
        {
            OfferedAddress? offer;
            using (var client = _handler == null ? new HttpClient() : new HttpClient(_handler, disposeHandler: false))
            {
                client.BaseAddress = new Uri(_baseUrl + "/");
                client.Timeout = TimeSpan.FromSeconds(30);
                using (var response = client.GetAsync(AgentProtocol.HttpsPath, _stop.Token).GetAwaiter().GetResult())
                    offer = response.IsSuccessStatusCode ? Offered(response) : null;
            }
            var current = config.SecureUrl!.Trim().TrimEnd('/');
            if (offer == null || string.Equals(offer.Url, current, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!SameHost(offer.Url, current) && !SameHost(offer.Url, config.ServerUrl))
            {
                Log($"HTTPS-Adresse {offer.Url} liegt auf einem anderen Rechner als {current}: nicht übernommen.");
                return false;
            }
            var keyPath = Path.Combine(_baseDir, AgentProtocol.KeyFile);
            _key = File.Exists(keyPath) ? File.ReadAllText(keyPath).Trim() : "";
            return SwitchToOfferedAddress(new OfferedAddress(offer.Url, config.CertificatePins ?? new List<string>()));
        }

        private static bool SameHost(string a, string b) =>
            Uri.TryCreate(a.Trim(), UriKind.Absolute, out var first) && Uri.TryCreate(b.Trim(), UriKind.Absolute, out var second)
            && string.Equals(first.Host, second.Host, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Nach einer erfolgreichen Abfrage: der Zähler beginnt die laufende Runde neu. Wer gerade über die installierte Adresse
        /// kommt, bleibt nach einer Störung zuerst bei ihr; zurück zu HTTPS geht es über die Prüfung der angebotenen Adresse.
        /// </summary>
        public static int AfterSuccess(int failures) => failures / FailuresBeforeFallback % 2 * FailuresBeforeFallback;

        /// <summary>
        /// Bietet der Server eine HTTPS-Adresse an, die der Agent noch nicht nutzt, prüft er sie (höchstens stündlich) mit seinem
        /// Schlüssel und den angebotenen Pins. Geht sie, merkt er sie sich in agent.json und verbindet sich neu (true).
        /// </summary>
        /// <summary>Die HTTPS-Adresse, die der Server in seiner Antwort anbietet, mit ihren Pins; null ohne gültiges Angebot.</summary>
        private static OfferedAddress? Offered(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues(AgentProtocol.HttpsHeader, out var values))
                return null;
            var offered = values.FirstOrDefault()?.Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(offered) || !offered!.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(offered, UriKind.Absolute, out _))
                return null;
            var pins = response.Headers.TryGetValues(AgentProtocol.PinsHeader, out var pinValues)
                ? pinValues.SelectMany(v => v.Split(',')).Select(v => v.Trim()).Where(v => v.Length > 0).Distinct().ToList()
                : new List<string>();
            return new OfferedAddress(offered, pins);
        }

        private sealed class OfferedAddress
        {
            public OfferedAddress(string url, List<string> pins)
            {
                Url = url;
                Pins = pins;
            }

            public string Url { get; }
            public List<string> Pins { get; }
        }

        /// <summary>
        /// Die Adresse, die der Server zuletzt angeboten hat. Gewechselt wird nur, wenn kein Job läuft: Laufende Jobs melden sich
        /// sonst über eine Verbindung, die gerade ersetzt wird.
        /// </summary>
        private OfferedAddress? _offer;

        private bool SwitchToOfferedAddress(OfferedAddress offer)
        {
            var offered = offer.Url;
            var pins = offer.Pins;

            if (string.Equals(_baseUrl, offered, StringComparison.OrdinalIgnoreCase))
            {
                // Schon dort: nur die Pins nachziehen, etwa nach einem neuen Zertifikat.
                if (new HashSet<string>(_config.CertificatePins ?? new List<string>()).SetEquals(pins))
                    return false;
                _config.CertificatePins = pins.Count == 0 ? null : pins;
                return SaveConfig();
            }

            var now = DateTime.UtcNow;
            if (offered == _probedUrl && now - _probedUtc < ProbeInterval)
                return false;
            _probedUrl = offered;
            _probedUtc = now;
            if (Probe(offered!, pins) is { } problem)
            {
                Log($"HTTPS-Adresse {offered} ist nicht nutzbar, weiter über {_baseUrl}: {problem}");
                return false;
            }
            var previous = (_config.SecureUrl, _config.CertificatePins);
            _config.SecureUrl = offered;
            _config.CertificatePins = pins.Count == 0 ? null : pins;
            if (!SaveConfig())
            {
                (_config.SecureUrl, _config.CertificatePins) = previous;
                return false;
            }
            Log($"Verbindung zum Server jetzt über {offered}.");
            _failures = 0;
            return true;
        }

        /// <summary>null, wenn die Adresse den Schlüssel des Agenten annimmt, sonst warum nicht.</summary>
        private string? Probe(string url, List<string> pins)
        {
            try
            {
                using (var client = _handler == null ? new HttpClient(AgentTls.Handler(pins)) : new HttpClient(_handler, disposeHandler: false))
                {
                    client.BaseAddress = new Uri(url + "/");
                    client.Timeout = TimeSpan.FromSeconds(30);
                    client.DefaultRequestHeaders.Add(AgentProtocol.KeyHeader, _key);
                    using (var response = client.GetAsync(AgentProtocol.PingPath, _stop.Token).GetAwaiter().GetResult())
                        return response.IsSuccessStatusCode ? null : $"Antwort {(int)response.StatusCode}";
                }
            }
            catch (Exception ex) when (!_stop.IsCancellationRequested)
            {
                return Describe(ex);
            }
        }

        private bool SaveConfig()
        {
            try
            {
                // Über eine Zwischendatei: ein Abbruch mitten im Schreiben hinterlässt kein halbes agent.json. Der Agent-Ordner ist
                // nur für das System bzw. root zugänglich, die neue Datei also ebenso.
                WriteAtomically(Path.Combine(_baseDir, AgentProtocol.ConfigFile), JobJson.Serialize(_config));
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log("agent.json lässt sich nicht schreiben: " + ex.Message);
                return false;
            }
        }

        /// <summary>Die Meldung samt Ursache: bei TLS-Fehlern steht das Wesentliche in der inneren Ausnahme.</summary>
        private static string Describe(Exception ex)
        {
            var inner = ex.GetBaseException();
            return ReferenceEquals(inner, ex) || inner.Message == ex.Message ? ex.Message : $"{ex.Message} ({inner.Message})";
        }

        private static StringContent Json<T>(T value) => new StringContent(JobJson.Serialize(value), Encoding.UTF8, "application/json");

        private void Log(string message) => AppendLog(Path.Combine(_baseDir, LogFile), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}");

        public const string LogFile = "agent.log";

        /// <summary>Ab dieser Größe beginnt das Protokoll neu; das bisherige bleibt als agent.log.1 (eines, das ältere fällt weg).</summary>
        public const long MaxLogBytes = 1024 * 1024;

        /// <summary>Hängt eine Zeile an das Protokoll an und beginnt es neu, wenn es zu groß geworden ist.</summary>
        public static void AppendLog(string path, string line, long maxBytes = MaxLogBytes)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Exists && file.Length >= maxBytes)
                {
                    var previous = path + ".1";
                    File.Delete(previous);
                    File.Move(path, previous);
                }
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }
    }
}
