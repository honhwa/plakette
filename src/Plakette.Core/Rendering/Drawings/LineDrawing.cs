// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Linie: ungedreht ein Strich Länge × Stärke (waagerecht), gedreht um den Winkel des Objekts. Durchgezogen und
/// „Löschen“ (weiß) als volles Rechteck wie ZPL <c>^GB</c>, die anderen Stricharten entlang der Mittellinie
/// (<see cref="ShapeStyles.StrokePaint"/>).
/// </summary>
internal sealed class LineDrawing : ItemDrawing
{
    private readonly int _length, _thickness;
    private readonly LineStyle _style;
    private readonly string? _color;

    public LineDrawing(LineItem item, DotPitch dpi)
    {
        _length = LabelLayout.Dots(item.LengthMm, dpi);
        _thickness = LabelLayout.Dots(item.ThicknessMm, dpi);
        _style = Enum.IsDefined(item.Style) ? item.Style : LineStyle.Solid;
        _color = item.Color;
    }

    public override int Width => _length;
    public override int Height => _thickness;

    /// <summary>Die Strichart.</summary>
    public LineStyle Style => _style;

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        switch (_style)
        {
            case LineStyle.None:
                return;
            case LineStyle.Solid or LineStyle.Erase:
                using (var paint = Fill(_style == LineStyle.Erase ? ShapeStyles.Paper(color) : ShapeStyles.Ink(_color, color), false))
                    canvas.DrawRect(0, 0, _length, _thickness, paint);
                return;
        }
        using var stroke = ShapeStyles.StrokePaint(_style, _color, color, _thickness, false);
        if (stroke is null) return;
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, _length, _thickness));
        float middle = _thickness / 2f;
        // Gepunktet: Punkte ganz in der Linie (der erste Punkt beginnt am Anfang, nicht davor)
        float inset = _style == LineStyle.Dotted ? _thickness / 2f : 0;
        canvas.DrawLine(inset, middle, _length - inset, middle, stroke);
        canvas.Restore();
    }
}

/// <summary>
/// Schräge Linie wie ZPL <c>^GD</c>: ein Parallelogramm in einem Kasten Breite × Höhe, oben und unten waagerecht
/// <c>t</c> Punkte breit, nach links (<c>\</c>) oder rechts (<c>/</c>) geneigt. Der Kasten ist schon gedreht
/// (<see cref="ItemDrawing.Prerotated"/>); er ist das umschließende Rechteck, an dem der Ankerpunkt liegt.
/// </summary>
/// <remarks>
/// Gewählt für durchgezogene und weiße Linien, deren Winkel mindestens 30° von der Waagerechten abweicht: Die waagerechte
/// Stärke ist dann Stärke / |sin Winkel| (höchstens das Doppelte der Stärke). Flachere oder unterbrochene Linien gehen als
/// gedrehter Strich (<see cref="LineDrawing"/>, Druck als Grafik).
/// </remarks>
internal sealed class DiagonalLineDrawing : ItemDrawing
{
    /// <summary>Kleinste Abweichung von der Waagerechten (sin des Winkels), ab der <c>^GD</c> verwendet wird.</summary>
    internal const double MinSine = 0.5;

    /// <summary>Kleinste Kante des Kastens (ZPL-Referenz: Breite und Höhe ab 3 Punkten).</summary>
    internal const int MinBox = 3;

    private readonly int _width, _height, _thickness;
    private readonly bool _leftLeaning, _erase;
    private readonly string? _color;

    private DiagonalLineDrawing(int width, int height, int thickness, bool leftLeaning, bool erase, string? color)
    {
        _width = width;
        _height = height;
        _thickness = thickness;
        _leftLeaning = leftLeaning;
        _erase = erase;
        _color = color;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override bool Prerotated => true;

    /// <summary>Waagerechte Stärke in Punkten (<c>t</c> von <c>^GD</c>).</summary>
    public int Thickness => _thickness;

    /// <summary>Nach links geneigt (<c>\</c>, ZPL <c>L</c>), sonst nach rechts (<c>/</c>, ZPL <c>R</c>).</summary>
    public bool LeftLeaning => _leftLeaning;

    /// <summary>Weiß (Löschen oder helle Farbe).</summary>
    public bool IsWhite => _erase || ShapeStyles.IsLight(_color);

    /// <summary>Die schräge Linie, wenn sie als <c>^GD</c> geht; sonst null.</summary>
    public static DiagonalLineDrawing? TryCreate(LineItem item, DotPitch dpi)
    {
        double angle = ItemGeometry.NormalizeAngle(item.Angle);
        if (ItemGeometry.IsQuarterTurn(angle) || item.Style is not (LineStyle.Solid or LineStyle.Erase)) return null;
        double radians = angle * Math.PI / 180;
        double sin = Math.Abs(Math.Sin(radians)), cos = Math.Abs(Math.Cos(radians));
        if (sin < MinSine) return null;
        int length = LabelLayout.Dots(item.LengthMm, dpi), thickness = LabelLayout.Dots(item.ThicknessMm, dpi);
        int t = Math.Max(1, (int)Math.Round(thickness / sin, MidpointRounding.AwayFromZero));
        int height = (int)Math.Round(length * sin, MidpointRounding.AwayFromZero);
        int width = (int)Math.Round(length * cos, MidpointRounding.AwayFromZero) + t;
        if (width < MinBox || height < MinBox) return null;
        // Im Uhrzeigersinn: 0 … 90° zeigt nach rechts unten (\), 90 … 180° nach links unten (/); +180° ist dieselbe Linie
        bool leftLeaning = angle % 180 < 90;
        return new DiagonalLineDrawing(width, height, t, leftLeaning, item.Style == LineStyle.Erase, item.Color);
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        using var paint = Fill(_erase ? ShapeStyles.Paper(color) : ShapeStyles.Ink(_color, color), false);
        using var path = new SKPath();
        if (_leftLeaning)
        {
            path.MoveTo(0, 0);
            path.LineTo(_thickness, 0);
            path.LineTo(_width, _height);
            path.LineTo(_width - _thickness, _height);
        }
        else
        {
            path.MoveTo(_width - _thickness, 0);
            path.LineTo(_width, 0);
            path.LineTo(_thickness, _height);
            path.LineTo(0, _height);
        }
        path.Close();
        canvas.DrawPath(path, paint);
    }
}
