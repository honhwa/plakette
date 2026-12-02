// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Handfälle des CPCL-Prüf-Lesers (Spezifikation 0.3 §4.7 Nr. 5): Bytes von Hand nach dem „CPCL Programming Guide for
/// Link-OS-Enabled Printers“ (P1073699-001 Rev. A) geschrieben, das erwartete Punktbild von Hand gezeichnet – ohne Erzeuger.
/// </summary>
public sealed class CpclReferenceTests
{
    private static readonly LegacyReaderOptions Dpi203 = new(203);

    private static LegacyReferenceJob Read(string text) => CpclReferenceReader.Read(Encoding.ASCII.GetBytes(text.Replace("\n", "\r\n", StringComparison.Ordinal)), Dpi203);

    [Fact]
    public void Linie_und_Grafik_8x2_mit_Kopfwerten()
    {
        // 16 × 4 Punkte, Menge 3. LINE 0 1 7 1 0: Zeile 1, x 0–7 einschließlich, Dicke 0 + 1 = 1 Punkt (6.17).
        // EG 1 2 8 2 F00F: 1 Byte × 2 Zeilen an x 8, Y 2 − 1 = Zeile 1 (6.11); F0h = 1111 0000 (Bit 1 = schwarz) → x 8–11 in
        // Zeile 1, 0Fh → x 12–15 in Zeile 2
        var job = Read("! 0 200 200 4 3\nPAGE-WIDTH 16\nCONTRAST 1\nSPEED 2\nLINE 0 1 7 1 0\nEG 1 2 8 2 F00F\nGAP-SENSE\nFORM\nPRINT\n");
        var label = LegacyHand.Single(job);
        LegacyHand.AssertDots(label, "................", "XXXXXXXXXXXX....", "............XXXX", "................");
        Assert.Equal((3, LegacyMedia.Gap, 1, 2, true), (label.Quantity, label.Media, label.Darkness, label.Speed, label.FeedToMark));
    }

    [Fact]
    public void Senkrechte_Linie_waechst_nach_rechts_und_schliesst_beide_Enden_ein()
    {
        // LINE 2 1 2 3 1: Spalten 2–3 (Dicke 1 + 1), Zeilen 1–3 (6.17: „thickens to the right“)
        var job = Read("! 0 200 200 4 1\nPAGE-WIDTH 8\nLINE 2 1 2 3 1\nPRINT\n");
        LegacyHand.AssertDots(LegacyHand.Single(job), "........", "..XX....", "..XX....", "..XX....");
    }

    [Fact]
    public void Grafik_erreicht_Zeile_0_ueber_Y_1()
    {
        // 6.11: „The Y coordinate in this function is reduced by one. This allows print on the very first dot row“.
        // 81h = 1000 0001 → x 0 und 7; dazu Nullbytes 00h als Sonderfall der Daten
        var job = Read("! 0 200 200 2 1\nPAGE-WIDTH 8\nEG 1 2 0 1 8100\nPRINT\n");
        LegacyHand.AssertDots(LegacyHand.Single(job), "X......X", "........");
    }

    [Fact]
    public void Material_und_mehrere_Sitzungen()
    {
        var job = Read("! 0 200 200 2 1\nPAGE-WIDTH 8\nBAR-SENSE\nPRINT\n! 0 200 200 2 2\nPAGE-WIDTH 8\nJOURNAL\nPRINT\n");
        Assert.True(job.Problems.Count == 0, job.ToString());
        Assert.Equal([LegacyMedia.BlackMark, LegacyMedia.Continuous], job.Labels.Select(l => l.Media));
        Assert.Equal([1, 2], job.Labels.Select(l => l.Quantity));
    }

    [Fact]
    public void FORM_gilt_je_Sitzung()
    {
        // 9.6: FORM lässt den Drucker nach dem Etikett bis zur Marke suchen und gilt nur für die eigene Sitzung; BAR-SENSE
        // mit FORM ergibt Vorschub bis zur Marke, die zweite Sitzung ohne FORM keinen
        var job = Read("! 0 200 200 2 1\nPAGE-WIDTH 8\nBAR-SENSE\nFORM\nPRINT\n! 0 200 200 2 1\nPAGE-WIDTH 8\nBAR-SENSE\nPRINT\n");
        Assert.True(job.Problems.Count == 0, job.ToString());
        Assert.Equal([true, false], job.Labels.Select(l => l.FeedToMark));
        Assert.All(job.Labels, l => Assert.Equal(LegacyMedia.BlackMark, l.Media));
    }

    [Theory]
    [InlineData("! 0 300 300 4 1\nPAGE-WIDTH 8\nPRINT\n", "Auflösung 300")]
    [InlineData("! 0 200 200 4 1025\nPAGE-WIDTH 8\nPRINT\n", "Menge 1025")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 12\nPRINT\n", "kein Vielfaches von 8")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nLINE 0 0 7 0 0\nPRINT\n", "Zeile 0")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nEG 1 1 0 2 0f\nPRINT\n", "Großbuchstaben")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nEG 1 1 0 0 FF\nPRINT\n", "außerhalb")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nCONTRAST 4\nPRINT\n", "CONTRAST: 4")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nTEXT 4 0 0 0 x\nPRINT\n", "Unbekannter")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nLINE 0 1 7 3 0\nPRINT\n", "schräge")]
    [InlineData("! 0 200 200 4 1\nLINE 0 1 7 1 0\nPRINT\n", "kein PAGE-WIDTH")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\n", "ohne PRINT")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nFORM 3\nPRINT\n", "FORM mit Parameter")]
    [InlineData("! 0 200 200 4 1\nPAGE-WIDTH 8\nCONTRAST  1\nPRINT\n", "CONTRAST: keine Zahl")]
    [InlineData("! 0 200 200  4 1\nPAGE-WIDTH 8\nPRINT\n", "Kopfzeile nicht lesbar")]
    public void Verstoesse_gegen_das_Handbuch_sind_Probleme(string text, string expected)
    {
        var job = Read(text);
        Assert.Contains(job.Problems, p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Zeile_ohne_CR_LF_ist_ein_Problem()
    {
        var job = CpclReferenceReader.Read(Encoding.ASCII.GetBytes("! 0 200 200 4 1\nPAGE-WIDTH 8\nPRINT\n"), Dpi203);
        Assert.Contains(job.Problems, p => p.Contains("CR LF", StringComparison.Ordinal));
    }
}
