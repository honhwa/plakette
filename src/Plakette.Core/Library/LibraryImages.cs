// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Core.Library;

/// <summary>Bildvergleich zweier Etiketten im Druckraster (1 Bit, ein Pixel je Druckerpunkt).</summary>
/// <param name="Before">Druckbild der ersten Fassung (PNG).</param>
/// <param name="After">Druckbild der zweiten Fassung (PNG).</param>
/// <param name="Difference">
/// Unterschiedsbild (PNG): in beiden schwarz = grau, nur in der ersten = rot (entfernt), nur in der zweiten = grün
/// (hinzugekommen), sonst weiß.
/// </param>
/// <param name="Removed">Punkte, die nur die erste Fassung druckt.</param>
/// <param name="Added">Punkte, die nur die zweite Fassung druckt.</param>
/// <param name="Width">Breite des Unterschiedsbilds in Punkten.</param>
/// <param name="Height">Höhe in Punkten.</param>
public sealed record LabelImageDifference(byte[] Before, byte[] After, byte[] Difference, long Removed, long Added, int Width, int Height)
{
    /// <summary>Drucken beide Fassungen genau dasselbe Bild?</summary>
    public bool Same => Removed == 0 && Added == 0;
}

/// <summary>Bilder für die Bibliothek: Vorschaubilder und der Bildvergleich zweier Fassungen (Vorschau = Druck).</summary>
public static class LibraryImages
{
    /// <summary>Farbe für Punkte, die nur die erste Fassung druckt.</summary>
    public static readonly SKColor RemovedColor = new(0xD1, 0x34, 0x38);

    /// <summary>Farbe für Punkte, die nur die zweite Fassung druckt.</summary>
    public static readonly SKColor AddedColor = new(0x10, 0x7C, 0x10);

    /// <summary>Farbe für Punkte, die beide drucken.</summary>
    public static readonly SKColor SameColor = new(0x60, 0x60, 0x60);

    /// <summary>
    /// Vorschaubild wie der Druck (ohne Fehlermarken), längere Kante höchstens <paramref name="maxSize"/> Pixel; Werte wie im
    /// Designer (Standardwerte, Startwerte, Zeit der Uhr). null, wenn es sich nicht zeichnen lässt. Wirft nie.
    /// </summary>
    public static byte[]? Thumbnail(LabelDocument document, int maxSize, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(document);
        // SEC-001: Vorschaubilder der Bibliothek nie mit Zugriff auf andere Rechner
        using var localOnly = Security.PathGuard.LocalOnly();
        try
        {
            var setup = document.Setup;
            double widthDots = Units.ToDots(setup.WidthMm, setup.Dpi), heightDots = Units.ToDots(setup.HeightMm, setup.Dpi);
            double scale = Math.Min(1, Math.Max(1, maxSize) / Math.Max(1, Math.Max(widthDots, heightDots)));
            var data = new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(), clock).Resolve(0);
            using var bitmap = LabelRenderer.Render(document, data, new RenderOptions { Scale = scale, ShowErrors = false });
            return Encode(bitmap);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InsufficientMemoryException or NotSupportedException
                                       or FormatException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Vergleicht die Druckbilder von <paramref name="before"/> und <paramref name="after"/> Punkt für Punkt (Werte wie im
    /// Designer, gleiche Uhr für beide). Sind die Größen verschieden, gilt die größere; außerhalb eines Etiketts ist weiß.
    /// </summary>
    /// <exception cref="InvalidOperationException">Ein Etikett lässt sich nicht zeichnen (übersetzte Meldung).</exception>
    public static LabelImageDifference Compare(LabelDocument before, LabelDocument after, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(clock);
        // Eine Uhr mit festem Zeitpunkt für beide, damit Datum/Uhrzeit keinen Unterschied vortäuschen
        var fixedClock = new FixedClock(clock.Now);
        using var a = RenderPrint(before, fixedClock);
        using var b = RenderPrint(after, fixedClock);
        int width = Math.Max(a.Width, b.Width), height = Math.Max(a.Height, b.Height);
        using var diff = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        long removed = 0, added = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool inA = Black(a, x, y), inB = Black(b, x, y);
                SKColor color;
                if (inA && inB) color = SameColor;
                else if (inA) { color = RemovedColor; removed++; }
                else if (inB) { color = AddedColor; added++; }
                else color = SKColors.White;
                diff.SetPixel(x, y, color);
            }
        }
        return new LabelImageDifference(Encode(a), Encode(b), Encode(diff), removed, added, width, height);
    }

    /// <summary>Das Druckbild (1 Bit, Maßstab 1, nur was gedruckt wird).</summary>
    private static SKBitmap RenderPrint(LabelDocument document, IClock clock)
    {
        var data = new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(), clock).Resolve(0);
        return LabelRenderer.Render(document, data, new RenderOptions { Scale = 1, MonochromeThreshold = 128, ShowErrors = false });
    }

    private static bool Black(SKBitmap bitmap, int x, int y) =>
        x < bitmap.Width && y < bitmap.Height && bitmap.GetPixel(x, y) is var c && c.Red < 128;

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
