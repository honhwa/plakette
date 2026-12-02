// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Polygon oder Linienzug, mit Pfeilspitzen ein Pfeil (Druck als Grafik <c>^GFA</c>). Die Ecken liegen in Punkten des
/// ungedrehten Objekts (jede Koordinate einmal mit <see cref="Units.ToDots"/> gerundet), der Strich mittig auf der
/// Kante mit spitzen Ecken. Geschlossen: Füllung, dann Umriss; offen: der Linienzug mit Spitzen an Anfang und Ende
/// (gefüllt: Dreieck, die Linie endet an seiner Grundseite; offen: zwei Striche). Eine Spitze ist
/// <see cref="PolygonItem.ArrowSizeMm"/> lang und halb so breit. Der Rahmen reicht von der oberen linken Ecke des
/// Objekts bis zur Tinte; was links oder oben über die Ecke hinausragt (Strich, Spitze), erweitert ihn.
/// </summary>
internal sealed class PolygonDrawing : ItemDrawing
{
    private readonly SKPath _fillPath, _strokePath, _arrowFill, _arrowStroke;
    private readonly FillStyle _fill;
    private readonly LineStyle _outline;
    private readonly string? _color, _fillColor;
    private readonly float _thickness;
    private readonly int _dpi;
    private readonly int _width, _height;
    private readonly float _offsetX, _offsetY;
    private readonly string? _error;

    /// <summary>Bereitet das Polygon vor; zu wenige Ecken (offen 2, geschlossen 3) sind ein Fehler am Objekt.</summary>
    public static PolygonDrawing Create(PolygonItem item, DotPitch dpi)
    {
        int count = (item.Points ?? []).Count(p => double.IsFinite(p.X) && double.IsFinite(p.Y));
        int needed = item.Closed ? 3 : 2;
        string? error = count < needed ? string.Format(System.Globalization.CultureInfo.CurrentCulture, Resources.ObjectStrings.Object_Polygon_TooFewPoints, needed) : null;
        // Ohne Strich und (geschlossen) ohne Füllung wäre das Polygon unsichtbar (Kapitel 14 OB-278)
        if (error is null && item.OutlineStyle == LineStyle.None && (!item.Closed || item.FillStyle == FillStyle.None)) error = Resources.ObjectStrings.Object_Shape_NoStyle;
        return new PolygonDrawing(item, dpi, error);
    }

    private PolygonDrawing(PolygonItem item, DotPitch dpi, string? error)
    {
        _dpi = dpi.Dpi;
        _error = error;
        _color = item.Color;
        _fillColor = item.FillColor ?? item.Color;
        _outline = Enum.IsDefined(item.OutlineStyle) ? item.OutlineStyle : LineStyle.Solid;
        _fill = item.Closed && Enum.IsDefined(item.FillStyle) ? item.FillStyle : FillStyle.None;
        _thickness = LabelLayout.Dots(item.ThicknessMm, dpi);
        var points = (item.Points ?? []).Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y))
            .Select(p => new SKPoint(Units.ToDots(p.X, dpi), Units.ToDots(p.Y, dpi))).ToList();

        _fillPath = new SKPath { FillType = SKPathFillType.Winding };
        _strokePath = new SKPath();
        _arrowFill = new SKPath();
        _arrowStroke = new SKPath();
        if (points.Count >= 2)
        {
            if (item.Closed)
            {
                _fillPath.AddPoly([.. points], close: true);
                _strokePath.AddPoly([.. points], close: true);
            }
            else
            {
                float size = LabelLayout.Dots(item.ArrowSizeMm, dpi);
                var line = new List<SKPoint>(points);
                line[0] = Arrow(points[1], points[0], item.ArrowStart, size);
                line[^1] = Arrow(points[^2], points[^1], item.ArrowEnd, size);
                _strokePath.AddPoly([.. line], close: false);
            }
        }

        // Rahmen: von der Ecke (0, 0) bis zur Tinte (Strich mit spitzen Ecken, Spitzen)
        var ink = _fillPath.TightBounds;
        using (var solid = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = _thickness, StrokeJoin = SKStrokeJoin.Miter, StrokeCap = SKStrokeCap.Butt })
        {
            ink = Union(ink, Stroked(solid, _strokePath));
            ink = Union(ink, _arrowFill.TightBounds);
            ink = Union(ink, Stroked(solid, _arrowStroke));
        }
        _offsetX = ink.IsEmpty ? 0 : Math.Max(0, -(float)Math.Floor(ink.Left));
        _offsetY = ink.IsEmpty ? 0 : Math.Max(0, -(float)Math.Floor(ink.Top));
        _width = Math.Max(1, (int)Math.Ceiling((ink.IsEmpty ? 0 : ink.Right) + _offsetX));
        _height = Math.Max(1, (int)Math.Ceiling((ink.IsEmpty ? 0 : ink.Bottom) + _offsetY));
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    /// <summary>
    /// Spitze am Ende <paramref name="tip"/> eines Abschnitts, der von <paramref name="from"/> kommt; Ergebnis ist der
    /// Punkt, an dem die Linie endet (bei gefüllter Spitze an der Grundseite).
    /// </summary>
    private SKPoint Arrow(SKPoint from, SKPoint tip, ArrowHead head, float size)
    {
        if (head == ArrowHead.None || !Enum.IsDefined(head) || size <= 0) return tip;
        float dx = tip.X - from.X, dy = tip.Y - from.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length <= 0) return tip;
        float ux = dx / length, uy = dy / length;
        float half = size / 2;
        var baseCenter = new SKPoint(tip.X - ux * size, tip.Y - uy * size);
        var left = new SKPoint(baseCenter.X - uy * half, baseCenter.Y + ux * half);
        var right = new SKPoint(baseCenter.X + uy * half, baseCenter.Y - ux * half);
        if (head == ArrowHead.Filled)
        {
            _arrowFill.AddPoly([tip, left, right], close: true);
            return size < length ? baseCenter : from;
        }
        _arrowStroke.MoveTo(left);
        _arrowStroke.LineTo(tip);
        _arrowStroke.LineTo(right);
        return tip;
    }

    private static SKRect Stroked(SKPaint paint, SKPath path)
    {
        if (path.IsEmpty) return SKRect.Empty;
        using var outline = paint.GetFillPath(path);
        return outline?.TightBounds ?? SKRect.Empty;
    }

    private static SKRect Union(SKRect a, SKRect b) => a.IsEmpty ? b : b.IsEmpty ? a : SKRect.Union(a, b);

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        canvas.Save();
        canvas.Translate(_offsetX, _offsetY);
        using (var fill = ShapeStyles.FillPaint(_fill, _fillColor, color, _dpi, true))
        {
            if (fill is not null && !_fillPath.IsEmpty) canvas.DrawPath(_fillPath, fill);
        }
        using (var stroke = ShapeStyles.StrokePaint(_outline, _color, color, _thickness, true))
        {
            if (stroke is not null && !_strokePath.IsEmpty) canvas.DrawPath(_strokePath, stroke);
        }
        // Spitzen immer durchgezogen in der Farbe des Strichs (bei „Löschen“ weiß)
        var arrowStyle = _outline == LineStyle.Erase ? LineStyle.Erase : LineStyle.Solid;
        if (_outline != LineStyle.None)
        {
            using var head = ShapeStyles.StrokePaint(arrowStyle, _color, color, _thickness, true);
            if (head is not null && !_arrowStroke.IsEmpty) canvas.DrawPath(_arrowStroke, head);
            if (!_arrowFill.IsEmpty)
            {
                using var solid = Fill(arrowStyle == LineStyle.Erase ? ShapeStyles.Paper(color) : ShapeStyles.Ink(_color, color), true);
                canvas.DrawPath(_arrowFill, solid);
            }
        }
        canvas.Restore();
    }

    public override void Dispose()
    {
        _fillPath.Dispose();
        _strokePath.Dispose();
        _arrowFill.Dispose();
        _arrowStroke.Dispose();
    }
}
