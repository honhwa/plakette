// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Invertierungsfläche: ein volles Rechteck, das immer invertiert gezeichnet wird (<see cref="ItemDrawing.Inverts"/>,
/// ZPL gefülltes <c>^GB</c> mit <c>^FR</c>) – schwarz ↔ weiß über allem, was in der Zeichenreihenfolge darunter liegt.
/// Überlappende Flächen heben sich wie beim Drucker auf.
/// </summary>
internal sealed class InverseDrawing(InverseItem item, DotPitch dpi) : ItemDrawing
{
    private readonly int _width = LabelLayout.Dots(item.WidthMm, dpi), _height = LabelLayout.Dots(item.HeightMm, dpi);

    public override int Width => _width;
    public override int Height => _height;
    public override bool Inverts => true;

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        using var paint = Fill(color, false);
        canvas.DrawRect(0, 0, _width, _height, paint);
    }
}
