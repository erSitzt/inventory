using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Inventory.Core.Abstractions;

namespace Inventory.Remoting.Devices;

/// <summary>
/// SNMPv3-Nachrichten eines Benutzers an ein Gerät (RFC 3412, 3414): Entdeckung der Engine-ID, Zeitabgleich, Prüfsumme und
/// Verschlüsselung. Hält den Zustand der Engine (ID, Neustarts, Zeit) für die Folgeanfragen.
/// </summary>
internal sealed class SnmpV3Session(SnmpV3User user)
{
    /// <summary>Das Gerät kennt die Engine-ID nicht (Antwort auf die Entdeckung).</summary>
    public const string UnknownEngineId = "1.3.6.1.6.3.15.1.1.4.0";
    /// <summary>Die Zeit der Anfrage lag außerhalb des Fensters; die Antwort bringt die richtige mit.</summary>
    public const string NotInTimeWindow = "1.3.6.1.6.3.15.1.1.2.0";

    private const int MaxMessageSize = 65507;
    private static long _salt = Random.Shared.NextInt64();

    private byte[] _engineId = [];
    private int _boots;
    private int _time;
    private long _syncedAt;
    private byte[]? _authKey;
    private byte[]? _privKey;

    public SnmpV3User User => user;

    public bool Discovered => _engineId.Length > 0;

    private bool Authenticated => user.Auth != SnmpAuthProtocol.None;

    private bool Private => Authenticated && user.Privacy != SnmpPrivProtocol.None;

    private int EngineTime => _time + (int)Stopwatch.GetElapsedTime(_syncedAt).TotalSeconds;

    /// <summary>Übernimmt die Engine aus der Entdeckung eines anderen Benutzers an derselben Adresse.</summary>
    public void Adopt(SnmpV3Session other)
    {
        if (other.Discovered)
            Learn(other._engineId, other._boots, other._time, other._syncedAt);
    }

    /// <summary>Anfrage ohne Benutzer und Sicherheit, auf die das Gerät mit seiner Engine-ID antwortet.</summary>
    public byte[] Discovery(int id) => Encode(SnmpMessage.GetRequest, id, [], 0, 0, discovery: true);

    public byte[] Request(byte pdu, int id, IReadOnlyList<string> oids, int nonRepeaters = 0, int maxRepetitions = 0) =>
        Encode(pdu, id, oids, nonRepeaters, maxRepetitions, discovery: false);

    private byte[] Encode(byte pdu, int id, IReadOnlyList<string> oids, int nonRepeaters, int maxRepetitions, bool discovery)
    {
        var auth = !discovery && Authenticated;
        var priv = !discovery && Private;
        var engineId = discovery ? [] : _engineId;
        var boots = discovery ? 0 : _boots;
        var time = discovery ? 0 : EngineTime;
        var scoped = Ber.Tlv(0x30,
        [
            .. Ber.Tlv(SnmpValue.OctetString, engineId),
            .. Ber.Tlv(SnmpValue.OctetString, Encoding.UTF8.GetBytes(user.Context ?? "")),
            .. SnmpMessage.Pdu(pdu, id, oids, nonRepeaters, maxRepetitions),
        ]);
        byte[] salt = [];
        var data = scoped;
        if (priv)
            data = Ber.Tlv(SnmpValue.OctetString,
                Usm.Encrypt(user.Privacy, _privKey!, boots, time, (ulong)Interlocked.Increment(ref _salt), scoped, out salt));

        var prefix = (byte[])
        [
            .. Ber.Tlv(SnmpValue.OctetString, engineId),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(boots)),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(time)),
            .. Ber.Tlv(SnmpValue.OctetString, discovery ? [] : Encoding.UTF8.GetBytes(user.Name)),
        ];
        var usmContent = (byte[])
        [
            .. prefix,
            .. Ber.Tlv(SnmpValue.OctetString, new byte[auth ? Usm.DigestLength(user.Auth) : 0]),
            .. Ber.Tlv(SnmpValue.OctetString, salt),
        ];
        var usm = Ber.Tlv(0x30, usmContent);
        var flags = (byte)(0x04 | (auth ? 0x01 : 0) | (priv ? 0x02 : 0));
        var version = Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(3));
        var header = Ber.Tlv(0x30,
        [
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(id)),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(MaxMessageSize)),
            .. Ber.Tlv(SnmpValue.OctetString, [flags]),
            .. Ber.Tlv(SnmpValue.Integer, Ber.EncodeInteger(3)),
        ]);
        var parameters = Ber.Tlv(SnmpValue.OctetString, usm);
        var content = (byte[])[.. version, .. header, .. parameters, .. data];
        var message = Ber.Tlv(0x30, content);
        if (auth)
        {
            // Die Prüfsumme steht im Feld nach dem Benutzernamen; berechnet über die Nachricht mit Nullen an dieser Stelle.
            var offset = message.Length - content.Length + version.Length + header.Length + (parameters.Length - usm.Length)
                + (usm.Length - usmContent.Length) + prefix.Length + 2;
            Usm.Sign(user.Auth, _authKey!, message).CopyTo(message, offset);
        }
        return message;
    }

    /// <param name="Report">OID des Zählers, wenn das Gerät statt einer Antwort einen Bericht schickt (falscher Benutzer, Zeit …).</param>
    public sealed record Answer(List<SnmpValue> Values, int ErrorStatus, string? Report);

    /// <summary>Liest eine Antwort; null, wenn sie nicht zur Anfrage passt, nicht lesbar ist oder die Prüfsumme nicht stimmt.</summary>
    public Answer? Decode(byte[] packet, int id)
    {
        try
        {
            var message = new Ber.Reader(packet).Expect(0x30);
            if (Ber.ReadSigned(message.Expect(SnmpValue.Integer).Rest()) != 3)
                return null;
            var header = message.Expect(0x30);
            if (Ber.ReadSigned(header.Expect(SnmpValue.Integer).Rest()) != id)
                return null;
            header.Expect(SnmpValue.Integer);
            var flags = header.Expect(SnmpValue.OctetString).Rest() is [var first, ..] ? first : (byte)0;
            var usm = message.Expect(SnmpValue.OctetString).Expect(0x30);
            var engineId = usm.Expect(SnmpValue.OctetString).Rest();
            var boots = (int)Ber.ReadSigned(usm.Expect(SnmpValue.Integer).Rest());
            var time = (int)Ber.ReadSigned(usm.Expect(SnmpValue.Integer).Rest());
            usm.Expect(SnmpValue.OctetString);
            var authField = usm.Expect(SnmpValue.OctetString);
            var digestAt = authField.Position;
            var digest = authField.Rest();
            var salt = usm.Expect(SnmpValue.OctetString).Rest();

            var authenticated = (flags & 0x01) != 0;
            if (authenticated)
            {
                if (_authKey is null || digest.Length != Usm.DigestLength(user.Auth))
                    return null;
                var copy = (byte[])packet.Clone();
                Array.Clear(copy, digestAt, digest.Length);
                if (!CryptographicOperations.FixedTimeEquals(Usm.Sign(user.Auth, _authKey, copy), digest))
                    return null;
            }
            // Engine-ID und Zeit: aus der Entdeckung, danach nur aus Nachrichten mit gültiger Prüfsumme.
            if (engineId.Length > 0 && (!Discovered || authenticated))
                Learn(engineId, boots, time, Stopwatch.GetTimestamp());

            Ber.Reader scoped;
            if ((flags & 0x02) != 0)
            {
                if (_privKey is null)
                    return null;
                var plain = Usm.Decrypt(user.Privacy, _privKey, boots, time, salt, message.Expect(SnmpValue.OctetString).Rest());
                scoped = new Ber.Reader(plain).Expect(0x30);
            }
            else
            {
                scoped = message.Expect(0x30);
            }
            scoped.Expect(SnmpValue.OctetString);
            scoped.Expect(SnmpValue.OctetString);
            var (pduType, pdu) = scoped.Next();
            var values = SnmpMessage.ReadPdu(pdu, out var requestId, out var errorStatus);
            if (pduType == SnmpMessage.Report)
                return new Answer(values, 0, values.FirstOrDefault()?.Oid ?? "");
            // Eine Antwort muss so geschützt sein wie die Anfrage; eine ungeschützte könnte jeder im Netz unterschieben.
            if ((Authenticated && !authenticated) || (Private && (flags & 0x02) == 0))
                return null;
            return pduType == SnmpMessage.Response && requestId == id ? new Answer(values, errorStatus, null) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or CryptographicException or FormatException)
        {
            return null;
        }
    }

    private void Learn(byte[] engineId, int boots, int time, long syncedAt)
    {
        if (!_engineId.AsSpan().SequenceEqual(engineId))
        {
            _engineId = engineId;
            _authKey = Authenticated && user.AuthPassword is { Length: > 0 } authPassword ? Usm.LocalizedKey(user.Auth, authPassword, engineId) : null;
            _privKey = Private && user.PrivacyPassword is { Length: > 0 } privPassword ? Usm.PrivacyKey(user.Auth, user.Privacy, privPassword, engineId) : null;
        }
        _boots = boots;
        _time = time;
        _syncedAt = syncedAt;
    }
}
