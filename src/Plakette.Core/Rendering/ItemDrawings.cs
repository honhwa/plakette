// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Ein vorbereitetes Objekt: Größe vor der Drehung in Punkten, ein Fehler und das Zeichnen in (0, 0, Width, Height).
/// Gemeinsame Grundlage von <see cref="LabelLayout.Measure"/> und <see cref="LabelRenderer"/>.
/// </summary>
internal abstract class ItemDrawing : IDisposable
{
    /// <summary>Breite vor der Drehung.</summary>
    public abstract int Width { get; }

    /// <summary>Höhe vor der Drehung.</summary>
    public abstract int Height { get; }

    /// <summary>Fehler in der Sprache der Oberfläche; dann wird nichts gezeichnet.</summary>
    public virtual string? Error => null;

    /// <summary>
    /// Die Zeichnung ist schon gedreht (z. B. schräge Linie wie <c>^GD</c>): Breite und Höhe sind die nach der Drehung,
    /// gezeichnet wird ohne weitere Drehung.
    /// </summary>
    public virtual bool Prerotated => false;

    /// <summary>Wird immer invertiert gezeichnet (Invertierungsfläche, ZPL <c>^FR</c>), auch ohne <see cref="LabelItem.Inverted"/>.</summary>
    public virtual bool Inverts => false;

    /// <summary>Zeichnet das Objekt in <paramref name="color"/> (schwarz, beim Invertieren weiß).</summary>
    public abstract void Draw(SKCanvas canvas, SKColor color);

    /// <inheritdoc/>
    public virtual void Dispose()
    {
    }

    protected static SKPaint Fill(SKColor color, bool antialias) => new() { Color = color, IsAntialias = antialias, Style = SKPaintStyle.Fill };
}

/// <summary>Text und Textfeld (Druckerschrift oder Grafikschrift) in der Farbe des Objekts (hell = weiß, Schwelle 50 % wie B4).</summary>
internal sealed class TextDrawing(TextBlock block, string? itemColor = null) : ItemDrawing
{
    public override int Width => block.Width;
    public override int Height => block.Height;
    public override string? Error => block.Error;
    /// <summary>Der gesetzte Text (Druckerelement im ZPL, B5).</summary>
    internal TextBlock Block => block;
    public override void Draw(SKCanvas canvas, SKColor color) => block.Draw(canvas, ShapeStyles.Ink(itemColor, color));

    /// <summary>Farbe des Objekts (<see cref="LabelItem.Color"/>).</summary>
    internal string? ItemColor => itemColor;
    public override void Dispose() => block.Dispose();
}

// Barcode: BarcodeDrawing steht in Barcodes/Symbologies/BarcodeDrawing.cs (B6)

// Bild: ImageDrawing steht in Rendering/Images/ImageDrawing.cs (B7)
