// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Rechteck wie ZPL <c>^GB</c>: Breite und Höhe mindestens die Strichstärke (mit Umriss), Rundung 0 … 8 (Radius =
/// Rundung/8 × halbe kleinere Kante). Erst die Füllung über die ganze Fläche (voll, löschen = weiß deckend, Grau,
/// Schraffur), darüber der Umriss nach innen: durchgezogen bzw. „Löschen“ als Ring wie <c>^GB</c>, unterbrochene
/// Stricharten mittig im Ring. Voll gefüllt mit gleichfarbigem Umriss ist das ganze Rechteck (wie <c>^GB</c> mit
/// Strich = kleinere Kante, Plakette 0.1).
/// </summary>
internal sealed class RectangleDrawing : ItemDrawing
{
    private readonly int _width, _height, _thickness, _dpi;
    private readonly float _radius;
    private readonly LineStyle _outline;
    private readonly FillStyle _fill;
    private readonly string? _color, _fillColor;

    public RectangleDrawing(RectangleItem item, DotPitch dpi)
    {
        _dpi = dpi.Dpi;
        _outline = Enum.IsDefined(item.OutlineStyle) ? item.OutlineStyle : LineStyle.Solid;
        _fill = Enum.IsDefined(item.FillStyle) ? item.FillStyle : FillStyle.None;
        _color = item.Color;
        _fillColor = item.FillColor ?? item.Color;
        int width = LabelLayout.Dots(item.WidthMm, dpi), height = LabelLayout.Dots(item.HeightMm, dpi);
        int thickness = LabelLayout.Dots(item.ThicknessMm, dpi);
        // Voll gefüllt (0.1: „gefüllt“): Strich = kleinere Kante, das Rechteck behält seine Größe
        if (_fill == FillStyle.Solid && _outline == LineStyle.Solid && ShapeStyles.IsLight(_color) == ShapeStyles.IsLight(_fillColor))
            thickness = Math.Min(width, height);
        _width = Math.Max(width, thickness);
        _height = Math.Max(height, thickness);
        _thickness = Math.Min(thickness, Math.Min(_width, _height));
        _radius = Math.Clamp(item.Rounding, 0, RectangleItem.MaxRounding) / (float)RectangleItem.MaxRounding * Math.Min(_width, _height) / 2f;
    }

    public override int Width => _width;
    public override int Height => _height;

    /// <summary>Umriss und Füllung beide „keine“: das Rechteck wäre unsichtbar (Kapitel 14 OB-278).</summary>
    public override string? Error => _outline == LineStyle.None && _fill == FillStyle.None ? Resources.ObjectStrings.Object_Shape_NoStyle : null;

    /// <summary>Strichstärke des Umrisses in Punkten (höchstens die kleinere Kante).</summary>
    public int Thickness => _thickness;

    /// <summary>Strichart des Umrisses.</summary>
    public LineStyle Outline => _outline;

    /// <summary>Füllart.</summary>
    public FillStyle FillStyle => _fill;

    /// <summary>Umriss weiß (Löschen oder helle Farbe).</summary>
    public bool OutlineWhite => _outline == LineStyle.Erase || ShapeStyles.IsLight(_color);

    /// <summary>Füllung weiß (Löschen oder helle Füllfarbe).</summary>
    public bool FillWhite => _fill == FillStyle.Erase || ShapeStyles.IsLight(_fillColor);

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        bool round = _radius > 0;
        var outer = new SKRect(0, 0, _width, _height);
        using (var fill = ShapeStyles.FillPaint(_fill, _fillColor, color, _dpi, round))
        {
            if (fill is not null) AddShape(canvas, outer, _radius, fill);
        }
        if (_outline == LineStyle.None || _thickness <= 0) return;
        if (ShapeStyles.IsDashed(_outline))
        {
            using var stroke = ShapeStyles.StrokePaint(_outline, _color, color, _thickness, round);
            if (stroke is null) return;
            float half = _thickness / 2f;
            var middle = new SKRect(half, half, _width - half, _height - half);
            AddShape(canvas, middle, Math.Max(0, _radius - half), stroke);
            return;
        }
        using var paint = Fill(_outline == LineStyle.Erase ? ShapeStyles.Paper(color) : ShapeStyles.Ink(_color, color), round);
        if (2 * _thickness >= Math.Min(_width, _height))
        {
            AddShape(canvas, outer, _radius, paint);
            return;
        }
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        var inner = new SKRect(_thickness, _thickness, _width - _thickness, _height - _thickness);
        float innerRadius = Math.Max(0, _radius - _thickness);
        if (round) path.AddRoundRect(outer, _radius, _radius);
        else path.AddRect(outer);
        if (innerRadius > 0) path.AddRoundRect(inner, innerRadius, innerRadius);
        else path.AddRect(inner);
        canvas.DrawPath(path, paint);
    }

    private static void AddShape(SKCanvas canvas, SKRect rect, float radius, SKPaint paint)
    {
        if (radius > 0) canvas.DrawRoundRect(rect, radius, radius, paint);
        else canvas.DrawRect(rect, paint);
    }
}
