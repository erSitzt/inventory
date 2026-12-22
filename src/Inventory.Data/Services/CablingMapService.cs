using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Data.Services;

/// <summary>Lädt Geräte, LLDP-Nachbarn, MAC-Tabellen, Rechner und Hosts und baut daraus die Verkabelungskarte (<see cref="CablingMapBuilder"/>).</summary>
public sealed class CablingMapService(IDbContextFactory<InventoryDbContext> dbFactory, VirtualizationService virtualization)
{
    /// <param name="allowedComputers">Rechner, die der Benutzer sehen darf; null = alle. Andere fehlen in der Karte, VMs eines Hosts nur mit Namen.</param>
    public async Task<CablingMap> BuildAsync(IReadOnlySet<int>? allowedComputers = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var portMacs = await db.DevicePortMacs.AsNoTracking().ToListAsync(ct);
        var neighbors = await db.DeviceNeighbors.AsNoTracking().ToListAsync(ct);
        // Ohne LLDP und MAC-Tabellen gibt es nur etwas zu zeigen, wenn es Switches gibt: als Befund ohne MAC-Tabelle oder mit dem Grund,
        // warum ihre Ports fehlen (kein SNMP, nicht gefunden).
        if (portMacs.Count == 0 && neighbors.Count == 0 && !await db.NetworkDevices.AnyAsync(d =>
                d.KindOverride == DeviceKind.Switch || d.KindOverride == null && d.DetectedKind == DeviceKind.Switch, ct))
            return CablingMap.Empty;
        bool Allowed(int? id) => id is not { } value || allowedComputers is null || allowedComputers.Contains(value);

        var allDevices = await db.NetworkDevices.AsNoTracking().Include(d => d.NetworkRange).ToListAsync(ct);
        var rawDevices = allDevices.Where(d => Allowed(d.ComputerId)).ToList();
        // Dasselbe Gerät unter mehreren Adressen: über alle Geräte bestimmt, damit die Gruppen für jeden Benutzer gleich zusammenhängen,
        // aber ohne die Geräte und Adressen, die der Benutzer nicht sehen darf.
        var byId = allDevices.ToDictionary(d => d.Id);
        var visible = rawDevices.Select(d => d.Id).ToHashSet();
        var groups = DeviceGroups.Build(allDevices, await NetworkMapService.GatewayGroupsAsync(db, ct))
            .Select(g => DeviceGroups.Restrict(g, byId, visible.Contains)).OfType<DeviceGroup>().ToList();
        var devices = rawDevices.Select(d => new CablingDevice(d.Id, d.DisplayName, d.Kind, d.IpAddress, WakeOnLan.NormalizeMac(d.MacAddress), d.LldpChassisId,
                !d.Missed && (d.PingReply || d.SnmpResponded), d.SnmpResponded, d.SnmpVersion, d.SnmpUser, d.ComputerId)
            {
                LastSeenUtc = d.LastSeenUtc,
                SnmpSeenUtc = d.SnmpSeenUtc,
                SnmpSilent = d.SnmpSilent,
                Missed = d.Missed,
            })
            .ToList();

        var hostViews = await virtualization.HostsAsync(ct);
        var hosts = hostViews.Select(h => new CablingHost(Key(h), h.Name, h.Cluster,
                h.Source == VirtualHostSource.HyperV && Allowed(h.ComputerId) ? $"computers/{h.ComputerId}" : "virtualization",
                [.. h.VirtualMachines.Select(v => new CablingVm(v.Name, Allowed(v.GuestComputerId) ? v.GuestComputerId : null, v.Running))],
                h.Source == VirtualHostSource.HyperV ? h.ComputerId : null))
            .ToList();
        // Der Host einer VM: was der Rechner selbst führt, sonst was ein Hypervisor über seine VMs meldet.
        var hostOfGuest = new Dictionary<int, string>();
        foreach (var host in hostViews)
            foreach (var vm in host.VirtualMachines.Where(v => v.GuestComputerId is not null))
                hostOfGuest.TryAdd(vm.GuestComputerId!.Value, Key(host));

        var rows = await db.Computers.AsNoTracking()
            .Select(c => new { c.Id, c.Name, c.IsOnline, c.ChassisType, c.Model, c.OsName, c.IpAddress, c.HyperVGuest, c.HostComputerId, c.HypervisorHostId,
                Macs = c.NetworkAdapters.Select(a => a.MacAddress).ToList() })
            .ToListAsync(ct);
        // Dazu die Karten früherer Scans, die keiner jetzt hat (das Dock eines Notebooks, das zuletzt zu Hause gescannt wurde).
        var earlier = await ComputerMacs.EarlierAsync(db, DateTime.UtcNow, ct);
        IEnumerable<string> MacsOf(int id, IEnumerable<string?> current) =>
            current.Select(WakeOnLan.NormalizeMac).OfType<string>().Concat(earlier.GetValueOrDefault(id)?.Select(e => e.MacAddress) ?? []).Distinct();
        var computers = rows.Where(c => Allowed(c.Id)).Select(c => new CablingComputer(c.Id, c.Name, c.IsOnline, Chassis.Role(c.ChassisType, c.Model, c.OsName),
                [.. MacsOf(c.Id, c.Macs)],
                c.HyperVGuest == true || Chassis.Kind(c.ChassisType, c.Model) == ChassisKind.VirtualMachine,
                c.HostComputerId is { } hyperV ? "c" + hyperV : c.HypervisorHostId is { } hypervisor ? "v" + hypervisor : hostOfGuest.GetValueOrDefault(c.Id),
                c.IpAddress))
            .ToList();
        // Rechner, die der Benutzer nicht sehen darf: ihre Adressen stehen an den Ports ohne Namen.
        var hidden = rows.Where(c => !Allowed(c.Id)).SelectMany(c => MacsOf(c.Id, c.Macs)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var switchPorts = await db.DevicePorts.AsNoTracking().ToListAsync(ct);
        var v3 = await db.Settings.AsNoTracking().AnyAsync(s => s.Key == SettingKeys.DeviceSnmpV3Users && s.Value != null && s.Value != "", ct);
        var map = CablingMapBuilder.Build(devices, neighbors, portMacs, computers, hosts, v3, switchPorts, hidden, groups);
        // Für die Port-Layouts: Modell, Stack-Mitglieder und Teile der Geräte, die Ports zeigen.
        var withPorts = map.Ports.Select(p => p.Switch).ToHashSet();
        var members = (await db.StackMembers.AsNoTracking().Where(m => withPorts.Contains(m.NetworkDeviceId)).ToListAsync(ct)).ToLookup(m => m.NetworkDeviceId);
        var parts = (await db.DeviceParts.AsNoTracking().Where(p => withPorts.Contains(p.NetworkDeviceId)).ToListAsync(ct)).ToLookup(p => p.NetworkDeviceId);
        var stacked = rawDevices.Where(d => withPorts.Contains(d.Id) && d.StackKind != StackKind.None && members[d.Id].Any()).Select(d => d.Id).ToHashSet();
        var stackPorts = (await db.StackPorts.AsNoTracking().Where(p => stacked.Contains(p.NetworkDeviceId)).ToListAsync(ct)).ToLookup(p => p.NetworkDeviceId);
        var places = (await db.StackMemberLocations.AsNoTracking().Where(l => stacked.Contains(l.NetworkDeviceId)).ToListAsync(ct))
            .ToLookup(l => l.NetworkDeviceId);
        var stacks = rawDevices.Where(d => stacked.Contains(d.Id))
            .ToDictionary(d => d.Id, d => SwitchStacks.Build(d.StackKind, [.. members[d.Id]], [.. stackPorts[d.Id]]));
        // Offene oder geteilte Stacks sind Befunde der Verkabelung, am Switch und in der Liste.
        foreach (var device in rawDevices.Where(d => stacks.ContainsKey(d.Id)))
            if (CablingMap.StackFinding(device.Id, device.DisplayName, stacks[device.Id]) is { } finding)
                map.Findings.Add(finding);
        await SelfLoopsAsync(db, map, rawDevices, neighbors, ct);
        return map with
        {
            Hardware = rawDevices.Where(d => withPorts.Contains(d.Id)).ToDictionary(d => d.Id, d => new CablingHardware(d.ModelText,
                [.. members[d.Id].OrderBy(m => m.Number).Select(m => (m.Number, m.Model))],
                [.. parts[d.Id].Select(p => new SwitchPartInfo(p.Member, p.Kind, p.Name, p.Model, p.State))], stacks.GetValueOrDefault(d.Id),
                places[d.Id].ToDictionary(l => l.Member, l => (l.Location, l.RackUnit)), d.SysLocation, Locations.PlatformOf(d.SysObjectId, d.SysDescr))),
            Layouts = await SwitchLayoutService.CombinedAsync(db, ct),
        };
    }

    /// <summary>
    /// Ein Switch, der sich selbst per LLDP hört, an Ports, die keine IRF-Ports sind: ein Kabel zwischen zwei eigenen Ports, ohne
    /// Spanning Tree eine Schleife. An IRF-Ports ist das gewollt, am eigenen Verwaltungsport harmlos. Bei einem Stack, dessen Stack-Ports der Switch nicht nennt, bleibt
    /// es offen.
    /// </summary>
    private static async Task SelfLoopsAsync(InventoryDbContext db, CablingMap map, List<NetworkDevice> devices, List<DeviceNeighbor> neighbors, CancellationToken ct)
    {
        // Je Gerät, wie es in der Karte steht: Meldet ein weiteres Mitglied seiner Gruppe (dasselbe Gerät unter anderer Adresse) sich
        // selbst oder das Hauptgerät, hört das Gerät sich selbst.
        var self = neighbors.Where(n => n.NeighborDeviceId is { } other && map.Shown(other) == map.Shown(n.NetworkDeviceId))
            .GroupBy(n => map.Shown(n.NetworkDeviceId)).ToList();
        if (self.Count == 0)
            return;
        var ids = self.SelectMany(g => g.Select(n => n.NetworkDeviceId).Append(g.Key)).Distinct().ToList();
        var stackPorts = (await db.StackPorts.AsNoTracking().Where(p => ids.Contains(p.NetworkDeviceId) && p.Interfaces != null)
                .Select(p => new { p.NetworkDeviceId, p.Interfaces }).ToListAsync(ct))
            .SelectMany(p => p.Interfaces!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(i => (Device: map.Shown(p.NetworkDeviceId), Port: i.ToLowerInvariant())))
            .ToHashSet();
        var byId = devices.ToDictionary(d => d.Id);
        foreach (var group in self)
        {
            if (!byId.TryGetValue(group.Key, out var device) || device.StackKind != StackKind.None && !stackPorts.Any(p => p.Device == device.Id))
                continue;
            // Der eigene Verwaltungsport an einem Port des Switches ist keine Schleife: Er gehört nicht zur Bridge.
            static bool Management(string? port) => port is not null
                && CablingFront.IsManagement(port.Replace(" Interface", "", StringComparison.OrdinalIgnoreCase).Trim());
            var ports = group.Where(n => !Management(n.LocalPort) && !Management(n.PortId) && !Management(n.PortDescription))
                .Select(n => n.LocalPort).Where(p => !stackPorts.Contains((device.Id, p.ToLowerInvariant())))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, PortNameComparer.Instance).ToList();
            if (ports.Count > 0)
                map.Findings.Add(new CablingFinding(CablingFindingCode.SelfLoop, CablingSeverity.Hint, [CablingMapBuilder.DeviceNode(device.Id)],
                    [device.DisplayName, string.Join(", ", ports)]));
        }
    }

    private static string Key(VirtualHostView host) => (host.Source == VirtualHostSource.HyperV ? "c" : "v") + host.Id;
}
