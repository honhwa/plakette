// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages;

/// <summary>B17: Druckersprachen EPL2, CPCL, TSPL, DPL, SBPL und ZPL im Grafikmodus – Golden Files, Vorschau = Druck, Fehler.</summary>
public sealed class PrinterLanguageTests
{
    /// <summary>
    /// Spezifikation 0.3 §7 C1 Nr. 10: alle umgesetzten Rohsprachen außer ZPL, aus dem Sprachkatalog – eine neue Sprache (C2, C4)
    /// läuft hier mit, sobald ihr Erzeuger eingetragen ist, ohne diese Liste zu ändern.
    /// </summary>
    private static readonly PrinterLanguage[] s_raw =
        [.. PrinterLanguageCatalog.Implemented.Where(i => i.Raw && i.Language != PrinterLanguage.Zpl).Select(i => i.Language)];

    public static TheoryData<PrinterLanguage> RawLanguages()
    {
        var data = new TheoryData<PrinterLanguage>();
        foreach (var language in s_raw) data.Add(language);
        return data;
    }

    /// <summary>
    /// Die Rohsprachen mit Golden File <c>b17_&lt;sprache&gt;</c> aus 0.2 (Formatversion 2). Sprachen aus 0.3 (C2, C4)
    /// prüfen ihre Bytes mit eigenen Golden Files <c>c&lt;N&gt;_…</c> aus <see cref="LanguageCases"/> (§8.4) – hier laufen
    /// für sie nur die Prüfungen ohne Golden File.
    /// </summary>
    public static TheoryData<PrinterLanguage> GoldenLanguages()
    {
        var data = new TheoryData<PrinterLanguage>();
        foreach (var language in s_raw.Where(l => !IsNewLanguage(l))) data.Add(language);
        return data;
    }

    /// <summary>Eine Sprache aus 0.3 (Formatversion 3, E1)?</summary>
    private static bool IsNewLanguage(PrinterLanguage language) => PrinterLanguageCatalog.MinFormatVersion(language) > 2;

    /// <summary>
    /// Ein kleines Etikett mit Rahmen, Linie, Balken, Text und Barcode. Für eine Sprache aus 0.3 (cab JScript, Brother QL) ist
    /// es der erste gemeinsame Fall aus <see cref="LanguageCases"/> (§4.7 Nr. 8): dort passen Auflösung und Medium zur
    /// Sprache (Brother QL kennt nur 300 dpi und feste Medien), sodass C2/C4 diese Prüfungen ohne Änderung hier bestehen;
    /// <paramref name="width"/> und <paramref name="height"/> gelten dann nicht.
    /// </summary>
    internal static LabelDocument Sample(PrinterLanguage language, double width = 40, double height = 20)
    {
        if (IsNewLanguage(language) && PrinterLanguageCatalog.Find(language) is { } info) return LanguageCases.For(info.Key)[0].Document;
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = width, HeightMm = height, Darkness = 20, SpeedIps = 4 } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        doc.Items.AddRange(
        [
            new RectangleItem { Id = "r1", X = 1, Y = 1, WidthMm = width - 2, HeightMm = height - 2, ThicknessMm = 0.5 },
            new LineItem { Id = "l1", X = 3, Y = 9, LengthMm = 20, ThicknessMm = 0.5 },
            new RectangleItem { Id = "f1", X = 30, Y = 3, WidthMm = 4, HeightMm = 4, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid },
            new TextItem { Id = "t1", X = 3, Y = 3, Content = "AB12", FontHeightMm = 3 },
            new BarcodeItem { Id = "b1", X = 3, Y = 11, Symbology = Symbology.Code128, Content = "42", HeightMm = 5, HumanReadable = HumanReadablePosition.None },
        ]);
        return doc;
    }

    private static byte[] Bytes(LabelDocument doc, int copies = 1, int quantity = 1) =>
        PrinterLanguages.WriteJob(new PrintJob(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(), doc.Setup.Printer!.Language);

    // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster, docs/development.md „Golden files“)
    [TextRasterGoldenTheory]
    [MemberData(nameof(GoldenLanguages))]
    public void Golden_File_je_Sprache(PrinterLanguage language) =>
        LanguageGolden.AssertMatches("b17_" + language.ToString().ToLowerInvariant(), GoldenBytes(language));

    /// <summary>
    /// Die Bytes der Golden Files <c>b17_&lt;sprache&gt;</c>, auf diesem System geschrieben: das Muster-Etikett mit 2 Kopien;
    /// Sprachen, die immer das ganze Etikett als Bild laden (DPL; ab 0.3 auch cab JScript), mit kleinerem Etikett.
    /// </summary>
    internal static byte[] GoldenBytes(PrinterLanguage language) =>
        Bytes(WholeLabel(language) ? Sample(language, 20, 10) : Sample(language), copies: 2);

    [Fact]
    public void Neue_Sprachen_laufen_ohne_Aenderung_dieser_Datei_mit()
    {
        // Spezifikation 0.3 §7 C1 Nr. 10: Golden Files b17_ nur für die Sprachen aus 0.2; JScript/QL nehmen ihr Muster aus den
        // gemeinsamen Fällen (Auflösung und Medium der Sprache), sobald ihr Erzeuger eingetragen ist
        Assert.Equal(5, GoldenLanguages().Count);
        Assert.Equal([PrinterLanguage.Epl2, PrinterLanguage.Cpcl, PrinterLanguage.Tspl, PrinterLanguage.Dpl, PrinterLanguage.Sbpl], s_raw.Where(l => !IsNewLanguage(l)));
        Assert.Equal(s_raw.Length, RawLanguages().Count);
        var ql = Sample(PrinterLanguage.BrotherQl);
        Assert.Equal((PrinterLanguage.BrotherQl, 300, 62.0), (ql.Setup.Printer!.Language, ql.Setup.Dpi, ql.Setup.WidthMm));
        var jscript = Sample(PrinterLanguage.Jscript);
        Assert.Equal((PrinterLanguage.Jscript, 203, 40.0, 20.0), (jscript.Setup.Printer!.Language, jscript.Setup.Dpi, jscript.Setup.WidthMm, jscript.Setup.HeightMm));
        Assert.Equal(203, Sample(PrinterLanguage.Epl2).Setup.Dpi);
    }

    [Fact]
    public void Golden_File_ZPL_im_Grafikmodus()
    {
        var doc = Sample(PrinterLanguage.Zpl, 20, 10);
        doc.Setup.Printer!.WholeLabelAsGraphic = true;
        var zpl = Encoding.ASCII.GetString(Bytes(doc));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(zpl, @"\^GFA"));
        Assert.DoesNotContain("^GB", zpl, StringComparison.Ordinal);
        // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster); der Aufbau oben gilt überall
        LanguageGolden.AssertMatchesTextRaster("b17_zpl_graphic", Encoding.ASCII.GetBytes(zpl));
    }

    [Theory]
    [MemberData(nameof(RawLanguages))]
    public void Elemente_ergeben_genau_die_Vorschau(PrinterLanguage language)
    {
        var doc = Sample(language);
        var writer = PrinterLanguages.CreateWriter(doc, language);
        var elements = writer.Elements(ResolvedLabel.Empty);
        Assert.Equal(Preview(doc), Composite(elements, doc));
        if (!writer.WholeLabelOnly)
        {
            // Rahmen, Linie und Balken als Balken-Befehle, Text und Barcode als Grafik
            Assert.True(elements.OfType<BarElement>().Count() >= 6);
            Assert.Equal(2, elements.OfType<GraphicElement>().Count());
        }
        else
        {
            Assert.IsType<GraphicElement>(Assert.Single(elements));
        }
    }

    [Theory]
    [MemberData(nameof(RawLanguages))]
    public void Invertiertes_Objekt_druckt_das_ganze_Etikett_als_Grafik(PrinterLanguage language)
    {
        var doc = Sample(language);
        doc.Items.Add(new InverseItem { Id = "i1", X = 2, Y = 2, WidthMm = 10, HeightMm = 6 });
        var elements = PrinterLanguages.CreateWriter(doc, language).Elements(ResolvedLabel.Empty);
        Assert.IsType<GraphicElement>(Assert.Single(elements));
        Assert.Equal(Preview(doc), Composite(elements, doc));
    }

    [Theory]
    [MemberData(nameof(RawLanguages))]
    public void Ganzes_Etikett_als_Grafik_auf_Wunsch(PrinterLanguage language)
    {
        var doc = Sample(language);
        doc.Setup.Printer!.WholeLabelAsGraphic = true;
        var elements = PrinterLanguages.CreateWriter(doc, language).Elements(ResolvedLabel.Empty);
        Assert.IsType<GraphicElement>(Assert.Single(elements));
        Assert.Equal(Preview(doc), Composite(elements, doc));
    }

    [Fact]
    public void Verschiebung_und_Drehung_rechnet_der_Erzeuger_ein()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 40, HeightMm = 20, OffsetXMm = 1, Rotate180 = true } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Tspl };
        doc.Items.Add(new RectangleItem { Id = "f", X = 0, Y = 0, WidthMm = 5, HeightMm = 5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        var bar = Assert.IsType<BarElement>(Assert.Single(PrinterLanguages.CreateWriter(doc, PrinterLanguage.Tspl).Elements(ResolvedLabel.Empty)));
        int w = Units.ToDots(40, 203), h = Units.ToDots(20, 203), side = Units.ToDots(5, 203), shift = Units.ToDots(1, 203);
        Assert.Equal(new BarElement(w - shift - side, h - side, side, side), bar);
    }

    [Fact]
    public void Kopien_ueber_der_Grenze_der_Sprache_gehen_in_mehreren_Bloecken()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 20, HeightMm = 10 } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 5, ThicknessMm = 0.5 });
        var epl = Encoding.ASCII.GetString(Bytes(doc, copies: 1, quantity: 70_000));
        Assert.Contains("\nP65535\n", epl, StringComparison.Ordinal);
        Assert.Contains("\nP4465\n", epl, StringComparison.Ordinal);
    }

    [Fact]
    public void Zaehler_ergibt_einen_Block_je_Etikett()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 30, HeightMm = 10 } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Tspl };
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Items.Add(new TextItem { Id = "t", X = 1, Y = 1, Content = "{N}", FontHeightMm = 3 });
        var tspl = Encoding.ASCII.GetString(Bytes(doc, copies: 2, quantity: 3));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(tspl, "PRINT 1,2").Count);
    }

    [Theory]
    [MemberData(nameof(RawLanguages))]
    public void RFID_und_NFC_sind_ein_Fehler_am_Objekt(PrinterLanguage language)
    {
        var doc = Sample(language);
        doc.Items.Add(new NfcTagItem { Id = "n1", Data = "D1" });
        var ex = Assert.Throws<ZplException>(() => Bytes(doc));
        Assert.Equal("n1", Assert.Single(ex.Errors).ItemId);
    }

    [Fact]
    public void Immer_Druckerelement_geht_nicht_fuer_Text()
    {
        var doc = Sample(PrinterLanguage.Cpcl);
        doc.Items.OfType<TextItem>().Single().PrintMode = PrintElementMode.AlwaysElement;
        var ex = Assert.Throws<ZplException>(() => Bytes(doc));
        Assert.Equal("t1", Assert.Single(ex.Errors).ItemId);
    }

    [Fact]
    public void Immer_Grafik_auch_fuer_Linien()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 20, HeightMm = 10 } };
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 5, ThicknessMm = 0.5, PrintMode = PrintElementMode.AlwaysGraphic });
        Assert.IsType<GraphicElement>(Assert.Single(PrinterLanguages.CreateWriter(doc, PrinterLanguage.Epl2).Elements(ResolvedLabel.Empty)));
    }

    [Fact]
    public void Druckerzaehler_gehen_nur_in_ZPL()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 30, HeightMm = 10 } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1, PrinterCounter = PrinterResourceUse.Always });
        doc.Items.Add(new TextItem { Id = "t", X = 1, Y = 1, Content = "{N}", FontHeightMm = 3 });
        var job = new PrintJob(doc, 2, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
        var engine = LabelDataEngine.ForJob(job, new FixedClock());
        if (engine.Resolve(0).PrinterFields.Count == 0) return;
        Assert.Throws<ZplException>(() => Bytes(doc, quantity: 2));
    }

    [Fact]
    public void Auftragseinstellungen_von_B10_brechen_in_anderen_Sprachen_ab()
    {
        // Zusammenführung B10/B17: Store, Sätze, übersprungene Etiketten und Seiten setzt nur der ZPL-Erzeuger um
        foreach (var settings in new[]
        {
            new Plakette.Core.Printing.Jobs.JobSettings { Store = Plakette.Core.Printing.Jobs.StoreMode.Store },
            new Plakette.Core.Printing.Jobs.JobSettings { Sets = 2 },
            new Plakette.Core.Printing.Jobs.JobSettings { SkippedLabels = 1 },
            new Plakette.Core.Printing.Jobs.JobSettings { Mode = Plakette.Core.Printing.Jobs.QuantityMode.Pages },
        })
        {
            var doc = Sample(PrinterLanguage.Epl2);
            var job = new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()) { Settings = settings };
            Assert.Throws<ZplException>(() => PrinterLanguages.WriteJob(job, new FixedClock(), PrinterLanguage.Epl2));
        }
        var plain = Sample(PrinterLanguage.Epl2);
        var ok = new PrintJob(plain, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()) { Settings = new Plakette.Core.Printing.Jobs.JobSettings { TestPrint = true } };
        Assert.NotEmpty(PrinterLanguages.WriteJob(ok, new FixedClock(), PrinterLanguage.Epl2));
    }

    [Fact]
    public void Sprache_des_Auftrags_aus_Drucker_und_Etikett()
    {
        var doc = new LabelDocument();
        var zpl = new PrinterDefinition("a", "A", PrinterKind.Network, "h");
        var tspl = zpl with { Language = PrinterLanguage.Tspl };
        Assert.Equal(PrinterLanguage.Zpl, PrinterLanguages.Resolve(doc, zpl));
        Assert.Equal(PrinterLanguage.Tspl, PrinterLanguages.Resolve(doc, tspl));
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        Assert.Equal(PrinterLanguage.Epl2, PrinterLanguages.Resolve(doc, zpl));
        Assert.NotNull(PrinterLanguages.Conflict(doc, tspl));
        Assert.Null(PrinterLanguages.Conflict(doc, zpl));
        doc.Setup.Printer.Language = PrinterLanguage.Raster;
        Assert.Equal(PrinterLanguage.Raster, PrinterLanguages.Resolve(doc, tspl));
        Assert.NotNull(PrinterLanguages.Conflict(doc, zpl));
        Assert.Null(PrinterLanguages.Conflict(doc, zpl with { Kind = PrinterKind.File }));
    }

    [Fact]
    public void Namen_und_Endungen_aller_Sprachen()
    {
        foreach (var language in PrinterLanguages.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(PrinterLanguages.DisplayName(language)));
            Assert.StartsWith(".", PrinterLanguages.Extension(language), StringComparison.Ordinal);
        }
        // Spezifikation 0.3 §4.1: die noch nicht gedruckten Sprachen fehlen in der Auswahl
        Assert.Equal(PrinterLanguageCatalog.All.Count(i => i.Implemented), PrinterLanguages.All.Count);
        Assert.All(PrinterLanguageCatalog.All.Where(i => !i.Implemented), i => Assert.DoesNotContain(i.Language, PrinterLanguages.All));
        Assert.False(PrinterLanguages.IsRaw(PrinterLanguage.Raster));
    }

    [Fact]
    public void Seitenlayout_nur_im_Raster()
    {
        var doc = new LabelDocument();
        doc.Setup.Layout.Columns = 2;
        doc.Setup.Paper.Kind = PaperKind.Sheet;
        doc.Setup.Print.Duplex = DuplexMode.Duplex;
        Assert.Contains("setup.layout.columns", PrintSupport.Unsupported(doc, PrinterLanguage.Tspl));
        Assert.Empty(PrintSupport.Unsupported(doc, PrinterLanguage.Raster));
    }

    [Fact]
    public void DPL_Bild_ist_ein_BMP_mit_einem_Bit()
    {
        var image = new MonoBitmap(10, 3);
        image.Set(0, 0);
        var bmp = BitmapFormats.Bmp(image, BitmapFormats.DplPixelsPerMeter);
        Assert.Equal((byte)'B', bmp[0]);
        Assert.Equal(1, BitConverter.ToUInt16(bmp, 28));
        Assert.Equal(bmp.Length, BitConverter.ToInt32(bmp, 2));
        // Unterste Zeile der Datei ist die oberste des Bildes: erstes Bit 0 = schwarz
        int rowStart = 62 + 2 * 4;
        Assert.Equal(0x7F, bmp[rowStart] & 0xFF);
    }

    /// <summary>Lädt die Sprache immer das ganze Etikett als ein Bild (DPL, cab JScript)?</summary>
    private static bool WholeLabel(PrinterLanguage language) => PrinterLanguages.CreateWriter(Sample(language), language).WholeLabelOnly;

    /// <summary>
    /// Das Etikett wie die Vorschau in 1 Bit, in der Lage des Drucks (Drehung, Verschiebung), im Punktraster der Sprache des
    /// Etiketts (Spezifikation 0.3 §4.6).
    /// </summary>
    private static string Preview(LabelDocument doc)
    {
        var info = PrinterLanguageCatalog.Find(doc.Setup.Printer?.Language ?? PrinterLanguage.Zpl);
        using var bitmap = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { DotsPerMm = info?.DotsPerMm });
        return Hash(MonoBitmap.From(bitmap));
    }

    private static string Composite(IReadOnlyList<LabelElement> elements, LabelDocument doc)
    {
        var pitch = PrinterLanguageCatalog.Pitch(doc.Setup.Printer?.Language ?? PrinterLanguage.Zpl, doc.Setup.Dpi);
        var result = new MonoBitmap(Units.ToDots(doc.Setup.WidthMm, pitch), Units.ToDots(doc.Setup.HeightMm, pitch));
        foreach (var element in elements)
        {
            if (element is BarElement bar) result.Fill(bar.X, bar.Y, bar.Width, bar.Height);
            else if (element is GraphicElement graphic) result.Or(graphic.Bitmap, graphic.X, graphic.Y);
        }
        return Hash(result);
    }

    private static string Hash(MonoBitmap bitmap) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bitmap.Bits));

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
