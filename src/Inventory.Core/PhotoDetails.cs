namespace Inventory.Core;

/// <summary>
/// Führt zusammen, was die KI auf dem ganzen Foto und danach auf dem vergrößerten Ausschnitt eines Geräts gelesen hat. Der
/// Ausschnitt zeigt kleine Schrift besser. Manche Modelle setzen den Rahmen aber daneben; dann zeigt er ein anderes Gerät, und
/// dessen Werte dürfen nicht hier landen.
/// </summary>
public static class PhotoDetails
{
    /// <param name="seen">Das Gerät, wie es auf dem ganzen Foto gelesen wurde.</param>
    /// <param name="others">Die übrigen Geräte des Fotos.</param>
    /// <param name="detail">Was auf dem Ausschnitt gelesen wurde.</param>
    /// <returns>Die besseren Werte; bestätigt der Ausschnitt das Gerät nicht, die bisherigen ohne Rahmen.</returns>
    public static PhotoLabel Merge(PhotoLabel seen, IEnumerable<PhotoLabel> others, PhotoReading detail)
    {
        var neighbours = others.ToList();
        var candidates = detail.Devices.Where(d => !neighbours.Any(o => SharesNumber(o, d) && !SharesNumber(seen, d)))
            .Select(d => WithoutForeign(d, seen, neighbours)).ToList();
        // War vorher nichts zu lesen, bestätigt auch nichts: Dann zählt nur eine eindeutige Antwort.
        var better = seen.Empty ? (detail.Devices.Count == 1 ? candidates.SingleOrDefault() : null) : candidates.FirstOrDefault(d => Confirms(seen, d));
        if (better is null)
            return seen with { Box = null };
        return new PhotoLabel(better.Manufacturer ?? seen.Manufacturer, better.Model ?? seen.Model, better.PartNumber ?? seen.PartNumber,
            better.SerialNumber ?? seen.SerialNumber, better.InventoryNumber ?? seen.InventoryNumber, better.Name ?? seen.Name,
            better.Ips.Count > 0 ? better.Ips : seen.Ips, better.Macs.Count > 0 ? better.Macs : seen.Macs, seen.Box);
    }

    /// <summary>
    /// Ohne die Nummern und Adressen, die nur ein Nachbar hat: Am Rand des Ausschnitts ist er mit zu sehen, und manche Antwort
    /// mischt beide.
    /// </summary>
    private static PhotoLabel WithoutForeign(PhotoLabel detail, PhotoLabel seen, IReadOnlyCollection<PhotoLabel> neighbours)
    {
        string? Code(Func<PhotoLabel, string?> value) =>
            !PhotoFindings.SameCode(value(seen), value(detail)) && neighbours.Any(n => PhotoFindings.SameCode(value(n), value(detail))) ? null : value(detail);
        IReadOnlyList<string> Addresses(Func<PhotoLabel, IReadOnlyList<string>> values) =>
            [.. values(detail).Where(v => values(seen).Contains(v) || !neighbours.Any(n => values(n).Contains(v)))];
        return detail with
        {
            SerialNumber = Code(l => l.SerialNumber), InventoryNumber = Code(l => l.InventoryNumber),
            IpAddresses = Addresses(l => l.Ips), MacAddresses = Addresses(l => l.Macs),
        };
    }

    /// <summary>Beide zeigen dasselbe Gerät. Nummern und Adressen entscheiden vor Modell und Name. Der Hersteller genügt nur, wenn
    /// vorher nichts anderes zu lesen war: Sonst müsste der Ausschnitt auch davon etwas zeigen, und im Schrank ist oft alles von einem.</summary>
    private static bool Confirms(PhotoLabel seen, PhotoLabel detail) =>
        Any(Similar(seen.SerialNumber, detail.SerialNumber), Similar(seen.InventoryNumber, detail.InventoryNumber), Overlap(seen.Ips, detail.Ips), Overlap(seen.Macs, detail.Macs))
        ?? Any(Similar(seen.Model, detail.Model), Similar(seen.PartNumber, detail.PartNumber), Similar(seen.Name, detail.Name))
        ?? ((seen with { Manufacturer = null }).Empty && Similar(seen.Manufacturer, detail.Manufacturer) == true);

    /// <summary>true, wenn etwas übereinstimmt; false, wenn sich nur Verschiedenes gegenübersteht; null ohne Vergleich.</summary>
    private static bool? Any(params ReadOnlySpan<bool?> results)
    {
        bool? any = null;
        foreach (var result in results)
            any = result is null ? any : any == true || result.Value;
        return any;
    }

    private static bool? Overlap(IReadOnlyList<string> a, IReadOnlyList<string> b) => a.Count == 0 || b.Count == 0 ? null : a.Any(b.Contains);

    private static bool SharesNumber(PhotoLabel a, PhotoLabel b) => PhotoFindings.SameCode(a.SerialNumber, b.SerialNumber)
        || PhotoFindings.SameCode(a.InventoryNumber, b.InventoryNumber) || Overlap(a.Ips, b.Ips) == true || Overlap(a.Macs, b.Macs) == true;

    /// <summary>Gleich bis auf Lesefehler: höchstens zwei Zeichen, bei kurzen Angaben eines oder keines.</summary>
    private static bool? Similar(string? a, string? b)
    {
        var (x, y) = (PhotoFindings.Code(a), PhotoFindings.Code(b));
        if (x.Length == 0 || y.Length == 0)
            return null;
        var shorter = Math.Min(x.Length, y.Length);
        if (shorter >= 3 && (x.Contains(y) || y.Contains(x)))
            return true;
        return Distance(x, y) <= (shorter < 4 ? 0 : shorter <= 6 ? 1 : 2);
    }

    /// <summary>Wie viele Zeichen sich unterscheiden, fehlen oder zu viel sind (Levenshtein).</summary>
    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var (diagonal, left) = (row[0], i);
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                left = Math.Min(Math.Min(left, row[j]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                (diagonal, row[j]) = (row[j], left);
            }
        }
        return row[^1];
    }
}
