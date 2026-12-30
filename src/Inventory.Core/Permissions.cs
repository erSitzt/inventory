using System.Text.Json;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Weg, über den eine Funktion genutzt wird; jeder Weg hat seine eigene Mindestrolle.</summary>
public enum PermissionChannel
{
    Ui = 0,
    Api = 1,
    Mcp = 2,
}

public enum PermissionArea
{
    Inventory,
    Diagnostics,
    Deployment,
    Network,
    Administration,
}

/// <summary>Warum ein Feld nicht einstellbar ist; <see cref="None"/> = einstellbar.</summary>
public enum PermissionLock
{
    None,
    /// <summary>Grundlage der Oberfläche: wer nichts sehen soll, bekommt keine Rolle.</summary>
    Basis,
    /// <summary>Für diesen Weg gibt es kein MCP-Werkzeug.</summary>
    NoTool,
    /// <summary>Für diesen Weg gibt es keinen API-Aufruf.</summary>
    NoApi,
    /// <summary>Braucht einen Menschen am Bildschirm (Fernzugriff).</summary>
    NeedsPerson,
    /// <summary>KI-Assistenten bekommen das nie, gleich mit welchem Token.</summary>
    NeverAssistant,
}

/// <summary>Eine Funktion mit ihrer Vorgabe je Weg (<see cref="AccessRole.None"/> = aus) und den festen Feldern.</summary>
public sealed record PermissionDef(string Key, PermissionArea Area, AccessRole[] Defaults, PermissionLock[] Locks)
{
    public AccessRole Default(PermissionChannel channel) => Defaults[(int)channel];

    public PermissionLock Lock(PermissionChannel channel) => Locks[(int)channel];

    public bool IsLocked(PermissionChannel channel) => Lock(channel) != PermissionLock.None;
}

/// <summary>Eine geänderte Mindestrolle, für Protokoll und Vorschau.</summary>
public sealed record PermissionChange(string Key, PermissionChannel Channel, AccessRole From, AccessRole To);

/// <summary>
/// Die einstellbaren Funktionen. Die Vorgaben entsprechen dem Verhalten vor der Einstellungsseite. Was hier nicht steht
/// (Zugangsdaten, API-Tokens, Einstellungen, Plugins, Benachrichtigungen, Bibliothek, Agent-Setup, Datenexport, die
/// Berechtigungen selbst), bleibt fest bei den Administratoren und ist über MCP nie erreichbar.
/// </summary>
public static class Permissions
{
    public const string InventoryRead = "inventory.read";
    public const string ComputersScan = "computers.scan";
    public const string ComputersEdit = "computers.edit";
    public const string ComputersMaintain = "computers.maintain";
    public const string RemoteAccess = "remote.access";
    public const string RemoteCommand = "remote.command";
    public const string EventsRead = "events.read";
    public const string EventsSecurity = "events.security";
    public const string LogsRead = "logs.read";
    public const string LogsFree = "logs.free";
    public const string LogSources = "logs.sources";
    public const string DeployStart = "deploy.start";
    public const string PackagesEdit = "packages.edit";
    public const string PackagesApprove = "packages.approve";
    public const string CollectionsEdit = "collections.edit";
    public const string IpReserve = "ip.reserve";
    public const string NetworkScan = "network.scan";
    public const string NetworkEdit = "network.edit";
    public const string DevicesEdit = "devices.edit";
    /// <summary>Fotos an Geräten und Rechnern hinzufügen, beschriften, zuordnen und löschen.</summary>
    public const string PhotosEdit = "photos.edit";
    public const string AuditRead = "audit.read";
    public const string LicensesEdit = "licenses.edit";
    public const string ReportsEdit = "reports.edit";
    /// <summary>Den KI-Chat öffnen; nur sichtbar, wenn er in der Konfiguration eingeschaltet ist.</summary>
    public const string ChatUse = "chat.use";

    private const AccessRole V = AccessRole.Viewer, O = AccessRole.Operator, A = AccessRole.Admin, Off = AccessRole.None;
    private const PermissionLock Free = PermissionLock.None, NoTool = PermissionLock.NoTool, NoApi = PermissionLock.NoApi, Never = PermissionLock.NeverAssistant;

    public static readonly IReadOnlyList<PermissionDef> All =
    [
        new(InventoryRead, PermissionArea.Inventory, [V, V, V], [PermissionLock.Basis, Free, Free]),
        new(ComputersScan, PermissionArea.Inventory, [O, O, O], [Free, Free, Free]),
        new(ComputersEdit, PermissionArea.Inventory, [A, A, Off], [Free, Free, NoTool]),
        new(ComputersMaintain, PermissionArea.Inventory, [A, Off, Off], [Free, NoApi, NoTool]),
        new(ReportsEdit, PermissionArea.Inventory, [A, A, Off], [Free, Free, NoTool]),
        new(RemoteAccess, PermissionArea.Inventory, [O, O, Off], [Free, Free, PermissionLock.NeedsPerson]),
        new(RemoteCommand, PermissionArea.Inventory, [A, A, Off], [Free, Free, Never]),
        new(EventsRead, PermissionArea.Diagnostics, [O, O, O], [Free, Free, Free]),
        new(EventsSecurity, PermissionArea.Diagnostics, [A, A, A], [Free, Free, Free]),
        new(LogsRead, PermissionArea.Diagnostics, [V, V, V], [Free, Free, Free]),
        new(LogsFree, PermissionArea.Diagnostics, [A, A, Off], [Free, Free, Never]),
        new(LogSources, PermissionArea.Diagnostics, [A, A, Off], [Free, Free, NoTool]),
        new(DeployStart, PermissionArea.Deployment, [O, O, O], [Free, Free, Free]),
        new(PackagesEdit, PermissionArea.Deployment, [A, A, O], [Free, Free, Free]),
        new(PackagesApprove, PermissionArea.Deployment, [A, A, Off], [Free, Free, Never]),
        new(CollectionsEdit, PermissionArea.Deployment, [A, A, Off], [Free, Free, NoTool]),
        new(IpReserve, PermissionArea.Network, [O, O, O], [Free, Free, Free]),
        new(NetworkScan, PermissionArea.Network, [O, O, O], [Free, Free, Free]),
        new(DevicesEdit, PermissionArea.Network, [O, Off, Off], [Free, NoApi, NoTool]),
        new(PhotosEdit, PermissionArea.Inventory, [O, Off, Off], [Free, NoApi, NoTool]),
        new(NetworkEdit, PermissionArea.Network, [A, Off, Off], [Free, NoApi, NoTool]),
        new(AuditRead, PermissionArea.Administration, [O, O, O], [Free, Free, Free]),
        new(LicensesEdit, PermissionArea.Administration, [A, A, Off], [Free, Free, NoTool]),
        new(ChatUse, PermissionArea.Inventory, [V, Off, Off], [Free, NoApi, NoTool]),
    ];

    private static readonly Dictionary<string, PermissionDef> ByKey = All.ToDictionary(p => p.Key, StringComparer.Ordinal);

    public static PermissionDef? Find(string key) => ByKey.GetValueOrDefault(key);

    public static PermissionDef Get(string key) => Find(key) ?? throw new ArgumentException($"Unknown permission '{key}'.", nameof(key));

    public static IEnumerable<PermissionChannel> Channels => [PermissionChannel.Ui, PermissionChannel.Api, PermissionChannel.Mcp];

    /// <summary>
    /// Nie für Benutzer mit Operator-Bereich, gleich welche Rolle eingestellt ist: Sammlungen legen den Bereich fest, und
    /// wer Name oder Verbindungsadresse eines Rechners ändert, könnte einen Rechner im Bereich auf einen beliebigen anderen
    /// umlenken. Für Administratoren (nie beschränkt) und unbeschränkte Benutzer gilt die eingestellte Rolle.
    /// </summary>
    public static readonly IReadOnlySet<string> NotWithOperatorArea = new HashSet<string>(StringComparer.Ordinal) { ComputersEdit, CollectionsEdit };
}

/// <summary>
/// Die geltenden Mindestrollen: Vorgaben plus gespeicherte Abweichungen. Feste Felder gelten immer mit ihrer Vorgabe,
/// auch wenn die gespeicherte Einstellung etwas anderes sagt.
/// </summary>
public sealed class PermissionMatrix
{
    private readonly Dictionary<(string Key, PermissionChannel Channel), AccessRole> _overrides;

    private PermissionMatrix(Dictionary<(string, PermissionChannel), AccessRole> overrides) => _overrides = overrides;

    public static PermissionMatrix Defaults { get; } = new([]);

    public AccessRole Required(string key, PermissionChannel channel)
    {
        var def = Permissions.Get(key);
        return !def.IsLocked(channel) && _overrides.TryGetValue((key, channel), out var role) ? role : def.Default(channel);
    }

    /// <summary>Darf <paramref name="role"/> die Funktion über diesen Weg nutzen? Ein abgeschalteter Weg erlaubt niemandem etwas.</summary>
    public bool Allows(string key, PermissionChannel channel, AccessRole role) =>
        Required(key, channel) is var required && required != AccessRole.None && role >= required;

    /// <summary>Eine neue Matrix mit diesen Mindestrollen; Felder, die der Vorgabe entsprechen, fallen aus den Abweichungen.</summary>
    /// <exception cref="ArgumentException">Unbekannte Funktion, unbekannte Rolle oder ein festes Feld mit anderem Wert als der Vorgabe.</exception>
    public PermissionMatrix With(IEnumerable<KeyValuePair<(string Key, PermissionChannel Channel), AccessRole>> changes)
    {
        var result = new Dictionary<(string, PermissionChannel), AccessRole>(_overrides);
        foreach (var ((key, channel), role) in changes)
        {
            var def = Permissions.Get(key);
            if (!Enum.IsDefined(role) || !Enum.IsDefined(channel))
                throw new ArgumentException($"Invalid value for '{key}'.");
            if (def.IsLocked(channel))
            {
                if (role != def.Default(channel))
                    throw new ArgumentException($"'{key}' cannot be changed for {channel}.");
                continue;
            }
            if (role == def.Default(channel))
                result.Remove((key, channel));
            else
                result[(key, channel)] = role;
        }
        return new PermissionMatrix(result);
    }

    /// <summary>Was sich gegenüber <paramref name="before"/> geändert hat, in Katalogreihenfolge.</summary>
    public List<PermissionChange> ChangesFrom(PermissionMatrix before) =>
        [.. from def in Permissions.All
            from channel in Permissions.Channels
            let old = before.Required(def.Key, channel)
            let now = Required(def.Key, channel)
            where old != now
            select new PermissionChange(def.Key, channel, old, now)];

    public bool IsDefault => Permissions.All.All(def => Permissions.Channels.All(c => Required(def.Key, c) == def.Default(c)));

    /// <summary>Nur die Abweichungen, z. B. <c>{"events.read":{"Mcp":"Viewer"}}</c>; null ohne Abweichung.</summary>
    public string? ToJson()
    {
        var effective = Permissions.All
            .Select(def => (def.Key, Channels: Permissions.Channels.Where(c => Required(def.Key, c) != def.Default(c))
                .ToDictionary(c => c.ToString(), c => Required(def.Key, c).ToString())))
            .Where(p => p.Channels.Count > 0)
            .ToDictionary(p => p.Key, p => p.Channels);
        return effective.Count == 0 ? null : JsonSerializer.Serialize(effective);
    }

    /// <summary>
    /// Liest die gespeicherte Einstellung. Unbekannte Funktionen, Wege oder Rollen und feste Felder werden übergangen, damit
    /// eine ältere oder von Hand veränderte Einstellung den Server nicht lahmlegt.
    /// </summary>
    public static PermissionMatrix Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Defaults;
        Dictionary<string, Dictionary<string, string>>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
        }
        catch (JsonException)
        {
            return Defaults;
        }
        var result = new Dictionary<(string, PermissionChannel), AccessRole>();
        foreach (var (key, channels) in stored ?? [])
        {
            if (Permissions.Find(key) is not { } def || channels is null)
                continue;
            foreach (var (channelName, roleName) in channels)
            {
                if (Enum.TryParse<PermissionChannel>(channelName, ignoreCase: true, out var channel) && Enum.IsDefined(channel) && !def.IsLocked(channel)
                    && Enum.TryParse<AccessRole>(roleName, ignoreCase: true, out var role) && Enum.IsDefined(role) && role != def.Default(channel))
                    result[(key, channel)] = role;
            }
        }
        return new PermissionMatrix(result);
    }
}
