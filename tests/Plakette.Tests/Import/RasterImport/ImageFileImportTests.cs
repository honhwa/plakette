// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Raster;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using SkiaSharp;

namespace Plakette.Tests.Import.RasterImport;

/// <summary>
/// Spezifikation §7 C18c: Bilddateien (PNG, JPEG, PDF …) als neues Etikett in Bildgröße – Auflösung aus der Datei bzw.
/// aus der Einstellung, Verkleinern auf das größte Etikett, je Seite ein Etikett.
/// </summary>
public sealed class ImageFileImportTests
{
    private static ImportResult Import(byte[] data, string name, Dictionary<string, string>? settings = null)
    {
        var result = new ImageFileImporter().Import(new MemoryStream(data), name,
            new ImportOptions { Culture = CultureInfo.InvariantCulture, Settings = settings ?? new Dictionary<string, string>() }, CancellationToken.None);
        LabelValidator.Normalize(result.Document);
        return result;
    }

    /// <summary>Ein PNG mit schwarzem Rahmen; mit <paramref name="dpi"/> steht die Auflösung im Kopf (pHYs).</summary>
    internal static byte[] Png(int width, int height, double? dpi)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 2 };
            canvas.DrawRect(1, 1, width - 2, height - 2, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        var png = encoded.ToArray();
        return dpi is { } d ? ImageEditing.WithResolution(png, d) : png;
    }

    /// <summary>Ein weißes BMP (24 Bit, ohne Auflösung), von Hand nach dem Aufbau BITMAPFILEHEADER + BITMAPINFOHEADER.</summary>
    internal static byte[] Bmp(int width, int height)
    {
        int stride = (width * 3 + 3) & ~3, size = 54 + stride * height;
        var data = new byte[size];
        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BitConverter.TryWriteBytes(data.AsSpan(2), size);
        BitConverter.TryWriteBytes(data.AsSpan(10), 54);
        BitConverter.TryWriteBytes(data.AsSpan(14), 40);
        BitConverter.TryWriteBytes(data.AsSpan(18), width);
        BitConverter.TryWriteBytes(data.AsSpan(22), height);
        BitConverter.TryWriteBytes(data.AsSpan(26), (short)1);
        BitConverter.TryWriteBytes(data.AsSpan(28), (short)24);
        BitConverter.TryWriteBytes(data.AsSpan(34), stride * height);
        data.AsSpan(54).Fill(0xFF);
        return data;
    }

    [Fact]
    public void Png_mit_Aufloesung_wird_Etikett_in_Bildgroesse()
    {
        var result = Import(Png(600, 300, 300), "logo.png");
        var label = Assert.Single(result.Document.Labels);
        Assert.Equal("logo", label.Name);
        Assert.Equal((50.8, 25.4, 300), (label.Setup.WidthMm, label.Setup.HeightMm, label.Setup.Dpi));
        var item = Assert.IsType<ImageItem>(Assert.Single(label.MainPage.Items));
        Assert.Equal((0.0, 0.0, 50.8, 25.4), (item.X, item.Y, item.WidthMm, item.HeightMm));
        Assert.NotNull(LabelAssets.Find(result.Document, item.AssetId));
        Assert.Contains(result.Report.Entries, e => e.Code == "dpi.file" && e.Arguments[0] == "300");
        Assert.All(result.Report.Entries, e => Assert.Contains(e.Code, ImageFileImporter.Codes));
    }

    [Fact]
    public void Ohne_Aufloesung_gilt_die_Einstellung_sonst_203_dpi_mit_Hinweis()
    {
        var withSetting = Import(Png(600, 300, null), "a.png", new() { ["dpi"] = "600" });
        Assert.Equal((25.4, 12.7, 600), (withSetting.Document.Setup.WidthMm, withSetting.Document.Setup.HeightMm, withSetting.Document.Setup.Dpi));
        var plain = Import(Png(203, 406, null), "a.png");
        Assert.Equal((25.4, 50.8, 203), (plain.Document.Setup.WidthMm, plain.Document.Setup.HeightMm, plain.Document.Setup.Dpi));
        var entry = Assert.Single(plain.Report.Entries, e => e.Code == "dpi.assumed");
        Assert.Equal(ImportOutcome.Approximated, entry.Outcome);
        // Die gemerkte Originalgröße ist die Größe auf dem Etikett (nicht die 96 dpi des Bildlesers)
        var item = plain.Document.Items.OfType<ImageItem>().Single();
        Assert.Equal((25.4, 50.8), (item.OriginalWidthMm, item.OriginalHeightMm));
        Assert.Equal((item.WidthMm, item.HeightMm), (item.OriginalWidthMm, item.OriginalHeightMm));
        Assert.Throws<LabelImportException>(() => Import(Png(10, 10, null), "a.png", new() { ["dpi"] = "96" }));
    }

    [Fact]
    public void Zu_grosses_Bild_wird_verkleinert_zu_kleines_vergroessert_nur_das_Etikett()
    {
        // 2 000 × 100 Pixel bei 10 dpi = 5 080 × 254 mm: auf 400 mm Breite verkleinert
        var large = Import(Png(2000, 100, 10), "gross.png");
        Assert.Equal(400.0, large.Document.Setup.WidthMm);
        Assert.Equal(20.0, large.Document.Setup.HeightMm);
        Assert.Contains(large.Report.Entries, e => e.Code == "scaled");
        var small = Import(Png(20, 20, 300), "klein.png");
        Assert.Equal((5.0, 5.0), (small.Document.Setup.WidthMm, small.Document.Setup.HeightMm));
        Assert.Equal(1.69, small.Document.Items.OfType<ImageItem>().Single().WidthMm);
        Assert.Contains(small.Report.Entries, e => e.Code == "small");
    }

    [Fact]
    public void Pdf_mit_zwei_Seiten_wird_zwei_Etiketten_in_Seitengroesse()
    {
        using var stream = new MemoryStream();
        using (var pdf = SKDocument.CreatePdf(stream))
        {
            // 4 × 2 Zoll und 2 × 2 Zoll (288 × 144 und 144 × 144 pt; 1 pt = 1/72 Zoll) = 101,6 × 50,8 und 50,8 × 50,8 mm
            foreach (var (w, h) in new[] { (288f, 144f), (144f, 144f) })
            {
                var canvas = pdf.BeginPage(w, h);
                using var paint = new SKPaint { Color = SKColors.Black };
                canvas.DrawRect(10, 10, 50, 20, paint);
                pdf.EndPage();
            }
            pdf.Close();
        }
        var result = Import(stream.ToArray(), "blatt.pdf");
        Assert.Equal(2, result.Document.Labels.Count);
        Assert.Equal((101.6, 50.8), (result.Document.Labels[0].Setup.WidthMm, result.Document.Labels[0].Setup.HeightMm));
        Assert.Equal((50.8, 50.8), (result.Document.Labels[1].Setup.WidthMm, result.Document.Labels[1].Setup.HeightMm));
        Assert.Equal(2, result.Document.Labels[1].MainPage.Items.OfType<ImageItem>().Single().Page);
        Assert.Equal("blatt – page 2", result.Document.Labels[1].Name);
        // Beide Etiketten teilen dieselbe eingebettete Datei
        Assert.Single(result.Document.Assets);
        Assert.Contains(result.Report.Entries, e => e.Code == "vector");
        // Nur eine Seite übernehmen
        var only = Import(stream.ToArray(), "blatt.pdf", new() { ["label"] = "2" });
        Assert.Equal(50.8, Assert.Single(only.Document.Labels).Setup.WidthMm);
    }

    [Fact]
    public void Erkennung_am_Inhalt_nicht_an_der_Endung()
    {
        var importer = new ImageFileImporter();
        Assert.True(importer.CanImport("bild.png", Png(4, 4, null)));
        Assert.False(importer.CanImport("bild.png", "kein Bild"u8));
        Assert.Contains(".jpg", importer.Extensions);
        Assert.Contains(".pdf", importer.Extensions);
        Assert.Contains(".tif", importer.Extensions);
        Assert.Throws<LabelImportException>(() => Import("kein Bild"u8.ToArray(), "bild.png"));
        Assert.True(importer.CanImport("logo.bmp", Bmp(4, 4)));
    }

    [Fact]
    public void Fehlermeldung_ganz_in_der_Kultur_des_Imports()
    {
        // Die Kultur des Imports (ImportOptions.Culture) gilt auch für den Grund aus ImageStrings
        var german = CultureInfo.GetCultureInfo("de");
        var ex = Assert.Throws<LabelImportException>(() => new ImageFileImporter().Import(new MemoryStream("kein Bild"u8.ToArray()), "bild.dat",
            new ImportOptions { Culture = german }, CancellationToken.None));
        string expected = string.Format(german, Core.Resources.PrinterImportStrings.ResourceManager.GetString("PrinterImport_Image_Error_Read", german)!, "bild.dat",
            Core.Resources.ImageStrings.ResourceManager.GetString("Image_Error_Format", german));
        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public void Bericht_hat_fuer_jeden_Code_einen_Text_in_jeder_Sprache()
    {
        var importer = new ImageFileImporter();
        foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" }.Select(CultureInfo.GetCultureInfo))
        {
            foreach (var code in ImageFileImporter.Codes)
            {
                var text = importer.Format(code, ["1", "2", "3", "4", "5"], culture);
                Assert.False(string.IsNullOrWhiteSpace(text), code + " " + culture);
                Assert.DoesNotContain("{", text, StringComparison.Ordinal);
            }
        }
    }
}
