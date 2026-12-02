// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// RFID- oder NFC-Tag: ein unsichtbares Objekt. Im Designer eine Marke von 10 × 6 mm an seiner Lage (die Arbeitsfläche
/// zeichnet sie); der Renderer zeichnet nichts. Was auf den Tag geschrieben wird, gehört zum Druck (B10/B17).
/// </summary>
internal sealed class TagDrawing(LabelItem item, DotPitch dpi) : ItemDrawing
{
    /// <summary>Breite der Marke im Designer.</summary>
    internal const double MarkerWidthMm = 10;

    /// <summary>Höhe der Marke im Designer.</summary>
    internal const double MarkerHeightMm = 6;

    /// <summary>Das Objekt (RFID- oder NFC-Tag).</summary>
    public LabelItem Item { get; } = item;

    public override int Width { get; } = LabelLayout.Dots(MarkerWidthMm, dpi);
    public override int Height { get; } = LabelLayout.Dots(MarkerHeightMm, dpi);

    public override void Draw(SKCanvas canvas, SKColor color)
    {
    }
}
