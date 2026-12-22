using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.Extensions.Localization;

namespace Inventory.Server.Components;

/// <summary>Texte zur Verkabelungskarte: Befunde und Knotenarten, übersetzt für die Seite, englisch (PassthroughLocalizer) für das MCP-Werkzeug.</summary>
public static class CablingTexts
{
    public static string Title(CablingFinding finding, IStringLocalizer L)
    {
        var a = finding.Args;
        return finding.Code switch
        {
            CablingFindingCode.UnknownNeighbor => L["{0} is not in the inventory", a[0]],
            CablingFindingCode.VmsWithoutHost => a[0] == "1" ? L["{0}: virtual machine without a known host", a[1]] : L["{0} virtual machines without a known host", a[0]],
            CablingFindingCode.UnmanagedSwitch => L["{0} port {1}: {2} addresses, no LLDP neighbor", a[0], a[1], a[2]],
            CablingFindingCode.LegacySnmp => a[0] == "1" ? L["A device answers only SNMP v1/v2c"] : L["{0} devices answer only SNMP v1/v2c", a[0]],
            CablingFindingCode.NoMacTable => a[0] == "1" ? L["A switch without a MAC table"] : L["{0} switches without a MAC table", a[0]],
            CablingFindingCode.SnmpSilent => a[0] == "1" ? L["A device no longer answers SNMP"] : L["{0} devices no longer answer SNMP", a[0]],
            CablingFindingCode.SwitchMissed => a[0] == "1" ? L["A switch was not found in the last scan"] : L["{0} switches were not found in the last scan", a[0]],
            CablingFindingCode.UnknownAccessPoints => a[0] == "1" ? L["An access point is not in the inventory"] : L["{0} access points are not in the inventory", a[0]],
            CablingFindingCode.SelfLoop => L["{0} is connected to itself", a[0]],
            CablingFindingCode.StackCabling => a[1] == "split" ? L["{0}: the stack is split", a[0]]
                : a[2].Length > 0 ? L["{0}: a stacking cable has no link, the ring is open", a[0]]
                : L["{0}: stack cabled as a chain", a[0]],
            _ => finding.Code,
        };
    }

    public static string Detail(CablingFinding finding, IStringLocalizer L)
    {
        var a = finding.Args;
        return finding.Code switch
        {
            CablingFindingCode.UnknownNeighbor => a[3] is { Length: > 0 } address
                ? L["{0} reports it via LLDP at port {1}; management address {2}. Add the address to a device scan range to see its ports.", a[1], a[2], address]
                : L["{0} reports it via LLDP at port {1}. Add its address to a device scan range to see its ports.", a[1], a[2]],
            CablingFindingCode.VmsWithoutHost => a[2] is { Length: > 0 } host
                ? L["{0}: their addresses are at {1} port {2}, where only host {3} is connected, so they probably run there. Connect the hypervisor under Virtualization to know for sure.", a[1], a[3], a[4], host]
                : a[3] is { Length: > 0 }
                    ? L["{0}: their addresses are at {1} port {2}. Connect the hypervisor under Virtualization to know the host.", a[1], a[3], a[4]]
                    : L["{0}: not found at any switch port. Connect the hypervisor under Virtualization to know the host.", a[1]],
            CablingFindingCode.UnmanagedSwitch => L["Probably an unmanaged switch or a hub behind this port: the devices there share it."],
            CablingFindingCode.LegacySnmp => L["{0}. SNMPv3 users are configured, but these devices still answer the community, which travels in clear text.", a[1]],
            CablingFindingCode.NoMacTable => L["{0}. They answer SNMP but return no forwarding table (BRIDGE-MIB), so the devices at their ports are missing.", a[1]],
            CablingFindingCode.SnmpSilent => L["{0}. They answered SNMP before but not in the recent device scans, although they are reachable, so their ports and neighbors are missing or out of date. Check the SNMP access on the device for the Inventory server (community or user, allowed addresses).", a[1]],
            CablingFindingCode.SwitchMissed => L["{0}. The last scan of their range did not find them: switched off, removed or moved to another address? Delete them under Devices if they are gone.", a[1]],
            CablingFindingCode.SelfLoop => L["At port {0} the switch receives its own LLDP: a cable between two of its own ports. Without spanning tree that is a loop; if it is meant as an IRF or stacking link, the switch does not report it as one.", a[1]],
            CablingFindingCode.UnknownAccessPoints => a[2] is { Length: > 0 } subnets
                ? L["{0}. Switches report them via LLDP; their management addresses are in {1}. Add that range to a device scan to see them with model and state.", a[1], subnets]
                : L["{0}. Switches report them via LLDP. Add their addresses to a device scan range to see them with model and state.", a[1]],
            CablingFindingCode.StackCabling => a[2].Length > 0
                ? StackShape(a[1] == "split" ? Inventory.Core.StackShape.Split : Inventory.Core.StackShape.Chain, L) + " " + L["Without link: {0}.", DownCables(a[2], L)]
                : StackShape(a[1] == "split" ? Inventory.Core.StackShape.Split : Inventory.Core.StackShape.Chain, L),
            _ => string.Join(", ", a),
        };
    }

    /// <summary>Was die Verkabelung eines Stacks für den Ausfall eines Kabels bedeutet.</summary>
    public static string StackShape(StackShape shape, IStringLocalizer L) => shape switch
    {
        Inventory.Core.StackShape.Ring => L["Ring: one cable may fail without splitting the stack."],
        Inventory.Core.StackShape.Mesh => L["Every member has more than one way to the others: one cable may fail without splitting the stack."],
        Inventory.Core.StackShape.Chain => L["Chain: if one of the cables fails, the stack splits. A cable between the two ends closes the ring."],
        _ => L["Not all members are connected: the stack is split."],
    };

    /// <summary>„Mitglied 2, Port 1 – Mitglied 3, Port 2“ aus „2.1-3.2“ (Port leer = unbekannt), mehrere mit „;“ getrennt.</summary>
    private static string DownCables(string list, IStringLocalizer L) => string.Join(", ", list.Split(';').Select(cable =>
    {
        var ends = cable.Split('-').Select(end => end.Split('.') is [var member, { Length: > 0 } port] ? L["Member {0}, port {1}", member, port].Value
            : L["Member {0}", end.Split('.')[0]].Value);
        return string.Join(" – ", ends);
    }));

    public static string Severity(CablingSeverity severity, IStringLocalizer L) => severity switch
    {
        CablingSeverity.Important => L["Important"],
        CablingSeverity.Hint => L["Hint"],
        _ => L["Info"],
    };

    /// <summary>Was an einem Port hängt, als Kategorie (Legende, Kopf des Ports).</summary>
    public static string Category(string category, IStringLocalizer L, Display display) => category switch
    {
        CablingPortCategory.Uplink => L["Uplink"],
        CablingPortCategory.Host => L["Host with VMs"],
        CablingPortCategory.Vms => L["VMs without a known host"],
        CablingPortCategory.Many => L["Many addresses, no LLDP"],
        CablingPortCategory.Phone => display.DeviceKind(DeviceKind.Phone),
        CablingPortCategory.AccessPoint => display.DeviceKind(DeviceKind.AccessPoint),
        CablingPortCategory.Computer => L["Computer"],
        CablingPortCategory.Device => L["Device"],
        CablingPortCategory.Unknown => L["Outside the inventory"],
        _ => L["Free"],
    };

    /// <summary>Wer am Port hängt, in wenigen Worten.</summary>
    public static string Who(CablingPort port, IStringLocalizer L)
    {
        string More(string first) => port.Others.Count == 0 ? first : L["{0} and {1} more", first, port.Others.Count];
        return port.Category switch
        {
            CablingPortCategory.Uplink => port.Title is { } upper ? port.Neighbor?.Port is { } remote ? L["{0} · port {1}", upper, remote] : upper : L["Uplink"],
            CablingPortCategory.Host => port.Title ?? L["Host with VMs"],
            CablingPortCategory.Vms => port.Title is { } vm ? More(vm) : L["VMs without a known host"],
            CablingPortCategory.Many => L["{0} MAC addresses", port.Macs.Count],
            CablingPortCategory.Phone => port.Others.Count > 0 ? L["{0} · behind it {1}", port.Title ?? "?", string.Join(", ", port.Others)] : port.Title ?? "?",
            CablingPortCategory.AccessPoint => Clients(port) is > 0 and var clients ? L["{0} · {1} WLAN clients", port.Title ?? "?", clients] : port.Title ?? "?",
            CablingPortCategory.Computer => port.Title is { } computer ? More(computer) : L["Computer without permission"],
            CablingPortCategory.Device => More(port.Title ?? "?"),
            CablingPortCategory.Unknown => port.Title ?? (port.Macs.Count == 1 ? L["Unknown device"] : L["{0} unknown addresses", port.Macs.Count]),
            _ => port.Up == true ? L["Link up, no address learned"] : L["Free"],
        };
    }

    /// <summary>Adressen am Port eines Access Points, ohne seine eigene.</summary>
    private static int Clients(CablingPort port) => port.Macs.Count(m => !(m.Kind is CablingOwner.Device or CablingOwner.Neighbor && m.Name == port.Title));

    /// <summary>Erklärung zum Port unter der Liste der Adressen; null = nichts zu sagen.</summary>
    public static string? Note(CablingPort port, IStringLocalizer L) => port.Category switch
    {
        CablingPortCategory.Uplink => L["Uplink: the {0} addresses here belong to the devices behind it and count where they are connected.", port.Transit],
        CablingPortCategory.Host => port.Macs.Any(m => m.Guess)
            ? L["Hypervisor host: its virtual machines use this port. Some of them no hypervisor reports; their addresses here suggest they run on this host."]
            : L["Hypervisor host: its virtual machines use this port; their addresses count to the host, not as devices of their own."],
        CablingPortCategory.Vms => L["Virtual machines whose host nobody reports. Connect the hypervisor under Virtualization to know it."],
        CablingPortCategory.Many => L["No LLDP neighbor but {0} addresses: probably an unmanaged switch or a hub behind this port.", port.Macs.Count],
        CablingPortCategory.Unknown when port.Neighbor is { Known: false } neighbor => neighbor.Address is { } address
            ? L["{0} reports itself via LLDP but is not in the inventory. Add {1} to a device scan range to see its ports.", neighbor.Name, address]
            : L["{0} reports itself via LLDP but is not in the inventory.", neighbor.Name],
        CablingPortCategory.Unknown => L["These addresses belong to no computer and no device in the inventory."],
        CablingPortCategory.Phone when port.Others.Count > 0 => L["The computer is connected through the phone (its PC port)."],
        CablingPortCategory.AccessPoint => L["Addresses at this port are WLAN clients of the access point."],
        CablingPortCategory.Free => port.Up == true
            ? L["The link is up, but the switch has learned no address here."]
            : L["No address learned: the port is free or the device is switched off."],
        _ => port.Transit > 0 ? L["{0} more addresses were learned here but are connected closer at another port.", port.Transit] : null,
    };

    /// <summary>Was eine Adresse am Port ist.</summary>
    public static string Owner(CablingPortMac mac, IStringLocalizer L, Display display) => mac.Kind switch
    {
        CablingOwner.Host => L["Hypervisor host"],
        CablingOwner.Vm => mac.Detail is { Length: > 0 } host ? mac.Guess ? L["VM, probably on {0}", host] : L["VM on {0}", host] : L["VM, host unknown"],
        CablingOwner.Computer => Enum.TryParse<ChassisKind>(mac.Icon, out var role) ? display.ChassisRole(role) : L["Computer"],
        CablingOwner.Device => Enum.TryParse<DeviceKind>(mac.Icon, out var kind) ? display.DeviceKind(kind) : L["Device"],
        CablingOwner.Neighbor => L["LLDP neighbor, not in the inventory"],
        CablingOwner.Hidden => L["Computer without permission"],
        _ => L["not in the inventory"],
    };

    /// <summary>Eine Aussage der Pfadsuche als Satz.</summary>
    public static string Statement(CablingStatement statement, IStringLocalizer L)
    {
        var a = statement.Args;
        return statement.Code switch
        {
            CablingTraceCode.AtPort => (a[3].Length > 0 ? L["{0} is connected to {1}, port {2}, VLAN {3}.", a[0], a[1], a[2], a[3]] : L["{0} is connected to {1}, port {2}.", a[0], a[1], a[2]])
                + (a[4].Length == 0 ? "" : " " + (a[5] == nameof(DeviceKind.AccessPoint) ? L["It is in the WLAN of the access point {0}.", a[4]] : L["It hangs behind the phone {0}.", a[4]])),
            CablingTraceCode.OnHost => L["{0} runs on {1}; {1} is connected to {2}, port {3}.", a[0], a[1], a[2], a[3]],
            CablingTraceCode.OnHostWithoutPort => L["{0} runs on {1}, but where {1} is connected is not known.", a[0], a[1]],
            CablingTraceCode.GuessedHost => L["{0} is virtual, but no hypervisor reports it. Its address is at {2}, port {3}, where only {1} is connected: it probably runs there.", a[0], a[1], a[2], a[3]],
            CablingTraceCode.VmAtPort => L["{0} is virtual and its host is unknown; its address is at {1}, port {2}.", a[0], a[1], a[2]],
            CablingTraceCode.Infrastructure => a[2] == "1" ? L["{0} is connected directly to {1}.", a[0], a[1]] : L["{0} reaches {1} over {2} links.", a[0], a[1], a[2]],
            CablingTraceCode.Root => L["{0} is at the top of the cabling.", a[0]],
            CablingTraceCode.Neighbor => L["{0} reports itself via LLDP at {1}, port {2}, but is not in the inventory.", a[0], a[1], a[2]],
            CablingTraceCode.UnknownMac => L["The address {0} is at {1}, port {2}; it belongs to nothing in the inventory.", a[0], a[1], a[2]],
            CablingTraceCode.Missing => L["{0} is in no MAC table.", a[0]],
            CablingTraceCode.MacLearned => a[4].Length > 0
                ? L["{0} has learned the MAC address {1} of {2} at port {3}, VLAN {4}.", a[0], a[1], a[2], a[3], a[4]]
                : L["{0} has learned the MAC address {1} of {2} at port {3}.", a[0], a[1], a[2], a[3]],
            CablingTraceCode.HiddenMac => L["The address {0} is at {1}, port {2}; it belongs to a computer you may not see.", a[0], a[1], a[2]],
            CablingTraceCode.MacSeen => L["{0} has learned the address {1} at port {2}.", a[0], a[1], a[2]],
            CablingTraceCode.MacOnly => L["{0} has learned the address {1} at port {2}; it belongs to no computer and no device in the inventory.", a[0], a[1], a[2]],
            CablingTraceCode.LldpReported => a[3].Length > 0
                ? L["{0} reports {2} via LLDP at port {1} (its port {3}).", a[0], a[1], a[2], a[3]]
                : L["{0} reports {2} via LLDP at port {1}.", a[0], a[1], a[2]],
            CablingTraceCode.Via => a[2] == nameof(DeviceKind.AccessPoint)
                ? L["At port {0} the access point {1} reports itself via LLDP; addresses there are its WLAN clients.", a[0], a[1]]
                : L["At port {0} the phone {1} reports itself via LLDP; {2} is connected through the phone.", a[0], a[1], a[3]],
            CablingTraceCode.HostReports => L["The hypervisor reports {0} as a virtual machine of {1}.", a[0], a[1]],
            CablingTraceCode.HostGuess => L["No hypervisor reports {0}; its address is at port {3} of {2}, where otherwise only {1} is connected.", a[0], a[1], a[2], a[3]],
            CablingTraceCode.HostPort => L["{1} has learned addresses of {0} or its virtual machines at port {2}.", a[0], a[1], a[2]],
            CablingTraceCode.LinkLldp => a[1].Length > 0
                ? L["Port {1} of {0} leads to port {3} of {2}; LLDP reports it.", a[0], a[1], a[2], a[3]]
                : L["{0} leads to port {2} of {1}; LLDP reports it.", a[0], a[2], a[3]],
            CablingTraceCode.LinkMac => L["{1} has learned the address of {0} at port {2}.", a[0], a[1], a[2]],
            CablingTraceCode.NoMac => L["No MAC address is known for {0}; the inventory scan reports it with the network adapters.", a[0]],
            CablingTraceCode.Offline => L["{0} is not reachable right now. Switches forget an address after a few minutes without traffic; once it is online again, the next device scan finds it.", a[0]],
            CablingTraceCode.NotLearned => L["None of the {1} switches with a MAC table has learned {0}.", a[0], a[1]],
            CablingTraceCode.Unmanaged => L["Behind an unmanaged switch? {0} port {1} has {2} addresses without an LLDP neighbor.", a[0], a[1], a[2]],
            CablingTraceCode.OutsideNeighbor => L["A switch outside the device scan? {0} reports itself at {1} port {2} but is not in the inventory, so its ports are unknown.", a[0], a[1], a[2]],
            CablingTraceCode.NoMacTable => L["Switches without a MAC table: {0}.", a[0]],
            CablingTraceCode.SnmpSilent => L["No longer answering SNMP, so their MAC tables are missing or out of date: {0}.", a[0]],
            _ => string.Join(", ", a),
        };
    }

    /// <summary>Woher eine Verbindung des Pfads bekannt ist, als kurzes Etikett.</summary>
    public static string How(CablingHopLink link, CablingHop upper, IStringLocalizer L) => link.How switch
    {
        CablingLinkKind.Lldp => "LLDP",
        CablingLinkKind.Mac => L["MAC table"],
        "via" => upper.Icon == nameof(DeviceKind.AccessPoint) ? L["WLAN"] : L["PC port"],
        "vm" => L["Hypervisor"],
        _ => L["guessed"],
    };

    /// <summary>Was ein Glied des Pfads ist.</summary>
    public static string Kind(CablingHop hop, IStringLocalizer L, Display display) => hop.Kind switch
    {
        CablingOwner.Host => hop.Guess ? L["Host, guessed"] : L["Hypervisor host"],
        CablingOwner.Vm => L["Virtual machine"],
        CablingOwner.Computer => Enum.TryParse<ChassisKind>(hop.Icon, out var role) ? display.ChassisRole(role) : L["Computer"],
        CablingOwner.Neighbor => L["not in the inventory"],
        CablingOwner.Unknown => L["Unknown device"],
        CablingOwner.Hidden => L["Computer without permission"],
        _ => Enum.TryParse<DeviceKind>(hop.Icon, out var kind) ? display.DeviceKind(kind) : L["Device"],
    };

    /// <summary>Was ein Knoten ist, kurz: Geräteart, „Host“, „Rechner“ …</summary>
    public static string Kind(CablingNode node, IStringLocalizer L, Display display) => node.Type switch
    {
        CablingNodeType.Host => L["Hypervisor host"],
        CablingNodeType.Computers => L["Computers at this switch"],
        CablingNodeType.Devices => Enum.TryParse<DeviceKind>(node.Icon, out var group) ? L["{0} at this switch", display.DeviceKind(group)] : node.Icon,
        CablingNodeType.Vms => L["Virtual machines, host unknown"],
        CablingNodeType.Neighbor => L["LLDP neighbor, not in the inventory"],
        _ => Enum.TryParse<DeviceKind>(node.Icon, out var kind) ? display.DeviceKind(kind) : node.Icon,
    };
}
