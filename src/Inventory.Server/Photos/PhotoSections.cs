using Inventory.Core;
using SkiaSharp;

namespace Inventory.Server.Photos;

/// <summary>Schneidet einzelne Geräte aus einem Foto und vergrößert sie, damit ein Modell auch kleine Schrift lesen kann.</summary>
public sealed class PhotoSections : IDisposable
{
    /// <summary>Etwas Umgebung dazu, in Tausendsteln: Die Rahmen der Modelle sitzen nicht auf den Punkt.</summary>
    private const int Margin = 20;
    private const float MaxZoom = 2;
    private const int MaxEdge = 3200;
    /// <summary>Füllt ein Gerät das Foto schon, bringt ein Ausschnitt nichts.</summary>
    private const double MaxShare = 0.5;

    private readonly SKBitmap _photo;

    private PhotoSections(SKBitmap photo) => _photo = photo;

    /// <summary>null, wenn sich das Bild nicht öffnen lässt.</summary>
    public static PhotoSections? Open(byte[] jpeg)
    {
        // Decode meldet manche kaputten Dateien als Ausnahme, andere mit null.
        try
        {
            return SKBitmap.Decode(jpeg) is { } bitmap ? new(bitmap) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static bool Worthwhile(PhotoBox box) => box.Share <= MaxShare;

    /// <summary>Der Ausschnitt als JPEG.</summary>
    public byte[] Cut(PhotoBox box)
    {
        var area = new SKRectI(At(box.Left - Margin, _photo.Width), At(box.Top - Margin, _photo.Height), At(box.Right + Margin, _photo.Width), At(box.Bottom + Margin, _photo.Height));
        var zoom = Math.Min(MaxZoom, (float)MaxEdge / Math.Max(area.Width, area.Height));
        using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, (int)(area.Width * zoom)), Math.Max(1, (int)(area.Height * zoom)), SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var photo = SKImage.FromPixels(_photo.PeekPixels());
        surface.Canvas.DrawImage(photo, area, new SKRect(0, 0, area.Width * zoom, area.Height * zoom), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var section = surface.Snapshot();
        using var data = section.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static int At(int position, int size) => (int)((long)Math.Clamp(position, 0, PhotoBox.Scale) * size / PhotoBox.Scale);

    public void Dispose() => _photo.Dispose();
}
