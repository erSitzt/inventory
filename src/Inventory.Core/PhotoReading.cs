using System.Net;
using System.Net.Sockets;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Wo ein Gerät auf dem Foto ist, in Tausendsteln von Breite und Höhe; gespeichert als [links, oben, rechts, unten].</summary>
[JsonConverter(typeof(Converter))]
public sealed record PhotoBox(int Left, int Top, int Right, int Bottom)
{
    public const int Scale = 1000;
    /// <summary>Kleiner lässt sich ein Rahmen weder sehen noch greifen.</summary>
    public const int MinSize = 10;

    [JsonIgnore]
    public bool Valid => Left >= 0 && Top >= 0 && Right <= Scale && Bottom <= Scale && Right - Left >= MinSize && Bottom - Top >= MinSize;

    /// <summary>Anteil des Fotos, den der Rahmen einnimmt.</summary>
    [JsonIgnore]
    public double Share => (double)(Right - Left) * (Bottom - Top) / (Scale * Scale);

    internal sealed class Converter : JsonConverter<PhotoBox>
    {
        public override PhotoBox? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<int[]>(ref reader, options) is { Length: 4 } v ? new(v[0], v[1], v[2], v[3]) : null;

        public override void Write(Utf8JsonWriter writer, PhotoBox value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new[] { value.Left, value.Top, value.Right, value.Bottom }, options);
    }
}

/// <summary>Was die KI von einem Gerät auf dem Foto ablesen konnte; null = nicht zu sehen oder nicht lesbar.</summary>
/// <param name="Box">Wo das Gerät auf dem Foto ist; null = unbekannt, dann gibt es keinen Rahmen.</param>
public sealed record PhotoLabel(string? Manufacturer = null, string? Model = null, string? PartNumber = null, string? SerialNumber = null,
    string? InventoryNumber = null, string? Name = null, IReadOnlyList<string>? IpAddresses = null, IReadOnlyList<string>? MacAddresses = null,
    PhotoBox? Box = null)
{
    [JsonIgnore]
    public IReadOnlyList<string> Ips => IpAddresses ?? [];
    [JsonIgnore]
    public IReadOnlyList<string> Macs => MacAddresses ?? [];
    [JsonIgnore]
    public bool Empty => (Manufacturer ?? Model ?? PartNumber ?? SerialNumber ?? InventoryNumber ?? Name) is null && Ips.Count == 0 && Macs.Count == 0;
}

/// <summary>Das Ergebnis einer Auswertung: je erkanntem Gerät ein Eintrag.</summary>
public sealed partial record PhotoReading(IReadOnlyList<PhotoLabel> Devices)
{
    public const int MaxDevices = 40;
    public const int MaxValue = 200;
    private const int MaxAddresses = 16;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>
    /// Liest die Antwort des Modells. Sie ist fremder Text: manche Modelle setzen ihn in ```-Zäune oder schreiben etwas davor,
    /// und auf dem Aufkleber kann alles stehen. Übernommen werden nur die bekannten Felder, gekürzt und ohne Steuerzeichen.
    /// </summary>
    /// <param name="keepUnlabelled">Auch Geräte behalten, von denen nur die Stelle bekannt ist: Vergrößert ist dort vielleicht etwas zu lesen.</param>
    /// <exception cref="FormatException">Kein JSON-Objekt mit einer Liste "devices".</exception>
    public static PhotoReading Parse(string? text, bool keepUnlabelled = false)
    {
        var start = text?.IndexOf('{') ?? -1;
        var end = text?.LastIndexOf('}') ?? -1;
        if (start < 0 || end < start)
            throw new FormatException("The answer contains no JSON.");
        try
        {
            using var document = JsonDocument.Parse(text!.Substring(start, end - start + 1), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (!document.RootElement.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
                throw new FormatException("The answer contains no list of devices.");
            var labels = devices.EnumerateArray().Where(d => d.ValueKind == JsonValueKind.Object).Take(MaxDevices).ToList();
            // Manche Modelle rechnen in Bildpunkten statt in Tausendsteln. Ein Wert darüber verrät es: Dann stimmt keiner der Rahmen.
            // Bei kleinen Fotos bleibt das unbemerkt; dort fallen falsche Rahmen erst beim vergrößerten Lesen auf (PhotoDetails).
            var scaled = labels.All(d => Numbers(d) is not { } box || box.All(n => n <= PhotoBox.Scale));
            return new PhotoReading([.. labels.Select(d => Read(d, scaled)).Where(l => !l.Empty || (keepUnlabelled && l.Box is not null))]);
        }
        catch (JsonException ex)
        {
            throw new FormatException("The answer is not valid JSON.", ex);
        }
    }

    private static PhotoLabel Read(JsonElement device, bool scaled) => new(Text(device, "manufacturer"), Text(device, "model"), Text(device, "partNumber"),
        Text(device, "serialNumber"), Text(device, "inventoryNumber"), Text(device, "name"),
        [.. Texts(device, "ipAddresses").Select(Address).OfType<string>().Distinct()],
        [.. Texts(device, "macAddresses").Select(WakeOnLan.NormalizeMac).OfType<string>().Distinct()],
        scaled && Numbers(device) is { } n && new PhotoBox((int)Math.Round(n[0]), (int)Math.Round(n[1]), (int)Math.Round(n[2]), (int)Math.Round(n[3])) is { Valid: true } box ? box : null);

    /// <summary>Die vier Zahlen des Rahmens; null, wenn es andere oder keine sind.</summary>
    private static double[]? Numbers(JsonElement device) =>
        device.TryGetProperty("box", out var box) && box.ValueKind == JsonValueKind.Array && box.GetArrayLength() == 4
            && box.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && Math.Abs(n) < 1_000_000)
            ? [.. box.EnumerateArray().Select(v => v.GetDouble())]
            : null;

    /// <summary>
    /// Die IP-Adresse aus dem, was auf dem Aufkleber steht: oft mit Port, Präfix oder als Adresse der Weboberfläche. Eine
    /// abgeschnittene Adresse ("0.2.17") ist keine, auch wenn <see cref="IPAddress"/> sie ergänzen würde.
    /// </summary>
    private static string? Address(string text)
    {
        if (IPv4().Match(text) is { Success: true } match)
        {
            var parts = match.Value.Split('.').Select(int.Parse).ToArray();
            return parts.All(p => p <= 255) ? string.Join('.', parts) : null;
        }
        if (text.IndexOf('[') is >= 0 and var open && text.IndexOf(']', open) is > 0 and var close)
            text = text[(open + 1)..close];
        return IPAddress.TryParse(text.Split('/')[0], out var address) && address.AddressFamily == AddressFamily.InterNetworkV6 ? address.ToString() : null;
    }

    [GeneratedRegex(@"(?<![\d.])[0-9]{1,3}(\.[0-9]{1,3}){3}(?!\.?\d)")]
    private static partial Regex IPv4();

    private static string? Text(JsonElement device, string name) => device.TryGetProperty(name, out var value) ? Clean(value) : null;

    private static IEnumerable<string> Texts(JsonElement device, string name) =>
        !device.TryGetProperty(name, out var value) ? []
        : value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(Clean).OfType<string>().Take(MaxAddresses)
        : Clean(value) is { } single ? [single] : [];

    private static string? Clean(JsonElement value)
    {
        var text = value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null };
        if (text is null)
            return null;
        text = string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        // So schreiben Modelle "nicht zu sehen", obwohl null verlangt ist.
        if (text.Length == 0 || text.ToLowerInvariant() is "null" or "none" or "n/a" or "unknown" or "-")
            return null;
        return text.Length > MaxValue ? text[..MaxValue] : text;
    }
}

public enum PhotoField
{
    Model,
    PartNumber,
    SerialNumber,
    InventoryNumber,
    IpAddress,
    Name,
    MacAddress,
}

public enum PhotoFindingKind
{
    /// <summary>Foto und Inventar sagen dasselbe.</summary>
    Match,
    /// <summary>Das Inventar hat hier noch nichts.</summary>
    Addition,
    /// <summary>Das Inventar sagt etwas anderes.</summary>
    Contradiction,
}

/// <param name="Read">Wert auf dem Foto.</param>
/// <param name="Current">Wert im Inventar.</param>
/// <param name="CanTake">Lässt sich in das Inventar übernehmen; sonst nur ein Hinweis (z. B. die Seriennummer eines Rechners kommt vom Scan).</param>
public sealed record PhotoFinding(PhotoField Field, string Read, string? Current, PhotoFindingKind Kind, bool CanTake);

/// <summary>Ein erkanntes Gerät samt der Zuordnung, zu der es gehört; ohne Zuordnung gibt es keinen Vergleich.</summary>
public sealed record PhotoMatch(PhotoLabel Label, PhotoLink? Link, IReadOnlyList<PhotoFinding> Findings);

/// <summary>Vergleicht Abgelesenes mit dem Inventar.</summary>
public static class PhotoFindings
{
    /// <summary>Hinweise, die noch niemand erledigt hat: Ergänzungen und Widersprüche.</summary>
    public static int Open(Photo photo) => photo.HintsHidden ? 0 : For(photo).Sum(m => m.Findings.Count(f => f.Kind != PhotoFindingKind.Match));

    public static IReadOnlyList<PhotoMatch> For(Photo photo)
    {
        if (Reading(photo) is not { } reading)
            return [];
        var links = photo.Links.Where(l => l.Computer is not null || l.NetworkDevice is not null).ToList();
        var assigned = new Dictionary<PhotoLabel, PhotoLink>(ReferenceEqualityComparer.Instance);
        // Die stärksten Merkmale zuerst; jedes Gerät bekommt höchstens einen Eintrag.
        foreach (var level in reading.Devices.SelectMany(d => links.Select(l => (Label: d, Link: l, Score: Score(d, l))))
            .Where(c => c.Score > 0).GroupBy(c => c.Score).OrderByDescending(g => g.Key))
        {
            var open = level.Where(c => !assigned.ContainsKey(c.Label) && !assigned.ContainsValue(c.Link)).ToList();
            // Passt ein Merkmal auf mehrere, etwa zwei Geräte mit demselben Namen, bleibt die Wahl dem Benutzer.
            foreach (var (label, link, _) in open.Where(c => open.Count(o => ReferenceEquals(o.Label, c.Label)) == 1 && open.Count(o => ReferenceEquals(o.Link, c.Link)) == 1))
                assigned[label] = link;
        }
        // Ein Gerät auf dem Foto, eine Zuordnung: Dann ist es dieses, auch wenn nichts übereinstimmt. Genau das ist ein Widerspruch.
        if (reading.Devices.Count == 1 && links.Count == 1)
            assigned[reading.Devices[0]] = links[0];
        return [.. reading.Devices.Select(d => assigned.TryGetValue(d, out var link) ? new PhotoMatch(d, link, Compare(d, link)) : new PhotoMatch(d, null, []))];
    }

    /// <summary>Das gespeicherte Ergebnis; null, solange es keines gibt.</summary>
    public static PhotoReading? Reading(Photo photo)
    {
        if (photo.ReadState != PhotoReadState.Done || photo.ReadResult is null)
            return null;
        try
        {
            return PhotoReading.Parse(photo.ReadResult);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static IReadOnlyList<PhotoFinding> Compare(PhotoLabel label, PhotoLink link)
    {
        var findings = new List<PhotoFinding>();
        void Add(PhotoField field, string? read, string? current, bool same, bool canTake)
        {
            if (read is null)
                return;
            var known = !string.IsNullOrWhiteSpace(current);
            // Was sich nicht übernehmen lässt, ist ohne Gegenwert kein Hinweis, mit dem jemand etwas anfangen kann.
            if (!known && !canTake)
                return;
            findings.Add(new(field, read, known ? current : null, !known ? PhotoFindingKind.Addition : same ? PhotoFindingKind.Match : PhotoFindingKind.Contradiction, canTake));
        }

        // Ein Gerät, das ein Rechner der Liste ist, wird dort gepflegt: Seine Hardwarewerte liefert der Scan.
        var computer = link.Computer ?? link.NetworkDevice?.Computer;
        var device = link.NetworkDevice;
        var (model, part) = computer is not null ? (computer.Model, null) : (device!.Model, device.PartNumber);
        Add(PhotoField.Model, label.Model, model, SameModel(label.Model, model) || SameModel(label.Model, part), computer is null);
        Add(PhotoField.PartNumber, label.PartNumber, part, SameModel(label.PartNumber, part), computer is null);
        var serial = computer is not null ? computer.SerialNumber : device!.SerialNumber;
        Add(PhotoField.SerialNumber, label.SerialNumber, serial, SameCode(label.SerialNumber, serial), computer is null);
        var number = computer is not null ? computer.InventoryNumber : device!.InventoryNumber;
        Add(PhotoField.InventoryNumber, label.InventoryNumber, number, SameCode(label.InventoryNumber, number), true);
        if (label.Ips.Count > 0)
        {
            var known = Addresses(link);
            Add(PhotoField.IpAddress, string.Join(", ", label.Ips), known.FirstOrDefault(), label.Ips.Any(known.Contains), false);
        }
        var names = Names(link);
        Add(PhotoField.Name, label.Name, names.FirstOrDefault(), names.Any(n => SameName(label.Name, n)), false);
        return findings;
    }

    /// <summary>Wie sicher ein Eintrag zu einer Zuordnung gehört; 0 = kein eindeutiges Merkmal gemeinsam.</summary>
    private static int Score(PhotoLabel label, PhotoLink link)
    {
        var computer = link.Computer ?? link.NetworkDevice?.Computer;
        var device = link.NetworkDevice;
        if (SameCode(label.SerialNumber, computer?.SerialNumber) || SameCode(label.SerialNumber, device?.SerialNumber))
            return 5;
        if (SameCode(label.InventoryNumber, computer?.InventoryNumber) || SameCode(label.InventoryNumber, device?.InventoryNumber))
            return 4;
        if (label.Macs.Any(new[] { device?.MacAddress }.Concat(Macs(computer)).Select(WakeOnLan.NormalizeMac).Contains))
            return 3;
        if (label.Ips.Any(Addresses(link).Contains))
            return 2;
        return Names(link).Any(n => SameName(label.Name, n)) ? 1 : 0;
    }

    /// <summary>MAC-Adressen eines Rechners: die Netzwerkkarten vom Scan und die von Hand eingetragene fürs Aufwecken.</summary>
    public static IEnumerable<string?> Macs(Computer? computer) => computer is null ? [] : [computer.WakeMac, .. computer.NetworkAdapters.Select(a => a.MacAddress)];

    /// <summary>Was zu einem Feld jetzt im Inventar steht, für Felder, die sich übernehmen lassen.</summary>
    public static string? Current(PhotoField field, PhotoLink link)
    {
        var computer = link.Computer ?? link.NetworkDevice?.Computer;
        var value = field switch
        {
            PhotoField.InventoryNumber => computer is not null ? computer.InventoryNumber : link.NetworkDevice?.InventoryNumber,
            PhotoField.Model => link.NetworkDevice?.Model,
            PhotoField.PartNumber => link.NetworkDevice?.PartNumber,
            PhotoField.SerialNumber => link.NetworkDevice?.SerialNumber,
            _ => null,
        };
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static List<string> Addresses(PhotoLink link)
    {
        var computer = link.Computer ?? link.NetworkDevice?.Computer;
        return [.. Addresses(link.NetworkDevice).Append(computer?.IpAddress).OfType<string>().Distinct()];
    }

    /// <summary>Die Adresse eines Geräts und die seiner Schnittstellen.</summary>
    public static IEnumerable<string> Addresses(NetworkDevice? device)
    {
        var all = new List<string?> { device?.IpAddress };
        // "ip/präfix", kommagetrennt
        all.AddRange((device?.InterfaceAddresses ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(a => a.Split('/')[0]));
        return all.OfType<string>().Distinct();
    }

    /// <summary>Namen, unter denen das Gerät bekannt ist; die Adresse zählt nicht als Name.</summary>
    private static List<string> Names(PhotoLink link) =>
        [.. new[] { link.Computer?.Name, link.NetworkDevice?.Computer?.Name, link.NetworkDevice?.Name, link.NetworkDevice?.DiscoveredName }.OfType<string>().Distinct()];

    private static string Letters(string? value) => string.Concat((value ?? "").Where(char.IsLetterOrDigit)).ToUpperInvariant();

    /// <summary>
    /// Serien- und Inventarnummern ohne Trennzeichen verglichen. Zeichen, die auf Aufklebern kaum zu unterscheiden sind (O und 0,
    /// I, L und 1, S und 5, B und 8), gelten als gleich: Ein Lesefehler soll nicht wie ein vertauschtes Gerät aussehen.
    /// </summary>
    public static bool SameCode(string? read, string? known)
    {
        var code = Code(read);
        return code.Length > 0 && code == Code(known);
    }

    /// <summary>Eine Nummer in der Form, in der sie verglichen wird (<see cref="SameCode"/>).</summary>
    public static string Code(string? value) => Letters(value).Replace('O', '0').Replace('I', '1').Replace('L', '1').Replace('S', '5').Replace('B', '8');

    /// <summary>Ein Name in der Form, in der er verglichen wird: ohne Domäne, Trennzeichen und Groß-/Kleinschreibung.</summary>
    public static string HostName(string? value) => Letters(value?.Split('.')[0]);

    /// <summary>
    /// Modelle stehen auf dem Gerät selten so, wie das Gerät sie meldet („Aruba 2930F-48G“ und „2930F 48G PoE+ Switch (JL262A)“):
    /// Es genügt, wenn eines im anderen steckt oder beide ein Wort mit Ziffer gemeinsam haben.
    /// </summary>
    private static bool SameModel(string? read, string? known)
    {
        var (a, b) = (Letters(read), Letters(known));
        if (a.Length == 0 || b.Length == 0)
            return false;
        if (a.Contains(b) || b.Contains(a))
            return true;
        static HashSet<string> Words(string text) => [.. text.ToUpperInvariant().Split([' ', '-', '/', '(', ')', ',', '#', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4 && w.Any(char.IsDigit))];
        return Words(read!).Overlaps(Words(known!));
    }

    private static bool SameName(string? read, string? known)
    {
        var name = HostName(read);
        return name.Length > 0 && name == HostName(known);
    }
}
