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
}

/// <param name="Icon">Art des Geräts (<see cref="DeviceKind"/>), "Hypervisor", "Desktop" für Rechner, "VirtualMachine" für VMs.</param>
/// <param name="Count">Bei Rechnern und VMs die Anzahl, bei Hosts die Zahl ihrer VMs.</param>
/// <param name="Vlans">Die VLANs, in denen der Knoten Adressen hat.</param>
/// <param name="Search">Weitere Namen und Adressen, unter denen die Suche den Knoten findet (bei Gruppen die der Mitglieder).</param>
public sealed record CablingNode(string Id, string Type, string Label, string Icon, string? Address = null, string? Href = null, bool Online = true,
    int Count = 0, IReadOnlyList<int>? Vlans = null, string? Search = null, int? DeviceId = null, int? SnmpVersion = null, string? SnmpUser = null);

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
public sealed record CablingMap(List<CablingNode> Nodes, List<CablingEdge> Edges, Dictionary<string, List<CablingMember>> Members,
    List<CablingFinding> Findings, int OccupiedPorts, int Hosts = 0, int VirtualMachines = 0, int VmsWithoutHost = 0)
{
    public static CablingMap Empty { get; } = new([], [], [], [], 0);

    public int Switches => Nodes.Count(n => n.Type == CablingNodeType.Device && n.Icon == nameof(DeviceKind.Switch));
    public int Computers => Nodes.Where(n => n.Type == CablingNodeType.Computers).Sum(n => n.Count);
    public int Endpoints => Nodes.Count(n => n.Type == CablingNodeType.Device && !CablingMapBuilder.IsInfrastructure(n.Icon))
        + Nodes.Where(n => n.Type == CablingNodeType.Devices).Sum(n => n.Count) + Computers;
}

/// <summary>Ein gescanntes Gerät, wie die Verkabelungskarte es braucht.</summary>
/// <param name="ChassisId">Die LLDP-Chassis-ID, die das Gerät selbst meldet.</param>
/// <param name="ComputerId">Gehört das Gerät zu einem inventarisierten Rechner, steht dieser als Rechner in der Karte.</param>
public sealed record CablingDevice(int Id, string Name, DeviceKind Kind, string IpAddress, string? MacAddress, string? ChassisId, bool Online,
    bool SnmpResponded, int? SnmpVersion, string? SnmpUser, int? ComputerId);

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

    public static CablingMap Build(IReadOnlyList<CablingDevice> devices, IReadOnlyList<DeviceNeighbor> neighbors, IReadOnlyList<DevicePortMac> portMacs,
        IReadOnlyList<CablingComputer> computers, IReadOnlyList<CablingHost> hosts, bool v3Configured)
    {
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

        // LLDP-Nachbarn außerhalb des Inventars, die Netz weiterleiten (Switch, Router, Access Point): eigene Knoten und ein Befund.
        // Telefone und andere Endgeräte ohne Inventar zeichnet die Karte nicht; ihre Adressen stehen ohnehin am Port.
        foreach (var group in neighbors.Where(n => n.NeighborDeviceId is null && deviceById.ContainsKey(n.NetworkDeviceId)
                     && (n.LeadsToInfrastructure || n.Capabilities.HasFlag(LldpCapabilities.AccessPoint)))
                     .GroupBy(NeighborKey))
        {
            var first = group.First();
            var id = "n:" + group.Key;
            var icon = first.Capabilities.HasFlag(LldpCapabilities.Router) ? nameof(DeviceKind.Router)
                : first.Capabilities.HasFlag(LldpCapabilities.AccessPoint) && !first.Capabilities.HasFlag(LldpCapabilities.Bridge) ? nameof(DeviceKind.AccessPoint)
                : nameof(DeviceKind.Switch);
            extra.Add(new CablingNode(id, CablingNodeType.Neighbor, first.DisplayName, icon, first.ManagementAddress,
                Search: string.Join(' ', new[] { first.ChassisId, first.ManagementAddress, first.SystemDescription }.OfType<string>())));
            foreach (var reporter in group.GroupBy(n => n.NetworkDeviceId))
            {
                edges.Add(new CablingEdge(DeviceNode(reporter.Key), id, CablingLinkKind.Lldp, Join(reporter.Select(n => n.LocalPort)),
                    reporter.Select(n => n.PortDescription ?? n.PortId).OfType<string>().ToList() is { Count: > 0 } remote ? Join(remote) : null));
                used.Add(reporter.Key);
            }
            var by = group.OrderBy(n => n.NetworkDeviceId).First();
            findings.Add(new CablingFinding(CablingFindingCode.UnknownNeighbor, CablingSeverity.Important,
                [id, .. group.Select(n => DeviceNode(n.NetworkDeviceId)).Distinct()], [first.DisplayName, Name(by.NetworkDeviceId), by.LocalPort, first.ManagementAddress ?? ""]));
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
        foreach (var device in devices.Where(d => IsInfrastructure(d.Kind) && !used.Contains(d.Id)))
        {
            var own = new[] { device.MacAddress, WakeOnLan.NormalizeMac(device.ChassisId) }.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var entry = portMacs.Where(e => e.NetworkDeviceId != device.Id && own.Contains(e.MacAddress) && deviceById.ContainsKey(e.NetworkDeviceId))
                .OrderBy(e => e.PortMacCount).ThenBy(e => e.NetworkDeviceId).FirstOrDefault();
            if (entry is null)
                continue;
            edges.Add(new CablingEdge(DeviceNode(entry.NetworkDeviceId), DeviceNode(device.Id), CablingLinkKind.Mac, entry.Port));
            used.Add(entry.NetworkDeviceId);
            used.Add(device.Id);
        }

        // Endgeräte unter den gescannten Geräten: per LLDP verbunden (schon oben) oder über ihre MAC an einem Port.
        foreach (var device in devices)
        {
            if (IsInfrastructure(device.Kind) || device.ComputerId is not null || used.Contains(device.Id) || hostByDevice.ContainsKey(device.Id))
                continue;
            if (Locate([device.MacAddress]) is not { } entry)
                continue;
            edges.Add(new CablingEdge(DeviceNode(entry.NetworkDeviceId), DeviceNode(device.Id), CablingLinkKind.Mac, entry.Port));
            Vlan(DeviceNode(device.Id), entry.Vlan);
            used.Add(entry.NetworkDeviceId);
            used.Add(device.Id);
        }
        foreach (var (deviceId, key) in hostByDevice)
            if (Locate([deviceById[deviceId].MacAddress]) is { } entry)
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
        var hostsAt = hostPorts.Where(h => h.Value.Count > 0).SelectMany(h => h.Value.Select(p => (p, h.Key)))
            .GroupBy(x => x.p).ToDictionary(g => g.Key, g => g.Select(x => x.Key).Distinct().ToList());
        foreach (var bucket in orphans.GroupBy(o => hostsAt.TryGetValue((o.Entry.NetworkDeviceId, o.Entry.Port), out var keys) && keys.Count == 1
                     ? "h:" + keys[0] : DeviceNode(o.Entry.NetworkDeviceId)))
        {
            var guessed = bucket.Key.StartsWith("h:", StringComparison.Ordinal);
            var id = "vm:" + bucket.Key;
            var list = bucket.OrderBy(o => o.Computer.Name, StringComparer.OrdinalIgnoreCase).ToList();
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
            d.Kind.ToString(), d.IpAddress, $"devices/{d.Id}", d.Online, Search: string.Join(' ', new[] { d.MacAddress }.OfType<string>()), DeviceId: d.Id,
            SnmpVersion: d.SnmpResponded ? d.SnmpVersion : null, SnmpUser: d.SnmpUser)).ToList();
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
        if (shown.Where(d => d.Kind == DeviceKind.Switch && d.SnmpResponded && !withTable.Contains(d.Id)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } blind)
            findings.Add(new CablingFinding(CablingFindingCode.NoMacTable, CablingSeverity.Info, [.. blind.Select(d => DeviceNode(d.Id))],
                [blind.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", blind.Take(5).Select(d => d.Name))]));

        // Belegte Ports der Switches, Router und Firewalls in der Karte: alle mit Einträgen in der MAC-Tabelle (auch Uplinks) oder einem LLDP-Nachbarn.
        bool Counted(int id) => used.Contains(id) && IsInfrastructure(deviceById[id].Kind);
        var occupied = portMacs.Where(e => deviceById.ContainsKey(e.NetworkDeviceId) && Counted(e.NetworkDeviceId)).Select(e => (e.NetworkDeviceId, e.Port))
            .Concat(neighbors.Where(n => deviceById.ContainsKey(n.NetworkDeviceId) && Counted(n.NetworkDeviceId)).Select(n => (n.NetworkDeviceId, n.LocalPort)))
            .Distinct().Count();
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

        return new CablingMap(nodes, edges, members, [.. findings.OrderBy(f => f.Severity)], occupied,
            hosts.Count, hosts.Sum(h => h.Vms.Count) + orphans.Count + unplaced.Count, orphans.Count + unplaced.Count);
    }

    /// <summary>Ein Nachbar außerhalb des Inventars, gleich wer ihn meldet: über die Chassis-ID, sonst Name oder Adresse.</summary>
    private static string NeighborKey(DeviceNeighbor n) =>
        (WakeOnLan.NormalizeMac(n.ChassisId) ?? n.ChassisId ?? n.SystemName ?? n.ManagementAddress ?? $"{n.NetworkDeviceId}/{n.LocalPort}").ToLowerInvariant();

    /// <summary>Ein gescanntes Gerät ist der Host, wenn Adresse oder Kurzname passen (vCenter führt Hosts unter Name oder IP).</summary>
    private static bool SameHost(CablingHost host, CablingDevice device) =>
        string.Equals(host.Name, device.IpAddress, StringComparison.OrdinalIgnoreCase)
        || string.Equals(host.Address, device.IpAddress, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Short(host.Name), Short(device.Name), StringComparison.OrdinalIgnoreCase);

    private static string Short(string name) => System.Net.IPAddress.TryParse(name, out _) ? name : name.Split('.')[0];
}
