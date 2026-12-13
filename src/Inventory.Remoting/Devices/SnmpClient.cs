using System.Net;
using System.Net.Sockets;
using Inventory.Core.Abstractions;

namespace Inventory.Remoting.Devices;

/// <summary>SNMP über UDP: GET und Walk (GETBULK ab v2c, sonst GETNEXT), mit Community (v1/v2c) oder als SNMPv3-Benutzer.</summary>
public sealed class SnmpClient
{
    public const int V1 = 0;
    public const int V2c = 1;
    public const int V3 = 3;
    /// <summary>Werte je GETBULK-Anfrage; klein genug, dass die Antwort in ein Paket ohne Fragmente passt.</summary>
    private const int BulkSize = 24;
    private static int _requestId = Random.Shared.Next(1, int.MaxValue / 2);

    private readonly IPAddress _address;
    private readonly TimeSpan _timeout;
    private readonly int _port;
    private readonly string _community = "";
    private readonly SnmpV3Session? _v3;
    private bool _bulkFailed;

    public SnmpClient(IPAddress address, string community, int version, TimeSpan timeout, int port = 161)
    {
        (_address, _community, Version, _timeout, _port) = (address, community, version, timeout, port);
    }

    internal SnmpClient(IPAddress address, SnmpV3User user, TimeSpan timeout, int port = 161)
    {
        (_address, _v3, Version, _timeout, _port) = (address, new SnmpV3Session(user), V3, timeout, port);
    }

    public string? Community => _v3 is null ? _community : null;
    public string? User => _v3?.User.Name;
    public int Version { get; }

    /// <summary>Bei v3: der Bericht, mit dem das Gerät die letzte Anfrage abgelehnt hat (z. B. unbekannter Benutzer).</summary>
    public string? LastReport { get; private set; }

    /// <summary>v3: fragt die Engine-ID ab. False = keine Antwort, hier spricht niemand SNMPv3.</summary>
    internal async Task<bool> DiscoverAsync(CancellationToken ct)
    {
        if (_v3 is null || _v3.Discovered)
            return true;
        var id = NextId();
        var answer = await ExchangeAsync(_v3.Discovery(id), packet => _v3.Decode(packet, id), ct);
        return answer is not null && _v3.Discovered;
    }

    /// <summary>v3: übernimmt die schon entdeckte Engine eines anderen Benutzers an derselben Adresse.</summary>
    internal void AdoptEngine(SnmpClient other)
    {
        if (_v3 is not null && other._v3 is not null)
            _v3.Adopt(other._v3);
    }

    /// <summary>Fragt mehrere Werte auf einmal ab. Ergebnis enthält nur die vorhandenen; null = keine Antwort.</summary>
    public async Task<Dictionary<string, SnmpValue>?> GetAsync(IReadOnlyList<string> oids, CancellationToken ct)
    {
        var values = await RequestAsync(SnmpMessage.GetRequest, oids, ct);
        if (values is null)
            return null;
        if (values.Errored && Version == V1 && oids.Count > 1)
        {
            // v1 bricht bei einem unbekannten Wert die ganze Anfrage ab (noSuchName); dann einzeln nachfragen.
            var single = new Dictionary<string, SnmpValue>();
            foreach (var oid in oids)
            {
                var one = await RequestAsync(SnmpMessage.GetRequest, [oid], ct);
                if (one is { Errored: false })
                    foreach (var v in one.Values.Where(v => !v.Missing))
                        single[v.Oid] = v;
            }
            return single;
        }
        return values.Errored ? [] : values.Values.Where(v => !v.Missing).ToDictionary(v => v.Oid);
    }

    /// <summary>Alle Werte unterhalb von <paramref name="root"/>, höchstens <paramref name="limit"/> Stück; bei fehlender Antwort, was bis dahin kam.</summary>
    public async Task<List<SnmpValue>> WalkAsync(string root, int limit, CancellationToken ct) => (await WalkCoreAsync(root, limit, ct)).Values;

    /// <summary>Wie <see cref="WalkAsync"/>, aber null, wenn das Gerät unterwegs nicht mehr antwortete: leer heißt dann wirklich leer.</summary>
    internal async Task<List<SnmpValue>?> TryWalkAsync(string root, int limit, CancellationToken ct) =>
        await WalkCoreAsync(root, limit, ct) is { Complete: true } walk ? walk.Values : null;

    private async Task<(List<SnmpValue> Values, bool Complete)> WalkCoreAsync(string root, int limit, CancellationToken ct)
    {
        var result = new List<SnmpValue>();
        var prefix = root + ".";
        var current = root;
        while (result.Count < limit)
        {
            var bulk = Version != V1 && !_bulkFailed;
            var response = await RequestAsync(bulk ? SnmpMessage.GetBulkRequest : SnmpMessage.GetNextRequest, [current], ct, 0, bulk ? BulkSize : 0);
            if (bulk && response is null or { Errored: true })
            {
                // Manche Geräte lehnen GETBULK ab oder übergehen es; große Antworten kommen in IP-Fragmenten, die eine
                // Firewall verwerfen kann. Das Gerät hat schon geantwortet, also einzeln weiter.
                _bulkFailed = true;
                continue;
            }
            if (response is null)
                return (result, false);
            // Ein Fehler beim einzelnen Weiterlesen ist das Ende der MIB (v1 meldet noSuchName).
            if (response.Errored || response.Values.Count == 0)
                break;
            foreach (var value in response.Values)
            {
                if (value.Missing || !value.Oid.StartsWith(prefix, StringComparison.Ordinal) || OidComparer.Instance.Compare(value.Oid, current) <= 0)
                    return (result, true);
                result.Add(value);
                current = value.Oid;
                if (result.Count >= limit)
                    break;
            }
        }
        return (result, true);
    }

    private sealed record Reply(List<SnmpValue> Values, bool Errored);

    private static int NextId() => Interlocked.Increment(ref _requestId) & int.MaxValue;

    private async Task<Reply?> RequestAsync(byte pdu, IReadOnlyList<string> oids, CancellationToken ct, int nonRepeaters = 0, int maxRepetitions = 0)
    {
        if (_v3 is null)
        {
            var id = NextId();
            var packet = SnmpMessage.Encode(Version, _community, pdu, id, oids, nonRepeaters, maxRepetitions);
            return await ExchangeAsync(packet, received =>
            {
                var values = SnmpMessage.Decode(received, id, out var error);
                return values is null ? null : new Reply(values, error != 0);
            }, ct);
        }

        if (!await DiscoverAsync(ct))
            return null;
        // Ein zweiter Versuch, wenn das Gerät die Zeit korrigiert (nach der Entdeckung oder einem Neustart).
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var id = NextId();
            var answer = await ExchangeAsync(_v3.Request(pdu, id, oids, nonRepeaters, maxRepetitions), received => _v3.Decode(received, id), ct);
            if (answer is null)
                return null;
            if (answer.Report is null)
                return new Reply(answer.Values, answer.ErrorStatus != 0);
            LastReport = answer.Report;
            if (answer.Report != SnmpV3Session.NotInTimeWindow)
                return null;
        }
        return null;
    }

    /// <summary>Sendet ein Paket und wartet auf die passende Antwort; ein verlorenes Paket wird einmal wiederholt.</summary>
    private async Task<T?> ExchangeAsync<T>(byte[] packet, Func<byte[], T?> decode, CancellationToken ct) where T : class
    {
        using var client = new UdpClient(_address.AddressFamily);
        client.Connect(_address, _port);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(_timeout);
            try
            {
                await client.SendAsync(packet, limit.Token);
                while (true)
                {
                    var received = await client.ReceiveAsync(limit.Token);
                    if (decode(received.Buffer) is { } result)
                        return result;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Zeitüberschreitung: noch einmal senden.
            }
            catch (SocketException)
            {
                // ICMP "Port unreachable": hier läuft kein SNMP.
                return null;
            }
        }
        return null;
    }
}

/// <summary>Ordnet OIDs nach ihren Zahlen (1.3.6.1.10 nach 1.3.6.1.9), wie SNMP sie durchläuft.</summary>
internal sealed class OidComparer : IComparer<string>
{
    public static OidComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        var a = (x ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries);
        var b = (y ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var order = ulong.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture).CompareTo(ulong.Parse(b[i], System.Globalization.CultureInfo.InvariantCulture));
            if (order != 0)
                return order;
        }
        return a.Length.CompareTo(b.Length);
    }
}
