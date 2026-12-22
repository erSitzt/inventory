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
    /// <summary>
    /// Produktnummern und Modellnamen; die Vorlage gilt, wenn das Modell des Switches eines davon als ganzes Wort enthält. Meist
    /// ein Wort; mehrere Wörter mit je einem Leerzeichen müssen in dieser Folge darin stehen (<see cref="SwitchLayouts.Find"/>).
    /// </summary>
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
    /// <summary>Eigene Vorlage aus der Datenbank: ihre Id; null = mitgeliefert.</summary>
    [JsonIgnore] public int? Id { get; init; }
    /// <summary>In Inventory angelegt statt mitgeliefert; gilt vor den mitgelieferten.</summary>
    [JsonIgnore] public bool Own => Id is not null;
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
    /// <summary>
    /// Die Buchse für das Verwaltungsnetz; dort liegt der Verwaltungsport, den der Switch meldet (oobm, M-GigabitEthernet, mgmt),
    /// im Stack beim ersten Mitglied mit dieser Buchse.
    /// </summary>
    public const string Management = "mgmt";

    public static IReadOnlyList<string> All { get; } = [PowerSupply, Rps, Fans, Stacking, Management];
}

/// <summary>Lädt die Vorlagen und findet die passende zu einem Modell.</summary>
public static partial class SwitchLayouts
{
    private const string Prefix = "Inventory.Core.Layouts.";
    private static readonly Lazy<IReadOnlyList<SwitchLayout>> Loaded = new(LoadEmbedded);
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };

    /// <summary>Die mitgelieferten Vorlagen.</summary>
    public static IReadOnlyList<SwitchLayout> All => Loaded.Value;

    /// <summary>
    /// Die Vorlage, deren Modell im Modelltext als ganzes Wort steht ("HP J9729A 2920-48G-POE+ Switch" → J9729A). Ein Modell aus
    /// mehreren Wörtern muss als Folge darin stehen: "5710 24SFP+" passt auf "HPE 5710 24SFP+ 6QS+/2QS28 Switch", nicht auf ein
    /// anderes Modell mit 24 SFP+-Ports. Das braucht es, wenn der Switch keine Produktnummer meldet und kein Wort allein eindeutig ist.
    /// Passen mehrere, gilt das Modell mit den meisten Wörtern, sonst die erste Vorlage (die eigenen vor den mitgelieferten): Eine eigene
    /// mit "5710" verdeckt so nicht die genauere "5710 24SFP+".
    /// </summary>
    public static SwitchLayout? Find(string? model, IReadOnlyList<SwitchLayout>? layouts = null)
    {
        if (string.IsNullOrWhiteSpace(model))
            return null;
        var words = Split(model);
        SwitchLayout? found = null;
        var length = 0;
        foreach (var layout in layouts ?? All)
            foreach (var entry in layout.Models.Select(Split))
                if (entry.Length > length && Contains(words, entry))
                    (found, length) = (layout, entry.Length);
        return found;
    }

    /// <summary>Die Modelle aus dem Feld des Editors: getrennt durch Leerzeichen oder Kommas, ein Modell aus mehreren Wörtern in Anführungszeichen.</summary>
    public static IReadOnlyList<string> ParseModels(string text) =>
        [.. ModelEntry().Matches(text).Select(m => m.Groups[1].Success ? string.Join(' ', Split(m.Groups[1].Value)) : m.Value)
            .Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Die Modelle für das Feld des Editors, so dass <see cref="ParseModels"/> sie wieder ergibt.</summary>
    public static string FormatModels(IEnumerable<string> models) => string.Join(" ", models.Select(m => m.Contains(' ') ? $"\"{m}\"" : m));

    private static string[] Split(string text) => [.. Words().Split(text).Where(w => w.Length > 0)];

    /// <summary>Ob die Wörter des Modells in dieser Folge im Modelltext stehen.</summary>
    private static bool Contains(string[] words, string[] model) =>
        model.Length > 0 && Enumerable.Range(0, Math.Max(0, words.Length - model.Length + 1))
            .Any(i => model.Select((w, j) => string.Equals(words[i + j], w, StringComparison.OrdinalIgnoreCase)).All(same => same));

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
        // Mehrere Wörter nur mit je einem Leerzeichen: So steht ein Modell nur auf eine Art in der Datei und gleicht anderen Vorlagen.
        // Ohne Anführungszeichen: Im Editor fassen sie mehrere Wörter zu einem Modell zusammen, ein Modell mit einem davon käme dort anders zurück.
        Check(layout.Models.Count > 0 && layout.Models.All(m => m.Split(' ').All(w => w.Length > 0 && !Words().IsMatch(w) && !w.Contains('"'))),
            "models must be product numbers or model names; one of several words only with single spaces between them.");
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

    /// <summary>
    /// Die eigenen Vorlagen vor den mitgelieferten: Passen gleich lange Modelle, nimmt <see cref="Find"/> die erste, so gilt die
    /// eigene. Ein längeres Modell gilt vor einem kürzeren, auch vor dem einer eigenen Vorlage.
    /// </summary>
    public static IReadOnlyList<SwitchLayout> Combine(IReadOnlyList<SwitchLayout> own) => own.Count == 0 ? All : [.. own, .. All];

    /// <summary>Die mitgelieferte Vorlage, die eine eigene für ihre Modelle ersetzt (die erste, die eines davon nennt).</summary>
    public static SwitchLayout? Replaced(SwitchLayout own) => All.FirstOrDefault(l => l.Models.Any(m => own.Models.Contains(m, StringComparer.OrdinalIgnoreCase)));

    /// <summary>Modelle der Vorlage, die schon eine andere eigene nennt: Jedes Modell darf nur in einer stehen.</summary>
    public static IReadOnlyList<string> Conflicts(SwitchLayout layout, IEnumerable<SwitchLayout> others) =>
        [.. layout.Models.Where(m => others.Where(o => o.Id is null || o.Id != layout.Id).Any(o => o.Models.Contains(m, StringComparer.OrdinalIgnoreCase)))];

    /// <summary>Dieselbe Vorlage als eigene mit ihrer Id aus der Datenbank.</summary>
    public static SwitchLayout WithId(SwitchLayout layout, int id) => new()
    {
        Name = layout.Name, Models = layout.Models, Source = layout.Source, Names = layout.Names, Note = layout.Note,
        Front = layout.Front, Rear = layout.Rear, File = layout.File, Id = id,
    };

    private static readonly IReadOnlyList<string> DefaultNames = new SwitchLayout().Names;

    private static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Die Vorlage als JSON im Stil der Dateien in layouts/switches: je Block eine Zeile, Vorgaben weggelassen. So kann eine eigene Vorlage
    /// unverändert als Pull Request ins Repository.
    /// </summary>
    public static string ToJson(SwitchLayout layout)
    {
        static string Text(string value) => JsonSerializer.Serialize(value, Compact);
        static string List(IEnumerable<string> values) => "[" + string.Join(", ", values.Select(Text)) + "]";
        static string Item(SwitchLayoutItem item)
        {
            var fields = new List<string>();
            void Add(string name, string value) => fields.Add($"\"{name}\": {value}");
            if (item.Bay is not null)
                Add("bay", Text(item.Bay));
            if (item.Part is not null)
                Add("part", Text(item.Part));
            if (item.Number is { } number)
                Add("number", number.ToString(CultureInfo.InvariantCulture));
            if (item.Ports is not null)
            {
                Add("ports", Text(item.Ports));
                if (item.Kind is not null)
                    Add("kind", Text(item.Kind));
                if (item.Rows != 1)
                    Add("rows", item.Rows.ToString(CultureInfo.InvariantCulture));
                if (item.Columns != 0)
                    Add("columns", item.Columns.ToString(CultureInfo.InvariantCulture));
            }
            if (item.Names is not null)
                Add("names", List(item.Names));
            foreach (var (name, on) in new[] { ("apart", item.Apart), ("join", item.Join), ("below", item.Below), ("bottom", item.Bottom) })
                if (on)
                    Add(name, "true");
            return "{ " + string.Join(", ", fields) + " }";
        }
        static string Side(IReadOnlyList<SwitchLayoutItem> items) => items.Count == 0 ? "[]" : "[\n    " + string.Join(",\n    ", items.Select(Item)) + "\n  ]";

        var lines = new List<string>
        {
            $"  \"name\": {Text(layout.Name)}",
            $"  \"models\": {List(layout.Models)}",
            $"  \"source\": {Text(layout.Source)}",
        };
        if (!layout.Names.SequenceEqual(DefaultNames))
            lines.Add($"  \"names\": {List(layout.Names)}");
        if (!string.IsNullOrWhiteSpace(layout.Note))
            lines.Add($"  \"note\": {Text(layout.Note)}");
        lines.Add($"  \"front\": {Side(layout.Front)}");
        if (layout.Rear.Count > 0)
            lines.Add($"  \"rear\": {Side(layout.Rear)}");
        return "{\n" + string.Join(",\n", lines) + "\n}\n";
    }

    /// <summary>
    /// Ein Entwurf für einen Switch ohne Vorlage, aus den Ports, die er meldet: je Namensform (GigabitEthernet1/0/…, Ten-GigabitEthernet1/0/…)
    /// ein Block, angeordnet wie die geschätzte Front (zwei Reihen in Zwölfergruppen, Uplinks abgesetzt). Bei Stacks zählen die Ports
    /// des ersten Mitglieds. Die Art der Buchsen ist geraten (RJ45, Uplinks SFP) und muss geprüft werden.
    /// </summary>
    /// <param name="models">Produktnummer und Modellname des Switches; daraus werden die Modell-Wörter.</param>
    public static SwitchLayout Suggest(IEnumerable<string?> models, IEnumerable<string> ports)
    {
        // Modell-Wörter mit Ziffern und wenigstens vier Zeichen: "J9729A", "2920-48G-POE+", nicht "HP", "Switch" oder "v2".
        // Auch keine Ausstattung wie "2SFP" oder "48G-PoE+": Die steht in den Namen vieler Modelle, die Vorlage griffe auf fremde.
        var texts = models.OfType<string>().Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()).ToList();
        var words = texts.SelectMany(m => Words().Split(m)).Where(w => w.Length >= 4 && w.Any(char.IsAsciiDigit) && !Equipment().IsMatch(w))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var name = texts.OrderByDescending(m => m.Length).FirstOrDefault() ?? "";
        // Je Namensform die Nummern; ein Mitglied in der Form ("1/0/", "2/") wird zu {m}, gezählt wird nur das erste.
        var blocks = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var member = new Dictionary<string, int>(StringComparer.Ordinal);
        // Modulports (A1, 1/A1) liegen meist hinten im Schacht: die trägt man als bay von Hand ein.
        foreach (var port in ports.Where(p => !Logical().IsMatch(p) && !ModulePort().IsMatch(p)))
        {
            var split = CablingFront.Split(port);
            if (!int.TryParse(split.Number, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > 9999)
                continue;
            var prefix = split.Prefix;
            var unit = 1;
            if (MemberPart().Match(prefix) is { Success: true } m)
            {
                unit = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                prefix = prefix[..m.Groups[2].Index] + "{m}" + prefix[(m.Groups[2].Index + m.Groups[2].Length)..];
            }
            var pattern = prefix + "{n}" + split.Suffix;
            var lowest = member.TryGetValue(pattern, out var seen) ? seen : int.MaxValue;
            if (unit > lowest)
                continue;
            if (unit < lowest)
            {
                member[pattern] = unit;
                blocks[pattern] = [];
            }
            blocks[pattern].Add(number);
        }
        var ordered = blocks.Where(b => b.Value.Count > 0).OrderBy(b => b.Value.Min()).ThenBy(b => b.Key, StringComparer.Ordinal).ToList();
        var main = ordered.OrderByDescending(b => b.Value.Count).FirstOrDefault();
        IReadOnlyList<string> names = main.Key is null or "{n}" or "{m}/{n}" ? DefaultNames : [main.Key];
        var front = new List<SwitchLayoutItem>();
        foreach (var (pattern, list) in ordered)
        {
            var numbers = list.Distinct().Order().ToList();
            var own = names.Contains(pattern) ? null : (IReadOnlyList<string>)[pattern];
            var consecutive = CablingFront.Consecutive([.. numbers.Select(n => n.ToString(CultureInfo.InvariantCulture))]);
            var sections = CablingFront.Sections(numbers.Count, consecutive);
            // Gleich große Gruppen eines Blocks werden ein Eintrag; die abgesetzten Uplinks ein eigener.
            foreach (var run in sections.GroupBy(s => (s.Apart, s.TwoRows)))
            {
                var part = run.SelectMany(s => numbers.Skip(s.Start).Take(s.Count)).ToList();
                var first = run.First();
                var rows = first.TwoRows ? 2 : 1;
                var columns = run.Count() > 1 ? (first.Count + rows - 1) / rows : 0;
                front.Add(new SwitchLayoutItem
                {
                    Ports = Ranges(part), Kind = first.Apart ? SwitchLayoutKind.Sfp : SwitchLayoutKind.Rj45, Rows = rows, Columns = columns,
                    Names = own, Apart = first.Apart || front.Count > 0 && run.Key.Apart is false && own is not null,
                });
            }
        }
        return new SwitchLayout
        {
            Name = name, Models = words.Count > 0 ? words : [], Source = SwitchLayoutSource.Datasheet, Names = names,
            Front = front.Count > 0 ? front : [new SwitchLayoutItem { Ports = "1-24", Kind = SwitchLayoutKind.Rj45, Rows = 2, Columns = 6 }],
        };
    }

    /// <summary>1, 2, 3, 5 → "1-3,5".</summary>
    public static string Ranges(IReadOnlyList<int> numbers)
    {
        var parts = new List<string>();
        for (var i = 0; i < numbers.Count;)
        {
            var j = i;
            while (j + 1 < numbers.Count && numbers[j + 1] == numbers[j] + 1)
                j++;
            parts.Add(i == j ? numbers[i].ToString(CultureInfo.InvariantCulture) : FormattableString.Invariant($"{numbers[i]}-{numbers[j]}"));
            i = j + 1;
        }
        return string.Join(",", parts);
    }

    /// <summary>Ports ohne Buchse an der Front: Trunks, Aggregationen, VLAN-Schnittstellen, Loopback, Verwaltungsport.</summary>
    [GeneratedRegex(@"^(trk|port-channel|bridge-aggregation|bagg|lag|vlan|loopback|inloopback|null|tunnel|mgmt|m-gigabitethernet|management)", RegexOptions.IgnoreCase)]
    private static partial Regex Logical();

    [GeneratedRegex(@"^(\d+/)?[A-Za-z]{1,2}\d+$")]
    private static partial Regex ModulePort();

    /// <summary>Das Mitglied in einem Portnamen vor der Nummer: "GigabitEthernet1/0/", "1/", "1/1/" (AOS-CX).</summary>
    [GeneratedRegex(@"(^|[A-Za-z-])(\d{1,2})(/\d+)?/$")]
    private static partial Regex MemberPart();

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

    /// <summary>Ein Modell im Feld des Editors: in Anführungszeichen (Gruppe 1) oder bis zum nächsten Leerzeichen, Komma oder Semikolon.</summary>
    [GeneratedRegex(@"""([^""]*)""?|[^\s,;""]+")]
    private static partial Regex ModelEntry();

    /// <summary>Anzahl und Art der Ports statt eines Modells: "24G", "2SFP", "4SFP+", "2XGT", "48G-PoE+".</summary>
    [GeneratedRegex(@"^\d{1,2}[A-Za-z][A-Za-z+-]*$")]
    private static partial Regex Equipment();

    /// <summary>Höchstens vierstellige Nummern: Kein Switch hat mehr Ports, und so kann die Schleife nicht überlaufen.</summary>
    [GeneratedRegex(@"^([A-Za-z]*)(\d{1,4})(?:-([A-Za-z]*)(\d{1,4}))?$")]
    private static partial Regex Range();
}
