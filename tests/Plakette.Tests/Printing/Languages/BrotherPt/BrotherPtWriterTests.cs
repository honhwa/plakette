// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14 Abnahme 1: der Erzeuger für Brother P-touch-Raster – Golden Files aller Fälle aus
/// <see cref="C14Documents"/>, die Steuercodes einer Seite von Hand nach dem Handbuch („Raster Command Reference
/// PT-E550W/P750W/P710BT“, Version 1.02) gerechnet, PackBits, Schneiden, Seitenrahmen und die Unabhängigkeit von der
/// Auflösung des Etiketts.
/// </summary>
public sealed class BrotherPtWriterTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    internal static byte[] Bytes(LanguageCase item) => PrinterLanguages.WriteJob(item.Job(), Clock, PrinterLanguage.BrotherPt);

    // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster, docs/development.md „Golden files“)
    [TextRasterGoldenTheory]
    [MemberData(nameof(C14Documents.Names), MemberType = typeof(C14Documents))]
    public void Golden_File_je_Fall(string name) =>
        LanguageGolden.AssertMatches("c14_brotherpt_" + name, Bytes(C14Documents.Get(name)));

    [Fact]
    public void Kopf_12mm_Band_von_Hand()
    {
        // 50 mm bei 180 dpi: 50 · 180 / 25,4 = 354,33 → 354 Punkte; minus zweimal 14 Punkte Rand = 326 = 0146h Rasterzeilen.
        // §2.1: 100 × 00h, ESC @; je Seite ESC i a 01h, ESC i ! 00h (Statusmeldungen an, C16a), ESC i z 84h 00h 0Ch 00h 46h 01h 00h 00h 00h 00h,
        // ESC i M 00h (kein Auto-Schnitt), ESC i K 08h (kein Kettendruck), ESC i d 0Eh 00h, M 02h.
        var bytes = Bytes(C14Documents.Get("tape12"));
        byte[] expected =
        [
            .. new byte[100], 0x1B, 0x40,
            0x1B, 0x69, 0x61, 0x01, 0x1B, 0x69, 0x21, 0x00,
            0x1B, 0x69, 0x7A, 0x84, 0x00, 0x0C, 0x00, 0x46, 0x01, 0x00, 0x00, 0x00, 0x00,
            0x1B, 0x69, 0x4D, 0x00, 0x1B, 0x69, 0x4B, 0x08, 0x1B, 0x69, 0x64, 0x0E, 0x00, 0x4D, 0x02,
        ];
        Assert.Equal(expected, bytes[..expected.Length]);
        // Erste Zeile immer G (wie die Druckdaten in §2.2.3), danach Leerzeilen als Z; am Ende 1Ah
        Assert.Equal((byte)'G', bytes[expected.Length]);
        Assert.Equal(0x1A, bytes[^1]);
        var page = Assert.Single(BrotherPtReferenceReader.Read(bytes).Pages);
        Assert.Equal(326, page.Lines);
        Assert.True(page.ZeroLines > 0);
    }

    [Fact]
    public void Mehrere_Etiketten_ein_Anfang_n9_nur_erste_Seite_null_0Ch_dazwischen_1Ah_am_Ende()
    {
        foreach (var name in new[] { "several", "severalcounter" })
        {
            var result = BrotherPtReferenceReader.Read(Bytes(C14Documents.Get(name)));
            Assert.Empty(result.Problems);
            Assert.Equal(100, result.InvalidateBytes);
            Assert.Equal([0, 1, 1], result.Pages.Select(p => p.StartingPage!.Value));
            Assert.Equal([(byte?)0x0C, (byte?)0x0C, (byte?)0x1A], result.Pages.Select(p => p.End));
        }
        // Mit Zähler hat jede Seite ihr eigenes Bild, ohne Zähler sind die Seiten gleich
        var counter = BrotherPtReferenceReader.Read(Bytes(C14Documents.Get("severalcounter"))).Pages;
        Assert.NotNull(counter[0].Canvas!.Difference(counter[1].Canvas!));
        var plain = BrotherPtReferenceReader.Read(Bytes(C14Documents.Get("several"))).Pages;
        Assert.Null(plain[0].Canvas!.Difference(plain[2].Canvas!));
    }

    [Theory]
    // Ohne Einstellung: kein Auto-Schnitt, Vorschub und Schnitt nach dem letzten (kein Kettendruck)
    [InlineData("several", 0x00, 0x08)]
    [InlineData("cuteach", 0x40, 0x08)]
    [InlineData("cutendofjob", 0x00, 0x08)]
    // Ohne „nach dem letzten schneiden“: Kettendruck (K Bit 3 = 0)
    [InlineData("chain", 0x40, 0x00)]
    public void Schneiden_nach_ESC_i_M_und_ESC_i_K(string name, int mode, int advanced)
    {
        var result = BrotherPtReferenceReader.Read(Bytes(C14Documents.Get(name)));
        Assert.Empty(result.Problems);
        Assert.All(result.Pages, p => Assert.Equal((mode, advanced), (p.Mode!.Value, p.Advanced!.Value)));
    }

    [Fact]
    public void Aufloesung_des_Etiketts_aendert_den_Druck_nicht()
    {
        // §2.3.1: der Kopf hat 180 dpi – gedruckt wird in diesem Raster, gleich ob das Etikett 203, 300 oder 600 dpi hat
        var at203 = PrinterLanguages.WriteJob(Job(C14Documents.Pt(50, 12, 203)), Clock, PrinterLanguage.BrotherPt);
        Assert.Equal(at203, PrinterLanguages.WriteJob(Job(C14Documents.Pt(50, 12, 300)), Clock, PrinterLanguage.BrotherPt));
        Assert.Equal(at203, PrinterLanguages.WriteJob(Job(C14Documents.Pt(50, 12, 600)), Clock, PrinterLanguage.BrotherPt));
        Assert.All(new[] { 203, 300, 600 }, dpi => Assert.Equal(180 / 25.4, BrotherPtLanguage.Info.DotsPerMm(dpi), 12));
    }

    [Fact]
    public void PackBits_wie_im_Handbuch()
    {
        // §4 „M“: 20 × 00h → EDh 00h, 2 × 22h → FFh 22h, sechs verschiedene → 05h + 6 Bytes (hier die ersten 16 Bytes)
        Assert.Equal([0xF1, 0x00], BrotherPtWriter.PackBits(new byte[16]));
        byte[] line = [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x22, 0x22, 0x23, 0xBA, 0xBF, 0xA2, 0x22, 0x2B];
        Assert.Equal([0xF9, 0x00, 0xFF, 0x22, 0x05, 0x23, 0xBA, 0xBF, 0xA2, 0x22, 0x2B], BrotherPtWriter.PackBits(line));
        // Mehr als 16 Bytes gepackt → die ganze Zeile als verschieden: 0Fh + 16 Bytes (§4 „M“)
        byte[] mixed = [1, 1, 2, 3, 3, 4, 5, 5, 6, 7, 7, 8, 9, 9, 10, 11];
        var packed = BrotherPtWriter.PackBits(mixed);
        Assert.Equal([0x0F, .. mixed], packed);
        foreach (var sample in new[] { line, mixed, new byte[16], Enumerable.Range(0, 16).Select(i => (byte)i).ToArray() })
            Assert.Equal(sample, BrotherPtReferenceReader.Unpack(BrotherPtWriter.PackBits(sample), out _));
    }

    [Fact]
    public void Erzeuger_ganzes_Etikett_eine_Seite_je_Block()
    {
        var writer = PrinterLanguages.CreateWriter(C14Documents.Pt(30, 12), PrinterLanguage.BrotherPt);
        Assert.True(writer.WholeLabelOnly);
        Assert.Equal(1, writer.CopiesPerBlock);
        // Kopien ohne Zähler sind wiederholte Seiten
        var result = BrotherPtReferenceReader.Read(PrinterLanguages.WriteJob(Job(C14Documents.Pt(30, 12), copies: 3), Clock, PrinterLanguage.BrotherPt));
        Assert.Equal(3, result.Pages.Count);
    }

    private static PrintJob Job(LabelDocument doc, int quantity = 1, int copies = 1) =>
        new(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>());
}
