// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Text auf Bogen (<see cref="ArcTextItem"/>), als Grafik gedruckt: die Schriftzeichen stehen einzeln entlang einer
/// Ellipse, die den Rahmen Breite × Höhe füllt. Im Uhrzeigersinn stehen sie aufrecht nach außen (die Oberkante der Schrift
/// berührt den Rahmen, für Text oben auf dem Bogen), gegen den Uhrzeigersinn nach innen (die Unterkante berührt den
/// Rahmen, für Text unten). Der Startwinkel (0° = oben, im Uhrzeigersinn) ist je nach Ausrichtung der Anfang (links,
/// Blocksatz), die Mitte (zentriert) oder das Ende (rechts) des Texts; die Abstände entlang des Bogens sind die
/// Vorschübe der Schrift plus Zeichenabstand. Jedes Zeichen kann zusätzlich um den Zeichenwinkel gedreht werden.
/// Die Druckerschrift wird wie ihre Vorschau gezeichnet (Inter Bold); Zeilenumbrüche werden Leerzeichen. Ist der Bogen
/// kleiner als die Schrift, ist das ein Fehler am Objekt.
/// </summary>
internal sealed class ArcTextDrawing : ItemDrawing
{
    /// <summary>Stützpunkte der Ellipse für die Bogenlänge.</summary>
    private const int Samples = 1440;

    private readonly TextFonts? _fonts;
    private readonly List<(string Text, float X, float Y, float Degrees, float Advance)> _glyphs;
    private readonly int _width, _height;
    private readonly string? _error, _color;

    private ArcTextDrawing(TextFonts? fonts, List<(string, float, float, float, float)> glyphs, int width, int height, string? error, string? color)
    {
        _fonts = fonts;
        _glyphs = glyphs;
        _width = width;
        _height = height;
        _error = error;
        _color = color;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    /// <summary>Lage der Zeichen: Mitte der Grundlinie und Drehung in Grad (Tests).</summary>
    public IReadOnlyList<(string Text, float X, float Y, float Degrees)> Glyphs => _glyphs.Select(g => (g.Text, g.X, g.Y, g.Degrees)).ToList();

    public static ArcTextDrawing Create(ArcTextItem item, string content, DotPitch dpi)
    {
        int width = LabelLayout.Dots(item.WidthMm, dpi), height = LabelLayout.Dots(item.HeightMm, dpi);
        int fontHeight = Math.Max(1, Units.ToDots(Clamp(item.FontHeightMm), dpi));
        int fontWidth = item.FontWidthMm is { } fw && double.IsFinite(fw) && fw > 0 ? Math.Max(1, Units.ToDots(Clamp(fw), dpi)) : fontHeight;

        SKFont font;
        bool printer = item.Font == TextFont.Printer;
        if (printer)
        {
            var perEm = EmbeddedFonts.LatinExtentPerEm(EmbeddedFonts.InterBold, false);
            float size = fontHeight / (perEm.Bottom - perEm.Top);
            font = NewFont(EmbeddedFonts.InterBold, size);
            float average = EmbeddedFonts.InterBoldAsciiAdvancePerEm * size;
            font.ScaleX = average > 0 ? TextBlock.PrinterAverageWidthFactor * fontWidth / average : 1;
        }
        else
        {
            var typeface = EmbeddedFonts.Resolve(item.FontFamily, item.Bold, item.Italic, out bool syntheticBold, out bool syntheticItalic);
            font = NewFont(typeface, fontHeight);
            font.ScaleX = (float)fontWidth / fontHeight;
            font.Embolden = syntheticBold;
            font.SkewX = syntheticItalic ? -0.2f : 0;
        }
        var fonts = new TextFonts(font, item.Bold, item.Italic, printer ? null : EmbeddedFonts.Fallback);
        font.GetFontMetrics(out var metrics);
        float ascent = -metrics.Ascent, descent = metrics.Descent;
        bool clockwise = item.Clockwise;
        // Grundlinie: im Uhrzeigersinn um die Oberlänge nach innen, sonst um die Unterlänge
        float inset = clockwise ? ascent : descent;
        float rx = width / 2f - inset, ry = height / 2f - inset;
        if (rx <= 0 || ry <= 0)
        {
            fonts.Dispose();
            return new ArcTextDrawing(null, [], width, height, ObjectStrings.Object_ArcText_TooSmall, item.Color);
        }

        string text = (content ?? "").Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
        float spacing = (float)(double.IsFinite(item.CharacterSpacingMm) ? item.CharacterSpacingMm * Units.DotsPerMm(dpi) : 0);
        var elements = new List<(string Text, float Advance)>();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            string element = enumerator.GetTextElement();
            elements.Add((element, fonts.MeasureText(element)));
        }
        float total = elements.Sum(e => e.Advance) + spacing * Math.Max(0, elements.Count - 1);

        // Bogenlänge über den Winkel φ (0 = oben); gegen den Uhrzeigersinn läuft φ andersherum
        var lengths = new double[Samples + 1];
        var points = new SKPoint[Samples + 1];
        float cx = width / 2f, cy = height / 2f;
        double direction = clockwise ? 1 : -1;
        double start = ItemGeometry.NormalizeAngle(item.StartAngle) * Math.PI / 180;
        for (int i = 0; i <= Samples; i++)
        {
            double phi = start + direction * 2 * Math.PI * i / Samples;
            points[i] = new SKPoint(cx + rx * (float)Math.Sin(phi), cy - ry * (float)Math.Cos(phi));
            if (i > 0)
            {
                double dx = points[i].X - points[i - 1].X, dy = points[i].Y - points[i - 1].Y;
                lengths[i] = lengths[i - 1] + Math.Sqrt(dx * dx + dy * dy);
            }
        }
        double circumference = lengths[Samples];
        double offset = item.Alignment switch
        {
            TextAlign.Center => -total / 2,
            TextAlign.Right => -total,
            _ => 0,
        };

        var glyphs = new List<(string, float, float, float, float)>();
        double s = offset;
        foreach (var (element, advance) in elements)
        {
            double middle = s + advance / 2;
            var (point, tangent) = At(middle, lengths, points, circumference);
            float degrees = (float)(Math.Atan2(tangent.Y, tangent.X) * 180 / Math.PI + (double.IsFinite(item.CharacterAngle) ? item.CharacterAngle : 0));
            glyphs.Add((element, point.X, point.Y, degrees, advance));
            s += advance + spacing;
        }
        return new ArcTextDrawing(fonts, glyphs, width, height, null, item.Color);
    }

    /// <summary>Punkt und Laufrichtung im Abstand <paramref name="distance"/> vom Start entlang der Ellipse (umlaufend).</summary>
    private static (SKPoint Point, SKPoint Tangent) At(double distance, double[] lengths, SKPoint[] points, double circumference)
    {
        double d = circumference > 0 ? ((distance % circumference) + circumference) % circumference : 0;
        int index = Array.BinarySearch(lengths, d);
        if (index < 0) index = ~index;
        index = Math.Clamp(index, 1, Samples);
        double span = lengths[index] - lengths[index - 1];
        float t = span > 0 ? (float)((d - lengths[index - 1]) / span) : 0;
        var a = points[index - 1];
        var b = points[index];
        var point = new SKPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        return (point, new SKPoint(b.X - a.X, b.Y - a.Y));
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        if (_fonts is null) return;
        using var paint = new SKPaint { Color = ShapeStyles.Ink(_color, color), IsAntialias = true, Style = SKPaintStyle.Fill };
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, _width, _height));
        foreach (var (text, x, y, degrees, advance) in _glyphs)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            canvas.Save();
            canvas.Translate(x, y);
            canvas.RotateDegrees(degrees);
            _fonts.DrawText(canvas, text, -advance / 2, 0, paint);
            canvas.Restore();
        }
        canvas.Restore();
    }

    public override void Dispose() => _fonts?.Dispose();

    private static SKFont NewFont(SKTypeface typeface, float size) => new(typeface, size)
    {
        LinearMetrics = true,
        Subpixel = true,
        Hinting = SKFontHinting.None,
        Edging = SKFontEdging.Antialias,
    };

    private static double Clamp(double mm) => double.IsFinite(mm) ? Math.Clamp(mm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm) : TextItemBase.MinFontMm;
}
