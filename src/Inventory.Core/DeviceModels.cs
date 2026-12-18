using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Inventory.Core.Abstractions;
using Inventory.Core.Model;

namespace Inventory.Core;

/// <summary>Ein Eintrag der sysObjectID-Tabelle: welches Modell sich hinter einer sysObjectID verbirgt.</summary>
public sealed class DeviceModelEntry
{
    /// <summary>Die sysObjectID, z. B. 1.3.6.1.4.1.11.2.3.7.11.168.</summary>
    public string Oid { get; init; } = "";
    public string? Name { get; init; }
    public string? PartNumber { get; init; }
    /// <summary>Hinweise für alle, die die Tabelle pflegen (Quelle, was noch zu prüfen ist); die Oberfläche zeigt sie nicht.</summary>
    public string? Note { get; init; }
    /// <summary>Datei, aus der der Eintrag stammt.</summary>
    [JsonIgnore] public string File { get; init; } = "";
}

/// <summary>Ein erkannter Wert und woher er stammt.</summary>
public sealed record DeviceFact(string Value, DeviceFactSource Source);

/// <summary>Modellname, Artikelnummer, Seriennummer und Firmware eines Geräts, je mit Quelle; null, wo keine Quelle etwas liefert.</summary>
public sealed record DeviceModelInfo(DeviceFact? Model, DeviceFact? PartNumber, DeviceFact? SerialNumber, DeviceFact? Firmware);

/// <summary>Was ein Muster aus der sysDescr einer Gerätefamilie herausliest.</summary>
public sealed record SysDescrModel(string? Name, string? PartNumber, string? Firmware);

/// <summary>
/// Erkennt Modellname, Artikelnummer, Seriennummer und Firmware aus den SNMP-Daten eines Geräts. Jedes Feld kommt aus der
/// ersten Quelle, die einen Wert liefert: einer MIB des Geräts selbst (Drucker, USV, NAS), dem Gehäuse-Eintrag der
/// ENTITY-MIB, der sysObjectID-Tabelle (models/*.json im Repository) und zuletzt einem Muster für die sysDescr.
/// </summary>
public static partial class DeviceModels
{
    private const string Prefix = "Inventory.Core.Models.";
    private static readonly Lazy<IReadOnlyList<DeviceModelEntry>> Loaded = new(LoadEmbedded);
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions Writing = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Die mitgelieferte sysObjectID-Tabelle.</summary>
    public static IReadOnlyList<DeviceModelEntry> All => Loaded.Value;

    public static DeviceModelInfo Resolve(SnmpFacts snmp, IReadOnlyList<DeviceModelEntry>? table = null)
    {
        var entity = snmp.Entity;
        // In entPhysicalModelName steht meist die Artikelnummer (JG963A, J9729A), bei manchen Comware-Switches aber der Name.
        var entityPart = PartNumberOf(entity?.ModelName);
        var entityName = entity is null ? null
            : CleanName(entity.Description, entityPart) ?? (entityPart is null ? CleanName(entity.ModelName) : null);
        var known = Find(snmp.SysObjectId, table);
        var described = Describe(snmp.SysDescr);
        return new DeviceModelInfo(
            First((snmp.Model, DeviceFactSource.DeviceMib), (entityName, DeviceFactSource.EntityMib), (known?.Name, DeviceFactSource.SysObjectId),
                (described?.Name, DeviceFactSource.SysDescr)),
            First((entityPart, DeviceFactSource.EntityMib), (known?.PartNumber, DeviceFactSource.SysObjectId), (described?.PartNumber, DeviceFactSource.SysDescr)),
            First((snmp.SerialNumber, DeviceFactSource.DeviceMib), (entity?.SerialNumber, DeviceFactSource.EntityMib)),
            First((snmp.Firmware, DeviceFactSource.DeviceMib), (entity?.SoftwareRevision, DeviceFactSource.EntityMib), (described?.Firmware, DeviceFactSource.SysDescr)));
    }

    /// <summary>Die eigenen Einträge vor den mitgelieferten: bei derselben sysObjectID gilt der eigene.</summary>
    public static IReadOnlyList<DeviceModelEntry> Combine(IReadOnlyList<DeviceModelEntry> own) => own.Count == 0 ? All : [.. own, .. All];

    /// <summary>Einträge als JSON-Array, im Format der Dateien in models; leer = null.</summary>
    public static string? ToJson(IReadOnlyList<DeviceModelEntry> entries) =>
        entries.Count == 0 ? null : JsonSerializer.Serialize(entries.Select(e => new { e.Oid, e.Name, e.PartNumber, e.Note }), Writing);

    /// <summary>
    /// Eigene Einträge aus Zeilen "sysObjectID = Modellname; Artikelnummer" (beides optional, eins davon nötig), sortiert nach
    /// sysObjectID. <paramref name="invalid"/> nennt die erste Zeile, die keine solche ist oder deren sysObjectID doppelt vorkommt.
    /// </summary>
    public static IReadOnlyList<DeviceModelEntry> ParseLines(string? text, out string? invalid)
    {
        invalid = null;
        var entries = new List<DeviceModelEntry>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;
            var equals = line.IndexOf('=');
            var oid = equals < 0 ? "" : Normalize(line[..equals]);
            var rest = equals < 0 ? "" : line[(equals + 1)..];
            var semicolon = rest.LastIndexOf(';');
            var name = (semicolon < 0 ? rest : rest[..semicolon]).Trim();
            var part = semicolon < 0 ? "" : rest[(semicolon + 1)..].Trim();
            if (!OidPattern().IsMatch(oid) || (name.Length == 0 && part.Length == 0) || entries.Any(e => e.Oid == oid))
            {
                invalid = line;
                return [];
            }
            entries.Add(new DeviceModelEntry { Oid = oid, Name = name.Length == 0 ? null : name, PartNumber = part.Length == 0 ? null : part });
        }
        return [.. entries.OrderBy(e => e.Oid, StringComparer.Ordinal)];
    }

    public static string ToLines(IReadOnlyList<DeviceModelEntry> entries) =>
        string.Join("\n", entries.Select(e => e.PartNumber is null ? $"{e.Oid} = {e.Name}" : $"{e.Oid} = {e.Name}; {e.PartNumber}"));

    /// <summary>Der Eintrag der Tabelle für eine sysObjectID; ein führender Punkt zählt nicht.</summary>
    public static DeviceModelEntry? Find(string? sysObjectId, IReadOnlyList<DeviceModelEntry>? table = null)
    {
        if (string.IsNullOrWhiteSpace(sysObjectId))
            return null;
        var oid = Normalize(sysObjectId);
        return (table ?? All).FirstOrDefault(e => e.Oid == oid);
    }

    /// <summary>Modell, Artikelnummer und Firmware aus der sysDescr bekannter Gerätefamilien; null, wenn kein Muster passt.</summary>
    public static SysDescrModel? Describe(string? sysDescr)
    {
        if (string.IsNullOrWhiteSpace(sysDescr))
            return null;
        var text = sysDescr.Trim();

        // Comware: in der ersten Zeile Version und Release, in der nächsten das Modell (sofern dort nicht schon das Copyright steht).
        if (Comware().Match(text) is { Success: true } comware)
        {
            var lines = text.Split('\n').Select(l => l.Trim()).ToList();
            var at = lines.FindIndex(l => l.Contains(comware.Groups["version"].Value, StringComparison.Ordinal));
            var line = at >= 0 && at + 1 < lines.Count && !lines[at + 1].StartsWith("Copyright", StringComparison.OrdinalIgnoreCase) ? lines[at + 1] : null;
            var part = line is null ? null : Sku().Match(line) is { Success: true } sku ? sku.Value : null;
            return new SysDescrModel(CleanName(line, part), part, $"{comware.Groups["version"].Value} Release {comware.Groups["release"].Value}");
        }

        // ProCurve/ArubaOS-Switch: "HP J9729A 2920-48G-POE+ Switch, revision WB.16.10.0012, ROM …"; ein Stack nennt keine Artikelnummer.
        if (ProCurve().Match(text) is { Success: true } procurve)
        {
            var part = procurve.Groups["sku"].Success ? procurve.Groups["sku"].Value : null;
            return new SysDescrModel(part is null ? null : CleanName(text, part), part, procurve.Groups["firmware"].Value);
        }

        // HP/HPE Web-Smart (1810, 1820, 1920 …): "HP 1820-24G Switch J9980A, PT.01.06, Linux …".
        if (WebSmart().Match(text) is { Success: true } smart)
        {
            var part = smart.Groups["sku"].Success ? smart.Groups["sku"].Value : null;
            var model = CleanName(smart.Groups["model"].Value, part);
            return new SysDescrModel(model is null ? null : $"{smart.Groups["vendor"].Value} {model}", part, smart.Groups["firmware"].Value);
        }
        return null;
    }

    /// <summary>
    /// Das Modell einer Sophos Firewall aus sfosDeviceType (Modell_Hardware_Betriebssystem): "XGS128_XN01_SFOS" wird
    /// "XGS 128", "XG86w_XN03_SFOS" wird "XG 86w"; andere Typen (virtuelle Geräte wie "SFVUNL_VM01_SFOS") bleiben, wie sie sind.
    /// </summary>
    public static string? SophosModel(string? deviceType)
    {
        var type = deviceType?.Trim().Split('_')[0];
        if (string.IsNullOrEmpty(type) || type.Any(char.IsWhiteSpace))
            return null;
        return SophosType().Match(type) is { Success: true } match ? $"{match.Groups["series"].Value} {match.Groups["size"].Value}" : type;
    }

    /// <summary>Ein Wort ohne Leerzeichen mit mindestens einer Ziffer gilt als Artikelnummer (JG963A, J9729A, WS-C2960X-48FPD-L).</summary>
    internal static string? PartNumberOf(string? modelName) =>
        modelName?.Trim() is { Length: >= 3 and <= 40 } text && !text.Any(char.IsWhiteSpace) && text.Any(char.IsDigit) ? text : null;

    /// <summary>
    /// Ein Modellname aus einer Beschreibung: ohne Versionsangabe ("Software Version …", ", revision …"), Klammern,
    /// Artikelnummer und ein "Switch" am Ende. Ohne Ziffer ist es kein Modellname ("Chassis", "Stack"), ebenso wenig ein
    /// solches Wort mit Nummer ("Chassis 1", "Unit 2"): Es verdeckte sonst das Modell aus der sysObjectID-Tabelle.
    /// </summary>
    internal static string? CleanName(string? text, string? partNumber = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var name = Tail().Replace(text, "");
        name = Parentheses().Replace(name, " ");
        if (!string.IsNullOrEmpty(partNumber))
            name = Regex.Replace(name, $@"(?<![\w-]){Regex.Escape(partNumber)}(?![\w-])", " ", RegexOptions.IgnoreCase);
        name = Spaces().Replace(name, " ").Trim().TrimEnd(',', ';').Trim();
        name = TrailingSwitch().Replace(name, "");
        return name.Any(char.IsDigit) && !GenericName().IsMatch(name) ? name : null;
    }

    /// <summary>Liest eine Datei der Tabelle (ein JSON-Array) und prüft jeden Eintrag.</summary>
    /// <exception cref="InvalidDataException">Die Datei ist kein Array von Einträgen oder ein Eintrag ist unvollständig.</exception>
    public static IReadOnlyList<DeviceModelEntry> Parse(string json, string file = "")
    {
        List<DeviceModelEntry>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<DeviceModelEntry>>(json, Options);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{file}: {e.Message}", e);
        }
        if (entries is null)
            throw new InvalidDataException($"{file}: no entries");
        var result = new List<DeviceModelEntry>();
        foreach (var entry in entries)
        {
            var oid = Normalize(entry.Oid);
            if (!OidPattern().IsMatch(oid))
                throw new InvalidDataException($"{file}: \"{entry.Oid}\" is not a numeric OID");
            if (string.IsNullOrWhiteSpace(entry.Name) && string.IsNullOrWhiteSpace(entry.PartNumber))
                throw new InvalidDataException($"{file}: {oid} has neither a name nor a part number");
            result.Add(new DeviceModelEntry { Oid = oid, Name = entry.Name?.Trim(), PartNumber = entry.PartNumber?.Trim(), Note = entry.Note, File = file });
        }
        return result;
    }

    private static string Normalize(string oid) => oid.Trim().TrimStart('.');

    private static DeviceFact? First(params (string? Value, DeviceFactSource Source)[] candidates) =>
        candidates.Where(c => !string.IsNullOrWhiteSpace(c.Value)).Select(c => new DeviceFact(c.Value!.Trim(), c.Source)).FirstOrDefault();

    private static IReadOnlyList<DeviceModelEntry> LoadEmbedded()
    {
        var assembly = typeof(DeviceModels).Assembly;
        var entries = new List<DeviceModelEntry>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            entries.AddRange(Parse(reader.ReadToEnd(), name[Prefix.Length..]));
        }
        return entries;
    }

    [GeneratedRegex(@"Comware[^\r\n]*?Software,\s*(?:Software\s+)?Version\s+(?<version>[^,\s]+),\s*Release\s+(?<release>[^,\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Comware();

    [GeneratedRegex(@"^(?:HPE?|Aruba|ProCurve)\s+(?:ProCurve\s+)?(?:(?<sku>J[A-Z0-9]{3,4}[AB])\s+)?[^,\r\n]*,\s*revision\s+(?<firmware>[^,\s]+)")]
    private static partial Regex ProCurve();

    [GeneratedRegex(@"^(?<vendor>HPE?)\s+(?:OfficeConnect\s+)?(?:Switch\s+)?(?<model>[^,\r\n]+?)(?:\s+Switch)?(?:\s+(?<sku>J[A-Z0-9]{3,4}[AB]))?\s*,\s*(?<firmware>[A-Z]{1,3}\.\d[\w.]*)\s*(?:,|$)")]
    private static partial Regex WebSmart();

    /// <summary>Eine HP/HPE-Artikelnummer wie J9980A, JG963A oder JL381A.</summary>
    [GeneratedRegex(@"(?<![\w-])J[A-Z0-9]{3,4}[AB](?![\w-])")]
    private static partial Regex Sku();

    [GeneratedRegex(@"\s*,?\s*\b(?:Software\s+Version|revision)\b.*$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Tail();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parentheses();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s+Switch$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingSwitch();

    /// <summary>Bezeichnungen eines Eintrags der ENTITY-MIB, die kein Modell nennen, auch mit Nummer.</summary>
    [GeneratedRegex(@"^(?:chassis|stack|switch|system|unit|member|slot|module|frame|board|device)(?:\s*(?:#|no\.?)?\s*\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex GenericName();

    [GeneratedRegex(@"^\d+(?:\.\d+)+$")]
    private static partial Regex OidPattern();

    // Baureihe in Großbuchstaben, dann die Größe, bei WLAN-Modellen mit kleinem "w" (XGS 87w).
    [GeneratedRegex(@"^(?<series>[A-Z]+)(?<size>\d+[a-z]*)$")]
    private static partial Regex SophosType();
}
