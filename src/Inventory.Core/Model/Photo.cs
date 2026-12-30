namespace Inventory.Core.Model;

/// <summary>
/// Ein Foto von Geräten im Schrank (Typenschild, Aufkleber, ganzes Rack). Die Bilddatei liegt im Ordner "photos" des
/// Datenverzeichnisses und heißt nach ihrem Inhalt (<see cref="Hash"/>); dasselbe Bild gibt es deshalb nur einmal.
/// </summary>
public class Photo
{
    public int Id { get; set; }
    /// <summary>SHA-256 der gespeicherten Datei (Hex, klein).</summary>
    public required string Hash { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public long Bytes { get; set; }
    /// <summary>Dateiname beim Hochladen, für die Anzeige.</summary>
    public string? OriginalName { get; set; }
    public string? Caption { get; set; }
    /// <summary>Änderungszeit der hochgeladenen Datei, bei Kameras die Aufnahme; null = unbekannt.</summary>
    public DateTime? TakenUtc { get; set; }
    public DateTime UploadedUtc { get; set; } = DateTime.UtcNow;
    public string? UploadedBy { get; set; }
    public List<PhotoLink> Links { get; set; } = [];

    /// <summary>
    /// Dateiname zu einem gespeicherten <see cref="Hash"/>; null, wenn er keiner ist. Der Wert kommt aus der Datenbank, auch aus
    /// einer importierten: Mit "../" darin zeigte er sonst auf fremde Dateien.
    /// </summary>
    public static string? FileName(string hash, bool thumbnail = false) =>
        hash.Length == 64 && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? hash + (thumbnail ? ".thumb.jpg" : ".jpg") : null;
}

/// <summary>
/// Was auf dem Foto zu sehen ist: ein Netzwerkgerät oder ein Rechner, genau eines von beiden. Verschwindet es, verschwindet nur
/// die Zuordnung; das Foto bleibt.
/// </summary>
public class PhotoLink
{
    public int Id { get; set; }
    public int PhotoId { get; set; }
    public int? NetworkDeviceId { get; set; }
    public NetworkDevice? NetworkDevice { get; set; }
    public int? ComputerId { get; set; }
    public Computer? Computer { get; set; }
}
