using System.Buffers.Binary;

namespace Inventory.Core;

/// <summary>
/// Prüft ein JPEG und entfernt, was nicht zum Bild gehört: Fotos vom Telefon tragen Standort, Gerät und Vorschaubild in EXIF und
/// XMP. Ohne Bildbibliothek; die Bilddaten selbst bleiben unverändert.
/// </summary>
public static class JpegFile
{
    /// <summary>Mehr nimmt kein Browser sinnvoll entgegen; schützt vor Dateien, die beim Anzeigen den Speicher füllen.</summary>
    public const long MaxPixels = 50_000_000;

    /// <returns>Das bereinigte Bild und seine Größe.</returns>
    /// <exception cref="InvalidDataException">Kein (vollständiges) JPEG oder zu viele Pixel.</exception>
    public static (byte[] Data, int Width, int Height) Clean(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
            throw new InvalidDataException("Not a JPEG.");
        using var result = new MemoryStream(data.Length);
        result.Write(data[..2]);
        int width = 0, height = 0;
        var i = 2;
        while (true)
        {
            // Füllbytes vor einer Marke sind erlaubt.
            while (i + 1 < data.Length && data[i] == 0xFF && data[i + 1] == 0xFF)
                i++;
            if (i + 4 > data.Length || data[i] != 0xFF)
                throw new InvalidDataException("Damaged JPEG.");
            var marker = data[i + 1];
            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD9))
                throw new InvalidDataException("Damaged JPEG.");
            var length = BinaryPrimitives.ReadUInt16BigEndian(data[(i + 2)..]);
            if (length < 2 || i + 2 + length > data.Length)
                throw new InvalidDataException("Damaged JPEG.");
            var segment = data.Slice(i, 2 + length);
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (length < 8)
                    throw new InvalidDataException("Damaged JPEG.");
                height = BinaryPrimitives.ReadUInt16BigEndian(segment[5..]);
                width = BinaryPrimitives.ReadUInt16BigEndian(segment[7..]);
                if (width == 0 || height == 0)
                    throw new InvalidDataException("JPEG without size.");
                if ((long)width * height > MaxPixels)
                    throw new InvalidDataException("The image has too many pixels.");
            }
            if (!IsMetadata(marker))
                result.Write(segment);
            i += segment.Length;
            if (marker != 0xDA)
                continue;
            // Ab hier Bilddaten bis zum Ende; was hinter der Endmarke steht (z. B. das Video eines Live-Fotos), fällt weg.
            var end = data[i..].LastIndexOf([(byte)0xFF, (byte)0xD9]);
            if (width == 0 || end < 0)
                throw new InvalidDataException("Damaged JPEG.");
            result.Write(data.Slice(i, end + 2));
            return (result.ToArray(), width, height);
        }
    }

    /// <summary>APP1 bis APP15 und Kommentare, außer dem Farbprofil (APP2) und Adobes Angabe zum Farbraum (APP14), ohne die das Bild falsche Farben hätte.</summary>
    private static bool IsMetadata(byte marker) => marker == 0xFE || marker is >= 0xE1 and <= 0xEF and not (0xE2 or 0xEE);
}
