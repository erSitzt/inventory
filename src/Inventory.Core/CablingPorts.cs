using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Was an einem Port eines Switches hängt; die Oberfläche färbt die Ports danach.</summary>
public static class CablingPortCategory
{
    /// <summary>Ein weiterer Switch, Router oder Firewall im Inventar (LLDP oder dessen MAC am Port).</summary>
    public const string Uplink = "uplink";
    /// <summary>Ein Hypervisor-Host; die Adressen seiner VMs gehören zu ihm.</summary>
    public const string Host = "host";
    /// <summary>Virtuelle Maschinen ohne bekannten Host.</summary>
    public const string Vms = "vms";
    /// <summary>Viele Adressen ohne LLDP-Nachbarn: dahinter hängt vermutlich ein Switch ohne Verwaltung.</summary>
    public const string Many = "many";
    public const string Phone = "phone";
    public const string AccessPoint = "accesspoint";
    public const string Computer = "computer";
    public const string Device = "device";
    /// <summary>Nicht im Inventar: ein LLDP-Nachbar oder Adressen, die zu nichts im Inventar gehören.</summary>
    public const string Unknown = "unknown";
    /// <summary>Keine Adresse gelernt, kein Nachbar.</summary>
    public const string Free = "free";

    /// <summary>Reihenfolge für Legenden.</summary>
    public static IReadOnlyList<string> All { get; } = [Uplink, Host, Computer, Phone, Device, AccessPoint, Vms, Many, Unknown, Free];
}

/// <summary>Wem eine Adresse an einem Port gehört.</summary>
public static class CablingOwner
{
    public const string Host = "host";
    public const string Vm = "vm";
    public const string Computer = "computer";
    public const string Device = "device";
    /// <summary>Ein Gerät, das sich per LLDP meldet, aber nicht im Inventar ist.</summary>
    public const string Neighbor = "neighbor";
    /// <summary>Ein Rechner, den der Benutzer nicht sehen darf.</summary>
    public const string Hidden = "hidden";
    public const string Unknown = "unknown";

    internal static int Rank(string kind) => kind switch
    {
        Host => 0, Vm => 1, Computer => 2, Device => 3, Neighbor => 4, Hidden => 5, _ => 6,
    };
}

/// <summary>Eine Adresse, die ein Switch an einem Port gelernt hat, mit dem, dem sie gehört.</summary>
/// <param name="Kind">Siehe <see cref="CablingOwner"/>.</param>
/// <param name="Icon">Rolle des Rechners bzw. Art des Geräts wie bei <see cref="CablingNode.Icon"/>.</param>
/// <param name="Detail">Bei VMs der Host (leer = unbekannt).</param>
/// <param name="Guess">Der Host der VM ist nur vermutet.</param>
public sealed record CablingPortMac(string Mac, int? Vlan, string Kind, string? Name, string? Icon, string? Href, string? Detail = null, bool Guess = false);

/// <param name="Port">Der Port auf seiner Seite, soweit bekannt.</param>
/// <param name="Known">Der Nachbar ist im Inventar.</param>
/// <param name="Node">Sein Knoten in der Karte; null = er steht nicht darin (Telefone außerhalb des Inventars).</param>
public sealed record CablingPortNeighbor(string Name, string? Port, string Icon, bool Known, string? Address, string? Node, string? Href);

/// <summary>Ein Port eines Switches, Routers oder einer Firewall und was daran hängt.</summary>
/// <param name="Switch">Id des Geräts.</param>
/// <param name="Listed">Der Port steht in der Portliste des Switches (IF-MIB); sonst nur aus MAC-Tabelle oder LLDP bekannt.</param>
/// <param name="Title">Was am Port hängt: Nachbar, Host, Telefon, Gerät oder der erste Rechner; null bei bloßen Adressen.</param>
/// <param name="Others">Weitere Namen am Port: Rechner hinter dem Telefon, weitere Rechner oder Geräte.</param>
/// <param name="Macs">Die hier angeschlossenen Adressen (nicht die, die nur durchziehen).</param>
/// <param name="Transit">Adressen, die nur durchziehen (Uplink) oder an einem anderen Port näher angeschlossen sind.</param>
/// <param name="Node">Der Knoten der Karte, der zeigt, was hier hängt.</param>
/// <param name="Href">Seite dessen, was hier hängt.</param>
/// <param name="Medium">Aktives Medium laut MAU-MIB (Kupfer, Glasfaser, DAC).</param>
/// <param name="MauType">Ethernet-Typ laut MAU-MIB, z. B. 1000BASE-SX.</param>
/// <param name="Bundle">Das Bündel, zu dem der Port gehört (Name des Bündel-Ports); null = keinem.</param>
/// <param name="BundleActive">Der Port trägt im Bündel Verkehr; false = nicht ausgewählt; null = unbekannt (dann zählt der Link).</param>
/// <param name="BundleMode">Beim Bündel-Port: LACP oder statisch.</param>
public sealed record CablingPort(int Switch, string Name, string Category, bool Listed, bool? Up, int? SpeedMbps, string? Alias, bool Aggregate,
    string? Title, IReadOnlyList<string> Others, IReadOnlyList<CablingPortMac> Macs, int Transit, IReadOnlyList<int> Vlans,
    CablingPortNeighbor? Neighbor, string? Node, string? Href, PortMedium Medium = PortMedium.Unknown, string? MauType = null,
    string? Bundle = null, bool? BundleActive = null, PortBundleMode BundleMode = PortBundleMode.Unknown);

/// <summary>Wo ein Rechner, Gerät, Host oder LLDP-Nachbar angeschlossen ist; Grundlage der Pfadsuche.</summary>
/// <param name="Key">"c12" Rechner, "d5" Gerät, "h:v7" Host, "vm:v7:name" VM ohne Inventar, "n:…" LLDP-Nachbar, "mac:…" bloße Adresse.</param>
/// <param name="Kind">Siehe <see cref="CablingOwner"/>.</param>
/// <param name="Node">Der Knoten der Karte, in dem er steht (eigener Knoten, Gruppe oder Host); null = nicht in der Karte.</param>
/// <param name="Switch">Das Gerät, das seine Adresse gelernt hat oder ihn per LLDP meldet; null = an keinem Port (oder selbst Switch, Router).</param>
/// <param name="Lldp">Der Switch meldet ihn per LLDP.</param>
/// <param name="RemotePort">Sein eigener Port, soweit LLDP ihn nennt.</param>
/// <param name="Mac">Die Adresse, die der Switch an <paramref name="Port"/> gelernt hat.</param>
/// <param name="Via">Telefon oder Access Point am selben Port, über den er angeschlossen ist; <paramref name="ViaIcon"/> Phone oder AccessPoint.</param>
/// <param name="Host">Bei VMs der Host (Schlüssel wie <see cref="CablingHost.Key"/>).</param>
/// <param name="HostGuessed">Der Host ist nur vermutet: an ihrem Port hängt nur er.</param>
/// <param name="Aliases">Bei einem Gerät unter mehreren Adressen die übrigen (<see cref="DeviceGroups"/>).</param>
public sealed record CablingLocation(string Key, string Kind, string Name, string Icon, string? Href, string? Address, IReadOnlyList<string> Macs,
    bool Online, string? Node, int? Switch = null, string? Port = null, int? Vlan = null, bool Lldp = false, string? RemotePort = null, string? Mac = null,
    string? Via = null, string? ViaNode = null, string? ViaIcon = null, string? Host = null, bool HostGuessed = false, bool Virtual = false,
    IReadOnlyList<string>? Aliases = null);

/// <summary>Ein Glied des Pfads: der Gesuchte, Telefon oder Access Point, Host, Switches bis zum Gateway.</summary>
public sealed record CablingHop(string? Node, string Name, string Icon, string Kind, string? Address, string? Href, bool Guess = false);

/// <summary>Die Verbindung zwischen zwei Gliedern.</summary>
/// <param name="How">lldp, mac, via (über Telefon oder Access Point), vm (läuft auf), guess (läuft vermutlich auf).</param>
/// <param name="LowerPort">Port am unteren Glied (näher am Gesuchten), soweit bekannt.</param>
/// <param name="UpperPort">Port am oberen Glied.</param>
public sealed record CablingHopLink(string How, string? LowerPort, string? UpperPort);

/// <summary>Eine Aussage der Pfadsuche; die Oberfläche formuliert sie aus Code und Argumenten (<see cref="CablingTraceCode"/>).</summary>
public sealed record CablingStatement(string Code, IReadOnlyList<string> Args);

/// <param name="Found">Der Gesuchte hängt an einem Port (oder ist selbst Teil der Verkabelung).</param>
/// <param name="Proofs">Woher die Verbindungen bekannt sind, vom Gesuchten nach oben.</param>
/// <param name="Hints">Ohne Fund: mögliche Gründe.</param>
public sealed record CablingTrace(CablingLocation Target, bool Found, IReadOnlyList<CablingHop> Hops, IReadOnlyList<CablingHopLink> Links,
    CablingStatement Answer, IReadOnlyList<CablingStatement> Proofs, IReadOnlyList<CablingStatement> Hints);

/// <summary>Codes der Aussagen in <see cref="CablingTrace"/>, mit ihren Argumenten.</summary>
public static class CablingTraceCode
{
    /// <summary>Name, Switch, Port, VLAN (leer = keins), über (leer = direkt), Art des Vermittlers (Phone, AccessPoint).</summary>
    public const string AtPort = "at-port";
    /// <summary>VM, Host, Switch, Port des Hosts.</summary>
    public const string OnHost = "on-host";
    /// <summary>VM, Host.</summary>
    public const string OnHostWithoutPort = "on-host-without-port";
    /// <summary>VM, vermuteter Host, Switch, Port.</summary>
    public const string GuessedHost = "guessed-host";
    /// <summary>VM, Switch, Port.</summary>
    public const string VmAtPort = "vm-at-port";
    /// <summary>Name, Wurzel, Zahl der Verbindungen bis dorthin.</summary>
    public const string Infrastructure = "infrastructure";
    /// <summary>Name.</summary>
    public const string Root = "root";
    /// <summary>Name, Switch, Port.</summary>
    public const string Neighbor = "neighbor";
    /// <summary>Adresse, Switch, Port.</summary>
    public const string UnknownMac = "unknown-mac";
    /// <summary>Adresse, Switch, Port: gehört zu einem Rechner, den der Benutzer nicht sehen darf.</summary>
    public const string HiddenMac = "hidden-mac";
    /// <summary>Name.</summary>
    public const string Missing = "missing";

    /// <summary>Switch, MAC, Name, Port, VLAN (leer = keins).</summary>
    public const string MacLearned = "mac-learned";
    /// <summary>Switch, MAC, Port, VLAN.</summary>
    public const string MacOnly = "mac-only";
    /// <summary>Switch, MAC, Port: gelernt, ohne etwas über den Besitzer zu sagen.</summary>
    public const string MacSeen = "mac-seen";
    /// <summary>Switch, Port, Name, eigener Port (leer = unbekannt).</summary>
    public const string LldpReported = "lldp-reported";
    /// <summary>Port, Vermittler, Art (Phone, AccessPoint), Name.</summary>
    public const string Via = "via";
    /// <summary>VM, Host.</summary>
    public const string HostReports = "host-reports";
    /// <summary>VM, Host, Switch, Port.</summary>
    public const string HostGuess = "host-guess";
    /// <summary>Host, Switch, Port.</summary>
    public const string HostPort = "host-port";
    /// <summary>Unteres Gerät, sein Port (leer = unbekannt), oberes Gerät, dessen Port.</summary>
    public const string LinkLldp = "link-lldp";
    /// <summary>Unteres Gerät, oberes Gerät, Port am oberen.</summary>
    public const string LinkMac = "link-mac";

    /// <summary>Name.</summary>
    public const string NoMac = "no-mac";
    /// <summary>Name.</summary>
    public const string Offline = "offline";
    /// <summary>Adressen, Zahl der Switches mit MAC-Tabelle.</summary>
    public const string NotLearned = "not-learned";
    /// <summary>Switch, Port, Zahl der Adressen.</summary>
    public const string Unmanaged = "unmanaged";
    /// <summary>Name, Switch, Port.</summary>
    public const string OutsideNeighbor = "outside-neighbor";
    /// <summary>Namen der Switches.</summary>
    public const string NoMacTable = "no-mac-table";
    /// <summary>Args: Namen der Switches, die nicht mehr auf SNMP antworten (bis zu fünf).</summary>
    public const string SnmpSilent = "snmp-silent";
}

/// <summary>Sucht in der Verkabelungskarte, wo ein Rechner, Gerät, Host oder eine Adresse angeschlossen ist, und den Weg bis zum Gateway.</summary>
public static class CablingPaths
{
    /// <summary>Treffer für Name, IP-Adresse oder MAC-Adresse; genaue Treffer zuerst.</summary>
    public static IReadOnlyList<CablingLocation> Find(CablingMap map, string? query, int limit = 10)
    {
        var q = query?.Trim() ?? "";
        if (q.Length < 2)
            return [];
        if (WakeOnLan.NormalizeMac(q) is { } mac && q.Count(char.IsAsciiHexDigit) == 12)
        {
            var owned = map.Locations.Where(l => l.Macs.Contains(mac, StringComparer.OrdinalIgnoreCase)).ToList();
            if (owned.Count > 0)
                return owned;
            // Eine Adresse, die zu nichts im Inventar gehört oder zu einem Rechner, den der Benutzer nicht sehen darf: wo sie angeschlossen ist.
            return [.. map.Ports.SelectMany(p => p.Macs.Where(m => string.Equals(m.Mac, mac, StringComparison.OrdinalIgnoreCase)).Select(m => (Port: p, Entry: m)))
                .Take(1).Select(x => new CablingLocation("mac:" + mac, x.Entry.Kind == CablingOwner.Hidden ? CablingOwner.Hidden : CablingOwner.Unknown, mac,
                    nameof(DeviceKind.Unknown), null, null, [mac], true,
                    CablingMapBuilder.DeviceNode(x.Port.Switch), x.Port.Switch, x.Port.Name, x.Entry.Vlan, Mac: mac))];
        }
        int Score(CablingLocation l)
        {
            // Ein Gerät unter mehreren Adressen findet die Suche unter jeder davon.
            var addresses = (l.Aliases ?? []).Prepend(l.Address).OfType<string>().ToList();
            if (string.Equals(l.Name, q, StringComparison.OrdinalIgnoreCase) || addresses.Any(a => string.Equals(a, q, StringComparison.OrdinalIgnoreCase))
                || string.Equals(l.Name.Split('.')[0], q, StringComparison.OrdinalIgnoreCase))
                return 0;
            if (l.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) || addresses.Any(a => a.StartsWith(q, StringComparison.OrdinalIgnoreCase)))
                return 1;
            return l.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ? 2 : -1;
        }
        return [.. map.Locations.Select(l => (Location: l, Score: Score(l))).Where(x => x.Score >= 0)
            .OrderBy(x => x.Score).ThenBy(x => x.Location.Name, StringComparer.OrdinalIgnoreCase).Take(limit).Select(x => x.Location)];
    }

    /// <summary>Der Weg vom Gesuchten über Telefon, Access Point oder Host und die Switches bis zum Gateway, mit den Belegen.</summary>
    public static CablingTrace Trace(CablingMap map, CablingLocation target)
    {
        var nodes = map.Nodes.ToDictionary(n => n.Id);
        var hops = new List<CablingHop> { new(target.Node, target.Name, target.Icon, target.Kind, target.Address, target.Href) };
        var links = new List<CablingHopLink>();
        var proofs = new List<CablingStatement>();
        string SwitchName(int id) => nodes.TryGetValue(CablingMapBuilder.DeviceNode(id), out var node) ? node.Label : "#" + id;
        string Vlan(int? vlan) => vlan?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

        // Selbst Teil der Verkabelung (Switch, Router, Firewall, LLDP-Nachbar mit eigenem Knoten ohne bekannten Port).
        if (target.Switch is null && target.Node is { } own && IsInfrastructure(nodes.GetValueOrDefault(own)))
        {
            var chain = Upstream(map, nodes, own);
            hops.Clear();
            hops.AddRange(chain.Select(id => Hop(nodes[id])));
            Climb(map, nodes, chain, links, proofs);
            var answer = chain.Count == 1 ? new CablingStatement(CablingTraceCode.Root, [target.Name])
                : new CablingStatement(CablingTraceCode.Infrastructure, [target.Name, nodes[chain[^1]].Label, (chain.Count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)]);
            return new CablingTrace(target, true, hops, links, answer, proofs, []);
        }

        // VMs: erst der Host, dann dessen Anschluss (bevorzugt der Port, an dem die Adresse der VM steht).
        var attached = target;
        CablingStatement? first = null;
        if (target.Host is { } hostKey && map.Locations.FirstOrDefault(l => l.Key == "h:" + hostKey) is { } host)
        {
            links.Add(new CablingHopLink(target.HostGuessed ? "guess" : "vm", null, null));
            hops.Add(new CablingHop(host.Node, host.Name, host.Icon, host.Kind, host.Address, host.Href, target.HostGuessed));
            proofs.Add(target.HostGuessed
                ? new CablingStatement(CablingTraceCode.HostGuess, [target.Name, host.Name, target.Switch is { } s ? SwitchName(s) : "", target.Port ?? ""])
                : new CablingStatement(CablingTraceCode.HostReports, [target.Name, host.Name]));
            attached = target.Switch is not null ? target with { Lldp = host.Switch == target.Switch && host.Lldp, RemotePort = null } : host;
            if (attached.Switch is null)
                return new CablingTrace(target, false, hops, links, new CablingStatement(CablingTraceCode.OnHostWithoutPort, [target.Name, host.Name]), proofs,
                    Hints(map, host));
            var at = SwitchName(attached.Switch.Value);
            first = target.HostGuessed
                ? new CablingStatement(CablingTraceCode.GuessedHost, [target.Name, host.Name, at, attached.Port ?? ""])
                : new CablingStatement(CablingTraceCode.OnHost, [target.Name, host.Name, at, attached.Port ?? ""]);
            proofs.Add(target.Switch is not null && target.Mac is { } vmMac
                ? new CablingStatement(CablingTraceCode.MacLearned, [at, vmMac, target.Name, target.Port ?? "", Vlan(target.Vlan)])
                : new CablingStatement(CablingTraceCode.HostPort, [host.Name, at, host.Port ?? ""]));
        }
        else if (target.Switch is null)
            return new CablingTrace(target, false, hops, [], new CablingStatement(CablingTraceCode.Missing, [target.Name]), [], Hints(map, target));

        var switchId = attached.Switch!.Value;
        var switchName = SwitchName(switchId);
        if (attached.Via is { } via && target.Host is null)
        {
            links.Add(new CablingHopLink("via", null, null));
            hops.Add(new CablingHop(attached.ViaNode, via, attached.ViaIcon ?? nameof(DeviceKind.Phone), CablingOwner.Device, null,
                attached.ViaNode is { } viaNode && nodes.TryGetValue(viaNode, out var viaHop) ? viaHop.Href : null));
            links.Add(new CablingHopLink(CablingLinkKind.Lldp, null, attached.Port));
            proofs.Add(new CablingStatement(CablingTraceCode.MacLearned, [switchName, attached.Mac ?? "", target.Name, attached.Port ?? "", Vlan(attached.Vlan)]));
            proofs.Add(new CablingStatement(CablingTraceCode.Via, [attached.Port ?? "", via, attached.ViaIcon ?? nameof(DeviceKind.Phone), target.Name]));
        }
        else
        {
            links.Add(new CablingHopLink(attached.Lldp ? CablingLinkKind.Lldp : CablingLinkKind.Mac, attached.RemotePort, attached.Port));
            if (first is null)
                proofs.Add(attached.Lldp
                    ? new CablingStatement(CablingTraceCode.LldpReported, [switchName, attached.Port ?? "", target.Name, attached.RemotePort ?? ""])
                    : target.Kind == CablingOwner.Unknown
                        ? new CablingStatement(CablingTraceCode.MacOnly, [switchName, attached.Mac ?? "", attached.Port ?? "", Vlan(attached.Vlan)])
                    : target.Kind == CablingOwner.Hidden
                        ? new CablingStatement(CablingTraceCode.MacSeen, [switchName, attached.Mac ?? "", attached.Port ?? ""])
                        : target.Kind == CablingOwner.Host
                            ? new CablingStatement(CablingTraceCode.HostPort, [target.Name, switchName, attached.Port ?? ""])
                            : new CablingStatement(CablingTraceCode.MacLearned, [switchName, attached.Mac ?? "", target.Name, attached.Port ?? "", Vlan(attached.Vlan)]));
        }
        var up = Upstream(map, nodes, CablingMapBuilder.DeviceNode(switchId));
        hops.AddRange(up.Select(id => Hop(nodes[id])));
        Climb(map, nodes, up, links, proofs);

        first ??= target.Kind switch
        {
            CablingOwner.Unknown => new CablingStatement(CablingTraceCode.UnknownMac, [target.Name, switchName, attached.Port ?? ""]),
            CablingOwner.Hidden => new CablingStatement(CablingTraceCode.HiddenMac, [target.Name, switchName, attached.Port ?? ""]),
            CablingOwner.Neighbor => new CablingStatement(CablingTraceCode.Neighbor, [target.Name, switchName, attached.Port ?? ""]),
            CablingOwner.Vm => new CablingStatement(CablingTraceCode.VmAtPort, [target.Name, switchName, attached.Port ?? ""]),
            _ => new CablingStatement(CablingTraceCode.AtPort, [target.Name, switchName, attached.Port ?? "", Vlan(attached.Vlan), attached.Via ?? "",
                attached.ViaIcon ?? ""]),
        };
        return new CablingTrace(target, true, hops, links, first, proofs, []);
    }

    private static bool IsInfrastructure(CablingNode? node) => node is not null
        && (node.Type == CablingNodeType.Device && CablingMapBuilder.IsInfrastructure(node.Icon)
            || node.Type == CablingNodeType.Neighbor && node.Icon != nameof(DeviceKind.AccessPoint));

    private static CablingHop Hop(CablingNode node) => new(node.Id, node.Label, node.Icon,
        node.Type == CablingNodeType.Neighbor ? CablingOwner.Neighbor : CablingOwner.Device, node.Address, node.Href);

    /// <summary>
    /// Der kürzeste Weg über Switches, Router und Firewalls zur Wurzel des zusammenhängenden Teils: einem Gateway (Firewall, Router),
    /// sonst dem Gerät mit den meisten Verbindungen (wie die Karte ihre Wurzel wählt).
    /// </summary>
    private static List<string> Upstream(CablingMap map, Dictionary<string, CablingNode> nodes, string start)
    {
        var infra = map.Edges.Where(e => IsInfrastructure(nodes.GetValueOrDefault(e.Source)) && IsInfrastructure(nodes.GetValueOrDefault(e.Target))).ToList();
        var next = infra.SelectMany(e => new[] { (e.Source, e.Target), (e.Target, e.Source) }).ToLookup(x => x.Item1, x => x.Item2);
        var degree = map.Edges.SelectMany(e => new[] { e.Source, e.Target }).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        var parent = new Dictionary<string, string?> { [start] = null };
        var queue = new Queue<string>([start]);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            foreach (var other in next[id].Distinct().Order(StringComparer.Ordinal))
                if (parent.TryAdd(other, id))
                    queue.Enqueue(other);
        }
        int Rank(string id) => (nodes[id] is { Type: CablingNodeType.Device, Icon: nameof(DeviceKind.Firewall) or nameof(DeviceKind.Router) } ? 1000 : 0)
            + degree.GetValueOrDefault(id);
        var root = parent.Keys.OrderByDescending(Rank).ThenBy(id => nodes[id].Label, StringComparer.OrdinalIgnoreCase).First();
        var chain = new List<string>();
        for (var id = root; id is not null; id = parent[id])
            chain.Add(id);
        chain.Reverse();
        return chain;
    }

    /// <summary>Verbindungen und Belege zwischen aufeinanderfolgenden Switches, Routern und Firewalls.</summary>
    private static void Climb(CablingMap map, Dictionary<string, CablingNode> nodes, List<string> chain, List<CablingHopLink> links, List<CablingStatement> proofs)
    {
        for (var i = 0; i + 1 < chain.Count; i++)
        {
            var (lower, upper) = (chain[i], chain[i + 1]);
            var edge = map.Edges.First(e => e.Source == lower && e.Target == upper || e.Source == upper && e.Target == lower);
            var lowerPort = edge.Source == lower ? edge.SourcePort : edge.TargetPort;
            var upperPort = edge.Source == upper ? edge.SourcePort : edge.TargetPort;
            links.Add(new CablingHopLink(edge.Kind, lowerPort, upperPort));
            proofs.Add(edge.Kind == CablingLinkKind.Lldp
                ? new CablingStatement(CablingTraceCode.LinkLldp, [nodes[lower].Label, lowerPort ?? "", nodes[upper].Label, upperPort ?? ""])
                : new CablingStatement(CablingTraceCode.LinkMac, [nodes[lower].Label, nodes[upper].Label, upperPort ?? ""]));
        }
    }

    /// <summary>Mögliche Gründe, warum etwas an keinem Port steht.</summary>
    private static List<CablingStatement> Hints(CablingMap map, CablingLocation target)
    {
        var hints = new List<CablingStatement>();
        if (target.Macs.Count == 0)
            hints.Add(new CablingStatement(CablingTraceCode.NoMac, [target.Name]));
        else
        {
            if (!target.Online)
                hints.Add(new CablingStatement(CablingTraceCode.Offline, [target.Name]));
            // Nur Switches mit MAC-Tabelle: die Portliste kennt auch die, deren Tabelle nicht kam.
            var switches = map.Ports.Where(p => p.Macs.Count > 0 || p.Transit > 0).Select(p => p.Switch).Distinct().Count();
            if (switches > 0)
                hints.Add(new CablingStatement(CablingTraceCode.NotLearned, [string.Join(", ", target.Macs.Take(3)), switches.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
        }
        foreach (var finding in map.Findings.Where(f => f.Code == CablingFindingCode.UnmanagedSwitch).Take(3))
            hints.Add(new CablingStatement(CablingTraceCode.Unmanaged, finding.Args));
        foreach (var finding in map.Findings.Where(f => f.Code == CablingFindingCode.UnknownNeighbor).Take(3))
            hints.Add(new CablingStatement(CablingTraceCode.OutsideNeighbor, [finding.Args[0], finding.Args[1], finding.Args[2]]));
        if (map.Findings.FirstOrDefault(f => f.Code == CablingFindingCode.NoMacTable) is { } blind)
            hints.Add(new CablingStatement(CablingTraceCode.NoMacTable, [blind.Args[1]]));
        if (map.Findings.FirstOrDefault(f => f.Code == CablingFindingCode.SnmpSilent) is { } silent)
            hints.Add(new CablingStatement(CablingTraceCode.SnmpSilent, [silent.Args[1]]));
        return hints;
    }
}

/// <summary>Eine Gruppe nebeneinanderliegender Ports der Front: ab <paramref name="Start"/>, in zwei Reihen die ungeraden oben.</summary>
public sealed record CablingFrontSection(int Start, int Count, bool TwoRows, bool Apart = false);

/// <summary>Ein Portname zerlegt in Text davor, Portnummer und Text danach: "Port: 42 Gigabit - Level" → "Port: ", "42", " Gigabit - Level".</summary>
public sealed record CablingPortName(string Prefix, string Number, string Suffix);

/// <summary>Ein Port-Bündel eines Switches mit seinen Mitgliedern, nach Portnummer.</summary>
public sealed record CablingBundle(CablingPort Port, IReadOnlyList<CablingPort> Members)
{
    /// <summary>So viele Mitglieder tragen Verkehr: laut LACP-Zustand, ohne ihn nach dem Link.</summary>
    public int Carrying => Members.Count(CablingBundles.Carries);
}

/// <summary>Port-Bündel (LACP, Trunk, Bridge-Aggregation) und ihre Mitglieder.</summary>
public static class CablingBundles
{
    /// <summary>Das Mitglied trägt im Bündel Verkehr; ist der Zustand nicht gemeldet (statisches Bündel), zählt der Link.</summary>
    public static bool Carries(CablingPort member) => member.BundleActive ?? member.Up == true;

    /// <summary>Die Bündel unter den Ports eines Switches, mit den Ports, die zu ihnen gehören.</summary>
    public static IReadOnlyList<CablingBundle> Of(IReadOnlyCollection<CablingPort> ports)
    {
        var members = ports.Where(p => p.Bundle is not null).ToLookup(p => p.Bundle!);
        return [.. ports.Where(p => p.Aggregate).OrderBy(p => p.Name, PortNameComparer.Instance)
            .Select(p => new CablingBundle(p, [.. members[p.Name].OrderBy(m => m.Name, PortNameComparer.Instance)]))];
    }
}

/// <summary>Wie die Ports eines Blocks an der Front eines Switches liegen.</summary>
public static partial class CablingFront
{
    /// <summary>
    /// Zählt zu den Ports des Switches (frei, belegt, Kategorien): kein Bündel, das nur aus seinen Mitgliedern besteht, und kein
    /// Verwaltungsport.
    /// </summary>
    public static bool Counts(CablingPort port) => !port.Aggregate && !IsManagement(port.Name);

    /// <summary>
    /// Die Ports eines Switches, die zählen (<see cref="Counts"/>), ohne die Lanes eines Käfigs, der nicht aufgeteilt ist
    /// (<see cref="Idle"/>).
    /// </summary>
    public static List<CablingPort> Countable(IReadOnlyCollection<CablingPort> ports)
    {
        var idle = Idle(ports);
        return [.. ports.Where(p => Counts(p) && !idle.Contains(p.Name))];
    }

    /// <summary>
    /// Ports, die der Switch meldet, die aber keine eigenen Buchsen oder Verbindungen sind:
    /// <list type="bullet">
    /// <item>Die Lanes von Käfigen, die nicht aufgeteilt sind: AOS-CX meldet zu jedem QSFP-Port (1/1/49) immer auch seine Lanes
    /// (1/1/49:1 bis :4). Solange keine davon Link hat, belegt ist oder zu einem Bündel gehört und der Port selbst gemeldet wird, sind sie keine eigenen
    /// Buchsen. Hat eine Lane Link, ist der Käfig aufgeteilt: Dann zählen die Lanes und der Käfig nicht. Comware meldet einen
    /// aufgeteilten Käfig nur mit seinen Lanes (Ten-GigabitEthernet1/0/50:1).</item>
    /// <item>Bündel ohne Mitglieder, ohne Link und ohne etwas dahinter: Switches mit Broadcom-FASTPATH (UniFi, manche Netgear)
    /// führen alle möglichen Bündel als Schnittstellen (3/1 bis 3/26), auch nicht eingerichtete.</item>
    /// </list>
    /// </summary>
    public static HashSet<string> Idle(IEnumerable<CablingPort> ports)
    {
        var list = ports as IReadOnlyCollection<CablingPort> ?? [.. ports];
        var names = list.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Eine Lane, die zu einem Bündel gehört, ist eingerichtet, auch wenn sie gerade keinen Link hat.
        static bool Unused(CablingPort p) => p.Up != true && p.Category == CablingPortCategory.Free && p.Bundle is null;
        var cages = list.Select(p => (Port: p, Cage: CageOf(p.Name))).Where(x => x.Cage is not null && names.Contains(x.Cage))
            .GroupBy(x => x.Cage!, StringComparer.OrdinalIgnoreCase).ToList();
        var idle = cages.Where(g => g.All(x => Unused(x.Port)))
            .SelectMany(g => g.Select(x => x.Port.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Ist der Käfig aufgeteilt, gehen die Verbindungen über seine Lanes; der Käfig selbst ist dann keine weitere Buchse.
        idle.UnionWith(cages.Where(g => !g.All(x => Unused(x.Port)))
            .Select(g => list.First(p => string.Equals(p.Name, g.Key, StringComparison.OrdinalIgnoreCase))).Where(Unused).Select(p => p.Name));
        var bundled = list.Where(p => p.Bundle is not null).Select(p => p.Bundle!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        idle.UnionWith(list.Where(p => p.Aggregate && Unused(p) && p.Neighbor is null && p.Macs.Count == 0 && p.Transit == 0 && !bundled.Contains(p.Name))
            .Select(p => p.Name));
        return idle;
    }

    /// <summary>Bei einer Lane eines aufteilbaren Käfigs ("1/1/49:2", "Ten-GigabitEthernet1/0/50:1") der Name ohne Lane, sonst null.</summary>
    public static string? CageOf(string name) => Lane().Match(name) is { Success: true } m ? m.Groups[1].Value : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"^(.*\d):[1-8]$")]
    private static partial System.Text.RegularExpressions.Regex Lane();

    /// <summary>
    /// Die Portnummer im Namen: die Ziffern am Ende (GigabitEthernet1/0/24, Trk1), sonst die letzte für sich stehende Zahl,
    /// weil der HP V1810-48G seine Ports "Port: 1 Gigabit - Level" nennt. Ports mit gleichem Text davor und danach bilden
    /// einen Block. Ohne Zahl bleibt die Nummer leer.
    /// </summary>
    public static CablingPortName Split(string name)
    {
        var i = name.Length;
        while (i > 0 && char.IsAsciiDigit(name[i - 1]))
            i--;
        if (i < name.Length)
            return new CablingPortName(name[..i], name[i..], "");
        var last = StandaloneNumber().Matches(name).LastOrDefault();
        return last is null
            ? new CablingPortName(name, "", "")
            : new CablingPortName(name[..last.Index], last.Value, name[(last.Index + last.Length)..]);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![A-Za-z0-9])\d+(?![A-Za-z0-9])")]
    private static partial System.Text.RegularExpressions.Regex StandaloneNumber();

    /// <summary>
    /// Ein Portname für Texte, die selbst „Port“ davorsetzen: ohne ein führendes „Port“ vor der Nummer („Port: 7 Gigabit - Level“
    /// → „7 Gigabit - Level“, „Port  1“ → „1“). Andere Namen bleiben, auch „Port-channel1“.
    /// </summary>
    public static string WithoutPortWord(string name) => PortWord().Replace(name, "", 1);

    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*port\s*:?\s*(?=\d)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex PortWord();

    /// <summary>
    /// Ein Verwaltungsport: die eigene Buchse für das Verwaltungsnetz (ProCurve oobm, Comware M-GigabitEthernet, Aruba CX mgmt).
    /// Daran hängen weder Endgeräte noch Uplinks; er zählt nicht zu den freien oder belegten Ports.
    /// </summary>
    public static bool IsManagement(string name) => ManagementPort().IsMatch(name);

    [System.Text.RegularExpressions.GeneratedRegex(@"^(oobm\d*|mgmt\d*|M-(Gigabit)?Ethernet\d+(/\d+)*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ManagementPort();

    /// <summary>
    /// Ob die Portnummern eines Blocks lückenlos durchlaufen und ungerade beginnen (1, 2, 3 …): Nur dann liegen die ungeraden
    /// oben und die geraden darunter. Bei einer Lücke (1–8, 10–17) stimmte die Reihe danach nicht mehr.
    /// </summary>
    public static bool Consecutive(IReadOnlyList<string> numbers)
    {
        if (numbers.Count == 0)
            return false;
        var previous = -1;
        foreach (var text in numbers)
        {
            if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
                || (previous < 0 ? number % 2 == 0 : number != previous + 1))
                return false;
            previous = number;
        }
        return true;
    }

    /// <summary>
    /// Zwei Reihen in Gruppen zu 12 (bzw. 8), die Uplink-Ports am Ende (24+4, 48+4, 8+2 …) abgesetzt daneben; bis 8 Ports eine
    /// Reihe in Vierergruppen, 4 Ports 2×2. Ohne vollständige, durchnummerierte Portliste (<paramref name="front"/> = false)
    /// eine Reihe in Gruppen zu 12, weil die Lage oben oder unten dann nicht stimmen würde.
    /// </summary>
    public static IReadOnlyList<CablingFrontSection> Sections(int count, bool front)
    {
        static List<CablingFrontSection> Chunks(int start, int count, int size, bool twoRows) =>
            [.. Enumerable.Range(0, (count + size - 1) / size).Select(i => new CablingFrontSection(start + i * size, Math.Min(size, count - i * size), twoRows))];
        if (count <= 0)
            return [];
        if (!front)
            return Chunks(0, count, 12, false);
        static bool Even(int n) => n % 12 == 0 || n % 8 == 0;
        var uplinks = Even(count) ? 0 : new[] { 4, 2 }.FirstOrDefault(k => count - k >= 8 && Even(count - k));
        var main = count - uplinks;
        var sections = main switch
        {
            4 => [new CablingFrontSection(0, 4, true)],
            <= 8 => Chunks(0, main, 4, false),
            // Achtergruppen nur beim 16-Port-Switch; größere Blöcke in Zwölfergruppen, der Rest am Ende kleiner.
            _ => Chunks(0, main, main == 16 ? 8 : 12, true),
        };
        if (uplinks > 0)
            sections.Add(new CablingFrontSection(main, uplinks, uplinks >= 4, Apart: true));
        return sections;
    }
}
