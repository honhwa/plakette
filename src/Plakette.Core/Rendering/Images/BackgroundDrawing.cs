// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Hintergrund des Etiketts (<see cref="LabelSetup.Background"/>, Kapitel 14 OB-159 ff.): Die Farbe ist die Farbe des
/// Materials und erscheint nur im Designer. Das Bild erbt alle Bildeigenschaften (Raster, Schwelle, Spiegeln, Einfärben),
/// liegt zentriert in Originalgröße, eingepasst, gestreckt oder gekachelt, gedreht in 90°-Schritten, im Designer immer
/// und in Vorschau und Druck nur mit „mitdrucken“ – dort als Grafik unter allen Objekten.
/// </summary>
internal static class BackgroundDrawing
{
    /// <summary>Zeichnet den Hintergrund auf die Zeichenfläche des Etiketts (vor den Objekten).</summary>
    /// <param name="canvas">Zeichenfläche.</param>
    /// <param name="document">Das Etikett.</param>
    /// <param name="target">Designer oder Druck.</param>
    /// <param name="showErrors">Fehler rot zeigen.</param>
    /// <param name="pitch">Punktraster (Spezifikation 0.3 §4.6); null = das der ZPL-Drucker.</param>
    public static void Draw(SKCanvas canvas, LabelDocument document, RenderTarget target, bool showErrors, DotPitch? pitch = null)
    {
        var setup = document.Setup;
        if (setup?.Background is not { } background) return;
        DotPitch dpi = pitch ?? (setup.Dpi > 0 ? setup.Dpi : 203);
        int width = LabelLayout.Dots(setup.WidthMm, dpi), height = LabelLayout.Dots(setup.HeightMm, dpi);
        if (target == RenderTarget.Designer && LabelColor.TryParse(background.Color, out uint argb) && argb != 0xFFFFFFFF)
        {
            using var fill = new SKPaint { Color = new SKColor(argb), Style = SKPaintStyle.Fill };
            canvas.DrawRect(0, 0, width, height, fill);
        }
        if (target == RenderTarget.Print && !background.Print) return;
        using var painter = Create(document, background, dpi, width, height, out var error);
        if (error is not null)
        {
            if (showErrors) LabelRenderer.DrawError(canvas, new DotRect(0, 0, width, height));
            return;
        }
        painter?.Draw(canvas, SKColors.Black);
    }

    /// <summary>
    /// Fehler des Hintergrundbilds in der Sprache der Oberfläche (fehlende Datei, Format …); null ohne Bild oder ohne
    /// Fehler. Mit <paramref name="printedOnly"/> nur, wenn es mitgedruckt wird.
    /// </summary>
    public static string? Check(LabelDocument document, bool printedOnly)
    {
        var setup = document.Setup;
        if (setup?.Background is not { } background || printedOnly && !background.Print) return null;
        DotPitch dpi = setup.Dpi > 0 ? setup.Dpi : 203;
        using var painter = Create(document, background, dpi, LabelLayout.Dots(setup.WidthMm, dpi), LabelLayout.Dots(setup.HeightMm, dpi), out var error);
        return error;
    }

    /// <summary>
    /// ZPL des mitgedruckten Hintergrundbilds (<c>^FO0,0</c> und <c>^GFA</c>, schwarz auf weiß in Etikettgröße); leer ohne
    /// Bild oder ohne „mitdrucken“.
    /// </summary>
    /// <exception cref="InvalidOperationException">Das Bild hat einen Fehler (übersetzte Meldung).</exception>
    public static string Zpl(LabelDocument document)
    {
        var setup = document.Setup;
        if (setup?.Background is not { Print: true } background) return "";
        DotPitch dpi = setup.Dpi > 0 ? setup.Dpi : 203;
        int width = LabelLayout.Dots(setup.WidthMm, dpi), height = LabelLayout.Dots(setup.HeightMm, dpi);
        using var painter = Create(document, background, dpi, width, height, out var error);
        if (error is not null) throw new InvalidOperationException(error);
        if (painter is null) return "";
        using var bitmap = LabelRenderer.Allocate(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            painter.Draw(canvas, SKColors.Black);
            canvas.Flush();
        }
        var bits = MonochromeImage.FromBitmap(bitmap, 128, false);
        int total = bits.Bytes.Length;
        return string.Create(CultureInfo.InvariantCulture, $"^FO0,0\n^GFA,{total},{total},{bits.WidthBytes},{Convert.ToHexString(bits.Bytes)}^FS\n");
    }

    /// <summary>Bereitet das Bild vor; null ohne Bild (dann auch kein Fehler).</summary>
    private static ImagePainter? Create(LabelDocument document, LabelBackground background, DotPitch dpi, int width, int height, out string? error)
    {
        using var scope = ImageContext.Enter(document);
        var source = ImageSources.Resolve(background, out error);
        if (source is null) return null;
        ImageCache.Lease lease;
        try
        {
            lease = ImageCache.Get(source.Key, source.Page, source.Load);
        }
        catch (ImageDecodeException ex)
        {
            error = ex.Message;
            return null;
        }
        if ((long)width * height > LabelRenderer.MaxPixels)
        {
            lease.Dispose();
            error = string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_TooLarge, width, height);
            return null;
        }
        var image = lease.Image;
        int turns = ((background.Rotation % 360) + 360) % 360 / 90;
        double naturalWidth = image.WidthMm * Units.DotsPerMm(dpi), naturalHeight = image.HeightMm * Units.DotsPerMm(dpi);
        if (turns % 2 == 1) (naturalWidth, naturalHeight) = (naturalHeight, naturalWidth);
        var (fit, anchor) = background.Fit switch
        {
            BackgroundFit.Center => (ImageFit.KeepOriginal, AnchorPoint.Center),
            BackgroundFit.Fit => (ImageFit.Proportional, AnchorPoint.TopLeft),
            BackgroundFit.Tile => (ImageFit.Tile, AnchorPoint.TopLeft),
            _ => (ImageFit.Stretch, AnchorPoint.TopLeft),
        };
        var placement = ImagePlacement.Compute(width, height, naturalWidth, naturalHeight, fit, clip: true, anchor);
        SKColor? colorize = background.Colorize ? ImageDrawing.Color(background.ImageColor) : null;
        return new ImagePainter(lease, placement, background.MirrorHorizontal, background.MirrorVertical, background.Threshold, background.DitherMode, colorize, turns);
    }
}
