// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Handfälle des EPL2-Prüf-Lesers (Spezifikation 0.3 §4.7 Nr. 5): Bytes von Hand nach dem „EPL Programming Guide“
/// (14245L-003 Rev. A) geschrieben, das erwartete Punktbild von Hand gezeichnet – ohne Erzeuger.
/// </summary>
public sealed class Epl2ReferenceTests
{
    private static readonly LegacyReaderOptions Dpi203 = new(203);

    private static byte[] Bytes(params object[] parts) => LegacyHand.Bytes(parts);

    [Fact]
    public void Linie_und_Grafik_8x2_mit_Kopfwerten()
    {
        // q16 Q4,24: 16 × 4 Punkte, Lücke 24; LO0,0,8,1: Zeile 0, x 0–7; GW8,2,1,2: 1 Byte × 2 Zeilen, Bit 0 = schwarz:
        // 0Fh = 0000 1111 → x 8–11 schwarz in Zeile 2, F0h = 1111 0000 → x 12–15 schwarz in Zeile 3; P1,3 = 1 Satz × 3 Kopien
        var job = Epl2ReferenceReader.Read(Bytes("\nN\nq16\nQ4,24\nD8\nS3\nZT\nLO0,0,8,1\nGW8,2,1,2,", new byte[] { 0x0F, 0xF0 }, "\nP1,3\n"), Dpi203);
        var label = LegacyHand.Single(job);
        LegacyHand.AssertDots(label, "XXXXXXXX........", "................", "........XXXX....", "............XXXX");
        Assert.Equal((3, LegacyMedia.Gap, 24, 8, 3), (label.Quantity, label.Media, label.GapDots, label.Darkness, label.Speed));
    }

    [Fact]
    public void Grafikdaten_mit_LF_und_CR_sind_Daten()
    {
        // 0Ah = 0000 1010 → schwarz an 0–3, 5, 7; 0Dh = 0000 1101 → schwarz an 0–3, 6. Das Handbuch rechnet die Länge aus
        // p3 × p4 (GW, S. 110) – LF und CR in den Daten beenden die Zeile nicht
        var job = Epl2ReferenceReader.Read(Bytes("\nN\nq8\nQ2,24\nGW0,0,1,2,", new byte[] { 0x0A, 0x0D }, "\nP1\n"), Dpi203);
        LegacyHand.AssertDots(LegacyHand.Single(job), "XXXX.X.X", "XXXX..X.");
    }

    [Fact]
    public void ZB_druckt_von_unten_und_ergibt_das_Bild_um_180_Grad_gedreht()
    {
        var job = Epl2ReferenceReader.Read(Bytes("\nN\nq8\nQ2,24\nZB\nLO0,0,3,1\nP1\n"), Dpi203);
        LegacyHand.AssertDots(LegacyHand.Single(job), "........", ".....XXX");
    }

    [Fact]
    public void Endlos_und_Schwarzmarke_mit_Versatz()
    {
        var continuous = LegacyHand.Single(Epl2ReferenceReader.Read(Bytes("\nN\nq8\nQ2,0\nP1\n"), Dpi203));
        Assert.Equal(LegacyMedia.Continuous, continuous.Media);
        var mark = LegacyHand.Single(Epl2ReferenceReader.Read(Bytes("\nN\nq8\nQ2,B24+0\nP1\n"), Dpi203));
        Assert.Equal((LegacyMedia.BlackMark, 24), (mark.Media, mark.GapDots));
    }

    [Fact]
    public void Weiss_und_XOR_Linien()
    {
        // LO füllt 8 × 2, LW macht x 0–1 weiß, LE kehrt x 6–7 in Zeile 1 um
        var job = Epl2ReferenceReader.Read(Bytes("\nN\nq8\nQ2,24\nLO0,0,8,2\nLW0,0,2,2\nLE6,1,2,1\nP1\n"), Dpi203);
        LegacyHand.AssertDots(LegacyHand.Single(job), "..XXXXXX", "..XXXX..");
    }

    [Theory]
    [InlineData("\nN\nq8\nQ2,B24\nP1\n", "Versatz p3")]
    [InlineData("\nN\nq8\nQ2,24\nD16\nP1\n", "D: 16")]
    [InlineData("\nN\nq8\nQ2,10\nP1\n", "Lücke")]
    [InlineData("N\nq8\nQ2,24\nP1\n", "Kein LF vor dem ersten N")]
    [InlineData("\nN\nq8\nQ2,24\nA1,1,0,1,1,1,N,\"x\"\nP1\n", "Unbekannter")]
    [InlineData("\nN\nq8\nQ2,24\nLO4,0,8,1\nP1\n", "außerhalb")]
    [InlineData("\nN\nLO0,0,8,1\nP1\n", "ohne q und Q")]
    [InlineData("\nN\nq8\nQ2,24\nLO0,0,8,1\n", "Kein P")]
    [InlineData("\nN\nq8\nQ2,24\nP0\n", "P p1: 0")]
    public void Verstoesse_gegen_das_Handbuch_sind_Probleme(string text, string expected)
    {
        var job = Epl2ReferenceReader.Read(Encoding.ASCII.GetBytes(text), Dpi203);
        Assert.Contains(job.Problems, p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Grafik_mit_zu_wenig_Daten_ist_ein_Problem()
    {
        var job = Epl2ReferenceReader.Read(Bytes("\nN\nq8\nQ2,24\nGW0,0,1,2,", new byte[] { 0x00 }), Dpi203);
        Assert.Contains(job.Problems, p => p.Contains("Datenbytes", StringComparison.Ordinal));
    }
}
