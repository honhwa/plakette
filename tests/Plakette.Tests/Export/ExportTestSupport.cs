// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;
using SkiaSharp;

namespace Plakette.Tests.Export;

/// <summary>Testetiketten und Hilfen für die Exporter (B13).</summary>
internal static class ExportTestSupport
{
    /// <summary>50 × 30 mm, 203 dpi: Text mit Eingabe, Barcode, Rechteck, invertierter Text.</summary>
    public static LabelDocument Label(bool inverted = false)
    {
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 30, Dpi = 203 } };
        doc.PrimaryLabel.Name = "Versand";
        doc.Variables.Add(new PromptVariable { Name = "Kunde", DefaultValue = "Muster" });
        doc.Variables.Add(new CounterVariable { Name = "Nr", Start = 1 });
        doc.Items.Add(new TextItem { Id = "t1", Name = "Kunde", Content = "Kunde {Kunde}", X = 2, Y = 2, FontHeightMm = 4 });
        doc.Items.Add(new BarcodeItem { Id = "b1", Name = "Code", Content = "12345{Nr}", X = 2, Y = 10, HeightMm = 10 });
        doc.Items.Add(new RectangleItem { Id = "r1", Name = "Rahmen", X = 30, Y = 2, WidthMm = 15, HeightMm = 6, ThicknessMm = 0.5 });
        if (inverted)
        {
            doc.Items.Add(new RectangleItem { Id = "r2", Name = "Fläche", X = 30, Y = 20, WidthMm = 18, HeightMm = 8, Filled = true });
            doc.Items.Add(new TextItem { Id = "t2", Name = "Invers", Content = "INV", X = 31, Y = 21, FontHeightMm = 4, Inverted = true });
        }
        return doc;
    }

    /// <summary>Exportiert in einen Speicher.</summary>
    public static (byte[] Bytes, ExportResult Result) Run(ILabelExporter exporter, LabelDocument document, ExportOptions? options = null)
    {
        using var stream = new MemoryStream();
        var result = exporter.Export(document, stream, options ?? new ExportOptions(), CancellationToken.None);
        return (stream.ToArray(), result);
    }

    /// <summary>Optionen mit Einstellungen.</summary>
    public static ExportOptions With(params (string Key, string Value)[] settings) =>
        new() { Settings = settings.ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase) };

    /// <summary>Das Druckraster wie die Vorschau (Maßstab 1, Schwelle des Drucks).</summary>
    public static SKBitmap Raster(LabelDocument document, ResolvedLabel data) =>
        LabelRenderer.Render(document, data, new RenderOptions { Scale = 1, MonochromeThreshold = LabelExport.PrintThreshold });

    /// <summary>Werte wie die Vorschau ohne Eingaben.</summary>
    public static ResolvedLabel Values(LabelDocument document) => LabelExport.PreviewData(document, 0, new FixedClock(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero)));

    /// <summary>Schwarz (dunkler als die Mitte)?</summary>
    public static bool IsBlack(SKColor c) => c.Red + c.Green + c.Blue < 3 * 128;

    /// <summary>Anteil der Pixel, in denen sich zwei gleich große Bilder in Schwarz/Weiß unterscheiden.</summary>
    public static double Difference(SKBitmap a, SKBitmap b)
    {
        Assert.Equal(a.Width, b.Width);
        Assert.Equal(a.Height, b.Height);
        long diff = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
                if (IsBlack(a.GetPixel(x, y)) != IsBlack(b.GetPixel(x, y))) diff++;
        return (double)diff / (a.Width * (long)a.Height);
    }

    /// <summary>Zahl der schwarzen Pixel.</summary>
    public static int BlackCount(SKBitmap bitmap)
    {
        int n = 0;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                if (IsBlack(bitmap.GetPixel(x, y))) n++;
        return n;
    }

    /// <summary>Seite eines PDF als Bild in <paramref name="dpi"/> (über PDFium wie die Bildobjekte, B7).</summary>
    public static SKBitmap RenderPdf(byte[] pdf, int page, int dpi)
    {
        using var image = PdfDecoder.Decode(pdf, page);
        int width = (int)Math.Round(image.WidthMm * dpi / 25.4), height = (int)Math.Round(image.HeightMm * dpi / 25.4);
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        image.Draw(canvas, new SKRect(0, 0, width, height));
        return bitmap;
    }
}
