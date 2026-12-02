// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Core.Symbols;

/// <summary>
/// Bausteine der Symbolzeichnungen (Spezifikation 0.3 §7 C16b): Pfaddaten wie SVG <c>d</c> in einem Feld 100 × 100 (y nach
/// unten) und die Teile eines Symbols. Alle Symbole nutzen dieselben zwei Strichstärken – <see cref="Stroke"/> für Linien
/// und Rahmen, <see cref="Detail"/> für kleine Einzelheiten im Inneren (dazu der weiße Saum <see cref="Halo"/>) –, damit sie nebeneinander gleich kräftig wirken
/// und auch klein (6-mm-Band, 180/203 dpi) noch mindestens zwei Druckerpunkte breite Striche haben.
/// </summary>
internal static class SymbolShapes
{
    /// <summary>Strichstärke für Linien und Rahmen (Einheiten des Felds 100 × 100).</summary>
    public const float Stroke = 8;

    /// <summary>Strichstärke für kleine Einzelheiten im Inneren eines Symbols.</summary>
    public const float Detail = 6;

    /// <summary>Breite des weißen Saums, der einen durchstreichenden Balken vom Motiv darunter trennt.</summary>
    public const float Halo = 16;

    /// <summary>Fläche (Füllregel „non-zero“).</summary>
    public static SymbolPart F(string path) => new(SymbolPartKind.Fill, path);

    /// <summary>Fläche mit Füllregel „even-odd“ (Ringe, Löcher).</summary>
    public static SymbolPart E(string path) => new(SymbolPartKind.FillEvenOdd, path);

    /// <summary>Strich in der Tinte; ohne Angabe in der Stärke <see cref="Stroke"/>.</summary>
    public static SymbolPart S(string path, float width = Stroke) => new(SymbolPartKind.Stroke, path, width);

    /// <summary>Fläche im Papier (weiß über dem Bisherigen).</summary>
    public static SymbolPart W(string path) => new(SymbolPartKind.Erase, path);

    /// <summary>Strich im Papier; ohne Angabe in der Stärke <see cref="Stroke"/>.</summary>
    public static SymbolPart WS(string path, float width = Stroke) => new(SymbolPartKind.EraseStroke, path, width);

    /// <summary>Zahl in Pfaddaten (invariant, höchstens drei Nachkommastellen).</summary>
    public static string N(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Kreis als geschlossener Pfad.</summary>
    public static string Circle(double cx, double cy, double r) =>
        $"M{N(cx - r)},{N(cy)} A{N(r)},{N(r)} 0 1,0 {N(cx + r)},{N(cy)} A{N(r)},{N(r)} 0 1,0 {N(cx - r)},{N(cy)} Z";

    /// <summary>Ellipse als geschlossener Pfad.</summary>
    public static string Ellipse(double cx, double cy, double rx, double ry) =>
        $"M{N(cx - rx)},{N(cy)} A{N(rx)},{N(ry)} 0 1,0 {N(cx + rx)},{N(cy)} A{N(rx)},{N(ry)} 0 1,0 {N(cx - rx)},{N(cy)} Z";

    /// <summary>Rechteck von (x0, y0) bis (x1, y1).</summary>
    public static string Rect(double x0, double y0, double x1, double y1) =>
        $"M{N(x0)},{N(y0)} H{N(x1)} V{N(y1)} H{N(x0)} Z";

    /// <summary>Rechteck mit gerundeten Ecken (Radius <paramref name="r"/>).</summary>
    public static string RoundRect(double x0, double y0, double x1, double y1, double r)
    {
        r = Math.Min(r, Math.Min(x1 - x0, y1 - y0) / 2);
        return $"M{N(x0 + r)},{N(y0)} H{N(x1 - r)} A{N(r)},{N(r)} 0 0,1 {N(x1)},{N(y0 + r)} V{N(y1 - r)} "
            + $"A{N(r)},{N(r)} 0 0,1 {N(x1 - r)},{N(y1)} H{N(x0 + r)} A{N(r)},{N(r)} 0 0,1 {N(x0)},{N(y1 - r)} "
            + $"V{N(y0 + r)} A{N(r)},{N(r)} 0 0,1 {N(x0 + r)},{N(y0)} Z";
    }

    /// <summary>Geschlossenes Vieleck aus Punktpaaren (x, y, x, y …).</summary>
    public static string Polygon(params double[] points)
    {
        var parts = new List<string>();
        for (int i = 0; i + 1 < points.Length; i += 2) parts.Add($"{(i == 0 ? "M" : "L")}{N(points[i])},{N(points[i + 1])}");
        return string.Join(' ', parts) + " Z";
    }

    /// <summary>Linienzug (offen) aus Punktpaaren.</summary>
    public static string Polyline(params double[] points)
    {
        var parts = new List<string>();
        for (int i = 0; i + 1 < points.Length; i += 2) parts.Add($"{(i == 0 ? "M" : "L")}{N(points[i])},{N(points[i + 1])}");
        return string.Join(' ', parts);
    }

    /// <summary>Punkt auf dem Kreis um (cx, cy) mit Radius r beim Winkel (Grad, 0 = rechts, im Uhrzeigersinn, y nach unten).</summary>
    public static (double X, double Y) At(double cx, double cy, double r, double degrees)
    {
        double a = degrees * Math.PI / 180;
        return (cx + r * Math.Cos(a), cy + r * Math.Sin(a));
    }

    /// <summary>Offener Kreisbogen ab <paramref name="startDegrees"/> über <paramref name="sweepDegrees"/> (positiv = im Uhrzeigersinn).</summary>
    public static string Arc(double cx, double cy, double r, double startDegrees, double sweepDegrees)
    {
        var (x0, y0) = At(cx, cy, r, startDegrees);
        var (x1, y1) = At(cx, cy, r, startDegrees + sweepDegrees);
        int large = Math.Abs(sweepDegrees) > 180 ? 1 : 0;
        int sweep = sweepDegrees > 0 ? 1 : 0;
        return $"M{N(x0)},{N(y0)} A{N(r)},{N(r)} 0 {large},{sweep} {N(x1)},{N(y1)}";
    }

    /// <summary>
    /// Strahlen um (cx, cy) von Radius <paramref name="inner"/> bis <paramref name="outer"/> bei den Winkeln
    /// <paramref name="degrees"/> (als Striche zu zeichnen).
    /// </summary>
    public static string Rays(double cx, double cy, double inner, double outer, params double[] degrees) =>
        string.Join(' ', degrees.Select(d =>
        {
            var (x0, y0) = At(cx, cy, inner, d);
            var (x1, y1) = At(cx, cy, outer, d);
            return $"M{N(x0)},{N(y0)} L{N(x1)},{N(y1)}";
        }));

    /// <summary>Stern mit <paramref name="points"/> Spitzen um (cx, cy), eine Spitze oben.</summary>
    public static string Star(double cx, double cy, double outer, double inner, int points)
    {
        var coordinates = new List<double>();
        for (int i = 0; i < 2 * points; i++)
        {
            var (x, y) = At(cx, cy, i % 2 == 0 ? outer : inner, i * 180.0 / points - 90);
            coordinates.Add(x);
            coordinates.Add(y);
        }
        return Polygon([.. coordinates]);
    }

    /// <summary>
    /// Zahnrad um (cx, cy): <paramref name="teeth"/> Zähne zwischen Fußkreis <paramref name="root"/> und Kopfkreis
    /// <paramref name="outer"/> (Zähne nach außen schmaler), als ein geschlossener Umriss.
    /// </summary>
    public static string Gear(double cx, double cy, double outer, double root, int teeth)
    {
        var coordinates = new List<double>();
        double step = 360.0 / teeth;
        for (int i = 0; i < teeth; i++)
        {
            double a = i * step - 90;
            foreach (var (radius, offset) in new[] { (root, -0.32), (outer, -0.2), (outer, 0.2), (root, 0.32) })
            {
                var (x, y) = At(cx, cy, radius, a + offset * step);
                coordinates.Add(x);
                coordinates.Add(y);
            }
        }
        return Polygon([.. coordinates]);
    }

    /// <summary>Pfeilspitze (Dreieck) mit der Spitze bei (x, y), zeigend in Richtung <paramref name="degrees"/>.</summary>
    public static string Head(double x, double y, double degrees, double length, double halfWidth)
    {
        var (bx, by) = At(x, y, -length, degrees);
        var (lx, ly) = At(bx, by, halfWidth, degrees - 90);
        var (rx, ry) = At(bx, by, halfWidth, degrees + 90);
        return Polygon(x, y, lx, ly, rx, ry);
    }

    /// <summary>Pfaddaten nach einer Abbildung (über Skia; das Ergebnis sind absolute Befehle).</summary>
    public static string Transform(string path, SKMatrix matrix)
    {
        using var parsed = SKPath.ParseSvgPathData(path) ?? throw new InvalidOperationException(path);
        parsed.Transform(matrix);
        return parsed.ToSvgPathData();
    }

    /// <summary>Pfad um (cx, cy) um <paramref name="degrees"/> im Uhrzeigersinn gedreht.</summary>
    public static string Rotate(string path, float degrees, float cx = 50, float cy = 50) =>
        Transform(path, SKMatrix.CreateRotationDegrees(degrees, cx, cy));

    /// <summary>Pfad an der senkrechten Mittellinie (x = 50) gespiegelt.</summary>
    public static string MirrorX(string path) => Transform(path, SKMatrix.CreateScale(-1, 1, 50, 50));

    /// <summary>
    /// Teile eines Symbols um (50, 50) gedreht und danach so verschoben, dass das umschließende Rechteck aller Teile (mit
    /// halber Strichstärke) mittig im Feld liegt.
    /// </summary>
    public static SymbolPart[] RotateCentered(float degrees, params SymbolPart[] parts)
    {
        var rotated = parts.Select(p => p with { Path = Rotate(p.Path, degrees) }).ToArray();
        return Centered(rotated);
    }

    /// <summary>Teile so verschoben, dass ihr umschließendes Rechteck (mit halber Strichstärke) mittig im Feld liegt.</summary>
    public static SymbolPart[] Centered(params SymbolPart[] parts)
    {
        var bounds = Bounds(parts);
        var shift = SKMatrix.CreateTranslation(50 - bounds.MidX, 50 - bounds.MidY);
        return parts.Select(p => p with { Path = Transform(p.Path, shift) }).ToArray();
    }

    /// <summary>
    /// Teile aus Flächen um (50, 50) gedreht, mittig gesetzt und so vergrößert bzw. verkleinert, dass die längere Kante ihres
    /// umschließenden Rechtecks <paramref name="extent"/> Einheiten lang ist (für schräg gestellte Motive wie Pfeile und
    /// Werkzeuge; Strichstärken bleiben, deshalb nur für Flächen gedacht).
    /// </summary>
    public static SymbolPart[] RotateFitted(float degrees, float extent, params SymbolPart[] parts)
    {
        var centered = RotateCentered(degrees, parts);
        var bounds = Bounds(centered);
        float scale = extent / Math.Max(bounds.Width, bounds.Height);
        var matrix = SKMatrix.CreateScale(scale, scale, 50, 50);
        return centered.Select(p => p with { Path = Transform(p.Path, matrix) }).ToArray();
    }

    /// <summary>Umschließendes Rechteck der sichtbaren Teile (ohne „Löschen“) mit halber Strichstärke.</summary>
    private static SKRect Bounds(IEnumerable<SymbolPart> parts)
    {
        var bounds = SKRect.Empty;
        foreach (var part in parts)
        {
            if (part.Kind is SymbolPartKind.Erase or SymbolPartKind.EraseStroke) continue;
            using var parsed = SKPath.ParseSvgPathData(part.Path) ?? throw new InvalidOperationException(part.Path);
            var b = parsed.TightBounds;
            b.Inflate(part.StrokeWidth / 2, part.StrokeWidth / 2);
            bounds = bounds.IsEmpty ? b : SKRect.Union(bounds, b);
        }
        return bounds;
    }
}
