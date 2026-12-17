using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Woran Inventory erkennt, dass zwei gescannte Adressen dasselbe Gerät sind.</summary>
public enum SameDeviceReason
{
    /// <summary>Das eine Gerät meldet die Adresse des anderen in seiner Schnittstellentabelle (SNMP).</summary>
    Interfaces,
    MacAddress,
    SerialNumber,
    /// <summary>Beide antworten per SNMP mit demselben Namen.</summary>
    SnmpName,
    /// <summary>Gleiche snmpEngineID: derselbe SNMP-Agent (RFC 3411: je Agent eindeutig).</summary>
    SnmpEngineId,
    /// <summary>Von Hand zusammengeführt.</summary>
    Manual,
}

/// <summary>
/// Router oder Firewalls, die vermutlich ein Gerät sind, weil ihre Weboberfläche dasselbe Zertifikat zeigt. Nur ein Vorschlag: ein
/// Wildcard- oder Werkszertifikat kann auf mehreren Geräten liegen.
/// </summary>
/// <param name="Fingerprint">SHA-256 des Zertifikats (Hex).</param>
/// <param name="Subject">Inhaber des Zertifikats, zum Lesen.</param>
/// <param name="Wildcard">Ein Wildcard-Zertifikat (*.example.com im Inhaber oder im Subject Alternative Name) liegt oft auf vielen Geräten: Vorsicht beim Bestätigen.</param>
/// <param name="Devices">Je Gerät (oder schon zusammengeführter Gruppe) das Hauptgerät, nach Adresse.</param>
/// <param name="Addresses">Alle Adressen, die damit eins würden.</param>
public sealed record SameDeviceSuggestion(string Fingerprint, string? Subject, bool Wildcard, IReadOnlyList<int> Devices, IReadOnlyList<string> Addresses);

/// <summary>Ein als "nicht dasselbe Gerät" abgelehnter Vorschlag: das Zertifikat und die Adressen, die er damals verband.</summary>
public sealed record NotSameDevice(string Fingerprint, IReadOnlyList<string> Addresses);

/// <summary>Ein Gerät, das unter mehreren Adressen gescannt wurde, z. B. die Firewall mit einer Adresse in jedem VLAN.</summary>
/// <param name="Primary">Das Gerät, das in den Karten für alle steht (<see cref="DeviceGroups.Ranked"/>).</param>
/// <param name="Members">Alle gescannten Geräte der Gruppe, das Hauptgerät zuerst.</param>
/// <param name="Addresses">Alle Adressen: die der Geräte, ihre Schnittstellen und die von Hand zugeordneten.</param>
/// <param name="Reasons">Die Belege, ohne doppelte.</param>
public sealed record DeviceGroup(int Primary, IReadOnlyList<int> Members, IReadOnlyList<string> Addresses, IReadOnlyList<SameDeviceReason> Reasons)
{
    /// <summary>Wenigstens ein Teil der Gruppe ist von Hand zusammengeführt: nur das lässt sich wieder trennen.</summary>
    public bool Manual => Reasons.Contains(SameDeviceReason.Manual);
}

/// <summary>
/// Fasst gescannte Geräte zusammen, die dasselbe Gerät sind. Gilt für die Subnetz-Karte, die Verkabelung mit Ports und Pfad und die
/// Geräteseite gleich: Schnittstellentabelle eines Routers, gleiche MAC-Adresse, Seriennummer, SNMP-Name oder snmpEngineID und die von Hand
/// zusammengeführten Adressen (Einstellung <see cref="SettingKeys.NetworkMapGatewayGroups"/>).
/// </summary>
/// <remarks>
/// MAC, Seriennummer, SNMP-Name und Engine-ID zählen nur bei Geräten, die Netze verbinden (<see cref="IsRouterLike"/>): Switches mit dem
/// Werksnamen wären sonst eins. Die eigene Schnittstellentabelle eines Routers und die Hand gelten für jedes Gerät.
/// </remarks>
public static class DeviceGroups
{
    /// <summary>Router, Firewall, ein Gerät mit gemeldeten Schnittstellen oder eine VRRP-Adresse.</summary>
    public static bool IsRouterLike(NetworkDevice device) =>
        device.Kind is DeviceKind.Router or DeviceKind.Firewall || Interfaces(device).Any() || DeviceClassifier.IsVrrp(device.MacAddress);

    /// <summary>Die Adressen, die ein Router per SNMP als seine Schnittstellen meldet, mit Präfixlänge.</summary>
    public static IEnumerable<(string Ip, int Prefix)> Interfaces(NetworkDevice device) =>
        (device.InterfaceAddresses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(i => i.Split('/'))
            .Where(p => p.Length == 2 && IpRanges.IsUsable(p[0]) && int.TryParse(p[1], out _))
            .Select(p => (p[0], int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// Dasselbe Gerät unter verschiedenen Adressen, wie die zentrale Firewall, die in jedem Netz das Gateway ist: gleiche MAC-Adresse,
    /// gleiche Seriennummer, gleiche snmpEngineID oder gleicher SNMP-Name. null = kein Beleg.
    /// </summary>
    public static SameDeviceReason? SameBox(NetworkDevice a, NetworkDevice b) =>
        a.MacAddress is not null && a.MacAddress == b.MacAddress ? SameDeviceReason.MacAddress
        : !string.IsNullOrWhiteSpace(a.SerialNumber) && string.Equals(a.SerialNumber, b.SerialNumber, StringComparison.OrdinalIgnoreCase) ? SameDeviceReason.SerialNumber
        : !string.IsNullOrWhiteSpace(a.SnmpEngineId) && string.Equals(a.SnmpEngineId, b.SnmpEngineId, StringComparison.OrdinalIgnoreCase) ? SameDeviceReason.SnmpEngineId
        : a.SnmpResponded && b.SnmpResponded && !string.IsNullOrWhiteSpace(a.DiscoveredName) && string.Equals(a.DiscoveredName, b.DiscoveredName, StringComparison.OrdinalIgnoreCase)
            ? SameDeviceReason.SnmpName
            : null;

    /// <summary>
    /// Die Geräte in der Reihenfolge, in der eines für alle steht: das mit den meisten Schnittstellen (es kennt die anderen), dann
    /// das mit SNMP, mit vergebenem oder gemeldetem Namen, zuletzt die kleinste Adresse.
    /// </summary>
    public static IEnumerable<NetworkDevice> Ranked(IEnumerable<NetworkDevice> devices) => devices
        .OrderByDescending(d => Interfaces(d).Count())
        .ThenByDescending(d => d.SnmpResponded)
        .ThenByDescending(d => d.Name is not null)
        .ThenByDescending(d => d.DiscoveredName is not null)
        .ThenBy(d => IpRanges.SortKey(d.IpAddress))
        .ThenBy(d => d.Id);

    /// <summary>
    /// Die Gruppen mit wenigstens zwei Geräten, dazu ein Gerät, dem von Hand Adressen ohne gescanntes Gerät zugeordnet sind
    /// (ein gescanntes Gateway mit einem, das nur die Rechner melden).
    /// </summary>
    /// <param name="manual">Von Hand zusammengeführt: je Gerät seine Adressen.</param>
    public static List<DeviceGroup> Build(IReadOnlyList<NetworkDevice> devices, IReadOnlyList<IReadOnlyList<string>>? manual = null)
    {
        var root = devices.ToDictionary(d => d.Id, d => d.Id);
        int Find(int id) => root[id] == id ? id : root[id] = Find(root[id]);
        var links = new List<(int A, int B, SameDeviceReason Reason)>();
        void Union(int a, int b, SameDeviceReason reason)
        {
            links.Add((a, b, reason));
            var (ra, rb) = (Find(a), Find(b));
            if (ra != rb)
                root[ra] = rb;
        }

        // Die eigene Schnittstellentabelle eines Routers: Wer unter einer dieser Adressen gescannt wurde, ist er selbst.
        var byAddress = devices.GroupBy(d => d.IpAddress).ToDictionary(g => g.Key, g => g.Select(d => d.Id).ToList());
        foreach (var router in devices)
            foreach (var (ip, _) in Interfaces(router))
                foreach (var other in byAddress.GetValueOrDefault(ip) ?? [])
                    if (other != router.Id)
                        Union(router.Id, other, SameDeviceReason.Interfaces);

        var routers = devices.Where(IsRouterLike).ToList();
        for (var i = 0; i < routers.Count; i++)
            for (var j = i + 1; j < routers.Count; j++)
                if (SameBox(routers[i], routers[j]) is { } reason)
                    Union(routers[i].Id, routers[j].Id, reason);

        // Von Hand: jedes Gerät, dessen Adresse oder Schnittstelle in der Gruppe steht.
        var extra = new Dictionary<int, List<string>>();
        foreach (var group in manual ?? [])
        {
            var set = group.ToHashSet();
            var hit = devices.Where(d => set.Contains(d.IpAddress) || Interfaces(d).Any(i => set.Contains(i.Ip))).Select(d => d.Id).ToList();
            for (var i = 1; i < hit.Count; i++)
                Union(hit[0], hit[i], SameDeviceReason.Manual);
            if (hit.Count > 0)
            {
                if (!extra.TryGetValue(hit[0], out var list))
                    extra[hit[0]] = list = [];
                list.AddRange(group);
            }
        }

        var byId = devices.ToDictionary(d => d.Id);
        var groups = new List<DeviceGroup>();
        foreach (var members in devices.GroupBy(d => Find(d.Id)))
        {
            var ranked = Ranked(members).ToList();
            var ids = ranked.Select(d => d.Id).ToHashSet();
            var own = ranked.SelectMany(Addresses).ToHashSet();
            var manualOnly = ids.SelectMany(id => extra.GetValueOrDefault(id) ?? []).Where(a => IpRanges.IsUsable(a) && !own.Contains(a)).ToList();
            if (ranked.Count < 2 && manualOnly.Count == 0)
                continue;
            var addresses = own.Concat(manualOnly).Where(IpRanges.IsUsable).Distinct().OrderBy(IpRanges.SortKey).ToList();
            var reasons = links.Where(l => ids.Contains(l.A)).Select(l => l.Reason)
                .Concat(manualOnly.Count > 0 ? [SameDeviceReason.Manual] : []).Distinct().Order().ToList();
            groups.Add(new DeviceGroup(ranked[0].Id, [.. ranked.Select(d => d.Id)], addresses, reasons));
        }
        return [.. groups.OrderBy(g => IpRanges.SortKey(byId[g.Primary].IpAddress))];
    }

    /// <summary>
    /// Vorschläge, welche Router und Firewalls dasselbe Gerät sind, weil ihre Weboberfläche dasselbe Zertifikat zeigt (eine Firewall
    /// mit einer Adresse je VLAN und ohne SNMP). Nur Vorschläge: ein Wildcard- oder Werkszertifikat kann auf mehreren Geräten liegen.
    /// Nur Geräte, die Netze verbinden (<see cref="IsRouterLike"/>), wie bei <see cref="SameBox"/>.
    /// </summary>
    /// <param name="groups">Die Gruppen aus <see cref="Build"/>: Was schon eins ist, wird nicht mehr vorgeschlagen.</param>
    /// <param name="rejected">
    /// Als "nicht dasselbe Gerät" abgelehnt: Ein Vorschlag mit demselben Zertifikat, dessen Adressen ganz darin liegen, kommt nicht
    /// wieder; ein anderes Zertifikat unter denselben Adressen (Gerät getauscht, Zertifikat erneuert) ist ein neuer Vorschlag.
    /// </param>
    public static List<SameDeviceSuggestion> Suggest(IReadOnlyList<NetworkDevice> devices, IReadOnlyList<DeviceGroup> groups, IReadOnlyList<NotSameDevice>? rejected = null)
    {
        var groupOf = groups.SelectMany(g => g.Members.Select(m => (Member: m, Group: g))).ToDictionary(x => x.Member, x => x.Group);
        var byId = devices.ToDictionary(d => d.Id);
        var result = new List<SameDeviceSuggestion>();
        foreach (var same in devices.Where(d => IsRouterLike(d) && !string.IsNullOrWhiteSpace(d.TlsFingerprint))
                     .GroupBy(d => d.TlsFingerprint!, StringComparer.OrdinalIgnoreCase))
        {
            // Je Gruppe ein Vertreter: Was schon zusammengeführt ist, zählt als ein Gerät.
            var units = same.Select(d => groupOf.TryGetValue(d.Id, out var g) ? g.Primary : d.Id).Distinct()
                .OrderBy(id => IpRanges.SortKey(byId[id].IpAddress)).ToList();
            if (units.Count < 2)
                continue;
            var addresses = units.SelectMany(id => groupOf.TryGetValue(id, out var g) ? g.Addresses : Addresses(byId[id]))
                .Where(IpRanges.IsUsable).Distinct().OrderBy(IpRanges.SortKey).ToList();
            if (rejected?.Any(r => string.Equals(r.Fingerprint, same.Key, StringComparison.OrdinalIgnoreCase) && addresses.All(r.Addresses.Contains)) == true)
                continue;
            result.Add(new SameDeviceSuggestion(same.Key, same.Select(d => d.TlsSubject).FirstOrDefault(t => t is not null),
                same.Any(d => IsWildcard(d.TlsSubject, d.TlsNames)), units, addresses));
        }
        return [.. result.OrderBy(s => IpRanges.SortKey(s.Addresses[0]))];
    }

    /// <summary>Ein Wildcard-Name (*.example.com) als CN des Inhabers oder unter den DNS-Namen des Zertifikats.</summary>
    public static bool IsWildcard(string? subject, string? dnsNames) =>
        subject?.Contains("CN=*.", StringComparison.OrdinalIgnoreCase) == true
        || (dnsNames ?? "").Split(',', StringSplitOptions.TrimEntries).Any(n => n.StartsWith("*.", StringComparison.Ordinal));

    /// <summary>
    /// Die Gruppe, wie ein Benutzer sie sieht: nur die Geräte, die er sehen darf (das erste steht für alle), und keine Adresse, die
    /// nur von den anderen stammt. Gebildet wird sie über alle Geräte, damit sie für jeden gleich zusammenhängt.
    /// </summary>
    /// <returns>null, wenn er keines ihrer Geräte sehen darf.</returns>
    public static DeviceGroup? Restrict(DeviceGroup group, IReadOnlyDictionary<int, NetworkDevice> devices, Func<int, bool> visible)
    {
        var members = group.Members.Where(visible).ToList();
        if (members.Count == group.Members.Count)
            return group;
        if (members.Count == 0)
            return null;
        var own = members.SelectMany(m => Addresses(devices[m])).ToHashSet();
        var hidden = group.Members.Where(m => !visible(m)).SelectMany(m => Addresses(devices[m])).ToHashSet();
        return group with { Primary = members[0], Members = members, Addresses = [.. group.Addresses.Where(a => own.Contains(a) || !hidden.Contains(a))] };
    }

    /// <summary>Die Adresse eines Geräts und die seiner Schnittstellen.</summary>
    private static IEnumerable<string> Addresses(NetworkDevice device) => Interfaces(device).Select(i => i.Ip).Prepend(device.IpAddress);
}
