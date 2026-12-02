// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Ellipse wie ZPL <c>^GE</c>/<c>^GC</c>: Breite × Höhe, Strich nach innen. Erst die Füllung, darüber der Umriss
/// (durchgezogen bzw. „Löschen“ als Ring, unterbrochene Stricharten mittig im Ring); voll gefüllt mit gleichfarbigem
/// Umriss oder Strich ≥ halbe kleinere Kante = ganz gefüllt (Plakette 0.1).
/// </summary>
internal sealed class EllipseDrawing : ItemDrawing
{
    private readonly int _width, _height, _thickness, _dpi;
    private readonly LineStyle _outline;
    private readonly FillStyle _fill;
    private readonly string? _color, _fillColor;

    public EllipseDrawing(EllipseItem item, DotPitch dpi)
    {
        _dpi = dpi.Dpi;
        _width = LabelLayout.Dots(item.WidthMm, dpi);
        _height = LabelLayout.Dots(item.HeightMm, dpi);
        _thickness = LabelLayout.Dots(item.ThicknessMm, dpi);
        _outline = Enum.IsDefined(item.OutlineStyle) ? item.OutlineStyle : LineStyle.Solid;
        _fill = Enum.IsDefined(item.FillStyle) ? item.FillStyle : FillStyle.None;
        _color = item.Color;
        _fillColor = item.FillColor ?? item.Color;
    }

    public override int Width => _width;
    public override int Height => _height;

    /// <summary>Umriss und Füllung beide „keine“: die Ellipse wäre unsichtbar (Kapitel 14 OB-278).</summary>
    public override string? Error => _outline == LineStyle.None && _fill == FillStyle.None ? Resources.ObjectStrings.Object_Shape_NoStyle : null;

    /// <summary>Strichart des Umrisses.</summary>
    public LineStyle Outline => _outline;

    /// <summary>Füllart.</summary>
    public FillStyle FillStyle => _fill;

    /// <summary>Strichstärke des Umrisses in Punkten.</summary>
    public int Thickness => _thickness;

    /// <summary>Voll gefüllt in der Farbe des Umrisses (wie 0.1 „gefüllt“): eine einzige volle Ellipse.</summary>
    public bool SolidFilled => _fill == FillStyle.Solid && _outline == LineStyle.Solid && ShapeStyles.IsLight(_color) == ShapeStyles.IsLight(_fillColor);

    /// <summary>Umriss weiß (Löschen oder helle Farbe).</summary>
    public bool OutlineWhite => _outline == LineStyle.Erase || ShapeStyles.IsLight(_color);

    /// <summary>Füllung weiß (Löschen oder helle Füllfarbe).</summary>
    public bool FillWhite => _fill == FillStyle.Erase || ShapeStyles.IsLight(_fillColor);

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        var outer = new SKRect(0, 0, _width, _height);
        using (var fill = ShapeStyles.FillPaint(_fill, _fillColor, color, _dpi, true))
        {
            if (fill is not null) canvas.DrawOval(outer, fill);
        }
        if (_outline == LineStyle.None || SolidFilled) return;
        if (ShapeStyles.IsDashed(_outline))
        {
            using var stroke = ShapeStyles.StrokePaint(_outline, _color, color, _thickness, true);
            if (stroke is null) return;
            float half = Math.Min(_thickness, Math.Min(_width, _height) / 2f) / 2f;
            stroke.StrokeWidth = 2 * half;
            canvas.DrawOval(new SKRect(half, half, _width - half, _height - half), stroke);
            return;
        }
        using var paint = Fill(_outline == LineStyle.Erase ? ShapeStyles.Paper(color) : ShapeStyles.Ink(_color, color), true);
        if (2 * _thickness >= Math.Min(_width, _height))
        {
            canvas.DrawOval(outer, paint);
            return;
        }
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddOval(outer);
        path.AddOval(new SKRect(_thickness, _thickness, _width - _thickness, _height - _thickness));
        canvas.DrawPath(path, paint);
    }
}
