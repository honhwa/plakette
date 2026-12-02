// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>Wo das Bild in der Zeichnung liegt (in Punkten der ungedrehten Zeichnung).</summary>
/// <param name="Width">Breite der Zeichnung.</param>
/// <param name="Height">Höhe der Zeichnung.</param>
/// <param name="Dest">Rechteck des ganzen Bildes (kann über die Zeichnung hinausragen; beschnitten wird an der Zeichnung).</param>
/// <param name="Tile">Gekachelt: <paramref name="Dest"/> ist die erste Kachel oben links.</param>
internal readonly record struct ImagePlacement(int Width, int Height, SKRect Dest, bool Tile)
{
    /// <summary>
    /// Lage eines Bildes der natürlichen Größe <paramref name="naturalWidth"/> × <paramref name="naturalHeight"/> (Punkte) im
    /// Rahmen <paramref name="frameWidth"/> × <paramref name="frameHeight"/>. Beschnitten (<paramref name="clip"/>) bleibt die
    /// Zeichnung so groß wie der Rahmen; sonst wächst sie bei Originalgröße und proportional füllend auf das Bild (der
    /// Ankerpunkt bleibt stehen). Bei Originalgröße im Rahmen bestimmt der Ankerpunkt, wo das Bild im Rahmen liegt.
    /// </summary>
    public static ImagePlacement Compute(int frameWidth, int frameHeight, double naturalWidth, double naturalHeight, ImageFit fit, bool clip, AnchorPoint anchor)
    {
        double nw = Math.Max(1e-3, naturalWidth), nh = Math.Max(1e-3, naturalHeight);
        double w = frameWidth, h = frameHeight;
        switch (fit)
        {
            case ImageFit.Proportional:
            {
                double s = Math.Min(w / nw, h / nh), dw = nw * s, dh = nh * s;
                return new ImagePlacement(frameWidth, frameHeight, SKRect.Create((float)((w - dw) / 2), (float)((h - dh) / 2), (float)dw, (float)dh), false);
            }
            case ImageFit.ProportionalFill:
            {
                double s = Math.Max(w / nw, h / nh), dw = nw * s, dh = nh * s;
                if (clip) return new ImagePlacement(frameWidth, frameHeight, SKRect.Create((float)((w - dw) / 2), (float)((h - dh) / 2), (float)dw, (float)dh), false);
                return Grown(dw, dh);
            }
            case ImageFit.KeepOriginal:
            {
                if (!clip) return Grown(nw, nh);
                var (fx, fy) = ItemGeometry.AnchorFraction(anchor);
                return new ImagePlacement(frameWidth, frameHeight, SKRect.Create((float)(fx * (w - nw)), (float)(fy * (h - nh)), (float)nw, (float)nh), false);
            }
            case ImageFit.Tile:
                return new ImagePlacement(frameWidth, frameHeight, SKRect.Create(0, 0, (float)nw, (float)nh), true);
            default:
                return new ImagePlacement(frameWidth, frameHeight, SKRect.Create(0, 0, frameWidth, frameHeight), false);
        }

        static ImagePlacement Grown(double dw, double dh)
        {
            int gw = Math.Max(1, (int)Math.Round(dw, MidpointRounding.AwayFromZero)), gh = Math.Max(1, (int)Math.Round(dh, MidpointRounding.AwayFromZero));
            return new ImagePlacement(gw, gh, SKRect.Create(0, 0, gw, gh), false);
        }
    }
}

/// <summary>
/// Zeichnet ein gelesenes Bild als 1-Bit-Grafik – so, wie es gedruckt wird: an seinen Platz gelegt
/// (<see cref="ImagePlacement"/>), gespiegelt, auf Weiß, eingefärbt und mit Schwelle, Floyd-Steinberg oder geordnetem
/// Raster gewandelt (<see cref="ImageBits"/>). Gewandelt wird nur, was im sichtbaren Bereich der Zeichenfläche liegt, und
/// das in Streifen – der Speicher bleibt so auch bei einem riesigen Bild klein. Floyd-Steinberg braucht dazu alles oberhalb
/// und links davon.
/// </summary>
internal sealed class ImagePainter : IDisposable
{
    /// <summary>Pixel je Streifen beim Skalieren und Zeichnen (etwa 16 MB).</summary>
    private const int StripPixels = 4 * 1024 * 1024;

    private ImageCache.Lease? _lease;
    private readonly ImagePlacement _placement;
    private readonly bool _mirrorX, _mirrorY;
    private readonly int _threshold;
    private readonly DitherMode _mode;
    private readonly SKColor? _colorize;
    private readonly int _quarterTurns;
    private readonly SKPath? _clip;
    private SKImage? _tile;

    /// <param name="lease">Das Bild.</param>
    /// <param name="placement">Lage in der Zeichnung.</param>
    /// <param name="mirrorX">Waagerecht spiegeln.</param>
    /// <param name="mirrorY">Senkrecht spiegeln.</param>
    /// <param name="threshold">Schwelle 0 … 255.</param>
    /// <param name="mode">Raster; <see cref="DitherMode.Auto"/> wählt nach dem Bild (<see cref="DecodedImage.IsLineArt"/>).</param>
    /// <param name="colorize">Farbe beim Einfärben; null = nicht einfärben.</param>
    /// <param name="quarterTurns">Drehung des Bildes in Vierteldrehungen (Hintergrund).</param>
    /// <param name="clip">Beschnittkonturen in Punkten der Zeichnung (gehört danach dem Maler); null = keine.</param>
    public ImagePainter(ImageCache.Lease lease, ImagePlacement placement, bool mirrorX, bool mirrorY, int threshold, DitherMode mode, SKColor? colorize,
        int quarterTurns = 0, SKPath? clip = null)
    {
        _lease = lease;
        _placement = placement;
        _mirrorX = mirrorX;
        _mirrorY = mirrorY;
        _threshold = Math.Clamp(threshold, 0, 255);
        _clip = clip;
        _mode = mode == DitherMode.Auto ? (lease.Image.IsLineArt ? DitherMode.Threshold : DitherMode.FloydSteinberg) : mode;
        _colorize = colorize;
        _quarterTurns = ((quarterTurns % 4) + 4) % 4;
    }

    public DecodedImage Image => (_lease ?? throw new ObjectDisposedException(nameof(ImagePainter))).Image;

    /// <summary>Die Rasterart, mit der gezeichnet wird (nach dem Auflösen von <see cref="DitherMode.Auto"/>).</summary>
    public DitherMode Mode => _mode;

    /// <summary>Zeichnet die schwarzen Pixel in <paramref name="color"/> in (0, 0, Breite, Höhe) der Zeichnung.</summary>
    public void Draw(SKCanvas canvas, SKColor color)
    {
        int width = _placement.Width, height = _placement.Height;
        var visible = VisibleArea(canvas, width, height);
        if (visible.Width <= 0 || visible.Height <= 0) return;
        var area = _mode == DitherMode.FloydSteinberg
            ? new SKRectI(0, 0, (int)Math.Min(width, (long)visible.Right + visible.Bottom + 2), visible.Bottom)
            : visible;
        var converter = new ImageBits(area.Width, area.Height, _threshold, _mode, _colorize, area.Left, area.Top);
        int strip = Math.Clamp(StripPixels / Math.Max(1, area.Width), 1, area.Height);
        using (var buffer = LabelRenderer.Allocate(area.Width, strip, SKAlphaType.Opaque))
        using (var bufferCanvas = new SKCanvas(buffer))
        {
            for (int top = 0; top < area.Height; top += strip)
            {
                bufferCanvas.Clear(SKColors.White);
                bufferCanvas.Save();
                bufferCanvas.Translate(-area.Left, -(area.Top + top));
                bufferCanvas.ClipRect(new SKRect(0, 0, width, height));
                // Beschnittkonturen gelten für das Objekt, vor dem Spiegeln des Bildes
                if (_clip is not null) bufferCanvas.ClipPath(_clip, SKClipOperation.Intersect, antialias: false);
                if (_mirrorX)
                {
                    bufferCanvas.Translate(width, 0);
                    bufferCanvas.Scale(-1, 1);
                }
                if (_mirrorY)
                {
                    bufferCanvas.Translate(0, height);
                    bufferCanvas.Scale(1, -1);
                }
                Paint(bufferCanvas, width, height);
                bufferCanvas.Restore();
                bufferCanvas.Flush();
                converter.AddRows(buffer, Math.Min(strip, area.Height - top));
            }
        }
        DrawBits(canvas, color, converter.Result, area, visible);
    }

    /// <summary>Legt das Bild (gedreht, gekachelt) in die Zeichnung <paramref name="width"/> × <paramref name="height"/>.</summary>
    private void Paint(SKCanvas canvas, int width, int height)
    {
        var dest = _placement.Dest;
        if (_placement.Tile)
        {
            _tile ??= RenderTile(dest);
            if (_tile is null) return;
            var local = SKMatrix.CreateScale(dest.Width / _tile.Width, dest.Height / _tile.Height).PostConcat(SKMatrix.CreateTranslation(dest.Left, dest.Top));
            using var shader = _tile.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, new SKSamplingOptions(SKFilterMode.Linear), local);
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawRect(new SKRect(0, 0, width, height), paint);
            return;
        }
        if (_quarterTurns != 0)
        {
            // Drehung um die Mitte der Zielfläche (Hintergrund in 90°-Schritten): das Bild liegt gedreht in dest
            canvas.Translate(dest.MidX, dest.MidY);
            canvas.RotateDegrees(90 * _quarterTurns);
            dest = _quarterTurns % 2 == 1
                ? SKRect.Create(-dest.Height / 2, -dest.Width / 2, dest.Height, dest.Width)
                : SKRect.Create(-dest.Width / 2, -dest.Height / 2, dest.Width, dest.Height);
        }
        Image.Draw(canvas, dest);
    }

    /// <summary>Eine Kachel in Punkten (gerundet), durchsichtig hinterlegt, gedreht wie das Bild.</summary>
    private SKImage? RenderTile(SKRect dest)
    {
        int w = Math.Max(1, (int)Math.Ceiling(dest.Width)), h = Math.Max(1, (int)Math.Ceiling(dest.Height));
        if ((long)w * h > ImageLimits.MaxVectorPixels) return null;
        using var bitmap = LabelRenderer.Allocate(w, h, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            var target = new SKRect(0, 0, w, h);
            if (_quarterTurns != 0)
            {
                canvas.Translate(w / 2f, h / 2f);
                canvas.RotateDegrees(90 * _quarterTurns);
                target = _quarterTurns % 2 == 1 ? SKRect.Create(-h / 2f, -w / 2f, h, w) : SKRect.Create(-w / 2f, -h / 2f, w, h);
            }
            Image.Draw(canvas, target);
            canvas.Flush();
        }
        return SKImage.FromBitmap(bitmap);
    }

    /// <summary>Zeichnet die schwarzen Pixel des sichtbaren Bereichs in <paramref name="color"/>, streifenweise.</summary>
    private static void DrawBits(SKCanvas canvas, SKColor color, (byte[] Bytes, int WidthBytes, int Height) bits, SKRectI area, SKRectI visible)
    {
        int width = visible.Width;
        int strip = Math.Clamp(StripPixels / width, 1, visible.Height);
        using var mono = LabelRenderer.Allocate(width, strip);
        using var drawPaint = new SKPaint();
        for (int top = 0; top < visible.Height; top += strip)
        {
            int rows = Math.Min(strip, visible.Height - top);
            mono.Erase(SKColors.Transparent);
            var pixels = mono.GetPixelSpan();
            int rowBytes = mono.RowBytes;
            for (int r = 0; r < rows; r++)
            {
                int offset = (visible.Top + top + r - area.Top) * bits.WidthBytes;
                for (int x = 0; x < width; x++)
                {
                    int bx = visible.Left + x - area.Left;
                    if ((bits.Bytes[offset + (bx >> 3)] & (0x80 >> (bx & 7))) == 0) continue;
                    int i = r * rowBytes + x * 4;
                    pixels[i] = color.Blue;
                    pixels[i + 1] = color.Green;
                    pixels[i + 2] = color.Red;
                    pixels[i + 3] = 255;
                }
            }
            mono.NotifyPixelsChanged();
            using var monoImage = SKImage.FromBitmap(mono);
            var src = new SKRect(0, 0, width, rows);
            var dest = new SKRect(visible.Left, visible.Top + top, visible.Right, visible.Top + top + rows);
            canvas.DrawImage(monoImage, src, dest, new SKSamplingOptions(SKFilterMode.Nearest), drawPaint);
        }
    }

    /// <summary>Der Teil der Zeichnung, der auf der Zeichenfläche sichtbar ist – nach außen auf ganze Punkte gerundet.</summary>
    private static SKRectI VisibleArea(SKCanvas canvas, int width, int height)
    {
        var full = new SKRectI(0, 0, width, height);
        var clip = canvas.DeviceClipBounds;
        if (clip.Width <= 0 || clip.Height <= 0) return SKRectI.Empty;
        if (!canvas.TotalMatrix.TryInvert(out var inverse)) return full;
        var local = inverse.MapRect(new SKRect(clip.Left, clip.Top, clip.Right, clip.Bottom));
        var rounded = new SKRectI(
            (int)Math.Max(int.MinValue / 2, Math.Floor(local.Left)), (int)Math.Max(int.MinValue / 2, Math.Floor(local.Top)),
            (int)Math.Min(int.MaxValue / 2, Math.Ceiling(local.Right)), (int)Math.Min(int.MaxValue / 2, Math.Ceiling(local.Bottom)));
        int left = Math.Max(full.Left, rounded.Left), top = Math.Max(full.Top, rounded.Top);
        int right = Math.Min(full.Right, rounded.Right), bottom = Math.Min(full.Bottom, rounded.Bottom);
        return right > left && bottom > top ? new SKRectI(left, top, right, bottom) : SKRectI.Empty;
    }

    public void Dispose()
    {
        _tile?.Dispose();
        _tile = null;
        _clip?.Dispose();
        Interlocked.Exchange(ref _lease, null)?.Dispose();
    }
}

/// <summary>
/// Bildobjekt (B7): Daten eingebettet, als eingebettete Datei, verknüpft (relativ zum Ordner des Etiketts) oder aus einer
/// Datenquelle (Pfad oder Base64), jedes Format von <see cref="ImageDecoder"/>; eingepasst, beschnitten, gespiegelt,
/// eingefärbt und in 1 Bit gewandelt wie im Druck (<see cref="ImagePainter"/>). Fehlende oder kaputte Dateien, zu große
/// Bilder und fehlende eingebettete Dateien sind ein Fehler am Objekt – mit der Größe des Rahmens.
/// </summary>
internal sealed class ImageDrawing : ItemDrawing
{
    private readonly ImagePainter? _painter;
    private readonly string? _error;
    private readonly int _width, _height;

    private ImageDrawing(ImagePainter? painter, string? error, int width, int height)
    {
        _painter = painter;
        _error = error;
        _width = width;
        _height = height;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    /// <summary>Das gelesene Bild (Designer, Tests); null bei einem Fehler.</summary>
    internal DecodedImage? Image => _painter?.Image;

    /// <summary>Vorbereiten; <paramref name="resolvedPath"/> = Pfad mit eingesetzten Werten (aus <see cref="LabelRenderer.ResolveContent"/>).</summary>
    public static ImageDrawing Create(ImageItem item, string? resolvedPath, DotPitch dpi)
    {
        int width = LabelLayout.Dots(item.WidthMm, dpi), height = LabelLayout.Dots(item.HeightMm, dpi);
        if ((long)width * height > LabelRenderer.MaxPixels) return Failed(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TooLarge, width, height));
        if (ImageSources.UsesPath(item) && string.IsNullOrEmpty(resolvedPath))
        {
            // Ohne aufgelösten Inhalt (Messen ohne Werte): ein fester Pfad gilt so, wie er ist
            var template = Template.Parse(item.Path);
            if (template.IsValid && !template.HasPlaceholders) resolvedPath = template.Render(ResolvedLabel.Empty.Values);
        }
        var source = ImageSources.Resolve(item, resolvedPath, out var error);
        if (source is null) return Failed(error ?? DesignerStrings.Render_ImageMissing);
        ImageCache.Lease lease;
        try
        {
            lease = ImageCache.Get(source.Key, source.Page, source.Load);
        }
        catch (ImageDecodeException ex)
        {
            return Failed(ex.Message);
        }
        var image = lease.Image;
        double naturalWidth = image.WidthMm * Units.DotsPerMm(dpi), naturalHeight = image.HeightMm * Units.DotsPerMm(dpi);
        var placement = ImagePlacement.Compute(width, height, naturalWidth, naturalHeight, Enum.IsDefined(item.Fit) ? item.Fit : ImageFit.Stretch, item.ClipToFrame, item.Anchor);
        if ((long)placement.Width * placement.Height > LabelRenderer.MaxPixels)
        {
            lease.Dispose();
            return Failed(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TooLarge, placement.Width, placement.Height));
        }
        SKColor? colorize = item.Colorize ? Color(item.Color) : null;
        var painter = new ImagePainter(lease, placement, item.MirrorHorizontal, item.MirrorVertical, item.Threshold, item.DitherMode, colorize,
            clip: ClipPath(item.ClipContours, dpi));
        return new ImageDrawing(painter, null, placement.Width, placement.Height);

        ImageDrawing Failed(string message) => new(null, message, width, height);
    }

    /// <summary>Beschnittkonturen (mm) als Pfad in Punkten (Regel „nonzero“); null ohne Konturen.</summary>
    internal static SKPath? ClipPath(List<List<PointMm>>? contours, DotPitch dpi)
    {
        if (contours is null) return null;
        var path = new SKPath { FillType = SKPathFillType.Winding };
        float f = (float)Units.DotsPerMm(dpi);
        foreach (var contour in contours)
        {
            if (contour is not { Count: >= 3 }) continue;
            path.MoveTo((float)contour[0].X * f, (float)contour[0].Y * f);
            for (int i = 1; i < contour.Count; i++) path.LineTo((float)contour[i].X * f, (float)contour[i].Y * f);
            path.Close();
        }
        if (!path.IsEmpty) return path;
        path.Dispose();
        return null;
    }

    /// <summary>Farbe aus <c>#RRGGBB</c>/<c>#AARRGGBB</c> auf Weiß; null bzw. ungültig = schwarz.</summary>
    internal static SKColor Color(string? text)
    {
        if (!LabelColor.TryParse(text, out uint argb)) return SKColors.Black;
        byte a = (byte)(argb >> 24), r = (byte)(argb >> 16), g = (byte)(argb >> 8), b = (byte)argb;
        // Durchsichtigkeit mit Weiß verrechnen
        byte Mix(byte c) => (byte)((c * a + 255 * (255 - a)) / 255);
        return new SKColor(Mix(r), Mix(g), Mix(b));
    }

    public override void Draw(SKCanvas canvas, SKColor color) => _painter?.Draw(canvas, color);

    public override void Dispose() => _painter?.Dispose();
}
