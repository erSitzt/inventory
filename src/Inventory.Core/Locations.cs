using System.Text.Json;
using System.Text.RegularExpressions;

namespace Inventory.Core;

/// <summary>Teile einer Standortangabe „Gebäude / Raum / Schrank“; leer, was fehlt.</summary>
public sealed record LocationParts(string Building, string Room, string Rack);

/// <summary>Betriebssystem eines Switches, soweit es für den sysLocation-Befehl zählt.</summary>
public enum SwitchPlatform
{
    Unknown = 0,
    /// <summary>ArubaOS-Switch / ProCurve (2530, 2920, 2930 …).</summary>
    ProCurve = 1,
    /// <summary>HPE Comware (5900, IRF).</summary>
    Comware = 2,
    ArubaCx = 3,
    CiscoIos = 4,
}

/// <summary>
/// Standortangaben in der Form einer sysLocation: „Gebäude / Raum / Schrank“, etwa „AB / Serverraum / S03“. Der erste Teil ist das Gebäude
/// oder der Standort, gern als Kürzel, das Inventory nach den Einstellungen ausschreibt (AB = Altbau). Der Schrank ist die Bezeichnung am
/// Schrank oder im Schrankplan; Wörter wie links oder rechts hängen von der Blickrichtung ab und werden angemahnt.
/// </summary>
public static partial class Locations
{
    public static LocationParts Split(string? location)
    {
        var parts = (location ?? "").Split('/', StringSplitOptions.TrimEntries);
        return new LocationParts(parts.ElementAtOrDefault(0) ?? "", parts.ElementAtOrDefault(1) ?? "", string.Join(" / ", parts.Skip(2).Where(p => p.Length > 0)));
    }

    /// <summary>„AB / Serverraum / S03“; leere Teile entfallen. Jeder Teil wird wie mit <see cref="Clean"/> bereinigt.</summary>
    public static string Compose(string? building, string? room, string? rack) =>
        string.Join(" / ", new[] { building, room, rack }.Select(Clean).Where(p => p.Length > 0));

    /// <summary>
    /// Eine Angabe, wie sie in die sysLocation passt: ohne Anführungszeichen und ohne Zeilenumbrüche oder andere Steuerzeichen (beides brächte
    /// den Befehl auf dem Switch durcheinander, ein Umbruch machte aus einem eingefügten Text sogar weitere Befehle), Leerraum zu einem Leerzeichen.
    /// </summary>
    public static string Clean(string? text) =>
        Whitespace().Replace(new string([.. (text ?? "").Where(c => c != '"').Select(c => char.IsControl(c) ? ' ' : c)]), " ").Trim();

    /// <summary>Zum Lesen: „Altbau · Serverraum, S03“, das Kürzel ausgeschrieben; null ohne Angabe.</summary>
    public static string? Display(string? location, IReadOnlyDictionary<string, string> abbreviations)
    {
        if (string.IsNullOrWhiteSpace(location))
            return null;
        var parts = Split(location);
        var building = abbreviations.TryGetValue(parts.Building, out var name) ? name : parts.Building;
        var place = string.Join(", ", new[] { parts.Room, parts.Rack }.Where(p => p.Length > 0));
        return string.Join(" · ", new[] { building, place }.Where(p => p.Length > 0));
    }

    /// <summary>
    /// Dieselbe Angabe anders geschrieben (Groß-/Kleinschreibung, Leerzeichen): „Serverraum“ statt „Server Raum“. Dann zeigte Inventory zwei
    /// Standorte, wo einer gemeint ist. null, wenn es keine solche Schreibweise gibt oder sie genau gleich ist.
    /// </summary>
    public static string? Variant(IEnumerable<string> known, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var wanted = Normal(value);
        return known.FirstOrDefault(k => Normal(k) == wanted && !string.Equals(k.Trim(), value.Trim(), StringComparison.Ordinal));
    }

    /// <summary>Ein Wort, das von der Blickrichtung abhängt (links, rechts, vorne, hinten …); null, wenn keines vorkommt.</summary>
    public static string? RelativeWord(string? text) => text is null ? null : Relative().Match(text) is { Success: true } match ? match.Value : null;

    /// <summary>Kürzel aus der Einstellung (JSON-Objekt); leer, wenn nichts oder Unlesbares gespeichert ist.</summary>
    public static Dictionary<string, string> ParseAbbreviations(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
            return result;
        try
        {
            foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [])
                if (key.Trim().Length > 0 && value?.Trim() is { Length: > 0 } name)
                    result[key.Trim()] = name;
        }
        catch (JsonException)
        {
            // Unlesbar: ohne Kürzel weiter, die Angaben bleiben lesbar, nur nicht ausgeschrieben.
        }
        return result;
    }

    public static string FormatAbbreviations(IReadOnlyDictionary<string, string> abbreviations) =>
        JsonSerializer.Serialize(abbreviations.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(a => a.Key, a => a.Value));

    /// <summary>
    /// Kürzel aus Zeilen „AB = Altbau“ (so werden sie in den Einstellungen eingegeben). Fehler nennt die erste ungültige Zeile: ohne „=“, mit
    /// „/“ im Kürzel (das trennt die Teile einer Angabe) oder ein Kürzel doppelt.
    /// </summary>
    public static Dictionary<string, string> ParseLines(string? text, out string? error)
    {
        error = null;
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var at = line.IndexOf('=');
            var key = at > 0 ? line[..at].Trim() : "";
            var name = at > 0 ? line[(at + 1)..].Trim() : "";
            if (key.Length == 0 || name.Length == 0 || key.Contains('/') || !result.TryAdd(key, name))
            {
                error = line;
                return [];
            }
        }
        return result;
    }

    public static string ToLines(IReadOnlyDictionary<string, string> abbreviations) =>
        string.Join("\n", abbreviations.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase).Select(a => $"{a.Key} = {a.Value}"));

    /// <summary>Betriebssystem nach der Herstellernummer in der sysObjectID und der Systembeschreibung.</summary>
    public static SwitchPlatform PlatformOf(string? sysObjectId, string? sysDescr)
    {
        var descr = sysDescr ?? "";
        return DeviceClassifier.Enterprise(sysObjectId) switch
        {
            11 when descr.Contains("ArubaOS-CX", StringComparison.OrdinalIgnoreCase) => SwitchPlatform.ArubaCx,
            11 => SwitchPlatform.ProCurve,
            25506 => SwitchPlatform.Comware,
            47196 => SwitchPlatform.ArubaCx,
            9 => SwitchPlatform.CiscoIos,
            _ when descr.Contains("Comware", StringComparison.OrdinalIgnoreCase) => SwitchPlatform.Comware,
            _ => SwitchPlatform.Unknown,
        };
    }

    /// <summary>
    /// Die Befehle, die die sysLocation auf dem Switch setzen und speichern; null bei unbekanntem Betriebssystem. Comware nimmt den Text ohne
    /// Anführungszeichen bis zum Zeilenende, die anderen in Anführungszeichen.
    /// </summary>
    public static string? Command(SwitchPlatform platform, string location)
    {
        var value = Clean(location);
        return platform switch
        {
            SwitchPlatform.ProCurve => $"snmp-server location \"{value}\"\nwrite memory",
            SwitchPlatform.Comware => $"snmp-agent sys-info location {value}\nsave force",
            SwitchPlatform.ArubaCx => $"snmp-server system-location \"{value}\"\nwrite memory",
            SwitchPlatform.CiscoIos => $"snmp-server location {value}\ncopy running-config startup-config",
            _ => null,
        };
    }

    private static string Normal(string value) => Whitespace().Replace(value, "").ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\b(links|rechts|vorne|vorn|hinten|mitte|left|right|front|back|rear|middle)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Relative();
}
