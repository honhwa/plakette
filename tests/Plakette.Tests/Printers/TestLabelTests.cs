// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Printing.TestLabels;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using Plakette.Tests.Barcodes;
using Plakette.Tests.TestSupport;
using Plakette.UI.Printers;

namespace Plakette.Tests.Printers;

/// <summary>
/// Das Testetikett (ICT-Baden-Werbeetikett mit Prüfteilen): je Format ein eigenes Layout, alles auf dem Etikett und im
/// Druckbereich, nichts überdeckt sich, QR-Code und Code 128 lesbar, in allen Sprachen der Oberfläche und Druckersprachen.
/// </summary>
public sealed class TestLabelTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 14, 5, 0, TimeSpan.FromHours(1));

    private static PrinterDefinition Zpl(int dpi) => new("t", "Lager {Halle} 2", PrinterKind.File, "x.zpl", dpi);

    [Theory]
    [InlineData(40, 6, TestLabelDesign.Tape)]
    [InlineData(64, 9, TestLabelDesign.Tape)]
    [InlineData(100, 18, TestLabelDesign.Banner)]
    [InlineData(25, 25, TestLabelDesign.Tiny)]
    [InlineData(50, 25, TestLabelDesign.Small)]
    [InlineData(38, 25, TestLabelDesign.Small)]
    [InlineData(57, 32, TestLabelDesign.Small)]
    [InlineData(26, 84, TestLabelDesign.Column)]
    [InlineData(100, 50, TestLabelDesign.Medium)]
    [InlineData(76, 51, TestLabelDesign.Medium)]
    [InlineData(150, 100, TestLabelDesign.Medium)]
    [InlineData(100, 150, TestLabelDesign.Poster)]
    [InlineData(100, 100, TestLabelDesign.Poster)]
    [InlineData(200, 287, TestLabelDesign.Sheet)]
    public void Jede_Groesse_bekommt_ihre_Gestaltung(double width, double height, TestLabelDesign design) =>
        Assert.Equal(design, TestLabelDesigner.Choose(width, height));

    public static TheoryData<int, string> ZplFormats()
    {
        var data = new TheoryData<int, string>();
        foreach (var dpi in new[] { 203, 300, 600 })
            foreach (var format in TestLabelFormats.For(Zpl(dpi)))
                data.Add(dpi, format.Key);
        return data;
    }

    [Theory]
    [MemberData(nameof(ZplFormats))]
    public void Testetikett_liegt_ganz_auf_dem_Etikett_ohne_Ueberdeckung_mit_lesbarem_QR_Code(int dpi, string key)
    {
        var printer = Zpl(dpi);
        var format = TestLabelFormats.Resolve(printer, key);
        var doc = TestLabelFormats.Create(printer, Now, format);

        Assert.Equal((format.WidthMm, format.HeightMm, dpi), (doc.Setup.WidthMm, doc.Setup.HeightMm, doc.Setup.Dpi));
        Assert.Empty(doc.Variables);
        Assert.Empty(LabelValidator.Validate(doc));
        AssertLaidOut(doc, DotPitch.Zebra(dpi), new TestLabelArea(0, 0, format.WidthMm, format.HeightMm));
        // Logo, Kurzname oder Fußzeile und QR-Code stehen auf jedem Format; ab 38 × 25 mm auch der Code 128
        Assert.Contains(doc.Items, i => i is ImageItem);
        var texts = Texts(doc);
        Assert.Contains(texts, t => t.Contains(TestLabelBrand.ShortName, StringComparison.Ordinal) || t == PrinterStrings.Printers_TestLabel_Footer);
        var qr = Assert.Single(doc.Items.OfType<BarcodeItem>(), b => b.Symbology == Symbology.QrCode);
        Assert.Equal(TestLabelBrand.Url, qr.Content);
        Assert.True(qr.ModuleWidthDots / Units.DotsPerMm(dpi) >= TestLabelComposer.MinQrModuleMm - 1e-9);
        if (format.WidthMm >= 38) Assert.Contains(doc.Items, i => i is BarcodeItem { Symbology: Symbology.Code128 });
        AssertCodesRead(doc, DotPitch.Zebra(dpi));
    }

    [Fact]
    public void Kleine_und_grosse_Formate_haben_ein_eigenes_Layout_statt_skaliert_zu_werden()
    {
        // Kein bloßes Skalieren: die Gestaltung wechselt mit der Größe, ebenso Zahl und Art der Teile
        var printer = Zpl(203);
        var small = TestLabelFormats.Create(printer, Now, TestLabelFormats.Resolve(printer, "50x25"));
        var medium = TestLabelFormats.Create(printer, Now, TestLabelFormats.Resolve(printer, "100x50"));
        var large = TestLabelFormats.Create(printer, Now, TestLabelFormats.Resolve(printer, "100x150"));
        // Werbetext und Fußzeile nur, wo Platz ist
        Assert.DoesNotContain(PrinterStrings.Printers_TestLabel_Promo, Texts(small));
        Assert.Contains(PrinterStrings.Printers_TestLabel_Footer, Texts(medium));
        Assert.Contains(PrinterStrings.Printers_TestLabel_Promo, Texts(large));
        Assert.Contains(PrinterStrings.Printers_TestLabel_Footer, Texts(large));
        // Prüfteile: Name, Sprache und dpi, Umlaute
        foreach (var doc in new[] { small, medium, large })
        {
            var all = string.Join("\n", Texts(doc));
            Assert.Contains("Lager {Halle} 2", all, StringComparison.Ordinal);
            Assert.Contains("ZPL", all, StringComparison.Ordinal);
            Assert.Contains("203 dpi", all, StringComparison.Ordinal);
            Assert.Contains(TestLabelDesigner.Umlauts, all, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Ohne_Wahl_50x25_bei_Etikettendruckern_A4_oder_Letter_beim_Rasterdruck()
    {
        Assert.Equal("50x25", TestLabelFormats.Default(Zpl(203)).Key);
        var raster = new PrinterDefinition("r", "Büro", PrinterKind.System, "Q", 300) { Language = PrinterLanguage.Raster };
        Assert.Contains(TestLabelFormats.Default(raster).Key, new[] { "a4", "letter" });
        Assert.Equal("ql-62", TestLabelFormats.Default(new PrinterDefinition("q", "QL", PrinterKind.System, "Q") { Language = PrinterLanguage.BrotherQl }).Key);
        // Unbekannte Kennung: die Vorgabe
        Assert.Equal("50x25", TestLabelFormats.Resolve(Zpl(203), "gibt-es-nicht").Key);
        // Zu breite Formate stehen bei einem schmalen Drucker nicht zur Wahl
        var narrow = Zpl(203) with { ProfileId = "jscript-2in", Language = PrinterLanguage.Jscript };
        Assert.All(TestLabelFormats.For(narrow), f => Assert.True(f.WidthMm <= 60, f.Key));
    }

    [Fact]
    public void Bogen_ueber_den_Treiber_mit_Rahmen_am_Druckbereich()
    {
        var raster = new PrinterDefinition("r", "Büro", PrinterKind.System, "Q", 300) { Language = PrinterLanguage.Raster };
        foreach (var key in new[] { "a4", "letter" })
        {
            var format = TestLabelFormats.Resolve(raster, key);
            var doc = TestLabelFormats.Create(raster, Now, format);
            Assert.Equal(TestLabelDesign.Sheet, TestLabelDesigner.Choose(doc.Setup.WidthMm, doc.Setup.HeightMm));
            var frame = Assert.IsType<RectangleItem>(doc.Items[0]);
            Assert.Equal(TestLabelFormats.SheetMarginMm, frame.X, 2);
            Assert.Contains(PrinterStrings.Printers_TestLabel_Frame, Texts(doc));
            AssertLaidOut(doc, DotPitch.Zebra(300), new TestLabelArea(0, 0, format.WidthMm, format.HeightMm).Inset(TestLabelFormats.SheetMarginMm));
            AssertCodesRead(doc, DotPitch.Zebra(300));
        }
    }

    [Fact]
    public void Brother_QL_jedes_Medium_im_Druckbereich_und_druckbar()
    {
        var printer = new PrinterDefinition("q", "QL-820NWB", PrinterKind.File, "x.bin") { Language = PrinterLanguage.BrotherQl };
        var pitch = PrinterLanguageCatalog.Pitch(PrinterLanguage.BrotherQl, BrotherQlMedia.Dpi);
        foreach (var format in TestLabelFormats.For(printer))
        {
            var job = TestLabel.Job(printer, Now, formatKey: format.Key);
            Assert.Equal(300, job.Document.Setup.Dpi);
            Assert.Empty(BrotherQlMedia.Problems(job.Document.Setup));
            Assert.Empty(PrintSupport.Unsupported(job.Document, PrinterLanguage.BrotherQl));
            // Der Erzeuger lehnt nichts außerhalb des Druckbereichs ab
            Assert.NotEmpty(PrinterLanguages.WriteJob(job, new Clock(), PrinterLanguage.BrotherQl));
            AssertLaidOut(job.Document, pitch, new TestLabelArea(0, 0, format.WidthMm, format.HeightMm));
            Assert.Contains(Texts(job.Document), t => t.Contains(TestLabelBrand.ShortName, StringComparison.Ordinal) || t == PrinterStrings.Printers_TestLabel_Footer);
            AssertCodesRead(job.Document, pitch);
        }
    }

    [Fact]
    public void Testetikett_geht_in_jeder_Druckersprache()
    {
        foreach (var info in PrinterLanguageCatalog.Implemented)
        {
            var printer = Zpl(203) with { Language = info.Language };
            var job = TestLabel.Job(printer, Now);
            Assert.Empty(PrintSupport.Unsupported(job.Document, info.Language));
            // Rasterdruck über den Treiber hat keine Druckerbefehle (gedruckt wird das Bild)
            if (PrinterLanguages.IsRaw(info.Language)) Assert.NotEmpty(PrinterLanguages.WriteJob(job, new Clock(), info.Language));
        }
    }

    [Fact]
    public void Jeder_Text_passt_ganz_in_allen_Sprachen_der_Oberflaeche()
    {
        var previousUi = CultureInfo.CurrentUICulture;
        var previous = CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (var key in new[] { "25x25", "50x25", "57x32", "76x51", "100x50", "100x150" })
                {
                    var doc = TestLabelFormats.Create(Zpl(203), Now, TestLabelFormats.Resolve(Zpl(203), key));
                    foreach (var text in doc.Items.OfType<TextItem>())
                    {
                        var content = LabelRenderer.ResolveContent(text, ResolvedLabel.Empty, out var error);
                        Assert.Null(error);
                        var block = TextBlock.Create(text, content, 203);
                        Assert.False(block.Overflowed || block.BrokeWord, $"{culture}, {key}: {content}");
                    }
                    var texts = Texts(doc);
                    Assert.Contains(texts, t => t.Contains(TestLabelBrand.ShortName, StringComparison.Ordinal) || t == PrinterStrings.Printers_TestLabel_Footer);
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Logo_ist_einfarbig_ohne_Rasterung()
    {
        var doc = TestLabelFormats.Create(Zpl(203), Now);
        var logo = Assert.Single(doc.Items.OfType<ImageItem>());
        Assert.Equal(DitherMode.Threshold, logo.DitherMode);
        var svg = Encoding.UTF8.GetString(Convert.FromBase64String(logo.ImageBase64));
        // Nur Schwarz und Weiß, keine Schrift (Umrisse), Hinweis auf die Marke
        var colors = System.Text.RegularExpressions.Regex.Matches(svg, "#[0-9A-Fa-f]{6}").Select(m => m.Value.ToUpperInvariant()).Distinct().ToList();
        Assert.All(colors, c => Assert.Contains(c, new[] { "#000000", "#FFFFFF" }));
        Assert.DoesNotContain("<text", svg, StringComparison.Ordinal);
        Assert.Contains("Marke der ICT Baden GmbH", svg, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Testetikett_an_Datei_Drucker_im_Temp_Ordner()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("t", "Datei 300", PrinterKind.File, temp.File("test.zpl"), 300);
        var job = TestLabel.Job(printer, Now);
        var result = await new PrintService(new Clock()).PrintAsync(job, printer, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(1, result.LabelCount);
        var zpl = File.ReadAllText(temp.File("test.zpl"), Encoding.UTF8);
        Assert.Equal(ZplWriter.WriteJob(job, new Clock()), zpl);
        Assert.Contains("^PW600\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^LL300\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^BC", zpl, StringComparison.Ordinal);
        // Code 128 mit Wechsel in Zeichensatz C für die Ziffern („TEST-“, „300“)
        Assert.Contains("^FD>:TEST-", zpl, StringComparison.Ordinal);
        Assert.Contains("^BQ", zpl, StringComparison.Ordinal);
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
        Assert.Contains("^PQ1,0,1,Y", zpl, StringComparison.Ordinal);
        Assert.EndsWith("^XZ\n", zpl, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> AllPrinterFormats()
    {
        var data = new TheoryData<string, string>();
        foreach (var (id, printer) in CheckPrinters())
            foreach (var format in TestLabelFormats.For(printer))
                data.Add(id, format.Key);
        return data;
    }

    private static IEnumerable<(string Id, PrinterDefinition Printer)> CheckPrinters()
    {
        yield return ("zpl-203", Zpl(203));
        yield return ("zpl-300", Zpl(300));
        yield return ("zpl-600", Zpl(600));
        yield return ("cpcl-203", Zpl(203) with { Language = PrinterLanguage.Cpcl });
        yield return ("raster-300", new PrinterDefinition("r", "Büro", PrinterKind.System, "Q", 300) { Language = PrinterLanguage.Raster });
        yield return ("ql", new PrinterDefinition("q", "QL-820NWB", PrinterKind.File, "x.bin") { Language = PrinterLanguage.BrotherQl });
        yield return ("pt", new PrinterDefinition("p", "PT-P710BT", PrinterKind.File, "x.bin", 180) { Language = PrinterLanguage.BrotherPt });
    }

    [Theory]
    [MemberData(nameof(AllPrinterFormats))]
    public void Eigene_Etikettpruefung_findet_keine_Ruhezone_und_kein_zu_kleines_Modul(string printerId, string key)
    {
        var printer = CheckPrinters().Single(p => p.Id == printerId).Printer;
        var doc = TestLabelFormats.Create(printer, Now, TestLabelFormats.Resolve(printer, key));
        var issues = LabelCheck.Run(doc, new LabelCheckOptions { Clock = new Clock(), CheckRecords = false });
        var barcode = issues.Where(i => i.Code is "check.barcode.quietZone" or "check.barcode.module").Select(i => i.Message).ToList();
        Assert.True(barcode.Count == 0, $"{printerId} {key}: " + string.Join(" | ", barcode));
        Assert.All(doc.Items.OfType<BarcodeItem>(), b => Assert.True(b.ModuleWidthDots / Units.DotsPerMm(doc.Setup.Dpi) >= LabelCheck.MinModuleMm - 1e-9));
    }

    [Fact]
    public void Gemerkte_Rolle_bestimmt_Format_Materialart_und_Band()
    {
        // Schwarzmarke 100 × 50: Format aus der Liste, aber mit der Materialart der Rolle
        var mark = Zpl(203) with { LoadedMedia = new LoadedMedia { WidthMm = 100, LengthMm = 50, Media = MediaType.BlackMark } };
        var loaded = Assert.IsType<TestLabelFormat>(TestLabelFormats.Loaded(mark));
        Assert.Equal((100.0, 50.0, MediaType.BlackMark), (loaded.WidthMm, loaded.HeightMm, loaded.Media));
        Assert.Equal(loaded, TestLabelFormats.Resolve(mark, TestLabelFormats.LoadedKey));
        Assert.Equal(loaded, TestLabelFormats.Preferred(mark));
        Assert.Equal(MediaType.BlackMark, TestLabelFormats.Create(mark, Now, loaded).Setup.Media);
        Assert.Contains("^MNM", ZplWriter.WriteJob(new PrintJob(TestLabelFormats.Create(mark, Now, loaded), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new Clock()), StringComparison.Ordinal);

        // Eine Größe, die nicht in der Liste steht
        var odd = TestLabelFormats.Loaded(Zpl(203) with { LoadedMedia = new LoadedMedia { WidthMm = 70, LengthMm = 40 } })!;
        Assert.Equal((70.0, 40.0, MediaType.Gap), (odd.WidthMm, odd.HeightMm, odd.Media));

        // Endlosmaterial (ohne Länge gemerkt): in seiner Breite, mit fester Länge, endlos
        var roll = TestLabelFormats.Loaded(Zpl(203) with { LoadedMedia = new LoadedMedia { WidthMm = 104, Media = MediaType.Continuous } })!;
        Assert.Equal((104.0, MediaType.Continuous), (roll.WidthMm, roll.Media));
        Assert.True(roll.HeightMm > 0);
        var ql = new PrinterDefinition("q", "QL", PrinterKind.File, "x.bin") { Language = PrinterLanguage.BrotherQl };
        foreach (var width in new[] { 29.0, 38, 50, 62 })
        {
            var qlRoll = TestLabelFormats.Loaded(ql with { LoadedMedia = new LoadedMedia { WidthMm = width, Media = MediaType.Continuous } })!;
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"ql-{width}"), qlRoll.Key);
            Assert.Empty(BrotherQlMedia.Problems(TestLabelFormats.Create(ql, Now, qlRoll).Setup));
        }

        // P-touch: das Band der gemerkten Breite
        var pt = new PrinterDefinition("p", "PT", PrinterKind.File, "x.bin", 180) { Language = PrinterLanguage.BrotherPt, LoadedMedia = new LoadedMedia { WidthMm = 24 } };
        Assert.Equal("tape-24", TestLabelFormats.Preferred(pt).Key);

        // Ohne Rolle oder ohne Länge bei Einzeletiketten: das Vorgabeformat
        Assert.Null(TestLabelFormats.Loaded(Zpl(203)));
        Assert.Null(TestLabelFormats.Loaded(Zpl(203) with { LoadedMedia = new LoadedMedia { WidthMm = 100, Media = MediaType.Gap } }));
        Assert.Equal("50x25", TestLabelFormats.Preferred(Zpl(203)).Key);
        Assert.Equal("50x25", TestLabelFormats.Resolve(Zpl(203), TestLabelFormats.LoadedKey).Key);
    }

    public static TheoryData<string, string> NeutralFormats()
    {
        var data = new TheoryData<string, string>();
        foreach (var (id, key) in new[] { ("zpl-203", "25x25"), ("zpl-203", "50x25"), ("zpl-300", "38x25"), ("zpl-203", "100x50"), ("zpl-203", "100x150"),
                     ("zpl-203", "100x100"), ("raster-300", "a4"), ("ql", "ql-29x90"), ("ql", "ql-62"), ("pt", "tape-6"), ("pt", "tape-24") })
            data.Add(id, key);
        return data;
    }

    [Theory]
    [MemberData(nameof(NeutralFormats))]
    public void Ohne_Werbung_nur_Rahmen_und_Pruefteile(string printerId, string key)
    {
        var printer = CheckPrinters().Single(p => p.Id == printerId).Printer;
        var format = TestLabelFormats.Resolve(printer, key);
        var doc = TestLabelFormats.Create(printer, Now, format, branded: false);

        Assert.DoesNotContain(doc.Items, i => i is ImageItem);
        Assert.DoesNotContain(doc.Items, i => i is BarcodeItem { Symbology: Symbology.QrCode });
        var all = string.Join("\n", Texts(doc));
        foreach (var promo in new[] { "ICT", TestLabelBrand.Domain, PrinterStrings.Printers_TestLabel_Promo, PrinterStrings.Printers_TestLabel_Headline, PrinterStrings.Printers_TestLabel_Footer })
            Assert.DoesNotContain(promo, all, StringComparison.Ordinal);
        Assert.Contains("dpi", all, StringComparison.Ordinal);
        Assert.IsType<RectangleItem>(doc.Items[0]);
        var pitch = printer.Language switch
        {
            PrinterLanguage.BrotherQl => PrinterLanguageCatalog.Pitch(PrinterLanguage.BrotherQl, BrotherQlMedia.Dpi),
            PrinterLanguage.BrotherPt => BrotherPtLanguage.Info.Pitch(doc.Setup.Dpi),
            _ => DotPitch.Zebra(doc.Setup.Dpi),
        };
        var area = new TestLabelArea(0, 0, doc.Setup.WidthMm, doc.Setup.HeightMm);
        AssertLaidOut(doc, pitch, printer.Language == PrinterLanguage.Raster ? area.Inset(TestLabelFormats.SheetMarginMm) : area);
        AssertCodesRead(doc, pitch);
        Assert.DoesNotContain(LabelCheck.Run(doc, new LabelCheckOptions { Clock = new Clock(), CheckRecords = false }),
            i => i.Code is "check.barcode.quietZone" or "check.barcode.module");
        if (format.WidthMm >= 50 && format.HeightMm >= 25 && printer.Language != PrinterLanguage.BrotherPt)
            Assert.Contains(doc.Items, i => i is BarcodeItem { Symbology: Symbology.Code128 });
    }

    [Fact]
    public void Ueberschrift_und_Werbetext_tragen_Namen_fuer_den_KI_Assistenten()
    {
        var doc = TestLabelFormats.Create(Zpl(203), Now, TestLabelFormats.Resolve(Zpl(203), "100x50"));
        Assert.Equal(PrinterStrings.Printers_TestLabel_Headline, LabelRenderer.ResolveContent(
            Assert.Single(doc.Items.OfType<TextItem>(), t => t.Name == TestLabelDesigner.HeadlineName), ResolvedLabel.Empty, out _));
        Assert.Equal(PrinterStrings.Printers_TestLabel_Promo, LabelRenderer.ResolveContent(
            Assert.Single(doc.Items.OfType<TextItem>(), t => t.Name == TestLabelDesigner.PromoName), ResolvedLabel.Empty, out _));
    }

    // ================= Prüfungen =================

    private static List<string> Texts(LabelDocument doc) =>
        [.. doc.Items.OfType<TextItem>().Select(t => LabelRenderer.ResolveContent(t, ResolvedLabel.Empty, out _))];

    /// <summary>
    /// Alles im Druckbereich <paramref name="area"/>, ohne Fehler, und – außer Rahmen und Linien – überdeckt sich nichts.
    /// </summary>
    private static void AssertLaidOut(LabelDocument doc, DotPitch pitch, TestLabelArea area)
    {
        int left = (int)Math.Floor(area.X * pitch.DotsPerMm) - 1, top = (int)Math.Floor(area.Y * pitch.DotsPerMm) - 1;
        int right = (int)Math.Ceiling(area.Right * pitch.DotsPerMm) + 1, bottom = (int)Math.Ceiling(area.Bottom * pitch.DotsPerMm) + 1;
        var placed = new List<(LabelItem Item, DotRect Bounds)>();
        foreach (var item in doc.Items)
        {
            var content = LabelRenderer.ResolveContent(item, ResolvedLabel.Empty, out var error);
            Assert.Null(error);
            var layout = LabelLayout.Measure(item, content, pitch);
            Assert.Null(layout.Error);
            var b = layout.Bounds;
            Assert.True(b.X >= left && b.Y >= top && b.Right <= right && b.Bottom <= bottom,
                $"{item.GetType().Name} „{content}“ {b} außerhalb {left},{top}–{right},{bottom} ({doc.Setup.WidthMm}×{doc.Setup.HeightMm})");
            if (item is not (RectangleItem or LineItem)) placed.Add((item, b));
        }
        for (int i = 0; i < placed.Count; i++)
            for (int j = i + 1; j < placed.Count; j++)
            {
                var (a, b) = (placed[i].Bounds, placed[j].Bounds);
                bool overlap = a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
                Assert.False(overlap, $"{placed[i].Item.GetType().Name} {a} überdeckt {placed[j].Item.GetType().Name} {b} ({doc.Setup.WidthMm}×{doc.Setup.HeightMm})");
            }
    }

    /// <summary>QR-Code und Code 128 lesen sich aus dem gerenderten Etikett (Rundlauf mit zxing-cpp).</summary>
    private static void AssertCodesRead(LabelDocument doc, DotPitch pitch)
    {
        using var bitmap = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { MonochromeThreshold = 128, DotsPerMm = pitch.IsZebra ? null : _ => pitch.DotsPerMm });
        if (doc.Items.OfType<BarcodeItem>().Any(b => b.Symbology == Symbology.QrCode))
            Assert.Contains(BarcodeTestReader.Read(bitmap, Symbology.QrCode), r => r.Text == TestLabelBrand.Url);
        if (doc.Items.OfType<BarcodeItem>().FirstOrDefault(b => b.Symbology == Symbology.Code128) is { } code)
            Assert.Contains(BarcodeTestReader.Read(bitmap, Symbology.Code128), r => r.Text == code.Content);
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset Now => TestLabelTests.Now;
    }
}
