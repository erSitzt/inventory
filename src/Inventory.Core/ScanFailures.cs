using System.Linq.Expressions;
using Inventory.Contracts;
using Inventory.Core.Model;
using Microsoft.Extensions.Localization;

namespace Inventory.Core;

/// <param name="Address">Die Adresse, an der es scheiterte (aus dem DNS oder die zuletzt bekannte); null, wenn unbekannt.</param>
/// <param name="AnsweringName">Der Rechner, der dort stattdessen antwortet; null, wenn keiner oder unbekannt.</param>
public sealed record ScanFailureInfo(ScanFailure Kind, string? Address = null, string? AnsweringName = null);

/// <summary>
/// Ordnet einen gescheiterten Scan ein: was der Transport über den Fehler weiß, zusammen mit einer Prüfung danach, wer unter
/// der Adresse des Rechners antwortet. So wird aus „Der Zielkontoname ist ungültig“ ein „dort antwortet jetzt PC-02“.
/// </summary>
public static class ScanFailures
{
    /// <summary>Gründe, die kein Fehler sind: der Rechner ist nur gerade nicht da, wo der DNS ihn vermutet.</summary>
    public static bool IsExpected(ScanFailure? kind) => kind is ScanFailure.Offline or ScanFailure.NotInDns or ScanFailure.AddressTaken
        or ScanFailure.VpnUnreachable or ScanFailure.VpnAddressTaken or ScanFailure.AgentOffline or ScanFailure.AgentOnly or ScanFailure.AgentBusy;

    /// <summary>
    /// Der letzte Scan ist an etwas gescheitert, um das sich jemand kümmern muss. Ein Fehler ohne Einordnung (aus einer älteren
    /// Version) zählt mit, bis der nächste Scan ihn einordnet. Für Datenbankabfragen ausformuliert.
    /// </summary>
    public static readonly Expression<Func<Computer, bool>> HasProblem = c => c.LastScanError != null
        && (c.LastScanFailure == null || c.LastScanFailure == ScanFailure.Failed || c.LastScanFailure == ScanFailure.AccessDenied
            || c.LastScanFailure == ScanFailure.Blocked);

    /// <param name="delivery">null = der Job wurde zugestellt (oder nie versucht) und ist dann gescheitert.</param>
    /// <param name="probe">Wer nach dem Fehlschlag unter der Adresse antwortet; null, wenn nicht geprüft.</param>
    /// <param name="computer">null, wenn der Eintrag nicht (mehr) existiert; dann zählt nur, was der Transport meldet.</param>
    public static ScanFailureInfo Classify(Computer? computer, DeliveryFailure? delivery, ComputerProbeResult? probe, VpnRanges vpn)
    {
        switch (delivery)
        {
            case null:
                return new ScanFailureInfo(ScanFailure.Failed);
            case DeliveryFailure.AgentNotConnected:
                return new ScanFailureInfo(ScanFailure.AgentOffline);
            case DeliveryFailure.AgentBusy:
                return new ScanFailureInfo(ScanFailure.AgentBusy);
            case DeliveryFailure.AgentlessDisabled:
                return new ScanFailureInfo(ScanFailure.AgentOnly);
        }

        if (probe is null || computer is null)
            return new ScanFailureInfo(delivery switch
            {
                DeliveryFailure.Unreachable => ScanFailure.Offline,
                DeliveryFailure.NameNotInDns => ScanFailure.NotInDns,
                DeliveryFailure.WrongTarget => ScanFailure.AddressTaken,
                DeliveryFailure.AccessDenied => ScanFailure.AccessDenied,
                DeliveryFailure.Blocked => ScanFailure.Blocked,
                _ => ScanFailure.Failed,
            }, delivery == DeliveryFailure.NameNotInDns ? computer?.FallbackAddress : null);

        var result = probe.Result;
        var address = result.IpAddress;
        // Unter der zuletzt bekannten IP zählt die Prüfung den Rechner nur, wenn er sich dort mit seinem Namen meldet; der
        // Name, der dort tatsächlich antwortet, bleibt trotzdem stehen.
        var other = result.MachineName is { } answered && MachineNames.Differs(computer.Name, answered) ? answered : null;
        ScanFailure kind;
        if (probe.NameNotFound && !result.Online)
            kind = ScanFailure.NotInDns;
        else if (other is not null)
            kind = ScanFailure.AddressTaken;
        else if (delivery == DeliveryFailure.AccessDenied)
            kind = ScanFailure.AccessDenied;
        else if (delivery == DeliveryFailure.WrongTarget)
            kind = ScanFailure.AddressTaken;
        else if (!result.Online)
            kind = ScanFailure.Offline;
        else if (delivery is DeliveryFailure.Unreachable or DeliveryFailure.Blocked or DeliveryFailure.NameNotInDns)
            kind = ScanFailure.Blocked;
        else
            kind = ScanFailure.Failed;

        if (vpn.Contains(address))
            kind = kind switch
            {
                ScanFailure.Offline or ScanFailure.Blocked => ScanFailure.VpnUnreachable,
                ScanFailure.AddressTaken => ScanFailure.VpnAddressTaken,
                _ => kind,
            };
        return new ScanFailureInfo(kind, address, kind is ScanFailure.AddressTaken or ScanFailure.VpnAddressTaken or ScanFailure.NotInDns ? other : null);
    }

    /// <summary>Die Ursache des letzten gescheiterten Scans; null, wenn er geklappt hat oder noch keiner lief.</summary>
    public static ScanFailure? Of(Computer computer) => computer.LastScanError is null ? null : computer.LastScanFailure ?? ScanFailure.Failed;

    /// <summary>Kurz, für Listen und Benachrichtigungen; null, wenn der letzte Scan geklappt hat.</summary>
    public static string? Label(Computer computer, IStringLocalizer L) =>
        Of(computer) is { } kind ? Label(kind, computer.LastScanFailureName, L) : null;

    /// <summary>Kurz, für Listen und Benachrichtigungen: eine Ursache mit dem Rechner, der stattdessen antwortete.</summary>
    public static string Label(ScanFailure kind, string? answeringName, IStringLocalizer L) => kind switch
    {
        ScanFailure.Offline => L["offline"],
        ScanFailure.NotInDns => L["not in DNS"],
        ScanFailure.AddressTaken => answeringName is { } name ? L["address now with {0}", Short(name)] : L["address now with another computer"],
        ScanFailure.VpnUnreachable => L["VPN, not reachable"],
        ScanFailure.VpnAddressTaken => answeringName is { } name ? L["VPN address now with {0}", Short(name)] : L["VPN address reassigned"],
        ScanFailure.AgentOffline => L["agent not connected"],
        ScanFailure.AgentBusy => L["agent busy"],
        ScanFailure.AgentOnly => L["agent only"],
        ScanFailure.AccessDenied => L["access denied"],
        ScanFailure.Blocked => L["access blocked"],
        _ => L["failed"],
    };

    /// <summary>Was passiert ist und was zu tun ist, in ganzen Sätzen; null, wenn der letzte Scan geklappt hat.</summary>
    public static string? Explanation(Computer computer, IStringLocalizer L) =>
        Of(computer) is { } kind ? Explanation(kind, computer.LastScanFailureAddress, computer.LastScanFailureName, L) : null;

    /// <summary>Was passiert ist und was zu tun ist, in ganzen Sätzen.</summary>
    public static string Explanation(ScanFailure kind, string? address, string? answeringName, IStringLocalizer L)
    {
        var name = answeringName is { } n ? Short(n) : null;
        return kind switch
        {
            ScanFailure.Offline => address is null
                ? L["The computer did not answer: it is off, away or not on the network. Nothing to do – the next scan catches up once it is back."]
                : L["The computer did not answer at {0}: it is off, away or not on the network. Nothing to do – the next scan catches up once it is back.", address],
            ScanFailure.NotInDns => (name, address) switch
            {
                ({ } other, { } ip) => L["The DNS does not know the name, and at the last known address {0} the computer {1} answers now. Usually the computer has been off for a while or has left the network; once it is back, it registers itself in the DNS again.", ip, other],
                (_, { } ip) => L["The DNS does not know the name, and at the last known address {0} the computer did not answer. Usually it has been off for a while or has left the network; once it is back, it registers itself in the DNS again.", ip],
                _ => L["The DNS does not know the name, and no address of the computer is known. Usually it has been off for a while or has left the network; once it is back, it registers itself in the DNS again."],
            },
            ScanFailure.AddressTaken => name is null
                ? L["The DNS entry of the name points to {0}, but a different computer answers there (it rejected the name). The entry is stale: the address was given to another computer. Nothing to do – the computer registers its current address once it is back on the network.", address ?? "?"]
                : L["The DNS entry of the name points to {0}, but the computer {1} answers there. The entry is stale: the address was given to another computer. Nothing to do – the computer registers its current address once it is back on the network.", address ?? "?", name],
            ScanFailure.VpnUnreachable => L["The DNS entry points to {0}, an address of the VPN. Over the VPN the computer cannot be reached without the agent, or it has disconnected meanwhile. Install the agent on mobile computers: it connects outbound and needs neither the DNS nor open ports.", address ?? "?"],
            ScanFailure.VpnAddressTaken => name is null
                ? L["The DNS entry points to the VPN address {0}, which another computer has meanwhile. VPN addresses change owners within hours, and the old DNS entry stays behind. Install the agent on mobile computers: it needs no DNS.", address ?? "?"]
                : L["The DNS entry points to the VPN address {0}, which the computer {1} has meanwhile. VPN addresses change owners within hours, and the old DNS entry stays behind. Install the agent on mobile computers: it needs no DNS.", address ?? "?", name],
            ScanFailure.AgentOffline => L["The agent did not pick up the scan: the computer is off or the agent is not running. Nothing to do – the next scan catches up once the agent reports again."],
            ScanFailure.AgentBusy => L["The agent was busy with another job for longer than that job may take, so the scan did not get its turn. Nothing to do – the next scan catches up; if it happens again, look at the deployments of this computer."],
            ScanFailure.AgentOnly => L["Agentless access is switched off in the settings, and this computer has no agent. Install the agent, or allow agentless access in the settings."],
            ScanFailure.AccessDenied => L["The computer answers but refuses access: the stored credentials are wrong, locked, or lack local administrator rights on it."],
            ScanFailure.Blocked => address is null
                ? L["The computer answers, but the share ADMIN$, the service control or WinRM is blocked (firewall, file and printer sharing, endpoint protection)."]
                : L["The computer answers at {0}, but the share ADMIN$, the service control or WinRM is blocked (firewall, file and printer sharing, endpoint protection).", address],
            _ => L["The scan failed; the message below says why."],
        };
    }

    /// <summary>Der Rechnername ohne Domäne: in einer Zeile ist „PC-02“ lesbarer als der volle DNS-Name.</summary>
    public static string Short(string name) => System.Net.IPAddress.TryParse(name, out _) ? name : name.Split('.')[0];
}
