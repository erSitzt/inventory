using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Data.Services;

/// <summary>
/// Welche MAC-Adresse zu welchem Rechner gehört: die Karten seines letzten Scans und die, die frühere Scans gesehen haben
/// (<see cref="ComputerMacSighting"/>). Eine frühere Karte zählt nur, wenn kein Rechner sie jetzt hat, und unter mehreren
/// Rechnern (ein Dock am Wechselarbeitsplatz) nur für den, der sie zuletzt hatte.
/// </summary>
public static class ComputerMacs
{
    /// <summary>Eine frühere Karte eines Rechners.</summary>
    public sealed record Earlier(int ComputerId, string MacAddress, string AdapterName, DateTime LastSeenUtc);

    /// <summary>Hält die Karten eines Scans fest und räumt die alten weg (älter als <see cref="ComputerMacSighting.Kept"/>, mehr als <see cref="ComputerMacSighting.Limit"/>).</summary>
    internal static async Task RecordAsync(InventoryDbContext db, int computerId, IEnumerable<(string Name, string? Mac)> adapters, DateTime now, CancellationToken ct)
    {
        var seen = adapters.Select(a => (a.Name, Mac: WakeOnLan.NormalizeMac(a.Mac)))
            .Where(a => a.Mac is not null && a.Mac != "00:00:00:00:00:00")
            .GroupBy(a => a.Mac!).ToDictionary(g => g.Key, g => Name(g.First().Name));
        var stored = await db.ComputerMacSightings.Where(s => s.ComputerId == computerId).ToListAsync(ct);
        foreach (var (mac, name) in seen)
        {
            if (stored.FirstOrDefault(s => s.MacAddress == mac) is { } known)
            {
                known.LastSeenUtc = now;
                known.AdapterName = name;
                continue;
            }
            var sighting = new ComputerMacSighting { ComputerId = computerId, MacAddress = mac, AdapterName = name, FirstSeenUtc = now, LastSeenUtc = now };
            db.ComputerMacSightings.Add(sighting);
            stored.Add(sighting);
        }
        var gone = stored.OrderByDescending(s => s.LastSeenUtc).Skip(ComputerMacSighting.Limit)
            .Concat(stored.Where(s => now - s.LastSeenUtc > ComputerMacSighting.Kept)).Distinct();
        db.ComputerMacSightings.RemoveRange(gone);
    }

    /// <summary>
    /// Je Rechner seine früheren Karten, die ihm gehören (ohne die seines letzten Scans), zuletzt gesehene zuerst.
    /// </summary>
    /// <param name="computerId">Nur dieser Rechner; entschieden wird trotzdem über alle (ein anderer kann die Karte jetzt haben).</param>
    public static async Task<Dictionary<int, List<Earlier>>> EarlierAsync(InventoryDbContext db, DateTime now, CancellationToken ct, int? computerId = null)
    {
        var current = (await db.NetworkAdapters.AsNoTracking().Where(a => a.MacAddress != null).Select(a => a.MacAddress).ToListAsync(ct))
            .Select(WakeOnLan.NormalizeMac).OfType<string>().ToHashSet();
        var since = now - ComputerMacSighting.Kept;
        var sightings = await db.ComputerMacSightings.AsNoTracking().Where(s => s.LastSeenUtc >= since).ToListAsync(ct);
        return sightings.Where(s => !current.Contains(s.MacAddress))
            .GroupBy(s => s.MacAddress).Select(g => g.OrderByDescending(s => s.LastSeenUtc).ThenByDescending(s => s.Id).First())
            .Where(s => computerId is null || s.ComputerId == computerId)
            .GroupBy(s => s.ComputerId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.LastSeenUtc).Select(s => new Earlier(s.ComputerId, s.MacAddress, s.AdapterName, s.LastSeenUtc)).ToList());
    }

    private static string Name(string name) => name.Length > 256 ? name[..256] : name;
}
