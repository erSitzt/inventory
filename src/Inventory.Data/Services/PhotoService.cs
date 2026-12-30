using System.Security.Cryptography;
using Inventory.Core;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Inventory.Data.Services;

/// <summary>Worauf sich ein Foto bezieht: genau eines von beiden.</summary>
public readonly record struct PhotoTarget(int? DeviceId, int? ComputerId)
{
    public static PhotoTarget Device(int id) => new(id, null);
    public static PhotoTarget Computer(int id) => new(null, id);
    public bool Valid => DeviceId is null != ComputerId is null;
}

/// <summary>Ein Treffer der Auswahl „Auch zu sehen“.</summary>
public sealed record PhotoTargetChoice(PhotoTarget Target, string Name, string? Detail);

/// <summary>
/// Fotos von Geräten und Rechnern. Die Dateien liegen neben der Datenbank im Ordner "photos": in ihr würden sie jede tägliche
/// Sicherung um dieselben Bilder vergrößern.
/// </summary>
public sealed class PhotoService(IDbContextFactory<InventoryDbContext> dbFactory, string directory, IStringLocalizer<SharedResource>? localizer = null)
{
    /// <summary>Höchstgröße einer Datei beim Speichern; der Browser verkleinert vorher.</summary>
    public const int MaxBytes = 15 * 1024 * 1024;
    /// <summary>Lange Seite, auf die der Browser verkleinert: Aufkleber bleiben lesbar, die Datei bleibt bei 1 bis 3 MB.</summary>
    public const int MaxEdge = 3200;
    public const int ThumbnailEdge = 480;
    public const int MaxCaption = 500;

    private readonly IStringLocalizer<SharedResource> L = localizer ?? PassthroughLocalizer.Instance;
    /// <summary>Speichern und Löschen derselben Datei dürfen sich nicht überholen.</summary>
    private readonly SemaphoreSlim _files = new(1, 1);

    /// <summary>Speichert ein JPEG und ordnet es zu. Gibt es das Bild schon, kommen nur die Zuordnungen dazu.</summary>
    /// <param name="thumbnail">Verkleinerte Fassung für die Übersicht (JPEG); null = die Übersicht zeigt das ganze Bild.</param>
    /// <exception cref="InvalidDataException">Kein lesbares JPEG.</exception>
    public async Task<Photo> AddAsync(byte[] image, byte[]? thumbnail, IReadOnlyCollection<PhotoTarget> targets, string? originalName = null,
        DateTime? takenUtc = null, string? uploadedBy = null, CancellationToken ct = default)
    {
        if (image.Length > MaxBytes || thumbnail?.Length > MaxBytes)
            throw new InvalidDataException("The image is too large.");
        var (data, width, height) = JpegFile.Clean(image);
        var small = thumbnail is null ? null : JpegFile.Clean(thumbnail).Data;
        var hash = Convert.ToHexStringLower(SHA256.HashData(data));

        await _files.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            await CheckTargetsAsync(db, targets, ct);
            // Erst die Datei, dann der Eintrag: ein Eintrag ohne Bild wäre schlimmer als eine Datei ohne Eintrag.
            Directory.CreateDirectory(directory);
            await WriteAsync(ImagePath(hash)!, data, ct);
            if (small is not null)
                await WriteAsync(ThumbnailPath(hash)!, small, ct);
            var photo = await db.Photos.Include(p => p.Links).FirstOrDefaultAsync(p => p.Hash == hash, ct);
            if (photo is null)
            {
                photo = new Photo
                {
                    Hash = hash, Width = width, Height = height, Bytes = data.Length, OriginalName = Clip(originalName, 260),
                    TakenUtc = takenUtc, UploadedBy = Clip(uploadedBy, 200),
                };
                db.Photos.Add(photo);
            }
            AddLinks(photo, targets);
            await db.SaveChangesAsync(ct);
            return photo;
        }
        finally
        {
            _files.Release();
        }
    }

    /// <summary>Fotos eines Geräts, auch die des Rechners, der es ist; neueste zuerst.</summary>
    public async Task<List<Photo>> ForDeviceAsync(int deviceId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computer = await db.NetworkDevices.Where(d => d.Id == deviceId).Select(d => d.ComputerId).FirstOrDefaultAsync(ct);
        return await Load(db).Where(p => p.Links.Any(l => l.NetworkDeviceId == deviceId || (computer != null && l.ComputerId == computer)))
            .OrderByDescending(p => p.UploadedUtc).ThenByDescending(p => p.Id).ToListAsync(ct);
    }

    /// <summary>Fotos eines Rechners, auch die der Geräte des Gerätescans, die er ist; neueste zuerst.</summary>
    public async Task<List<Photo>> ForComputerAsync(int computerId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Load(db).Where(p => p.Links.Any(l => l.ComputerId == computerId || (l.NetworkDevice != null && l.NetworkDevice.ComputerId == computerId)))
            .OrderByDescending(p => p.UploadedUtc).ThenByDescending(p => p.Id).ToListAsync(ct);
    }

    /// <summary>Der Foto-Eingang: Fotos ohne Gerät, auch die gelöschter Geräte, in der Reihenfolge der Aufnahme.</summary>
    public async Task<List<Photo>> InboxAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Photos.AsNoTracking().Where(p => p.Links.Count == 0).OrderBy(p => p.TakenUtc ?? p.UploadedUtc).ThenBy(p => p.Id).ToListAsync(ct);
    }

    /// <summary>Die genannten Fotos, soweit sie einem Gerät zugeordnet sind, neueste zuerst.</summary>
    public async Task<List<Photo>> AssignedAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
            return [];
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Load(db).Where(p => ids.Contains(p.Id) && p.Links.Count > 0).OrderByDescending(p => p.Id).ToListAsync(ct);
    }

    /// <summary>Alle Geräte und Rechner mit den Merkmalen, an denen sich ein Aufkleber erkennen lässt.</summary>
    public async Task<PhotoTargetIndex> TargetIndexAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Nur die nötigen Spalten: Ein Rechner trägt sonst sein ganzes Inventar mit.
        var computers = await db.Computers.AsNoTracking().Select(c => new Computer
        {
            Id = c.Id, Name = c.Name, Model = c.Model, SerialNumber = c.SerialNumber, InventoryNumber = c.InventoryNumber, IpAddress = c.IpAddress, IpSeenUtc = c.IpSeenUtc,
            WakeMac = c.WakeMac,
            NetworkAdapters = c.NetworkAdapters.Select(a => new ComputerNetworkAdapter { Name = a.Name, MacAddress = a.MacAddress }).ToList(),
        }).AsSplitQuery().ToListAsync(ct);
        var devices = await db.NetworkDevices.AsNoTracking().Select(d => new NetworkDevice
        {
            Id = d.Id, IpAddress = d.IpAddress, MacAddress = d.MacAddress, Name = d.Name, DiscoveredName = d.DiscoveredName, SerialNumber = d.SerialNumber,
            InventoryNumber = d.InventoryNumber, ComputerId = d.ComputerId, InterfaceAddresses = d.InterfaceAddresses,
        }).ToListAsync(ct);
        return new PhotoTargetIndex(computers, devices, DateTime.UtcNow);
    }

    public async Task<Photo?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Load(db).FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public async Task SetCaptionAsync(int id, string? caption, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var photo = await db.Photos.FindAsync([id], ct) ?? throw new KeyNotFoundException(L["This photo does not exist (anymore)."]);
        photo.Caption = Clip(caption, MaxCaption);
        await db.SaveChangesAsync(ct);
    }

    public async Task LinkAsync(int id, PhotoTarget target, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await CheckTargetsAsync(db, [target], ct);
        var photo = await db.Photos.Include(p => p.Links).FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new KeyNotFoundException(L["This photo does not exist (anymore)."]);
        AddLinks(photo, [target]);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Nimmt eine Zuordnung weg; das Foto selbst bleibt. Nach der letzten steht es wieder im Foto-Eingang (<see cref="InboxAsync"/>).
    /// false = nichts entfernt.
    /// </summary>
    public async Task<bool> UnlinkAsync(int id, PhotoTarget target, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PhotoLinks.Where(l => l.PhotoId == id && l.NetworkDeviceId == target.DeviceId && l.ComputerId == target.ComputerId)
            .ExecuteDeleteAsync(ct) > 0;
    }

    /// <summary>Stellt ein Foto für die Auswertung an, auch noch einmal.</summary>
    public async Task QueueReadingAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Photos.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ReadState, PhotoReadState.Waiting).SetProperty(p => p.ReadError, (string?)null), ct);
    }

    /// <summary>Stellt alle Fotos an, die noch kein Ergebnis haben, auch die gescheiterten; gibt ihre Zahl zurück.</summary>
    public async Task<int> QueueUnreadAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Photos.Where(p => p.ReadState == PhotoReadState.None || p.ReadState == PhotoReadState.Failed)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ReadState, PhotoReadState.Waiting).SetProperty(p => p.ReadError, (string?)null), ct);
    }

    /// <summary>Fotos ohne Ergebnis und Fotos in der Warteschlange.</summary>
    public async Task<(int Unread, int Waiting)> CountUnreadAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await db.Photos.CountAsync(p => p.ReadState == PhotoReadState.None || p.ReadState == PhotoReadState.Failed, ct),
            await db.Photos.CountAsync(p => p.ReadState == PhotoReadState.Waiting, ct));
    }

    /// <summary>Das Foto, das am längsten auf die Auswertung wartet.</summary>
    public async Task<Photo?> NextWaitingAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Photos.AsNoTracking().Where(p => p.ReadState == PhotoReadState.Waiting).OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>Legt das Ergebnis ab: entweder das Abgelesene oder den Grund, warum es keines gibt.</summary>
    public async Task SaveReadingAsync(int id, PhotoReading? reading, string? error, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Inzwischen gelöscht: dann trifft das keinen Eintrag.
        if (await db.Photos.FindAsync([id], ct) is not { } photo)
            return;
        photo.ReadUtc = DateTime.UtcNow;
        photo.ReadState = reading is null ? PhotoReadState.Failed : PhotoReadState.Done;
        photo.ReadError = Clip(error, 1000);
        if (reading is not null)
            (photo.ReadResult, photo.HintsHidden) = (reading.ToJson(), false);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Speichert von Hand gesetzte Rahmen, einen je gelesenem Gerät (null = keiner).</summary>
    /// <param name="shown">Das Foto, wie es angezeigt war.</param>
    /// <returns>false, wenn es inzwischen neu gelesen oder geändert wurde: Dann gehören die Rahmen zu anderen Geräten.</returns>
    public async Task<bool> SetBoxesAsync(Photo shown, IReadOnlyList<PhotoBox?> boxes, CancellationToken ct = default)
    {
        if (PhotoFindings.Reading(shown) is not { } reading || reading.Devices.Count != boxes.Count || boxes.Any(b => b is { Valid: false }))
            throw new ArgumentException("One valid frame or none per device is needed.", nameof(boxes));
        var changed = new PhotoReading([.. reading.Devices.Select((d, i) => d with { Box = boxes[i] })]).ToJson();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Photos.Where(p => p.Id == shown.Id && p.ReadState == PhotoReadState.Done && p.ReadResult == shown.ReadResult)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ReadResult, changed), ct) > 0;
    }

    public async Task HideHintsAsync(int id, bool hidden, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Photos.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.HintsHidden, hidden), ct);
    }

    /// <summary>Löscht das Foto mit seinen Dateien, bei allen Geräten.</summary>
    /// <param name="id">Das Foto.</param>
    /// <param name="onlyUnassigned">Nur, wenn es zu keinem Gerät gehört; geprüft im selben Befehl, damit keine Zuordnung dazwischenkommt.</param>
    /// <param name="ct">Bricht ab.</param>
    /// <returns>false = nicht gelöscht, weil es zugeordnet ist oder nicht mehr besteht.</returns>
    public async Task<bool> DeleteAsync(int id, bool onlyUnassigned = false, CancellationToken ct = default)
    {
        await _files.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var hash = await db.Photos.Where(p => p.Id == id).Select(p => p.Hash).FirstOrDefaultAsync(ct);
            if (hash is null || await db.Photos.Where(p => p.Id == id && (!onlyUnassigned || p.Links.Count == 0)).ExecuteDeleteAsync(ct) == 0)
                return false;
            foreach (var path in new[] { ImagePath(hash), ThumbnailPath(hash) }.OfType<string>())
                File.Delete(path);
            return true;
        }
        finally
        {
            _files.Release();
        }
    }

    /// <summary>Pfad der Bilddatei; ohne Vorschaubild auch für <paramref name="thumbnail"/> das ganze Bild, null = Datei fehlt.</summary>
    public async Task<string?> FileAsync(int id, bool thumbnail, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Photos.Where(p => p.Id == id).Select(p => p.Hash).FirstOrDefaultAsync(ct) is not { } hash)
            return null;
        if (thumbnail && File.Exists(ThumbnailPath(hash)))
            return ThumbnailPath(hash);
        return File.Exists(ImagePath(hash)) ? ImagePath(hash) : null;
    }

    /// <summary>Geräte und Rechner zu einer Eingabe (Name, Adresse, Serien- oder Inventarnummer), für die Zuordnung.</summary>
    public async Task<List<PhotoTargetChoice>> FindTargetsAsync(string? text, int limit = 15, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];
        var like = $"%{text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var computers = await db.Computers.AsNoTracking()
            .Where(c => EF.Functions.Like(c.Name, like, "\\") || EF.Functions.Like(c.SerialNumber!, like, "\\") || EF.Functions.Like(c.InventoryNumber!, like, "\\"))
            .OrderBy(c => c.Name).Take(limit).Select(c => new { c.Id, c.Name, c.Model }).ToListAsync(ct);
        // Ein Gerät, das ein Rechner der Liste ist, steht dort schon.
        var devices = await db.NetworkDevices.AsNoTracking().Where(d => d.ComputerId == null)
            .Where(d => EF.Functions.Like(d.Name!, like, "\\") || EF.Functions.Like(d.DiscoveredName!, like, "\\") || EF.Functions.Like(d.IpAddress, like, "\\")
                || EF.Functions.Like(d.SerialNumber!, like, "\\") || EF.Functions.Like(d.InventoryNumber!, like, "\\"))
            .OrderBy(d => d.Name ?? d.DiscoveredName ?? d.IpAddress).Take(limit).ToListAsync(ct);
        return [.. computers.Select(c => new PhotoTargetChoice(PhotoTarget.Computer(c.Id), c.Name, c.Model))
            .Concat(devices.Select(d => new PhotoTargetChoice(PhotoTarget.Device(d.Id), d.DisplayName, d.IpAddress)))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Take(limit)];
    }

    /// <summary>
    /// Die Rechner, die ein Foto zeigt, auch über ihren Eintrag in der Geräteliste: Wer es ändert, muss auf allen handeln dürfen,
    /// denn das Foto steht auch bei ihnen.
    /// </summary>
    public static HashSet<int> ComputersOf(Photo photo) => [.. photo.Links.Select(l => l.ComputerId ?? l.NetworkDevice?.ComputerId).OfType<int>()];

    /// <summary>Die Rechner hinter den Zielen, nach dem jetzigen Stand; Geräte, die keiner sind, fehlen.</summary>
    public async Task<Dictionary<PhotoTarget, int>> ComputersOfAsync(IEnumerable<PhotoTarget> targets, CancellationToken ct = default)
    {
        var all = targets.Distinct().ToList();
        var devices = all.Select(t => t.DeviceId).OfType<int>().Distinct().ToList();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var behind = devices.Count == 0 ? [] : await db.NetworkDevices.Where(d => devices.Contains(d.Id) && d.ComputerId != null).ToDictionaryAsync(d => d.Id, d => d.ComputerId!.Value, ct);
        return all.Select(t => (Target: t, Computer: t.DeviceId is { } device ? behind.TryGetValue(device, out var id) ? id : null : t.ComputerId))
            .Where(t => t.Computer is not null).ToDictionary(t => t.Target, t => t.Computer!.Value);
    }

    /// <summary>Der Rechner hinter einem Ziel; null = ein Gerät, das keiner ist.</summary>
    public async Task<int?> ComputerOfAsync(PhotoTarget target, CancellationToken ct = default)
    {
        if (target.DeviceId is not { } device)
            return target.ComputerId;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.NetworkDevices.Where(d => d.Id == device).Select(d => d.ComputerId).FirstOrDefaultAsync(ct);
    }

    private static IQueryable<Photo> Load(InventoryDbContext db) => db.Photos.AsNoTracking().AsSplitQuery()
        .Include(p => p.Links).ThenInclude(l => l.NetworkDevice!.Computer!.NetworkAdapters).Include(p => p.Links).ThenInclude(l => l.Computer!.NetworkAdapters);

    /// <summary>Eine Zuordnung mit dem jetzigen Stand ihres Geräts; null, wenn es sie nicht mehr gibt.</summary>
    public async Task<PhotoLink?> CurrentLinkAsync(int linkId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PhotoLinks.AsNoTracking().Include(l => l.NetworkDevice!.Computer).Include(l => l.Computer).FirstOrDefaultAsync(l => l.Id == linkId, ct);
    }

    private async Task CheckTargetsAsync(InventoryDbContext db, IReadOnlyCollection<PhotoTarget> targets, CancellationToken ct)
    {
        foreach (var target in targets)
        {
            if (!target.Valid)
                throw new ArgumentException("A photo shows either a device or a computer.", nameof(targets));
            if (target.DeviceId is { } device && !await db.NetworkDevices.AnyAsync(d => d.Id == device, ct))
                throw new KeyNotFoundException(L["Device {0} not found", device]);
            if (target.ComputerId is { } computer && !await db.Computers.AnyAsync(c => c.Id == computer, ct))
                throw new KeyNotFoundException(L["Computer {0} not found", computer]);
        }
    }

    private static void AddLinks(Photo photo, IEnumerable<PhotoTarget> targets)
    {
        foreach (var target in targets.Distinct())
            if (!photo.Links.Any(l => l.NetworkDeviceId == target.DeviceId && l.ComputerId == target.ComputerId))
            {
                photo.Links.Add(new PhotoLink { NetworkDeviceId = target.DeviceId, ComputerId = target.ComputerId });
                // Zu einem weiteren Gerät kann es neue Hinweise geben.
                photo.HintsHidden = false;
            }
    }

    private string? ImagePath(string hash) => Photo.FileName(hash) is { } name ? Path.Combine(directory, name) : null;
    private string? ThumbnailPath(string hash) => Photo.FileName(hash, thumbnail: true) is { } name ? Path.Combine(directory, name) : null;

    private static async Task WriteAsync(string path, byte[] data, CancellationToken ct)
    {
        if (File.Exists(path))
            return;
        var partial = path + ".tmp";
        await File.WriteAllBytesAsync(partial, data, ct);
        File.Move(partial, path, overwrite: true);
    }

    private static string? Clip(string? text, int length) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var t && t.Length > length ? t[..length] : text.Trim();
}
