using System.IO.Compression;
using System.Text;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Fotos an Geräten und Rechnern: Prüfung der Dateien, Zuordnung, Löschen und Export.</summary>
public sealed class PhotoTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "inventory-photos-" + Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_root, "photos");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>Der kleinste Aufbau, den ein JPEG hat: SOF mit Größe, SOS und Bilddaten; <paramref name="seed"/> macht den Inhalt verschieden.</summary>
    internal static byte[] Jpeg(int width = 40, int height = 30, byte seed = 1, params (byte Marker, byte[] Data)[] segments)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        void Segment(byte marker, byte[] data) => bytes.AddRange([0xFF, marker, (byte)((data.Length + 2) >> 8), (byte)(data.Length + 2), .. data]);
        foreach (var (marker, data) in segments)
            Segment(marker, data);
        Segment(0xC0, [8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0]);
        Segment(0xDA, [1, 1, 0, 0, 63, 0]);
        bytes.AddRange([seed, 0x22, 0xFF, 0x00, 0x33, 0xFF, 0xD9]);
        return [.. bytes];
    }

    private static async Task<(int Switch, int Printer, int Server)> SeedAsync(TestDb factory)
    {
        await using var db = factory.CreateDbContext();
        var server = new Computer { Name = "SRV-01", InventoryNumber = "INV-4711" };
        db.Computers.Add(server);
        await db.SaveChangesAsync();
        var sw = new NetworkDevice { IpAddress = "10.0.0.2", Name = "sw-core", SerialNumber = "CN12ABC" };
        var printer = new NetworkDevice { IpAddress = "10.0.0.3", Name = "printer" };
        db.NetworkDevices.AddRange(sw, printer, new NetworkDevice { IpAddress = "10.0.0.4", ComputerId = server.Id });
        await db.SaveChangesAsync();
        return (sw.Id, printer.Id, server.Id);
    }

    [Fact]
    public void Cleaning_removes_location_and_comments_but_keeps_image_and_color_profile()
    {
        var gps = Encoding.ASCII.GetBytes("Exif\0\0GPS 52.37 9.73");
        var profile = Encoding.ASCII.GetBytes("ICC_PROFILE\0");
        var source = Jpeg(640, 480, 7, (0xE1, gps), (0xE2, profile), (0xED, [1, 2]), (0xFE, "secret"u8.ToArray()));

        var (data, width, height) = JpegFile.Clean([.. source, .. "trailing video"u8]);

        Assert.Equal((640, 480), (width, height));
        Assert.Equal(Jpeg(640, 480, 7, (0xE2, profile)), data);
    }

    public static TheoryData<byte[]> Broken => new()
    {
        Array.Empty<byte>(),
        "<svg onload=alert(1)>"u8.ToArray(),
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A },
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0xFF, 0 },
        Jpeg()[..^9],
        Jpeg(0, 30),
        Jpeg(60000, 60000),
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task Anything_but_a_complete_jpeg_is_refused_and_leaves_no_file(byte[] data)
    {
        using var db = new TestDb();
        var (sw, _, _) = await SeedAsync(db);
        await Assert.ThrowsAsync<InvalidDataException>(() => new PhotoService(db, Folder).AddAsync(data, null, [PhotoTarget.Device(sw)]));
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task One_photo_shows_several_devices_and_the_same_image_is_stored_once()
    {
        using var db = new TestDb();
        var (sw, printer, server) = await SeedAsync(db);
        var photos = new PhotoService(db, Folder);

        var first = await photos.AddAsync(Jpeg(), Jpeg(8, 6), [PhotoTarget.Device(sw)], "rack.jpg", uploadedBy: "anna");
        var again = await photos.AddAsync(Jpeg(), Jpeg(8, 6), [PhotoTarget.Device(sw), PhotoTarget.Computer(server)], "copy.jpg");
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(2, Directory.GetFiles(Folder).Length);

        await photos.LinkAsync(first.Id, PhotoTarget.Device(printer));
        await photos.LinkAsync(first.Id, PhotoTarget.Device(printer));
        var stored = Assert.Single(await photos.ForDeviceAsync(printer));
        Assert.Equal(("rack.jpg", "anna", 3), (stored.OriginalName, stored.UploadedBy, stored.Links.Count));

        await photos.UnlinkAsync(first.Id, PhotoTarget.Device(printer));
        Assert.Empty(await photos.ForDeviceAsync(printer));
        Assert.Single(await photos.ForDeviceAsync(sw));
    }

    [Fact]
    public async Task A_computer_and_its_entry_in_the_device_list_show_the_same_photos()
    {
        using var db = new TestDb();
        var (_, _, server) = await SeedAsync(db);
        int device;
        await using (var context = db.CreateDbContext())
            device = await context.NetworkDevices.Where(d => d.ComputerId == server).Select(d => d.Id).SingleAsync();
        var photos = new PhotoService(db, Folder);
        await photos.AddAsync(Jpeg(seed: 1), null, [PhotoTarget.Computer(server)]);
        await photos.AddAsync(Jpeg(seed: 2), null, [PhotoTarget.Device(device)]);

        Assert.Equal(2, (await photos.ForComputerAsync(server)).Count);
        Assert.Equal(2, (await photos.ForDeviceAsync(device)).Count);
    }

    [Fact]
    public async Task The_operator_area_covers_the_computer_behind_a_device()
    {
        using var db = new TestDb();
        var (sw, _, server) = await SeedAsync(db);
        int device;
        await using (var context = db.CreateDbContext())
            device = await context.NetworkDevices.Where(d => d.ComputerId == server).Select(d => d.Id).SingleAsync();
        var photos = new PhotoService(db, Folder);
        Assert.Equal(server, await photos.ComputerOfAsync(PhotoTarget.Device(device)));
        Assert.Equal(server, await photos.ComputerOfAsync(PhotoTarget.Computer(server)));
        Assert.Null(await photos.ComputerOfAsync(PhotoTarget.Device(sw)));

        var photo = await photos.AddAsync(Jpeg(), null, [PhotoTarget.Device(sw), PhotoTarget.Device(device)]);
        Assert.Equal([server], PhotoService.ComputersOf((await photos.GetAsync(photo.Id))!));
    }

    [Fact]
    public async Task An_export_counts_photos_without_their_image()
    {
        Directory.CreateDirectory(_root);
        using var db = new TestDb();
        var (sw, _, _) = await SeedAsync(db);
        var photos = new PhotoService(db, Folder);
        await photos.AddAsync(Jpeg(seed: 1), null, [PhotoTarget.Device(sw)]);
        var lost = await photos.AddAsync(Jpeg(seed: 2), null, [PhotoTarget.Device(sw)]);
        File.Delete((await photos.FileAsync(lost.Id, thumbnail: false))!);

        var (_, manifest) = await new DataTransferService(db, new PrefixProtector("s:"), _root, TimeProvider.System, "A").ExportAsync("correct horse", includePackages: false, "1.0");
        Assert.Equal(1, manifest.MissingPhotos);
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("../aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task A_forged_hash_never_leads_out_of_the_folder(string hash)
    {
        using var db = new TestDb();
        Directory.CreateDirectory(Folder);
        var foreign = Path.GetFullPath(Path.Combine(Folder, hash + ".jpg"));
        await File.WriteAllTextAsync(foreign, "secret");
        int id;
        await using (var context = db.CreateDbContext())
        {
            var photo = new Photo { Hash = hash };
            context.Photos.Add(photo);
            await context.SaveChangesAsync();
            id = photo.Id;
        }
        var photos = new PhotoService(db, Folder);

        Assert.Null(await photos.FileAsync(id, thumbnail: false));
        Assert.Null(await photos.FileAsync(id, thumbnail: true));
        var transfer = new DataTransferService(db, new PrefixProtector("s:"), _root, TimeProvider.System, "A");
        var (export, manifest) = await transfer.ExportAsync("correct horse", includePackages: false, "1.0");
        Assert.Equal(1, manifest.MissingPhotos);
        using (var zip = ZipFile.OpenRead(transfer.ExportFile(export)!))
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("photos/"));
        await photos.DeleteAsync(id);
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public async Task Without_its_last_assignment_a_photo_is_in_the_inbox_again()
    {
        using var db = new TestDb();
        var (sw, printer, _) = await SeedAsync(db);
        var photos = new PhotoService(db, Folder);
        var photo = await photos.AddAsync(Jpeg(), null, [PhotoTarget.Device(sw), PhotoTarget.Device(printer)]);

        Assert.True(await photos.UnlinkAsync(photo.Id, PhotoTarget.Device(sw)));
        Assert.Empty(await photos.InboxAsync());
        // Solange es zu einem Gerät gehört, löscht der Eingang es nicht.
        Assert.False(await photos.DeleteAsync(photo.Id, onlyUnassigned: true));
        Assert.True(await photos.UnlinkAsync(photo.Id, PhotoTarget.Device(printer)));

        Assert.False(await photos.UnlinkAsync(photo.Id, PhotoTarget.Device(printer)));
        Assert.Equal(photo.Id, Assert.Single(await photos.InboxAsync()).Id);
        Assert.Empty(await photos.ForDeviceAsync(printer));
        Assert.True(File.Exists(await photos.FileAsync(photo.Id, thumbnail: false)));

        Assert.True(await photos.DeleteAsync(photo.Id, onlyUnassigned: true));
        Assert.Empty(await photos.InboxAsync());
        Assert.False(await photos.DeleteAsync(photo.Id));
    }

    [Fact]
    public async Task Deleting_a_device_keeps_the_photo_and_deleting_the_photo_removes_its_files()
    {
        using var db = new TestDb();
        var (sw, printer, _) = await SeedAsync(db);
        var photos = new PhotoService(db, Folder);
        var photo = await photos.AddAsync(Jpeg(), Jpeg(8, 6), [PhotoTarget.Device(sw), PhotoTarget.Device(printer)]);

        await new DeviceService(db, new SimulatedDeviceProbe(), new PrefixProtector("x:")).DeleteAsync(sw);
        Assert.Equal(printer, Assert.Single((await photos.GetAsync(photo.Id))!.Links).NetworkDeviceId);
        Assert.EndsWith(".thumb.jpg", await photos.FileAsync(photo.Id, thumbnail: true));

        await photos.DeleteAsync(photo.Id);
        Assert.Null(await photos.GetAsync(photo.Id));
        Assert.Empty(Directory.GetFiles(Folder));
        Assert.Null(await photos.FileAsync(photo.Id, thumbnail: false));
    }

    [Fact]
    public async Task Targets_are_checked_and_found_by_name_address_serial_and_inventory_number()
    {
        using var db = new TestDb();
        var (sw, _, server) = await SeedAsync(db);
        var photos = new PhotoService(db, Folder);
        await Assert.ThrowsAsync<ArgumentException>(() => photos.AddAsync(Jpeg(), null, [new PhotoTarget(sw, server)]));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => photos.AddAsync(Jpeg(), null, [PhotoTarget.Device(9999)]));

        Assert.Equal(PhotoTarget.Device(sw), Assert.Single(await photos.FindTargetsAsync("n12ab")).Target);
        Assert.Equal(PhotoTarget.Device(sw), Assert.Single(await photos.FindTargetsAsync("10.0.0.2")).Target);
        Assert.Equal(PhotoTarget.Computer(server), Assert.Single(await photos.FindTargetsAsync("4711")).Target);
        // Der Server steht als Rechner in der Auswahl, nicht noch einmal als Gerät; Platzhalter sind normale Zeichen.
        Assert.Empty(await photos.FindTargetsAsync("10.0.0.4"));
        Assert.Empty(await photos.FindTargetsAsync("%"));
    }

    [Fact]
    public async Task Export_and_import_carry_the_photos_and_keep_the_previous_ones()
    {
        var (sourceFolder, targetFolder) = (Path.Combine(_root, "source"), Path.Combine(_root, "target"));
        Directory.CreateDirectory(sourceFolder);
        Directory.CreateDirectory(Path.Combine(targetFolder, "photos"));
        await File.WriteAllTextAsync(Path.Combine(targetFolder, "photos", "old.jpg"), "old");
        using var source = new TestDb();
        var (sw, _, _) = await SeedAsync(source);
        var photo = await new PhotoService(source, Path.Combine(sourceFolder, "photos")).AddAsync(Jpeg(), Jpeg(8, 6), [PhotoTarget.Device(sw)]);
        await File.WriteAllTextAsync(Path.Combine(sourceFolder, "photos", "stray.tmp"), "x");
        await new SettingsService(source).SetAsync(SettingKeys.PhotoReadingApiKey, "s:secret");

        var exporter = new DataTransferService(source, new PrefixProtector("s:"), sourceFolder, TimeProvider.System, "A");
        var (id, _) = await exporter.ExportAsync("correct horse", includePackages: false, "1.0");
        using (var zip = ZipFile.OpenRead(exporter.ExportFile(id)!))
            Assert.Equal([$"photos/{photo.Hash}.jpg", $"photos/{photo.Hash}.thumb.jpg"], zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith("photos/")).Order());

        using var target = new TestDb();
        var importer = new DataTransferService(target, new PrefixProtector("t:"), targetFolder, TimeProvider.System, "B");
        await importer.StageImportAsync(exporter.ExportFile(id)!, "correct horse", new AuditEntry { User = "admin", Action = "Data imported" });
        var previous = DataTransferService.ApplyPendingImport(targetFolder, DateTime.Now)!;

        Assert.Equal(2, Directory.GetFiles(Path.Combine(targetFolder, "photos")).Length);
        Assert.True(File.Exists(Path.Combine(previous, "photos", "old.jpg")));
        // Der Schlüssel des KI-Endpunkts für Fotos kommt mit, neu verschlüsselt für diesen Server.
        await using var imported = new SqliteConnection($"Data Source={Path.Combine(targetFolder, "inventory.db")};Pooling=False");
        await imported.OpenAsync();
        await using var query = imported.CreateCommand();
        query.CommandText = "SELECT Value FROM Settings WHERE Key = 'PhotoReading.ApiKey'";
        Assert.Equal("t:secret", await query.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData("photos/../../evil.jpg")]
    [InlineData("photos/evil.exe")]
    public async Task An_export_with_a_foreign_photo_name_is_refused(string name)
    {
        Directory.CreateDirectory(_root);
        using var db = new TestDb();
        var transfer = new DataTransferService(db, new PrefixProtector("s:"), _root, TimeProvider.System, "A");
        var (id, _) = await transfer.ExportAsync("correct horse", includePackages: false, "1.0");
        using (var zip = ZipFile.Open(transfer.ExportFile(id)!, ZipArchiveMode.Update))
        await using (var entry = zip.CreateEntry(name).Open())
            entry.WriteByte(1);

        await Assert.ThrowsAsync<TransferException>(() => transfer.StageImportAsync(transfer.ExportFile(id)!, "correct horse", new AuditEntry { User = "a", Action = "b" }));
        Assert.Null(transfer.PendingImport);
    }

    private sealed class PrefixProtector(string prefix) : Inventory.Core.Abstractions.ISecretProtector
    {
        public string Protect(string plaintext) => prefix + plaintext;
        public string Unprotect(string protectedText) => protectedText[prefix.Length..];
    }

    [Fact]
    public async Task The_inventory_number_of_a_device_can_be_set_and_cleared()
    {
        using var db = new TestDb();
        var (sw, _, _) = await SeedAsync(db);
        var devices = new DeviceService(db, new SimulatedDeviceProbe(), new PrefixProtector("x:"));
        await devices.SetInventoryNumberAsync(sw, "  INV-0815 ");
        Assert.Equal("INV-0815", (await devices.GetAsync(sw))!.InventoryNumber);
        Assert.Contains("INV-0815", await devices.CsvAsync(k => k.ToString()));
        await devices.SetInventoryNumberAsync(sw, " ");
        Assert.Null((await devices.GetAsync(sw))!.InventoryNumber);
        await Assert.ThrowsAsync<ArgumentException>(() => devices.SetInventoryNumberAsync(sw, new string('x', DeviceService.MaxFact + 1)));
    }
}
