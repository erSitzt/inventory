using System.Net;

namespace Inventory.Core;

/// <summary>
/// Die Adressbereiche des VPN (Einstellung). Zeigt der DNS-Eintrag eines Rechners in einen davon, heißt ein gescheiterter
/// Scan meist nur: das Notebook ist oder war per VPN verbunden, und seine Adresse hat dort schnell wieder ein anderer.
/// </summary>
public sealed class VpnRanges
{
    public static readonly VpnRanges None = new([]);

    private static readonly char[] Separators = [',', ';', ' ', '\t', '\r', '\n'];

    private VpnRanges(IReadOnlyList<IPNetwork> networks) => Networks = networks;

    public IReadOnlyList<IPNetwork> Networks { get; }

    /// <summary>Wie gespeichert: die Bereiche durch Komma getrennt, in CIDR-Schreibweise.</summary>
    public override string ToString() => string.Join(", ", Networks);

    /// <summary>
    /// Bereiche in CIDR-Schreibweise (192.0.2.0/24), einzelne Adressen gelten als /32 bzw. /128; getrennt durch Komma,
    /// Semikolon, Leerzeichen oder Zeilenumbruch. <paramref name="invalid"/> nennt den ersten Eintrag, der keiner ist.
    /// </summary>
    public static bool TryParse(string? text, out VpnRanges ranges, out string? invalid)
    {
        var networks = new List<IPNetwork>();
        invalid = null;
        foreach (var part in (text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Network(part) is { } network)
                networks.Add(network);
            else
            {
                invalid = part;
                ranges = None;
                return false;
            }
        }
        ranges = networks.Count == 0 ? None : new VpnRanges(networks.Distinct().ToList());
        return true;
    }

    /// <summary>Für gespeicherte Werte: Unlesbares fällt weg, statt die Einordnung zu verhindern.</summary>
    public static VpnRanges Parse(string? text)
    {
        if (TryParse(text, out var ranges, out _))
            return ranges;
        return new VpnRanges((text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => TryParse(p, out var one, out _) ? one.Networks : [])
            .SelectMany(n => n).Distinct().ToList());
    }

    /// <summary>Ein Bereich; gesetzte Bits hinter dem Präfix (192.0.2.7/24) werden abgeschnitten statt abgelehnt.</summary>
    private static IPNetwork? Network(string text)
    {
        var slash = text.IndexOf('/');
        if (!IPAddress.TryParse(slash < 0 ? text : text[..slash], out var address))
            return null;
        var bits = address.GetAddressBytes();
        var length = bits.Length * 8;
        if (slash >= 0 && (!int.TryParse(text[(slash + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out length)
                           || length > bits.Length * 8))
            return null;
        for (var i = 0; i < bits.Length; i++)
        {
            var keep = Math.Clamp(length - i * 8, 0, 8);
            bits[i] &= (byte)(0xFF << (8 - keep));
        }
        return new IPNetwork(new IPAddress(bits), length);
    }

    public bool Contains(string? address)
    {
        if (Networks.Count == 0 || !IPAddress.TryParse(address, out var ip))
            return false;
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        return Networks.Any(n => n.Contains(ip));
    }
}
