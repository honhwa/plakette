// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages;

/// <summary>
/// Korrekturen der Erzeuger aus 0.2 (Spezifikation 0.3 §7 C7b): Rechenregeln der Erzeuger, die die Querprüfungen nur an
/// einzelnen Etiketten sehen, über ihren ganzen Bereich.
/// </summary>
public sealed class LegacyWriterCorrectionTests
{
    // TSPL: der Drucker nimmt nur den ganzzahligen Teil der Punkte (Object Position Calculation, S. XI). Das gestaltete Maß
    // bleibt, wenn es trifft (wie 0.2); sonst der kürzeste Wert unter Punkte + ½, damit auch Runden dieselbe Zahl ergäbe
    [Theory]
    [InlineData(320, 8, 40, "40")]
    [InlineData(162, 8, 20.3, "20.3")]
    [InlineData(162, 8, 20.25, "20.25")]
    [InlineData(81, 8, 10.1, "10.13")]
    [InlineData(121, 12, 10.05, "10.1")]
    [InlineData(240, 24, 10, "10")]
    [InlineData(1, 24, 0.03, "0.05")]
    public void TSPL_Groesse_in_mm_ergibt_genau_die_Punkte(int dots, double perMm, double designed, string expected) =>
        Assert.Equal(expected, TsplWriter.Size(dots, perMm, designed));

    [Fact]
    public void TSPL_Groesse_trifft_jede_Punktzahl()
    {
        foreach (int perMm in new[] { 8, 12, 24 })
            for (int dots = 1; dots <= 24_000; dots++)
            {
                // Gestaltetes Maß so, wie Units.ToDots es auf diese Punkte rundet (untere Grenze, Mitte, knapp unter der oberen)
                foreach (double designed in new[] { (dots - 0.5) / perMm, (double)dots / perMm, (dots + 0.49) / perMm })
                {
                    decimal mm = decimal.Parse(TsplWriter.Size(dots, perMm, designed), CultureInfo.InvariantCulture);
                    decimal exact = mm * perMm;
                    Assert.True(decimal.Floor(exact) == dots && exact - dots < 0.5m, $"{dots} Punkte bei {perMm}/mm ({designed} mm): {mm} mm");
                }
            }
    }

    // CPCL CONTRAST (9.4): 0 = ~SD 10, 1 = ~SD 20, 2 = ~SD 30; dazwischen der nächste Wert
    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 0)]
    [InlineData(14, 0)]
    [InlineData(15, 1)]
    [InlineData(20, 1)]
    [InlineData(25, 2)]
    [InlineData(30, 2)]
    public void CPCL_Kontrast_nach_der_Tabelle(int darkness, int contrast) => Assert.Equal(contrast, CpclWriter.Contrast(darkness));

    // SBPL <CS>: 2 … 14 Zoll/s bei 203/300 dpi, 2 … 6 bei 600 dpi (Bedienungsanleitungen CL4NX und CL4NX Plus, [Speed])
    [Theory]
    [InlineData(1, 203, 2)]
    [InlineData(4, 203, 4)]
    [InlineData(14, 300, 14)]
    [InlineData(20, 203, 14)]
    [InlineData(4, 600, 4)]
    [InlineData(8, 600, 6)]
    public void SBPL_Geschwindigkeit_im_Bereich_der_Modelle(int speed, int dpi, int expected) => Assert.Equal(expected, SbplWriter.Speed(speed, dpi));

    [Fact]
    public void CPCL_Endlos_mit_JOURNAL_ohne_FORM_und_Zeile_0_ueber_EG()
    {
        var doc = C7aDocuments.Edge(PrinterLanguage.Cpcl);
        doc.Setup.Media = MediaType.Continuous;
        string text = Encoding.ASCII.GetString(C7aDocuments.Write(doc, 1, 1));
        Assert.StartsWith("! 0 200 200 81 1\r\nPAGE-WIDTH 168\r\n", text, StringComparison.Ordinal);
        // Balken 24 × 16 an 0/0: Zeile 0 als EG (Y + 1), der Rest als LINE ab Zeile 1 mit Dicke − 1 und Endpunkt einschließlich
        Assert.Contains("EG 3 1 0 1 FFFFFF\r\nLINE 0 1 23 1 14\r\n", text, StringComparison.Ordinal);
        Assert.EndsWith("JOURNAL\r\nPRINT\r\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("FORM", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EPL2_Schwarzmarke_mit_Versatz()
    {
        var doc = C7aDocuments.Simple(PrinterLanguage.Epl2, s => s.Media = MediaType.BlackMark);
        Assert.Contains("\nQ80,B24,0\n", Encoding.ASCII.GetString(C7aDocuments.Write(doc, 1, 1)), StringComparison.Ordinal);
    }
}
