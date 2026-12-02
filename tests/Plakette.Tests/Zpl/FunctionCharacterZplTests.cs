// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>ZPL der Funktionszeichen &lt;FNC1&gt; … &lt;FNC4&gt; (Golden Files <c>r1_fnc_*.zpl</c>): <c>^BC</c> mit den Umschaltfolgen, <c>^BX</c> mit „_1“, Gruppentrenner als <c>D</c>.</summary>
public sealed class FunctionCharacterZplTests
{
    private static readonly string F1 = SpecialCharacters.Fnc1.ToString(), F2 = SpecialCharacters.Fnc2.ToString(),
        F3 = SpecialCharacters.Fnc3.ToString(), F4 = SpecialCharacters.Fnc4.ToString();

    private static LabelDocument Doc(BarcodeItem item)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 100, HeightMm = 60 } };
        item.X = 5;
        item.Y = 5;
        item.Id = "fnc";
        doc.Items.Add(item);
        return doc;
    }

    private static string Zpl(BarcodeItem item) => ZplWriter.Write(Doc(item), ResolvedLabel.Empty, 1);

    [Fact]
    public void Golden_Code_128_mit_Funktionszeichen()
    {
        var item = new BarcodeItem { Symbology = Symbology.Code128, Content = "AB" + F1 + "C" + F2 + "D" + F3 + "E" + F4 + "x", HeightMm = 10, ModuleWidthDots = 2 };
        string zpl = Zpl(item);
        Assert.DoesNotContain("^GFA", zpl, StringComparison.Ordinal);
        Assert.Contains("^FD>:AB>8C>3D>2E>6x^FS", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("r1_fnc_code128", zpl);
    }

    [Fact]
    public void FNC4_im_Codesatz_A_ist_im_ZPL_die_Folge_7()
    {
        var item = new BarcodeItem { Symbology = Symbology.Code128A, Content = "A" + F4 + "B", HeightMm = 10, ModuleWidthDots = 2 };
        Assert.Contains("^FD>933>734^FS", Zpl(item), StringComparison.Ordinal);
    }

    [Fact]
    public void Golden_Data_Matrix_mit_FNC1_am_Anfang_und_als_Trenner()
    {
        var gs1 = new BarcodeItem { Symbology = Symbology.DataMatrix, Content = F1 + "0109521234543213" + "10ABC" + F1 + "21XYZ", ModuleWidthDots = 4 };
        string zpl = Zpl(gs1);
        Assert.DoesNotContain("^GFA", zpl, StringComparison.Ordinal);
        Assert.Contains(",,_,", zpl, StringComparison.Ordinal);
        Assert.Contains("^FD_1010952123454321310ABC_121XYZ^FS", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("r1_fnc_datamatrix", zpl);

        var separator = new BarcodeItem { Symbology = Symbology.DataMatrix, Content = "AB" + F1 + "CD", ModuleWidthDots = 4 };
        Assert.Contains("^FDAB\\1DCD^FS", Zpl(separator), StringComparison.Ordinal);
    }

    [Fact]
    public void QR_mit_FNC1_in_der_Mitte_geht_als_Druckerelement_mit_Gruppentrenner()
    {
        var item = new BarcodeItem { Symbology = Symbology.QrCode, Content = "AB" + F1 + "CD", ModuleWidthDots = 4 };
        string zpl = Zpl(item);
        Assert.Contains("^FDMA,AB\\1DCD^FS", zpl, StringComparison.Ordinal);
        // GS1 aus FNC1 am Anfang hat in ^BQ keinen Modus: Grafik
        item.Content = F1 + "0109521234543213";
        Assert.Contains("^GFA", Zpl(item), StringComparison.Ordinal);
    }
}
