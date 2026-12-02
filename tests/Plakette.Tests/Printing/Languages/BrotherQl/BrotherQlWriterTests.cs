// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>
/// Spezifikation 0.3 §7 C4: der Erzeuger für Brother QL-Raster – Golden Files aus den gemeinsamen Fällen
/// (<see cref="LanguageCases.BrotherQl"/>) und aus <see cref="C4Documents"/>, Auftragsrahmen, Kopfwerte von Hand aus der
/// Raster Command Reference QL-800/810W/820NWB 1.01, Schneiden und das Rasterbild gegen die Vorschau.
/// </summary>
public sealed class BrotherQlWriterTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    internal static byte[] Bytes(LanguageCase item) => PrinterLanguages.WriteJob(item.Job(), Clock, PrinterLanguage.BrotherQl);

    // ================= Golden Files =================

    // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster, docs/development.md „Golden files“)
    [TextRasterGoldenTheory]
    [MemberData(nameof(LanguageCases.Names), "brotherQl", MemberType = typeof(LanguageCases))]
    public void Golden_File_der_gemeinsamen_Faelle(string name) =>
        LanguageGolden.AssertMatches("c4_brotherql_" + name, Bytes(LanguageCases.Get("brotherQl", name)));

    // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster, docs/development.md „Golden files“)
    [TextRasterGoldenTheory]
    [MemberData(nameof(C4Documents.GoldenNames), MemberType = typeof(C4Documents))]
    public void Golden_File_der_weiteren_Faelle(string name) =>
        LanguageGolden.AssertMatches("c4_brotherql_" + name, Bytes(C4Documents.Get(name)));

    // ================= Auftragsrahmen (§2.1) =================

    [Fact]
    public void Mehrere_Etiketten_Invalidate_und_Initialize_einmal_erste_Seite_null_0Ch_dazwischen_1Ah_am_Ende()
    {
        var job = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "several")));
        Assert.Equal(BrotherQlWriter.InvalidateBytes, job.Invalidate);
        Assert.Equal(3, job.Pages.Count);
        Assert.Equal([0, 1, 1], job.Pages.Select(p => (int)p.PrintInfo[8]));
        Assert.Equal([0x0C, 0x0C, 0x1A], job.Pages.Select(p => (int)p.End));
        // Ohne Zähler: dreimal dieselbe Seite
        Assert.All(job.Pages, p => Assert.Equal(job.Pages[0].Raster, p.Raster));
    }

    [Fact]
    public void Mit_Zaehler_derselbe_Rahmen_und_je_Etikett_ein_eigenes_Bild()
    {
        var job = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "severalcounter")));
        Assert.Equal(BrotherQlWriter.InvalidateBytes, job.Invalidate);
        Assert.Equal(3, job.Pages.Count);
        Assert.Equal([0, 1, 1], job.Pages.Select(p => (int)p.PrintInfo[8]));
        Assert.Equal([0x0C, 0x0C, 0x1A], job.Pages.Select(p => (int)p.End));
        Assert.NotEqual(job.Pages[0].Raster, job.Pages[1].Raster);
        Assert.NotEqual(job.Pages[1].Raster, job.Pages[2].Raster);
    }

    [Fact]
    public void Kopien_ohne_Zaehler_sind_wiederholte_Seiten()
    {
        var job = QlJob.Parse(Bytes(C4Documents.Get("copies")));
        Assert.Equal(3, job.Pages.Count);
        Assert.Equal([0x0C, 0x0C, 0x1A], job.Pages.Select(p => (int)p.End));
    }

    [Fact]
    public void Ein_Etikett_eine_Seite_mit_1Ah()
    {
        var job = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "continuous62")));
        var page = Assert.Single(job.Pages);
        Assert.Equal(0x1A, page.End);
        Assert.Equal(0, page.PrintInfo[8]);
    }

    // ================= Kopfwerte von Hand (Referenz §4) =================

    [Fact]
    public void Kopf_gestanztes_Etikett_29x90_von_Hand()
    {
        // ESC i a 01h; ESC i z 8Eh (02h+04h+08h+80h) 0Bh 29 90, Rasterzeilen 991 = 03DFh (§2.3.2 (b)), erste Seite 0, 0;
        // ESC i M 00h; ESC i K 00h (kein Schnitt am Ende); ESC i d 0 (gestanzt nur 0)
        byte[] expected =
        [
            0x1B, 0x69, 0x61, 0x01,
            0x1B, 0x69, 0x7A, 0x8E, 0x0B, 0x1D, 0x5A, 0xDF, 0x03, 0x00, 0x00, 0x00, 0x00,
            0x1B, 0x69, 0x4D, 0x00,
            0x1B, 0x69, 0x4B, 0x00,
            0x1B, 0x69, 0x64, 0x00, 0x00,
        ];
        var bytes = Bytes(LanguageCases.Get("brotherQl", "diecut29x90"));
        Assert.Equal(expected, bytes.Skip(400 + 2).Take(expected.Length));
        Assert.Equal(991, Assert.Single(QlJob.Parse(bytes).Pages).Raster.Count);
    }

    [Fact]
    public void Kopf_Endlosband_62mm_von_Hand()
    {
        // 40 mm bei 300 dpi = 472,44 → 472 Punkte; minus 2 × 35 Punkte Vorschub (§2.3.3) = 402 = 0192h Rasterzeilen;
        // ESC i z 86h (ohne Längen-Flag) 0Ah 62 0; ESC i d 35 = 23h (3 mm)
        byte[] expected =
        [
            0x1B, 0x69, 0x61, 0x01,
            0x1B, 0x69, 0x7A, 0x86, 0x0A, 0x3E, 0x00, 0x92, 0x01, 0x00, 0x00, 0x00, 0x00,
            0x1B, 0x69, 0x4D, 0x00,
            0x1B, 0x69, 0x4B, 0x00,
            0x1B, 0x69, 0x64, 0x23, 0x00,
        ];
        var bytes = Bytes(LanguageCases.Get("brotherQl", "continuous62"));
        Assert.Equal(new byte[400], bytes.Take(400));
        Assert.Equal(new byte[] { 0x1B, 0x40 }, bytes.Skip(400).Take(2));
        Assert.Equal(expected, bytes.Skip(402).Take(expected.Length));
        // Jede Rasterzeile: g 00h 5Ah und 90 Bytes; am Ende 1Ah
        Assert.Equal(402 + expected.Length + 402 * 93 + 1, bytes.Length);
        Assert.Equal(0x1A, bytes[^1]);
    }

    [Fact]
    public void Kopf_rundes_Etikett_24mm_mit_Laenge()
    {
        var page = Assert.Single(QlJob.Parse(Bytes(C4Documents.Get("round24"))).Pages);
        Assert.Equal(new byte[] { 0x8E, 0x0B, 24, 24, 236, 0, 0, 0, 0, 0 }, page.PrintInfo);
    }

    // ================= Schneiden (§4 ESC i M, ESC i A, ESC i K) =================

    [Fact]
    public void Schneiden_alle_n_mit_Schnitt_am_Ende()
    {
        var job = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "cuteveryn")));
        Assert.Equal(4, job.Pages.Count);
        Assert.All(job.Pages, p => Assert.Equal((0x40, (byte?)2, 0x08), (p.Various, p.CutEvery, p.Expanded)));
    }

    [Fact]
    public void Schneiden_alle_n_ohne_Schnitt_nach_dem_letzten()
    {
        var job = QlJob.Parse(Bytes(C4Documents.Get("cuteverynnolast")));
        Assert.Equal(5, job.Pages.Count);
        Assert.All(job.Pages, p => Assert.Equal((0x40, (byte?)3, 0x00), (p.Various, p.CutEvery, p.Expanded)));
        Assert.Equal((byte?)255, Assert.Single(QlJob.Parse(Bytes(C4Documents.Get("cutevery255"))).Pages).CutEvery);
    }

    [Fact]
    public void Schnitt_am_Ende_des_Auftrags_ohne_Auto_Schnitt()
    {
        var job = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "cutendofjob")));
        Assert.Equal(2, job.Pages.Count);
        Assert.All(job.Pages, p => Assert.Equal((0x00, (byte?)null, 0x08), (p.Various, p.CutEvery, p.Expanded)));
    }

    // ================= Rasterbild = Vorschau =================

    public static TheoryData<string> AllCases()
    {
        var data = new TheoryData<string>();
        foreach (var item in LanguageCases.BrotherQl()) data.Add("shared:" + item.Name);
        foreach (var item in C4Documents.All()) data.Add("c4:" + item.Name);
        return data;
    }

    private static LanguageCase Case(string key) =>
        key.StartsWith("shared:", StringComparison.Ordinal) ? LanguageCases.Get("brotherQl", key[7..]) : C4Documents.Get(key[3..]);

    /// <summary>
    /// Jede Seite zeigt genau den Druckbereich der Vorschau (Ziel Druck, Punktraster dpi/25,4), in der Bildrichtung aus der
    /// Herleitung des Erzeugers: erste Rasterzeile = oberste Zeile des Druckbereichs, Bits jeder Zeile von den rechten
    /// Randnadeln über den Druckbereich von rechts nach links zu den linken Randnadeln; alle Randnadeln weiß.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllCases))]
    public void Rasterbild_ist_der_Druckbereich_der_Vorschau(string key)
    {
        var item = Case(key);
        var doc = item.Document;
        var job = QlJob.Parse(Bytes(item));
        var medium = BrotherQlMedia.Find(doc.Setup)!;
        var engine = LabelDataEngine.ForJob(item.Job(), Clock);
        int labels = item.Quantity * item.Copies;
        Assert.Equal(labels, job.Pages.Count);
        for (int page = 0; page < labels; page++)
        {
            int index = engine.DependsOnIndex ? page / item.Copies : 0;
            var expected = PrintedPreview(doc, engine.Resolve(index));
            var raster = job.Pages[page].Raster;
            Assert.Equal(medium.RasterLines(expected.Height), raster.Count);
            Assert.Equal(raster.Count, QlJob.RasterCount(job.Pages[page].PrintInfo));
            for (int row = 0; row < raster.Count; row++)
            {
                var line = raster[row];
                for (int bit = 0; bit < BrotherQlMedia.Pins; bit++)
                {
                    bool black = (line[bit >> 3] & (0x80 >> (bit & 7))) != 0;
                    int column = medium.RightPins + medium.PrintWidthDots - 1 - bit;
                    bool inArea = column >= 0 && column < medium.PrintWidthDots;
                    if (!inArea)
                    {
                        Assert.False(black, $"{key}: Randnadel {bit} in Zeile {row} ist schwarz");
                        continue;
                    }
                    int x = medium.WidthOffsetDots + column, y = medium.LengthOffsetDots + row;
                    bool want = x < expected.Width && y < expected.Height && expected.Get(x, y);
                    if (want != black) Assert.Fail($"{key}, Seite {page}: Punkt ({x}, {y}) ist {(black ? "schwarz" : "weiß")}, die Vorschau {(want ? "schwarz" : "weiß")}");
                }
            }
        }
    }

    /// <summary>Die Vorschau für Ziel Druck im Punktraster von Brother QL, verschoben und gedreht wie gedruckt.</summary>
    internal static MonoBitmap PrintedPreview(LabelDocument doc, ResolvedLabel data)
    {
        var pitch = PrinterLanguageCatalog.Pitch(PrinterLanguage.BrotherQl, doc.Setup.Dpi);
        using var bitmap = LabelRenderer.Render(doc, data, new RenderOptions { DotsPerMm = PrinterLanguageCatalog.Find(PrinterLanguage.BrotherQl)!.DotsPerMm });
        var full = MonoBitmap.From(bitmap);
        var placed = new MonoBitmap(full.Width, full.Height);
        placed.Or(full, Units.ToDots(doc.Setup.OffsetXMm, pitch), Units.ToDots(doc.Setup.OffsetYMm, pitch));
        return doc.Setup.Rotate180 ? placed.Rotate180() : placed;
    }

    [Fact]
    public void Gedreht_ist_das_Bild_um_180_Grad_gedreht()
    {
        var plain = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "diecut29x90"))).Pages[0].Raster;
        var turned = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "rotate180"))).Pages[0].Raster;
        Assert.NotEqual(plain, turned);
    }

    [Fact]
    public void Schmales_Band_liegt_rechts_im_Bit_Strom_bei_den_linken_Randnadeln_hinten()
    {
        // 12 mm: 29 rechte Randnadeln, 106 Druckbereich, 585 linke Randnadeln (§2.3.5): alle schwarzen Bits in 29 … 134
        var job = QlJob.Parse(Bytes(LanguageCases.Get("brotherQl", "narrow12")));
        var bits = job.Pages[0].Raster.SelectMany(line => Enumerable.Range(0, BrotherQlMedia.Pins).Where(b => (line[b >> 3] & (0x80 >> (b & 7))) != 0)).ToList();
        Assert.NotEmpty(bits);
        Assert.InRange(bits.Min(), 29, 134);
        Assert.InRange(bits.Max(), 29, 134);
    }

    // ================= Writer-Eigenschaften =================

    [Fact]
    public void Erzeuger_ganzes_Etikett_ohne_Balken_eine_Seite_je_Block()
    {
        var writer = PrinterLanguages.CreateWriter(LanguageCases.Get("brotherQl", "continuous62").Document, PrinterLanguage.BrotherQl);
        Assert.True(writer.WholeLabelOnly);
        Assert.Equal(1, writer.CopiesPerBlock);
        Assert.IsType<GraphicElement>(Assert.Single(writer.Elements(ResolvedLabel.Empty)));
    }
}
