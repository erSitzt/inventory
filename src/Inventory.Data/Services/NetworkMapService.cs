using System.Text.Json;
using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Data.Services;

/// <summary>Lädt Rechner, Netzwerkgeräte und Bereiche und baut daraus die Netzwerkkarte (<see cref="NetworkMapBuilder"/>).</summary>
public sealed class NetworkMapService(IDbContextFactory<InventoryDbContext> dbFactory)
{
    /// <summary>
    /// Namen und Gruppen der Gateways stehen je in einer Einstellung, die gelesen, geändert und ganz zurückgeschrieben wird:
    /// ohne Sperre überschreibt die zweite von zwei gleichzeitigen Änderungen die erste.
    /// </summary>
    private static readonly SemaphoreSlim GatewayLock = new(1, 1);

    /// <param name="allowedComputers">Rechner, die der Benutzer sehen darf; null = alle.</param>
    public async Task<NetworkMap> BuildAsync(IReadOnlySet<int>? allowedComputers = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computers = await db.Computers.AsNoTracking()
            .Select(c => new { c.Id, c.Name, c.IsOnline, c.ChassisType, c.Model, c.OsName, c.IpAddress, User = c.LoggedOnUser ?? c.PrimaryUser, Adapters = c.NetworkAdapters.Select(a => new { a.IpAddresses, a.SubnetMasks, a.Gateways }).ToList() })
            .ToListAsync(ct);
        var devices = await db.NetworkDevices.AsNoTracking().ToListAsync(ct);
        var ranges = await db.NetworkRanges.AsNoTracking().Select(r => new { r.Name, r.Addresses }).ToListAsync(ct);
        var traces = await db.NetworkTraces.AsNoTracking().ToListAsync(ct);
        var links = await db.DeviceNeighbors.AsNoTracking().Where(n => n.NeighborDeviceId != null).ToListAsync(ct);
        var networks = await NetworksAsync(db, ct);
        var names = await GatewayNamesAsync(db, ct);
        var groups = await GatewayGroupsAsync(db, ct);
        var own = (await db.Settings.Where(s => s.Key == SettingKeys.NetworkMapServerAddresses).Select(s => s.Value).FirstOrDefaultAsync(ct) ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(a => a.Split('/'))
            .Where(p => p.Length == 2 && IpRanges.IsUsable(p[0]) && int.TryParse(p[1], out _)).Select(p => (p[0], int.Parse(p[1]))).ToList();

        var mapComputers = computers.Where(c => allowedComputers is null || allowedComputers.Contains(c.Id)).Select(c =>
        {
            var addresses = new List<(string, int?)>();
            foreach (var adapter in c.Adapters)
            {
                var ips = Split(adapter.IpAddresses);
                var masks = Split(adapter.SubnetMasks);
                for (var i = 0; i < ips.Length; i++)
                    addresses.Add((ips[i], i < masks.Length ? IpRanges.PrefixLength(masks[i]) : null));
            }
            return new MapComputer(c.Id, c.Name, c.IsOnline, Chassis.Role(c.ChassisType, c.Model, c.OsName), addresses,
                [.. c.Adapters.SelectMany(a => Split(a.Gateways)).Distinct()], c.IpAddress, c.User);
        }).ToList();
        // Geräte, die zu einem nicht sichtbaren Rechner gehören, bleiben ebenfalls weg.
        var visibleDevices = devices.Where(d => d.ComputerId is not { } id || allowedComputers is null || allowedComputers.Contains(id)).ToList();
        return NetworkMapBuilder.Build(mapComputers, visibleDevices, [.. ranges.Select(r => (r.Name, r.Addresses))], traces, networks, names, own, links, groups);
    }

    /// <summary>Benennt ein Gateway ohne gescanntes Gerät; leer = wieder die Adresse.</summary>
    /// <param name="address">Die Adresse, unter der der Name gespeichert wird (eine Adresse des Gateways).</param>
    public async Task SetGatewayNameAsync(string address, string? name, CancellationToken ct = default)
    {
        if (!IpRanges.IsUsable(address))
            throw new ArgumentException("Not an IPv4 address.", nameof(address));
        await GatewayLock.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var names = await GatewayNamesAsync(db, ct);
            if (string.IsNullOrWhiteSpace(name))
                names.Remove(address);
            else
                names[address] = name.Trim();
            var setting = await db.Settings.FindAsync([SettingKeys.NetworkMapGatewayNames], ct);
            var value = names.Count > 0 ? JsonSerializer.Serialize(names) : null;
            if (setting is null)
                db.Settings.Add(new Setting { Key = SettingKeys.NetworkMapGatewayNames, Value = value });
            else
                setting.Value = value;
            await db.SaveChangesAsync(ct);
        }
        finally
        {
            GatewayLock.Release();
        }
    }

    /// <summary>Die von Hand zusammengeführten Gateways, je Gerät seine Adressen.</summary>
    public async Task<List<List<string>>> ListGatewayGroupsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await GatewayGroupsAsync(db, ct);
    }

    /// <summary>
    /// Führt Gateways und Router zu einem Gerät zusammen. Gehört eine der Adressen schon zu einer Gruppe, wächst diese
    /// (Gruppen, die sich überschneiden, werden eins).
    /// </summary>
    /// <returns>Die Adressen der Gruppe nach dem Zusammenführen.</returns>
    public async Task<List<string>> MergeGatewaysAsync(IEnumerable<string> addresses, CancellationToken ct = default)
    {
        var wanted = addresses.Select(a => a.Trim()).Distinct().ToList();
        if (wanted.Any(a => !IpRanges.IsUsable(a)))
            throw new ArgumentException("Not an IPv4 address.", nameof(addresses));
        if (wanted.Count < 2)
            throw new ArgumentException("At least two addresses are needed.", nameof(addresses));
        await GatewayLock.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var groups = await GatewayGroupsAsync(db, ct);
            var touched = groups.Where(g => g.Any(wanted.Contains)).ToList();
            var merged = touched.SelectMany(g => g).Concat(wanted).Distinct().OrderBy(IpRanges.SortKey).ToList();
            groups.RemoveAll(touched.Contains);
            groups.Add(merged);
            await SaveGatewayGroupsAsync(db, groups, ct);
            return merged;
        }
        finally
        {
            GatewayLock.Release();
        }
    }

    /// <summary>Löst die Gruppe auf, zu der die Adresse gehört; die Karte verbindet ihre Adressen danach wieder nur aus eigenen Belegen.</summary>
    /// <returns>Die Adressen der aufgelösten Gruppe; leer, wenn die Adresse zu keiner gehörte.</returns>
    public async Task<List<string>> SeparateGatewaysAsync(string address, CancellationToken ct = default)
    {
        await GatewayLock.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var groups = await GatewayGroupsAsync(db, ct);
            var group = groups.FirstOrDefault(g => g.Contains(address.Trim()));
            if (group is null)
                return [];
            groups.Remove(group);
            await SaveGatewayGroupsAsync(db, groups, ct);
            return group;
        }
        finally
        {
            GatewayLock.Release();
        }
    }

    /// <summary>
    /// Router und Firewalls, die vermutlich ein Gerät sind (gleiches Zertifikat, <see cref="DeviceGroups.Suggest"/>), ohne die
    /// abgelehnten. Gebildet über alle Geräte, damit die Gruppen für jeden gleich zusammenhängen; ein Vorschlag, an dem ein Gerät
    /// hängt, das der Benutzer nicht sehen darf (auch als Mitglied einer Gruppe), bleibt ihm verborgen, samt dessen Adressen.
    /// </summary>
    /// <param name="allowedComputers">Rechner, die der Benutzer sehen darf; null = alle.</param>
    public async Task<List<GatewaySuggestion>> SuggestionsAsync(IReadOnlySet<int>? allowedComputers = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var devices = await db.NetworkDevices.AsNoTracking().ToListAsync(ct);
        var groups = DeviceGroups.Build(devices, await GatewayGroupsAsync(db, ct));
        var members = groups.ToDictionary(g => g.Primary, g => g.Members);
        var byId = devices.ToDictionary(d => d.Id);
        bool Visible(int id) => byId[id].ComputerId is not { } computer || allowedComputers is null || allowedComputers.Contains(computer);
        return [.. DeviceGroups.Suggest(devices, groups, await RejectedAsync(db, ct))
            .Where(s => s.Devices.SelectMany(id => members.GetValueOrDefault(id) ?? [id]).All(Visible))
            .Select(s => new GatewaySuggestion(s, [.. s.Devices.Select(id => byId[id].Name ?? byId[id].DiscoveredName ?? byId[id].IpAddress)]))];
    }

    /// <summary>
    /// Merkt sich einen Vorschlag als "nicht dasselbe Gerät": Er kommt nicht wieder, solange kein weiteres Gerät mit diesem
    /// Zertifikat hinzukommt.
    /// </summary>
    public async Task RejectSuggestionAsync(string fingerprint, IEnumerable<string> addresses, CancellationToken ct = default)
    {
        var list = addresses.Select(a => a.Trim()).Where(IpRanges.IsUsable).Distinct().OrderBy(IpRanges.SortKey).ToList();
        if (list.Count < 2)
            throw new ArgumentException("At least two addresses are needed.", nameof(addresses));
        if (string.IsNullOrWhiteSpace(fingerprint))
            throw new ArgumentException("The certificate fingerprint is missing.", nameof(fingerprint));
        await GatewayLock.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var rejected = await RejectedAsync(db, ct);
            // Ein früher abgelehnter Teil mit demselben Zertifikat steckt im neuen Vorschlag: der neue genügt.
            rejected.RemoveAll(r => string.Equals(r.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase) && r.Addresses.All(list.Contains));
            rejected.Add(new NotSameDevice(fingerprint.Trim(), list));
            var setting = await db.Settings.FindAsync([SettingKeys.NetworkMapNotSameDevice], ct);
            var value = JsonSerializer.Serialize(rejected);
            if (setting is null)
                db.Settings.Add(new Setting { Key = SettingKeys.NetworkMapNotSameDevice, Value = value });
            else
                setting.Value = value;
            await db.SaveChangesAsync(ct);
        }
        finally
        {
            GatewayLock.Release();
        }
    }

    private static async Task<List<NotSameDevice>> RejectedAsync(InventoryDbContext db, CancellationToken ct)
    {
        var stored = await db.Settings.Where(s => s.Key == SettingKeys.NetworkMapNotSameDevice).Select(s => s.Value).FirstOrDefaultAsync(ct);
        try
        {
            return stored is null ? [] : [.. (JsonSerializer.Deserialize<List<NotSameDevice>>(stored) ?? []).Where(r => r is { Fingerprint: not null, Addresses: not null })];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static async Task SaveGatewayGroupsAsync(InventoryDbContext db, List<List<string>> groups, CancellationToken ct)
    {
        var setting = await db.Settings.FindAsync([SettingKeys.NetworkMapGatewayGroups], ct);
        var value = groups.Count > 0 ? JsonSerializer.Serialize(groups) : null;
        if (setting is null)
            db.Settings.Add(new Setting { Key = SettingKeys.NetworkMapGatewayGroups, Value = value });
        else
            setting.Value = value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Die von Hand zusammengeführten Adressen; auch für Verkabelung und Geräteseite (<see cref="DeviceGroups"/>).</summary>
    internal static async Task<List<List<string>>> GatewayGroupsAsync(InventoryDbContext db, CancellationToken ct)
    {
        var stored = await db.Settings.Where(s => s.Key == SettingKeys.NetworkMapGatewayGroups).Select(s => s.Value).FirstOrDefaultAsync(ct);
        try
        {
            return stored is null ? [] : JsonSerializer.Deserialize<List<List<string>>>(stored) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static async Task<Dictionary<string, string>> GatewayNamesAsync(InventoryDbContext db, CancellationToken ct)
    {
        var stored = await db.Settings.Where(s => s.Key == SettingKeys.NetworkMapGatewayNames).Select(s => s.Value).FirstOrDefaultAsync(ct);
        try
        {
            return stored is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stored) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Die relevanten Netze; leer = alle.</summary>
    public async Task<List<string>> GetNetworksAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await NetworksAsync(db, ct);
    }

    /// <summary>Speichert die relevanten Netze; leer = alle.</summary>
    /// <exception cref="FormatException">Eine Angabe ist kein IPv4-Netz.</exception>
    public async Task SetNetworksAsync(string? text, CancellationToken ct = default)
    {
        var networks = IpRanges.ParseNetworks(text);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.Settings.FindAsync([SettingKeys.NetworkMapNetworks], ct);
        var value = networks.Count > 0 ? string.Join(",", networks) : null;
        if (setting is null)
            db.Settings.Add(new Setting { Key = SettingKeys.NetworkMapNetworks, Value = value });
        else
            setting.Value = value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Für Dienste, die bereits einen Kontext offen haben (Gerätescan).</summary>
    internal static async Task<List<string>> NetworksAsync(InventoryDbContext db, CancellationToken ct)
    {
        var stored = await db.Settings.Where(s => s.Key == SettingKeys.NetworkMapNetworks).Select(s => s.Value).FirstOrDefaultAsync(ct);
        try
        {
            return IpRanges.ParseNetworks(stored);
        }
        catch (FormatException)
        {
            // Nur über SetNetworksAsync gespeichert; ein beschädigter Wert soll die Karte nicht leeren.
            return [];
        }
    }

    private static string[] Split(string? text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>Ein Vorschlag, Gateways zusammenzuführen, mit den Namen der Geräte (vergeben, gemeldet oder die Adresse).</summary>
public sealed record GatewaySuggestion(SameDeviceSuggestion Suggestion, IReadOnlyList<string> Names);
