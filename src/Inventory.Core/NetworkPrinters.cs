using Inventory.Contracts;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>
/// Netzwerkdrucker der Benutzer. Lesbar sind sie nur, solange ein Benutzer angemeldet ist; wie bei
/// <see cref="PerUserSoftware"/> bleiben die der anderen aus dem vorigen Scan erhalten.
/// </summary>
public static class NetworkPrinters
{
    /// <summary>
    /// Ergänzt <paramref name="current"/> um die zu behaltenden Verbindungen und liefert deren Zahl. Weist keine Richtlinie eine
    /// Verbindung mehr zu, die früher aus einer kam, bleibt deren Name dabei: Am Rechner selbst ist das nicht mehr zu sehen.
    /// </summary>
    public static int CarryOver(IEnumerable<ComputerPrinterConnection> previous, InventoryData current)
    {
        if (current.PrinterConnections is not { } connections)
            return 0;
        var earlier = previous.GroupBy(p => Key(p.UserSid, p.Path), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in connections)
        {
            present.Add(Key(item.UserSid, item.Path));
            if (item.Origin == PrinterOrigin.Other && earlier.TryGetValue(Key(item.UserSid, item.Path), out var before) && before.GpoName is not null)
                (item.GpoName, item.FormerGpo) = (before.GpoName, true);
        }

        // Ohne Profilliste ist unbekannt, wessen Registry geladen war: Dann bleiben alle bisherigen.
        var profiles = current.UserProfiles;
        var existing = profiles?.Select(p => p.Sid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var loaded = profiles?.Where(p => p.Loaded).Select(p => p.Sid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = 0;
        foreach (var item in earlier.Values)
        {
            // Ein gelesenes Profil ist maßgeblich, ein gelöschtes nimmt seine Verbindungen mit.
            if (item.UserSid is null || (existing is not null && (!existing.Contains(item.UserSid) || loaded!.Contains(item.UserSid)))
                || !present.Add(Key(item.UserSid, item.Path)))
                continue;
            connections.Add(new PrinterConnectionItem
            {
                Path = item.Path, UserSid = item.UserSid, UserName = item.UserName, Default = item.Default, Origin = item.Origin,
                GpoName = item.GpoName, FormerGpo = item.FormerGpo, CarriedOver = true,
            });
            kept++;
        }
        return kept;
    }

    /// <summary>Bezeichnung im Verlauf: Drucker und Benutzer, denn jeder Benutzer hat eigene Verbindungen.</summary>
    public static string Label(string path, string? userName, string? userSid) =>
        (userName ?? userSid) is { } user ? $"{path} ({user})" : path;

    /// <summary>
    /// Herkunft im Verlauf; null = nicht aus einer Gruppenrichtlinie. Der Standarddrucker steht nicht im Verlauf: Windows wechselt
    /// ihn ab Werk von selbst auf den zuletzt benutzten.
    /// </summary>
    public static string? OriginLabel(PrinterOrigin origin, string? gpoName, bool formerGpo) => gpoName is null ? null
        : formerGpo ? $"formerly Group Policy: {gpoName}"
        : origin == PrinterOrigin.Preferences ? $"Group Policy: {gpoName} (preferences)" : $"Group Policy: {gpoName}";

    private static string Key(string? sid, string path) => $"{sid}|{path}";
}
