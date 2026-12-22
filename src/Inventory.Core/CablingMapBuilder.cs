using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Knotenarten der Verkabelungskarte.</summary>
public static class CablingNodeType
{
    /// <summary>Ein gescanntes Netzwerkgerät: Switch, Router, Firewall oder ein Endgerät an einem Port.</summary>
    public const string Device = "device";
    /// <summary>Ein Gerät, das sich per LLDP als Switch oder Router meldet, aber nicht im Inventar ist.</summary>
    public const string Neighbor = "neighbor";
    /// <summary>Ein Hypervisor-Host; seine VMs zählen zu ihm.</summary>
    public const string Host = "host";
    /// <summary>Die Rechner an einem Switch.</summary>
    public const string Computers = "computers";
    /// <summary>Virtuelle Rechner, deren Host niemand meldet.</summary>
    public const string Vms = "vms";
    /// <summary>Gleichartige Endgeräte an einem Switch (ab <see cref="CablingMapBuilder.GroupDevices"/>), z. B. alle Telefone.</summary>
    public const string Devices = "devices";
}

/// <summary>Woher eine Verbindung bekannt ist.</summary>
public static class CablingLinkKind
{
    public const string Lldp = "lldp";
    public const string Mac = "mac";
    /// <summary>Abgeleitet: VMs ohne bekannten Host, deren Adressen an dem Port stehen, an dem nur dieser Host hängt.</summary>
    public const string Guess = "guess";
}

public enum CablingSeverity
{
    Important,
    Hint,
    Info,
}

/// <summary>Arten von Befunden; die Oberfläche formuliert sie aus den Argumenten.</summary>
public static class CablingFindingCode
{
    /// <summary>Args: Name des Nachbarn, meldender Switch, Port, Verwaltungsadresse (leer = keine).</summary>
    public const string UnknownNeighbor = "unknown-neighbor";
    /// <summary>Args: Anzahl, Namen (bis zu drei), vermuteter Host (leer = keiner), Switch, Ports (beide leer = an keinem Port gefunden).</summary>
    public const string VmsWithoutHost = "vms-without-host";
    /// <summary>Args: Switch, Port, Zahl der Adressen.</summary>
    public const string UnmanagedSwitch = "unmanaged-switch";
    /// <summary>Args: Anzahl, Namen (bis zu fünf).</summary>
    public const string LegacySnmp = "legacy-snmp";
    /// <summary>Args: Anzahl, Namen (bis zu fünf).</summary>
    public const string NoMacTable = "no-mac-table";
    /// <summary>Args: Switch, Form (chain, split), Kabel ohne Link als „Mitglied.Port-Mitglied.Port“, mit „;“ getrennt (Port leer = unbekannt).</summary>
    public const string StackCabling = "stack-cabling";
    /// <summary>Args: Anzahl, Namen (bis zu fünf). Geräte, die früher auf SNMP geantwortet haben, in den letzten Scans aber nicht mehr.</summary>
    public const string SnmpSilent = "snmp-silent";
    /// <summary>Args: Anzahl, Namen (bis zu fünf). Switches, die der letzte Scan ihres Bereichs nicht mehr gefunden hat.</summary>
    public const string SwitchMissed = "switch-missed";
    /// <summary>Access Points außerhalb des Inventars, zusammengefasst. Args: Anzahl, bis zu fünf Namen, ihre Verwaltungsnetze.</summary>
    public const string UnknownAccessPoints = "unknown-access-points";
    /// <summary>Ein Switch hört sich selbst per LLDP an Ports, die keine IRF-Ports sind. Args: Switch, Ports.</summary>
    public const string SelfLoop = "self-loop";
}

/// <summary>Warum die Ports eines Switches fehlen oder alt sind.</summary>
public enum CablingSwitchIssue
{
    /// <summary>Der letzte Scan seines Bereichs hat ihn nicht gefunden.</summary>
    Missed,
    /// <summary>Er hat früher auf SNMP geantwortet, in den letzten Scans aber nicht mehr.</summary>
    SnmpSilent,
    /// <summary>Er hat nie auf SNMP geantwortet (als Switch eingeordnet von Hand oder über LLDP).</summary>
    NoSnmp,
    /// <summary>Er antwortet auf SNMP, meldet aber keine Ports.</summary>
    NoPorts,
}

/// <summary>Ein Switch der Karte, dessen Ports fehlen oder alt sind.</summary>
/// <param name="Since">Bei <see cref="CablingSwitchIssue.Missed"/> zuletzt gesehen, bei <see cref="CablingSwitchIssue.SnmpSilent"/> die letzte
/// SNMP-Antwort (null = vor der Zeit, seit der Inventory sie festhält); sonst null.</param>
/// <param name="HasPorts">Es gibt Ports von früher; ohne sie fehlt der Switch in der Port-Ansicht, außer mit diesem Hinweis.</param>
/// <param name="Address">Seine Adresse, damit er auch ohne Knoten in der Karte zu finden ist.</param>
public sealed record CablingSwitchNote(int Switch, string Name, CablingSwitchIssue Issue, DateTime? Since, bool HasPorts, string? Address = null);

/// <param name="Icon">Art des Geräts (<see cref="DeviceKind"/>), "Hypervisor", "Desktop" für Rechner, "VirtualMachine" für VMs.</param>
/// <param name="Count">Bei Rechnern und VMs die Anzahl, bei Hosts die Zahl ihrer VMs.</param>
/// <param name="Vlans">Die VLANs, in denen der Knoten Adressen hat.</param>
/// <param name="Search">Weitere Namen und Adressen, unter denen die Suche den Knoten findet (bei Gruppen die der Mitglieder).</param>
/// <param name="Aliases">Bei einem Gerät unter mehreren Adressen (<see cref="DeviceGroups"/>) die übrigen Adressen.</param>
public sealed record CablingNode(string Id, string Type, string Label, string Icon, string? Address = null, string? Href = null, bool Online = true,
    int Count = 0, IReadOnlyList<int>? Vlans = null, string? Search = null, int? DeviceId = null, int? SnmpVersion = null, string? SnmpUser = null,
    IReadOnlyList<string>? Aliases = null);

/// <param name="SourcePort">Port(s) an der Quelle, durch Komma getrennt.</param>
/// <param name="TargetPort">Port(s) am Ziel, soweit bekannt.</param>
public sealed record CablingEdge(string Source, string Target, string Kind, string? SourcePort = null, string? TargetPort = null);

/// <summary>Ein Rechner, eine VM oder eine Adresse in einer Gruppe oder unter einem Host.</summary>
/// <param name="Icon">Rolle des Rechners (<see cref="ChassisKind"/>).</param>
/// <param name="Switch">Der Switch, an dem er gefunden wurde; null = an keinem Port.</param>
/// <param name="Via">Telefon oder Access Point am selben Port, über das er angeschlossen ist.</param>
public sealed record CablingMember(string Name, string Icon, string? Href, string? Switch, string? Port, int? Vlan, string? Via, bool Online);

public sealed record CablingFinding(string Code, CablingSeverity Severity, IReadOnlyList<string> Nodes, IReadOnlyList<string> Args);

/// <param name="OccupiedPorts">Ports mit einem Gerät, Rechner oder LLDP-Nachbarn.</param>
/// <param name="Hosts">Alle bekannten Hypervisor-Hosts, auch die ohne Port in der Karte.</param>
/// <param name="VirtualMachines">Alle VMs: die der Hosts und die inventarisierten ohne bekannten Host, auch ohne Port.</param>
/// <param name="VmsWithoutHost">Inventarisierte VMs ohne bekannten Host, mit oder ohne Port.</param>
/// <summary>Was ein Gerät mit Ports über seine Hardware meldet.</summary>
/// <param name="Members">Mitglieder eines Stacks mit ihrem Modell; leer = einzelnes Gerät.</param>
/// <param name="Stack">Der Stack mit seinen Kabeln, wenn das Gerät einer ist: bestimmt die Reihenfolge der Mitglieder und die Kabel der Zeichnung.</param>
/// <param name="Places">Standorte der Stack-Mitglieder, in Inventory gepflegt, mit oberster Höheneinheit.</param>
/// <param name="SysLocation">Der Standort, den der Switch meldet (bei Stacks einer für alle Mitglieder).</param>
/// <param name="Platform">Betriebssystem, für den Befehl, der die sysLocation setzt.</param>
public sealed record CablingHardware(string? Model, IReadOnlyList<(int Number, string? Model)> Members, IReadOnlyList<SwitchPartInfo> Parts,
    SwitchStack? Stack = null, IReadOnlyDictionary<int, (string Location, int? RackUnit)>? Places = null, string? SysLocation = null,
    SwitchPlatform Platform = SwitchPlatform.Unknown);

public sealed record CablingMap(List<CablingNode> Nodes, List<CablingEdge> Edges, Dictionary<string, List<CablingMember>> Members,
    List<CablingFinding> Findings, int OccupiedPorts, int Hosts = 0, int VirtualMachines = 0, int VmsWithoutHost = 0)
{
    public static CablingMap Empty { get; } = new([], [], [], [], 0);

    /// <summary>Die Ports der Switches, Router und Firewalls in der Karte und was an jedem hängt.</summary>
    public IReadOnlyList<CablingPort> Ports { get; init; } = [];

    /// <summary>Wo jeder Rechner, jedes Gerät, jeder Host und jeder LLDP-Nachbar außerhalb des Inventars angeschlossen ist.</summary>
    public IReadOnlyList<CablingLocation> Locations { get; init; } = [];

    /// <summary>Geräte, die mit einem anderen eins sind (<see cref="DeviceGroups"/>): ihre Id und die des Geräts, das für sie in der Karte steht.</summary>
    public IReadOnlyDictionary<int, int> SameAs { get; init; } = new Dictionary<int, int>();

    /// <summary>Switches der Karte, deren Ports fehlen oder alt sind, mit dem Grund; nach Namen.</summary>
    public IReadOnlyList<CablingSwitchNote> SwitchNotes { get; init; } = [];

    /// <summary>Das Gerät, das in der Karte für dieses steht: es selbst oder das Hauptgerät seiner Gruppe.</summary>
    public int Shown(int device) => SameAs.GetValueOrDefault(device, device);

    /// <summary>Modell, Stack-Mitglieder und Teile der Geräte mit Ports, je Geräte-Id: Grundlage der Port-Layouts.</summary>
    public IReadOnlyDictionary<int, CablingHardware> Hardware { get; init; } = new Dictionary<int, CablingHardware>();

    /// <summary>Die Vorlagen, nach denen <see cref="Front"/> zeichnet: die eigenen vor den mitgelieferten; null = nur die mitgelieferten.</summary>
    public IReadOnlyList<SwitchLayout>? Layouts { get; init; }

    /// <summary>Vorder- und Rückseite eines Switches nach den Vorlagen seiner Modelle; leer = keine Vorlage passt.</summary>
    /// <param name="layouts">Statt <see cref="Layouts"/>, etwa mit dem Entwurf des Editors.</param>
    /// <remarks>
    /// Stack-Mitglieder in der Reihenfolge ihres Rings (<see cref="SwitchStacks.Order"/>), die eines Standorts nach Höheneinheit
    /// (<see cref="SwitchStacks.Arrange"/>); sonst nach Nummer.
    /// </remarks>
    public SwitchFront Front(int device, IReadOnlyList<SwitchLayout>? layouts = null)
    {
        if (Hardware.GetValueOrDefault(device) is not { } hardware)
            return SwitchFront.None;
        var members = hardware.Members;
        if (hardware.Stack is { } stack)
        {
            var ring = SwitchStacks.Arrange(SwitchStacks.Order(stack), hardware.Places ?? new Dictionary<int, (string Location, int? RackUnit)>());
            var order = ring.Select((number, index) => (number, index)).ToDictionary(x => x.number, x => x.index);
            members = [.. members.OrderBy(m => order.GetValueOrDefault(m.Number, int.MaxValue)).ThenBy(m => m.Number)];
        }
        return SwitchFaces.Build(hardware.Model, members, Ports.Where(p => p.Switch == device).Select(p => p.Name), hardware.Parts, layouts ?? Layouts);
    }

    /// <summary>
    /// Befund zu einem Stack, dessen Verkabelung den Ausfall eines Kabels nicht mehr verkraftet: geteilt (wichtig), eine Kette mit einem Kabel
    /// ohne Link, also ein offener Ring (wichtig), oder als Kette verkabelt (Hinweis). Ring und Masche ergeben keinen.
    /// </summary>
    public static CablingFinding? StackFinding(int device, string name, SwitchStack stack)
    {
        if (stack.Shape is StackShape.Ring or StackShape.Mesh)
            return null;
        // Nur Kabel ohne Link; ein widersprochenes (veraltete Nachbartabelle) ist kein gezogenes Kabel und steht orange in der Ansicht.
        var down = stack.Cables.Where(c => c.ToMember is not null && !c.Disputed && !c.Up)
            .Select(c => FormattableString.Invariant($"{c.From.Member}.{c.From.Port}-{c.ToMember}.{c.ToPort}")).ToList();
        var severity = stack.Shape == StackShape.Split || down.Count > 0 ? CablingSeverity.Important : CablingSeverity.Hint;
        return new CablingFinding(CablingFindingCode.StackCabling, severity, [CablingMapBuilder.DeviceNode(device)],
            [name, stack.Shape == StackShape.Split ? "split" : "chain", string.Join(";", down)]);
    }

    public int Switches => Nodes.Count(n => n.Type == CablingNodeType.Device && n.Icon == nameof(DeviceKind.Switch));
    public int Computers => Nodes.Where(n => n.Type == CablingNodeType.Computers).Sum(n => n.Count);
    public int Endpoints => Nodes.Count(n => n.Type == CablingNodeType.Device && !CablingMapBuilder.IsInfrastructure(n.Icon))
        + Nodes.Where(n => n.Type == CablingNodeType.Devices).Sum(n => n.Count) + Computers;
}

/// <summary>Ein gescanntes Gerät, wie die Verkabelungskarte es braucht.</summary>
/// <param name="ChassisId">Die LLDP-Chassis-ID, die das Gerät selbst meldet.</param>
/// <param name="ComputerId">Gehört das Gerät zu einem inventarisierten Rechner, steht dieser als Rechner in der Karte.</param>
/// <param name="Aliases">Die übrigen Adressen, wenn es dasselbe Gerät wie andere ist (<see cref="DeviceGroups"/>); setzt die Karte selbst.</param>
/// <param name="AliasMacs">Die MAC-Adressen dieser anderen Geräte.</param>
public sealed record CablingDevice(int Id, string Name, DeviceKind Kind, string IpAddress, string? MacAddress, string? ChassisId, bool Online,
    bool SnmpResponded, int? SnmpVersion, string? SnmpUser, int? ComputerId, IReadOnlyList<string>? Aliases = null, IReadOnlyList<string>? AliasMacs = null)
{
    /// <summary>Zuletzt im Scan gesehen; null = unbekannt.</summary>
    public DateTime? LastSeenUtc { get; init; }
    /// <summary>Zuletzt auf SNMP geantwortet; null = nicht, seit Inventory das festhält.</summary>
    public DateTime? SnmpSeenUtc { get; init; }
    /// <summary>Hat früher auf SNMP geantwortet, in den letzten Scans aber nicht mehr (<see cref="NetworkDevice.SnmpSilent"/>).</summary>
    public bool SnmpSilent { get; init; }
    /// <summary>Der letzte Scan seines Bereichs hat es nicht gefunden (<see cref="NetworkDevice.Missed"/>); <see cref="Online"/> sagt nur, ob es antwortet.</summary>
    public bool Missed { get; init; }

    /// <summary>Die eigene MAC-Adresse und die der anderen Geräte, die es auch ist.</summary>
    public IEnumerable<string> Macs => AliasMacs is null ? MacAddress is null ? [] : [MacAddress] : AliasMacs.Prepend(MacAddress).OfType<string>();
}

/// <param name="Macs">Die MAC-Adressen seiner Netzwerkkarten in der gemeinsamen Schreibweise.</param>
/// <param name="HostKey">Der Host, auf dem er als VM läuft (Schlüssel wie <see cref="CablingHost.Key"/>); null = keiner bekannt.</param>
public sealed record CablingComputer(int Id, string Name, bool Online, ChassisKind Role, IReadOnlyList<string> Macs, bool IsVirtual, string? HostKey,
    string? Address = null);

/// <param name="Key">"c" + Rechner-Id bei inventarisierten Hyper-V-Hosts, "v" + Host-Id bei Hosts aus vCenter oder XCP-ng.</param>
/// <param name="ComputerId">Bei Hyper-V der Host als Rechner: seine eigenen Adressen zeigen, wo er angeschlossen ist.</param>
/// <param name="Address">IP-Adresse oder Name, unter dem ein gescanntes Gerät der Host ist (ESXi im Gerätescan).</param>
public sealed record CablingHost(string Key, string Name, string? Cluster, string? Href, IReadOnlyList<CablingVm> Vms, int? ComputerId = null,
    string? Address = null);

/// <param name="ComputerId">Der inventarisierte Gast; null = nicht inventarisiert.</param>
public sealed record CablingVm(string Name, int? ComputerId, bool? Running);

/// <summary>
/// Baut die Verkabelungskarte: Switches, Router und Firewalls mit ihren LLDP-Verbindungen, darunter an den Ports die Endgeräte,
/// Rechner und Hypervisor-Hosts aus den MAC-Tabellen. VMs zählen zu ihrem Host; steht die Adresse einer VM ohne bekannten Host
/// an einem Port, an dem nur ein Host hängt, wird dieser als ihr Host vermutet. Dazu die Befunde: LLDP-Nachbarn außerhalb des
/// Inventars, VMs ohne Host, Ports mit vielen Adressen ohne LLDP, Geräte nur mit SNMP v1/v2c, Switches ohne MAC-Tabelle.
/// </summary>
public static class CablingMapBuilder
{
    /// <summary>Ab so vielen Adressen an einem Port ohne LLDP-Nachbarn hängt dort vermutlich ein Switch ohne Verwaltung.</summary>
    public const int UnmanagedSwitchMacs = 5;

    /// <summary>Ab so vielen Endgeräten einer Art an einem Switch zeigt die Karte sie als einen Knoten.</summary>
    public const int GroupDevices = 3;

    public static bool IsInfrastructure(DeviceKind kind) => kind is DeviceKind.Switch or DeviceKind.Router or DeviceKind.Firewall;

    public static bool IsInfrastructure(string icon) => Enum.TryParse<DeviceKind>(icon, out var kind) && IsInfrastructure(kind);

    public static string DeviceNode(int id) => "d" + id;

    /// <summary>Die gespeicherte SNMP-Version als Text (0 = v1, 1 = v2c, 3 = v3).</summary>
    public static string SnmpLabel(int version) => version switch { 0 => "v1", 1 => "v2c", _ => "v3" };

    /// <param name="switchPorts">Die Portlisten der Switches (auch freie Ports).</param>
    /// <param name="hiddenMacs">Adressen von Rechnern, die der Benutzer nicht sehen darf: an den Ports ohne Namen.</param>
    /// <param name="sameDevice">Geräte unter mehreren Adressen (<see cref="DeviceGroups.Build"/>): je Gruppe ein Knoten. Die Adressen
    /// der Gruppe stehen am Knoten; nicht sichtbare Geräte vorher mit <see cref="DeviceGroups.Restrict"/> herausnehmen.</param>
    public static CablingMap Build(IReadOnlyList<CablingDevice> devices, IReadOnlyList<DeviceNeighbor> neighbors, IReadOnlyList<DevicePortMac> portMacs,
        IReadOnlyList<CablingComputer> computers, IReadOnlyList<CablingHost> hosts, bool v3Configured,
        IReadOnlyList<DevicePort>? switchPorts = null, IReadOnlySet<string>? hiddenMacs = null, IReadOnlyList<DeviceGroup>? sameDevice = null)
    {
        var sameAs = Collapse(sameDevice ?? [], ref devices, ref neighbors, ref portMacs, ref switchPorts);
        // Rechner, die selbst LLDP senden (Linux mit lldpd, manche Netzwerkkarten und Docks): Nennt ein Nachbar den Namen genau eines
        // Rechners, ist er dieser Rechner, und die MAC, die er meldet, gehört ihm, auch wenn kein Scan die Karte kennt.
        var lldpComputers = LldpComputers(neighbors, computers);
        if (lldpComputers.Count > 0)
        {
            var reported = lldpComputers.GroupBy(p => p.Value.Id).ToDictionary(g => g.Key,
                g => g.SelectMany(p => new[] { p.Key.ChassisId, p.Key.PortId }).Select(WakeOnLan.NormalizeMac).OfType<string>().ToList());
            computers = [.. computers.Select(c => reported.TryGetValue(c.Id, out var macs) && macs.Count > 0
                ? c with { Macs = [.. c.Macs.Concat(macs).Distinct(StringComparer.OrdinalIgnoreCase)] } : c)];
        }
        var deviceById = devices.ToDictionary(d => d.Id);
        var edges = new List<CablingEdge>();
        var extra = new List<CablingNode>();
        var members = new Dictionary<string, List<CablingMember>>();
        var findings = new List<CablingFinding>();
        var vlans = new Dictionary<string, SortedSet<int>>();
        var used = new HashSet<int>();
        var ports = PortNameComparer.Instance;
        string Name(int id) => deviceById[id].Name;
        string Join(IEnumerable<string> values) => string.Join(", ", values.Distinct().OrderBy(p => p, ports));
        void Vlan(string node, int? vlan)
        {
            if (vlan is not { } value)
                return;
            if (!vlans.TryGetValue(node, out var set))
                vlans[node] = set = [];
            set.Add(value);
        }

        // Hosts, die der Gerätescan als Gerät kennt (ESXi): Sie stehen als Host in der Karte, nicht als Gerät.
        var hostByDevice = new Dictionary<int, string>();
        foreach (var device in devices.Where(d => d.Kind == DeviceKind.Hypervisor))
            if (hosts.FirstOrDefault(h => SameHost(h, device)) is { } host)
                hostByDevice[device.Id] = host.Key;
        var hostPorts = hosts.ToDictionary(h => h.Key, _ => new HashSet<(int Switch, string Port)>());
        // Per LLDP gemeldete Host-Anschlüsse je Switch, mit dem Port auf der Seite des Hosts (z. B. vmnic0).
        var lldpHosts = new Dictionary<(string Host, int Switch), string?>();

        // LLDP zwischen Geräten im Inventar. Eine Verbindung je Paar; die Meldungen eines Switches gehen vor, die Ports der
        // Gegenseite kommen aus deren eigener Meldung (ihre Portnamen), sonst aus der Portbeschreibung, die der Nachbar sendet.
        var reports = neighbors.Where(n => n.NeighborDeviceId is { } other && other != n.NetworkDeviceId
            && deviceById.ContainsKey(n.NetworkDeviceId) && deviceById.ContainsKey(other)).ToList();
        foreach (var pair in reports.GroupBy(n => (Math.Min(n.NetworkDeviceId, n.NeighborDeviceId!.Value), Math.Max(n.NetworkDeviceId, n.NeighborDeviceId!.Value))))
        {
            var reporter = pair.GroupBy(n => n.NetworkDeviceId)
                .OrderByDescending(g => deviceById[g.Key].Kind == DeviceKind.Switch).ThenBy(g => g.Key).First();
            var source = reporter.Key;
            var target = reporter.First().NeighborDeviceId!.Value;
            var answer = pair.Where(n => n.NetworkDeviceId == target).Select(n => n.LocalPort).ToList();
            var remote = answer.Count > 0 ? answer : [.. reporter.Select(n => n.PortDescription ?? n.PortId).OfType<string>()];
            var local = Join(reporter.Select(n => n.LocalPort));
            var other = remote.Count > 0 ? Join(remote) : null;
            // Die Linie führt vom Switch zum Endgerät, auch wenn nur das Endgerät (Telefon, Access Point) die Verbindung meldet.
            var (upper, lower, upperPort, lowerPort) = !IsInfrastructure(deviceById[source].Kind) && IsInfrastructure(deviceById[target].Kind)
                ? (target, source, other, local) : (source, target, local, other);
            if (hostByDevice.TryGetValue(lower, out var hostKey))
            {
                // Ein ESXi-Host am Switch: Der Port gehört zum Host-Knoten mit seinen VMs.
                foreach (var port in (upperPort ?? "?").Split(", "))
                    hostPorts[hostKey].Add((upper, port));
                lldpHosts[(hostKey, upper)] = lowerPort;
                used.Add(upper);
                continue;
            }
            edges.Add(new CablingEdge(DeviceNode(upper), DeviceNode(lower), CablingLinkKind.Lldp, upperPort, lowerPort));
            used.Add(source);
            used.Add(target);
        }

        // ESXi-Hosts senden LLDP mit ihrem Namen (über den Distributed Switch). Kennt die Virtualisierung den Host, gehört der Port
        // zu ihm wie bei einem Host aus dem Gerätescan; er ist dann kein Nachbar außerhalb des Inventars.
        var hostByName = hosts.GroupBy(h => Short(h.Name), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);
        foreach (var n in neighbors.Where(n => n.NeighborDeviceId is null && deviceById.ContainsKey(n.NetworkDeviceId) && !string.IsNullOrWhiteSpace(n.SystemName)))
        {
            if (!hostByName.TryGetValue(Short(n.SystemName!.Trim()), out var hostKey))
                continue;
            hostPorts[hostKey].Add((n.NetworkDeviceId, n.LocalPort));
            lldpHosts[(hostKey, n.NetworkDeviceId)] = n.PortDescription ?? n.PortId;
            used.Add(n.NetworkDeviceId);
        }
        bool IsHost(DeviceNeighbor n) => !string.IsNullOrWhiteSpace(n.SystemName) && hostByName.ContainsKey(Short(n.SystemName.Trim()));

        // LLDP-Nachbarn außerhalb des Inventars, die Netz weiterleiten (Switch, Router, Access Point): eigene Knoten und ein Befund,
        // Access Points zusammen in einem: Meist fehlt ihr ganzes Verwaltungsnetz im Gerätescan, nicht jeder einzeln.
        // Telefone und andere Endgeräte ohne Inventar zeichnet die Karte nicht; ihre Adressen stehen ohnehin am Port.
        var accessPoints = new List<(string Node, DeviceNeighbor First, IReadOnlyList<int> Reporters)>();
        foreach (var group in neighbors.Where(n => n.NeighborDeviceId is null && deviceById.ContainsKey(n.NetworkDeviceId)
                     && (n.LeadsToInfrastructure || n.Capabilities.HasFlag(LldpCapabilities.AccessPoint)) && !IsHost(n))
                     .GroupBy(NeighborKey))
        {
            var first = group.First();
            var id = "n:" + group.Key;
            // Access Points melden oft auch "Bridge"; ein Router bleibt ein Router.
            var accessPoint = first.Capabilities.HasFlag(LldpCapabilities.AccessPoint) && !first.Capabilities.HasFlag(LldpCapabilities.Router);
            var icon = first.Capabilities.HasFlag(LldpCapabilities.Router) ? nameof(DeviceKind.Router)
                : accessPoint ? nameof(DeviceKind.AccessPoint)
                : nameof(DeviceKind.Switch);
            extra.Add(new CablingNode(id, CablingNodeType.Neighbor, first.DisplayName, icon, first.ManagementAddress,
                Search: string.Join(' ', new[] { first.ChassisId, first.ManagementAddress, first.SystemDescription }.OfType<string>())));
            foreach (var reporter in group.GroupBy(n => n.NetworkDeviceId))
            {
                edges.Add(new CablingEdge(DeviceNode(reporter.Key), id, CablingLinkKind.Lldp, Join(reporter.Select(n => n.LocalPort)),
                    reporter.Select(n => n.PortDescription ?? n.PortId).OfType<string>().ToList() is { Count: > 0 } remote ? Join(remote) : null));
                used.Add(reporter.Key);
            }
            if (accessPoint)
            {
                accessPoints.Add((id, first, [.. group.Select(n => n.NetworkDeviceId).Distinct()]));
                continue;
            }
            var by = group.OrderBy(n => n.NetworkDeviceId).First();
            findings.Add(new CablingFinding(CablingFindingCode.UnknownNeighbor, CablingSeverity.Important,
                [id, .. group.Select(n => DeviceNode(n.NetworkDeviceId)).Distinct()], [first.DisplayName, Name(by.NetworkDeviceId), by.LocalPort, first.ManagementAddress ?? ""]));
        }
        if (accessPoints.Count > 0)
        {
            // Die Verwaltungsnetze (IPv4 /24), damit klar ist, welcher Bereich im Gerätescan fehlt.
            var subnets = accessPoints.Select(a => a.First.ManagementAddress).OfType<string>()
                .Select(a => System.Net.IPAddress.TryParse(a, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                    ? string.Join('.', ip.GetAddressBytes()[..3]) + ".0/24" : null)
                .OfType<string>().GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(3).ToList();
            findings.Add(new CablingFinding(CablingFindingCode.UnknownAccessPoints, CablingSeverity.Info,
                [.. accessPoints.Select(a => a.Node), .. accessPoints.SelectMany(a => a.Reporters).Distinct().Select(DeviceNode)],
                [accessPoints.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    string.Join(", ", accessPoints.Select(a => a.First.DisplayName).Order(StringComparer.OrdinalIgnoreCase).Take(5)), string.Join(", ", subnets)]));
        }

        // Wo eine Adresse angeschlossen ist: der Port ohne Uplink mit den wenigsten Adressen, an dem sie gelernt wurde.
        var located = portMacs.Where(e => !e.Uplink && deviceById.ContainsKey(e.NetworkDeviceId))
            .GroupBy(e => e.MacAddress, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.PortMacCount).ThenBy(e => e.NetworkDeviceId).First(), StringComparer.OrdinalIgnoreCase);
        DevicePortMac? Locate(IEnumerable<string?> macs) => macs.OfType<string>().Select(m => located.GetValueOrDefault(m)).OfType<DevicePortMac>()
            .OrderBy(e => e.PortMacCount).ThenBy(e => e.NetworkDeviceId).FirstOrDefault();
        // Telefone und Access Points, die sich an einem Port per LLDP melden: über sie sind die Rechner dort angeschlossen.
        var helpers = neighbors.Where(n => (n.Capabilities & (LldpCapabilities.Telephone | LldpCapabilities.AccessPoint)) != 0)
            .GroupBy(n => (n.NetworkDeviceId, n.LocalPort)).ToDictionary(g => g.Key, g => g.First());
        string? Via(DevicePortMac entry) => helpers.TryGetValue((entry.NetworkDeviceId, entry.Port), out var helper)
            && !string.Equals(WakeOnLan.NormalizeMac(helper.ChassisId), entry.MacAddress, StringComparison.OrdinalIgnoreCase)
                ? helper.NeighborDeviceId is { } known && deviceById.TryGetValue(known, out var device) ? device.Name : helper.DisplayName
                : null;

        // Hosts: aus den Hypervisoren, als Rechner (Hyper-V) oder als gescanntes Gerät (ESXi im Gerätescan).
        var hostByKey = hosts.ToDictionary(h => h.Key);
        var hostByComputer = hosts.Where(h => h.ComputerId is not null).ToDictionary(h => h.ComputerId!.Value, h => h.Key);
        var computerById = computers.ToDictionary(c => c.Id);

        // Switches und Router ohne LLDP-Verbindung hängen am Port eines anderen, an dem ihre MAC mit den wenigsten Adressen steht.
        var infraAt = new Dictionary<(int Switch, string Port), int>();
        foreach (var device in devices.Where(d => IsInfrastructure(d.Kind) && !used.Contains(d.Id)))
        {
            var own = device.Macs.Append(WakeOnLan.NormalizeMac(device.ChassisId)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var entry = portMacs.Where(e => e.NetworkDeviceId != device.Id && own.Contains(e.MacAddress) && deviceById.ContainsKey(e.NetworkDeviceId))
                .OrderBy(e => e.PortMacCount).ThenBy(e => e.NetworkDeviceId).FirstOrDefault();
            if (entry is null)
                continue;
            edges.Add(new CablingEdge(DeviceNode(entry.NetworkDeviceId), DeviceNode(device.Id), CablingLinkKind.Mac, entry.Port));
            infraAt.TryAdd((entry.NetworkDeviceId, entry.Port), device.Id);
            used.Add(entry.NetworkDeviceId);
            used.Add(device.Id);
        }

        // Endgeräte unter den gescannten Geräten: per LLDP verbunden (schon oben) oder über ihre MAC an einem Port.
        foreach (var device in devices)
        {
            if (IsInfrastructure(device.Kind) || device.ComputerId is not null || used.Contains(device.Id) || hostByDevice.ContainsKey(device.Id))
                continue;
            if (Locate(device.Macs) is not { } entry)
                continue;
            edges.Add(new CablingEdge(DeviceNode(entry.NetworkDeviceId), DeviceNode(device.Id), CablingLinkKind.Mac, entry.Port));
            Vlan(DeviceNode(device.Id), entry.Vlan);
            used.Add(entry.NetworkDeviceId);
            used.Add(device.Id);
        }
        foreach (var (deviceId, key) in hostByDevice)
            if (Locate(deviceById[deviceId].Macs) is { } entry)
                hostPorts[key].Add((entry.NetworkDeviceId, entry.Port));

        // Rechner: VMs zu ihrem Host, Hosts an ihre Ports, die übrigen je Switch zusammengefasst.
        var groups = new Dictionary<int, List<(CablingComputer Computer, DevicePortMac Entry)>>();
        var orphans = new List<(CablingComputer Computer, DevicePortMac Entry)>();
        var unplaced = new List<CablingComputer>();
        foreach (var computer in computers)
        {
            var entry = Locate(computer.Macs);
            if (computer.HostKey is { } key && hostPorts.ContainsKey(key))
            {
                if (entry is not null)
                    hostPorts[key].Add((entry.NetworkDeviceId, entry.Port));
                continue;
            }
            if (hostByComputer.TryGetValue(computer.Id, out var own))
            {
                if (entry is not null)
                    hostPorts[own].Add((entry.NetworkDeviceId, entry.Port));
                continue;
            }
            if (computer.IsVirtual)
            {
                if (entry is null)
                    unplaced.Add(computer);
                else
                    orphans.Add((computer, entry));
                continue;
            }
            if (entry is null)
                continue;
            if (!groups.TryGetValue(entry.NetworkDeviceId, out var list))
                groups[entry.NetworkDeviceId] = list = [];
            list.Add((computer, entry));
        }

        CablingMember Member(CablingComputer computer, DevicePortMac? entry) => new(computer.Name, computer.Role.ToString(), $"computers/{computer.Id}",
            entry is null ? null : Name(entry.NetworkDeviceId), entry?.Port, entry?.Vlan, entry is null ? null : Via(entry), computer.Online);

        foreach (var (switchId, list) in groups)
        {
            var id = "pc:" + switchId;
            extra.Add(new CablingNode(id, CablingNodeType.Computers, list.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), nameof(ChassisKind.Desktop),
                Online: list.Any(m => m.Computer.Online), Count: list.Count, Search: string.Join(' ', list.Select(m => m.Computer.Name + " " + m.Computer.Address))));
            members[id] = [.. list.OrderBy(m => m.Entry.Port, ports).ThenBy(m => m.Computer.Name, StringComparer.OrdinalIgnoreCase).Select(m => Member(m.Computer, m.Entry))];
            edges.Add(new CablingEdge(DeviceNode(switchId), id, CablingLinkKind.Mac, Join(list.Select(m => m.Entry.Port))));
            foreach (var (_, entry) in list)
                Vlan(id, entry.Vlan);
            used.Add(switchId);
        }

        // Hosts mit wenigstens einem Port.
        foreach (var host in hosts)
        {
            var attached = hostPorts[host.Key];
            if (attached.Count == 0)
                continue;
            var id = "h:" + host.Key;
            var online = host.ComputerId is not { } hostComputer || !computerById.TryGetValue(hostComputer, out var self) || self.Online;
            extra.Add(new CablingNode(id, CablingNodeType.Host, host.Name, nameof(DeviceKind.Hypervisor), host.Address, host.Href, online, host.Vms.Count,
                Search: string.Join(' ', host.Vms.Select(v => v.Name).Append(host.Cluster ?? ""))));
            members[id] = [.. host.Vms.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Select(vm =>
            {
                if (vm.ComputerId is { } guest && computerById.TryGetValue(guest, out var computer))
                    return Member(computer, Locate(computer.Macs));
                return new CablingMember(vm.Name, nameof(ChassisKind.VirtualMachine), null, null, null, null, null, vm.Running ?? false);
            })];
            foreach (var bySwitch in attached.GroupBy(p => p.Switch))
            {
                var lldp = lldpHosts.TryGetValue((host.Key, bySwitch.Key), out var hostPort);
                edges.Add(new CablingEdge(DeviceNode(bySwitch.Key), id, lldp ? CablingLinkKind.Lldp : CablingLinkKind.Mac, Join(bySwitch.Select(p => p.Port)), hostPort));
                used.Add(bySwitch.Key);
            }
            foreach (var vm in host.Vms)
                if (vm.ComputerId is { } guest && computerById.TryGetValue(guest, out var computer) && Locate(computer.Macs) is { } entry)
                    Vlan(id, entry.Vlan);
        }

        // VMs ohne bekannten Host: hängt an ihrem Port genau ein Host, läuft sie vermutlich dort.
        var guessedHost = new Dictionary<int, string>();
        var vmNode = new Dictionary<int, string>();
        var hostsAt = hostPorts.Where(h => h.Value.Count > 0).SelectMany(h => h.Value.Select(p => (p, h.Key)))
            .GroupBy(x => x.p).ToDictionary(g => g.Key, g => g.Select(x => x.Key).Distinct().ToList());
        foreach (var bucket in orphans.GroupBy(o => hostsAt.TryGetValue((o.Entry.NetworkDeviceId, o.Entry.Port), out var keys) && keys.Count == 1
                     ? "h:" + keys[0] : DeviceNode(o.Entry.NetworkDeviceId)))
        {
            var guessed = bucket.Key.StartsWith("h:", StringComparison.Ordinal);
            var id = "vm:" + bucket.Key;
            var list = bucket.OrderBy(o => o.Computer.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var (computer, _) in list)
                vmNode[computer.Id] = id;
            if (guessed)
                foreach (var (computer, _) in list)
                    guessedHost[computer.Id] = bucket.Key[2..];
            extra.Add(new CablingNode(id, CablingNodeType.Vms, list.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), nameof(ChassisKind.VirtualMachine),
                Online: list.Any(o => o.Computer.Online), Count: list.Count, Search: string.Join(' ', list.Select(o => o.Computer.Name + " " + o.Computer.Address))));
            members[id] = [.. list.Select(o => Member(o.Computer, o.Entry))];
            foreach (var (_, entry) in list)
                Vlan(id, entry.Vlan);
            var switchId = list[0].Entry.NetworkDeviceId;
            var portList = Join(list.Select(o => o.Entry.Port));
            if (guessed)
                edges.Add(new CablingEdge(bucket.Key, id, CablingLinkKind.Guess));
            else
            {
                edges.Add(new CablingEdge(bucket.Key, id, CablingLinkKind.Mac, portList));
                used.Add(switchId);
            }
            var hostName = guessed ? hostByKey[bucket.Key[2..]].Name : "";
            findings.Add(new CablingFinding(CablingFindingCode.VmsWithoutHost, CablingSeverity.Important, guessed ? [id, bucket.Key] : [id],
                [list.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", list.Take(3).Select(o => o.Computer.Name)), hostName, Name(switchId), portList]));
        }
        if (unplaced.Count > 0)
            findings.Add(new CablingFinding(CablingFindingCode.VmsWithoutHost, CablingSeverity.Hint, [],
                [unplaced.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", unplaced.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Take(3).Select(c => c.Name)), "", "", ""]));

        // Geräteknoten: alle verbundenen, dazu Switches mit MAC-Tabelle oder SNMP-Antwort, auch wenn noch nichts an ihnen hängt
        // (ein Switch ohne LLDP und MAC-Tabelle steht allein da, der Befund unten nennt ihn).
        var withTable = portMacs.Select(e => e.NetworkDeviceId).ToHashSet();
        foreach (var device in devices.Where(d => (IsInfrastructure(d.Kind) && withTable.Contains(d.Id)) || (d.Kind == DeviceKind.Switch && d.SnmpResponded)))
            used.Add(device.Id);
        foreach (var entry in portMacs.Where(e => used.Contains(e.NetworkDeviceId)))
            Vlan(DeviceNode(entry.NetworkDeviceId), entry.Vlan);
        var nodes = devices.Where(d => used.Contains(d.Id)).OrderBy(d => d.Id).Select(d => new CablingNode(DeviceNode(d.Id), CablingNodeType.Device, d.Name,
            d.Kind.ToString(), d.IpAddress, $"devices/{d.Id}", d.Online, Search: string.Join(' ', d.Macs.Concat(d.Aliases ?? [])), DeviceId: d.Id,
            SnmpVersion: d.SnmpResponded ? d.SnmpVersion : null, SnmpUser: d.SnmpUser, Aliases: d.Aliases)).ToList();
        nodes.AddRange(extra);
        nodes = [.. nodes.Select(n => vlans.TryGetValue(n.Id, out var set) ? n with { Vlans = [.. set] } : n)];

        // Ports mit vielen Adressen ohne LLDP-Nachbarn und ohne Host: dahinter hängt vermutlich ein Switch ohne Verwaltung.
        var lldpPorts = neighbors.Select(n => (n.NetworkDeviceId, n.LocalPort)).ToHashSet();
        var hostPortSet = hostsAt.Keys.ToHashSet();
        // Ports, an denen VMs ohne bekannten Host stehen: dort hängt eher ein unbekannter Host; das sagt schon der Befund zu den VMs.
        hostPortSet.UnionWith(orphans.Select(o => (o.Entry.NetworkDeviceId, o.Entry.Port)));
        foreach (var port in located.Values.GroupBy(e => (e.NetworkDeviceId, e.Port)).Where(g => g.Count() >= UnmanagedSwitchMacs)
                     .OrderBy(g => g.Key.NetworkDeviceId).ThenBy(g => g.Key.Port, ports))
        {
            if (lldpPorts.Contains(port.Key) || hostPortSet.Contains(port.Key) || !used.Contains(port.Key.NetworkDeviceId))
                continue;
            findings.Add(new CablingFinding(CablingFindingCode.UnmanagedSwitch, CablingSeverity.Hint, [DeviceNode(port.Key.NetworkDeviceId)],
                [Name(port.Key.NetworkDeviceId), port.Key.Port, port.Count().ToString(System.Globalization.CultureInfo.InvariantCulture)]));
        }

        var shown = devices.Where(d => used.Contains(d.Id)).ToList();
        if (v3Configured && shown.Where(d => d.SnmpResponded && d.SnmpVersion is 0 or 1).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } legacy)
            findings.Add(new CablingFinding(CablingFindingCode.LegacySnmp, CablingSeverity.Hint, [.. legacy.Select(d => DeviceNode(d.Id))],
                [legacy.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", legacy.Take(5).Select(d => d.Name))]));
        // Ohne MAC-Tabelle: nur, wer jetzt erreichbar ist und auf SNMP antwortet; die anderen nennen die Befunde zu den Switch-Hinweisen.
        if (shown.Where(d => d.Kind == DeviceKind.Switch && d.SnmpResponded && !d.SnmpSilent && d.Online && !withTable.Contains(d.Id)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } blind)
            findings.Add(new CablingFinding(CablingFindingCode.NoMacTable, CablingSeverity.Info, [.. blind.Select(d => DeviceNode(d.Id))],
                [blind.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", blind.Take(5).Select(d => d.Name))]));

        // Belegte Ports der Switches, Router und Firewalls in der Karte: alle mit Einträgen in der MAC-Tabelle (auch Uplinks) oder einem LLDP-Nachbarn.
        bool Counted(int id) => used.Contains(id) && IsInfrastructure(deviceById[id].Kind);
        var occupied = portMacs.Where(e => deviceById.ContainsKey(e.NetworkDeviceId) && Counted(e.NetworkDeviceId)).Select(e => (e.NetworkDeviceId, e.Port))
            .Concat(neighbors.Where(n => deviceById.ContainsKey(n.NetworkDeviceId) && Counted(n.NetworkDeviceId)).Select(n => (n.NetworkDeviceId, n.LocalPort)))
            .Distinct().Count();
        // Wo die Endgeräte hängen, bevor gleichartige zu einem Knoten werden (deren einzelne Linien fallen dabei weg).
        var deviceAt = new Dictionary<int, CablingEdge>();
        foreach (var edge in edges)
            if (DeviceId(edge.Target) is { } lowerId && deviceById.TryGetValue(lowerId, out var lower) && !IsInfrastructure(lower.Kind)
                && DeviceId(edge.Source) is { } upperId && deviceById.TryGetValue(upperId, out var upper) && IsInfrastructure(upper.Kind))
                deviceAt.TryAdd(lowerId, edge);

        // Viele gleichartige Endgeräte an einem Switch werden ein Knoten (20 Telefone an einem Switch blieben sonst eine lange Reihe).
        var byNode = nodes.ToDictionary(n => n.Id);
        var grouped = new Dictionary<string, string>();
        var single = nodes.Where(n => n.Type == CablingNodeType.Device && !IsInfrastructure(n.Icon))
            .Select(n => (Node: n, Edges: edges.Where(e => e.Source == n.Id || e.Target == n.Id).ToList()))
            .Where(x => x.Edges.Count == 1)
            .Select(x => (x.Node, Edge: x.Edges[0], Parent: x.Edges[0].Source == x.Node.Id ? x.Edges[0].Target : x.Edges[0].Source))
            .Where(x => byNode.TryGetValue(x.Parent, out var parent) && parent.Type == CablingNodeType.Device && IsInfrastructure(parent.Icon));
        foreach (var group in single.GroupBy(x => (x.Parent, x.Node.Icon)).Where(g => g.Count() >= GroupDevices).ToList())
        {
            var id = $"g:{group.Key.Parent}:{group.Key.Icon}";
            string? PortAt((CablingNode Node, CablingEdge Edge, string Parent) x) => x.Edge.Source == x.Parent ? x.Edge.SourcePort : x.Edge.TargetPort;
            var list = group.OrderBy(x => PortAt(x) ?? "", ports).ThenBy(x => x.Node.Label, StringComparer.OrdinalIgnoreCase).ToList();
            nodes.Add(new CablingNode(id, CablingNodeType.Devices, list.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), group.Key.Icon,
                Online: list.Any(x => x.Node.Online), Count: list.Count,
                Vlans: list.SelectMany(x => x.Node.Vlans ?? []).Distinct().Order().ToList() is { Count: > 0 } groupVlans ? groupVlans : null,
                Search: string.Join(' ', list.Select(x => $"{x.Node.Label} {x.Node.Address} {x.Node.Search}"))));
            members[id] = [.. list.Select(x => new CablingMember(x.Node.Label, x.Node.Icon, x.Node.Href, byNode[x.Parent].Label, PortAt(x), x.Node.Vlans?.FirstOrDefault(), null, x.Node.Online))];
            edges.Add(new CablingEdge(group.Key.Parent, id, list.All(x => x.Edge.Kind == CablingLinkKind.Lldp) ? CablingLinkKind.Lldp : CablingLinkKind.Mac,
                Join(list.Select(PortAt).OfType<string>())));
            foreach (var x in list)
            {
                grouped[x.Node.Id] = id;
                edges.Remove(x.Edge);
            }
        }
        nodes.RemoveAll(n => grouped.ContainsKey(n.Id));
        findings = [.. findings.Select(f => f.Nodes.Any(grouped.ContainsKey) ? f with { Nodes = [.. f.Nodes.Select(n => grouped.GetValueOrDefault(n, n)).Distinct()] } : f)];

        string Shown(string node) => grouped.GetValueOrDefault(node, node);
        var nodeIds = nodes.Select(n => n.Id).ToHashSet();
        string? InMap(string node) => nodeIds.Contains(Shown(node)) ? Shown(node) : null;

        // Wem eine Adresse gehört: Hosts zuerst (auch ihre eigenen Rechner), dann VMs und Rechner, Geräte, LLDP-Nachbarn ohne Inventar.
        var owners = new Dictionary<string, CablingPortMac>(StringComparer.OrdinalIgnoreCase);
        void Own(string? mac, CablingPortMac owner)
        {
            if (mac is not null)
                owners.TryAdd(mac, owner with { Mac = mac });
        }
        foreach (var host in hosts)
            if (host.ComputerId is { } hostComputer && computerById.TryGetValue(hostComputer, out var self))
                foreach (var mac in self.Macs)
                    Own(mac, new CablingPortMac("", null, CablingOwner.Host, host.Name, nameof(DeviceKind.Hypervisor), host.Href));
        foreach (var (deviceId, key) in hostByDevice)
            Own(deviceById[deviceId].MacAddress, new CablingPortMac("", null, CablingOwner.Host, hostByKey[key].Name, nameof(DeviceKind.Hypervisor), hostByKey[key].Href));
        foreach (var computer in computers)
        {
            var href = $"computers/{computer.Id}";
            var owner = computer.HostKey is { } key && hostByKey.TryGetValue(key, out var host)
                ? new CablingPortMac("", null, CablingOwner.Vm, computer.Name, nameof(ChassisKind.VirtualMachine), href, host.Name)
                : computer.IsVirtual
                    ? new CablingPortMac("", null, CablingOwner.Vm, computer.Name, nameof(ChassisKind.VirtualMachine), href,
                        guessedHost.TryGetValue(computer.Id, out var guess) ? hostByKey[guess].Name : "", guessedHost.ContainsKey(computer.Id))
                    : new CablingPortMac("", null, CablingOwner.Computer, computer.Name, computer.Role.ToString(), href);
            foreach (var mac in computer.Macs)
                Own(mac, owner);
        }
        foreach (var device in devices.Where(d => d.ComputerId is null))
        {
            var owner = new CablingPortMac("", null, CablingOwner.Device, device.Name, device.Kind.ToString(), $"devices/{device.Id}");
            foreach (var mac in device.Macs)
                Own(mac, owner);
            Own(WakeOnLan.NormalizeMac(device.ChassisId), owner);
        }
        foreach (var n in neighbors.Where(n => n.NeighborDeviceId is null))
            Own(WakeOnLan.NormalizeMac(n.ChassisId), new CablingPortMac("", null, CablingOwner.Neighbor, n.DisplayName, NeighborIcon(n.Capabilities), null));
        foreach (var mac in hiddenMacs ?? new HashSet<string>())
            Own(mac, new CablingPortMac("", null, CablingOwner.Hidden, null, nameof(ChassisKind.Desktop), null));

        // Telefon oder Access Point an einem Port: Name, Knoten, Art.
        (string Name, string? Node, string Icon)? ViaOf(DevicePortMac entry)
        {
            if (Via(entry) is not { } name)
                return null;
            var helper = helpers[(entry.NetworkDeviceId, entry.Port)];
            return (name, helper.NeighborDeviceId is { } known ? InMap(DeviceNode(known)) : null,
                helper.Capabilities.HasFlag(LldpCapabilities.Telephone) ? nameof(DeviceKind.Phone) : nameof(DeviceKind.AccessPoint));
        }

        var switchPortList = Ports(deviceById, neighbors, portMacs, switchPorts ?? [], located, owners, hostsAt, hostByKey, infraAt,
            orphans.Select(o => (o.Entry.NetworkDeviceId, o.Entry.Port)).ToHashSet(), vmNode, used, Shown, InMap, lldpComputers);
        // Aus allen Geräten, nicht nur denen in der Karte: Ein Switch ohne SNMP, den auch kein anderer per LLDP meldet, fehlt sonst ohne Grund.
        var switchNotes = SwitchNotes(devices, switchPortList.Select(p => p.Switch).ToHashSet());
        string Names(IEnumerable<CablingSwitchNote> notes) => string.Join(", ", notes.Take(5).Select(n => n.Name));
        if (switchNotes.Where(n => n.Issue == CablingSwitchIssue.SnmpSilent).ToList() is { Count: > 0 } silent)
            findings.Add(new CablingFinding(CablingFindingCode.SnmpSilent, CablingSeverity.Hint, [.. silent.Select(n => DeviceNode(n.Switch))],
                [silent.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), Names(silent)]));
        if (switchNotes.Where(n => n.Issue == CablingSwitchIssue.Missed).ToList() is { Count: > 0 } missed)
            findings.Add(new CablingFinding(CablingFindingCode.SwitchMissed, CablingSeverity.Info, [.. missed.Select(n => DeviceNode(n.Switch))],
                [missed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), Names(missed)]));

        // Standorte für die Pfadsuche.
        var locations = new List<CablingLocation>();
        CablingLocation Placed(CablingLocation location, DevicePortMac? entry)
        {
            if (entry is null)
                return location;
            var via = ViaOf(entry);
            return location with
            {
                Switch = entry.NetworkDeviceId, Port = entry.Port, Vlan = entry.Vlan, Mac = entry.MacAddress,
                Via = via?.Name, ViaNode = via?.Node, ViaIcon = via?.Icon,
            };
        }
        foreach (var computer in computers)
        {
            var entry = Locate(computer.Macs);
            var hostKey = computer.HostKey is { } key && hostByKey.ContainsKey(key) ? key : guessedHost.GetValueOrDefault(computer.Id);
            var node = hostByComputer.TryGetValue(computer.Id, out var own) ? InMap("h:" + own)
                : hostKey is not null ? InMap("h:" + hostKey) ?? (vmNode.TryGetValue(computer.Id, out var bucket) ? InMap(bucket) : null)
                : vmNode.TryGetValue(computer.Id, out var vms) ? InMap(vms)
                : entry is not null ? InMap("pc:" + entry.NetworkDeviceId) : null;
            if (hostByComputer.ContainsKey(computer.Id))
                continue; // Steht als Host in der Liste.
            var icon = computer.IsVirtual || hostKey is not null ? nameof(ChassisKind.VirtualMachine) : computer.Role.ToString();
            locations.Add(Placed(new CablingLocation("c" + computer.Id, hostKey is not null || computer.IsVirtual ? CablingOwner.Vm : CablingOwner.Computer,
                computer.Name, icon, $"computers/{computer.Id}", computer.Address, computer.Macs, computer.Online, node,
                Host: hostKey, HostGuessed: guessedHost.ContainsKey(computer.Id), Virtual: computer.IsVirtual || hostKey is not null), entry));
        }
        foreach (var host in hosts)
        {
            var macs = host.ComputerId is { } hostComputer && computerById.TryGetValue(hostComputer, out var self) ? self.Macs
                : hostByDevice.Where(h => h.Value == host.Key).Select(h => deviceById[h.Key].MacAddress).OfType<string>().ToList();
            var online = host.ComputerId is not { } c || !computerById.TryGetValue(c, out var hc) || hc.Online;
            var port = hostPorts[host.Key].OrderBy(p => p.Switch).ThenBy(p => p.Port, ports).Select(p => ((int Switch, string Port)?)p).FirstOrDefault();
            var location = new CablingLocation("h:" + host.Key, CablingOwner.Host, host.Name, nameof(DeviceKind.Hypervisor), host.Href, host.Address, macs, online,
                InMap("h:" + host.Key));
            if (port is { } at)
            {
                var lldp = lldpHosts.TryGetValue((host.Key, at.Switch), out var hostPort);
                location = location with
                {
                    Switch = at.Switch, Lldp = lldp, RemotePort = hostPort,
                    Port = Join(hostPorts[host.Key].Where(p => p.Switch == at.Switch).Select(p => p.Port)),
                };
            }
            locations.Add(location);
            foreach (var vm in host.Vms.Where(v => v.ComputerId is null || !computerById.ContainsKey(v.ComputerId.Value)))
                locations.Add(new CablingLocation($"vm:{host.Key}:{vm.Name}", CablingOwner.Vm, vm.Name, nameof(ChassisKind.VirtualMachine), null, null, [],
                    vm.Running ?? false, InMap("h:" + host.Key), Host: host.Key, Virtual: true));
        }
        foreach (var device in devices.Where(d => d.ComputerId is null && !hostByDevice.ContainsKey(d.Id)))
        {
            var location = new CablingLocation(DeviceNode(device.Id), CablingOwner.Device, device.Name, device.Kind.ToString(), $"devices/{device.Id}",
                device.IpAddress, [.. device.Macs], device.Online, InMap(DeviceNode(device.Id)), Aliases: device.Aliases);
            if (!IsInfrastructure(device.Kind))
            {
                if (deviceAt.TryGetValue(device.Id, out var edge))
                    location = location with
                    {
                        Switch = DeviceId(edge.Source), Port = edge.SourcePort, Lldp = edge.Kind == CablingLinkKind.Lldp, RemotePort = edge.TargetPort,
                        Mac = edge.Kind == CablingLinkKind.Mac ? device.MacAddress : null,
                        Vlan = device.MacAddress is { } own && located.TryGetValue(own, out var at) ? at.Vlan : null,
                    };
            }
            locations.Add(location);
        }
        foreach (var node in nodes.Where(n => n.Type == CablingNodeType.Neighbor))
        {
            var edge = edges.FirstOrDefault(e => e.Target == node.Id);
            locations.Add(new CablingLocation(node.Id, CablingOwner.Neighbor, node.Label, node.Icon, null, node.Address, [], true, node.Id,
                edge is null ? null : DeviceId(edge.Source), edge?.SourcePort, Lldp: true, RemotePort: edge?.TargetPort));
        }

        return new CablingMap(nodes, edges, members, [.. findings.OrderBy(f => f.Severity)], occupied,
            hosts.Count, hosts.Sum(h => h.Vms.Count) + orphans.Count + unplaced.Count, orphans.Count + unplaced.Count)
        {
            Ports = switchPortList,
            SwitchNotes = switchNotes,
            Locations = locations,
            SameAs = sameAs,
        };
    }

    /// <summary>
    /// Ein Gerät unter mehreren Adressen (die Firewall mit einer Adresse je VLAN) wird ein Gerät: Das Hauptgerät der Gruppe steht für
    /// alle und trägt ihre Adressen und MACs. LLDP-Nachbarn, MAC-Tabelle und Ports kommen vom ersten Mitglied, das sie meldet, das
    /// Hauptgerät zuerst (zwei Mitglieder melden dieselbe Tabelle, sie stünde sonst doppelt da). Verweise auf Mitglieder zeigen aufs Hauptgerät.
    /// </summary>
    /// <returns>Je Mitglied das Hauptgerät, das für es steht.</returns>
    private static Dictionary<int, int> Collapse(IReadOnlyList<DeviceGroup> groups, ref IReadOnlyList<CablingDevice> devices, ref IReadOnlyList<DeviceNeighbor> neighbors,
        ref IReadOnlyList<DevicePortMac> portMacs, ref IReadOnlyList<DevicePort>? switchPorts)
    {
        var byId = devices.ToDictionary(d => d.Id);
        var groupOf = new Dictionary<int, IReadOnlyList<int>>();
        var primaryOf = new Dictionary<int, int>();
        var shown = new Dictionary<int, CablingDevice>();
        foreach (var group in groups)
        {
            // Nur was in dieser Karte ist (Geräte eines nicht sichtbaren Rechners fehlen); das Hauptgerät ist das erste davon.
            // Ein Gerät allein kann von Hand weitere Adressen haben: kein Zusammenlegen, nur die Adressen.
            var present = group.Members.Where(byId.ContainsKey).ToList();
            if (present.Count == 0)
                continue;
            var primary = byId[present[0]];
            foreach (var id in present)
            {
                groupOf[id] = present;
                if (id != primary.Id)
                    primaryOf[id] = primary.Id;
            }
            var macs = present.Skip(1).Select(id => byId[id].MacAddress).OfType<string>()
                .Where(m => !string.Equals(m, primary.MacAddress, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            shown[primary.Id] = primary with { Aliases = [.. group.Addresses.Where(a => a != primary.IpAddress)], AliasMacs = macs.Count > 0 ? macs : null };
        }
        if (primaryOf.Count == 0)
        {
            devices = [.. devices.Select(d => shown.GetValueOrDefault(d.Id, d))];
            return primaryOf;
        }

        int To(int id) => primaryOf.GetValueOrDefault(id, id);
        // Je Gruppe meldet nur ein Mitglied: das erste mit Daten dieser Art.
        Func<int, bool> Reporter(IEnumerable<int> reporting)
        {
            var has = reporting.ToHashSet();
            return id => !groupOf.TryGetValue(id, out var members) || members.First(has.Contains) == id;
        }
        var neighborFrom = Reporter(neighbors.Select(n => n.NetworkDeviceId));
        neighbors = [.. neighbors.Where(n => neighborFrom(n.NetworkDeviceId)).Select(n =>
        {
            if (!primaryOf.ContainsKey(n.NetworkDeviceId) && (n.NeighborDeviceId is not { } other || !primaryOf.ContainsKey(other)))
                return n;
            var copy = n.Copy();
            copy.NetworkDeviceId = To(n.NetworkDeviceId);
            copy.NeighborDeviceId = n.NeighborDeviceId is { } neighbor ? To(neighbor) : null;
            return copy;
        })];
        var macFrom = Reporter(portMacs.Select(e => e.NetworkDeviceId));
        portMacs = [.. portMacs.Where(e => macFrom(e.NetworkDeviceId)).Select(e =>
        {
            if (!primaryOf.ContainsKey(e.NetworkDeviceId))
                return e;
            var copy = e.Copy();
            copy.NetworkDeviceId = To(e.NetworkDeviceId);
            return copy;
        })];
        if (switchPorts is not null)
        {
            var portFrom = Reporter(switchPorts.Select(p => p.NetworkDeviceId));
            switchPorts = [.. switchPorts.Where(p => portFrom(p.NetworkDeviceId)).Select(p =>
            {
                if (!primaryOf.ContainsKey(p.NetworkDeviceId))
                    return p;
                var copy = p.Copy();
                copy.NetworkDeviceId = To(p.NetworkDeviceId);
                return copy;
            })];
        }
        devices = [.. devices.Where(d => !primaryOf.ContainsKey(d.Id)).Select(d => shown.GetValueOrDefault(d.Id, d))];
        return primaryOf;
    }

    /// <summary>
    /// Switches, deren Ports fehlen oder alt sind: nicht mehr gefunden, SNMP verstummt (auch mit Ports von früher), oder ohne Ports,
    /// weil sie nie auf SNMP geantwortet haben oder keine melden. Router und Firewalls ohne Ports sind gewöhnlich und fehlen hier.
    /// </summary>
    private static List<CablingSwitchNote> SwitchNotes(IEnumerable<CablingDevice> shown, HashSet<int> withPorts)
    {
        var notes = new List<CablingSwitchNote>();
        foreach (var d in shown.Where(d => IsInfrastructure(d.Kind)))
        {
            var hasPorts = withPorts.Contains(d.Id);
            CablingSwitchNote? note = d.Missed ? new(d.Id, d.Name, CablingSwitchIssue.Missed, d.LastSeenUtc, hasPorts, d.IpAddress)
                : d.SnmpSilent ? new(d.Id, d.Name, CablingSwitchIssue.SnmpSilent, d.SnmpSeenUtc, hasPorts, d.IpAddress)
                : hasPorts || d.Kind != DeviceKind.Switch ? null
                : new(d.Id, d.Name, d.SnmpResponded ? CablingSwitchIssue.NoPorts : CablingSwitchIssue.NoSnmp, null, false, d.IpAddress);
            if (note is not null && (d.Kind == DeviceKind.Switch || note.Issue == CablingSwitchIssue.SnmpSilent))
                notes.Add(note);
        }
        return [.. notes.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static int? DeviceId(string node) =>
        node.Length > 1 && node[0] == 'd' && int.TryParse(node.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>Symbol eines LLDP-Nachbarn außerhalb des Inventars nach dem, was er kann.</summary>
    private static string NeighborIcon(LldpCapabilities capabilities) =>
        capabilities.HasFlag(LldpCapabilities.Router) ? nameof(DeviceKind.Router)
        : capabilities.HasFlag(LldpCapabilities.Telephone) ? nameof(DeviceKind.Phone)
        : capabilities.HasFlag(LldpCapabilities.AccessPoint) ? nameof(DeviceKind.AccessPoint)
        : capabilities.HasFlag(LldpCapabilities.Bridge) ? nameof(DeviceKind.Switch)
        : nameof(DeviceKind.Unknown);

    /// <summary>Jeder Port der Switches, Router und Firewalls in der Karte, mit dem, was daran hängt.</summary>
    private static List<CablingPort> Ports(Dictionary<int, CablingDevice> deviceById, IReadOnlyList<DeviceNeighbor> neighbors,
        IReadOnlyList<DevicePortMac> portMacs, IReadOnlyList<DevicePort> switchPorts, Dictionary<string, DevicePortMac> located,
        Dictionary<string, CablingPortMac> owners, Dictionary<(int Switch, string Port), List<string>> hostsAt, Dictionary<string, CablingHost> hostByKey,
        Dictionary<(int Switch, string Port), int> infraAt, HashSet<(int Switch, string Port)> orphanPorts, Dictionary<int, string> vmNode, HashSet<int> used,
        Func<string, string> shown, Func<string, string?> inMap, Dictionary<DeviceNeighbor, CablingComputer> lldpComputers)
    {
        var comparer = PortNameComparer.Instance;
        var listed = switchPorts.Where(p => deviceById.ContainsKey(p.NetworkDeviceId)).GroupBy(p => (p.NetworkDeviceId, p.Name)).ToDictionary(g => g.Key, g => g.First());
        var rowsAt = portMacs.Where(e => deviceById.ContainsKey(e.NetworkDeviceId)).ToLookup(e => (e.NetworkDeviceId, e.Port));
        var lldpAt = neighbors.Where(n => deviceById.ContainsKey(n.NetworkDeviceId)).ToLookup(n => (n.NetworkDeviceId, n.LocalPort));
        // LLDP läuft über die Mitglieder eines Bündels, die Adressen lernt der Switch am Bündel: Ein Bündel ohne eigene Nachbarn
        // zeigt die seiner Mitglieder, und am anderen Ende steht dessen Bündel statt eines einzelnen Ports.
        var bundleOf = switchPorts.Where(p => p.Bundle is not null).GroupBy(p => (p.NetworkDeviceId, p.Name)).ToDictionary(g => g.Key, g => g.First().Bundle!);
        var membersOf = bundleOf.ToLookup(b => (b.Key.NetworkDeviceId, b.Value), b => b.Key.Name);
        var names = listed.Keys.Concat(rowsAt.Select(g => g.Key)).Concat(lldpAt.Select(g => g.Key))
            .Where(k => used.Contains(k.NetworkDeviceId) && IsInfrastructure(deviceById[k.NetworkDeviceId].Kind))
            .Distinct().GroupBy(k => k.NetworkDeviceId).OrderBy(g => g.Key);
        string? Href(int id) => $"devices/{id}";
        // Der Port am anderen Ende, aus der Meldung der Gegenseite (ihre Portnamen): der Eintrag, der genau den Port hier nennt,
        // über den der Nachbar zu hören war; sonst nur, wenn alle Verbindungen zwischen beiden an dasselbe Ende führen (eine
        // Leitung oder ein Bündel). Bei mehreren Leitungen ohne passenden Eintrag bleibt es bei dem, was der Nachbar sendet.
        string? FarEnd(DeviceNeighbor heard, int remoteId, bool bundle)
        {
            var reverse = neighbors.Where(n => n.NetworkDeviceId == remoteId && n.NeighborDeviceId == heard.NetworkDeviceId).ToList();
            string End(DeviceNeighbor n) => bundle && bundleOf.GetValueOrDefault((remoteId, n.LocalPort)) is { } far ? far : n.LocalPort;
            var exact = reverse.Where(n => string.Equals(n.PortId, heard.LocalPort, StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(n.PortDescription, heard.LocalPort, StringComparison.OrdinalIgnoreCase))
                .Select(End).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (exact.Count == 1)
                return exact[0];
            var ends = reverse.Select(End).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return ends.Count == 1 ? ends[0] : null;
        }
        var result = new List<CablingPort>();
        foreach (var bySwitch in names)
        {
            var switchId = bySwitch.Key;
            var self = DeviceNode(switchId);
            foreach (var name in bySwitch.Select(k => k.Item2).Order(comparer))
            {
                var key = (switchId, name);
                var info = listed.GetValueOrDefault(key);
                var rows = rowsAt[key].ToList();
                var heard = lldpAt[key].Any() ? lldpAt[key] : membersOf[key].SelectMany(member => lldpAt[(switchId, member)]);
                var lldp = heard.OrderByDescending(n => n.NeighborDeviceId is { } id && deviceById.TryGetValue(id, out var d) ? IsInfrastructure(d.Kind) : n.LeadsToInfrastructure)
                    .ThenByDescending(n => (n.Capabilities & (LldpCapabilities.Telephone | LldpCapabilities.AccessPoint)) != 0).ThenBy(n => n.Id).ToList();
                var macs = rows.Select(r => r.MacAddress).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                var here = rows.Where(r => located.TryGetValue(r.MacAddress, out var at) && at.NetworkDeviceId == switchId && at.Port == name)
                    .GroupBy(r => r.MacAddress, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                    .Select(r => owners.TryGetValue(r.MacAddress, out var owner) ? owner with { Vlan = r.Vlan } : new CablingPortMac(r.MacAddress, r.Vlan, CablingOwner.Unknown, null, null, null))
                    .OrderBy(m => CablingOwner.Rank(m.Kind)).ThenBy(m => m.Name ?? "\uffff", StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Mac).ToList();
                var vlans = rows.Select(r => r.Vlan).OfType<int>().Distinct().Order().ToList();

                CablingPortNeighbor? neighbor = null;
                var lead = lldp.FirstOrDefault();
                var known = lead?.NeighborDeviceId is { } leadId && deviceById.TryGetValue(leadId, out var leadDevice) ? leadDevice : null;
                if (lead is not null)
                {
                    var back = known is null ? null : FarEnd(lead, known.Id, info?.Aggregate == true);
                    var remote = known is not null
                        ? back ?? lead.PortDescription ?? lead.PortId
                        : lead.PortDescription ?? lead.PortId;
                    // Ein ESXi-Host, der sich per LLDP mit Namen meldet, ist der Host aus der Virtualisierung.
                    var lldpHost = known is null && lead.SystemName is { } sent && hostsAt.TryGetValue(key, out var keysHere)
                        ? keysHere.Select(k => hostByKey[k]).FirstOrDefault(h => string.Equals(Short(h.Name), Short(sent.Trim()), StringComparison.OrdinalIgnoreCase))
                        : null;
                    neighbor = known is not null
                        ? new CablingPortNeighbor(known.Name, remote, known.Kind.ToString(), true, known.IpAddress, inMap(DeviceNode(known.Id)), Href(known.Id))
                        : lldpComputers.TryGetValue(lead, out var computer)
                            // Die Port-ID eines Rechners ist meist die MAC seiner Karte: als Gegenstelle nichtssagend.
                            ? new CablingPortNeighbor(computer.Name, WakeOnLan.NormalizeMac(remote) is null ? remote : null, computer.Role.ToString(), true,
                                computer.Address ?? lead.ManagementAddress, null, $"computers/{computer.Id}")
                        : lldpHost is not null
                            ? new CablingPortNeighbor(lldpHost.Name, remote, nameof(DeviceKind.Hypervisor), true, lldpHost.Address ?? lead.ManagementAddress,
                                inMap("h:" + lldpHost.Key), lldpHost.Href)
                            : new CablingPortNeighbor(lead.DisplayName, remote, NeighborIcon(lead.Capabilities), false, lead.ManagementAddress,
                                inMap("n:" + NeighborKey(lead)), null);
                }
                var infraHere = infraAt.TryGetValue(key, out var infraId) ? deviceById[infraId] : null;
                var uplinkNeighbor = known is not null ? IsInfrastructure(known.Kind) : lead?.LeadsToInfrastructure ?? false;

                string category;
                string? title = null, node = null, href = null;
                IReadOnlyList<string> others = [];
                var listMacs = true;
                if (hostsAt.TryGetValue(key, out var hostKeys))
                {
                    category = CablingPortCategory.Host;
                    title = string.Join(", ", hostKeys.Select(k => hostByKey[k].Name));
                    node = inMap("h:" + hostKeys[0]);
                    href = hostByKey[hostKeys[0]].Href;
                }
                else if (lead is not null && uplinkNeighbor && known is null)
                {
                    category = CablingPortCategory.Unknown;
                    title = neighbor!.Name;
                    node = neighbor.Node;
                    listMacs = false;
                }
                else if (uplinkNeighbor || infraHere is not null || rows.Any(r => r.Uplink))
                {
                    category = CablingPortCategory.Uplink;
                    var upper = known ?? infraHere;
                    title = upper?.Name;
                    node = upper is null ? null : inMap(DeviceNode(upper.Id));
                    href = upper is null ? null : Href(upper.Id);
                    listMacs = false;
                }
                else if (orphanPorts.Contains(key))
                {
                    category = CablingPortCategory.Vms;
                    var vms = here.Where(m => m.Kind == CablingOwner.Vm).Select(m => m.Name!).ToList();
                    title = vms.FirstOrDefault();
                    others = [.. vms.Skip(1)];
                    node = inMap("vm:" + self);
                }
                else if (here.Count >= UnmanagedSwitchMacs && lldp.Count == 0)
                {
                    category = CablingPortCategory.Many;
                    node = inMap(self);
                }
                else if (Helper(lldp, here, LldpCapabilities.Telephone, nameof(DeviceKind.Phone)) is { } phone)
                {
                    category = CablingPortCategory.Phone;
                    (title, node, href) = phone;
                    others = [.. here.Where(m => m.Kind is CablingOwner.Computer or CablingOwner.Vm && m.Name is not null).Select(m => m.Name!)];
                }
                else if (Helper(lldp, here, LldpCapabilities.AccessPoint, nameof(DeviceKind.AccessPoint)) is { } accessPoint)
                {
                    category = CablingPortCategory.AccessPoint;
                    (title, node, href) = accessPoint;
                }
                else if (here.Where(m => m.Kind is CablingOwner.Computer or CablingOwner.Vm or CablingOwner.Hidden).ToList() is { Count: > 0 } computers)
                {
                    category = CablingPortCategory.Computer;
                    title = computers[0].Name;
                    others = [.. computers.Skip(1).Select(m => m.Name).OfType<string>()];
                    href = computers[0].Href;
                    node = inMap("pc:" + switchId) ?? (computers[0].Href is { } computerHref && int.TryParse(computerHref.AsSpan("computers/".Length), out var computerId)
                        && vmNode.TryGetValue(computerId, out var vms) ? inMap(vms) : null);
                }
                else if (here.Where(m => m.Kind == CablingOwner.Device).ToList() is { Count: > 0 } found)
                {
                    category = CablingPortCategory.Device;
                    title = found[0].Name;
                    others = [.. found.Skip(1).Select(m => m.Name).OfType<string>()];
                    href = found[0].Href;
                    node = found[0].Href is { } deviceHref && int.TryParse(deviceHref.AsSpan("devices/".Length), out var deviceId) ? inMap(DeviceNode(deviceId)) : null;
                }
                else if (lead is not null && known is not null)
                {
                    // Ein Gerät im Inventar, das sich nur per LLDP meldet (seine Adresse steht nicht in der MAC-Tabelle).
                    category = known.Kind == DeviceKind.Phone ? CablingPortCategory.Phone
                        : known.Kind == DeviceKind.AccessPoint ? CablingPortCategory.AccessPoint : CablingPortCategory.Device;
                    title = known.Name;
                    node = neighbor!.Node;
                    href = neighbor.Href;
                }
                else if (lead is not null && lldpComputers.TryGetValue(lead, out var lldpComputer))
                {
                    // Ein Rechner im Inventar, der sich nur per LLDP meldet (keine seiner Adressen steht in der MAC-Tabelle).
                    category = CablingPortCategory.Computer;
                    title = lldpComputer.Name;
                    href = neighbor!.Href;
                }
                else if (here.Count > 0 || lead is not null)
                {
                    category = CablingPortCategory.Unknown;
                    title = neighbor?.Name ?? here.FirstOrDefault(m => m.Name is not null)?.Name;
                    node = neighbor?.Node;
                }
                else
                    category = CablingPortCategory.Free;

                var listedMacs = listMacs ? here : [];
                result.Add(new CablingPort(switchId, name, category, info is not null, info?.Up, info?.SpeedMbps, info?.Alias, info?.Aggregate ?? false,
                    title, others, listedMacs, macs - listedMacs.Count, vlans, neighbor, node, href, info?.Medium ?? PortMedium.Unknown, info?.MauType,
                    info?.Bundle, info?.BundleActive, info?.BundleMode ?? PortBundleMode.Unknown));
            }
        }
        return result;

        // Telefon oder Access Point am Port: per LLDP gemeldet oder als Gerät dieser Art in der MAC-Tabelle.
        (string? Title, string? Node, string? Href)? Helper(List<DeviceNeighbor> lldp, List<CablingPortMac> here, LldpCapabilities capability, string kind)
        {
            if (lldp.FirstOrDefault(n => n.Capabilities.HasFlag(capability)) is { } reported)
                return reported.NeighborDeviceId is { } id && deviceById.TryGetValue(id, out var device)
                    ? (device.Name, inMap(DeviceNode(id)), Href(id))
                    : (reported.DisplayName, null, null);
            if (here.FirstOrDefault(m => m.Kind == CablingOwner.Device && m.Icon == kind) is { } owner)
                return (owner.Name, owner.Href is { } h && int.TryParse(h.AsSpan("devices/".Length), out var id2) ? inMap(DeviceNode(id2)) : null, owner.Href);
            return null;
        }
    }

    /// <summary>Ein Nachbar außerhalb des Inventars, gleich wer ihn meldet: über die Chassis-ID, sonst Name oder Adresse.</summary>
    /// <summary>
    /// LLDP-Nachbarn außerhalb des Gerätescans, die keine Switches oder Router sind und den Namen genau eines Rechners nennen
    /// (ohne Domäne, Groß- und Kleinschreibung egal) oder als Chassis- bzw. Port-ID die MAC einer seiner Karten.
    /// </summary>
    private static Dictionary<DeviceNeighbor, CablingComputer> LldpComputers(IReadOnlyList<DeviceNeighbor> neighbors, IReadOnlyList<CablingComputer> computers)
    {
        var result = new Dictionary<DeviceNeighbor, CablingComputer>(ReferenceEqualityComparer.Instance);
        var candidates = neighbors.Where(n => n.NeighborDeviceId is null && !n.LeadsToInfrastructure).ToList();
        if (candidates.Count == 0)
            return result;
        static string Short(string name) => System.Net.IPAddress.TryParse(name, out _) ? name : name.Trim().Split('.')[0];
        var byName = computers.GroupBy(c => Short(c.Name), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byMac = computers.SelectMany(c => c.Macs.Select(m => (Mac: m, Computer: c))).GroupBy(x => x.Mac, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(x => x.Computer.Id).Distinct().Count() == 1).ToDictionary(g => g.Key, g => g.First().Computer, StringComparer.OrdinalIgnoreCase);
        foreach (var n in candidates)
        {
            if (!string.IsNullOrWhiteSpace(n.SystemName) && byName.TryGetValue(Short(n.SystemName), out var named))
                result[n] = named;
            else if (new[] { n.ChassisId, n.PortId }.Select(WakeOnLan.NormalizeMac).OfType<string>().Select(m => byMac.GetValueOrDefault(m)).OfType<CablingComputer>()
                         .FirstOrDefault() is { } owner)
                result[n] = owner;
        }
        return result;
    }

    private static string NeighborKey(DeviceNeighbor n) =>
        (WakeOnLan.NormalizeMac(n.ChassisId) ?? n.ChassisId ?? n.SystemName ?? n.ManagementAddress ?? $"{n.NetworkDeviceId}/{n.LocalPort}").ToLowerInvariant();

    /// <summary>Ein gescanntes Gerät ist der Host, wenn Adresse oder Kurzname passen (vCenter führt Hosts unter Name oder IP).</summary>
    private static bool SameHost(CablingHost host, CablingDevice device) =>
        string.Equals(host.Name, device.IpAddress, StringComparison.OrdinalIgnoreCase)
        || string.Equals(host.Address, device.IpAddress, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Short(host.Name), Short(device.Name), StringComparison.OrdinalIgnoreCase);

    private static string Short(string name) => System.Net.IPAddress.TryParse(name, out _) ? name : name.Split('.')[0];
}
