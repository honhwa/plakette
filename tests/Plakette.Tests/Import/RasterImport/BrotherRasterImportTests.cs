// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Raster;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Import.RasterImport;

/// <summary>
/// Spezifikation §7 C18c: Import von Brother QL- und P-touch-Rasterdaten. Rundlauf „Etikett → Erzeuger → Importer →
/// Erzeuger“ über alle Fälle der Golden Files beider Sprachen (gleiche Bytes bzw. gleiche Rasterzeilen je Seite) und
/// kleine Handfälle mit von Hand gerechneten Bytes aus den Raster Command References (QL 1.01, PT 1.02).
/// </summary>
public sealed class BrotherRasterImportTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(1)));

    private static ImportResult Import(byte[] data, Dictionary<string, string>? settings = null)
    {
        var result = new BrotherRasterImporter().Import(new MemoryStream(data), "test.bin",
            new ImportOptions { Culture = CultureInfo.InvariantCulture, Settings = settings ?? new Dictionary<string, string>() }, CancellationToken.None);
        LabelValidator.Normalize(result.Document);
        return result;
    }

    // ================= Rundlauf über die Fälle der Erzeuger =================

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var item in LanguageCases.BrotherQl()) data.Add("ql:" + item.Name);
        foreach (var item in C4Documents.All()) data.Add("c4:" + item.Name);
        foreach (var item in C14Documents.All()) data.Add("pt:" + item.Name);
        return data;
    }

    private static (LanguageCase Case, PrinterLanguage Language) Case(string key) => key[..3] switch
    {
        "ql:" => (LanguageCases.Get("brotherQl", key[3..]), PrinterLanguage.BrotherQl),
        "c4:" => (C4Documents.Get(key[3..]), PrinterLanguage.BrotherQl),
        _ => (C14Documents.Get(key[3..]), PrinterLanguage.BrotherPt),
    };

    private static byte[] Write(LabelDocument document, int quantity, PrinterLanguage language) =>
        PrinterLanguages.WriteJob(new PrintJob(document, quantity, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock, language);

    private static IReadOnlyList<BrotherRasterPage> Pages(byte[] data, out BrotherRasterKind kind)
    {
        var reader = BrotherRasterReader.Read(data, CultureInfo.InvariantCulture, new CappedReport((_, code, _, _, _) => Assert.Fail("Leser meldet " + code)), CancellationToken.None);
        kind = reader.Kind;
        return reader.Pages;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Etikett_drucken_importieren_und_wieder_drucken_ergibt_dieselben_Rasterzeilen(string key)
    {
        var (item, language) = Case(key);
        var original = PrinterLanguages.WriteJob(item.Job(), Clock, language);
        var result = Import(original);
        Assert.All(result.Report.Entries, e => Assert.Contains(e.Code, BrotherRasterImporter.Codes));
        Assert.DoesNotContain(result.Report.Entries, e => e.Outcome == ImportOutcome.Missing);
        var doc = result.Document;
        Assert.All(doc.Labels, l => Assert.Equal(language, l.Setup.Printer!.Language));
        Assert.All(doc.Labels, l => Assert.Single(l.MainPage.Items.OfType<ImageItem>()));

        var pages = Pages(original, out var kind);
        Assert.Equal(language == PrinterLanguage.BrotherQl ? BrotherRasterKind.Ql : BrotherRasterKind.Pt, kind);
        if (doc.Labels.Count == 1)
        {
            // Alle Seiten gleich (Kopien): dasselbe Etikett in derselben Menge gibt Byte für Byte dieselben Daten
            Assert.Equal(original, Write(doc, pages.Count, language));
            return;
        }
        // Verschiedene Seiten (Zähler): je Etikett eine Seite mit denselben Steuerwerten und Rasterzeilen
        Assert.Equal(pages.Count, doc.Labels.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            var single = new LabelDocument { Labels = [doc.Labels[i]], Assets = doc.Assets };
            var again = Pages(Write(single, 1, language), out _).Single();
            Assert.Equal(pages[i].PrintInfo![..8], again.PrintInfo![..8]);
            Assert.Equal((pages[i].Various, pages[i].CutEvery, pages[i].Expanded, pages[i].Margin), (again.Various, again.CutEvery, again.Expanded, again.Margin));
            Assert.Equal(pages[i].Lines.Count, again.Lines.Count);
            for (int line = 0; line < again.Lines.Count; line++) Assert.Equal(pages[i].Lines[line], again.Lines[line]);
        }
    }

    [Fact]
    public void Kopien_werden_ein_Etikett_mit_Hinweis_auf_die_Menge()
    {
        var original = PrinterLanguages.WriteJob(C4Documents.Get("copies").Job(), Clock, PrinterLanguage.BrotherQl);
        var result = Import(original);
        Assert.Single(result.Document.Labels);
        var entry = Assert.Single(result.Report.Entries, e => e.Code == "pages.repeated");
        Assert.Equal(ImportOutcome.Approximated, entry.Outcome);
        Assert.Equal(["1", "3", "3"], entry.Arguments);
    }

    [Fact]
    public void Ql_Medium_Laenge_und_Schneiden_aus_den_Steuerbefehlen()
    {
        var original = PrinterLanguages.WriteJob(LanguageCases.Get("brotherQl", "diecut29x90").Job(), Clock, PrinterLanguage.BrotherQl);
        var setup = Import(original).Document.Setup;
        Assert.Equal((29.0, 90.0, MediaType.Gap, 300), (setup.WidthMm, setup.HeightMm, setup.Media, setup.Dpi));
        Assert.Equal(PrinterLanguage.BrotherQl, setup.Printer!.Language);
    }

    // ================= Handfälle (Bytes von Hand aus den Handbüchern) =================

    private static byte[] Bytes(params object[] parts)
    {
        var list = new List<byte>();
        foreach (var part in parts)
        {
            switch (part)
            {
                case byte[] b: list.AddRange(b); break;
                case string s: list.AddRange(s.Select(c => (byte)c)); break;
                case byte one: list.Add(one); break;
                case int i: list.Add((byte)i); break;
            }
        }
        return [.. list];
    }

    /// <summary>Eine QL-Rasterzeile <c>g 00h 5Ah</c> mit 90 Bytes, in der die Bits <paramref name="bits"/> gesetzt sind.</summary>
    private static byte[] QlLine(params int[] bits)
    {
        var line = new byte[93];
        line[0] = (byte)'g';
        line[2] = 0x5A;
        foreach (int bit in bits) line[3 + (bit >> 3)] |= (byte)(0x80 >> (bit & 7));
        return line;
    }

    private static SKBitmap Picture(LabelDocument document)
    {
        var item = document.Items.OfType<ImageItem>().Single();
        var asset = document.Assets.Single(a => a.Id == item.AssetId);
        return SKBitmap.Decode(Convert.FromBase64String(asset.Data));
    }

    private static bool Black(SKBitmap bitmap, int x, int y) => bitmap.GetPixel(x, y).Red < 128;

    [Fact]
    public void Ql_von_Hand_Bildrichtung_Randnadeln_und_Mindestlaenge()
    {
        // 29-mm-Endlosband (QL §2.3.2: 306 Druckpunkte, Breitenversatz 18; §2.3.5: 408 Nadeln links, 6 rechts).
        // Zeile 1: Bit 6 = erste Nadel des Druckbereichs = rechter Rand des Etiketts; Bit 311 = letzte = linker Rand.
        // Zeile 2: Bit 5 liegt auf einer Randnadel.
        var data = Bytes(new byte[400], 0x1B, "@", 0x1B, "ia", 1,
            0x1B, "iz", 0x86, 0x0A, 29, 0, 2, 0, 0, 0, 0, 0,
            0x1B, "iM", 0, 0x1B, "iK", 0, 0x1B, "id", 35, 0,
            QlLine(6, 311), QlLine(5), 0x1A);
        var result = Import(data);
        var doc = result.Document;
        var setup = doc.Setup;
        Assert.Equal((29.0, 12.7, MediaType.Continuous, 300), (setup.WidthMm, setup.HeightMm, setup.Media, setup.Dpi));
        Assert.Null(setup.Cutter);
        // 2 Zeilen + 2 × 35 Punkte Vorschub = 6,1 mm, kürzer als 12,7 mm (QL §2.3.4)
        Assert.Contains(result.Report.Entries, e => e.Code == "length" && e.Outcome == ImportOutcome.Approximated);
        Assert.Contains(result.Report.Entries, e => e.Code == "raster.margin" && e.Arguments[0] == "1");
        var item = doc.Items.OfType<ImageItem>().Single();
        Assert.Equal((1.524, 2.9633, 25.908, 0.1693), (item.X, item.Y, item.WidthMm, item.HeightMm));
        using var picture = Picture(doc);
        Assert.Equal((306, 2), (picture.Width, picture.Height));
        Assert.True(Black(picture, 305, 0));
        Assert.True(Black(picture, 0, 0));
        Assert.False(Black(picture, 1, 0));
        Assert.False(Black(picture, 305, 1));
    }

    [Fact]
    public void Ql_zweifarbig_beide_Farben_schwarz()
    {
        var first = new byte[90];
        var second = new byte[90];
        first[1] = 0x01;   // Bit 15
        second[2] = 0x80;  // Bit 16
        var data = Bytes(new byte[400], 0x1B, "@", 0x1B, "ia", 1, 0x1B, "iz", 0x86, 0x0A, 62, 0, 1, 0, 0, 0, 0, 0,
            0x1B, "iK", 0x09, "w", 1, 90, first, "w", 2, 90, second, 0x1A);
        var result = Import(data);
        Assert.Contains(result.Report.Entries, e => e.Code == "twoColor");
        using var picture = Picture(result.Document);
        Assert.Equal(1, picture.Height);
        // 62 mm: 12 rechte Randnadeln, 696 Druckpunkte; Bit 15 → Spalte 3 von rechts, Bit 16 → Spalte 4 von rechts
        Assert.True(Black(picture, 695 - 3, 0));
        Assert.True(Black(picture, 695 - 4, 0));
        Assert.Equal(CutMode.EndOfJob, result.Document.Setup.Cutter!.Mode);
    }

    /// <summary>Ein P-touch-Auftrag, 12-mm-Band (PT §2.3.2/§2.3.5: 70 Druckpunkte, 29 Nadeln je Rand), drei Zeilen mit TIFF.</summary>
    internal static byte[] PtJob(byte various) => Bytes(new byte[100], 0x1B, "@", 0x1B, "ia", 1,
        0x1B, "iz", 0x84, 0, 12, 0, 3, 0, 0, 0, 0, 0,
        0x1B, "iM", various, 0x1B, "iK", 0x08, 0x1B, "id", 14, 0, "M", 2,
        // Zeile 1: Byte 3 = 04h (Bit 29 = erste Nadel des Druckbereichs); PackBits: FE 00 | 00 04 | F5 00
        "G", 6, 0, 0xFE, 0, 0, 0x04, 0xF5, 0,
        // Zeile 2: leer
        "Z",
        // Zeile 3: Byte 12 = 20h (Bit 98 = letzte Nadel des Druckbereichs); PackBits: F5 00 | 00 20 | FE 00
        "G", 6, 0, 0xF5, 0, 0, 0x20, 0xFE, 0,
        0x1A);

    [Fact]
    public void Pt_von_Hand_TIFF_Bildrichtung_Band_und_Schnitt()
    {
        var result = Import(PtJob(0x40));
        var doc = result.Document;
        var setup = doc.Setup;
        // 3 Zeilen + 2 × 14 Punkte = 4,4 mm, kürzer als 5 mm
        Assert.Equal((5.0, 12.0, MediaType.Continuous, 203), (setup.WidthMm, setup.HeightMm, setup.Media, setup.Dpi));
        Assert.Equal(PrinterLanguage.BrotherPt, setup.Printer!.Language);
        Assert.Equal((CutMode.EveryN, 1, true), (setup.Cutter!.Mode, setup.Cutter.Count, setup.Cutter.CutAfterLast));
        var item = doc.Items.OfType<ImageItem>().Single();
        // Vorschub 14 Punkte = 1,9756 mm, Breitenversatz 7 Punkte = 0,9878 mm bei 180 dpi
        Assert.Equal((1.9756, 0.9878), (item.X, item.Y));
        using var picture = Picture(doc);
        Assert.Equal((3, 70), (picture.Width, picture.Height));
        Assert.True(Black(picture, 0, 0));
        Assert.True(Black(picture, 2, 69));
        Assert.False(Black(picture, 1, 0));
        Assert.DoesNotContain(result.Report.Entries, e => e.Outcome == ImportOutcome.Missing);
    }

    [Fact]
    public void Pt_Spiegeldruck_wird_gespiegelt_uebernommen()
    {
        var result = Import(PtJob(0x80));
        Assert.Contains(result.Report.Entries, e => e.Code == "mirror");
        Assert.Null(result.Document.Setup.Cutter);
        using var picture = Picture(result.Document);
        Assert.True(Black(picture, 2, 0));
        Assert.True(Black(picture, 0, 69));
    }

    [Fact]
    public void Pt_Aufloesung_des_Etiketts_aus_der_Einstellung()
    {
        var withSetting = Import(PtJob(0), new() { ["dpi"] = "600" });
        Assert.Equal(600, withSetting.Document.Setup.Dpi);
        Assert.DoesNotContain(withSetting.Report.Entries, e => e.Code == "dpi.assumed");
        Assert.Throws<LabelImportException>(() => Import(PtJob(0), new() { ["dpi"] = "180" }));
        // Ohne Einstellung: 203 dpi mit Hinweis (der Kopf druckt mit 180 dpi), einmal je Datei
        var plain = Import(PtJob(0));
        Assert.Equal(203, plain.Document.Setup.Dpi);
        var entry = Assert.Single(plain.Report.Entries, e => e.Code == "dpi.assumed");
        Assert.Equal((ImportOutcome.Approximated, "203", "180"), (entry.Outcome, entry.Arguments[0], entry.Arguments[1]));
    }

    [Fact]
    public void Ql_ohne_Medientyp_Flag_mit_leerer_Zeile_zuerst_bleibt_QL()
    {
        // ESC i z n1 = 84h (Bit 02h „Medientyp gültig“ fehlt, QL §4: optional), n2 = 0Ah, n3 = 62 mm; TIFF; erste Zeile Z.
        // Die leere Zeile darf die Sprache nicht festlegen: die g-Zeilen danach sind QL
        var data = Bytes(new byte[200], 0x1B, "@", 0x1B, "ia", 1, 0x1B, "iz", 0x84, 0x0A, 62, 0, 3, 0, 0, 0, 0, 0, "M", 2,
            "Z",
            // PackBits: 02h = 3 Bytes unverändert: 00 00 08 (Bit 20)
            "g", 0, 4, 0x02, 0, 0, 0x08,
            "g", 0, 2, 0xA7, 0x00,
            0x1A);
        var result = Import(data);
        Assert.DoesNotContain(result.Report.Entries, e => e.Code is "mixed" or "tape.unknown" or "medium.unknown");
        var setup = result.Document.Setup;
        Assert.Equal((PrinterLanguage.BrotherQl, 62.0, MediaType.Continuous), (setup.Printer!.Language, setup.WidthMm, setup.Media));
        using var picture = Picture(result.Document);
        // 62 mm: 12 rechte Randnadeln, 696 Druckpunkte; Bit 20 → Spalte 8 von rechts, in der zweiten Zeile
        Assert.Equal((696, 3), (picture.Width, picture.Height));
        Assert.True(Black(picture, 695 - 8, 1));
        Assert.False(Black(picture, 695 - 8, 0));
    }

    [Fact]
    public void Unbekannter_Befehl_mitten_in_der_Seite_vor_der_naechsten_ergibt_zwei_Etiketten()
    {
        byte[] Header() => Bytes(0x1B, "@", 0x1B, "ia", 1, 0x1B, "iz", 0x84, 0, 24, 0, 1, 0, 0, 0, 0, 0);
        var line = new byte[16];
        line[5] = 0xFF;
        // Seite 1: eine Zeile, dann ein unbekanntes Byte, das den Druckbefehl 0Ch mit überspringt; Seite 2: zwei Zeilen
        var data = Bytes(new byte[100], Header(), "G", 16, 0, line, "X", 0x0C, Header(), "G", 16, 0, line, "Z", 0x1A);
        var result = Import(data);
        Assert.Equal(2, result.Document.Labels.Count);
        Assert.Contains(result.Report.Entries, e => e.Code == "unknown" && e.Arguments[0] == "58h");
        Assert.Contains(result.Report.Entries, e => e.Code == "noEnd");
        var widths = result.Document.Labels.Select(l => Assert.Single(l.MainPage.Items.OfType<ImageItem>()).WidthMm).ToList();
        Assert.True(widths[0] < widths[1]);
    }

    [Fact]
    public void Zu_lange_Rasterzeile_wird_je_Seite_einmal_gemeldet()
    {
        // 162 Bytes ohne Kompression (z. B. ein breiteres Modell): die 90 Bytes des Kopfes werden übernommen
        var data = Bytes(new byte[200], 0x1B, "@", 0x1B, "ia", 1, 0x1B, "iz", 0x86, 0x0A, 62, 0, 3, 0, 0, 0, 0, 0,
            "g", 0, 162, new byte[162], "g", 0, 162, new byte[162], "g", 0, 162, new byte[162], 0x1A);
        var result = Import(data);
        var entry = Assert.Single(result.Report.Entries, e => e.Code == "line.long");
        Assert.Equal((ImportOutcome.Approximated, "162", "90"), (entry.Outcome, entry.Arguments[0], entry.Arguments[1]));
        var repeated = Assert.Single(result.Report.Entries, e => e.Code == "repeated");
        Assert.Equal(["2", "g"], repeated.Arguments);
        using var picture = Picture(result.Document);
        Assert.Equal(3, picture.Height);
    }

    [Fact]
    public void Flut_von_Befehlen_begrenzt_Bericht_und_Laufzeit()
    {
        // Je Befehl ein Hinweis: unbekannte Befehle (je einer bis zum nächsten ESC @), Kompression 5, Parameter in g-Zeilen
        var flood = new List<byte>(Bytes(new byte[100], 0x1B, "@", 0x1B, "ia", 1));
        for (int i = 0; i < 20_000; i++) flood.AddRange(Bytes("Q", 0x1B, "@"));
        for (int i = 0; i < 200_000; i++) flood.AddRange(Bytes("M", 5));
        flood.AddRange(Bytes("M", 0));
        for (int i = 0; i < 200_000; i++) flood.AddRange(Bytes("g", 1, 0));
        flood.Add(0x1A);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = Import([.. flood]);
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());
        Assert.True(result.Report.Entries.Count <= CappedReport.MaxEntries + 20, result.Report.Entries.Count.ToString(CultureInfo.InvariantCulture));
        var limit = Assert.Single(result.Report.Entries, e => e.Code == "limit.report");
        Assert.Equal(ImportOutcome.Missing, limit.Outcome);
        Assert.Equal(CappedReport.MaxEntries.ToString(CultureInfo.InvariantCulture), limit.Arguments[0]);
        Assert.True(int.Parse(limit.Arguments[1], CultureInfo.InvariantCulture) >= 15_000);
        // Wiederholte Hinweise stehen einmal mit Anzahl, nicht je Befehl
        Assert.True(result.Report.Entries.Count(e => e.Code == "compression") <= 1);
        Assert.True(result.Report.Entries.Count(e => e.Code == "rasterParameter") <= 1);
    }

    [Fact]
    public void Unbekannter_Befehl_wird_gemeldet_und_uebersprungen()
    {
        var data = Bytes(new byte[100], 0x1B, "@", 0x1B, "ia", 1, 0x1B, "iU", 0x77, 1, 0, 0,
            0x1B, "iz", 0x84, 0, 24, 0, 1, 0, 0, 0, 0, 0, "G", 16, 0, new byte[16], 0x1A);
        var result = Import(data);
        var entry = Assert.Single(result.Report.Entries, e => e.Code == "unknown");
        Assert.Equal(["ESC i U", "7"], entry.Arguments);
        Assert.Equal(24.0, result.Document.Setup.HeightMm);
    }

    [Fact]
    public void Anderer_Befehlsmodus_und_leere_Datei_sind_Fehler()
    {
        // ESC i a 00h: ESC/P-Modus – keine Rasterdaten (QL/PT §4 „ESC i a“)
        var data = Bytes(new byte[100], 0x1B, "@", 0x1B, "ia", 0, "Hallo", 0x0C);
        var ex = Assert.Throws<LabelImportException>(() => Import(data));
        Assert.Contains("test.bin", ex.Message, StringComparison.Ordinal);
        Assert.Throws<LabelImportException>(() => Import("^XA^FDx^FS^XZ"u8.ToArray()));
    }

    [Fact]
    public void Abgeschnittene_Datei_behaelt_die_gelesenen_Zeilen()
    {
        var data = PtJob(0);
        var result = Import(data[..^4]);
        Assert.Contains(result.Report.Entries, e => e.Code == "truncated" && e.Outcome == ImportOutcome.Missing);
        using var picture = Picture(result.Document);
        Assert.Equal(2, picture.Width);
    }

    [Fact]
    public void Unbekanntes_Byte_am_Ende_behaelt_die_laufende_Seite()
    {
        // Statt 1Ah ein unbekanntes Byte ohne folgenden ESC-Befehl: gemeldet, die drei Zeilen bleiben
        var data = PtJob(0);
        data[^1] = (byte)'X';
        var result = Import(data);
        Assert.Contains(result.Report.Entries, e => e.Code == "unknown" && e.Arguments[0] == "58h");
        using var picture = Picture(result.Document);
        Assert.Equal(3, picture.Width);
    }

    [Fact]
    public void Erkennung_am_Inhalt()
    {
        var importer = new BrotherRasterImporter();
        Assert.True(importer.CanImport("a.bin", PtJob(0)));
        Assert.True(importer.CanImport("a.bin", Bytes(0x1B, "@", 0x1B, "iz", 0x86, 0x0A, 62, 0, 0, 0, 0, 0, 0, 0)));
        Assert.False(importer.CanImport("a.bin", "^XA^XZ"u8));
        Assert.False(importer.CanImport("a.bin", new byte[300]));
        Assert.False(importer.CanImport("a.bin", Bytes(0x1B, "@", "Text")));
    }

    [Fact]
    public void PackBits_wie_im_Beispiel_der_Handbuecher()
    {
        // QL §4 „M“ / PT §4 „M“: ED 00 = 20 × 00h, FF 22 = 2 × 22h, 05 … = 6 Bytes unverändert
        var line = BrotherRasterReader.Unpack([0xED, 0x00, 0xFF, 0x22, 0x05, 0x23, 0xBA, 0xBF, 0xA2, 0x22, 0x2B], 30);
        Assert.Equal(new byte[20], line[..20]);
        Assert.Equal(new byte[] { 0x22, 0x22, 0x23, 0xBA, 0xBF, 0xA2, 0x22, 0x2B, 0, 0 }, line[20..]);
    }

    [Fact]
    public void Bericht_hat_fuer_jeden_Code_einen_Text_in_jeder_Sprache()
    {
        var importer = new BrotherRasterImporter();
        foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" }.Select(CultureInfo.GetCultureInfo))
        {
            foreach (var code in BrotherRasterImporter.Codes)
            {
                var text = importer.Format(code, ["1", "2", "3", "4"], culture);
                Assert.False(string.IsNullOrWhiteSpace(text), code + " " + culture);
                Assert.DoesNotContain("{", text, StringComparison.Ordinal);
            }
        }
        Assert.Null(importer.Format("gibt.es.nicht", [], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Ueber_den_Katalog_Endung_bin_und_Stapel_Umwandlung()
    {
        using var temp = new TempFolder();
        var catalog = new ModuleCatalog();
        Core.Import.Zpl.ZplImporter.Register(catalog);
        BrotherRasterImporter.Register(catalog);
        ImageFileImporter.Register(catalog);
        File.WriteAllBytes(temp.File("band.bin"), PtJob(0x40));
        // Logos und Hintergrundbilder eines Vorlagenordners werden in der Ordner-Umwandlung keine Etiketten
        File.WriteAllBytes(temp.File("logo.png"), ImageFileImportTests.Png(40, 20, 300));
        File.WriteAllBytes(temp.File("firmenlogo.bmp"), ImageFileImportTests.Bmp(16, 16));
        Assert.True(LabelImport.HasImporterFor(catalog, temp.File("logo.png")));
        Assert.False(LabelImport.HasFolderImporterFor(catalog, temp.File("logo.png")));
        Assert.True(LabelImport.HasFolderImporterFor(catalog, temp.File("band.bin")));
        var result = LabelImport.ImportFile(catalog, temp.File("band.bin"), new ImportOptions(), CancellationToken.None);
        Assert.Equal(BrotherRasterImporter.ImporterId, result.Report.ImporterId);
        // „Druck in Datei“ darf weiter .bin schreiben (Endung der Sprachen), aber nie in ein Bild
        Assert.False(PrintToFile.IsLabelTarget(temp.File("x.bin"), catalog));
        Assert.True(PrintToFile.IsLabelTarget(temp.File("x.png"), catalog));
        Assert.False(PrintToFile.IsLabelTarget(temp.File("x.prn"), catalog));

        var output = Directory.CreateDirectory(temp.File("aus")).FullName;
        var batch = LabelImport.ConvertFolder(catalog, temp.Path, output, new ImportOptions(), recursive: false, overwrite: false, CancellationToken.None);
        var converted = Assert.Single(batch);
        Assert.Null(converted.Error);
        Assert.Equal(PrinterLanguage.BrotherPt, LabelFile.Load(converted.Target!).Setup.Printer!.Language);
        Assert.False(File.Exists(Path.Combine(output, "logo.plakette")));
        // Eine einzelne Bilddatei öffnet sich weiter als Etikett
        Assert.Equal(ImageFileImporter.ImporterId, LabelImport.ImportFile(catalog, temp.File("logo.png"), new ImportOptions(), CancellationToken.None).Report.ImporterId);
    }

    [Fact]
    public void Datenquellen_importieren_lehnt_Bilder_und_Rasterdaten_ab()
    {
        using var temp = new TempFolder();
        var catalog = new ModuleCatalog();
        Core.Import.Zpl.ZplImporter.Register(catalog);
        BrotherRasterImporter.Register(catalog);
        ImageFileImporter.Register(catalog);
        File.WriteAllBytes(temp.File("band.bin"), PtJob(0x40));
        File.WriteAllBytes(temp.File("logo.png"), ImageFileImportTests.Png(40, 20, 300));
        foreach (var name in new[] { "band.bin", "logo.png" })
        {
            var ex = Assert.Throws<Core.Export.DataModelException>(() => Core.Export.DataModelExchange.Load(temp.File(name), catalog));
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, Core.Resources.PrinterImportStrings.PrinterImport_Image_Error_NoDataSources, name), ex.Message);
        }
        Assert.True(PictureImports.IsPictureImporter(BrotherRasterImporter.ImporterId));
        Assert.False(PictureImports.IsPictureImporter(Core.Import.Zpl.ZplImporter.ImporterId));
    }
}
