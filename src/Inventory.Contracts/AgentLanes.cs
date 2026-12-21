using System.Collections.Generic;
using System.Linq;

namespace Inventory.Contracts
{
    /// <summary>
    /// Welche Jobs nur lesen (oder wie das Wecken nur ein Paket an einen anderen Rechner schicken) und in Sekunden fertig sind:
    /// Sie warten nicht hinter einem langen Job auf demselben Agenten, der etwas installiert oder ändert.
    /// </summary>
    public static class AgentLanes
    {
        private static readonly HashSet<StepType> LightSteps = new HashSet<StepType>
        {
            StepType.InventoryScan, StepType.EventLog, StepType.LogFiles, StepType.WakeOnLan,
        };

        /// <summary>Alle Schritte des Jobs sind leicht; ein Job ohne Schritte zählt nicht dazu.</summary>
        public static bool IsLight(JobManifest manifest) => manifest.Steps.Count > 0 && manifest.Steps.All(s => LightSteps.Contains(s.Type));
    }
}
