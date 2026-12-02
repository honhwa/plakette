// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Zpl;
using SkiaSharp;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Brother QL-Raster auf der Seite Drucken (Spezifikation 0.3 §7 C4: „die Vorschau für Ziel Druck dieser Sprache wird gleich
/// beschnitten“): Die Vorschau zeigt den nicht druckbaren Rand des Mediums grau, und die Prüfung vor dem Druck meldet, was
/// der Erzeuger ablehnen würde (Format, Auflösung, Länge, Schwarzes im Rand), bevor gedruckt wird.
/// </summary>
internal static class BrotherQlPreview
{
    /// <summary>
    /// Grau über dem nicht druckbaren Rand (halb deckend: was dort liegt, bleibt sichtbar, damit man den Fehler findet;
    /// gedruckt wird es nie).
    /// </summary>
    internal static readonly SKColor MarginColor = new(0x80, 0x80, 0x80, 0xB0);

    /// <summary>
    /// Der Druckbereich von <paramref name="setup"/> in Punkten des Druckrasters (<c>dpi / 25,4</c>), in Koordinaten des
    /// Etiketts wie in der Vorschau (vor Verschiebung und 180°-Drehung), auf das Etikett begrenzt; null = die Einrichtung
    /// passt zu keinem Medium (dann meldet der Druck den Fehler, und es gibt keinen Bereich zu zeigen).
    /// </summary>
    internal static (int Left, int Top, int Right, int Bottom)? Window(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Dpi != BrotherQlMedia.Dpi || setup.Media is not (MediaType.Gap or MediaType.Continuous)) return null;
        if (BrotherQlMedia.Find(setup) is not { } medium) return null;
        var pitch = DotPitch.Of(setup.Dpi, BrotherQlLanguage.Info.DotsPerMm);
        // Wie LanguageWriter: Größe und Verschiebung im Punktraster der Sprache
        int width = Units.ToDots(setup.WidthMm, pitch), height = Units.ToDots(setup.HeightMm, pitch);
        var (left, top, right, bottom) = medium.DesignWindow(width, height,
            Units.ToDots(setup.OffsetXMm, pitch), Units.ToDots(setup.OffsetYMm, pitch), setup.Rotate180);
        return (Math.Clamp(left, 0, width), Math.Clamp(top, 0, height), Math.Clamp(right, 0, width), Math.Clamp(bottom, 0, height));
    }

    /// <summary>
    /// Zeichnet den nicht druckbaren Rand grau in <paramref name="bitmap"/> – die Vorschau von <paramref name="document"/>
    /// im Maßstab <paramref name="scale"/> (Pixel je Druckerpunkt, gerendert mit dem Punktraster von Brother QL). Nur wenn
    /// <paramref name="language"/> Brother QL ist und die Einrichtung zu einem Medium passt; sonst bleibt das Bild, wie es ist.
    /// </summary>
    internal static void MarkMargin(SKBitmap bitmap, LabelDocument document, PrinterLanguage language, double scale)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(document);
        if (language != PrinterLanguage.BrotherQl || document.Setup is not { } setup || Window(setup) is not { } window) return;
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
    /// <paramref name="values"/> in Brother QL-Raster ablehnen würde (Einrichtung, Schwarzes im nicht druckbaren Rand,
    /// Objekte); leer = druckt, oder <paramref name="language"/> ist nicht Brother QL. Läuft bei jeder Eingabe: prüft wie der
    /// Erzeuger, rechnet aber keine Rasterdaten (<see cref="BrotherQlWriter.Validate"/>).
    /// </summary>
    internal static IReadOnlyList<DataError> Check(LabelDocument document, ResolvedLabel values, PrinterLanguage language)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(values);
        if (language != PrinterLanguage.BrotherQl) return [];
        try
        {
            BrotherQlWriter.Validate(document, values);
            return [];
        }
        catch (ZplException ex)
        {
            return ex.Errors;
        }
    }
}
