// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Handfälle des DPL-Prüf-Lesers (Spezifikation 0.3 §4.7 Nr. 5): Bytes und BMP von Hand nach dem „E-Class DPL Programmer's
/// Manual“ (Datamax) und dem Windows-BMP-Format geschrieben, das erwartete Punktbild von Hand gezeichnet – ohne Erzeuger.
/// </summary>
public sealed class DplReferenceTests
{
    /// <summary>Etikett 16 × 4 Punkte bei 203 dpi (DPL sendet keine Größe).</summary>
    private static readonly LegacyReaderOptions Label16x4 = new(203, 16, 4);

    /// <summary>
    /// Ein BMP 8 × 2, 1 Bit, Farbe 0 schwarz, Farbe 1 weiß, von Hand: Dateikopf 14 Bytes, Infokopf 40, Farbtabelle 8, je
    /// Zeile 4 Bytes (1 Byte Bild + 3 Füllbytes), unterste Zeile zuerst → Dateigröße 62 + 8 = 70 (46h).
    /// </summary>
    private static byte[] Bmp(byte top, byte bottom) =>
    [
        (byte)'B', (byte)'M', 0x46, 0, 0, 0, 0, 0, 0, 0, 0x3E, 0, 0, 0,
        0x28, 0, 0, 0, 8, 0, 0, 0, 2, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 8, 0, 0, 0, 0x38, 0x1F, 0, 0, 0x38, 0x1F, 0, 0, 2, 0, 0, 0, 2, 0, 0, 0,
        0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0,
        bottom, 0, 0, 0,
        top, 0, 0, 0,
    ];

    private static byte[] Job(string format, byte[] bmp, string record = "1Y1100000000000TEST", string setup = "\u0001D\u0002e\r") =>
        LegacyHand.Bytes(setup, "\u0002I" + format + "TEST\r", bmp, "\u0002L\rD11\rH15\r" + record + "\rQ0003\rE\r");

    [Fact]
    public void Bild_8x2_unten_links_mit_Kopfwerten_und_Sonderbytes()
    {
        // Oberste Bildzeile 02h = 0000 0010 → Bit 0 = Farbe 0 = schwarz an 0–5 und 7 („XXXXXX.X“), unterste 0Dh = 0000 1101
        // → schwarz an 0–3, 6. 02h (STX) und 0Dh (CR) in den Daten sind Bilddaten: die Länge sagt der BMP-Kopf. Zeile 0000,
        // Spalte 0000: die linke untere Ecke des Bildes liegt in der linken unteren Ecke des Etiketts → Zeilen 2–3
        var label = LegacyHand.Single(DplReferenceReader.Read(Job("DB", Bmp(0x02, 0x0D)), Label16x4));
        LegacyHand.AssertDots(label, "................", "................", "XXXXXX.X........", "XXXX..X.........");
        Assert.Equal((3, LegacyMedia.Gap, 15), (label.Quantity, label.Media, label.Darkness));
    }

    [Fact]
    public void Zeile_und_Spalte_in_Hundertstel_Zoll_vom_unteren_Rand()
    {
        // Spalte 0004 = 0,04 Zoll × 203 = 8,12 → 8 Punkte; Zeile 0001 = 2,03 → 2 Punkte über dem unteren Rand → Zeilen 0–1
        var label = LegacyHand.Single(DplReferenceReader.Read(Job("DB", Bmp(0xFF, 0x00), "1Y1100000010004TEST"), Label16x4));
        LegacyHand.AssertDots(label, "................", "........XXXXXXXX", "................", "................");
    }

    [Fact]
    public void Format_b_druckt_das_Bild_wie_empfangen_also_auf_dem_Kopf()
    {
        var label = LegacyHand.Single(DplReferenceReader.Read(Job("Db", Bmp(0xFF, 0x0F)), Label16x4));
        LegacyHand.AssertDots(label, "................", "................", "XXXX............", "................");
    }

    [Fact]
    public void Endlos_und_Reflexsensor()
    {
        var continuous = LegacyHand.Single(DplReferenceReader.Read(Job("DB", Bmp(0xFF, 0xFF), setup: "\u0001D\u0002c0039\r"), Label16x4));
        Assert.Equal((LegacyMedia.Continuous, 39), (continuous.Media, continuous.ContinuousLength));
        var mark = LegacyHand.Single(DplReferenceReader.Read(Job("DB", Bmp(0xFF, 0xFF), setup: "\u0001D\u0002r\r"), Label16x4));
        Assert.Equal(LegacyMedia.BlackMark, mark.Media);
    }

    [Fact]
    public void Ohne_D_gilt_D22_und_jeder_Bildpunkt_wird_doppelt()
    {
        var bytes = LegacyHand.Bytes("\u0001D\u0002e\r\u0002IDBTEST\r", Bmp(0x7F, 0xFF), "\u0002L\r1Y1100000000000TEST\rE\r");
        var job = DplReferenceReader.Read(bytes, Label16x4);
        Assert.Contains(job.Problems, p => p.Contains("D22", StringComparison.Ordinal));
        var label = Assert.Single(job.Labels);
        Assert.True(label.Dots[0, 0] && label.Dots[0, 1] && label.Dots[1, 0] && label.Dots[1, 1] && !label.Dots[0, 2]);
    }

    [Theory]
    [InlineData("\u0002e\r", "1Y1100000000000TEST", "ohne vorheriges <SOH>D")]
    [InlineData("\u0001D\u0002e\r", "2Y1100000000000TEST", "Drehung 1")]
    [InlineData("\u0001D\u0002e\r", "1Y1100000000000ANDERS", "nicht geladen")]
    [InlineData("\u0001D\u0002e\r", "1Y1101000000000TEST", "eee muss 000")]
    [InlineData("\u0001D\u0002e\u0002x\r", "1Y1100000000000TEST", "<STX>x")]
    [InlineData("\u0001D\u0002e\r", "1Y1100000020000TEST", "außerhalb")]
    public void Verstoesse_gegen_das_Handbuch_sind_Probleme(string setup, string record, string expected)
    {
        var job = DplReferenceReader.Read(Job("DB", Bmp(0x00, 0x00), record, setup), Label16x4);
        Assert.Contains(job.Problems, p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Waerme_ausserhalb_und_falsche_Dateigroesse_sind_Probleme()
    {
        var heat = LegacyHand.Bytes("\u0001D\u0002IDBTEST\r", Bmp(0, 0), "\u0002L\rD11\rH31\r1Y1100000000000TEST\rE\r");
        Assert.Contains(DplReferenceReader.Read(heat, Label16x4).Problems, p => p.Contains("H:", StringComparison.Ordinal));
        var bmp = Bmp(0, 0);
        bmp[2] = 0x47;
        var size = LegacyHand.Bytes("\u0001D\u0002IDBTEST\r", bmp, "\x00\u0002L\rD11\r1Y1100000000000TEST\rE\r");
        Assert.Contains(DplReferenceReader.Read(size, Label16x4).Problems, p => p.Contains("Dateigröße", StringComparison.Ordinal));
    }

    [Fact]
    public void Ohne_SOH_D_ist_mit_der_Lesart_des_DGL_Handbuchs_nur_ein_Hinweis()
    {
        // Vorgabe (E-Class, S. 15): ein Problem; mit DplSohRequired = false (DGL: <SOH>D veraltet) ein Hinweis, das Bild
        // wird gleich gezeichnet
        var bytes = Job("DB", Bmp(0x02, 0x0D), setup: "\u0002e\r");
        Assert.Contains(DplReferenceReader.Read(bytes, Label16x4).Problems, p => p.Contains("ohne vorheriges <SOH>D", StringComparison.Ordinal));
        var job = DplReferenceReader.Read(bytes, Label16x4 with { DplSohRequired = false });
        var label = LegacyHand.Single(job);
        Assert.Contains(job.Notes, n => n.Contains("ohne vorheriges <SOH>D", StringComparison.Ordinal));
        LegacyHand.AssertDots(label, "................", "................", "XXXXXX.X........", "XXXX..X.........");
    }

    [Fact]
    public void Ohne_Etikettengroesse_kann_der_Leser_nicht_zeichnen()
    {
        var job = DplReferenceReader.Read(Encoding.ASCII.GetBytes("\u0002L\rE\r"), new LegacyReaderOptions(203));
        Assert.Contains(job.Problems, p => p.Contains("Etikettengröße", StringComparison.Ordinal));
    }
}
