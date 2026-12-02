// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Export;

/// <summary>
/// PDF (E6, PDF-Ausgabe von SkiaSharp, keine weitere Bibliothek): je Etikett eine Seite in Etikettengröße oder ein Feld
/// eines Bogens (<see cref="ExportSheet"/>). <see cref="ExportMode.Vector"/> zeichnet Formen, Barcodes und Text als
/// Vektor mit eingebetteten Schriften (Teilmengen), Bilder als Raster in Druckauflösung; <see cref="ExportMode.Printed"/>
/// legt das 1-Bit-Druckraster als Bild ab („wie gedruckt“). Druck- und Hintergrundfarbe sind einstellbar, dazu Umriss,
/// Proof-Zeile und PDF/A-2b.
/// </summary>
public sealed class PdfExporter : IMultiLabelExporter
{
    private const float PointsPerMm = 72f / 25.4f;

    /// <inheritdoc/>
    public string Id => "pdf";

    /// <inheritdoc/>
    public string DisplayName => ExportStrings.Export_Format_Pdf;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".pdf"];

    /// <inheritdoc/>
    public ExportResult Export(LabelDocument document, Stream output, ExportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        var settings = ExportSettings.Parse(options.Settings);
        var targets = LabelExport.Targets(document, options);
        var views = new Dictionary<int, LabelDocument>();
        LabelDocument ViewOf(int index) => views.TryGetValue(index, out var v) ? v : views[index] = LabelExport.View(document, index, options.Dpi);

        var first = ViewOf(targets[0].LabelIndex);
        var counting = new LabelExport.CountingStream(output);
        var metadata = new SKDocumentPdfMetadata
        {
            Title = LabelExport.TitleOf(first, settings),
            Creator = "Plakette",
            Producer = "Plakette",
            RasterDpi = Math.Max(first.Setup.Dpi, 72),
            EncodingQuality = 101,
            PdfA = settings.PdfA,
        };
        using var pdf = SKDocument.CreatePdf(counting, metadata)
            ?? throw new LabelExportException(ExportStrings.Export_Pdf_Unavailable);
        try
        {
            int next = 0;
            while (next < targets.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Eine Seite: so viele Etiketten derselben Art, wie Felder auf dem Bogen sind
                int pageLabel = targets[next].LabelIndex;
                var view = ViewOf(pageLabel);
                var setup = view.Setup;
                var sheet = ExportSheet.For(setup, setup.WidthMm, setup.HeightMm, settings);
                var canvas = pdf.BeginPage((float)sheet.PageWidthMm * PointsPerMm, (float)sheet.PageHeightMm * PointsPerMm);
                canvas.Scale(PointsPerMm);
                if (settings.Background is { } background && background != SKColors.White)
                {
                    using var fill = new SKPaint { Color = background, Style = SKPaintStyle.Fill };
                    canvas.DrawRect(0, 0, (float)sheet.PageWidthMm, (float)sheet.PageHeightMm, fill);
                }
                foreach (var (x, y) in sheet.Cells)
                {
                    if (next >= targets.Count || targets[next].LabelIndex != pageLabel) break;
                    cancellationToken.ThrowIfCancellationRequested();
                    canvas.Save();
                    canvas.Translate((float)x, (float)y);
                    DrawLabel(canvas, view, targets[next].Data, settings);
                    if (settings.Outline) DrawOutline(canvas, setup);
                    if (settings.Proof) DrawProof(canvas, view, settings, next + 1, targets.Count);
                    canvas.Restore();
                    next++;
                }
                pdf.EndPage();
            }
            pdf.Close();
        }
        catch
        {
            pdf.Abort();
            throw;
        }
        counting.Flush();
        return new ExportResult(counting.Count, []);
    }

    /// <summary>Ein Etikett mit der oberen linken Ecke im Ursprung (Einheit mm).</summary>
    private static void DrawLabel(SKCanvas canvas, LabelDocument view, ResolvedLabel data, ExportSettings settings)
    {
        var (width, height) = LabelExport.DotSize(view);
        canvas.Save();
        float scale = (float)(1 / Units.DotsPerMm(view.Setup.Dpi));
        canvas.Scale(scale);
        canvas.ClipRect(new SKRect(0, 0, width, height));
        if (settings.Mode == ExportMode.Printed)
        {
            using var raster = LabelExport.PrintRaster(view, data);
            using var image = ColoredImage(raster, settings.Foreground, settings.Background);
            using var paint = new SKPaint();
            canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), paint);
        }
        else
        {
            using var arrangement = LabelExport.Arrange(view, data);
            LabelExport.Draw(canvas, view, arrangement);
            if (settings.HasColors) Colorize(canvas, width, height, settings.Foreground ?? SKColors.Black, settings.Background ?? SKColors.White);
        }
        canvas.Restore();
    }

    /// <summary>
    /// Färbt das schwarz-weiße Etikett im Ausschnitt ein (schwarz → Druckfarbe, weiß → Hintergrund) – als Vektor über
    /// PDF-Mischmodi je Farbkanal: Kanäle, in denen die Druckfarbe heller ist als der Hintergrund, erst umkehren
    /// (Differenz), dann mit Aufhellen und Abdunkeln auf die beiden Werte begrenzen.
    /// </summary>
    internal static void Colorize(SKCanvas canvas, int width, int height, SKColor foreground, SKColor background)
    {
        static byte Pick(bool inverted, byte normal, byte other) => inverted ? other : normal;
        bool ir = foreground.Red > background.Red, ig = foreground.Green > background.Green, ib = foreground.Blue > background.Blue;
        var rect = new SKRect(0, 0, width, height);
        void Blend(SKColor color, SKBlendMode mode, SKColor neutral)
        {
            if (color == neutral) return;
            using var paint = new SKPaint { Color = color, BlendMode = mode, Style = SKPaintStyle.Fill };
            canvas.DrawRect(rect, paint);
        }
        Blend(new SKColor(Pick(ir, 0, 255), Pick(ig, 0, 255), Pick(ib, 0, 255)), SKBlendMode.Difference, new SKColor(0, 0, 0));
        Blend(new SKColor(Pick(ir, foreground.Red, 0), Pick(ig, foreground.Green, 0), Pick(ib, foreground.Blue, 0)), SKBlendMode.Lighten, new SKColor(0, 0, 0));
        Blend(new SKColor(Pick(ir, background.Red, foreground.Red), Pick(ig, background.Green, foreground.Green), Pick(ib, background.Blue, foreground.Blue)), SKBlendMode.Darken, new SKColor(255, 255, 255));
        Blend(new SKColor(Pick(ir, 0, background.Red), Pick(ig, 0, background.Green), Pick(ib, 0, background.Blue)), SKBlendMode.Lighten, new SKColor(0, 0, 0));
    }

    /// <summary>Das Druckraster als Bild: ohne Farben Graustufen, sonst Druck- und Hintergrundfarbe.</summary>
    internal static SKImage ColoredImage(SKBitmap raster, SKColor? foreground, SKColor? background)
    {
        bool colors = foreground is { } f && f != SKColors.Black || background is { } b && b != SKColors.White;
        var info = colors
            ? new SKImageInfo(raster.Width, raster.Height, SKColorType.Rgba8888, SKAlphaType.Opaque)
            : new SKImageInfo(raster.Width, raster.Height, SKColorType.Gray8, SKAlphaType.Opaque);
        using var bitmap = new SKBitmap(info);
        var source = raster.GetPixelSpan();
        var target = bitmap.GetPixelSpan();
        var fg = foreground ?? SKColors.Black;
        var bg = background ?? SKColors.White;
        int stride = raster.RowBytes, targetStride = bitmap.RowBytes;
        for (int y = 0; y < raster.Height; y++)
        {
            for (int x = 0; x < raster.Width; x++)
            {
                int i = y * stride + x * 4;
                bool black = source[i] + source[i + 1] + source[i + 2] < 3 * 128;
                if (!colors)
                {
                    target[y * targetStride + x] = black ? (byte)0 : (byte)255;
                    continue;
                }
                var c = black ? fg : bg;
                int t = y * targetStride + x * 4;
                target[t] = c.Red;
                target[t + 1] = c.Green;
                target[t + 2] = c.Blue;
                target[t + 3] = 255;
            }
        }
        return SKImage.FromBitmap(bitmap);
    }

    /// <summary>Umriss des Etiketts (Schneidekontur) als dünne graue Linie, mit den Eckenradien der Einrichtung.</summary>
    private static void DrawOutline(SKCanvas canvas, LabelSetup setup)
    {
        using var paint = new SKPaint { Color = new SKColor(0x99, 0x99, 0x99), Style = SKPaintStyle.Stroke, StrokeWidth = 0.1f, IsAntialias = true };
        var rect = new SKRect(0, 0, (float)setup.WidthMm, (float)setup.HeightMm);
        float rx = (float)Math.Max(0, setup.Layout?.CornerRadiusXMm ?? 0), ry = (float)Math.Max(0, setup.Layout?.CornerRadiusYMm ?? 0);
        canvas.DrawRoundRect(rect, rx, ry, paint);
    }

    /// <summary>Proof-Zeile unter dem Etikett: Titel, Größe, Auflösung, Nummer und Datum.</summary>
    private static void DrawProof(SKCanvas canvas, LabelDocument view, ExportSettings settings, int number, int count)
    {
        var setup = view.Setup;
        string size = string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Proof_Size, setup.WidthMm.ToString("0.##", CultureInfo.CurrentCulture), setup.HeightMm.ToString("0.##", CultureInfo.CurrentCulture), setup.Dpi);
        var parts = new List<string>();
        string title = LabelExport.TitleOf(view, settings);
        if (title.Length > 0) parts.Add(title);
        parts.Add(size);
        parts.Add(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Proof_Number, number, count));
        if (settings.ProofDate is { } date) parts.Add(date);
        string text = string.Join(ExportStrings.Export_Proof_Separator, parts);
        using var font = new SKFont(EmbeddedFonts.InterRegular, 2.2f);
        using var paint = new SKPaint { Color = new SKColor(0x44, 0x44, 0x44), IsAntialias = true };
        float y = (float)setup.HeightMm + (float)ExportSheet.ProofCaptionMm * 0.6f;
        canvas.Save();
        canvas.ClipRect(new SKRect(0, (float)setup.HeightMm, Math.Max((float)setup.WidthMm, 1), (float)(setup.HeightMm + ExportSheet.ProofCaptionMm)));
        canvas.DrawText(text, 0, y, SKTextAlign.Left, font, paint);
        canvas.Restore();
    }
}
