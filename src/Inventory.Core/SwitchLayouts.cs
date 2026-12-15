using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>
/// Vorlage: wie die Ports eines Switch-Modells an Vorder- und Rückseite liegen. Die Vorlagen liegen versioniert im Repository
/// (layouts/switches, je Modell eine Datei) und kommen per Pull Request dazu.
/// </summary>
public sealed class SwitchLayout
{
    public string Name { get; init; } = "";
    /// <summary>Produktnummern und Modellnamen (je ein Wort); die Vorlage gilt, wenn das Modell des Switches eines davon als ganzes Wort enthält.</summary>
    public IReadOnlyList<string> Models { get; init; } = [];
    /// <summary>Wie die Anordnung geprüft ist: <see cref="SwitchLayoutSource"/>.</summary>
    public string Source { get; init; } = "";
    /// <summary>Namensmuster der Ports: {m} Stack-Mitglied (allein: 1), {n} Portnummer; es gilt das erste, das der Switch meldet.</summary>
    public IReadOnlyList<string> Names { get; init; } = ["{n}", "{m}/{n}"];
    /// <summary>Hinweise für alle, die die Vorlage pflegen; die Oberfläche zeigt sie nicht.</summary>
    public string? Note { get; init; }
    public IReadOnlyList<SwitchLayoutItem> Front { get; init; } = [];
    public IReadOnlyList<SwitchLayoutItem> Rear { get; init; } = [];
    /// <summary>Datei, aus der die Vorlage stammt.</summary>
    [JsonIgnore] public string File { get; init; } = "";
}

/// <summary>Ein Block von Ports, ein Modulschacht oder ein Teil ohne Ports (Netzteil, Lüfter …), von links nach rechts.</summary>
public sealed class SwitchLayoutItem
{
    /// <summary>Portnummern: "1-44", "49", "A1-A4", auch durch Komma getrennt.</summary>
    public string? Ports { get; init; }
    /// <summary><see cref="SwitchLayoutKind"/>: Buchse oder Käfig; combo = Buchse und SFP-Käfig derselben Nummer, nur eins davon aktiv.</summary>
    public string? Kind { get; init; }
    /// <summary>1 bis 3 Reihen, je Spalte von oben gezählt: bei zweien die ungeraden oben, bei dreien 1, 2, 3 untereinander.</summary>
    public int Rows { get; init; } = 1;
    /// <summary>Spalten je Gruppe; 0 = alle Ports in einer Gruppe.</summary>
    public int Columns { get; init; }
    /// <summary>Eigene Namensmuster dieses Blocks, z. B. FortyGigE{m}/0/{n} für die QSFP+-Ports.</summary>
    public IReadOnlyList<string>? Names { get; init; }
    /// <summary>Abgesetzt: größerer Abstand davor.</summary>
    public bool Apart { get; init; }
    /// <summary>Ohne eigenen Abstand an das vorige anschließen: die Gruppe davor läuft weiter.</summary>
    public bool Join { get; init; }
    /// <summary>Unter dem vorigen Block: seine Ports sind die zweite Reihe, zeilenweise gezählt (2610: oben 49 50, unten 51 52).</summary>
    public bool Below { get; init; }
    /// <summary>Eine Reihe auf Höhe der unteren statt der oberen (Uplinks der 1950 neben einer Doppelreihe).</summary>
    public bool Bottom { get; init; }
    /// <summary>Modulschacht und seine Bezeichnung ("A"); die Ports darin gehören zum Modul.</summary>
    public string? Bay { get; init; }
    /// <summary>Teil ohne Ports: <see cref="SwitchLayoutPart"/>.</summary>
    public string? Part { get; init; }
    /// <summary>Nummer bei mehreren gleichen Teilen (Netzteil 1 und 2).</summary>
    public int? Number { get; init; }
}

public static class SwitchLayoutSource
{
    /// <summary>Anordnung an Fotos geprüft.</summary>
    public const string Photo = "photo";
    /// <summary>Ports, Module und Netzteile an Geräten im Inventar über SNMP geprüft.</summary>
    public const string Snmp = "snmp";
    /// <summary>Aus Herstellerangaben; die Gruppen sind noch zu prüfen.</summary>
    public const string Datasheet = "datasheet";

    public static IReadOnlyList<string> All { get; } = [Photo, Snmp, Datasheet];
}

public static class SwitchLayoutKind
{
    public const string Rj45 = "rj45";
    public const string Sfp = "sfp";
    public const string SfpPlus = "sfpp";
    public const string Sfp28 = "sfp28";
    public const string Qsfp = "qsfp";
    public const string Qsfp28 = "qsfp28";
    public const string Combo = "combo";

    public static IReadOnlyList<string> All { get; } = [Rj45, Sfp, SfpPlus, Sfp28, Qsfp, Qsfp28, Combo];
}

public static class SwitchLayoutPart
{
    public const string PowerSupply = "psu";
    /// <summary>Anschluss für ein redundantes Netzteil.</summary>
    public const string Rps = "rps";
    public const string Fans = "fans";
    /// <summary>Stacking-Modul bzw. -Anschlüsse; welche Ports stacken, meldet der Switch selbst.</summary>
    public const string Stacking = "stacking";

    public static IReadOnlyList<string> All { get; } = [PowerSupply, Rps, Fans, Stacking];
}

/// <summary>Lädt die Vorlagen und findet die passende zu einem Modell.</summary>
public static partial class SwitchLayouts
{
    private const string Prefix = "Inventory.Core.Layouts.";
    private static readonly Lazy<IReadOnlyList<SwitchLayout>> Loaded = new(LoadEmbedded);
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };

    /// <summary>Die mitgelieferten Vorlagen.</summary>
    public static IReadOnlyList<SwitchLayout> All => Loaded.Value;

    /// <summary>Die Vorlage, deren Modell im Modelltext als ganzes Wort steht ("HP J9729A 2920-48G-POE+ Switch" → J9729A).</summary>
    public static SwitchLayout? Find(string? model, IReadOnlyList<SwitchLayout>? layouts = null)
    {
        if (string.IsNullOrWhiteSpace(model))
            return null;
        var words = Words().Split(model).Where(w => w.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (layouts ?? All).FirstOrDefault(l => l.Models.Any(words.Contains));
    }

    /// <summary>"1-44" → 1 … 44, "A1-A2" → A1, A2, "49" → 49; mehrere durch Komma getrennt.</summary>
    /// <exception cref="InvalidDataException">Die Angabe ist keine Nummernfolge.</exception>
    public static IReadOnlyList<string> Numbers(string ports)
    {
        var numbers = new List<string>();
        // Leere Stücke ("1,,2", "") bleiben drin: Sie passen auf kein Muster, so fällt eine kaputte Angabe auf, statt Ports wegzulassen.
        foreach (var part in ports.Split(',', StringSplitOptions.TrimEntries))
        {
            var match = Range().Match(part);
            if (!match.Success)
                throw new InvalidDataException($"\"{part}\" is not a port number or range.");
            var prefix = match.Groups[1].Value;
            var from = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            var to = match.Groups[4].Success ? int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture) : from;
            if (match.Groups[3].Success && match.Groups[3].Value.Length > 0 && match.Groups[3].Value != prefix || to < from || to - from > 255)
                throw new InvalidDataException($"\"{part}\" is not a valid port range.");
            for (var n = from; n <= to; n++)
                numbers.Add(prefix + n.ToString(CultureInfo.InvariantCulture));
        }
        return numbers;
    }

    /// <summary>Liest und prüft eine Vorlage.</summary>
    /// <exception cref="InvalidDataException">Die Vorlage ist unvollständig oder widersprüchlich.</exception>
    public static SwitchLayout Parse(string json, string file = "")
    {
        SwitchLayout layout;
        try
        {
            layout = JsonSerializer.Deserialize<SwitchLayout>(json, Options) ?? throw new InvalidDataException("Empty layout.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new InvalidDataException($"{file}: {message}");
        }
        Check(!string.IsNullOrWhiteSpace(layout.Name), "name is missing.");
        Check(layout.Models.Count > 0 && layout.Models.All(m => m.Length > 0 && !Words().IsMatch(m)), "models must be single words (product numbers or model names).");
        Check(SwitchLayoutSource.All.Contains(layout.Source), $"source must be one of {string.Join(", ", SwitchLayoutSource.All)}.");
        Check(layout.Names.Count > 0 && layout.Names.All(n => n.Contains("{n}", StringComparison.Ordinal)), "every name pattern needs {n}.");
        Check(layout.Front.Count > 0, "front is empty.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var side in new[] { layout.Front, layout.Rear })
        {
            for (var i = 0; i < side.Count; i++)
            {
                var item = side[i];
                if (!item.Below)
                    continue;
                // Unter einem einreihigen Block mit ebenso vielen Ports, selbst einreihig und ohne eigenen Abstand.
                var above = i > 0 ? side[i - 1] : null;
                var what = item.Ports ?? "item";
                Check(above is { Ports: not null, Bay: null, Part: null, Rows: 1, Below: false, Bottom: false } && above.Kind != SwitchLayoutKind.Combo,
                    $"{what}: below needs a block of ports in one row before it (no bay, part or combo).");
                Check(item is { Ports: not null, Bay: null, Part: null, Rows: 1, Join: false, Apart: false, Bottom: false } && item.Kind != SwitchLayoutKind.Combo,
                    $"{what}: below is for a block of ports in one row, without join, apart, bottom or combo.");
                try
                {
                    var count = Numbers(item.Ports!).Count;
                    // Beide Blöcke müssen je eine Gruppe ergeben, sonst lassen sie sich nicht zu zwei Reihen zusammenlegen.
                    Check(Numbers(above!.Ports!).Count == count && (above.Columns == 0 || above.Columns >= count) && (item.Columns == 0 || item.Columns >= count),
                        $"{what}: below needs as many ports as the block above, both in one group.");
                }
                catch (InvalidDataException ex)
                {
                    throw new InvalidDataException($"{file}: {ex.Message}", ex);
                }
            }
        }
        foreach (var item in layout.Front.Concat(layout.Rear))
        {
            var what = item.Bay is not null ? $"bay {item.Bay}" : item.Part ?? item.Ports ?? "item";
            Check((item.Part is null) || (item.Ports is null && item.Bay is null), $"{what}: a part has no ports and is no bay.");
            Check(item.Part is null || SwitchLayoutPart.All.Contains(item.Part), $"{what}: part must be one of {string.Join(", ", SwitchLayoutPart.All)}.");
            Check(item.Number is null or > 0, $"{what}: number must be positive.");
            Check(item.Part is not null || item.Bay is not null || item.Ports is not null, "an item needs ports, a bay or a part.");
            Check(item.Bay is null || item.Bay.Trim().Length > 0, "bay needs a label.");
            Check(item.Names is null || item.Names.Count > 0 && item.Names.All(n => n.Contains("{n}", StringComparison.Ordinal)),
                $"{what}: names needs at least one pattern, and every name pattern needs {{n}}.");
            if (item.Ports is null)
                continue;
            Check(item.Kind is not null && SwitchLayoutKind.All.Contains(item.Kind), $"{what}: kind must be one of {string.Join(", ", SwitchLayoutKind.All)}.");
            Check(item.Rows is >= 1 and <= 3, $"{what}: rows must be 1, 2 or 3.");
            Check(!item.Bottom || item.Rows == 1 && item.Kind != SwitchLayoutKind.Combo, $"{what}: bottom is for a block in one row, not combo.");
            // Begrenzt, damit Spalten × Reihen nicht überlaufen kann; so breit ist keine Front.
            Check(item.Columns is >= 0 and <= 128, $"{what}: columns must be between 0 and 128.");
            IReadOnlyList<string> numbers;
            try
            {
                numbers = Numbers(item.Ports);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{file}: {ex.Message}", ex);
            }
            foreach (var number in numbers)
                Check(seen.Add(number), $"port {number} appears twice.");
        }
        return new SwitchLayout
        {
            Name = layout.Name.Trim(), Models = layout.Models, Source = layout.Source, Names = layout.Names, Note = layout.Note,
            Front = layout.Front, Rear = layout.Rear, File = file,
        };
    }

    private static IReadOnlyList<SwitchLayout> LoadEmbedded()
    {
        var assembly = typeof(SwitchLayouts).Assembly;
        var layouts = new List<SwitchLayout>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            layouts.Add(Parse(reader.ReadToEnd(), name[Prefix.Length..]));
        }
        return layouts;
    }

    [GeneratedRegex(@"[\s,;()]+")]
    private static partial Regex Words();

    /// <summary>Höchstens vierstellige Nummern: Kein Switch hat mehr Ports, und so kann die Schleife nicht überlaufen.</summary>
    [GeneratedRegex(@"^([A-Za-z]*)(\d{1,4})(?:-([A-Za-z]*)(\d{1,4}))?$")]
    private static partial Regex Range();
}
