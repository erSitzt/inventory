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
            _ => string.Join(", ", a),
        };
    }

    public static string Severity(CablingSeverity severity, IStringLocalizer L) => severity switch
    {
        CablingSeverity.Important => L["Important"],
        CablingSeverity.Hint => L["Hint"],
        _ => L["Info"],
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
