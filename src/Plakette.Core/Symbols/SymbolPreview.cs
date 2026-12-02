// SPDX-License-Identifier: MIT
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Core.Symbols;

/// <summary>
/// Vorschaubilder der Symbole für die Bibliothek im Designer (Spezifikation 0.3 §7 C16b): mit derselben Zeichnung wie Vorschau
/// und Druck (<see cref="SymbolDrawing.DrawParts"/>), schwarz auf weißem Etikett oder weiß auf der schwarzen Fläche.
/// </summary>
public static class SymbolPreview
{
    /// <summary>Bild des Symbols, <paramref name="pixels"/> × <paramref name="pixels"/> Pixel, mit weißem Hintergrund.</summary>
    public static SKBitmap Render(SymbolDefinition symbol, int pixels, SymbolLook look = SymbolLook.Black)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        pixels = Math.Clamp(pixels, 8, 2048);
        var bitmap = new SKBitmap(new SKImageInfo(pixels, pixels, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        if (look == SymbolLook.WhiteOnBlack)
        {
            float radius = pixels / 2f * SymbolPlacement.PlateRounding / 8f;
            using var plate = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            canvas.DrawRoundRect(new SKRect(0, 0, pixels, pixels), radius, radius, plate);
            float margin = (float)(pixels * SymbolPlacement.PlateMargin);
            canvas.Translate(margin, margin);
            canvas.Scale((pixels - 2 * margin) / 100f);
            // Auf der Fläche wirkt das invertierte Symbol weiß; seine „Löschen“-Teile ändern dort nichts
            SymbolDrawing.DrawParts(canvas, symbol, SKColors.White, SKColors.Black);
        }
        else
        {
            canvas.Scale(pixels / 100f);
            SymbolDrawing.DrawParts(canvas, symbol, SKColors.Black, SKColors.White);
        }
        canvas.Flush();
        return bitmap;
    }
}
