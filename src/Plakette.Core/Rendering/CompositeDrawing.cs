// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Eine gedrehte bzw. beschnittene Gruppe oder Tabelle als ein Bild: Die Kinder (bzw. Linien und Zellen) werden ungedreht
/// in ihren Koordinaten gezeichnet, schwarz auf weiß und 1-Bit wie im Druck, und nur ihre schwarzen Punkte gehen auf das
/// Etikett. So dreht und beschneidet der Renderer das Ganze wie jedes andere Objekt, und das ZPL druckt dieselbe Grafik
/// (<c>^GFA</c>). Invertierte Kinder invertieren innerhalb der Gruppe; Weiß einer Gruppe löscht nichts darunter.
/// </summary>
internal sealed class CompositeDrawing : ItemDrawing
{
    private readonly List<PlacedItem> _parts = [];
    private readonly ItemDrawing? _base;
    private readonly int _width, _height;

    /// <param name="width">Breite des ungedrehten Rechtecks in Punkten.</param>
    /// <param name="height">Höhe des ungedrehten Rechtecks in Punkten.</param>
    /// <param name="baseDrawing">Zeichnung unter den Teilen (Linien einer Tabelle); sie gehört weiter der Anordnung.</param>
    public CompositeDrawing(int width, int height, ItemDrawing? baseDrawing = null)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        _base = baseDrawing;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _base?.Error;

    /// <summary>Die Zeichnung unter den Teilen (Tabelle), sonst null.</summary>
    public ItemDrawing? Base => _base;

    /// <summary>Die Teile mit Rechtecken in den Koordinaten dieser Zeichnung (Zeichenreihenfolge).</summary>
    public IReadOnlyList<PlacedItem> Parts => _parts;

    /// <summary>Setzt die Teile (beim Anordnen, je Ziel Druck bzw. Designer).</summary>
    public void SetParts(IEnumerable<PlacedItem> parts)
    {
        _parts.Clear();
        _parts.AddRange(parts);
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        using var bitmap = LabelRenderer.Allocate(_width, _height);
        using (var inner = new SKCanvas(bitmap))
        {
            inner.Clear(SKColors.White);
            _base?.Draw(inner, SKColors.Black);
            foreach (var part in _parts) LabelRenderer.DrawPlaced(inner, part);
            inner.Flush();
        }
        // Schwarz (unter der Schwelle des Drucks) wird die Tinte, alles andere bleibt durchsichtig
        using var mask = new SKBitmap(new SKImageInfo(_width, _height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var source = bitmap.GetPixelSpan();
        var target = mask.GetPixelSpan();
        for (int y = 0; y < _height; y++)
        {
            for (int x = 0; x < _width; x++)
            {
                int i = y * bitmap.RowBytes + x * 4, j = y * mask.RowBytes + x * 4;
                bool ink = MonochromeImage.Luminance(source[i + 2], source[i + 1], source[i]) < 128;
                target[j] = ink ? color.Blue : (byte)0;
                target[j + 1] = ink ? color.Green : (byte)0;
                target[j + 2] = ink ? color.Red : (byte)0;
                target[j + 3] = ink ? (byte)255 : (byte)0;
            }
        }
        using var paint = new SKPaint { IsAntialias = false };
        using var image = SKImage.FromBitmap(mask);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), paint);
    }
}

/// <summary>
/// Beschnitt eines Objekts (<see cref="LabelItem.Clip"/>): Gezeichnet wird nur, was im Polygon liegt (in mm relativ zum
/// ungedrehten Objekt; bei schon gedrehten Zeichnungen wie der schrägen Linie relativ zu ihrem Rechteck), Regel „nonzero“.
/// Größe, Fehler und Drehung bleiben die der inneren Zeichnung.
/// </summary>
internal sealed class ClipDrawing : ItemDrawing
{
    private readonly ItemDrawing _inner;
    private readonly SKPath _path;

    /// <param name="inner">Die Zeichnung ohne Beschnitt (gehört danach dieser Zeichnung).</param>
    /// <param name="clip">Das Polygon in mm.</param>
    /// <param name="dpi">Auflösung.</param>
    /// <param name="offsetX">Verschiebung des Polygons in Punkten (Gruppe: Ursprung des Rahmens in der Zeichnung).</param>
    /// <param name="offsetY">Verschiebung des Polygons in Punkten.</param>
    public ClipDrawing(ItemDrawing inner, IReadOnlyList<PointMm> clip, DotPitch dpi, int offsetX = 0, int offsetY = 0)
    {
        _inner = inner;
        _path = Path(clip, dpi);
        if (offsetX != 0 || offsetY != 0) _path.Offset(offsetX, offsetY);
    }

    /// <summary>Die Zeichnung ohne Beschnitt.</summary>
    public ItemDrawing Inner => _inner;

    public override int Width => _inner.Width;
    public override int Height => _inner.Height;
    public override string? Error => _inner.Error;
    public override bool Prerotated => _inner.Prerotated;
    public override bool Inverts => _inner.Inverts;

    /// <summary>Hat das Objekt einen Beschnitt mit mindestens drei Punkten (sonst gilt er nicht)?</summary>
    public static bool Applies(LabelItem item) => item.Clip is { Count: >= 3 } clip && clip.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y));

    /// <summary>Polygon in Punkten.</summary>
    internal static SKPath Path(IReadOnlyList<PointMm> clip, DotPitch dpi)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        for (int i = 0; i < clip.Count; i++)
        {
            float x = (float)(clip[i].X * Units.DotsPerMm(dpi)), y = (float)(clip[i].Y * Units.DotsPerMm(dpi));
            if (i == 0) path.MoveTo(x, y);
            else path.LineTo(x, y);
        }
        path.Close();
        return path;
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        canvas.Save();
        canvas.ClipPath(_path, SKClipOperation.Intersect, antialias: false);
        _inner.Draw(canvas, color);
        canvas.Restore();
    }

    public override void Dispose()
    {
        _path.Dispose();
        _inner.Dispose();
    }
}
