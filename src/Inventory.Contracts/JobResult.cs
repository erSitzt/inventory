using System;
using System.Collections.Generic;

namespace Inventory.Contracts
{
    public enum StepStatus
    {
        Succeeded,
        Failed,
        Skipped,
        /// <summary>Wird nach dem Neustart des Rechners in einem Folgejob ausgeführt.</summary>
        Deferred = 3,
    }

    public enum ProgressKind
    {
        StepStarted,
        Output,
        StepFinished,
    }

    /// <summary>Eine Zeile in <see cref="JobFiles.Progress"/>; der Server liest sie während der Ausführung mit.</summary>
    public sealed class ProgressEvent
    {
        public ProgressKind Kind { get; set; }
        public int Step { get; set; }
        public string? Text { get; set; }
        public StepStatus? Status { get; set; }
        public int? ExitCode { get; set; }
        public DateTime TimeUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Woran die Zustellung eines Jobs gescheitert ist, soweit der Transport es weiß.</summary>
    public enum DeliveryFailure
    {
        /// <summary>Ohne eigene Kategorie; was dahintersteckt, zeigt erst eine Prüfung des Rechners.</summary>
        Other,
        /// <summary>Rechner oder Freigabe antworten nicht (Netzwerkpfad nicht gefunden, Zeitüberschreitung).</summary>
        Unreachable,
        /// <summary>Der DNS kennt den Namen nicht, und unter der zuletzt bekannten Adresse meldet sich der Rechner nicht.</summary>
        NameNotInDns,
        /// <summary>Kerberos: unter der Adresse antwortet ein anderer Rechner als der des Namens (ERROR_WRONG_TARGET_NAME).</summary>
        WrongTarget,
        /// <summary>Zugriff verweigert oder Anmeldung fehlgeschlagen.</summary>
        AccessDenied,
        /// <summary>Der Rechner antwortet, die Dienststeuerung (RPC) aber nicht.</summary>
        Blocked,
        /// <summary>Der Agent hat den Job nicht abgeholt.</summary>
        AgentNotConnected,
        /// <summary>Agentenloser Zugriff ist in den Einstellungen abgeschaltet.</summary>
        AgentlessDisabled,
        /// <summary>Der Agent arbeitete länger an einem anderen Job, als dieser dauern darf, und kam nicht zu diesem.</summary>
        AgentBusy,
    }

    public sealed class JobResult
    {
        public string JobId { get; set; } = "";
        public bool Success { get; set; }
        /// <summary>Fehler außerhalb eines Schritts (Manifest unlesbar, Transport fehlgeschlagen …).</summary>
        public string? Error { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime FinishedUtc { get; set; }
        public List<StepResult> Steps { get; set; } = new List<StepResult>();
        /// <summary>Index des ersten Schritts, der nach einem erfolgreichen Neustart-Schritt noch aussteht; null = alles erledigt.</summary>
        public int? ResumeFromStep { get; set; }
        /// <summary>Startzeit des Betriebssystems laut Rechner; damit erkennt der Server, ob der Neustart stattgefunden hat.</summary>
        public DateTime? BootTimeUtc { get; set; }
        /// <summary>true, wenn der Job wegen <see cref="JobManifest.RequireBootAfterUtc"/> nicht ausgeführt wurde: der Rechner ist noch nicht neu gestartet.</summary>
        public bool NotRebootedYet { get; set; }
        /// <summary>
        /// true = der Agent setzt die restlichen Schritte (ab <see cref="ResumeFromStep"/>) nach dem Neustart selbst fort, auch
        /// ohne Verbindung zum Server, und liefert das Ergebnis der Fortsetzung unter derselben Job-ID nach.
        /// </summary>
        public bool ResumesLocally { get; set; }
        /// <summary>
        /// Folgenummer der Ergebnisse unter einer Job-ID: 0 = der Job selbst, 1, 2 … = die Fortsetzungen des Agents nach je
        /// einem Neustart. Der Server nimmt jedes genau einmal und nur in dieser Reihenfolge an.
        /// </summary>
        public int Sequence { get; set; }
        /// <summary>
        /// Nur auf dem Server gesetzt: der Agent war mitten im Job nicht mehr erreichbar. Er hat womöglich weitergearbeitet und
        /// liefert sein Ergebnis nach; bis dahin gilt der Job als fehlgeschlagen.
        /// </summary>
        public bool ResultMayFollow { get; set; }
        /// <summary>
        /// Nur auf dem Server gesetzt: der Job hat den Rechner nicht erreicht, und das ist der Grund. null = zugestellt (dann
        /// ist er auf dem Rechner gescheitert) oder aus einem anderen Grund nicht gestartet.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DeliveryFailure? DeliveryFailure { get; set; }
        /// <summary>
        /// Nur auf dem Server gesetzt: statt des eingetragenen Rechners hat ein anderer den Scan ausgeführt und sich mit diesem
        /// Namen gemeldet. Sein Inventar ist verworfen, <see cref="Inventory"/> ist dann leer.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string? AnsweredBy { get; set; }
        /// <summary>true, wenn <see cref="JobManifest.Detection"/> schon vor dem ersten Schritt zutraf und deshalb nichts ausgeführt wurde.</summary>
        public bool AlreadyInstalled { get; set; }
        /// <summary>Gefüllt, wenn der Job einen Inventar-Scan enthielt.</summary>
        public InventoryData? Inventory { get; set; }
        /// <summary>Gefüllt, wenn der Job einen <see cref="StepType.EventLog"/>-Schritt enthielt.</summary>
        public EventLogData? Events { get; set; }
        /// <summary>Gefüllt, wenn der Job einen <see cref="StepType.LogFiles"/>-Schritt enthielt.</summary>
        public LogData? Logs { get; set; }
        /// <summary>true = der angemeldete Benutzer hat den Start verschoben (<see cref="UserPrompt"/>); es wurde nichts ausgeführt.</summary>
        public bool DeferredByUser { get; set; }

        public static JobResult Failed(string jobId, string error) =>
            new JobResult { JobId = jobId, Success = false, Error = error, StartedUtc = DateTime.UtcNow, FinishedUtc = DateTime.UtcNow };
    }

    public sealed class StepResult
    {
        public int Index { get; set; }
        public string Name { get; set; } = "";
        public StepStatus Status { get; set; }
        public int? ExitCode { get; set; }
        public string Output { get; set; } = "";
        public string? Error { get; set; }
        public double DurationSeconds { get; set; }
        /// <summary>
        /// Beginn des Schritts nach der Uhr des Rechners, wie die Zeiten seiner Ereignisprotokolle; null bei übersprungenen
        /// Schritten und bei Runnern, die das noch nicht melden.
        /// </summary>
        public DateTime? StartedUtc { get; set; }
    }
}
