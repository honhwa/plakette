// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;
using SkiaSharp;
using static Plakette.Tests.Export.ExportTestSupport;

namespace Plakette.Tests.Export;

/// <summary>Eingebaute Exporter PDF, PNG und SVG (B13, E6): Vorschau = Druck = Export.</summary>
public sealed partial class ExporterTests
{
    // ================= PNG =================

    [Fact]
    public void Png_ist_genau_das_1_Bit_Druckraster()
    {
        var doc = Label(inverted: true);
        var data = Values(doc);
        var (bytes, result) = Run(new PngExporter(), doc, new ExportOptions { Data = data });
        Assert.Equal(bytes.Length, result.BytesWritten);
        Assert.Empty(result.Warnings);

        // IHDR: Bittiefe 1, Graustufen; pHYs: 203 dpi = 8 Punkte je mm = 8000 je Meter
        Assert.Equal(1, bytes[24]);
        Assert.Equal(0, bytes[25]);
        int phys = IndexOf(bytes, "pHYs");
        Assert.Equal(8000u, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(phys + 4)));

        using var png = SKBitmap.Decode(bytes);
        using var raster = Raster(doc, data);
        Assert.Equal(raster.Width, png.Width);
        Assert.Equal(raster.Height, png.Height);
        Assert.Equal(400, png.Width); // 50 mm bei 203 dpi
        Assert.Equal(0, Difference(raster, png));
        Assert.True(BlackCount(png) > 500);
    }

    [Theory]
    [InlineData(300, 600, 360)]
    [InlineData(600, 1200, 720)]
    public void Png_je_dpi_rastert_in_der_Aufloesung_des_Druckers(int dpi, int width, int height)
    {
        var doc = Label();
        var (bytes, _) = Run(new PngExporter(), doc, new ExportOptions { Dpi = dpi, Data = Values(doc) });
        using var png = SKBitmap.Decode(bytes);
        Assert.Equal(width, png.Width);
        Assert.Equal(height, png.Height);
        // Das Etikett selbst bleibt unverändert
        Assert.Equal(203, doc.Setup.Dpi);

        var copy = LabelExport.View(doc, 0, dpi);
        using var raster = Raster(copy, Values(copy));
        Assert.Equal(0, Difference(raster, png));
    }

    [Fact]
    public void Png_mit_Farben_schreibt_eine_Palette()
    {
        var doc = Label();
        var (bytes, _) = Run(new PngExporter(), doc, With((ExportKeys.Foreground, "#000080"), (ExportKeys.Background, "#FFFFC8")));
        Assert.Equal(3, bytes[25]);
        using var png = SKBitmap.Decode(bytes);
        var colors = Enumerable.Range(0, png.Width).SelectMany(x => Enumerable.Range(0, png.Height).Select(y => png.GetPixel(x, y))).Distinct().ToList();
        Assert.Equal(2, colors.Count);
        Assert.Contains(new SKColor(0, 0, 0x80), colors);
        Assert.Contains(new SKColor(0xFF, 0xFF, 0xC8), colors);
    }

    [Fact]
    public void Png_lehnt_mehrere_Etiketten_ab_und_WriteFiles_schreibt_je_eine_Datei()
    {
        var doc = Label();
        var labels = Enumerable.Range(1, 3).Select(i => new ExportLabel(0, new ResolvedLabel(new Dictionary<string, string> { ["Kunde"] = "K" + i, ["Nr"] = i.ToString() }))).ToList();
        var ex = Assert.Throws<LabelExportException>(() => Run(new PngExporter(), doc, new ExportOptions { Labels = labels }));
        Assert.Contains("3", ex.Message);

        using var temp = new TempFolder();
        var files = LabelExport.WriteFiles(new PngExporter(), doc, temp.File("etikett.png"), new ExportOptions { Labels = labels }, CancellationToken.None);
        Assert.Equal(["etikett-0001.png", "etikett-0002.png", "etikett-0003.png"], temp.FileNames());
        Assert.Equal(3, files.Paths.Count);
        // Je Datensatz ein anderes Raster
        using var first = SKBitmap.Decode(files.Paths[0]);
        using var second = SKBitmap.Decode(files.Paths[1]);
        Assert.True(Difference(first, second) > 0);
    }

    [Fact]
    public void Objekt_mit_Fehler_bricht_den_Export_ab_ohne_Datei()
    {
        var doc = Label();
        doc.Items.Add(new BarcodeItem { Id = "bad", Name = "EAN", Symbology = Symbology.Ean13, Content = "ABC" });
        var ex = Assert.Throws<LabelExportException>(() => Run(new PdfExporter(), doc));
        Assert.Contains("EAN", ex.Message);
        Assert.Throws<LabelExportException>(() => Run(new PngExporter(), doc));
        Assert.Throws<LabelExportException>(() => Run(new SvgExporter(), doc));

        using var temp = new TempFolder();
        Assert.Throws<LabelExportException>(() => LabelExport.WriteFiles(new PdfExporter(), doc, temp.File("x.pdf"), new ExportOptions(), CancellationToken.None));
        Assert.Empty(temp.FileNames());
    }

    [Fact]
    public void Nicht_druckbare_Objekte_und_Entwurfsebenen_fehlen_im_Export()
    {
        var doc = Label();
        var empty = Label();
        doc.Items.Add(new RectangleItem { Id = "np", X = 0, Y = 0, WidthMm = 50, HeightMm = 30, Filled = true, Printable = false });
        using var a = SKBitmap.Decode(Run(new PngExporter(), doc).Bytes);
        using var b = SKBitmap.Decode(Run(new PngExporter(), empty).Bytes);
        Assert.Equal(0, Difference(a, b));
    }

    [Fact]
    public void Anderes_Etikett_der_Datei_und_ungueltiger_Index()
    {
        var doc = Label();
        var second = new LabelDefinition { Id = "label-2", Setup = { WidthMm = 20, HeightMm = 10 } };
        second.MainPage.Items.Add(new RectangleItem { Id = "x", WidthMm = 20, HeightMm = 10, Filled = true });
        doc.Labels.Add(second);
        using var png = SKBitmap.Decode(Run(new PngExporter(), doc, new ExportOptions { LabelIndex = 1 }).Bytes);
        Assert.Equal(160, png.Width);
        Assert.Equal(80, png.Height);
        Assert.Equal(160 * 80, BlackCount(png));
        var ex = Assert.Throws<LabelExportException>(() => Run(new PngExporter(), doc, new ExportOptions { LabelIndex = 2 }));
        Assert.Contains("3", ex.Message);
        Assert.Throws<LabelExportException>(() => Run(new PngExporter(), doc, new ExportOptions { Dpi = 96 }));
    }

    // ================= PDF =================

    [Fact]
    public void Pdf_Vektor_mit_eingebetteter_Schrift_und_ohne_Rasterbild()
    {
        var doc = Label();
        doc.Items.Add(new TextItem { Id = "g", Name = "Grafik", Font = TextFont.Graphic, Content = "Grafikschrift", X = 2, Y = 24, FontHeightMm = 3 });
        var (bytes, result) = Run(new PdfExporter(), doc);
        Assert.Equal(bytes.Length, result.BytesWritten);
        string text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-", text);
        Assert.Matches("/FontFile", text);
        Assert.DoesNotMatch(@"/Subtype\s*/Image", text);
        Assert.Equal(1, Pages(text));
        // Seite in Etikettengröße: 50 × 30 mm = 141,73 × 85,04 pt
        AssertPageSize(bytes, 1, 50, 30);
    }

    [Fact]
    public void Pdf_gerendert_entspricht_dem_Druckraster()
    {
        var doc = Label(inverted: true);
        var data = Values(doc);
        var (vector, _) = Run(new PdfExporter(), doc, new ExportOptions { Data = data });
        var (printed, _) = Run(new PdfExporter(), doc, new ExportOptions { Data = data, Settings = new Dictionary<string, string> { [ExportKeys.Mode] = "printed" } });
        using var raster = Raster(doc, data);
        using var fromPrinted = RenderPdf(printed, 1, 203);
        using var fromVector = RenderPdf(vector, 1, 203);
        // „Wie gedruckt“: Pixel für Pixel; Vektor: nur Kantenpixel verschieden
        Assert.True(Difference(raster, fromPrinted) < 0.001, Difference(raster, fromPrinted).ToString());
        Assert.True(Difference(raster, fromVector) < 0.03, Difference(raster, fromVector).ToString());
        Assert.Matches(@"/Subtype\s*/Image", Encoding.Latin1.GetString(printed));
        // Invertierung als Vektor: Mischmodus Differenz
        Assert.Contains("/Difference", Encoding.Latin1.GetString(vector));
    }

    [Fact]
    public void Pdf_mehrere_Datensaetze_als_Seiten()
    {
        var doc = Label();
        var labels = Enumerable.Range(1, 4).Select(i => new ExportLabel(0, new ResolvedLabel(new Dictionary<string, string> { ["Kunde"] = "K" + i, ["Nr"] = i.ToString() }))).ToList();
        var (bytes, _) = Run(new PdfExporter(), doc, new ExportOptions { Labels = labels, Settings = new Dictionary<string, string> { [ExportKeys.Mode] = "printed" } });
        Assert.Equal(4, Pages(Encoding.Latin1.GetString(bytes)));
        using var page1 = RenderPdf(bytes, 1, 203);
        using var page4 = RenderPdf(bytes, 4, 203);
        using var expected4 = Raster(doc, labels[3].Data);
        Assert.True(Difference(expected4, page4) < 0.001);
        Assert.True(Difference(page1, page4) > 0.001);
    }

    [Fact]
    public void Pdf_Bogen_A4_mit_Spalten_Zeilen_Umriss_und_Proof()
    {
        var doc = Label();
        var labels = Enumerable.Range(1, 30).Select(i => new ExportLabel(0, new ResolvedLabel(new Dictionary<string, string> { ["Kunde"] = "K" + i, ["Nr"] = i.ToString() }))).ToList();
        var options = new ExportOptions
        {
            Labels = labels,
            Settings = new Dictionary<string, string>
            {
                [ExportKeys.Sheet] = "A4", [ExportKeys.MarginLeft] = "10", [ExportKeys.MarginTop] = "10", [ExportKeys.GapX] = "5", [ExportKeys.GapY] = "2",
                [ExportKeys.Outline] = "true", [ExportKeys.Proof] = "true", [ExportKeys.ProofDate] = "28.11.2026",
            },
        };
        var (bytes, _) = Run(new PdfExporter(), doc, options);
        string text = Encoding.Latin1.GetString(bytes);
        // A4 hoch: (210 − 10 + 5) / 55 = 3 Spalten, (297 − 10 + 2) / 38 = 7 Zeilen → 21 je Seite, 30 Etiketten = 2 Seiten
        Assert.Equal(2, Pages(text));
        AssertPageSize(bytes, 1, 210, 297);
        using var page = RenderPdf(bytes, 1, 203);
        // Feld 2 (Spalte 2) beginnt bei 10 + 55 = 65 mm: dort ist Druck
        int x = (int)(65 * 203 / 25.4);
        bool printed = Enumerable.Range(x, 40).Any(px => Enumerable.Range(80, 200).Any(py => IsBlack(page.GetPixel(px, py))));
        Assert.True(printed);
    }

    [Fact]
    public void Pdf_Bogen_aus_der_Einrichtung_des_Etiketts()
    {
        var doc = Label();
        doc.Setup.Paper = new PaperSettings { Kind = PaperKind.Sheet, FormatName = "A4" };
        doc.Setup.Layout = new PageLayoutSettings { Columns = 2, Rows = 3, MarginLeftMm = 5, MarginTopMm = 5, HorizontalGapMm = 2, VerticalGapMm = 2 };
        var labels = Enumerable.Range(1, 7).Select(_ => new ExportLabel(0, Values(doc))).ToList();
        var (bytes, _) = Run(new PdfExporter(), doc, new ExportOptions { Labels = labels });
        string text = Encoding.Latin1.GetString(bytes);
        Assert.Equal(2, Pages(text));
        AssertPageSize(bytes, 1, 210, 297);
        // Einzeln: eine Seite je Etikett
        var (single, _) = Run(new PdfExporter(), doc, new ExportOptions { Labels = labels, Settings = new Dictionary<string, string> { [ExportKeys.Sheet] = "single" } });
        Assert.Equal(7, Pages(Encoding.Latin1.GetString(single)));
    }

    [Fact]
    public void Pdf_Farben_fuer_Druck_und_Hintergrund_als_Vektor_und_Raster()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 20, HeightMm = 10 } };
        doc.Items.Add(new RectangleItem { Id = "r", X = 0, Y = 0, WidthMm = 10, HeightMm = 10, Filled = true });
        foreach (var mode in new[] { "vector", "printed" })
        {
            foreach (var (fg, bg) in new[] { ("#000080", "#FFFFC8"), ("#FFFFFF", "#202020"), ("#FF0000", "#00FF00") })
            {
                var (bytes, _) = Run(new PdfExporter(), doc, With((ExportKeys.Mode, mode), (ExportKeys.Foreground, fg), (ExportKeys.Background, bg)));
                using var page = RenderPdf(bytes, 1, 203);
                AssertNear(Parse(fg), page.GetPixel(40, 40), mode + fg);
                AssertNear(Parse(bg), page.GetPixel(120, 40), mode + bg);
            }
        }

        static SKColor Parse(string hex) => SKColor.Parse(hex);
        static void AssertNear(SKColor expected, SKColor actual, string what) =>
            Assert.True(Math.Abs(expected.Red - actual.Red) <= 3 && Math.Abs(expected.Green - actual.Green) <= 3 && Math.Abs(expected.Blue - actual.Blue) <= 3,
                $"{what}: erwartet {expected}, war {actual}");
    }

    [Fact]
    public void Pdf_A_und_Titel()
    {
        var (bytes, _) = Run(new PdfExporter(), Label(), With((ExportKeys.PdfA, "true"), (ExportKeys.Title, "Freigabe Versand")));
        string text = Encoding.Latin1.GetString(bytes);
        Assert.Contains("pdfaid", text);
        Assert.Contains("Freigabe Versand", Encoding.BigEndianUnicode.GetString(bytes) + text);
    }

    // ================= SVG =================

    [Fact]
    public void Svg_in_echter_Groesse_mit_Text_als_Umriss()
    {
        var doc = Label();
        doc.Items.Add(new TextItem { Id = "g", Name = "Grafik", Font = TextFont.Graphic, Content = "Grafik", X = 2, Y = 24, FontHeightMm = 3 });
        var data = Values(doc);
        var (bytes, result) = Run(new SvgExporter(), doc, new ExportOptions { Data = data });
        Assert.Empty(result.Warnings);
        var svg = XDocument.Parse(Encoding.UTF8.GetString(bytes));
        XNamespace ns = "http://www.w3.org/2000/svg";
        Assert.Equal("50mm", (string?)svg.Root!.Attribute("width"));
        Assert.Equal("30mm", (string?)svg.Root.Attribute("height"));
        Assert.Equal("0 0 400 240", (string?)svg.Root.Attribute("viewBox"));
        Assert.Empty(svg.Descendants(ns + "text"));
        Assert.NotEmpty(svg.Descendants(ns + "path"));
        Assert.Equal("Versand", svg.Root.Element(ns + "title")?.Value);

        // Zurückgelesen (Svg.Skia) gleich dem Druckraster bis auf Kanten
        using var rendered = RenderSvg(bytes, 400, 240);
        using var raster = Raster(doc, data);
        Assert.True(Difference(raster, rendered) < 0.03, Difference(raster, rendered).ToString());
    }

    [Fact]
    public void Svg_invertierte_Objekte_als_Raster_wie_gedruckt()
    {
        var doc = Label(inverted: true);
        var data = Values(doc);
        var (bytes, _) = Run(new SvgExporter(), doc, new ExportOptions { Data = data });
        var svg = XDocument.Parse(Encoding.UTF8.GetString(bytes));
        XNamespace ns = "http://www.w3.org/2000/svg";
        Assert.NotEmpty(svg.Descendants(ns + "image"));
        using var rendered = RenderSvg(bytes, 400, 240);
        using var raster = Raster(doc, data);
        Assert.True(Difference(raster, rendered) < 0.03, Difference(raster, rendered).ToString());
    }

    [Fact]
    public void Svg_wie_gedruckt_und_unwirksame_Einstellungen_als_Hinweis()
    {
        var doc = Label();
        var (bytes, result) = Run(new SvgExporter(), doc, With((ExportKeys.Mode, "printed"), (ExportKeys.Sheet, "A4")));
        Assert.Single(result.Warnings);
        Assert.Contains("sheet", result.Warnings[0]);
        var svg = XDocument.Parse(Encoding.UTF8.GetString(bytes));
        XNamespace ns = "http://www.w3.org/2000/svg";
        Assert.Single(svg.Descendants(ns + "image"));
        Assert.Throws<LabelExportException>(() => Run(new SvgExporter(), doc, With(("unbekannt", "1"))));
    }

    // ================= Anmeldung =================

    [Fact]
    public void Eingebaute_Exporter_im_Katalog()
    {
        var catalog = new ModuleCatalog();
        LabelExport.Register(catalog);
        Assert.Equal(["pdf", "png", "svg"], catalog.Exporters.Select(e => e.Id));
        Assert.IsType<PdfExporter>(catalog.FindExporter("a.PDF"));
        Assert.IsType<SvgExporter>(LabelExport.Find(null, "svg"));
        Assert.IsType<PngExporter>(LabelExport.Find(new ModuleCatalog(), "x.png"));
        Assert.Null(LabelExport.Find(null, "x.doc"));
        Assert.Equal(3, LabelExport.Available(null).Count);
        Assert.All(LabelExport.Available(null), e => Assert.False(string.IsNullOrWhiteSpace(e.DisplayName)));
    }

    // ================= Hilfen =================

    private static int Pages(string pdf) => PageRegex().Matches(pdf).Count;

    private static void AssertPageSize(byte[] pdf, int page, double widthMm, double heightMm)
    {
        using var image = Plakette.Core.Rendering.Images.PdfDecoder.Decode(pdf, page);
        Assert.Equal(widthMm, image.WidthMm, 1);
        Assert.Equal(heightMm, image.HeightMm, 1);
    }

    [GeneratedRegex(@"/Type\s*/Page[^s]")]
    private static partial Regex PageRegex();

    private static int IndexOf(byte[] bytes, string chunk)
    {
        var pattern = Encoding.ASCII.GetBytes(chunk);
        return bytes.AsSpan().IndexOf(pattern) + pattern.Length;
    }

    private static SKBitmap RenderSvg(byte[] svg, int width, int height)
    {
        using var source = new Svg.Skia.SKSvg();
        using var stream = new MemoryStream(svg);
        var picture = source.Load(stream) ?? throw new InvalidOperationException("SVG");
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        var bounds = picture.CullRect;
        canvas.Scale(width / bounds.Width, height / bounds.Height);
        canvas.DrawPicture(picture);
        return bitmap;
    }
}
