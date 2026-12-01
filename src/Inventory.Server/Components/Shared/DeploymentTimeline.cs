using Inventory.Contracts;
using Inventory.Core.Model;

namespace Inventory.Server.Components.Shared;

/// <summary>Rechnet die Zeitleiste eines Deployments: Beginn und Schritte je Zielrechner, Einteilung in Abschnitte und Achse.</summary>
public static class DeploymentTimeline
{
    private static readonly int[] NiceSeconds = [5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400, 28800, 86400];

    /// <summary>
    /// Beginn, Dauer und Schritte eines Zielrechners nach dessen eigener Uhr, wie die Zeiten seiner Ereignisse: der Start des
    /// ersten Schritts laut Runner. Meldet der Runner keine Startzeiten (ältere Version), gilt der Start laut Server, und die
    /// Schritte folgen ihren Laufzeiten nacheinander.
    /// </summary>
    public static (DateTime StartUtc, double DurationSeconds, List<TargetStep> Steps) Of(DeploymentTarget target, DateTime nowUtc)
    {
        var serverStart = Utc(target.StartedUtc ?? nowUtc);
        var ran = target.Steps.Select((step, i) => (Step: step, Number: i + 1))
            .Where(s => s.Step.Status is StepStatus.Succeeded or StepStatus.Failed).ToList();
        var start = ran.Where(s => s.Step.StartedUtc is not null).Select(s => Utc(s.Step.StartedUtc!.Value)).DefaultIfEmpty(serverStart).Min();
        var steps = new List<TargetStep>();
        var cursor = 0d;
        foreach (var (step, number) in ran)
        {
            var from = step.StartedUtc is { } started ? (Utc(started) - start).TotalSeconds : cursor;
            var to = from + Math.Max(step.DurationSeconds, 0);
            steps.Add(new TargetStep(number, step.Name, from, to));
            cursor = to;
        }
        var duration = steps.Count > 0 ? steps.Max(s => s.To) : ((target.FinishedUtc is { } finished ? Utc(finished) : nowUtc) - serverStart).TotalSeconds;
        return (start, Math.Max(duration, 0), steps);
    }

    /// <summary>Der Schritt, der zu diesem Zeitpunkt lief; eine Sekunde Spiel für Rundungen.</summary>
    public static TargetStep? StepAt(IReadOnlyList<TargetStep> steps, double seconds) =>
        steps.LastOrDefault(s => s.From - 1 <= seconds && seconds <= s.To + 1);

    /// <summary>Länge eines Abschnitts (Balkens): eine runde Zahl, sodass höchstens etwa 48 Balken entstehen.</summary>
    public static int BucketSeconds(double spanSeconds) => NiceSeconds.FirstOrDefault(n => spanSeconds / n <= 48, NiceSeconds[^1]);

    /// <summary>Abstand der Beschriftungen auf der Achse: höchstens etwa acht.</summary>
    public static int TickSeconds(double spanSeconds) => NiceSeconds.FirstOrDefault(n => spanSeconds / n <= 8, NiceSeconds[^1]);

    /// <summary>Datenbankwerte tragen keine Art; sie sind UTC.</summary>
    public static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
