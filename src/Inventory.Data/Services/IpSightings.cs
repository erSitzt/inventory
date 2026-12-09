using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Data.Services;

/// <summary>Wo ein Rechner gerade gesehen wurde: seine aktuelle IP-Adresse und der Verlauf der letzten Adressen.</summary>
internal static class IpSightings
{
    /// <param name="Computer">Ein vom Kontext verfolgter, schon gespeicherter Rechner.</param>
    public sealed record Sighting(Computer Computer, string Address, IpSource Source, DateTime SeenUtc);

    /// <summary>
    /// Schreibt die Adressen in die Rechner und, wo sie sich ändert, in den Verlauf; gespeichert wird mit dem nächsten
    /// SaveChanges. Eine schon bestätigte Adresse rückt nur ihren Zeitpunkt vor, der Verlauf bleibt dann unberührt.
    /// </summary>
    public static async Task RecordAsync(InventoryDbContext db, IReadOnlyCollection<Sighting> sightings, CancellationToken ct)
    {
        if (sightings.Count == 0)
            return;
        // Agent und Erreichbarkeitsprüfung schreiben aus eigenen Kontexten: Was seit dem Laden der Rechner gespeichert wurde,
        // gilt, wenn es neuer ist; eine ältere Sichtung überschreibt es nicht.
        var all = sightings.Select(s => s.Computer.Id).Distinct().ToList();
        var stored = await db.Computers.AsNoTracking().Where(c => all.Contains(c.Id))
            .Select(c => new { c.Id, c.IpAddress, c.IpSeenUtc }).ToDictionaryAsync(c => c.Id, ct);
        foreach (var computer in sightings.Select(s => s.Computer).Distinct())
        {
            if (stored.GetValueOrDefault(computer.Id) is { IpSeenUtc: { } newer } current && !(computer.IpSeenUtc >= newer))
                (computer.IpAddress, computer.IpSeenUtc) = (current.IpAddress, newer);
        }
        sightings = [.. sightings.Where(s => !(s.Computer.IpSeenUtc > s.SeenUtc))];

        static bool Confirms(Sighting s) => s.Computer.IpAddress == s.Address && s.Computer.IpSeenUtc is not null;
        var ids = sightings.Where(s => !Confirms(s)).Select(s => s.Computer.Id).Distinct().ToList();
        var history = ids.Count == 0 ? [] : await db.ComputerIpSightings.Where(h => ids.Contains(h.ComputerId)).ToListAsync(ct);
        var byComputer = ids.ToDictionary(id => id, id => history.Where(h => h.ComputerId == id).ToList());

        foreach (var sighting in sightings.OrderBy(s => s.SeenUtc))
        {
            var computer = sighting.Computer;
            if (Confirms(sighting))
            {
                if (sighting.SeenUtc > computer.IpSeenUtc)
                    computer.IpSeenUtc = sighting.SeenUtc;
                continue;
            }
            var entries = byComputer[computer.Id];
            // Bis dahin galt die bisherige Adresse.
            if (computer.IpAddress is { } previous && computer.IpSeenUtc is { } previousSeen)
                foreach (var old in entries.Where(e => e.Address == previous && e.LastSeenUtc < previousSeen))
                    old.LastSeenUtc = previousSeen;

            var same = entries.Where(e => e.Address == sighting.Address).OrderBy(e => e.FirstSeenUtc).ToList();
            var entry = same.FirstOrDefault();
            if (entry is null)
            {
                entry = new ComputerIpSighting { ComputerId = computer.Id, Address = sighting.Address, FirstSeenUtc = sighting.SeenUtc };
                db.ComputerIpSightings.Add(entry);
                entries.Add(entry);
            }
            foreach (var twin in same.Skip(1))
                Remove(twin);
            entry.LastSeenUtc = sighting.SeenUtc;
            entry.Source = sighting.Source;
            computer.IpAddress = sighting.Address;
            computer.IpSeenUtc = sighting.SeenUtc;

            foreach (var oldest in entries.OrderByDescending(e => e.LastSeenUtc).Skip(ComputerIpSighting.Limit).ToList())
                Remove(oldest);

            void Remove(ComputerIpSighting e)
            {
                db.ComputerIpSightings.Remove(e);
                entries.Remove(e);
            }
        }
    }

    /// <summary>Der Verlauf eines Rechners, die zuletzt gesehene Adresse zuerst.</summary>
    public static async Task<List<ComputerIpSighting>> HistoryAsync(InventoryDbContext db, Computer computer, CancellationToken ct)
    {
        var entries = await db.ComputerIpSightings.AsNoTracking().Where(h => h.ComputerId == computer.Id).ToListAsync(ct);
        // Die aktuelle Adresse wird nur im Rechner fortgeschrieben.
        foreach (var current in entries.Where(e => e.Address == computer.IpAddress && computer.IpSeenUtc > e.LastSeenUtc))
            current.LastSeenUtc = computer.IpSeenUtc!.Value;
        return [.. entries.GroupBy(e => e.Address)
            .Select(g => new ComputerIpSighting { Id = g.Min(e => e.Id), ComputerId = computer.Id, Address = g.Key,
                FirstSeenUtc = g.Min(e => e.FirstSeenUtc), LastSeenUtc = g.Max(e => e.LastSeenUtc), Source = g.MaxBy(e => e.LastSeenUtc)!.Source })
            .OrderByDescending(e => e.LastSeenUtc).Take(ComputerIpSighting.Limit)];
    }
}
