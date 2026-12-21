using System.Collections.Generic;
using System.Linq;

namespace Inventory.Contracts
{
    /// <summary>
    /// Welche Jobs nur lesen (oder wie das Wecken nur ein Paket an einen anderen Rechner schicken) und in Sekunden fertig sind:
    /// Sie laufen neben einem langen Job auf demselben Agenten, der etwas installiert oder ändert, statt hinter ihm zu warten.
    /// </summary>
    public static class AgentLanes
    {
        private static readonly HashSet<StepType> LightSteps = new HashSet<StepType>
        {
            StepType.InventoryScan, StepType.EventLog, StepType.LogFiles, StepType.WakeOnLan,
        };

        /// <summary>Alle Schritte des Jobs sind leicht; ein Job ohne Schritte zählt nicht dazu.</summary>
        public static bool IsLight(JobManifest manifest) => manifest.Steps.Count > 0 && manifest.Steps.All(s => LightSteps.Contains(s.Type));

        /// <summary>
        /// Der Job beendet den Agenten oder den Rechner (Agent entfernen, Neustart): Er beginnt erst, wenn kein anderer Job mehr läuft,
        /// und solange er läuft, nimmt der Agent keinen weiteren, auch keinen leichten. Sonst bräche er einen Scan mitten im Lesen ab.
        /// </summary>
        public static bool IsExclusive(JobManifest manifest) => manifest.Steps.Any(s => s.Type == StepType.UninstallAgent || s.Type == StepType.Reboot);

        /// <summary>
        /// Werte für <see cref="AgentPollRequest.Accepts"/>: Der Agent arbeitet einen schweren und einen leichten Job zugleich ab und
        /// sagt bei jeder Abfrage, welche Spur noch frei ist. Läuft auf beiden einer, fragt er nicht.
        /// </summary>
        public const string Light = "light";
        public const string Heavy = "heavy";
        public const string Any = "any";

        /// <summary>Ob ein Agent, der <paramref name="accepts"/> meldet, diesen Job nimmt; ohne Angabe (älterer Agent) jeden.</summary>
        public static bool Accepts(string? accepts, bool light) => accepts == Light ? light : accepts == Heavy ? !light : true;
    }
}
