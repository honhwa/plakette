// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering.Images;

/// <summary>Grenzen beim Lesen von Bildern (Schutz vor riesigen oder bösartigen Dateien).</summary>
public static class ImageLimits
{
    /// <summary>Größte Bilddatei in Bytes (eingebettet, verknüpft oder aus Daten): 64 MiB.</summary>
    public const long MaxFileBytes = 64L * 1024 * 1024;

    /// <summary>Höchstens so viele Pixel hat eine dekodierte Rasterquelle (64 Mio., 256 MB BGRA); mehr ist ein Fehler.</summary>
    public const long MaxSourcePixels = 64_000_000;

    /// <summary>Höchstens so viele Pixel hat eine gerasterte Vektorseite (PDF, EMF/WMF); größere Ziele werden hochskaliert.</summary>
    public const long MaxVectorPixels = 64_000_000;

    /// <summary>Größte Seitenzahl, die bei TIFF und PDF gewählt werden kann.</summary>
    public const int MaxPage = 9999;

    /// <summary>Höchstens so viele Elemente hat ein SVG nach dem Auflösen aller Verweise (&lt;use&gt;).</summary>
    public const long MaxSvgElements = 200_000;

    /// <summary>Auflösung, wenn die Datei keine nennt (Bildschirm-Konvention 96 dpi, wie die meisten Programme).</summary>
    public const double DefaultDpi = 96;

    /// <summary>Höchstens 64 MiB in MB (für Meldungen).</summary>
    internal const int MaxFileMegabytes = (int)(MaxFileBytes / (1024 * 1024));

    /// <summary>Meldung „zu viele Pixel“ für eine Quelle der Größe <paramref name="width"/> × <paramref name="height"/>.</summary>
    internal static string TooManyPixels(long width, long height) =>
        string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_ImageSourceTooLarge, width, height, MaxSourcePixels / 1_000_000);

    /// <summary>Wirft <see cref="ImageDecodeException"/>, wenn die Größe ungültig ist oder <see cref="MaxSourcePixels"/> überschreitet.</summary>
    internal static void CheckPixels(long width, long height)
    {
        if (width <= 0 || height <= 0) throw ImageDecodeException.Damaged();
        if (width * height > MaxSourcePixels) throw new ImageDecodeException(TooManyPixels(width, height));
    }
}

/// <summary>Bilddaten lassen sich nicht lesen; die Meldung ist übersetzt und erscheint als Fehler am Objekt.</summary>
public sealed class ImageDecodeException : Exception
{
    /// <summary>Neue Ausnahme mit übersetzter Meldung.</summary>
    public ImageDecodeException(string message) : base(message)
    {
    }

    /// <summary>Neue Ausnahme mit übersetzter Meldung und innerer Ausnahme.</summary>
    public ImageDecodeException(string message, Exception inner) : base(message, inner)
    {
    }

    /// <summary>„Die Bilddaten sind beschädigt oder unvollständig.“</summary>
    internal static ImageDecodeException Damaged(Exception? inner = null) =>
        inner is null ? new ImageDecodeException(ImageStrings.Image_Error_Damaged) : new ImageDecodeException(ImageStrings.Image_Error_Damaged, inner);
}

/// <summary>
/// Ein gelesenes Bild (Raster oder Vektor) mit seiner natürlichen Größe. Zeichnet sich ganz in ein Zielrechteck –
/// Vektoren (SVG, PDF, EMF/WMF) in der Auflösung der Zeichenfläche, also im Druck scharf. Unveränderlich und von mehreren
/// Threads gleichzeitig nutzbar; der Zwischenspeicher (<see cref="ImageCache"/>) gibt es frei.
/// </summary>
internal abstract class DecodedImage : IDisposable
{
    /// <summary>Format der Quelle.</summary>
    public abstract ImageFormat Format { get; }

    /// <summary>Breite in Pixeln (Vektor: bei 96 dpi).</summary>
    public abstract int PixelWidth { get; }

    /// <summary>Höhe in Pixeln (Vektor: bei 96 dpi).</summary>
    public abstract int PixelHeight { get; }

    /// <summary>Natürliche Breite in mm (aus der Auflösung der Datei, sonst 96 dpi).</summary>
    public abstract double WidthMm { get; }

    /// <summary>Natürliche Höhe in mm.</summary>
    public abstract double HeightMm { get; }

    /// <summary>Vektorbild (in jeder Größe scharf).</summary>
    public virtual bool IsVector => false;

    /// <summary>Seiten der Datei (TIFF, PDF), sonst 1.</summary>
    public int PageCount { get; init; } = 1;

    /// <summary>Speicher in Bytes (für den Zwischenspeicher).</summary>
    public abstract long Bytes { get; }

    private int _lineArt;

    /// <summary>
    /// Strichzeichnung oder Logo (für <see cref="Model.DitherMode.Auto"/>): in einer Stichprobe von höchstens 128 × 128
    /// Pixeln (auf Weiß, ohne Glätten) decken die 16 häufigsten Farben mindestens 90 % ab. Fotos und Verläufe haben
    /// viel mehr Farben. Einmal je Bild berechnet.
    /// </summary>
    public bool IsLineArt
    {
        get
        {
            if (_lineArt == 0) _lineArt = AnalyzeLineArt() ? 1 : 2;
            return _lineArt == 1;
        }
    }

    private bool AnalyzeLineArt()
    {
        double scale = Math.Min(1, 128.0 / Math.Max(PixelWidth, PixelHeight));
        int w = Math.Max(1, (int)Math.Round(PixelWidth * scale)), h = Math.Max(1, (int)Math.Round(PixelHeight * scale));
        using var sample = LabelRenderer.Allocate(w, h, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(sample))
        {
            canvas.Clear(SKColors.White);
            DrawSample(canvas, new SKRect(0, 0, w, h));
            canvas.Flush();
        }
        var counts = new Dictionary<int, int>();
        var pixels = sample.GetPixelSpan();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * sample.RowBytes + x * 4;
                // 5 Bit je Kanal: kleine Abweichungen (JPEG) zählen als dieselbe Farbe
                int key = (pixels[i] >> 3) | ((pixels[i + 1] >> 3) << 5) | ((pixels[i + 2] >> 3) << 10);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        long top = counts.Values.OrderByDescending(c => c).Take(16).Sum();
        return top >= 0.9 * w * h;
    }

    /// <summary>Zeichnet die Stichprobe für <see cref="IsLineArt"/> (Raster ohne Glätten).</summary>
    protected virtual void DrawSample(SKCanvas canvas, SKRect dest) => Draw(canvas, dest);

    /// <summary>Zeichnet das ganze Bild in <paramref name="dest"/> (in Koordinaten der Zeichenfläche).</summary>
    public abstract void Draw(SKCanvas canvas, SKRect dest);

    /// <inheritdoc/>
    public abstract void Dispose();

    /// <summary>mm aus Pixeln und dpi (ungültige dpi: 96).</summary>
    internal static double ToMm(int pixels, double? dpi) =>
        pixels * 25.4 / (dpi is { } d && double.IsFinite(d) && d >= 1 && d <= 100_000 ? d : ImageLimits.DefaultDpi);
}

/// <summary>Rasterbild (unveränderliches <see cref="SKImage"/> mit vormultipliziertem Alpha).</summary>
internal sealed class RasterImage : DecodedImage
{
    private static readonly SKSamplingOptions s_sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private readonly SKImage _image;
    private readonly ImageFormat _format;

    public RasterImage(SKImage image, ImageFormat format, double? dpiX, double? dpiY)
    {
        _image = image;
        _format = format;
        WidthMm = ToMm(image.Width, dpiX);
        HeightMm = ToMm(image.Height, dpiY ?? dpiX);
    }

    /// <summary>Übernimmt die Pixel von <paramref name="bitmap"/> (BGRA) ohne Kopie; das Bitmap gehört danach dem Bild.</summary>
    public static RasterImage FromBitmap(SKBitmap bitmap, ImageFormat format, double? dpiX, double? dpiY, int pageCount = 1)
    {
        bitmap.SetImmutable();
        var image = SKImage.FromBitmap(bitmap) ?? throw ImageDecodeException.Damaged();
        // SKImage.FromBitmap teilt die Pixel des unveränderlichen Bitmaps; das Bitmap selbst wird nicht mehr gebraucht
        bitmap.Dispose();
        return new RasterImage(image, format, dpiX, dpiY) { PageCount = pageCount };
    }

    /// <summary>Bild aus BGRA-Pixeln (nicht vormultipliziert), Zeilen ohne Lücke.</summary>
    public static RasterImage FromBgra(byte[] pixels, int width, int height, ImageFormat format, double? dpiX, double? dpiY, bool hasAlpha, int pageCount = 1)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, hasAlpha ? SKAlphaType.Unpremul : SKAlphaType.Opaque);
        var bitmap = LabelRenderer.Allocate(width, height, hasAlpha ? SKAlphaType.Premul : SKAlphaType.Opaque);
        try
        {
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                using var source = new SKPixmap(info, handle.AddrOfPinnedObject(), width * 4);
                if (!source.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes)) throw ImageDecodeException.Damaged();
            }
            finally
            {
                handle.Free();
            }
            bitmap.NotifyPixelsChanged();
            return FromBitmap(bitmap, format, dpiX, dpiY, pageCount);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    public override ImageFormat Format => _format;
    public override int PixelWidth => _image.Width;
    public override int PixelHeight => _image.Height;
    public override double WidthMm { get; }
    public override double HeightMm { get; }
    public override long Bytes => (long)_image.Width * _image.Height * 4;

    /// <summary>Das Bild (Tests).</summary>
    internal SKImage Image => _image;

    public override void Draw(SKCanvas canvas, SKRect dest)
    {
        using var paint = new SKPaint();
        canvas.DrawImage(_image, new SKRect(0, 0, _image.Width, _image.Height), dest, s_sampling, paint);
    }

    protected override void DrawSample(SKCanvas canvas, SKRect dest)
    {
        using var paint = new SKPaint();
        canvas.DrawImage(_image, new SKRect(0, 0, _image.Width, _image.Height), dest, new SKSamplingOptions(SKFilterMode.Nearest), paint);
    }

    public override void Dispose() => _image.Dispose();
}

/// <summary>Vektorbild als Skia-Aufzeichnung (SVG): wird bei jeder Größe neu gerastert.</summary>
internal sealed class PictureImage : DecodedImage
{
    private readonly SKPicture _picture;
    private readonly SKRect _bounds;
    private readonly IDisposable? _owner;

    /// <summary>Neues Vektorbild; <paramref name="owner"/> (z. B. das SKSvg, dem die Aufzeichnung gehört) wird mit freigegeben.</summary>
    public PictureImage(SKPicture picture, SKRect bounds, ImageFormat format, IDisposable? owner = null)
    {
        _picture = picture;
        _owner = owner;
        _bounds = bounds;
        Format = format;
        // SVG-Längen in CSS-Pixeln: 96 je Zoll
        WidthMm = bounds.Width * 25.4 / 96;
        HeightMm = bounds.Height * 25.4 / 96;
    }

    public override ImageFormat Format { get; }
    public override int PixelWidth => Math.Max(1, (int)Math.Ceiling(_bounds.Width));
    public override int PixelHeight => Math.Max(1, (int)Math.Ceiling(_bounds.Height));
    public override double WidthMm { get; }
    public override double HeightMm { get; }
    public override bool IsVector => true;
    public override long Bytes => Math.Max(1024, _picture.ApproximateBytesUsed);

    public override void Draw(SKCanvas canvas, SKRect dest)
    {
        if (_bounds.Width <= 0 || _bounds.Height <= 0) return;
        canvas.Save();
        canvas.ClipRect(dest);
        canvas.Translate(dest.Left, dest.Top);
        canvas.Scale(dest.Width / _bounds.Width, dest.Height / _bounds.Height);
        canvas.Translate(-_bounds.Left, -_bounds.Top);
        canvas.DrawPicture(_picture);
        canvas.Restore();
    }

    public override void Dispose()
    {
        if (_owner is null) _picture.Dispose();
        else _owner.Dispose();
    }
}

/// <summary>
/// Vektorbild, das eine fremde Bibliothek in Pixeln liefert (PDF-Seite, EMF/WMF): beim Zeichnen in der Größe des Ziels
/// auf der Zeichenfläche gerastert (höchstens <see cref="ImageLimits.MaxVectorPixels"/>, darüber hochskaliert). Die letzte
/// Rasterung bleibt gemerkt (Streifen derselben Zeichnung brauchen sie mehrmals).
/// </summary>
internal abstract class RasterizedVectorImage : DecodedImage
{
    private static readonly SKSamplingOptions s_sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private readonly Lock _gate = new();
    private SKImage? _last;
    private SKSizeI _lastSize;

    public override bool IsVector => true;

    /// <summary>Rastert das ganze Bild in <paramref name="width"/> × <paramref name="height"/> Pixel (BGRA, nicht vormultipliziert oder deckend).</summary>
    protected abstract SKBitmap Rasterize(int width, int height);

    public override long Bytes => 64 * 1024 + (long)_lastSize.Width * _lastSize.Height * 4;

    public override void Draw(SKCanvas canvas, SKRect dest)
    {
        var device = canvas.TotalMatrix.MapRect(dest);
        double width = Math.Max(1, Math.Ceiling(Math.Abs(device.Width))), height = Math.Max(1, Math.Ceiling(Math.Abs(device.Height)));
        double scale = Math.Min(1, Math.Sqrt(ImageLimits.MaxVectorPixels / (width * height)));
        var size = new SKSizeI(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
        SKImage image;
        lock (_gate)
        {
            if (_last is null || _lastSize != size)
            {
                _last?.Dispose();
                _last = null;
                var bitmap = Rasterize(size.Width, size.Height);
                bitmap.SetImmutable();
                _last = SKImage.FromBitmap(bitmap);
                bitmap.Dispose();
                _lastSize = size;
            }
            // Eine eigene Referenz für das Zeichnen außerhalb der Sperre wäre nötig, wenn ein anderer Thread gleichzeitig
            // in anderer Größe rastert – deshalb wird unter der Sperre gezeichnet
            image = _last!;
            using var paint = new SKPaint();
            canvas.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), dest, s_sampling, paint);
        }
    }

    public override void Dispose()
    {
        lock (_gate)
        {
            _last?.Dispose();
            _last = null;
        }
    }
}
