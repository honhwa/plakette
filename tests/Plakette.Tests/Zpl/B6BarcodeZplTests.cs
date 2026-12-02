// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using CheckDigits = Plakette.Core.Barcodes.Symbologies.CheckDigits;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>
/// ZPL der Barcodes ab Formatversion 2 (B6): Druckerbefehle je Symbologie (Golden Files <c>b6_*.zpl</c>), Klarschrift als
/// <c>^A0</c>, Begrenzungsstriche und Trägerbalken als <c>^GB</c>, Grafik, wo der Drucker anders druckte; die Striche
/// des Druckerbefehls sind so breit wie in der Vorschau.
/// </summary>
public sealed class B6BarcodeZplTests
{
    private static LabelDocument Doc(params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 120, HeightMm = 80 } };
        doc.Items.AddRange(items);
        return doc;
    }

    private static string Write(LabelDocument doc) => ZplWriter.Write(doc, ResolvedLabel.Empty, 1);

    private static BarcodeItem Barcode(Symbology symbology, string content, double x = 5, double y = 5) =>
        new() { Symbology = symbology, Content = content, X = x, Y = y, HeightMm = 10, ModuleWidthDots = 2, Id = "b6" };

    public static TheoryData<string, Symbology, string, string> NativeCases() => new()
    {
        { "code128a", Symbology.Code128A, "PLAKETTE", "^BCN,80,N,N,N,N" },
        { "code128c", Symbology.Code128C, "123456", "^FD>;123456^FS" },
        { "sscc18", Symbology.Sscc18, "00401234560000001", "^FD>;>800004012345600000016^FS" },
        { "ean14", Symbology.Ean14, "0401234567890", "^FD>;>80104012345678901^FS" },
        { "code39_full_ascii", Symbology.Code39FullAscii, "Ab", "^FDA+B^FS" },
        { "code32", Symbology.Code32, "12345678", "^FD3PRM8N^FS" },
        { "ean13_plus5", Symbology.Ean13Plus5, "590123412345752495", "^BSN," },
        { "upce_plus2", Symbology.UpcEPlus2, "0123456512", "^B9N,80,N,N,N" },
        { "msi", Symbology.Msi, "1234567", "^BMN,A,80,N,N,N" },
        { "plessey", Symbology.Plessey, "12AB", "^BPN,N,80,N,N" },
        { "micropdf", Symbology.MicroPdf417, "PLAKETTE", "^BFN,4," },
        { "aztec_rune", Symbology.Aztec, "123", "^BON,2,N,300,N" },
        { "maxicode", Symbology.MaxiCode, "PLAKETTE MAXICODE", "^BD4,1,1" },
        { "digital_link_qr", Symbology.Gs1DigitalLinkQr, "(01)09521234543213(10)ABC", "^FDMA,https://id.gs1.org/01/09521234543213/10/ABC^FS" },
    };

    [Theory]
    [MemberData(nameof(NativeCases))]
    public void Golden_Druckerbefehl_je_Symbologie(string name, Symbology symbology, string content, string expected)
    {
        var item = Barcode(symbology, content);
        if (symbology == Symbology.Aztec) item.AztecFormat = AztecFormat.Rune;
        var zpl = Write(Doc(item));
        Assert.DoesNotContain("^GFA", zpl, StringComparison.Ordinal);
        Assert.Contains(expected, zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("b6_" + name, zpl);
    }

    [Fact]
    public void Golden_ITF14_mit_Rahmen_als_GB_und_Ruhezonen()
    {
        var item = Barcode(Symbology.Itf14, "1234567890123");
        item.BearerBar = BearerBar.Frame;
        item.BearerBarThickness = 3;
        item.QuietZones = true;
        var zpl = Write(Doc(item));
        Assert.Contains("^B2N,80,N,N,N", zpl, StringComparison.Ordinal);
        Assert.Contains("^FD12345678901231^FS", zpl, StringComparison.Ordinal);
        Assert.Equal(4, Count(zpl, "^GB"));
        GoldenFiles.AssertMatches("b6_itf14_frame", zpl);
    }

    [Fact]
    public void Golden_Data_Matrix_rechteckig_und_PDF417_mit_Optionen()
    {
        var dm = Barcode(Symbology.DataMatrix, "PLAKETTE 2026");
        dm.DataMatrixShape = DataMatrixShape.Rectangle;
        var pdf = Barcode(Symbology.Pdf417, "PLAKETTE PDF", 5, 40);
        pdf.Pdf417Security = 3;
        pdf.Pdf417Columns = 4;
        pdf.Pdf417Truncated = true;
        pdf.Pdf417RowHeightFactor = 4;
        pdf.Id = "pdf";
        var zpl = Write(Doc(dm, pdf));
        Assert.Contains(",,,2\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^B7N,8,3,4,", zpl, StringComparison.Ordinal);
        Assert.Contains(",Y\n", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("b6_datamatrix_pdf417", zpl);
    }

    [Fact]
    public void Golden_Aztec_kompakt_mit_Schichten()
    {
        var item = Barcode(Symbology.Aztec, "PLAKETTE");
        item.AztecFormat = AztecFormat.Compact;
        item.AztecLayers = 3;
        var zpl = Write(Doc(item));
        Assert.Contains("^BON,2,N,103,N", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("b6_aztec_compact", zpl);
    }

    [Fact]
    public void Golden_Klarschrift_links_rechts_und_schwebend()
    {
        var left = Barcode(Symbology.Code128, "LINKS");
        left.HumanReadableAlignment = HumanReadableAlign.Left;
        var right = Barcode(Symbology.Code128, "RECHTS", 5, 25);
        right.HumanReadableAlignment = HumanReadableAlign.Right;
        right.Id = "r";
        var floating = Barcode(Symbology.Code128, "SCHWEBT", 5, 50);
        floating.HumanReadable = HumanReadablePosition.FloatingBelow;
        floating.Id = "f";
        var zpl = Write(Doc(left, right, floating));
        Assert.Contains(",1,0,L,0\n", zpl, StringComparison.Ordinal);
        Assert.Contains(",1,0,R,0\n", zpl, StringComparison.Ordinal);
        // Schwebend: das Objekt ist nur die Striche, die Klarschrift steht darunter außerhalb
        var bounds = LabelLayout.Measure(floating, floating.Content, 203).Bounds;
        Assert.Equal(Units.ToDots(10, 203), bounds.Height);
        Assert.Contains($"^FO{bounds.X},{bounds.Bottom}\n^A0N,", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("b6_hri_alignment_floating", zpl);
    }

    public static TheoryData<string, Action<BarcodeItem>, string> GraphicCases() => new()
    {
        { "mirror", b => b.MirrorHorizontal = true, "mirror" },
        { "space_correction", b => b.SpaceCorrectionDots = 1, "spaceCorrection" },
        { "custom_font", b => b.HumanReadableFont = new BarcodeFont(), "humanReadableFont" },
        { "gap", b => { b.Symbology = Symbology.Code39; b.Content = "AB"; b.InterCharacterGap = 3; }, "interCharacterGap" },
        { "postnet", b => { b.Symbology = Symbology.Postnet; b.Content = "12345"; }, "symbology" },
        { "databar", b => { b.Symbology = Symbology.Gs1DataBar; b.Content = "0952123454321"; }, "symbology" },
        { "microqr", b => { b.Symbology = Symbology.MicroQrCode; b.Content = "123"; }, "symbology" },
        { "dmre", b => { b.Symbology = Symbology.DataMatrix; b.Content = "ABC"; b.DataMatrixShape = DataMatrixShape.Dmre; b.DataMatrixRows = 8; b.DataMatrixColumns = 48; }, "dataMatrixShape" },
        { "qr_version", b => { b.Symbology = Symbology.QrCode; b.Content = "ABC"; b.QrVersion = 5; }, "qrVersion" },
        { "codepage", b => { b.Symbology = Symbology.QrCode; b.Content = "ABC"; b.CodePage = 1252; }, "codePage" },
        { "msi_mod11", b => { b.Symbology = Symbology.Msi; b.Content = "1234567"; b.CheckDigit = true; b.CheckDigitAlgorithm = CheckDigits.Mod11; }, "checkDigitAlgorithm" },
        { "pharmacode", b => { b.Symbology = Symbology.Pharmacode; b.Content = "1234"; }, "symbology" },
    };

    [Theory]
    [MemberData(nameof(GraphicCases))]
    public void Was_der_Drucker_anders_druckte_geht_als_Grafik(string name, Action<BarcodeItem> setup, string reason)
    {
        var item = Barcode(Symbology.Code128, "GRAFIK");
        setup(item);
        Assert.Equal(reason, ZplWriter.NativeSupport(item, item.Content, 203));
        var zpl = Write(Doc(item));
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^BY", zpl, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(name));

        // Immer als Druckerelement: Fehler am Objekt, außer der Drucker hat einen Befehl (Post, DataBar)
        item.PrintMode = PrintElementMode.AlwaysElement;
        if (reason == "symbology" && item.Symbology is Symbology.Postnet or Symbology.Gs1DataBar)
            Assert.Contains(item.Symbology == Symbology.Postnet ? "^BZN," : "^BRN,1,", Write(Doc(item)), StringComparison.Ordinal);
        else Assert.Throws<ZplException>(() => Write(Doc(item)));
    }

    [Fact]
    public void Immer_als_Grafik_nimmt_schwebende_Klarschrift_mit()
    {
        var item = Barcode(Symbology.Code128, "GRAFIK", 5, 10);
        item.PrintMode = PrintElementMode.AlwaysGraphic;
        item.HumanReadable = HumanReadablePosition.FloatingAbove;
        var bounds = LabelLayout.Measure(item, item.Content, 203).Bounds;
        var zpl = Write(Doc(item));
        // Die Grafik beginnt um die Höhe der Klarschrift über dem Objekt
        Assert.Contains($"^FO{bounds.X},{bounds.Y - BarcodeLayout.DefaultTextHeight(2)}\n^GFA,", zpl, StringComparison.Ordinal);
    }

    public static TheoryData<Symbology, string> Code128Family() => new()
    {
        { Symbology.Code128, "Plakette 0.2 – 12345678" .Replace("–", "-", StringComparison.Ordinal) },
        { Symbology.Code128, "ABC\tDEF" },
        { Symbology.Code128A, "ABC\tDEF" },
        { Symbology.Code128B, "abc~|" },
        { Symbology.Code128C, "00998877" },
        { Symbology.Gs1_128, "(01)09521234543213(10)AB12(17)261231" },
        { Symbology.Sscc, "004012345600000016" },
        { Symbology.UpcCaseCode, "1001234567890" },
    };

    [Theory]
    [MemberData(nameof(Code128Family))]
    public void Code128_im_Druckerbefehl_so_breit_wie_die_Vorschau(Symbology symbology, string content)
    {
        // IC-554: Die Codesätze stehen ausdrücklich in ^FD; der Drucker kodiert dieselben Zeichen wie die Vorschau
        var item = Barcode(symbology, content);
        using var drawing = BarcodeDrawing.Create(item, content, 203);
        var symbols = drawing.Result.Symbol!.Code128Symbols!;
        string data = Code128.ZplData(symbols)!;
        Assert.Equal(Code128.EncodeManual(data).Values, symbols);
        Assert.Equal(drawing.Layout!.BarsWidth, Code128.Modules(symbols).Length * item.ModuleWidthDots);
        Assert.Contains("^BCN,80,N,N,N,N\n", Write(Doc(item)), StringComparison.Ordinal);
    }

    [Fact]
    public void EAN_Klarschrift_als_Gruppen_und_Begrenzungsstriche_als_GB()
    {
        var item = Barcode(Symbology.UpcA, "03600029145");
        var zpl = Write(Doc(item));
        Assert.Equal(4, Count(zpl, "^A0N,"));
        Assert.Contains("^FD0^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^FD36000^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^FD29145^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^FD2^FS", zpl, StringComparison.Ordinal);
        Assert.True(Count(zpl, "^GB") >= 6);
        item.DescenderBars = false;
        var plain = Write(Doc(item));
        Assert.Equal(1, Count(plain, "^A0N,"));
        Assert.Equal(0, Count(plain, "^GB"));
    }

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.Ordinal)) count++;
        return count;
    }
}
