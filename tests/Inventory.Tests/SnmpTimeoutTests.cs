using System.Diagnostics;
using System.Net;
using Inventory.Core.Abstractions;
using Inventory.Data.Services;
using Inventory.Remoting;
using Inventory.Remoting.Devices;

namespace Inventory.Tests;

public class SnmpTimeoutTests
{
    /// <summary>Merkt sich, womit der Scan jede Adresse abfragt; antwortet nie.</summary>
    private sealed class RecordingProbe : IDeviceProbe
    {
        public Dictionary<string, SnmpCredentials> Seen { get; } = [];

        public Task<DeviceObservation> ProbeAsync(IPAddress address, SnmpCredentials snmp, CancellationToken ct = default)
        {
            lock (Seen)
                Seen[address.ToString()] = snmp;
            return Task.FromResult(new DeviceObservation { IpAddress = address.ToString() });
        }

        public Task<TraceResult> TraceAsync(IPAddress target, CancellationToken ct = default) => Task.FromResult(new TraceResult([], false));

        public IReadOnlyDictionary<string, string> LocalNeighbors() => new Dictionary<string, string>();
    }

    [Fact]
    public async Task The_general_timeout_applies_unless_a_range_has_its_own()
    {
        using var db = new TestDb();
        var probe = new RecordingProbe();
        var service = new DeviceService(db, probe, new ReversingProtector());
        Assert.Equal(SnmpCredentials.DefaultTimeout, await service.GetSnmpTimeoutAsync());

        await service.SetSnmpTimeoutAsync(TimeSpan.FromSeconds(2));
        var general = await service.SaveRangeAsync(null, "Printers", "192.0.2.10", true, null, null);
        var core = await service.SaveRangeAsync(null, "Core", "192.0.2.20", true, null, null, TimeSpan.FromSeconds(5));
        await service.ScanAsync(general.Id);
        await service.ScanAsync(core.Id);
        Assert.Equal(TimeSpan.FromSeconds(2), probe.Seen["192.0.2.10"].Timeout);
        Assert.Equal(TimeSpan.FromSeconds(5), probe.Seen["192.0.2.20"].Timeout);

        // Ohne Angabe bleibt das eigene Zeitlimit; Zero heißt wieder das allgemeine, null beim allgemeinen wieder der Standard.
        await service.SaveRangeAsync(core.Id, "Core", "192.0.2.20", true, null, "rack 3");
        Assert.Equal(5000, (await service.ListRangesAsync()).Single(r => r.Id == core.Id).SnmpTimeoutMs);
        await service.SaveRangeAsync(core.Id, "Core", "192.0.2.20", true, null, null, TimeSpan.Zero);
        await service.SetSnmpTimeoutAsync(null);
        await service.ScanAsync(core.Id);
        Assert.Equal(SnmpCredentials.DefaultTimeout, probe.Seen["192.0.2.20"].Timeout);
    }

    [Fact]
    public async Task Timeouts_outside_the_allowed_range_are_refused()
    {
        using var db = new TestDb();
        var service = new DeviceService(db, new RecordingProbe(), new ReversingProtector());
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetSnmpTimeoutAsync(TimeSpan.FromMilliseconds(100)));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetSnmpTimeoutAsync(TimeSpan.FromSeconds(30)));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveRangeAsync(null, "Core", "192.0.2.20", true, null, null, TimeSpan.FromSeconds(11)));
        Assert.Empty(await service.ListRangesAsync());
    }

    [Fact]
    public async Task The_collector_waits_as_long_as_the_timeout_says()
    {
        // Ein Gerät, das auf SNMP nicht antwortet: je Version zwei Versuche, also 4 × Zeitlimit (mit dem Standard knapp 5 s).
        using var silent = new FakeSnmpAgent("public", SwitchStackTests.Switch("1.3.6.1.4.1.11.2.3.7.11.181"), dropBelow: "1.3.6.1.2.1.1");
        var watch = Stopwatch.StartNew();
        var facts = await SnmpCollector.CollectAsync(IPAddress.Loopback, SnmpCredentials.FromCommunities("public") with { Timeout = TimeSpan.FromMilliseconds(500) },
            CancellationToken.None, silent.Port);
        Assert.Null(facts);
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4));
    }
}
