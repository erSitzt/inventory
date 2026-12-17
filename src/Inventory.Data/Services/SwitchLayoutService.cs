using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Data.Services;

/// <summary>Eine eigene Vorlage mit ihrem Stand.</summary>
/// <param name="Layout">Die gelesene Vorlage; null, wenn sie sich nicht mehr lesen lässt (dann steht in <paramref name="Error"/> warum).</param>
public sealed record OwnLayoutInfo(int Id, string Json, SwitchLayout? Layout, string? Error, DateTime ChangedUtc, string? ChangedBy);

/// <summary>
/// Die eigenen Port-Vorlagen der Switches (<see cref="OwnSwitchLayout"/>): lesen, prüfen, speichern, löschen. Sie gelten vor den
/// mitgelieferten (<see cref="SwitchLayouts.Combine"/>).
/// </summary>
public sealed class SwitchLayoutService(IDbContextFactory<InventoryDbContext> dbFactory)
{
    /// <summary>Höchstlänge einer Vorlage als JSON; die größte mitgelieferte hat rund 1,5 KB.</summary>
    public const int MaxJson = 64 * 1024;

    /// <summary>Serialisiert Speichern und Löschen: die Prüfung auf doppelte Modelle und das Schreiben gehören zusammen.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<IReadOnlyList<OwnLayoutInfo>> OwnAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.OwnSwitchLayouts.AsNoTracking().OrderBy(l => l.Id).ToListAsync(ct);
        return [.. rows.Select(Info)];
    }

    public async Task<OwnLayoutInfo?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.OwnSwitchLayouts.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct) is { } row ? Info(row) : null;
    }

    private static OwnLayoutInfo Info(OwnSwitchLayout row)
    {
        try
        {
            return new OwnLayoutInfo(row.Id, row.Json, SwitchLayouts.WithId(SwitchLayouts.Parse(row.Json, $"#{row.Id}"), row.Id), null, row.ChangedUtc, row.ChangedBy);
        }
        catch (InvalidDataException ex)
        {
            return new OwnLayoutInfo(row.Id, row.Json, null, ex.Message, row.ChangedUtc, row.ChangedBy);
        }
    }

    /// <summary>Die eigenen Vorlagen vor den mitgelieferten, so wie die Karte sie anwendet.</summary>
    public async Task<IReadOnlyList<SwitchLayout>> CombinedAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await CombinedAsync(db, ct);
    }

    internal static async Task<IReadOnlyList<SwitchLayout>> CombinedAsync(InventoryDbContext db, CancellationToken ct)
    {
        var rows = await db.OwnSwitchLayouts.AsNoTracking().OrderBy(l => l.Id).ToListAsync(ct);
        return SwitchLayouts.Combine([.. rows.Select(Parse).OfType<SwitchLayout>()]);
    }

    /// <summary>Prüft und speichert eine Vorlage; ohne <paramref name="id"/> als neue.</summary>
    /// <returns>Die gespeicherte Vorlage mit ihrer Id.</returns>
    /// <exception cref="InvalidDataException">Die Vorlage ist ungültig, oder ein Modell steht schon in einer anderen eigenen.</exception>
    /// <exception cref="KeyNotFoundException">Eine Vorlage mit dieser Id gibt es nicht (mehr).</exception>
    public async Task<SwitchLayout> SaveAsync(int? id, string json, string? user, CancellationToken ct = default)
    {
        if (json.Length > MaxJson)
            throw new InvalidDataException($"The layout is longer than {MaxJson / 1024} KB.");
        var parsed = SwitchLayouts.Parse(json);
        await Gate.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var rows = await db.OwnSwitchLayouts.ToListAsync(ct);
            if (id is { } wanted && rows.All(r => r.Id != wanted))
                throw new KeyNotFoundException($"Layout {wanted} not found.");
            var others = rows.Where(r => r.Id != id).Select(Parse).OfType<SwitchLayout>().ToList();
            if (SwitchLayouts.Conflicts(parsed, others) is { Count: > 0 } twice)
                throw new InvalidDataException($"Already in another own layout: {string.Join(", ", twice)}.");
            // Gespeichert wird die einheitliche Form: so sieht der Export immer gleich aus.
            var text = SwitchLayouts.ToJson(parsed);
            OwnSwitchLayout row;
            if (id is { } existing)
            {
                row = rows.First(r => r.Id == existing);
                row.Json = text;
                row.ChangedUtc = DateTime.UtcNow;
                row.ChangedBy = user;
            }
            else
            {
                row = new OwnSwitchLayout { Json = text, ChangedBy = user };
                db.OwnSwitchLayouts.Add(row);
            }
            await db.SaveChangesAsync(ct);
            return SwitchLayouts.WithId(parsed, row.Id);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <returns>Die gelöschte Vorlage; null, wenn es sie nicht gab.</returns>
    public async Task<SwitchLayout?> DeleteAsync(int id, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            if (await db.OwnSwitchLayouts.FindAsync([id], ct) is not { } row)
                return null;
            db.OwnSwitchLayouts.Remove(row);
            await db.SaveChangesAsync(ct);
            return Parse(row);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Eine gespeicherte Vorlage; eine, die sich nicht mehr lesen lässt (älteres Format), fällt weg, statt die Karte aufzuhalten.</summary>
    private static SwitchLayout? Parse(OwnSwitchLayout row) => Info(row).Layout;
}
