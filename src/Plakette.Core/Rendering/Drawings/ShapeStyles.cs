// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Farben, Strich- und Füllarten der Formen für den 1-Bit-Druck (B4). Farben werden mit der Schwelle 50 % auf Schwarz
/// oder Weiß abgebildet: Die Helligkeit (77 R + 150 G + 29 B) / 256 nach dem Verrechnen der Deckkraft mit Weiß ist unter
/// 128 → die Tinte (schwarz), sonst das Papier (weiß, wie „Löschen“). Muster liegen auf dem Raster der Druckerpunkte des
/// ungedrehten Objekts: Grau 25/50/75 % als geordnetes Raster (4 × 4), Schraffuren als Kachel aus 8 × 8 Punkten bei
/// 203 dpi, bei höherer Auflösung im selben Verhältnis vergrößert (12 bei 300, 24 bei 600 dpi).
/// </summary>
internal static class ShapeStyles
{
    /// <summary>Geordnetes Raster 4 × 4 (Bayer): ein Punkt ist Tinte, wenn sein Wert kleiner als die Deckung in Sechzehnteln ist.</summary>
    private static readonly int[,] s_bayer =
    {
        { 0, 8, 2, 10 },
        { 12, 4, 14, 6 },
        { 3, 11, 1, 9 },
        { 15, 7, 13, 5 },
    };

    /// <summary>
    /// Ist die Farbe hell (wird weiß gedruckt)? null und ungültige Werte gelten als schwarz (Standard des Modells);
    /// ganz durchsichtige Farben gelten als hell.
    /// </summary>
    public static bool IsLight(string? color)
    {
        if (color is null || !LabelColor.TryParse(color, out var argb)) return false;
        int a = (int)(argb >> 24), r = (int)((argb >> 16) & 0xFF), g = (int)((argb >> 8) & 0xFF), b = (int)(argb & 0xFF);
        int luminance = MonochromeImage.Luminance((byte)r, (byte)g, (byte)b);
        int effective = 255 - a * (255 - luminance) / 255;
        return effective >= 128;
    }

    /// <summary>Das Gegenteil der Tinte: das Papier (weiß bei schwarzer Tinte, schwarz beim Invertieren).</summary>
    public static SKColor Paper(SKColor ink) => ink == SKColors.White ? SKColors.Black : SKColors.White;

    /// <summary>Tinte einer Farbe des Modells: <paramref name="ink"/> bei dunklen Farben, sonst das Papier.</summary>
    public static SKColor Ink(string? color, SKColor ink) => IsLight(color) ? Paper(ink) : ink;

    /// <summary>Vergrößerung der Muster für die Auflösung (1 bei 203 dpi, 1 bei 300, 3 bei 600).</summary>
    public static int PatternScale(int dpi) => Math.Max(1, (int)Math.Round(dpi / 203.0, MidpointRounding.AwayFromZero));

    /// <summary>Seitenlänge der Schraffur-Kachel in Punkten.</summary>
    public static int HatchTile(int dpi) => (int)Math.Round(8 * dpi / 203.0, MidpointRounding.AwayFromZero);

    /// <summary>Ob eine Füllart ein Muster ist (Grau oder Schraffur).</summary>
    public static bool IsPattern(FillStyle style) => style is not (FillStyle.None or FillStyle.Solid or FillStyle.Erase);

    /// <summary>Ob eine Strichart unterbrochen ist (Striche, Punkte).</summary>
    public static bool IsDashed(LineStyle style) => style is LineStyle.Dotted or LineStyle.Dashed or LineStyle.DashDot or LineStyle.DashDotDot;

    /// <summary>
    /// Farbe zum Füllen mit <paramref name="style"/>: Voll = Tinte der Füllfarbe, Löschen = Papier, Muster = Kachel in der
    /// Tinte der Füllfarbe; null bei „keine“.
    /// </summary>
    public static SKPaint? FillPaint(FillStyle style, string? fillColor, SKColor ink, int dpi, bool antialias)
    {
        switch (style)
        {
            case FillStyle.None:
                return null;
            case FillStyle.Solid:
                return new SKPaint { Color = Ink(fillColor, ink), IsAntialias = antialias, Style = SKPaintStyle.Fill };
            case FillStyle.Erase:
                return new SKPaint { Color = Paper(ink), IsAntialias = antialias, Style = SKPaintStyle.Fill };
        }
        using var tile = PatternTile(style, Ink(fillColor, ink), dpi);
        var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };
        paint.Shader = SKShader.CreateBitmap(tile, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
        return paint;
    }

    /// <summary>Kachel eines Musters: Punkte in <paramref name="ink"/>, der Rest durchsichtig.</summary>
    internal static SKBitmap PatternTile(FillStyle style, SKColor ink, int dpi)
    {
        int scale = PatternScale(dpi);
        int size = style is FillStyle.Gray25 or FillStyle.Gray50 or FillStyle.Gray75 ? 4 * scale : HatchTile(dpi);
        var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
                if (IsInk(style, x, y, size, scale)) bitmap.SetPixel(x, y, ink);
        }
        return bitmap;
    }

    /// <summary>Ob der Punkt (x, y) der Kachel Tinte ist.</summary>
    private static bool IsInk(FillStyle style, int x, int y, int size, int scale)
    {
        // Linien der Schraffur: so breit wie die Vergrößerung, am Anfang der Kachel
        bool horizontal = y < scale, vertical = x < scale;
        int diagonal = ((x - y) % size + size) % size, anti = ((x + y) % size + size) % size;
        bool left = diagonal < scale, right = anti >= size - scale;
        return style switch
        {
            FillStyle.Gray25 => s_bayer[y / scale % 4, x / scale % 4] < 4,
            FillStyle.Gray50 => s_bayer[y / scale % 4, x / scale % 4] < 8,
            FillStyle.Gray75 => s_bayer[y / scale % 4, x / scale % 4] < 12,
            FillStyle.HatchHorizontal => horizontal,
            FillStyle.HatchVertical => vertical,
            FillStyle.HatchLeftDiagonal => left,
            FillStyle.HatchRightDiagonal => right,
            FillStyle.HatchCross => horizontal || vertical,
            FillStyle.HatchDiagonalCross => left || right,
            _ => false,
        };
    }

    /// <summary>
    /// Strich entlang eines Pfads mit Strichart (OB-676): gestrichelt Strich 2 × Stärke, Lücke 1 × Stärke; gepunktet runde
    /// Punkte im Abstand 2 × Stärke; Strich-Punkt und Strich-Punkt-Punkt mit Punkten von einer Stärke. Durchgezogen und
    /// Löschen ohne Unterbrechung (Löschen im Papier). null bei „kein Strich“.
    /// </summary>
    public static SKPaint? StrokePaint(LineStyle style, string? color, SKColor ink, float thickness, bool antialias)
    {
        if (style == LineStyle.None || thickness <= 0) return null;
        var paint = new SKPaint
        {
            Color = style == LineStyle.Erase ? Paper(ink) : Ink(color, ink),
            IsAntialias = antialias || style == LineStyle.Dotted,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = thickness,
            StrokeCap = style == LineStyle.Dotted ? SKStrokeCap.Round : SKStrokeCap.Butt,
            StrokeJoin = SKStrokeJoin.Miter,
        };
        float t = thickness;
        float[]? intervals = style switch
        {
            LineStyle.Dashed => [2 * t, t],
            // Runde Kappen: ein Strich der Länge 0 ist ein Punkt mit Durchmesser t
            LineStyle.Dotted => [0.001f, 2 * t - 0.001f],
            LineStyle.DashDot => [2 * t, t, t, t],
            LineStyle.DashDotDot => [2 * t, t, t, t, t, t],
            _ => null,
        };
        if (intervals is not null) paint.PathEffect = SKPathEffect.CreateDash(intervals, 0);
        return paint;
    }
}
