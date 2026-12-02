using Inventory.Core;
using Inventory.Core.Model;

namespace Inventory.Data.Services;

/// <summary>
/// Die eingestellten Mindestrollen je Funktion und Weg. Jede Berechtigungsprüfung fragt hier nach, darum bleibt die Matrix
/// im Speicher: nach dem Speichern sofort neu, sonst höchstens <see cref="MaxAge"/> alt (falls ein Datenimport die
/// Einstellung ersetzt hat).
/// </summary>
public sealed class PermissionService(SettingsService settings, AuditService audit, TimeProvider time)
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);

    private (PermissionMatrix Matrix, DateTimeOffset Loaded)? _current;
    private readonly SemaphoreSlim _save = new(1, 1);

    public async ValueTask<PermissionMatrix> CurrentAsync(CancellationToken ct = default)
    {
        if (_current is { } current && time.GetUtcNow() - current.Loaded < MaxAge)
            return current.Matrix;
        // Nachladen unter derselben Sperre wie das Speichern: sonst könnte ein Lesevorgang, der vor dem Speichern begonnen
        // hat, danach den alten Stand in den Zwischenspeicher schreiben.
        await _save.WaitAsync(ct);
        try
        {
            if (_current is { } loaded && time.GetUtcNow() - loaded.Loaded < MaxAge)
                return loaded.Matrix;
            var matrix = PermissionMatrix.Parse(await settings.GetAsync(SettingKeys.Permissions, ct));
            _current = (matrix, time.GetUtcNow());
            return matrix;
        }
        finally
        {
            _save.Release();
        }
    }

    /// <summary>Übernimmt die Mindestrollen und protokolliert jede Änderung; liefert die Änderungen (leer = nichts geändert).</summary>
    /// <exception cref="ArgumentException">Unbekannte Funktion oder ein festes Feld.</exception>
    public async Task<List<PermissionChange>> SaveAsync(IEnumerable<KeyValuePair<(string Key, PermissionChannel Channel), AccessRole>> required, AuditActor actor,
        CancellationToken ct = default)
    {
        await _save.WaitAsync(ct);
        try
        {
            var before = PermissionMatrix.Parse(await settings.GetAsync(SettingKeys.Permissions, ct));
            var after = before.With(required);
            var changes = after.ChangesFrom(before);
            if (changes.Count == 0)
                return changes;
            await settings.SetAsync(SettingKeys.Permissions, after.ToJson(), ct);
            _current = (after, time.GetUtcNow());
            await audit.LogAsync(actor, "Permissions changed", Describe(changes), ct);
            return changes;
        }
        finally
        {
            _save.Release();
        }
    }

    /// <summary>Alle Felder zurück auf die Vorgabe.</summary>
    public Task<List<PermissionChange>> ResetAsync(AuditActor actor, CancellationToken ct = default) =>
        SaveAsync(Permissions.All.SelectMany(def => Permissions.Channels.Where(c => !def.IsLocked(c))
            .Select(c => KeyValuePair.Create((def.Key, c), def.Default(c)))), actor, ct);

    /// <summary>Für das Protokoll: <c>events.read MCP: Operator → Viewer</c>, eine Zeile je Änderung.</summary>
    public static string Describe(IEnumerable<PermissionChange> changes) =>
        string.Join("\n", changes.Select(c => $"{c.Key} {ChannelName(c.Channel)}: {RoleName(c.From)} → {RoleName(c.To)}"));

    private static string ChannelName(PermissionChannel channel) => channel switch
    {
        PermissionChannel.Ui => "UI",
        PermissionChannel.Api => "API",
        _ => "MCP",
    };

    private static string RoleName(AccessRole role) => role == AccessRole.None ? "Off" : role.ToString();
}
