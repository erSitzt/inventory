using Inventory.Core.Abstractions;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <param name="Result">Das Ergebnis unter der Adresse, die gezählt hat.</param>
/// <param name="NameNotFound">Der DNS kennt die Adresse des Rechners (meist seinen Namen) nicht.</param>
/// <param name="ViaKnownIp">Geprüft wurde ersatzweise unter der zuletzt bekannten IP-Adresse.</param>
public sealed record ComputerProbeResult(ProbeResult Result, bool NameNotFound, bool ViaKnownIp);

/// <summary>
/// Wie der Server einen Rechner erreicht, dessen Namen der DNS nicht kennt: über die zuletzt bekannte IP-Adresse, aber nur,
/// wenn sich dort der gemeinte Rechner mit seinem Namen meldet. Eine alte Adresse kann längst einem anderen Rechner gehören.
/// </summary>
public static class ComputerReach
{
    /// <summary>Erreichbarkeit unter der Adresse des Rechners; kennt der DNS den Namen nicht, unter seiner zuletzt bekannten IP.</summary>
    public static async Task<ComputerProbeResult> ProbeComputerAsync(this IHostProbe probe, Computer computer, CancellationToken ct = default)
    {
        var result = await probe.ProbeAsync(computer.Address, ct);
        if (!result.NameNotFound || computer.FallbackAddress is not { } ip)
            return new ComputerProbeResult(result, result.NameNotFound, ViaKnownIp: false);
        var known = await probe.ProbeAsync(ip, ct);
        // Antwortet dort niemand mit Namen oder ein anderer Rechner, gilt der gemeinte als nicht erreichbar.
        return new ComputerProbeResult(known with { Online = Answers(computer, known) }, NameNotFound: true, ViaKnownIp: true);
    }

    /// <summary>
    /// Die Adresse für eine Verbindung (Job, Installation): die des Rechners, oder die zuletzt bekannte IP, wenn der DNS den
    /// Namen sicher nicht kennt. Unter der IP muss sich der Rechner vorher mit seinem Namen melden, ohne Anmeldung: Zugangsdaten
    /// gehen nur an den gemeinten Rechner, nicht an den, dem der DHCP die Adresse inzwischen gegeben hat. Meldet sich dort
    /// keiner oder ein anderer, ist Host null. Der Job prüft den Namen trotzdem noch einmal auf dem Rechner selbst.
    /// </summary>
    public static async Task<(string? Host, bool ViaKnownIp)> ConnectHostAsync(this IHostProbe probe, Computer computer, CancellationToken ct = default)
    {
        if (computer.FallbackAddress is not { } ip || await probe.ResolvesAsync(computer.Address, ct))
            return (computer.Address, false);
        return (Answers(computer, await probe.ProbeAsync(ip, ct)) ? ip : null, true);
    }

    private static bool Answers(Computer computer, ProbeResult result) =>
        result.Online && result.MachineName is { } name && !MachineNames.Differs(computer.Name, name);
}
