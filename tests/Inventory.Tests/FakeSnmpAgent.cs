using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Inventory.Core.Abstractions;
using Inventory.Remoting.Devices;

namespace Inventory.Tests;

/// <summary>
/// Ein SNMP-Agent auf localhost, der GET, GETNEXT und GETBULK aus einer festen Tabelle beantwortet: über Communities (v1/v2c)
/// und, wenn Benutzer angegeben sind, über SNMPv3 mit Entdeckung, Prüfsumme und Verschlüsselung (RFC 3412, 3414).
/// </summary>
internal sealed class FakeSnmpAgent : IDisposable
{
    public static readonly byte[] EngineId = [0x80, 0x00, 0x1F, 0x88, 0x04, .. "fake-agent"u8];
    private const string UnknownUserNames = "1.3.6.1.6.3.15.1.1.3.0";
    private const string WrongDigests = "1.3.6.1.6.3.15.1.1.5.0";
    private const string DecryptionErrors = "1.3.6.1.6.3.15.1.1.6.0";

    private readonly UdpClient _socket = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _stop = new();
    private readonly string _community;
    private readonly Dictionary<string, (byte Type, byte[] Data)> _values;
    private readonly List<KeyValuePair<string, (byte Type, byte[] Data)>> _ordered;
    private readonly Dictionary<string, SnmpV3User> _users;
    private readonly long _started = Stopwatch.GetTimestamp();
    private long _salt;
    private readonly string? _dropBelow;
    private readonly bool _unprotected;

    /// <param name="users">SNMPv3-Benutzer, die der Agent kennt.</param>
    /// <param name="hideTimeInDiscovery">
    /// Antwortet auf die Entdeckung ohne Neustarts und Zeit (wie manche Geräte); die erste echte Anfrage endet dann mit
    /// notInTimeWindow, und der Client muss mit der Zeit aus diesem Bericht erneut fragen.
    /// </param>
    /// <param name="bulk">false: GETBULK wird mit einem Fehler abgewiesen (wie bei Geräten, die es nicht können).</param>
    /// <param name="dropBulk">GETBULK bleibt ohne Antwort (wie wenn eine Firewall die fragmentierte Antwort verwirft).</param>
    /// <param name="dropBelow">Anfragen nach OIDs unter diesem Präfix bleiben ohne Antwort (Gerät hängt mitten im Lesen).</param>
    /// <param name="unprotectedResponses">SNMPv3-Antworten kommen ohne Prüfsumme und Verschlüsselung, wie eine untergeschobene Antwort.</param>
    public FakeSnmpAgent(string community, Dictionary<string, (byte Type, byte[] Data)> values, IEnumerable<SnmpV3User>? users = null,
        bool hideTimeInDiscovery = false, bool bulk = true, bool dropBulk = false, string? dropBelow = null, bool unprotectedResponses = false)
    {
        _community = community;
        _values = values;
        _ordered = [.. values.OrderBy(v => v.Key, Comparer<string>.Create(CompareOids))];
        _users = (users ?? []).ToDictionary(u => u.Name);
        HideTimeInDiscovery = hideTimeInDiscovery;
        Bulk = bulk;
        DropBulk = dropBulk;
        _dropBelow = dropBelow is null ? null : dropBelow + ".";
        _unprotected = unprotectedResponses;
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                UdpReceiveResult request;
                try
                {
                    request = await _socket.ReceiveAsync(_stop.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                byte[]? response;
                try
                {
                    response = Answer(request.Buffer);
                }
                catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException or IndexOutOfRangeException or System.Security.Cryptography.CryptographicException)
                {
                    response = null;
                }
                if (response is not null)
                    await _socket.SendAsync(response, request.RemoteEndPoint);
            }
        });
    }

    public int Port => ((IPEndPoint)_socket.Client.LocalEndPoint!).Port;

    public bool HideTimeInDiscovery { get; }

    public bool Bulk { get; }

    public bool DropBulk { get; }

    /// <summary>Gezählte Anfragen je PDU-Typ (für Prüfungen wie "es wurde GETBULK verwendet").</summary>
    public Dictionary<byte, int> Requests { get; } = [];

    /// <summary>Die Berichte, die der Agent geschickt hat (OID des Zählers).</summary>
    public List<string> Reports { get; } = [];

    private int Boots => 7;

    private int Time => 1000 + (int)Stopwatch.GetElapsedTime(_started).TotalSeconds;

    private byte[]? Answer(byte[] packet)
    {
        var message = new Ber.Reader(packet).Expect(0x30);
        var version = Ber.ReadSigned(message.Expect(SnmpValue.Integer).Rest());
        if (version == 3)
            return AnswerV3(packet, message);
        if (Encoding.UTF8.GetString(message.Expect(SnmpValue.OctetString).Rest()) != _community)
            return null;
        var (pduType, pdu) = message.Next();
        if (pduType == SnmpMessage.GetBulkRequest && DropBulk)
            return null;
        if (Process(pduType, pdu, version) is not var (id, error, bindings))
            return null;
        return Ber.Tlv(0x30,
        [
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(version)),
            .. Ber.Tlv(SnmpValue.OctetString, Encoding.UTF8.GetBytes(_community)),
            .. ResponsePdu(SnmpMessage.Response, id, error, bindings),
        ]);
    }

    /// <summary>Beantwortet eine PDU: Request-ID, Fehlerstatus und die Wertepaare der Antwort; null = keine Antwort.</summary>
    private (long Id, int Error, byte[] Bindings)? Process(byte pduType, Ber.Reader pdu, long version)
    {
        lock (Requests)
            Requests[pduType] = Requests.GetValueOrDefault(pduType) + 1;
        var id = Ber.ReadSigned(pdu.Expect(SnmpValue.Integer).Rest());
        var nonRepeaters = (int)Ber.ReadSigned(pdu.Expect(SnmpValue.Integer).Rest());
        var maxRepetitions = (int)Ber.ReadSigned(pdu.Expect(SnmpValue.Integer).Rest());
        var list = pdu.Expect(0x30);
        var oids = new List<string>();
        while (!list.AtEnd)
            oids.Add(Ber.ReadOid(list.Expect(0x30).Expect(SnmpValue.ObjectId).Rest()));
        if (_dropBelow is not null && oids.Any(o => (o + ".").StartsWith(_dropBelow, StringComparison.Ordinal)))
            return null;

        var bindings = new List<byte>();
        void Add((string Oid, byte Type, byte[] Data) value) =>
            bindings.AddRange(Ber.Tlv(0x30, [.. Ber.Tlv(SnmpValue.ObjectId, Ber.EncodeOid(value.Oid)), .. Ber.Tlv(value.Type, value.Data)]));

        if (pduType == SnmpMessage.GetBulkRequest)
        {
            if (!Bulk || version == 0)
                return (id, 5, [.. Bindings(oids)]); // genErr
            foreach (var oid in oids.Take(nonRepeaters))
                Add(Next(oid));
            var repeaters = oids.Skip(nonRepeaters).ToList();
            for (var round = 0; round < Math.Max(0, maxRepetitions) && repeaters.Count > 0; round++)
            {
                var ended = true;
                for (var i = 0; i < repeaters.Count; i++)
                {
                    var next = Next(repeaters[i]);
                    Add(next);
                    repeaters[i] = next.Oid;
                    ended &= next.Type == SnmpValue.EndOfMibView;
                }
                if (ended)
                    break;
            }
            return (id, 0, [.. bindings]);
        }
        foreach (var oid in oids)
            Add(pduType == SnmpMessage.GetNextRequest ? Next(oid)
                : _values.TryGetValue(oid, out var value) ? (oid, value.Type, value.Data) : (oid, SnmpValue.NoSuchObject, []));
        return (id, 0, [.. bindings]);
    }

    private (string Oid, byte Type, byte[] Data) Next(string oid) =>
        _ordered.Where(v => CompareOids(v.Key, oid) > 0).Select(v => (v.Key, v.Value.Type, v.Value.Data))
            .DefaultIfEmpty((oid, SnmpValue.EndOfMibView, [])).First();

    private static IEnumerable<byte> Bindings(IEnumerable<string> oids) =>
        oids.SelectMany(o => Ber.Tlv(0x30, [.. Ber.Tlv(SnmpValue.ObjectId, Ber.EncodeOid(o)), .. Ber.Tlv(SnmpValue.Null, [])]));

    private static byte[] ResponsePdu(byte type, long id, int error, byte[] bindings) => Ber.Tlv(type,
    [
        .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(id)),
        .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(error)),
        .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(error == 0 ? 0 : 1)),
        .. Ber.Tlv(0x30, bindings),
    ]);

    private byte[]? AnswerV3(byte[] packet, Ber.Reader message)
    {
        var header = message.Expect(0x30);
        var messageId = Ber.ReadSigned(header.Expect(SnmpValue.Integer).Rest());
        header.Expect(SnmpValue.Integer);
        var flags = header.Expect(SnmpValue.OctetString).Rest()[0];
        if (Ber.ReadSigned(header.Expect(SnmpValue.Integer).Rest()) != 3)
            return null;
        var usm = message.Expect(SnmpValue.OctetString).Expect(0x30);
        var engineId = usm.Expect(SnmpValue.OctetString).Rest();
        var boots = (int)Ber.ReadSigned(usm.Expect(SnmpValue.Integer).Rest());
        var time = (int)Ber.ReadSigned(usm.Expect(SnmpValue.Integer).Rest());
        var name = Encoding.UTF8.GetString(usm.Expect(SnmpValue.OctetString).Rest());
        var authField = usm.Expect(SnmpValue.OctetString);
        var digestAt = authField.Position;
        var digest = authField.Rest();
        var salt = usm.Expect(SnmpValue.OctetString).Rest();

        // Entdeckung: Bericht mit der eigenen Engine-ID, ohne Sicherheit.
        if (engineId.Length == 0)
        {
            var requestId = (flags & 0x02) == 0 ? ScopedRequestId(message) : messageId;
            return Report(messageId, requestId, SnmpV3Session.UnknownEngineId, null, discovery: true);
        }
        if (!_users.TryGetValue(name, out var user))
            return Report(messageId, messageId, UnknownUserNames, null);
        var authenticated = (flags & 0x01) != 0;
        var encrypted = (flags & 0x02) != 0;
        if (authenticated != (user.Auth != SnmpAuthProtocol.None) || encrypted != (user.Privacy != SnmpPrivProtocol.None))
            return Report(messageId, messageId, "1.3.6.1.6.3.15.1.1.1.0", null); // unsupportedSecLevels
        byte[]? authKey = null;
        if (authenticated)
        {
            authKey = Usm.LocalizedKey(user.Auth, user.AuthPassword!, EngineId);
            var copy = (byte[])packet.Clone();
            Array.Clear(copy, digestAt, digest.Length);
            if (digest.Length != Usm.DigestLength(user.Auth) || !Usm.Sign(user.Auth, authKey, copy).SequenceEqual(digest))
                return Report(messageId, messageId, WrongDigests, null);
            if (boots != Boots || Math.Abs(time - Time) > 150)
                return Report(messageId, messageId, SnmpV3Session.NotInTimeWindow, user);
        }
        var scopedBytes = message.Next();
        byte[] scoped;
        if (encrypted)
        {
            var privKey = Usm.PrivacyKey(user.Auth, user.Privacy, user.PrivacyPassword!, EngineId);
            try
            {
                scoped = Usm.Decrypt(user.Privacy, privKey, boots, time, salt, scopedBytes.Content.Rest());
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return Report(messageId, messageId, DecryptionErrors, null);
            }
        }
        else
            scoped = Ber.Tlv(scopedBytes.Type, scopedBytes.Content.Rest());
        var scopedPdu = new Ber.Reader(scoped).Expect(0x30);
        scopedPdu.Expect(SnmpValue.OctetString);
        var context = Encoding.UTF8.GetString(scopedPdu.Expect(SnmpValue.OctetString).Rest());
        var (pduType, pdu) = scopedPdu.Next();
        if (Process(pduType, pdu, 3) is not var (id, error, bindings))
            return null;
        return V3Message(messageId, _unprotected ? null : user, context, ResponsePdu(SnmpMessage.Response, id, error, bindings), reportable: false);
    }

    /// <summary>Request-ID der unverschlüsselten Entdeckung; der Bericht trägt sie, damit der Client ihn zuordnen kann.</summary>
    private static long ScopedRequestId(Ber.Reader message)
    {
        var scoped = message.Expect(0x30);
        scoped.Expect(SnmpValue.OctetString);
        scoped.Expect(SnmpValue.OctetString);
        var (_, pdu) = scoped.Next();
        return Ber.ReadSigned(pdu.Expect(SnmpValue.Integer).Rest());
    }

    private byte[] Report(long messageId, long requestId, string counter, SnmpV3User? user, bool discovery = false)
    {
        lock (Reports)
            Reports.Add(counter);
        var binding = Ber.Tlv(0x30, [.. Ber.Tlv(SnmpValue.ObjectId, Ber.EncodeOid(counter)), .. Ber.Tlv(SnmpValue.Counter32, Ber.EncodeInteger(1))]);
        // Nur notInTimeWindow wird signiert (RFC 3414 3.2 Schritt 7b), damit der Client der Zeit darin trauen kann.
        var signer = user is null ? null : user with { Privacy = SnmpPrivProtocol.None };
        return V3Message(messageId, signer, "", ResponsePdu(SnmpMessage.Report, requestId, 0, binding), reportable: false, hideTime: discovery && HideTimeInDiscovery);
    }

    private byte[] V3Message(long messageId, SnmpV3User? user, string context, byte[] pdu, bool reportable, bool hideTime = false)
    {
        var auth = user is not null && user.Auth != SnmpAuthProtocol.None;
        var priv = auth && user!.Privacy != SnmpPrivProtocol.None;
        var boots = hideTime ? 0 : Boots;
        var time = hideTime ? 0 : Time;
        var scoped = Ber.Tlv(0x30, [.. Ber.Tlv(SnmpValue.OctetString, EngineId), .. Ber.Tlv(SnmpValue.OctetString, Encoding.UTF8.GetBytes(context)), .. pdu]);
        byte[] salt = [];
        var data = scoped;
        if (priv)
        {
            var privKey = Usm.PrivacyKey(user!.Auth, user.Privacy, user.PrivacyPassword!, EngineId);
            data = Ber.Tlv(SnmpValue.OctetString, Usm.Encrypt(user.Privacy, privKey, boots, time, (ulong)Interlocked.Increment(ref _salt), scoped, out salt));
        }
        var prefix = (byte[])
        [
            .. Ber.Tlv(SnmpValue.OctetString, EngineId),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(boots)),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(time)),
            .. Ber.Tlv(SnmpValue.OctetString, user is null ? [] : Encoding.UTF8.GetBytes(user.Name)),
        ];
        var usmContent = (byte[])[.. prefix, .. Ber.Tlv(SnmpValue.OctetString, new byte[auth ? Usm.DigestLength(user!.Auth) : 0]), .. Ber.Tlv(SnmpValue.OctetString, salt)];
        var usm = Ber.Tlv(0x30, usmContent);
        var flags = (byte)((reportable ? 0x04 : 0) | (auth ? 0x01 : 0) | (priv ? 0x02 : 0));
        var version = Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(3));
        var header = Ber.Tlv(0x30,
        [
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(messageId)),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(65507)),
            .. Ber.Tlv(SnmpValue.OctetString, [flags]),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(3)),
        ]);
        var parameters = Ber.Tlv(SnmpValue.OctetString, usm);
        var content = (byte[])[.. version, .. header, .. parameters, .. data];
        var message = Ber.Tlv(0x30, content);
        if (auth)
        {
            // Die Prüfsumme an ihrer Stelle suchen, statt sie wie der Client auszurechnen: so prüft der Test die Rechnung im Client mit.
            var reader = new Ber.Reader(message).Expect(0x30);
            reader.Expect(SnmpValue.Integer);
            reader.Expect(0x30);
            var fields = reader.Expect(SnmpValue.OctetString).Expect(0x30);
            for (var i = 0; i < 4; i++)
                fields.Next();
            var at = fields.Expect(SnmpValue.OctetString).Position;
            var key = Usm.LocalizedKey(user!.Auth, user.AuthPassword!, EngineId);
            Usm.Sign(user.Auth, key, message).CopyTo(message, at);
        }
        return message;
    }

    private static int CompareOids(string x, string y)
    {
        var a = x.Split('.').Select(long.Parse).ToArray();
        var b = y.Split('.').Select(long.Parse).ToArray();
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i])
                return a[i].CompareTo(b[i]);
        return a.Length.CompareTo(b.Length);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _socket.Dispose();
    }
}
