// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Handfälle des TSPL-Prüf-Lesers (Spezifikation 0.3 §4.7 Nr. 5): Bytes von Hand nach dem „TSPL/TSPL2 Programming Manual“
/// (TSC, 31-0000001-00) geschrieben, das erwartete Punktbild von Hand gezeichnet – ohne Erzeuger.
/// </summary>
public sealed class TsplReferenceTests
{
    private static readonly LegacyReaderOptions Dpi203 = new(203);

    private static string Lines(string text) => text.Replace("\n", "\r\n", StringComparison.Ordinal);

    [Fact]
    public void Balken_und_Grafik_8x2_mit_Kopfwerten()
    {
        // SIZE 2 mm,0.5 mm bei 8 Punkten je mm = 16 × 4; GAP 3 mm = 24 Punkte; BAR 0,0,8,1: Zeile 0, x 0–7;
        // BITMAP 8,2,1,2,0: Bit 0 = schwarz – 0Fh → x 8–11 in Zeile 2, F0h → x 12–15 in Zeile 3; PRINT 1,3
        var bytes = LegacyHand.Bytes(Lines("SIZE 2 mm,0.5 mm\nGAP 3 mm,0 mm\nSPEED 3\nDENSITY 7\nDIRECTION 0\nREFERENCE 0,0\nCLS\nBAR 0,0,8,1\nBITMAP 8,2,1,2,0,"),
            new byte[] { 0x0F, 0xF0 }, Lines("\nPRINT 1,3\n"));
        var label = LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203));
        LegacyHand.AssertDots(label, "XXXXXXXX........", "................", "........XXXX....", "............XXXX");
        Assert.Equal((3, LegacyMedia.Gap, 24, "3 mm", 7, 3), (label.Quantity, label.Media, label.GapDots, label.GapText, label.Darkness, label.Speed));
    }

    [Fact]
    public void Leerzeichen_zwischen_den_Parametern_ueberliest_der_Drucker()
    {
        // „Space – ASCII 32, characters will be ignored in the command line“ (Document Conventions): derselbe Auftrag wie
        // Balken_und_Grafik_8x2_mit_Kopfwerten, nur mit Leerzeichen nach den Kommas und hinter SPEED – gleiches Bild,
        // gleiche Kopfwerte, keine Probleme
        var bytes = LegacyHand.Bytes(Lines("SIZE 2 mm, 0.5 mm\nGAP 3 mm, 0 mm\nSPEED 3 \nDENSITY  7\nDIRECTION 0, 0\nREFERENCE 0, 0\nCLS\nBAR 0, 0, 8, 1\nBITMAP 8, 2,1,2,0,"),
            new byte[] { 0x0F, 0xF0 }, Lines("\nPRINT 1, 3\n"));
        var label = LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203));
        LegacyHand.AssertDots(label, "XXXXXXXX........", "................", "........XXXX....", "............XXXX");
        Assert.Equal((3, LegacyMedia.Gap, 24, "3 mm", 7, 3), (label.Quantity, label.Media, label.GapDots, label.GapText, label.Darkness, label.Speed));
    }

    [Fact]
    public void REFERENCE_in_der_Schreibweise_des_Handbuchs_verschiebt_den_Ursprung()
    {
        // Syntaxzeile „REFERENCE x, y“ (S. 18): SIZE 2 mm,2 mm = 16 × 16 Punkte; BAR 0,0,2,1 landet in Zeile 10, x 10–11
        var bytes = Encoding.ASCII.GetBytes(Lines("SIZE 2 mm,2 mm\nREFERENCE 10, 10\nCLS\nBAR 0,0,2,1\nPRINT 1\n"));
        var label = LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203));
        Assert.Equal((2, true, true), (LegacyBits.CountBlack(label.Dots), label.Dots[10, 10], label.Dots[10, 11]));
    }

    [Fact]
    public void Grafikdaten_mit_CR_LF_sind_Daten_und_ODER_verknuepft()
    {
        // 0Dh = 0000 1101 → schwarz an 0–3, 6; 0Ah = 0000 1010 → schwarz an 0–3, 5, 7; Modus 1 = OR über einen Balken in x 7
        var bytes = LegacyHand.Bytes(Lines("SIZE 1 mm,0.25 mm\nCLS\nBAR 7,0,1,2\nBITMAP 0,0,1,2,1,"), new byte[] { 0x0D, 0x0A }, Lines("\nPRINT 1\n"));
        LegacyHand.AssertDots(LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203)), "XXXX..XX", "XXXX.X.X");
    }

    [Fact]
    public void Masse_nehmen_nur_den_ganzzahligen_Teil()
    {
        // „Only integer portion will be used“ (S. XI): 2,06 mm × 8 = 16,48 → 16; 0,49 mm × 8 = 3,92 → 3
        var bytes = Encoding.ASCII.GetBytes(Lines("SIZE 2.06 mm,0.49 mm\nGAP 0 mm,0 mm\nCLS\nPRINT 1\n"));
        var label = LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203));
        Assert.Equal((16, 3, LegacyMedia.Continuous), (label.Width, label.Height, label.Media));
    }

    [Fact]
    public void DIRECTION_1_dreht_um_180_Grad()
    {
        var bytes = Encoding.ASCII.GetBytes(Lines("SIZE 1 mm,0.25 mm\nDIRECTION 1\nCLS\nBAR 0,0,3,1\nPRINT 1\n"));
        LegacyHand.AssertDots(LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203)), "........", ".....XXX");
    }

    [Fact]
    public void Schwarzmarke_bei_300_dpi()
    {
        // BLINE 2 mm bei 12 Punkten je mm = 24; SIZE 1 mm = 12 Punkte
        var bytes = Encoding.ASCII.GetBytes(Lines("SIZE 1 mm,1 mm\nBLINE 2 mm,0 mm\nCLS\nPRINT 1\n"));
        var label = LegacyHand.Single(TsplReferenceReader.Read(bytes, new LegacyReaderOptions(300)));
        Assert.Equal((12, 12, LegacyMedia.BlackMark, 24), (label.Width, label.Height, label.Media, label.GapDots));
    }

    [Theory]
    [InlineData("SIZE 1 mm,1 mm\nCLS\nDENSITY 16\nPRINT 1\n", "DENSITY: 16")]
    [InlineData("SIZE 1 mm,1 mm\nBAR 0,0,1,1\nPRINT 1\n", "nicht mit CLS")]
    [InlineData("SIZE 1 mm,1 mm\nCLS\nTEXT 0,0,\"3\",0,1,1,\"A\"\nPRINT 1\n", "Unbekannter")]
    [InlineData("SIZE 1 mm,1 mm\nCLS\nPRINT 0\n", "PRINT m: 0")]
    [InlineData("SIZE 1 mm,1 mm\nCLS\nBAR 4,4,8,1\nPRINT 1\n", "außerhalb")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 30 mm,0 mm\nCLS\nPRINT 1\n", "25,4")]
    [InlineData("SIZE 1 mm,1 mm\nCLS\n", "Kein PRINT")]
    [InlineData("SIZE 1 mm,1 mm\nDIRECTION 0,1\nCLS\nPRINT 1\n", "Spiegelbild")]
    [InlineData("SIZE 1 mm,1 mm\nDIRECTION 0,0,1\nCLS\nPRINT 1\n", "DIRECTION: erwartet n[,m]")]
    [InlineData("SIZE 10 mm,10 mm\nGAP 3 mm,20 mm\nCLS\nPRINT 1\n", "GAP Versatz: „20 mm“ größer als die Etikettenlänge „10 mm“")]
    [InlineData("GAP 3 mm,20 mm\nSIZE 10 mm,10 mm\nCLS\nPRINT 1\n", "GAP Versatz: „20 mm“ größer als die Etikettenlänge „10 mm“")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 2 mm,2 mm\nCLS\nPRINT 1\n", "GAP Versatz: „2 mm“ größer als die Etikettenlänge „1 mm“")]
    [InlineData("SIZE 2 mm,2 mm\nGAP 1,5\nCLS\nPRINT 1\n", "GAP Versatz: „5“ größer als die Etikettenlänge „2 mm“")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 2 mm,6\nCLS\nPRINT 1\n", "GAP Versatz: „6“ größer als die Etikettenlänge")]
    [InlineData("SIZE 1 mm,1 mm\nBLINE 2 mm,2 mm\nCLS\nPRINT 1\n", "BLINE Vorschub: „2 mm“ größer als die Etikettenlänge „1 mm“")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 1.5,0\nCLS\nPRINT 1\n", "GAP: „1.5“ über 1 Zoll bzw. 25,4 mm – bis 5 Zoll bzw. 127 mm erst ab Firmware V6.21 EZ")]
    [InlineData("SIZE 1 mm,1 mm\nBLINE 300 dot,0 dot\nCLS\nPRINT 1\n", "BLINE: „300 dot“ über 1 Zoll")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 130 mm,0 mm\nCLS\nPRINT 1\n", "GAP: „130 mm“ außerhalb 0 … 5 Zoll bzw. 0 … 127 mm")]
    [InlineData("SIZE 1 mm,1 mm\nBLINE 1100 dot,0 dot\nCLS\nPRINT 1\n", "BLINE: „1100 dot“ außerhalb 0 … 5 Zoll")]
    [InlineData("SIZE 2 mm,2 mm\nCLS\nBAR 1 0,0,2,1\nPRINT 1\n", "BAR: Leerzeichen innerhalb der Zahl „1 0“")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 2 1 mm,0 mm\nCLS\nPRINT 1\n", "GAP: Leerzeichen innerhalb der Zahl „2 1 mm“")]
    [InlineData("SIZE 1 mm,1 mm\nSPEED 1 0\nCLS\nPRINT 1\n", "SPEED: Leerzeichen innerhalb der Zahl „1 0“")]
    [InlineData("SIZE 2 mm,2 mm\nCLS\nBITMAP 1 0,0,1,1,0,\u0000\nPRINT 1\n", "BITMAP: Leerzeichen innerhalb der Zahl „1 0“")]
    [InlineData("SIZE 1 mm,1 mm\nSPEED 1.7\nCLS\nPRINT 1\n", "SPEED: 1.7 steht nicht in der Tabelle")]
    [InlineData("SIZE 1 mm,1 mm\nSPEED 4.5\nCLS\nPRINT 1\n", "SPEED: 4.5 steht nicht in der Tabelle")]
    [InlineData("SIZE 1 mm,1 mm\nSPEED 19\nCLS\nPRINT 1\n", "SPEED: 19 steht nicht in der Tabelle")]
    [InlineData("SIZE 1 mm,1 mm\nCLS\nPRINT 999999999,3\n", "PRINT: 999999999 × 3 = 2999999997 Etiketten")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 2x dot,0 dot\nCLS\nPRINT 1\n", "GAP: Maß nicht lesbar")]
    [InlineData("SIZE 162 dot,81 dot\nCLS\nPRINT 1\n", "SIZE: Maß in dot erst ab Firmware V6.27 EZ (S. 1;")]
    [InlineData("SIZE 1 mm,1 mm\nGAP 24 dot,0 dot\nCLS\nPRINT 1\n", "GAP: Maß in dot erst ab Firmware V6.27 EZ (S. 3;")]
    [InlineData("SIZE 1 mm,1 mm\nBLINE 16 dot,0 dot\nCLS\nPRINT 1\n", "BLINE: Maß in dot erst ab Firmware V6.27 EZ (S. 9;")]
    [InlineData("SIZE 10 mm\nCLS\nPRINT 1\n", "SIZE ohne Länge: „SIZE 10 mm“ – erst ab Firmware V8.13 bzw. A2.10 erlaubt")]
    [InlineData("SIZE abc\nCLS\nPRINT 1\n", "SIZE Breite: Maß nicht lesbar: „abc“")]
    [InlineData("SIZE 2x dot\nCLS\nPRINT 1\n", "SIZE Breite: Maß nicht lesbar: „2x dot“")]
    public void Verstoesse_gegen_das_Handbuch_sind_Probleme(string text, string expected)
    {
        var job = TsplReferenceReader.Read(Encoding.ASCII.GetBytes(Lines(text)), Dpi203);
        Assert.Contains(job.Problems, p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Masseinheit_dot_meldet_der_Leser_einmal_je_Befehl_und_rechnet_sie()
    {
        // SIZE (S. 1): „m dot,n dot“ erst ab Firmware V6.27 EZ – eine Meldung für den Befehl, nicht eine je Maß;
        // die Größe bleibt trotzdem 162 × 81 Punkte
        var job = TsplReferenceReader.Read(Encoding.ASCII.GetBytes(Lines("SIZE 162 dot,81 dot\nCLS\nPRINT 1\n")), Dpi203);
        Assert.Single(job.Problems, p => p.Contains("Maß in dot", StringComparison.Ordinal));
        var label = Assert.Single(job.Labels);
        Assert.Equal((162, 81), (label.Width, label.Height));
    }

    [Fact]
    public void Halbe_Geschwindigkeitsstufe_aus_der_Tabelle()
    {
        // SPEED (S. 13): die Tabelle nennt 1.5, 2.5 und 3.5 Zoll/s – gültig, ohne ganzzahligen Rohwert
        var bytes = Encoding.ASCII.GetBytes(Lines("SIZE 1 mm,1 mm\nGAP 3 mm,0 mm\nSPEED 1.5\nDENSITY 8\nDIRECTION 0\nCLS\nPRINT 1\n"));
        var label = LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203));
        Assert.Equal((1.5m, (int?)null), (label.SpeedIps, label.Speed));
    }

    [Fact]
    public void Langer_Versatz_innerhalb_der_Etikettenlaenge()
    {
        // GAP (S. 3): n ≤ label length – 130 mm Versatz bei 150 mm Länge ist gültig; 200 × 150 mm = 1600 × 1200 Punkte
        var bytes = Encoding.ASCII.GetBytes(Lines("SIZE 200 mm,150 mm\nGAP 3 mm,130 mm\nSPEED 4\nDENSITY 8\nDIRECTION 0\nCLS\nPRINT 1\n"));
        var label = LegacyHand.Single(TsplReferenceReader.Read(bytes, Dpi203));
        Assert.Equal((1600, 1200, LegacyMedia.Gap, 24, 4, 4m), (label.Width, label.Height, label.Media, label.GapDots, label.Speed, label.SpeedIps));
    }

    [Fact]
    public void Grafikmodus_ausserhalb_und_Zeile_ohne_CR_sind_Probleme()
    {
        var mode = LegacyHand.Bytes(Lines("SIZE 1 mm,1 mm\nCLS\nBITMAP 0,0,1,1,3,"), new byte[] { 0x00 }, Lines("\nPRINT 1\n"));
        Assert.Contains(TsplReferenceReader.Read(mode, Dpi203).Problems, p => p.Contains("Modus 3", StringComparison.Ordinal));
        var lf = Encoding.ASCII.GetBytes("SIZE 1 mm,1 mm\nCLS\nPRINT 1\n");
        Assert.Contains(TsplReferenceReader.Read(lf, Dpi203).Problems, p => p.Contains("CR LF", StringComparison.Ordinal));
    }
}
