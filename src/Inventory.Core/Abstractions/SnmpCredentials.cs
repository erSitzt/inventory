namespace Inventory.Core.Abstractions;

/// <summary>Authentifizierung eines SNMPv3-Benutzers (USM). Werte nur anhängen, nie umsortieren: sie stehen in der Einstellung.</summary>
public enum SnmpAuthProtocol
{
    None = 0,
    Md5 = 1,
    Sha1 = 2,
    Sha256 = 3,
    Sha384 = 4,
    Sha512 = 5,
}

/// <summary>
/// Verschlüsselung eines SNMPv3-Benutzers (USM). Für AES-192/256 gibt es zwei Arten, den Schlüssel zu verlängern: nach
/// Blumenthal (Net-SNMP "AES-256") und nach Reeder (Cisco und andere, Net-SNMP "AES-256-C"). Sie unterscheiden sich nur bei
/// MD5 und SHA-1; ab SHA-256 ist der Schlüssel lang genug.
/// </summary>
public enum SnmpPrivProtocol
{
    None = 0,
    Des = 1,
    Aes128 = 2,
    Aes192 = 3,
    Aes256 = 4,
    Aes192Cisco = 5,
    Aes256Cisco = 6,
}

/// <summary>Die üblichen Namen der Verfahren, für Auswahl, Anzeige und Protokoll.</summary>
public static class SnmpProtocolNames
{
    public static string Of(SnmpAuthProtocol auth) => auth switch
    {
        SnmpAuthProtocol.Md5 => "MD5",
        SnmpAuthProtocol.Sha1 => "SHA-1",
        SnmpAuthProtocol.Sha256 => "SHA-256",
        SnmpAuthProtocol.Sha384 => "SHA-384",
        SnmpAuthProtocol.Sha512 => "SHA-512",
        _ => "–",
    };

    public static string Of(SnmpPrivProtocol privacy) => privacy switch
    {
        SnmpPrivProtocol.Des => "DES",
        SnmpPrivProtocol.Aes128 => "AES-128",
        SnmpPrivProtocol.Aes192 => "AES-192",
        SnmpPrivProtocol.Aes256 => "AES-256",
        SnmpPrivProtocol.Aes192Cisco => "AES-192 (Cisco)",
        SnmpPrivProtocol.Aes256Cisco => "AES-256 (Cisco)",
        _ => "–",
    };
}

/// <summary>Ein SNMPv3-Benutzer für den Gerätescan.</summary>
/// <param name="Name">Benutzername (securityName).</param>
/// <param name="Context">Kontextname; leer bei den meisten Geräten.</param>
public sealed record SnmpV3User(string Name, SnmpAuthProtocol Auth = SnmpAuthProtocol.None, string? AuthPassword = null,
    SnmpPrivProtocol Privacy = SnmpPrivProtocol.None, string? PrivacyPassword = null, string? Context = null)
{
    /// <summary>Kurzbeschreibung ohne Passwörter, für Anzeige und Protokoll.</summary>
    public string Describe() => $"{Name} ({(Auth == SnmpAuthProtocol.None ? "noAuth" : SnmpProtocolNames.Of(Auth))}"
        + $"{(Privacy == SnmpPrivProtocol.None ? "" : ", " + SnmpProtocolNames.Of(Privacy))})";
}

/// <summary>Womit der Gerätescan SNMP versucht: erst die SNMPv3-Benutzer, dann die Communities (v2c, dann v1).</summary>
public sealed record SnmpCredentials(IReadOnlyList<string> Communities, IReadOnlyList<SnmpV3User> Users)
{
    public static SnmpCredentials None { get; } = new([], []);

    public static SnmpCredentials FromCommunities(params string[] communities) => new(communities, []);

    public bool Any => Communities.Any(c => c.Length > 0) || Users.Count > 0;

    /// <summary>So lange wartet der Scan auf jede SNMP-Antwort (zwei Versuche je Anfrage).</summary>
    public TimeSpan Timeout { get; init; } = DefaultTimeout;

    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromMilliseconds(1200);
    public static TimeSpan MinTimeout { get; } = TimeSpan.FromMilliseconds(500);
    public static TimeSpan MaxTimeout { get; } = TimeSpan.FromSeconds(10);
}
