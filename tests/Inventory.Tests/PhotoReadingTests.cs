using Inventory.Core;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Server.Chat;
using Inventory.Server.Photos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace Inventory.Tests;

/// <summary>Auslesen der Fotos durch die KI: Antwort verstehen, zuordnen, vergleichen, übernehmen.</summary>
public sealed class PhotoReadingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "inventory-reading-" + Guid.NewGuid().ToString("N"));
    private readonly TestDb _db = new();
    private readonly FakeModel _model = new();

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private PhotoService Photos => new(_db, Path.Combine(_root, "photos"));
    private SettingsService Settings => new(_db);
    private ChatSettingsStore Chat => new(Settings, new Protector());
    private PhotoReadingStore Store => new(Settings, new Protector(), Chat);
    private PhotoReader Reader() => new(Photos, Store, _model, new DeviceService(_db, new SimulatedDeviceProbe(), new Protector()),
        new ComputerService(_db, new SimulatedHostProbe()), PassthroughLocalizer.Instance, NullLogger<PhotoReader>.Instance);

    private const string OneDevice = """{"devices":[{"manufacturer":"Example","model":"EX-48","serialNumber":"CN 12-ABC","inventoryNumber":"INV-7","ipAddresses":["10.0.0.2"]}]}""";

    private Task EnableAsync(string? endpoint = "http://ai.example/v1", string? model = "vision", string? key = null) =>
        Store.SaveAsync(new PhotoReadingSettings(true, endpoint, model, false), key);

    private async Task<int> DeviceAsync(Action<NetworkDevice>? change = null, string ip = "10.0.0.2")
    {
        await using var db = _db.CreateDbContext();
        var device = new NetworkDevice { IpAddress = ip };
        change?.Invoke(device);
        db.NetworkDevices.Add(device);
        await db.SaveChangesAsync();
        return device.Id;
    }

    private static PhotoLink Link(NetworkDevice device) => new() { NetworkDevice = device };
    private static Photo Read(PhotoReading reading, params PhotoLink[] links) =>
        new() { Hash = "x", ReadState = PhotoReadState.Done, ReadResult = reading.ToJson(), Links = [.. links] };

    [Theory]
    [InlineData(OneDevice)]
    [InlineData("Here is the result:\n```json\n" + OneDevice + "\n```")]
    public void The_answer_is_read_with_text_around_it(string answer)
    {
        var label = Assert.Single(PhotoReading.Parse(answer).Devices);
        Assert.Equal(("EX-48", "CN 12-ABC", "INV-7"), (label.Model, label.SerialNumber, label.InventoryNumber));
        Assert.Equal(["10.0.0.2"], label.Ips);
        Assert.Null(label.PartNumber);
        // Gespeichert und wieder gelesen bleibt es dasselbe.
        Assert.Equal(label.SerialNumber, PhotoReading.Parse(PhotoReading.Parse(answer).ToJson()).Devices[0].SerialNumber);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("I cannot see images.")]
    [InlineData("{\"text\":\"S/N 1\"}")]
    [InlineData("{\"devices\":[{]}")]
    public void An_answer_without_a_list_is_refused(string? answer) => Assert.Throws<FormatException>(() => PhotoReading.Parse(answer));

    [Fact]
    public void Foreign_text_is_cut_and_cleaned()
    {
        var reading = PhotoReading.Parse($$"""
            {"devices":[{"serialNumber":"{{new string('9', 900)}}","model":"A\u0000\nB","name":"unknown","ipAddresses":["not an address","10.0.0.9"],"macAddresses":"3c-52-82-4f-2a-10","inventoryNumber":4711},
            {"model":null},"text"]}
            """);
        var label = Assert.Single(reading.Devices);
        Assert.Equal(PhotoReading.MaxValue, label.SerialNumber!.Length);
        Assert.DoesNotContain(label.Model!, char.IsControl);
        Assert.Null(label.Name);
        Assert.Equal("4711", label.InventoryNumber);
        Assert.Equal(["10.0.0.9"], label.Ips);
        Assert.Equal(["3C:52:82:4F:2A:10"], label.Macs);
    }

    [Fact]
    public void Compared_with_the_inventory_a_value_is_new_equal_or_different()
    {
        var device = new NetworkDevice { IpAddress = "10.0.0.3", Name = "sw-02", Model = "2930F 48G PoE+ Switch", SerialNumber = "CN12ABC" };
        var label = new PhotoLabel(Model: "Aruba 2930F-48G", SerialNumber: "cn12-a8c", InventoryNumber: "INV-7", Name: "sw-01", IpAddresses: ["10.0.0.2"]);

        var findings = PhotoFindings.Compare(label, Link(device)).ToDictionary(f => f.Field);

        Assert.Equal(PhotoFindingKind.Match, findings[PhotoField.Model].Kind);
        // B und 8 sehen auf einem Aufkleber gleich aus: kein Widerspruch.
        Assert.Equal(PhotoFindingKind.Match, findings[PhotoField.SerialNumber].Kind);
        Assert.Equal((PhotoFindingKind.Addition, true), (findings[PhotoField.InventoryNumber].Kind, findings[PhotoField.InventoryNumber].CanTake));
        Assert.Equal((PhotoFindingKind.Contradiction, false), (findings[PhotoField.IpAddress].Kind, findings[PhotoField.IpAddress].CanTake));
        Assert.Equal(PhotoFindingKind.Contradiction, findings[PhotoField.Name].Kind);
    }

    [Fact]
    public void A_computer_takes_only_the_inventory_number()
    {
        var computer = new Computer { Name = "SRV-01", SerialNumber = "OTHER1", Model = null };
        var label = new PhotoLabel(Model: "PowerEdge R740", SerialNumber: "ABC1234", InventoryNumber: "INV-7");
        // Auch über seinen Eintrag in der Geräteliste.
        foreach (var link in new[] { new PhotoLink { Computer = computer }, Link(new NetworkDevice { IpAddress = "10.0.0.4", Computer = computer }) })
        {
            var findings = PhotoFindings.Compare(label, link);
            Assert.Equal([PhotoField.SerialNumber, PhotoField.InventoryNumber], findings.Select(f => f.Field));
            Assert.Equal((PhotoFindingKind.Contradiction, false), (findings[0].Kind, findings[0].CanTake));
            Assert.True(findings[1].CanTake);
        }
    }

    [Fact]
    public void In_a_rack_each_label_goes_to_its_device_and_unknown_ones_stay_open()
    {
        var first = Link(new NetworkDevice { IpAddress = "10.0.0.2", SerialNumber = "SN-A1" });
        var second = Link(new NetworkDevice { IpAddress = "10.0.0.3", Name = "sw-02" });
        var photo = Read(new PhotoReading([new(Name: "sw-02", SerialNumber: "SN-B2"), new(SerialNumber: "SN-C3"), new(SerialNumber: "SNA1")]), first, second);

        var matches = PhotoFindings.For(photo);

        Assert.Equal([second, null, first], matches.Select(m => m.Link));
        Assert.Empty(matches[1].Findings);
        Assert.Equal(1, PhotoFindings.Open(photo));
        photo.HintsHidden = true;
        Assert.Equal(0, PhotoFindings.Open(photo));
    }

    [Fact]
    public void A_name_two_devices_share_is_left_to_the_user()
    {
        var first = Link(new NetworkDevice { IpAddress = "10.0.0.2", Name = "sw-01" });
        var second = Link(new NetworkDevice { IpAddress = "10.0.0.3", Name = "SW-01.example.com" });

        Assert.Null(Assert.Single(PhotoFindings.For(Read(new PhotoReading([new(Name: "sw-01", InventoryNumber: "INV-7")]), first, second))).Link);
        // Die Adresse entscheidet, auch wenn der Name auf beide passt.
        Assert.Same(second, Assert.Single(PhotoFindings.For(Read(new PhotoReading([new(Name: "sw-01", IpAddresses: ["10.0.0.3"])]), first, second))).Link);
        // Zwei Aufkleber, ein Gerät: ebenso offen.
        Assert.All(PhotoFindings.For(Read(new PhotoReading([new(Name: "sw-01", Model: "A"), new(Name: "sw-01", Model: "B")]), first)), m => Assert.Null(m.Link));
    }

    [Fact]
    public void One_label_and_one_device_belong_together_even_if_nothing_matches()
    {
        var link = Link(new NetworkDevice { IpAddress = "10.0.0.2", SerialNumber = "SN-A1" });
        var match = Assert.Single(PhotoFindings.For(Read(new PhotoReading([new(SerialNumber: "SN-B2")]), link)));
        Assert.Same(link, match.Link);
        Assert.Equal(PhotoFindingKind.Contradiction, Assert.Single(match.Findings).Kind);
    }

    [Fact]
    public async Task The_inbox_suggests_the_device_only_if_a_feature_is_unique()
    {
        int computer;
        await using (var db = _db.CreateDbContext())
        {
            var pc = new Computer
            {
                Name = "SRV-01.example.com", InventoryNumber = "INV-0815",
                NetworkAdapters = [new() { Name = "Ethernet", MacAddress = "3C-52-82-4F-2A-10" }, new() { Name = "WLAN", MacAddress = "3C-52-82-4F-2A-11" }],
            };
            db.Computers.Add(pc);
            await db.SaveChangesAsync();
            computer = pc.Id;
        }
        var sw = await DeviceAsync(d => (d.SerialNumber, d.Name) = ("CN12ABC", "sw-01"));
        await DeviceAsync(d => (d.SerialNumber, d.ComputerId) = ("SRV5ERIAL", computer), "10.0.0.4");
        await DeviceAsync(d => d.SerialNumber = "TWICE1", "10.0.0.5");
        await DeviceAsync(d => d.SerialNumber = "TWICE1", "10.0.0.6");
        var index = await Photos.TargetIndexAsync();
        (PhotoTarget, PhotoField)[] Suggest(params PhotoLabel[] labels) => [.. index.Suggest(Read(new PhotoReading(labels))).Select(s => (s.Choice.Target, s.Reason))];

        // Die Seriennummer zählt mehr als eine Adresse, die inzwischen ein anderes Gerät hat.
        Assert.Equal([(PhotoTarget.Device(sw), PhotoField.SerialNumber)], Suggest(new PhotoLabel(SerialNumber: "CN-12A8C", IpAddresses: ["10.0.0.5"])));
        Assert.Equal([(PhotoTarget.Device(sw), PhotoField.Name)], Suggest(new PhotoLabel(Name: "SW-01")));
        // Ein Gerät, das ein Rechner ist, führt zum Rechner; derselbe Rechner erscheint nur einmal.
        Assert.Equal([(PhotoTarget.Computer(computer), PhotoField.SerialNumber)], Suggest(new PhotoLabel(SerialNumber: "SRV5ERIAL"), new PhotoLabel(InventoryNumber: "INV 0815")));
        Assert.Equal([(PhotoTarget.Computer(computer), PhotoField.MacAddress)], Suggest(new PhotoLabel(MacAddresses: ["3C:52:82:4F:2A:11"])));
        Assert.Equal([(PhotoTarget.Computer(computer), PhotoField.Name)], Suggest(new PhotoLabel(Name: "srv-01")));
        Assert.Empty(Suggest(new PhotoLabel(SerialNumber: "TWICE1"), new PhotoLabel(SerialNumber: "OTHER99"), new PhotoLabel(Model: "EX-48")));
    }

    [Fact]
    public async Task The_inbox_uses_only_addresses_that_are_current()
    {
        int current, old;
        await using (var db = _db.CreateDbContext())
        {
            var first = new Computer { Name = "PC-1", IpAddress = "10.0.0.50", IpSeenUtc = DateTime.UtcNow };
            var second = new Computer { Name = "PC-2", IpAddress = "10.0.0.51", IpSeenUtc = DateTime.UtcNow - Computer.IpCurrentFor - TimeSpan.FromHours(1) };
            db.Computers.AddRange(first, second);
            await db.SaveChangesAsync();
            (current, old) = (first.Id, second.Id);
        }
        var router = await DeviceAsync(d => d.InterfaceAddresses = "10.0.0.2/24, 192.168.7.1/24");
        var index = await Photos.TargetIndexAsync();
        PhotoTarget[] Suggest(string ip) => [.. index.Suggest(Read(new PhotoReading([new(IpAddresses: [ip])]))).Select(s => s.Choice.Target)];

        Assert.Equal([PhotoTarget.Computer(current)], Suggest("10.0.0.50"));
        // Lange nicht bestätigt: Die Adresse kann ein anderer Rechner haben.
        Assert.Empty(Suggest("10.0.0.51"));
        // Auch die Adresse einer Schnittstelle führt zum Gerät.
        Assert.Equal([PhotoTarget.Device(router)], Suggest("192.168.7.1"));

        // Der Bereich wird nach dem jetzigen Stand geprüft, nicht nach dem des Vorschlags.
        Assert.Empty(await Photos.ComputersOfAsync([PhotoTarget.Device(router)]));
        await using (var db = _db.CreateDbContext())
        {
            (await db.NetworkDevices.SingleAsync()).ComputerId = old;
            await db.SaveChangesAsync();
        }
        Assert.Equal(new() { [PhotoTarget.Device(router)] = old, [PhotoTarget.Computer(current)] = current },
            await Photos.ComputersOfAsync([PhotoTarget.Device(router), PhotoTarget.Computer(current)]));
    }

    [Fact]
    public async Task The_inbox_holds_photos_without_a_device_in_the_order_they_were_taken()
    {
        var device = await DeviceAsync();
        var late = await Photos.AddAsync(PhotoTests.Jpeg(seed: 1), null, [], takenUtc: new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        var early = await Photos.AddAsync(PhotoTests.Jpeg(seed: 2), null, [], takenUtc: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var orphan = await Photos.AddAsync(PhotoTests.Jpeg(seed: 3), null, [PhotoTarget.Device(device)], takenUtc: new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal([early.Id, late.Id], (await Photos.InboxAsync()).Select(p => p.Id));

        await Photos.LinkAsync(early.Id, PhotoTarget.Device(device));
        Assert.Equal([late.Id], (await Photos.InboxAsync()).Select(p => p.Id));
        Assert.Equal([early.Id], (await Photos.AssignedAsync([early.Id, late.Id])).Select(p => p.Id));

        // Mit dem Gerät verschwindet nur die Zuordnung.
        await using (var db = _db.CreateDbContext())
            await db.NetworkDevices.ExecuteDeleteAsync();
        Assert.Equal([early.Id, late.Id, orphan.Id], (await Photos.InboxAsync()).Select(p => p.Id));
    }

    [Fact]
    public async Task Switched_off_nothing_is_queued_or_sent()
    {
        var photo = await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device(await DeviceAsync())]);
        await Chat.SaveAsync(new ChatSettings("http://chat.example/v1", "chat", false, 5, 30, null, null), "chat-key");
        var reader = Reader();

        await reader.RequestAsync(photo.Id);
        Assert.Equal(0, await reader.RequestUnreadAsync());
        await Photos.QueueReadingAsync(photo.Id);
        Assert.False(await reader.ReadNextAsync());
        Assert.Empty(_model.Endpoints);
    }

    [Fact]
    public async Task A_read_photo_changes_nothing_until_a_value_is_taken_over()
    {
        await EnableAsync();
        var id = await DeviceAsync();
        var photo = await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device(id)]);
        var reader = Reader();
        var changed = new List<int>();
        reader.Changed += changed.Add;
        _model.Answer = OneDevice;

        await reader.RequestAsync(photo.Id);
        Assert.True(await reader.ReadNextAsync());
        Assert.False(await reader.ReadNextAsync());

        Assert.Equal([photo.Id, photo.Id], changed);
        Assert.Equal(await File.ReadAllBytesAsync((await Photos.FileAsync(photo.Id, false))!), _model.Images.Single());
        await using (var db = _db.CreateDbContext())
            Assert.Null((await db.NetworkDevices.SingleAsync()).SerialNumber);

        var match = Assert.Single(PhotoFindings.For((await Photos.GetAsync(photo.Id))!));
        await reader.TakeAsync(match.Link!, [.. match.Findings.Where(f => f.Kind == PhotoFindingKind.Addition)]);

        await using (var db = _db.CreateDbContext())
        {
            var device = await db.NetworkDevices.SingleAsync();
            Assert.Equal(("CN 12-ABC", DeviceFactSource.Manual, "INV-7", "EX-48"), (device.SerialNumber, device.SerialNumberSource, device.InventoryNumber, device.Model));
        }
        Assert.Equal(0, PhotoFindings.Open((await Photos.GetAsync(photo.Id))!));
    }

    [Fact]
    public async Task The_inventory_number_of_a_computer_leaves_its_other_values_alone()
    {
        int computer;
        await using (var db = _db.CreateDbContext())
        {
            var pc = new Computer { Name = "SRV-01", Owner = "Team", Location = "Rack 3" };
            db.Computers.Add(pc);
            await db.SaveChangesAsync();
            computer = pc.Id;
        }
        var device = await DeviceAsync(d => d.ComputerId = computer);
        var photo = await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device(device)]);
        var link = (await Photos.GetAsync(photo.Id))!.Links.Single();

        await Reader().TakeAsync(link, PhotoFindings.Compare(new PhotoLabel(InventoryNumber: "INV-7"), link));

        await using var check = _db.CreateDbContext();
        var saved = await check.Computers.SingleAsync();
        Assert.Equal(("INV-7", "Team", "Rack 3"), (saved.InventoryNumber, saved.Owner, saved.Location));
        Assert.Null((await check.NetworkDevices.SingleAsync()).InventoryNumber);
    }

    [Fact]
    public async Task A_value_changed_in_the_meantime_is_not_overwritten()
    {
        var id = await DeviceAsync();
        var photo = await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device(id)]);
        var link = (await Photos.GetAsync(photo.Id))!.Links.Single();
        var findings = PhotoFindings.Compare(new PhotoLabel(SerialNumber: "PHOTO1", InventoryNumber: "INV-7"), link);
        // Nach dem Öffnen des Fotos trägt ein Scan oder jemand anderes die Seriennummer ein.
        await using (var db = _db.CreateDbContext())
        {
            (await db.NetworkDevices.SingleAsync()).SerialNumber = "SCAN1";
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Reader().TakeAsync(link, findings));

        await using (var db = _db.CreateDbContext())
        {
            var device = await db.NetworkDevices.SingleAsync();
            Assert.Equal(("SCAN1", null), (device.SerialNumber, device.InventoryNumber));
        }
        // Mit dem neuen Stand geht es, auch gegen einen Wert vom Scan.
        link = (await Photos.GetAsync(photo.Id))!.Links.Single();
        await Reader().TakeAsync(link, PhotoFindings.Compare(new PhotoLabel(SerialNumber: "PHOTO1"), link));
        await using (var db = _db.CreateDbContext())
            Assert.Equal("PHOTO1", (await db.NetworkDevices.SingleAsync()).SerialNumber);
    }

    [Fact]
    public async Task A_computer_is_recognised_by_the_mac_address_of_its_scan()
    {
        int computer;
        await using (var db = _db.CreateDbContext())
        {
            var pc = new Computer { Name = "SRV-01", NetworkAdapters = [new() { Name = "Ethernet", MacAddress = "3C-52-82-4F-2A-10" }] };
            db.Computers.Add(pc);
            await db.SaveChangesAsync();
            computer = pc.Id;
        }
        var photo = await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device(await DeviceAsync()), PhotoTarget.Computer(computer)]);
        await Photos.SaveReadingAsync(photo.Id, new PhotoReading([new(MacAddresses: ["3C:52:82:4F:2A:10"])]), null);

        Assert.Equal(computer, Assert.Single(PhotoFindings.For((await Photos.GetAsync(photo.Id))!)).Link?.ComputerId);
    }

    [Fact]
    public async Task The_same_photo_at_another_device_shows_its_hints_again()
    {
        var photo = await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device(await DeviceAsync())]);
        await Photos.HideHintsAsync(photo.Id, true);
        await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device((await Photos.GetAsync(photo.Id))!.Links[0].NetworkDeviceId!.Value)]);
        Assert.True((await Photos.GetAsync(photo.Id))!.HintsHidden);
        await Photos.AddAsync(PhotoTests.Jpeg(), null, [PhotoTarget.Device(await DeviceAsync(ip: "10.0.0.3"))]);
        Assert.False((await Photos.GetAsync(photo.Id))!.HintsHidden);
    }

    [Fact]
    public async Task A_failure_is_kept_with_its_reason_and_can_be_repeated()
    {
        await EnableAsync();
        var target = PhotoTarget.Device(await DeviceAsync());
        var refused = await Photos.AddAsync(PhotoTests.Jpeg(seed: 1), null, [target]);
        var lost = await Photos.AddAsync(PhotoTests.Jpeg(seed: 2), null, [target]);
        File.Delete((await Photos.FileAsync(lost.Id, false))!);
        var reader = Reader();
        _model.Answer = "I cannot see images.";
        Assert.Equal(2, await reader.RequestUnreadAsync());
        while (await reader.ReadNextAsync())
        {
        }
        Assert.All([refused.Id, lost.Id], id => Assert.Equal(PhotoReadState.Failed, Photos.GetAsync(id).Result!.ReadState));
        Assert.Contains("read images", (await Photos.GetAsync(refused.Id))!.ReadError);
        Assert.Contains("missing", (await Photos.GetAsync(lost.Id))!.ReadError);

        _model.Answer = """{"devices":[]}""";
        await reader.RequestAsync(refused.Id);
        Assert.True(await reader.ReadNextAsync());
        var again = (await Photos.GetAsync(refused.Id))!;
        Assert.Equal((PhotoReadState.Done, null), (again.ReadState, again.ReadError));
        Assert.Equal((1, 0), await Photos.CountUnreadAsync());
    }

    [Fact]
    public async Task The_key_of_the_chat_never_goes_to_an_own_endpoint()
    {
        await Chat.SaveAsync(new ChatSettings("http://chat.example/v1", "chat", false, 5, 30, null, null), "chat-key");
        await EnableAsync(endpoint: null, model: null);
        Assert.Equal(new ChatEndpoint(new Uri("http://chat.example/v1"), "chat", "chat-key"), await Store.EndpointAsync());
        await EnableAsync(endpoint: null, model: "vision");
        Assert.Equal(new ChatEndpoint(new Uri("http://chat.example/v1"), "vision", "chat-key"), await Store.EndpointAsync());

        await EnableAsync();
        Assert.Equal(new ChatEndpoint(new Uri("http://ai.example/v1"), "vision", null), await Store.EndpointAsync());
        await EnableAsync(key: "own-key");
        Assert.Equal("own-key", (await Store.EndpointAsync())!.ApiKey);
        Assert.NotEqual("own-key", await Settings.GetAsync(SettingKeys.PhotoReadingApiKey));

        // Zurück zum Chat: Der eigene Schlüssel bleibt nicht liegen.
        await EnableAsync(endpoint: null, model: null);
        Assert.False((await Store.LoadAsync()).HasApiKey);
        await EnableAsync(model: null);
        Assert.Null(await Store.EndpointAsync());
    }

    [Theory]
    [InlineData("""{"devices":[{"serialNumber":"TX48K7315"}]}""", true, true)]
    [InlineData("""{"devices":[{"serialNumber":"12345"}]}""", true, false)]
    [InlineData("I cannot see images.", true, false)]
    [InlineData(null, false, false)]
    public async Task The_test_tells_whether_the_model_reads_images(string? answer, bool reachable, bool reads)
    {
        _model.Answer = answer;
        var result = await Reader().TestAsync(new ChatEndpoint(new Uri("http://ai.example/v1"), "vision", null));
        Assert.Equal((reachable, reads), (result.Reachable, result.ReadsImages));
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, _model.Images.Single()[..2]);
    }

    [Theory]
    [InlineData("192.0.2.1:4444", "192.0.2.1")]
    [InlineData("https://192.0.2.1:4444/admin", "192.0.2.1")]
    [InlineData("IP: 10.0.0.2/24", "10.0.0.2")]
    [InlineData("010.000.000.002", "10.0.0.2")]
    [InlineData("[2001:DB8::1]:443", "2001:db8::1")]
    [InlineData("2001:db8::1/64", "2001:db8::1")]
    [InlineData("0.2.17", null)]
    [InlineData("10.0.0.256", null)]
    [InlineData("1.2.3.4.5", null)]
    [InlineData("4444", null)]
    public void An_address_is_found_in_what_the_label_says(string text, string? expected) =>
        Assert.Equal(expected is null ? [] : [expected], PhotoReading.Parse($$"""{"devices":[{"model":"X","ipAddresses":["{{text}}"]}]}""").Devices.Single().Ips);

    [Theory]
    [InlineData("[100,200,300,400]", true)]
    [InlineData("[99.6,200,300,400.2]", true)]
    [InlineData("[300,200,100,400]", false)]
    [InlineData("[0.1,0.2,0.3,0.4]", false)]
    [InlineData("[-5,200,300,400]", false)]
    [InlineData("[100,200,300]", false)]
    [InlineData("[100,200,300,\"400\"]", false)]
    [InlineData("[1e300,200,300,400]", false)]
    [InlineData("null", false)]
    public void Only_a_usable_frame_is_kept(string box, bool usable)
    {
        var label = PhotoReading.Parse($$"""{"devices":[{"model":"X","box":{{box}}}]}""").Devices.Single();

        Assert.Equal(usable ? new PhotoBox(100, 200, 300, 400) : null, label.Box);
        Assert.Equal(label.Box, PhotoReading.Parse(new PhotoReading([label]).ToJson()).Devices.Single().Box);
    }

    [Fact]
    public void Frames_in_pixels_are_all_dropped()
    {
        var reading = PhotoReading.Parse("""{"devices":[{"model":"A","box":[100,100,900,200]},{"model":"B","box":[100,900,1800,1200]}]}""");

        Assert.All(reading.Devices, d => Assert.Null(d.Box));
    }

    private static readonly PhotoBox Place = new(100, 200, 300, 400);

    private static PhotoLabel Merge(PhotoLabel seen, PhotoLabel detail, params PhotoLabel[] others) => PhotoDetails.Merge(seen with { Box = Place }, others, new PhotoReading([detail]));

    [Fact]
    public void The_enlarged_section_corrects_reading_errors()
    {
        var merged = Merge(new("EXAMQLE", SerialNumber: "TX4807KMRP215", IpAddresses: ["10.0.0.1"], Name: "fw-01"), new("EXAMPLE", "EX-1", SerialNumber: "TX4807KWMRP215"));

        Assert.Equal(("EXAMPLE", "EX-1", "TX4807KWMRP215", "fw-01", "10.0.0.1", Place),
            (merged.Manufacturer, merged.Model, merged.SerialNumber, merged.Name, merged.Ips.Single(), merged.Box));
    }

    [Fact]
    public void A_section_of_another_device_changes_nothing_and_its_frame_goes()
    {
        var seen = new PhotoLabel("Example", "EX-48", SerialNumber: "CN12ABC001", IpAddresses: ["10.0.0.1"]);

        foreach (var merged in new[]
        {
            Merge(seen, new("Example", "EX-48", SerialNumber: "TW99XYZ777", IpAddresses: ["10.0.0.9"])),
            Merge(seen, new("Example")  { IpAddresses = ["10.0.0.9"] }),
            Merge(seen, new()),
            Merge(seen, new("Example")),
            // Baugleich, die Nummer nur um ein Zeichen anders: Es ist der Nachbar, kein Lesefehler.
            Merge(seen, new("Example", "EX-48", SerialNumber: "CN12ABC002"), new PhotoLabel(SerialNumber: "CN12ABC002")),
        })
        {
            Assert.Null(merged.Box);
            Assert.Equal(("EX-48", "CN12ABC001", "10.0.0.1"), (merged.Model, merged.SerialNumber, merged.Ips.Single()));
        }
    }

    [Fact]
    public void A_mixed_answer_brings_no_values_of_the_neighbour()
    {
        var neighbour = new PhotoLabel(SerialNumber: "TW55XYZ777", InventoryNumber: "INV-9", IpAddresses: ["10.0.0.9"], MacAddresses: ["00:11:22:33:44:55"]);

        var byNumber = Merge(new(SerialNumber: "CN12ABC001", IpAddresses: ["10.0.0.1"]),
            new("Example", SerialNumber: "CN12ABC001", InventoryNumber: "INV-9", IpAddresses: ["10.0.0.9"], MacAddresses: ["00:11:22:33:44:55"]), neighbour);
        var byAddress = Merge(new(IpAddresses: ["10.0.0.1"]), new(SerialNumber: "TW55XYZ777", IpAddresses: ["10.0.0.1", "10.0.0.9"]), neighbour);

        Assert.Equal(("Example", "CN12ABC001", null, "10.0.0.1", Place), (byNumber.Manufacturer, byNumber.SerialNumber, byNumber.InventoryNumber, byNumber.Ips.Single(), byNumber.Box));
        Assert.Empty(byNumber.Macs);
        Assert.Equal((null, "10.0.0.1", Place), (byAddress.SerialNumber, byAddress.Ips.Single(), byAddress.Box));
    }

    [Fact]
    public void If_only_the_manufacturer_was_legible_it_confirms_the_device()
    {
        var merged = Merge(new("Example"), new("Example", "EX-48"));

        Assert.Equal(("EX-48", Place), (merged.Model, merged.Box));
    }

    [Fact]
    public void A_device_without_readable_labels_gets_its_values_from_the_section_unless_they_belong_to_another()
    {
        Assert.Equal("CN1", Merge(new(), new(SerialNumber: "CN1")).SerialNumber);
        Assert.True(Merge(new(), new(SerialNumber: "CN1"), new PhotoLabel(SerialNumber: "CN1")).Empty);
    }

    private static byte[] Picture(int width = 800, int height = 600)
    {
        using var bitmap = new SkiaSharp.SKBitmap(width, height);
        bitmap.Erase(SkiaSharp.SKColors.White);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        return image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80).ToArray();
    }

    [Fact]
    public void A_section_is_enlarged_and_stays_inside_the_photo()
    {
        using var sections = PhotoSections.Open(Picture())!;

        using var middle = SkiaSharp.SKBitmap.Decode(sections.Cut(new(250, 250, 500, 500)));
        using var corner = SkiaSharp.SKBitmap.Decode(sections.Cut(new(900, 900, 1000, 1000)));

        // 25 % und je 2 % Rand, doppelt so groß.
        Assert.Equal((464, 348), (middle.Width, middle.Height));
        Assert.Equal((192, 144), (corner.Width, corner.Height));
        Assert.Null(PhotoSections.Open([1, 2, 3]));
    }

    private const string TwoDevices = """
        {"devices":[{"model":"EX-48","serialNumber":"CN12ABC00I2","box":[100,100,500,300]},{"box":[100,400,500,600]},{"box":[100,700,500,900]}]}
        """;

    [Fact]
    public async Task Each_device_is_read_again_enlarged()
    {
        await EnableAsync();
        var photo = await Photos.AddAsync(Picture(), null, []);
        foreach (var answer in new[] { TwoDevices, """{"devices":[{"model":"EX-48","serialNumber":"CN12ABC0012"}]}""", """{"devices":[{"name":"sw-02"}]}""", """{"devices":[{}]}""" })
            _model.Answers.Enqueue(answer);

        await Reader().RequestAsync(photo.Id);
        await Reader().ReadNextAsync();

        Assert.Equal(4, _model.Images.Count);
        // Das dritte Gerät hat auch vergrößert nichts zu lesen: Es bleibt weg.
        var devices = PhotoFindings.Reading((await Photos.GetAsync(photo.Id))!)!.Devices;
        Assert.Equal([("CN12ABC0012", null, new PhotoBox(100, 100, 500, 300)), (null, "sw-02", new PhotoBox(100, 400, 500, 600))], devices.Select(d => (d.SerialNumber, d.Name, d.Box!)));
    }

    [Fact]
    public async Task If_the_second_pass_fails_the_first_result_stays()
    {
        await EnableAsync();
        var photo = await Photos.AddAsync(Picture(), null, []);
        _model.Answers.Enqueue(TwoDevices);

        await Reader().RequestAsync(photo.Id);
        await Reader().ReadNextAsync();

        var saved = (await Photos.GetAsync(photo.Id))!;
        Assert.Equal(PhotoReadState.Done, saved.ReadState);
        Assert.Equal(new PhotoBox(100, 100, 500, 300), PhotoFindings.Reading(saved)!.Devices.Single().Box);
        // Nach der ersten Absage wird nicht für jedes weitere Gerät noch einmal gefragt.
        Assert.Equal(2, _model.Images.Count);
    }

    [Fact]
    public async Task If_the_second_pass_stops_halfway_confirmed_values_stay()
    {
        await EnableAsync();
        var photo = await Photos.AddAsync(Picture(), null, []);
        _model.Answers.Enqueue("""{"devices":[{"serialNumber":"CN12ABC002","box":[100,100,500,300]},{"serialNumber":"TW55XYZ777","box":[100,400,500,600]}]}""");
        _model.Answers.Enqueue("""{"devices":[{"serialNumber":"CN12ABCD002"}]}""");

        await Reader().RequestAsync(photo.Id);
        await Reader().ReadNextAsync();

        var devices = PhotoFindings.Reading((await Photos.GetAsync(photo.Id))!)!.Devices;
        Assert.Equal(["CN12ABCD002", "TW55XYZ777"], devices.Select(d => d.SerialNumber));
        Assert.All(devices, d => Assert.NotNull(d.Box));
    }

    [Fact]
    public async Task The_second_pass_can_be_switched_off()
    {
        await EnableAsync();
        Assert.True((await Store.LoadAsync()).Details);
        await Store.SaveAsync(await Store.LoadAsync() with { Details = false }, null);
        var photo = await Photos.AddAsync(Picture(), null, []);
        _model.Answer = TwoDevices;

        await Reader().RequestAsync(photo.Id);
        await Reader().ReadNextAsync();

        Assert.Single(_model.Images);
        Assert.False((await Store.LoadAsync()).Details);
    }

    [Fact]
    public async Task Frames_set_by_hand_are_kept_unless_the_photo_was_read_again()
    {
        await EnableAsync();
        var photo = await Photos.AddAsync(PhotoTests.Jpeg(), null, []);
        _model.Answer = OneDevice;
        await Reader().RequestAsync(photo.Id);
        await Reader().ReadNextAsync();
        var shown = (await Photos.GetAsync(photo.Id))!;

        Assert.True(await Photos.SetBoxesAsync(shown, [Place]));

        var saved = (await Photos.GetAsync(photo.Id))!;
        var label = PhotoFindings.Reading(saved)!.Devices.Single();
        Assert.Equal((Place, "CN 12-ABC", shown.ReadUtc), (label.Box, label.SerialNumber, saved.ReadUtc));
        // "shown" ist jetzt veraltet, wie nach einer neuen Auswertung.
        Assert.False(await Photos.SetBoxesAsync(shown, [null]));
        Assert.True(await Photos.SetBoxesAsync(saved, [null]));
        await Assert.ThrowsAsync<ArgumentException>(() => Photos.SetBoxesAsync(saved, []));
        await Assert.ThrowsAsync<ArgumentException>(() => Photos.SetBoxesAsync(saved, [new(5, 5, 6, 6)]));
    }

    private sealed class Protector : ISecretProtector
    {
        public string Protect(string plaintext) => "p:" + plaintext;
        public string Unprotect(string protectedText) => protectedText[2..];
    }

    /// <summary>Gibt immer dieselbe Antwort und merkt sich die Bilder; ohne Antwort ist der Endpunkt nicht erreichbar.</summary>
    private sealed class FakeModel : IChatClientFactory, IChatClient
    {
        public string? Answer { get; set; }
        /// <summary>Antworten der Reihe nach; danach gilt <see cref="Answer"/>. null = der Endpunkt lehnt ab.</summary>
        public Queue<string?> Answers { get; } = [];
        public List<byte[]> Images { get; } = [];
        public List<ChatEndpoint> Endpoints { get; } = [];

        public IChatClient Create(ChatEndpoint endpoint)
        {
            Endpoints.Add(endpoint);
            return this;
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Images.AddRange(messages.SelectMany(m => m.Contents).OfType<DataContent>().Select(c => c.Data.ToArray()));
            var answer = Answers.TryDequeue(out var next) ? next : Answer;
            return answer is null ? throw new HttpRequestException("refused") : Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
