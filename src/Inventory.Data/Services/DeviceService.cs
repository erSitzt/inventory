using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

public sealed record DeviceScanProgress(string Range, int Done, int Total, int Found);

/// <summary>Ein Gerät einer <see cref="DeviceGroup"/>, wie die Geräteseite es nennt.</summary>
public sealed record SameDeviceMember(int Id, string Name, string IpAddress);

/// <summary>Dasselbe Gerät unter weiteren Adressen: die Gruppe und ihre gescannten Geräte, das Hauptgerät zuerst.</summary>
public sealed record SameDeviceInfo(DeviceGroup Group, IReadOnlyList<SameDeviceMember> Members);

/// <summary>Verwaltet die IP-Bereiche des Gerätescans, sucht sie nach Geräten ab und hält die gefundenen Geräte.</summary>
public sealed class DeviceService(IDbContextFactory<InventoryDbContext> dbFactory, IDeviceProbe probe, ISecretProtector protector,
    TimeProvider? clock = null, IStringLocalizer<SharedResource>? localizer = null)
{
    /// <summary>So viele Adressen werden gleichzeitig geprüft; jede öffnet dabei bis zu 30 kurze Verbindungen.</summary>
    private const int MaxParallelAddresses = 32;
    private static readonly string[] DefaultCommunities = ["public"];
    private static readonly JsonSerializerOptions UserJson = new() { Converters = { new JsonStringEnumConverter() } };
    /// <summary>Längen der Textspalten von Nachbarn und Ports; Geräte melden mitunter sehr lange Beschreibungen.</summary>
    private const int MaxText = 512;
    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _scanning = new(1, 1);

    /// <summary>Bereich, der gerade gescannt wird; null = keiner.</summary>
    public DeviceScanProgress? Current { get; private set; }
    public event Action? ProgressChanged;

    public async Task<List<NetworkDevice>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var devices = await db.NetworkDevices.AsNoTracking().Include(d => d.Computer).Include(d => d.NetworkRange).Include(d => d.Supplies).ToListAsync(ct);
        return [.. devices.OrderBy(d => IpRanges.SortKey(d.IpAddress))];
    }

    public async Task<NetworkDevice?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.NetworkDevices.AsNoTracking().Include(d => d.Computer).Include(d => d.NetworkRange).Include(d => d.Supplies)
            .FirstOrDefaultAsync(d => d.Id == id, ct);
    }

    /// <summary>Name, Art und Notizen, die der Benutzer festlegt; leere Werte heben die Festlegung auf.</summary>
    public async Task UpdateAsync(int id, string? name, DeviceKind? kind, string? notes, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var device = await db.NetworkDevices.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Device {0} not found", id]);
        device.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        device.KindOverride = kind;
        device.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Setzt die eigene Inventarnummer; leer = keine.</summary>
    public async Task SetInventoryNumberAsync(int id, string? number, CancellationToken ct = default)
    {
        var value = string.IsNullOrWhiteSpace(number) ? null : number.Trim();
        if (value?.Length > MaxFact)
            throw new ArgumentException(L["The inventory number may have at most {0} characters.", MaxFact]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var device = await db.NetworkDevices.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Device {0} not found", id]);
        device.InventoryNumber = value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Setzt Modell, Artikelnummer, Seriennummer oder Firmware von Hand; ein leerer Wert gibt das Feld dem Scan zurück.
    /// Felder, die nicht genannt sind, bleiben, wie sie sind.
    /// </summary>
    public async Task SetFactsAsync(int id, IReadOnlyDictionary<DeviceFactField, string?> values, CancellationToken ct = default)
    {
        if (values.Values.Any(v => v?.Trim().Length > MaxFact))
            throw new ArgumentException(L["Model, product number, serial number and firmware may have at most {0} characters.", MaxFact]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var device = await db.NetworkDevices.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["Device {0} not found", id]);
        foreach (var (field, value) in values)
            device.SetFact(field, value);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Höchstlänge eines Werts von Hand.</summary>
    public const int MaxFact = 200;

    /// <summary>Die eigenen Einträge der sysObjectID-Tabelle; sie gelten vor den mitgelieferten.</summary>
    public async Task<IReadOnlyList<DeviceModelEntry>> GetOwnModelsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await OwnModelsAsync(db, ct);
    }

    private static async Task<IReadOnlyList<DeviceModelEntry>> OwnModelsAsync(InventoryDbContext db, CancellationToken ct)
    {
        var json = await db.Settings.AsNoTracking().Where(s => s.Key == SettingKeys.DeviceModels).Select(s => s.Value).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            return DeviceModels.Parse(json, SettingKeys.DeviceModels);
        }
        catch (InvalidDataException)
        {
            // Eine kaputte Einstellung darf den Scan nicht aufhalten: dann gelten nur die mitgelieferten Einträge.
            return [];
        }
    }

    public async Task SetOwnModelsAsync(IReadOnlyList<DeviceModelEntry> entries, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.Settings.FindAsync([SettingKeys.DeviceModels], ct);
        var value = DeviceModels.ToJson(entries);
        if (setting is null)
            db.Settings.Add(new Setting { Key = SettingKeys.DeviceModels, Value = value });
        else
            setting.Value = value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Nimmt Modellname und Artikelnummer eines Geräts als eigenen Eintrag für seine sysObjectID in die Tabelle; ein vorhandener weicht.</summary>
    public async Task<DeviceModelEntry> AdoptModelAsync(int id, CancellationToken ct = default)
    {
        var device = await GetAsync(id, ct) ?? throw new KeyNotFoundException(L["Device {0} not found", id]);
        if (string.IsNullOrWhiteSpace(device.SysObjectId) || (device.Model is null && device.PartNumber is null))
            throw new InvalidOperationException(L["The device reports no sysObjectID, or it has neither a model nor a product number."]);
        var oid = device.SysObjectId.Trim().TrimStart('.');
        var entry = new DeviceModelEntry { Oid = oid, Name = device.Model, PartNumber = device.PartNumber };
        var own = (await GetOwnModelsAsync(ct)).Where(e => e.Oid != oid).Append(entry).OrderBy(e => e.Oid, StringComparer.Ordinal).ToList();
        await SetOwnModelsAsync(own, ct);
        return entry;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.NetworkDevices.Where(d => d.Id == id).ExecuteDeleteAsync(ct);
    }

    public async Task<List<NetworkRange>> ListRangesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.NetworkRanges.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
    }

    /// <param name="communities">null = unverändert lassen; leer = die allgemeine Einstellung verwenden; sonst eine je Zeile.</param>
    /// <param name="snmpTimeout">null = unverändert lassen; <see cref="TimeSpan.Zero"/> = die allgemeine Einstellung; sonst das Zeitlimit je SNMP-Anfrage.</param>
    public async Task<NetworkRange> SaveRangeAsync(int? id, string name, string addresses, bool enabled, string? communities, string? notes,
        TimeSpan? snmpTimeout = null, CancellationToken ct = default)
    {
        if (snmpTimeout is { } limit && limit != TimeSpan.Zero)
            CheckSnmpTimeout(limit);
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException(L["A name is required."], nameof(name));
        if (IpRanges.Validate(addresses) is { } error)
            throw new ArgumentException(L["Invalid addresses: {0}", error], nameof(addresses));
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        NetworkRange range;
        if (id is null)
        {
            range = new NetworkRange { Name = name.Trim(), Addresses = addresses.Trim() };
            db.NetworkRanges.Add(range);
        }
        else
        {
            range = await db.NetworkRanges.FindAsync([id.Value], ct) ?? throw new KeyNotFoundException(L["Range {0} not found", id]);
            range.Name = name.Trim();
            range.Addresses = addresses.Trim();
        }
        if (await db.NetworkRanges.AnyAsync(r => r.Name == range.Name && r.Id != range.Id, ct))
            throw new InvalidOperationException(L["A range named \"{0}\" already exists.", range.Name]);
        range.Enabled = enabled;
        range.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (communities is not null)
            range.ProtectedCommunities = Lines(communities) is { Count: > 0 } list ? protector.Protect(string.Join("\n", list)) : null;
        if (snmpTimeout is { } timeout)
            range.SnmpTimeoutMs = timeout == TimeSpan.Zero ? null : (int)timeout.TotalMilliseconds;
        await db.SaveChangesAsync(ct);
        return range;
    }

    /// <summary>Das allgemeine Zeitlimit je SNMP-Anfrage.</summary>
    public async Task<TimeSpan> GetSnmpTimeoutAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await SnmpTimeoutAsync(db, ct);
    }

    /// <summary>Speichert das allgemeine Zeitlimit je SNMP-Anfrage; null = wieder der Standard.</summary>
    public async Task SetSnmpTimeoutAsync(TimeSpan? timeout, CancellationToken ct = default)
    {
        if (timeout is { } limit)
            CheckSnmpTimeout(limit);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.Settings.FindAsync([SettingKeys.DeviceSnmpTimeout], ct);
        var value = timeout is { } t ? ((int)t.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        if (setting is null)
            db.Settings.Add(new Setting { Key = SettingKeys.DeviceSnmpTimeout, Value = value });
        else
            setting.Value = value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Kürzel für Gebäude oder Standorte (AB = Altbau), mit denen Standortangaben ausgeschrieben werden.</summary>
    public async Task<Dictionary<string, string>> GetLocationAbbreviationsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var value = await db.Settings.AsNoTracking().Where(s => s.Key == SettingKeys.LocationAbbreviations).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return Locations.ParseAbbreviations(value);
    }

    public async Task SetLocationAbbreviationsAsync(IReadOnlyDictionary<string, string> abbreviations, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.Settings.FindAsync([SettingKeys.LocationAbbreviations], ct);
        var value = abbreviations.Count == 0 ? null : Locations.FormatAbbreviations(abbreviations);
        if (setting is null)
            db.Settings.Add(new Setting { Key = SettingKeys.LocationAbbreviations, Value = value });
        else
            setting.Value = value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Die in Inventory gepflegten Standorte der Mitglieder eines Stacks, je Mitgliedsnummer.</summary>
    public async Task<Dictionary<int, StackMemberLocation>> MemberLocationsAsync(int deviceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.StackMemberLocations.AsNoTracking().Where(l => l.NetworkDeviceId == deviceId).ToDictionaryAsync(l => l.Member, ct);
    }

    /// <summary>Setzt den Standort eines Stack-Mitglieds; ohne Angabe wird er gelöscht. Höheneinheit 1 bis 99, optional.</summary>
    public async Task SetMemberLocationAsync(int deviceId, int member, string? location, int? rackUnit, CancellationToken ct = default)
    {
        if (rackUnit is < 1 or > 99)
            throw new ArgumentOutOfRangeException(nameof(rackUnit), rackUnit, L["The rack unit must be between 1 and 99."]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var stored = await db.StackMemberLocations.FirstOrDefaultAsync(l => l.NetworkDeviceId == deviceId && l.Member == member, ct);
        var text = Locations.Clean(location);
        if (text.Length == 0)
        {
            if (stored is not null)
                db.StackMemberLocations.Remove(stored);
        }
        else if (stored is null)
            db.StackMemberLocations.Add(new StackMemberLocation { NetworkDeviceId = deviceId, Member = member, Location = text, RackUnit = rackUnit });
        else
        {
            stored.Location = text;
            stored.RackUnit = rackUnit;
            stored.ChangedUtc = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Alle Standortangaben, die es schon gibt: die sysLocation der Geräte und die gepflegten der Stack-Mitglieder; für Vorschläge.</summary>
    /// <summary>
    /// Die Standorte, die es schon gibt: gemeldete sysLocations und gepflegte Standorte der Stack-Mitglieder. Mit
    /// <paramref name="allowedComputers"/> nur die der Geräte, die die Karte auch zeigt (Geräte eines Rechners außerhalb des Bereichs fallen weg).
    /// </summary>
    public async Task<List<string>> KnownLocationsAsync(IReadOnlySet<int>? allowedComputers = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var devices = db.NetworkDevices.AsNoTracking();
        if (allowedComputers is not null)
        {
            var allowed = allowedComputers.ToList();
            devices = devices.Where(d => d.ComputerId == null || allowed.Contains(d.ComputerId.Value));
        }
        var reported = await devices.Where(d => d.SysLocation != null && d.SysLocation != "").Select(d => d.SysLocation!).ToListAsync(ct);
        var kept = await db.StackMemberLocations.AsNoTracking().Where(l => devices.Any(d => d.Id == l.NetworkDeviceId)).Select(l => l.Location).ToListAsync(ct);
        return [.. reported.Concat(kept).Select(l => l.Trim()).Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase)];
    }

    private static async Task<TimeSpan> SnmpTimeoutAsync(InventoryDbContext db, CancellationToken ct)
    {
        var stored = await db.Settings.Where(s => s.Key == SettingKeys.DeviceSnmpTimeout).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return int.TryParse(stored, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var ms)
            ? Clamp(TimeSpan.FromMilliseconds(ms)) : SnmpCredentials.DefaultTimeout;
    }

    private static TimeSpan Clamp(TimeSpan timeout) =>
        timeout < SnmpCredentials.MinTimeout ? SnmpCredentials.MinTimeout : timeout > SnmpCredentials.MaxTimeout ? SnmpCredentials.MaxTimeout : timeout;

    private void CheckSnmpTimeout(TimeSpan timeout)
    {
        if (timeout < SnmpCredentials.MinTimeout || timeout > SnmpCredentials.MaxTimeout)
            throw new ArgumentException(L["The SNMP timeout must be between {0} and {1} seconds.",
                SnmpCredentials.MinTimeout.TotalSeconds, SnmpCredentials.MaxTimeout.TotalSeconds], nameof(timeout));
    }

    public async Task DeleteRangeAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Die Geräte bleiben; ihr Bereich wird leer (SetNull).
        var range = await db.NetworkRanges.FindAsync([id], ct);
        if (range is null)
            return;
        db.NetworkRanges.Remove(range);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>True, wenn eigene Communities gespeichert sind (sonst gilt "public").</summary>
    public async Task<bool> HasDefaultCommunitiesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Settings.AnyAsync(s => s.Key == SettingKeys.DeviceSnmpCommunities && s.Value != null, ct);
    }

    /// <summary>Speichert die allgemeinen Communities; leer = wieder "public".</summary>
    public async Task SetDefaultCommunitiesAsync(string? communities, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.Settings.FindAsync([SettingKeys.DeviceSnmpCommunities], ct);
        var list = Lines(communities ?? "");
        var value = list.Count > 0 ? protector.Protect(string.Join("\n", list)) : null;
        if (setting is null)
            db.Settings.Add(new Setting { Key = SettingKeys.DeviceSnmpCommunities, Value = value });
        else
            setting.Value = value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Die gespeicherten SNMPv3-Benutzer ohne ihre Passwörter, für die Anzeige.</summary>
    public async Task<List<SnmpV3User>> ListSnmpUsersAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return [.. (await LoadSnmpUsersAsync(db, ct)).Select(u => u with { AuthPassword = null, PrivacyPassword = null })];
    }

    /// <summary>
    /// Speichert die SNMPv3-Benutzer (die Liste ersetzt die gespeicherte). Ein Benutzer ohne Passwort behält das gespeicherte
    /// desselben Namens; so lassen sich Benutzer entfernen oder ergänzen, ohne die anderen neu einzugeben.
    /// </summary>
    public async Task SetSnmpUsersAsync(IReadOnlyList<SnmpV3User> users, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var stored = (await LoadSnmpUsersAsync(db, ct)).ToDictionary(u => u.Name, StringComparer.Ordinal);
        var result = new List<SnmpV3User>();
        foreach (var user in users)
        {
            var name = user.Name.Trim();
            if (name.Length == 0)
                throw new ArgumentException(L["A name is required."], nameof(users));
            if (result.Any(u => u.Name == name))
                throw new ArgumentException(L["The SNMPv3 user \"{0}\" is listed twice.", name], nameof(users));
            var old = stored.GetValueOrDefault(name);
            var merged = user with
            {
                Name = name,
                AuthPassword = user.Auth == SnmpAuthProtocol.None ? null : string.IsNullOrEmpty(user.AuthPassword) ? old?.AuthPassword : user.AuthPassword,
                Privacy = user.Auth == SnmpAuthProtocol.None ? SnmpPrivProtocol.None : user.Privacy,
                PrivacyPassword = user.Auth == SnmpAuthProtocol.None || user.Privacy == SnmpPrivProtocol.None ? null
                    : string.IsNullOrEmpty(user.PrivacyPassword) ? old?.PrivacyPassword : user.PrivacyPassword,
                Context = string.IsNullOrWhiteSpace(user.Context) ? null : user.Context.Trim(),
            };
            if (merged.Auth != SnmpAuthProtocol.None && merged.AuthPassword is not { Length: >= 8 })
                throw new ArgumentException(L["The authentication password of \"{0}\" needs at least 8 characters.", name], nameof(users));
            if (merged.Privacy != SnmpPrivProtocol.None && merged.PrivacyPassword is not { Length: >= 8 })
                throw new ArgumentException(L["The privacy password of \"{0}\" needs at least 8 characters.", name], nameof(users));
            result.Add(merged);
        }
        var value = result.Count == 0 ? null : protector.Protect(JsonSerializer.Serialize(result, UserJson));
        var setting = await db.Settings.FindAsync([SettingKeys.DeviceSnmpV3Users], ct);
        if (setting is null)
            db.Settings.Add(new Setting { Key = SettingKeys.DeviceSnmpV3Users, Value = value });
        else
            setting.Value = value;
        await db.SaveChangesAsync(ct);
    }

    private async Task<List<SnmpV3User>> LoadSnmpUsersAsync(InventoryDbContext db, CancellationToken ct)
    {
        var stored = await db.Settings.Where(s => s.Key == SettingKeys.DeviceSnmpV3Users).Select(s => s.Value).FirstOrDefaultAsync(ct);
        if (stored is null)
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<SnmpV3User>>(protector.Unprotect(stored), UserJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Sucht einen Bereich (oder alle eingeschalteten) ab und gibt eine Zusammenfassung zurück. Läuft schon ein Scan, wird nichts gestartet.</summary>
    public async Task<string> ScanAsync(int? rangeId = null, CancellationToken ct = default)
    {
        if (!await _scanning.WaitAsync(0, ct))
            return L["A device scan is already running."];
        try
        {
            List<NetworkRange> ranges;
            SnmpCredentials defaults;
            List<string> gateways;
            await using (var db = await dbFactory.CreateDbContextAsync(ct))
            {
                ranges = await db.NetworkRanges.AsNoTracking().Where(r => rangeId == null ? r.Enabled : r.Id == rangeId).OrderBy(r => r.Name).ToListAsync(ct);
                var stored = await db.Settings.Where(s => s.Key == SettingKeys.DeviceSnmpCommunities).Select(s => s.Value).FirstOrDefaultAsync(ct);
                defaults = new SnmpCredentials(stored is null ? DefaultCommunities : [.. Lines(protector.Unprotect(stored))], await LoadSnmpUsersAsync(db, ct))
                {
                    Timeout = await SnmpTimeoutAsync(db, ct),
                };
                // Beim Scan aller Bereiche kommen die Standard-Gateways der Rechner dazu: erst sie zeigen, welche Router die Netze verbinden.
                gateways = rangeId is not null ? [] : (await db.NetworkAdapters.AsNoTracking().Where(a => a.Gateways != null).Select(a => a.Gateways!).ToListAsync(ct))
                    .SelectMany(g => g.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(IpRanges.IsUsable).Distinct().ToList();
                // Heimrouter im Homeoffice gehören nicht dazu, wenn die relevanten Netze festgelegt sind.
                var networks = await NetworkMapService.NetworksAsync(db, ct);
                gateways = [.. gateways.Where(g => IpRanges.InAny(networks, g))];
            }
            if (ranges.Count == 0 && gateways.Count == 0)
                return L["No address ranges to scan."];

            var results = new List<string>();
            var covered = new HashSet<string>();
            foreach (var range in ranges)
            {
                results.Add(await ScanRangeAsync(range, defaults, ct));
                try
                {
                    covered.UnionWith(IpRanges.Expand(range.Addresses).Select(a => a.ToString()));
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException)
                {
                    // Schon im Ergebnis des Bereichs gemeldet.
                }
            }
            var extra = gateways.Where(g => !covered.Contains(g)).Select(IPAddress.Parse).ToList();
            if (extra.Count > 0)
            {
                var found = await ProbeAllAsync(L["Gateways"], extra, defaults, ct);
                await StoreAsync(null, found, ct);
                results.Add(L["Gateways of the computers: {0} of {1} responded.", found.Count, extra.Count]);
            }
            if (rangeId is null)
                results.Add(L["Paths to {0} subnets traced.", await TraceAsync(ct)]);
            return string.Join(" ", results);
        }
        finally
        {
            Current = null;
            ProgressChanged?.Invoke();
            _scanning.Release();
        }
    }

    private async Task<string> ScanRangeAsync(NetworkRange range, SnmpCredentials defaults, CancellationToken ct)
    {
        List<IPAddress> addresses;
        try
        {
            addresses = IpRanges.Expand(range.Addresses);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            return await FinishRangeAsync(range.Id, L["{0}: invalid addresses ({1})", range.Name, ex.Message], ct);
        }
        // Eigene Communities und ein eigenes Zeitlimit eines Bereichs ersetzen die allgemeinen; die SNMPv3-Benutzer gelten überall.
        var credentials = range.ProtectedCommunities is null ? defaults : defaults with { Communities = [.. Lines(protector.Unprotect(range.ProtectedCommunities))] };
        if (range.SnmpTimeoutMs is { } ms)
            credentials = credentials with { Timeout = Clamp(TimeSpan.FromMilliseconds(ms)) };

        var found = await ProbeAllAsync(range.Name, addresses, credentials, ct);
        var added = await StoreAsync(range.Id, found, ct);
        return await FinishRangeAsync(range.Id,
            L["{0}: {1} of {2} addresses responded, {3} new.", range.Name, found.Count, addresses.Count, added], ct);
    }

    /// <summary>Misst nur die Netzwege (für die Netzwerkkarte); läuft schon ein Scan, wird nichts gestartet.</summary>
    public async Task<string> TracePathsAsync(CancellationToken ct = default)
    {
        if (!await _scanning.WaitAsync(0, ct))
            return L["A device scan is already running."];
        try
        {
            return L["Paths to {0} subnets traced.", await TraceAsync(ct)];
        }
        finally
        {
            Current = null;
            ProgressChanged?.Invoke();
            _scanning.Release();
        }
    }

    /// <summary>
    /// Traceroute zu je einem Ziel in jedem bekannten Subnetz: bevorzugt ein antwortendes Gerät oder ein erreichbarer Rechner,
    /// sonst das Gateway. Ersetzt die Wege der letzten Messung; liefert die Zahl der gemessenen Subnetze.
    /// </summary>
    internal async Task<int> TraceAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var adapters = await db.NetworkAdapters.AsNoTracking().Select(a => new { a.IpAddresses, a.SubnetMasks, a.Gateways, Online = db.Computers.Any(c => c.Id == a.ComputerId && c.IsOnline) }).ToListAsync(ct);
        var devices = await db.NetworkDevices.AsNoTracking().Select(d => new { d.IpAddress, d.InterfaceAddresses, d.DetectedKind, d.PingReply }).ToListAsync(ct);
        var ranges = await db.NetworkRanges.AsNoTracking().Where(r => r.Enabled).Select(r => r.Addresses).ToListAsync(ct);

        static string[] Split(string? text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var subnets = new HashSet<string>();
        var hosts = new List<(string Ip, int Rank)>();
        foreach (var adapter in adapters)
        {
            var ips = Split(adapter.IpAddresses);
            var masks = Split(adapter.SubnetMasks);
            for (var i = 0; i < ips.Length; i++)
            {
                if (!IpRanges.IsUsable(ips[i]) || i >= masks.Length || IpRanges.PrefixLength(masks[i]) is not { } prefix)
                    continue;
                subnets.Add(IpRanges.Network(ips[i], prefix)!);
                if (adapter.Online)
                    hosts.Add((ips[i], 1));
            }
            hosts.AddRange(Split(adapter.Gateways).Where(IpRanges.IsUsable).Select(g => (g, 2)));
        }
        foreach (var device in devices)
        {
            foreach (var entry in Split(device.InterfaceAddresses))
                if (entry.Split('/') is [var ip, var bits] && int.TryParse(bits, out var prefix))
                    subnets.Add(IpRanges.Network(ip, prefix)!);
            // Router antworten oft nicht von ihrer gescannten Adresse; als Ziel taugen andere Geräte besser.
            hosts.Add((device.IpAddress, device.DetectedKind is DeviceKind.Router or DeviceKind.Firewall ? 2 : device.PingReply ? 0 : 1));
        }
        foreach (var token in ranges.SelectMany(r => r.Split([',', ';', '\n', '\r', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)))
            if (token.Split('/') is [var ip, var bits] && int.TryParse(bits, out var prefix))
                subnets.Add(IpRanges.Network(ip, prefix)!);

        // Transfernetze (/29 und kleiner) liegen ohnehin auf dem Weg; höchstens 64 Netze je Messung, nur in den relevanten Netzen.
        var networks = await NetworkMapService.NetworksAsync(db, ct);
        var targets = subnets.Where(s => IpRanges.PrefixOf(s) is >= 8 and < 29 && IpRanges.InAny(networks, s))
            .Select(s => hosts.Where(h => IpRanges.Contains(s, h.Ip)).OrderBy(h => h.Rank).Select(h => h.Ip).FirstOrDefault())
            .Where(t => t is not null).Distinct().Take(64).ToList();
        if (targets.Count == 0)
            return 0;

        var traces = new ConcurrentBag<NetworkTrace>();
        Report(new DeviceScanProgress(L["Network paths"], 0, targets.Count, 0));
        var done = 0;
        await Parallel.ForEachAsync(targets, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (target, token) =>
        {
            var result = await probe.TraceAsync(IPAddress.Parse(target!), token);
            if (result.Reached || result.Hops.Any(h => h is not null))
                traces.Add(new NetworkTrace
                {
                    Target = target!, Reached = result.Reached, TracedUtc = _clock.GetUtcNow().UtcDateTime,
                    Hops = string.Join(",", result.Hops.Select(h => h ?? "*")),
                });
            Report(new DeviceScanProgress(L["Network paths"], Interlocked.Increment(ref done), targets.Count, traces.Count));
        });
        await db.NetworkTraces.ExecuteDeleteAsync(ct);
        db.NetworkTraces.AddRange(traces);
        // Mit den Wegen die eigenen Adressen: erst sie sagen sicher, in welchem Netz der Server steht.
        var own = string.Join(",", probe.LocalAddresses().Select(a => $"{a.Ip}/{a.Prefix}"));
        if (await db.Settings.FindAsync([SettingKeys.NetworkMapServerAddresses], ct) is { } setting)
            setting.Value = own;
        else
            db.Settings.Add(new Setting { Key = SettingKeys.NetworkMapServerAddresses, Value = own });
        await db.SaveChangesAsync(ct);
        return traces.Count;
    }

    /// <summary>Prüft die Adressen parallel; MAC-Adressen kommen aus der ARP-Tabelle des Servers (gleiches Segment) oder eines gefundenen Routers.</summary>
    private async Task<List<DeviceObservation>> ProbeAllAsync(string label, IReadOnlyList<IPAddress> addresses, SnmpCredentials credentials, CancellationToken ct)
    {
        var found = new ConcurrentBag<DeviceObservation>();
        var done = 0;
        Report(new DeviceScanProgress(label, 0, addresses.Count, 0));
        await Parallel.ForEachAsync(addresses, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelAddresses, CancellationToken = ct }, async (address, token) =>
        {
            var observation = await probe.ProbeAsync(address, credentials, token);
            if (observation.Responded)
                found.Add(observation);
            var count = Interlocked.Increment(ref done);
            if (count % 8 == 0 || count == addresses.Count)
                Report(new DeviceScanProgress(label, count, addresses.Count, found.Count));
        });

        var macs = new Dictionary<string, string>(probe.LocalNeighbors());
        foreach (var router in found.Where(o => o.Snmp?.ArpTable.Count > 0))
            foreach (var (ip, mac) in router.Snmp!.ArpTable)
                macs.TryAdd(ip, mac);
        foreach (var observation in found)
            observation.MacAddress ??= macs.GetValueOrDefault(observation.IpAddress);
        return [.. found];
    }

    private void Report(DeviceScanProgress progress)
    {
        Current = progress;
        ProgressChanged?.Invoke();
    }

    private async Task<string> FinishRangeAsync(int rangeId, string result, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.NetworkRanges.Where(r => r.Id == rangeId).ExecuteUpdateAsync(u => u
            .SetProperty(r => r.LastScanUtc, _clock.GetUtcNow().UtcDateTime)
            .SetProperty(r => r.LastResult, result), ct);
        return result;
    }

    /// <summary>Übernimmt die Beobachtungen; liefert die Zahl der neu angelegten Geräte.</summary>
    /// <summary>
    /// Übernimmt Windows-Geräte ohne Rechner in die Rechnerliste: unter dem Namen, den sie über SMB nennen, sonst dem DNS-Namen,
    /// sonst der Adresse. Gibt es den Rechner schon, wird das Gerät nur verknüpft.
    /// </summary>
    public async Task<DeviceAdoption> AdoptAsync(IReadOnlyCollection<int> deviceIds, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var devices = (await db.NetworkDevices.Where(d => deviceIds.Contains(d.Id) && d.ComputerId == null).ToListAsync(ct)).Where(d => d.CanAdopt).ToList();
        var computers = await db.Computers.ToListAsync(ct);
        var added = new List<Computer>();
        var seen = new List<NetworkDevice>();
        var linked = new List<string>();
        foreach (var device in devices.OrderBy(d => IpRanges.SortKey(d.IpAddress)))
        {
            var name = new[] { device.WindowsName, device.ReverseName, device.IpAddress }.FirstOrDefault(n => n is not null && ComputerNames.IsValid(n))!;
            var computer = computers.FirstOrDefault(c => ShortName(c.Name).Equals(ShortName(name), StringComparison.OrdinalIgnoreCase));
            if (computer is null)
            {
                // Der DNS-Name aus dem Reverse-Lookup macht einen kurzen SMB-Namen auch über Domänengrenzen und VPN erreichbar.
                computer = new Computer { Name = name, DnsName = MachineNames.ValidDnsName(device.ReverseName, name) };
                db.Computers.Add(computer);
                computers.Add(computer);
                added.Add(computer);
                seen.Add(device);
            }
            else if (!added.Contains(computer))
            {
                linked.Add($"{device.IpAddress} → {computer.Name}");
            }
            device.Computer = computer;
        }
        await db.SaveChangesAsync(ct);
        // Erst jetzt haben die neuen Rechner eine Id für den Verlauf ihrer Adressen.
        if (added.Count > 0)
        {
            await IpSightings.RecordAsync(db, [.. added.Zip(seen, (c, d) => new IpSightings.Sighting(c, d.IpAddress, IpSource.DeviceScan, d.LastSeenUtc))], ct);
            await db.SaveChangesAsync(ct);
        }
        return new DeviceAdoption([.. added.Select(c => c.Id)], [.. added.Select(c => c.Name)], linked);
    }

    /// <summary>So frisch muss eine Adresse sein, damit ein Windows-Gerät ohne Namensantwort darüber einem Rechner zugeordnet wird.</summary>
    internal static readonly TimeSpan LinkByAddressWithin = TimeSpan.FromDays(1);

    private static string ShortName(string name) => IPAddress.TryParse(name, out _) ? name : name.Split('.')[0];

    internal async Task<int> StoreAsync(int? rangeId, IReadOnlyList<DeviceObservation> observations, CancellationToken ct)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var devices = await db.NetworkDevices.Include(d => d.Supplies).ToListAsync(ct);
        var byIp = devices.ToDictionary(d => d.IpAddress);
        var computers = await db.Computers.AsNoTracking().Select(c => new { c.Id, c.Name, c.IpAddress, c.IpSeenUtc }).ToListAsync(ct);
        var models = DeviceModels.Combine(await OwnModelsAsync(db, ct));
        var added = 0;
        // Rechner, die sich hier per SMB mit ihrem Namen gemeldet haben. Ohne bekannte oder mit veralteter Adresse wird das
        // ihre: Kennt der DNS ihren Namen nicht, erreicht der Server sie darüber.
        var seenByName = new Dictionary<int, string>();

        foreach (var o in observations.OrderBy(o => IpRanges.SortKey(o.IpAddress)))
        {
            var mac = WakeOnLan.NormalizeMac(o.MacAddress);
            if (!byIp.TryGetValue(o.IpAddress, out var device))
            {
                // Ein bekanntes Gerät mit neuer Adresse (DHCP) zieht um, statt doppelt aufzutauchen – aber nur innerhalb desselben
                // Bereichs und nur, wenn es unter seiner alten Adresse nicht mehr antwortet. Sonst wären Geräte mit mehreren Adressen
                // oder Router mit Proxy-ARP (eine MAC für viele Adressen) ein ständiges Hin und Her.
                device = mac is null || rangeId is null ? null
                    : devices.FirstOrDefault(d => d.MacAddress == mac && d.NetworkRangeId == rangeId && !observations.Any(x => x.IpAddress == d.IpAddress));
                if (device is null)
                {
                    device = new NetworkDevice { IpAddress = o.IpAddress, FirstSeenUtc = now };
                    db.NetworkDevices.Add(device);
                    devices.Add(device);
                    added++;
                }
                else
                {
                    byIp.Remove(device.IpAddress);
                    device.IpAddress = o.IpAddress;
                }
                byIp[o.IpAddress] = device;
            }
            Apply(device, o, mac, now, models);
            device.NetworkRangeId = rangeId ?? device.NetworkRangeId;

            // Ein inventarisierter Rechner: über den Namen, den er selbst nennt, sonst über seine Adresse, aber nur, wenn er dort
            // gerade erst gesehen wurde. Eine ältere Adresse kann der DHCP längst einem anderen Rechner gegeben haben.
            var named = o.WindowsName is { } windowsName ? computers.FirstOrDefault(c => c.Name.Split('.')[0].Equals(windowsName, StringComparison.OrdinalIgnoreCase)) : null;
            var computer = named ?? (device.Kind == DeviceKind.Windows
                ? computers.FirstOrDefault(c => c.IpAddress == o.IpAddress && c.IpSeenUtc is { } ipSeen && now - ipSeen < LinkByAddressWithin) : null);
            device.ComputerId = computer?.Id ?? (o.WindowsName is null ? device.ComputerId : null);
            if (named is not null)
                seenByName.TryAdd(named.Id, o.IpAddress);
        }
        await db.SaveChangesAsync(ct);

        // LLDP-Nachbarn und MAC-Tabellen: je Gerät ersetzt, wenn es sie diesmal geliefert hat (erst jetzt haben neue Geräte eine Id).
        foreach (var o in observations.Where(o => o.Snmp is { LldpRead: true } or { MacTableRead: true } or { PortsRead: true } or { StackRead: true } or { PartsRead: true }))
        {
            var device = byIp[o.IpAddress];
            var snmp = o.Snmp!;
            if (snmp.LldpRead)
            {
                await db.DeviceNeighbors.Where(n => n.NetworkDeviceId == device.Id).ExecuteDeleteAsync(ct);
                db.DeviceNeighbors.AddRange(snmp.Neighbors.Select(n => new DeviceNeighbor
                {
                    NetworkDeviceId = device.Id, LocalPort = Clip(n.LocalPort)!, ChassisId = Clip(n.ChassisId), PortId = Clip(n.PortId),
                    PortDescription = Clip(n.PortDescription), SystemName = Clip(n.SystemName), SystemDescription = Clip(n.SystemDescription),
                    ManagementAddress = Clip(n.ManagementAddress), Capabilities = n.Capabilities,
                }));
            }
            if (snmp.MacTableRead)
            {
                await db.DevicePortMacs.Where(m => m.NetworkDeviceId == device.Id).ExecuteDeleteAsync(ct);
                db.DevicePortMacs.AddRange(snmp.MacTable.Select(m => new DevicePortMac { NetworkDeviceId = device.Id, Port = Clip(m.Port)!, MacAddress = m.MacAddress, Vlan = m.Vlan }));
            }
            if (snmp.PortsRead)
            {
                await db.DevicePorts.Where(p => p.NetworkDeviceId == device.Id).ExecuteDeleteAsync(ct);
                db.DevicePorts.AddRange(snmp.Ports.Select(p => new DevicePort
                {
                    NetworkDeviceId = device.Id, Name = Clip(p.Name)!, IfIndex = p.IfIndex, Up = p.Up, SpeedMbps = p.SpeedMbps, Alias = Clip(p.Alias), Aggregate = p.Aggregate,
                    Medium = p.Medium, MauType = Clip(p.MauType), Bundle = Clip(p.Bundle), BundleActive = p.BundleActive, BundleMode = p.BundleMode,
                }));
            }
            if (snmp.StackRead)
            {
                await db.StackMembers.Where(m => m.NetworkDeviceId == device.Id).ExecuteDeleteAsync(ct);
                await db.StackPorts.Where(p => p.NetworkDeviceId == device.Id).ExecuteDeleteAsync(ct);
                device.StackKind = snmp.Stack?.Kind ?? StackKind.None;
                if (snmp.Stack is { } stack)
                {
                    db.StackMembers.AddRange(stack.Members.Select(m => new StackMember
                    {
                        NetworkDeviceId = device.Id, Number = m.Number, Role = m.Role, Model = Clip(m.Model), SerialNumber = Clip(m.SerialNumber),
                        Firmware = Clip(m.Firmware), MacAddress = m.MacAddress, Priority = m.Priority,
                    }));
                    db.StackPorts.AddRange(stack.Ports.Select(p => new StackPort
                    {
                        NetworkDeviceId = device.Id, Member = p.Member, Port = p.Port, Up = p.Up, NeighborMember = p.NeighborMember, NeighborPort = p.NeighborPort,
                        Interfaces = Clip(p.Interfaces),
                    }));
                }
            }
            if (snmp.PartsRead)
            {
                await db.DeviceParts.Where(p => p.NetworkDeviceId == device.Id).ExecuteDeleteAsync(ct);
                db.DeviceParts.AddRange(snmp.Parts.Select(p => new DevicePart
                {
                    NetworkDeviceId = device.Id, Member = p.Member, Kind = p.Kind, Name = Clip(p.Name)!, Model = Clip(p.Model), SerialNumber = Clip(p.SerialNumber),
                    State = p.State,
                }));
            }
        }
        await db.SaveChangesAsync(ct);
        if (observations.Count > 0)
            await LinkTopologyAsync(db, ct);
        if (seenByName.Count > 0)
        {
            var ids = seenByName.Keys.ToList();
            var found = await db.Computers.Where(c => ids.Contains(c.Id)).ToListAsync(ct);
            await IpSightings.RecordAsync(db, [.. found.Where(c => c.IpAddress is null || c.IpOutdated(now))
                .Select(c => new IpSightings.Sighting(c, seenByName[c.Id], IpSource.DeviceScan, now))], ct);
            await db.SaveChangesAsync(ct);
        }
        return added;
    }

    private static void Apply(NetworkDevice device, DeviceObservation o, string? mac, DateTime now, IReadOnlyList<DeviceModelEntry> models)
    {
        device.LastSeenUtc = now;
        device.PingReply = o.PingReply;
        device.OpenPorts = o.OpenPorts.Count == 0 ? null : string.Join(",", o.OpenPorts);
        if (mac is not null)
        {
            device.MacAddress = mac;
            device.MacVendor = MacVendors.Lookup(mac);
        }
        device.ReverseName = o.ReverseName ?? device.ReverseName;
        device.WindowsName = o.WindowsName ?? device.WindowsName;
        device.SshBanner = o.SshBanner ?? device.SshBanner;
        device.Banner = o.Banner ?? device.Banner;
        device.HttpServer = o.HttpServer ?? device.HttpServer;
        device.HttpTitle = o.HttpTitle ?? device.HttpTitle;
        device.TlsSubject = o.TlsSubject ?? device.TlsSubject;
        // Fingerabdruck und Namen gehören zum selben Zertifikat: Ein neues ohne Namen löscht die des alten (sonst bliebe eine alte Wildcard).
        if (o.TlsFingerprint is not null)
            (device.TlsFingerprint, device.TlsNames) = (o.TlsFingerprint, o.TlsNames);
        // Antwortet SNMP, gilt die Engine-ID von jetzt, auch keine: Nach einem Gerätetausch verbände die alte sonst fremde Adressen.
        if (o.Snmp is { } answered)
            device.SnmpEngineId = answered.EngineId;
        device.DiscoveredName = o.Snmp?.SysName ?? o.WindowsName ?? o.ReverseName?.Split('.')[0] ?? device.DiscoveredName;

        // Antwortet SNMP diesmal nicht (UDP geht verloren, Gerät beschäftigt), bleibt die Einordnung vom letzten Mal.
        if (o.Snmp is null && device.SnmpResponded)
            return;
        var snmp = o.Snmp;
        var classification = DeviceClassifier.Classify(o, device.MacVendor);
        device.DetectedKind = classification.Kind;
        device.KindReason = string.IsNullOrEmpty(classification.Reason) ? null : classification.Reason;
        device.Manufacturer = classification.Manufacturer ?? device.Manufacturer;
        device.OsGuess = classification.Os ?? device.OsGuess;
        if (snmp is null)
            return;
        device.SnmpResponded = true;
        device.SnmpSeenUtc = now;
        device.SnmpVersion = snmp.Version;
        device.SnmpUser = snmp.User;
        device.LldpChassisId = snmp.LldpChassisId ?? device.LldpChassisId;
        ApplyModel(device, DeviceModels.Resolve(snmp, models), sameDevice: device.SysObjectId is null || snmp.SysObjectId is null || device.SysObjectId == snmp.SysObjectId);
        device.SysDescr = snmp.SysDescr;
        device.SysObjectId = snmp.SysObjectId;
        device.SysLocation = snmp.SysLocation;
        device.SysContact = snmp.SysContact;
        device.UptimeSeconds = snmp.UptimeSeconds;
        device.PageCount = snmp.PageCount ?? device.PageCount;
        // Leitet das Gerät nicht (mehr) weiter, sind alte Schnittstellen hinfällig; ein leerer Walk bei einem Router behält die letzten.
        device.InterfaceAddresses = snmp.InterfaceAddresses.Count > 0 ? string.Join(",", snmp.InterfaceAddresses)
            : snmp.Forwarding == false ? null : device.InterfaceAddresses;
        if (snmp.IsPrinter)
        {
            device.Supplies.Clear();
            device.Supplies.AddRange(snmp.Supplies.Select(s => new DeviceSupply { Description = s.Description, Level = s.Level, Capacity = s.Capacity }));
        }
    }

    /// <summary>
    /// Übernimmt Modellname, Artikelnummer, Seriennummer und Firmware mit ihrer Quelle als Scan-Werte; angezeigt werden
    /// sie, solange kein Wert von Hand gilt. Ein Wert aus einer besseren Quelle bleibt, wenn diese nur diesmal nichts
    /// liefert (Antwort verloren); meldet sich unter der Adresse ein anderes Gerät (andere sysObjectID), gilt nur der neue Scan.
    /// Werte von Hand bleiben, solange es dasselbe Gerät ist (weicht der Scan ab, zeigt die Geräteseite das an); bei einem
    /// anderen Gerät gehörten sie zum alten und weichen dem Scan.
    /// </summary>
    internal static void ApplyModel(NetworkDevice device, DeviceModelInfo info, bool sameDevice)
    {
        // Ältere Versionen trugen bei Comware die Artikelnummer als Modell ein ("JG963A"); die steht jetzt in einem eigenen Feld.
        if (device.ScannedModelSource is null && info.Model is null && string.Equals(device.ScannedModel, info.PartNumber?.Value, StringComparison.OrdinalIgnoreCase))
            device.ScannedModel = null;
        (device.ScannedModel, device.ScannedModelSource) = Take(device.ScannedModel, device.ScannedModelSource, info.Model, sameDevice);
        (device.ScannedPartNumber, device.ScannedPartNumberSource) = Take(device.ScannedPartNumber, device.ScannedPartNumberSource, info.PartNumber, sameDevice);
        (device.ScannedSerialNumber, device.ScannedSerialNumberSource) = Take(device.ScannedSerialNumber, device.ScannedSerialNumberSource, info.SerialNumber, sameDevice);
        (device.ScannedFirmware, device.ScannedFirmwareSource) = Take(device.ScannedFirmware, device.ScannedFirmwareSource, info.Firmware, sameDevice);
        foreach (var fact in device.Facts().Where(f => !f.Manual || !sameDevice))
            device.SetFact(fact.Field, null);
    }

    /// <summary>Die Werte von <see cref="DeviceFactSource"/> stehen in der Reihenfolge der Erkennung: der kleinere ist die bessere Quelle.</summary>
    private static (string?, DeviceFactSource?) Take(string? value, DeviceFactSource? source, DeviceFact? found, bool sameDevice) =>
        !sameDevice ? (found?.Value, found?.Source)
        : found is not null && (value is null || source is null || found.Source <= source) ? (found.Value, found.Source)
        : (value, source);

    private static string? Clip(string? text) => text is null ? null : text.Length <= MaxText ? text : text[..MaxText];

    /// <summary>
    /// Ordnet die LLDP-Nachbarn den gescannten Geräten zu (Verwaltungsadresse, Chassis-ID oder MAC, Systemname) und kennzeichnet
    /// in den MAC-Tabellen die Ports, die zu weiteren Switches oder Routern führen: per LLDP oder weil dort die MAC-Adresse eines
    /// anderen Switches gelernt ist. Was dort steht, zieht nur durch und sagt nichts über den Anschluss eines Geräts.
    /// </summary>
    internal static async Task LinkTopologyAsync(InventoryDbContext db, CancellationToken ct)
    {
        var devices = await db.NetworkDevices.AsNoTracking()
            .Select(d => new { d.Id, d.IpAddress, d.MacAddress, d.LldpChassisId, d.DiscoveredName, d.InterfaceAddresses, d.DetectedKind, d.KindOverride })
            .ToListAsync(ct);
        var byAddress = new Dictionary<string, int>();
        var byChassis = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices)
        {
            byAddress.TryAdd(d.IpAddress, d.Id);
            if (d.LldpChassisId is { } chassis)
                byChassis.TryAdd(chassis, d.Id);
        }
        // Weitere Adressen (Router-Schnittstellen) und die MAC erst danach: die eigene Adresse bzw. Chassis-ID eines Geräts geht vor.
        foreach (var d in devices)
        {
            foreach (var address in (d.InterfaceAddresses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(a => a.Split('/')[0]))
                byAddress.TryAdd(address, d.Id);
            if (d.MacAddress is { } mac)
                byChassis.TryAdd(mac, d.Id);
        }
        var byName = devices.Where(d => !string.IsNullOrWhiteSpace(d.DiscoveredName))
            .GroupBy(d => ShortName(d.DiscoveredName!).ToLowerInvariant())
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Id);

        var neighbors = await db.DeviceNeighbors.ToListAsync(ct);
        foreach (var n in neighbors)
        {
            int? match = n.ManagementAddress is { } ip && byAddress.TryGetValue(ip, out var a) ? a
                : n.ChassisId is { } chassis && byChassis.TryGetValue(chassis, out var b) ? b
                : n.SystemName is { } name && byName.TryGetValue(ShortName(name).ToLowerInvariant(), out var c) ? c
                : null;
            // Hört ein Gerät sich selbst (IRF- und Stack-Ports, ein Kabel zwischen zwei eigenen Ports), zeigt der Nachbar auf das Gerät
            // selbst: So ist er nicht "außerhalb des Inventars". Karte, Pfad und Anschlussort lassen solche Einträge aus.
            n.NeighborDeviceId = match;
        }
        await db.SaveChangesAsync(ct);

        var switchMacs = devices.Where(d => (d.KindOverride ?? d.DetectedKind) == DeviceKind.Switch)
            .SelectMany(d => new[] { d.MacAddress, WakeOnLan.NormalizeMac(d.LldpChassisId) })
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        // LLDP läuft über die Mitglieder eines Bündels, die Adressen lernt der Switch am Bündel: Es führt dorthin, wohin seine Mitglieder führen.
        var bundleOf = (await db.DevicePorts.AsNoTracking().Where(p => p.Bundle != null).Select(p => new { p.NetworkDeviceId, p.Name, p.Bundle }).ToListAsync(ct))
            .GroupBy(p => (p.NetworkDeviceId, p.Name)).ToDictionary(g => g.Key, g => g.First().Bundle!);
        var lldpUplinks = neighbors.Where(n => n.LeadsToInfrastructure)
            .SelectMany(n => bundleOf.GetValueOrDefault((n.NetworkDeviceId, n.LocalPort)) is { } bundle
                ? new[] { (n.NetworkDeviceId, n.LocalPort), (n.NetworkDeviceId, bundle) }
                : [(n.NetworkDeviceId, n.LocalPort)])
            .ToHashSet();
        var entries = await db.DevicePortMacs.ToListAsync(ct);
        foreach (var port in entries.GroupBy(e => (e.NetworkDeviceId, e.Port)))
        {
            var count = port.Select(e => e.MacAddress).Distinct().Count();
            var uplink = lldpUplinks.Contains(port.Key) || port.Any(e => switchMacs.Contains(e.MacAddress));
            foreach (var entry in port)
            {
                entry.PortMacCount = count;
                entry.Uplink = uplink;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Wo die Adressen angeschlossen sind: der Switch-Port, an dem sie gelernt wurden und der zu keinem weiteren Switch führt; bei
    /// mehreren der mit den wenigsten Adressen. Hängt dort ein Telefon oder Access Point, wird er als Zwischenstation genannt.
    /// </summary>
    public async Task<Dictionary<string, SwitchPortLocation>> LocateAsync(IEnumerable<string?> macs, CancellationToken ct = default)
    {
        var wanted = macs.Select(WakeOnLan.NormalizeMac).OfType<string>().Distinct().ToList();
        if (wanted.Count == 0)
            return [];
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entries = await db.DevicePortMacs.AsNoTracking().Where(m => wanted.Contains(m.MacAddress) && !m.Uplink).ToListAsync(ct);
        if (entries.Count == 0)
            return [];
        var best = entries.GroupBy(e => e.MacAddress).Select(g => g.OrderBy(e => e.PortMacCount).ThenBy(e => e.NetworkDeviceId).First()).ToList();
        var switchIds = best.Select(e => e.NetworkDeviceId).Distinct().ToList();
        var switches = await db.NetworkDevices.AsNoTracking().Where(d => switchIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        var helpers = await db.DeviceNeighbors.AsNoTracking()
            .Where(n => switchIds.Contains(n.NetworkDeviceId) && (n.Capabilities & (LldpCapabilities.Telephone | LldpCapabilities.AccessPoint)) != 0)
            .ToListAsync(ct);
        var result = new Dictionary<string, SwitchPortLocation>();
        foreach (var entry in best)
        {
            if (!switches.TryGetValue(entry.NetworkDeviceId, out var device))
                continue;
            var via = helpers.FirstOrDefault(n => n.NetworkDeviceId == entry.NetworkDeviceId && n.LocalPort == entry.Port
                && !string.Equals(WakeOnLan.NormalizeMac(n.ChassisId), entry.MacAddress, StringComparison.OrdinalIgnoreCase));
            result[entry.MacAddress] = new SwitchPortLocation(device.Id, device.DisplayName, entry.Port, entry.Vlan, via?.DisplayName);
        }
        return result;
    }

    /// <summary>
    /// Dasselbe Gerät unter weiteren Adressen (<see cref="DeviceGroups"/>): die Gruppe mit Namen und Adressen ihrer Geräte. Steht das
    /// Gerät allein, aber meldet weitere Schnittstellen, sind das seine Adressen; sonst null.
    /// </summary>
    /// <param name="allowedComputers">Rechner, die der Benutzer sehen darf (null = alle): Geräte anderer Rechner und ihre Adressen fehlen.</param>
    public async Task<SameDeviceInfo?> SameDeviceAsync(int id, IReadOnlySet<int>? allowedComputers = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Nur was die Gruppierung braucht, nicht die ganzen Geräte.
        var devices = (await db.NetworkDevices.AsNoTracking()
                .Select(d => new { d.Id, d.IpAddress, d.MacAddress, d.Name, d.DiscoveredName, d.SerialNumber, d.SnmpEngineId, d.SnmpResponded, d.InterfaceAddresses, d.DetectedKind, d.KindOverride, d.ComputerId })
                .ToListAsync(ct))
            .Select(d => new NetworkDevice
            {
                Id = d.Id, IpAddress = d.IpAddress, MacAddress = d.MacAddress, Name = d.Name, DiscoveredName = d.DiscoveredName, SerialNumber = d.SerialNumber,
                SnmpEngineId = d.SnmpEngineId, SnmpResponded = d.SnmpResponded, InterfaceAddresses = d.InterfaceAddresses, DetectedKind = d.DetectedKind, KindOverride = d.KindOverride,
                ComputerId = d.ComputerId,
            })
            .ToList();
        bool Visible(NetworkDevice d) => d.ComputerId is not { } computer || allowedComputers is null || allowedComputers.Contains(computer);
        if (devices.FirstOrDefault(d => d.Id == id) is not { } device || !Visible(device))
            return null;
        var byId = devices.ToDictionary(d => d.Id);
        var group = DeviceGroups.Build(devices, await NetworkMapService.GatewayGroupsAsync(db, ct)).FirstOrDefault(g => g.Members.Contains(id)) is { } found
            ? DeviceGroups.Restrict(found, byId, m => Visible(byId[m])) : null;
        // Bleibt nach dem Ausblenden nur das Gerät selbst ohne weitere Adresse, steht es allein.
        if (group is { Members.Count: 1 } && group.Addresses.All(a => a == device.IpAddress))
            group = null;
        if (group is null)
        {
            var own = DeviceGroups.Interfaces(device).Select(i => i.Ip).Where(ip => ip != device.IpAddress).Distinct().OrderBy(IpRanges.SortKey).ToList();
            return own.Count == 0 ? null
                : new SameDeviceInfo(new DeviceGroup(id, [id], [.. own.Append(device.IpAddress).OrderBy(IpRanges.SortKey)], [SameDeviceReason.Interfaces]),
                    [new SameDeviceMember(id, device.DisplayName, device.IpAddress)]);
        }
        return new SameDeviceInfo(group, [.. group.Members.Select(m => new SameDeviceMember(m, byId[m].DisplayName, byId[m].IpAddress))]);
    }

    /// <summary>Wo ein Gerät angeschlossen ist: per LLDP gemeldet (bevorzugt von einem Switch), sonst aus den MAC-Tabellen.</summary>
    public async Task<SwitchPortLocation?> LocateDeviceAsync(int deviceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var reported = await db.DeviceNeighbors.AsNoTracking().Where(n => n.NeighborDeviceId == deviceId && n.NetworkDeviceId != deviceId).ToListAsync(ct);
        if (reported.Count > 0)
        {
            var reporterIds = reported.Select(n => n.NetworkDeviceId).Distinct().ToList();
            var reporters = await db.NetworkDevices.AsNoTracking().Where(d => reporterIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
            var link = reported.Where(n => reporters.ContainsKey(n.NetworkDeviceId))
                .OrderByDescending(n => reporters[n.NetworkDeviceId].Kind == DeviceKind.Switch).ThenBy(n => n.NetworkDeviceId).FirstOrDefault();
            if (link is not null)
            {
                var reporter = reporters[link.NetworkDeviceId];
                return new SwitchPortLocation(reporter.Id, reporter.DisplayName, link.LocalPort, null, null);
            }
        }
        var mac = await db.NetworkDevices.AsNoTracking().Where(d => d.Id == deviceId).Select(d => d.MacAddress).FirstOrDefaultAsync(ct);
        return mac is null ? null : (await LocateAsync([mac], ct)).GetValueOrDefault(mac);
    }

    /// <summary>LLDP-Nachbarn eines Geräts, nach Port sortiert.</summary>
    public async Task<List<DeviceNeighbor>> NeighborsAsync(int deviceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var neighbors = await db.DeviceNeighbors.AsNoTracking().Include(n => n.NeighborDevice).Where(n => n.NetworkDeviceId == deviceId).ToListAsync(ct);
        return [.. neighbors.OrderBy(n => n.LocalPort, PortNameComparer.Instance)];
    }

    /// <summary>Mitglieder und Stacking-Kabel, wenn das Gerät ein Stack ist; sonst null.</summary>
    public async Task<SwitchStack?> StackAsync(int deviceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var kind = await db.NetworkDevices.Where(d => d.Id == deviceId).Select(d => d.StackKind).FirstOrDefaultAsync(ct);
        var members = await db.StackMembers.AsNoTracking().Where(m => m.NetworkDeviceId == deviceId).ToListAsync(ct);
        if (kind == StackKind.None || members.Count == 0)
            return null;
        var ports = await db.StackPorts.AsNoTracking().Where(p => p.NetworkDeviceId == deviceId).ToListAsync(ct);
        return SwitchStacks.Build(kind, members, ports);
    }

    /// <summary>Netzteile, Lüfter und Module des Switches, nach Mitglied und Art.</summary>
    public async Task<List<DevicePart>> PartsAsync(int deviceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.DeviceParts.AsNoTracking().Where(p => p.NetworkDeviceId == deviceId)
            .OrderBy(p => p.Member).ThenBy(p => p.Kind).ThenBy(p => p.Id).ToListAsync(ct);
    }

    /// <summary>
    /// Die Ports eines Switches mit gelernten Adressen und LLDP-Nachbarn. An Ports, die nicht zu weiteren Switches führen, stehen
    /// die Adressen mit dem Gerät oder Rechner, zu dem sie gehören.
    /// </summary>
    public async Task<List<SwitchPort>> PortsAsync(int deviceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entries = await db.DevicePortMacs.AsNoTracking().Where(m => m.NetworkDeviceId == deviceId).ToListAsync(ct);
        var neighbors = await db.DeviceNeighbors.AsNoTracking().Include(n => n.NeighborDevice).Where(n => n.NetworkDeviceId == deviceId).ToListAsync(ct);
        if (entries.Count == 0 && neighbors.Count == 0)
            return [];
        var edgeMacs = entries.Where(e => !e.Uplink).Select(e => e.MacAddress).Distinct().ToList();
        var devices = (await db.NetworkDevices.AsNoTracking().Where(d => d.MacAddress != null && edgeMacs.Contains(d.MacAddress)).ToListAsync(ct))
            .GroupBy(d => d.MacAddress!).ToDictionary(g => g.Key, g => g.First());
        // MAC-Adressen der Rechner stehen, wie der Runner sie meldet; verglichen wird in der gemeinsamen Schreibweise.
        var adapters = await db.NetworkAdapters.AsNoTracking().Where(a => a.MacAddress != null)
            .Join(db.Computers.AsNoTracking(), a => a.ComputerId, c => c.Id, (a, c) => new { a.MacAddress, c.Id, c.Name }).ToListAsync(ct);
        var wanted = edgeMacs.ToHashSet();
        var computers = adapters.Select(a => (Mac: WakeOnLan.NormalizeMac(a.MacAddress), a.Id, a.Name)).Where(a => a.Mac is not null && wanted.Contains(a.Mac))
            .GroupBy(a => a.Mac!).ToDictionary(g => g.Key, g => g.First());
        // Karten früherer Scans, die keiner jetzt hat (siehe ComputerMacs).
        var earlier = (await ComputerMacs.EarlierAsync(db, _clock.GetUtcNow().UtcDateTime, ct)).Values.SelectMany(e => e).Where(e => wanted.Contains(e.MacAddress)).ToList();
        if (earlier.Count > 0)
        {
            var ids = earlier.Select(e => e.ComputerId).Distinct().ToList();
            var named = await db.Computers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            foreach (var e in earlier.Where(e => named.ContainsKey(e.ComputerId)))
                computers.TryAdd(e.MacAddress, (e.MacAddress, e.ComputerId, named[e.ComputerId]));
        }

        var names = entries.Select(e => e.Port).Concat(neighbors.Select(n => n.LocalPort)).Distinct().OrderBy(p => p, PortNameComparer.Instance);
        return [.. names.Select(port =>
        {
            var learned = entries.Where(e => e.Port == port).ToList();
            var uplink = learned.FirstOrDefault()?.Uplink ?? neighbors.Any(n => n.LocalPort == port && n.LeadsToInfrastructure);
            var members = uplink ? [] : learned.Select(e => new SwitchPortMember(e.MacAddress, e.Vlan,
                devices.GetValueOrDefault(e.MacAddress)?.Id, devices.GetValueOrDefault(e.MacAddress)?.DisplayName,
                computers.TryGetValue(e.MacAddress, out var c) ? c.Id : null, computers.TryGetValue(e.MacAddress, out var c2) ? c2.Name : null))
                .OrderBy(m => m.ComputerName ?? m.DeviceName ?? "\uffff" + m.MacAddress, StringComparer.OrdinalIgnoreCase).ToList();
            return new SwitchPort(port, [.. neighbors.Where(n => n.LocalPort == port)], learned.Select(e => e.MacAddress).Distinct().Count(), uplink, members);
        })];
    }

    /// <summary>Alle Geräte als CSV (Semikolon, wie die übrigen Exporte).</summary>
    /// <param name="zone">Zeitzone der Zeitangaben (die des Browsers); null = die des Servers.</param>
    public async Task<string> CsvAsync(Func<DeviceKind, string> kindName, CancellationToken ct = default, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        string Stamp(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var columns = new List<ReportColumn>
        {
            new("ip", L["IP address"]), new("name", L["Name"]), new("kind", L["Device type"]), new("manufacturer", L["Manufacturer"]), new("model", L["Model"]),
            new("partNumber", L["Product number"]), new("serial", L["Serial number"]), new("os", L["Operating system"]), new("mac", L["MAC address"]), new("vendor", L["MAC vendor"]),
            new("ports", L["Open ports"]), new("location", L["Location"]), new("pages", L["Page count"], Numeric: true),
            new("computer", L["Computer"]), new("range", L["Address range"]), new("firstSeen", L["First seen"]), new("lastSeen", L["Last seen"]),
            new("inventoryNumber", L["Inventory number"]),
        };
        var rows = (await ListAsync(ct)).Select(d => new string?[]
        {
            d.IpAddress, d.DisplayName, kindName(d.Kind), d.Manufacturer, d.Model, d.PartNumber, d.SerialNumber, d.OsGuess, d.MacAddress, d.MacVendor,
            d.OpenPorts?.Replace(",", ", "), d.SysLocation, d.PageCount?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            d.Computer?.Name, d.NetworkRange?.Name, Stamp(d.FirstSeenUtc), Stamp(d.LastSeenUtc), d.InventoryNumber,
        }).ToList();
        return ReportExport.Csv(new ReportTable(columns, rows));
    }

    private static List<string> Lines(string text) =>
        [.. text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];
}

/// <summary>Der Switch-Port, an dem ein Gerät oder Rechner hängt.</summary>
/// <param name="Via">Ein Telefon oder Access Point am selben Port, über das die Verbindung läuft.</param>
public sealed record SwitchPortLocation(int SwitchId, string SwitchName, string Port, int? Vlan, string? Via);

/// <summary>Ein Port eines Switches: LLDP-Nachbarn, Zahl der gelernten Adressen und – an Endgeräte-Ports – diese Adressen.</summary>
public sealed record SwitchPort(string Name, List<DeviceNeighbor> Neighbors, int MacCount, bool Uplink, List<SwitchPortMember> Members);

public sealed record SwitchPortMember(string MacAddress, int? Vlan, int? DeviceId, string? DeviceName, int? ComputerId, string? ComputerName);

/// <param name="AddedIds">Neu angelegte Rechner.</param>
/// <param name="Linked">Geräte, die mit einem schon vorhandenen Rechner verknüpft wurden, als "Adresse → Rechner".</param>
public sealed record DeviceAdoption(List<int> AddedIds, List<string> AddedNames, List<string> Linked)
{
    /// <summary>Für das Protokoll: neue Rechner und Verknüpfungen.</summary>
    public string Details => string.Join(", ", AddedNames.Concat(Linked));
}
