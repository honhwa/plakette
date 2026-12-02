// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Zpl;
using SkiaSharp;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Brother P-touch-Raster auf der Seite Drucken (Spezifikation 0.3 §7 C14: „Vorschau für Ziel Druck gleich beschnitten“),
/// wie bei Brother QL: Die Vorschau zeigt den nicht druckbaren Rand des Bandes grau, und die Prüfung vor dem Druck meldet,
/// was der Erzeuger ablehnen würde (Band, Länge, Schwarzes im Rand), bevor gedruckt wird.
/// </summary>
internal static class BrotherPtPreview
{
    /// <summary>Grau über dem nicht druckbaren Rand (halb deckend wie bei Brother QL: was dort liegt, bleibt sichtbar).</summary>
    internal static readonly SKColor MarginColor = new(0x80, 0x80, 0x80, 0xB0);

    /// <summary>
    /// Der Druckbereich von <paramref name="setup"/> in Punkten des Kopfs (180 dpi), in Koordinaten des Etiketts wie in der
    /// Vorschau (vor Verschiebung und 180°-Drehung), auf das Etikett begrenzt; null = die Einrichtung passt zu keinem Band
    /// (dann meldet der Druck den Fehler, und es gibt keinen Bereich zu zeigen).
    /// </summary>
    internal static (int Left, int Top, int Right, int Bottom)? Window(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Dpi <= 0 || setup.Media != MediaType.Continuous) return null;
        if (BrotherPtMedia.Find(setup) is not { } tape) return null;
        var pitch = BrotherPtLanguage.Info.Pitch(setup.Dpi);
        int width = Units.ToDots(setup.WidthMm, pitch), height = Units.ToDots(setup.HeightMm, pitch);
        var (left, top, right, bottom) = tape.DesignWindow(width, height,
            Units.ToDots(setup.OffsetXMm, pitch), Units.ToDots(setup.OffsetYMm, pitch), setup.Rotate180);
        return (Math.Clamp(left, 0, width), Math.Clamp(top, 0, height), Math.Clamp(right, 0, width), Math.Clamp(bottom, 0, height));
    }

    /// <summary>
    /// Zeichnet den nicht druckbaren Rand grau in <paramref name="bitmap"/> – die Vorschau von <paramref name="document"/>
    /// im Maßstab <paramref name="scale"/> (Pixel je Druckerpunkt, gerendert im Raster des Kopfs). Nur wenn
    /// <paramref name="language"/> Brother P-touch ist und die Einrichtung zu einem Band passt.
    /// </summary>
    internal static void MarkMargin(SKBitmap bitmap, LabelDocument document, PrinterLanguage language, double scale)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(document);
        if (language != PrinterLanguage.BrotherPt || document.Setup is not { } setup || Window(setup) is not { } window) return;
        float left = (float)(window.Left * scale), top = (float)(window.Top * scale);
        float right = (float)(window.Right * scale), bottom = (float)(window.Bottom * scale);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = MarginColor, Style = SKPaintStyle.Fill, IsAntialias = false };
        float width = bitmap.Width, height = bitmap.Height;
        // Oben und unten über die ganze Breite, links und rechts dazwischen
        canvas.DrawRect(SKRect.Create(0, 0, width, top), paint);
        canvas.DrawRect(new SKRect(0, bottom, width, height), paint);
        canvas.DrawRect(new SKRect(0, top, left, bottom), paint);
        canvas.DrawRect(new SKRect(right, top, width, bottom), paint);
        canvas.Flush();
    }

    /// <summary>
    /// Prüfung vor dem Druck: die Fehler, mit denen der Erzeuger <paramref name="document"/> mit den Werten
    /// <paramref name="values"/> in Brother P-touch-Raster ablehnen würde; leer = druckt, oder <paramref name="language"/>
    /// ist nicht Brother P-touch.
    /// </summary>
    internal static IReadOnlyList<DataError> Check(LabelDocument document, ResolvedLabel values, PrinterLanguage language)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(values);
        if (language != PrinterLanguage.BrotherPt) return [];
        try
        {
            BrotherPtWriter.Validate(document, values);
            return [];
        }
        catch (ZplException ex)
        {
            return ex.Errors;
        }
    }
}
