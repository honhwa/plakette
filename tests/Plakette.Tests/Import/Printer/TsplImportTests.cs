// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;

namespace Plakette.Tests.Import.Printer;

/// <summary>Spezifikation §7 C18a: TSPL-Befehle von Hand (Größe, Texte, Barcodes, Formen, Zähler, Grafik, Zeichensatz).</summary>
public sealed class TsplImportTests
{
    private static double Mm(int dots, int dpi = 203) => Units.ToMm(dots, dpi);

    [Fact]
    public void Etikett_mit_Texten_Barcodes_und_Formen()
    {
        var result = ImportAs(PrinterLanguage.Tspl,
            "SIZE 50 mm, 30 mm\r\nGAP 2 mm, 0\r\nDIRECTION 1\r\nDENSITY 8\r\nCLS\r\nTEXT 10,20,\"3\",0,1,1,\"Hallo \\[\"]Welt\\[\"]\"\r\n"
            + "TEXT 200,100,\"2\",90,2,2,\"Dreh\"\r\nBARCODE 10,100,\"128\",50,2,0,2,2,\"ABC\"\r\nQRCODE 300,10,H,5,A,0,\"QR\"\r\n"
            + "BOX 10,10,110,60,3\r\nBAR 0,200,400,4\r\nCIRCLE 300,150,50,2\r\nREVERSE 0,0,20,20\r\nERASE 5,5,40,40\r\nPRINT 2,3\r\n");
        var doc = result.Document;
        Assert.Equal((50.0, 30.0, MediaType.Gap, true, 16), (doc.Setup.WidthMm, doc.Setup.HeightMm, doc.Setup.Media, doc.Setup.Rotate180, doc.Setup.Darkness));
        var texts = doc.Items.OfType<TextItem>().ToList();
        Assert.Equal("Hallo \"Welt\"", texts[0].Content);
        // Schrift 3 bei 203 dpi: Zelle 16 × 24 Punkte
        Assert.Equal(Mm(24), texts[0].FontHeightMm, 6);
        Assert.Equal((90.0, Mm(40)), (texts[1].Angle, texts[1].FontHeightMm));
        var code = doc.Items.OfType<BarcodeItem>().First();
        Assert.Equal((Symbology.Code128, HumanReadablePosition.Below, HumanReadableAlign.Center), (code.Symbology, code.HumanReadable, code.HumanReadableAlignment));
        var qr = doc.Items.OfType<BarcodeItem>().Last();
        Assert.Equal((Symbology.QrCode, 5, QrErrorCorrection.H), (qr.Symbology, qr.ModuleWidthDots, qr.QrErrorCorrection));
        var box = doc.Items.OfType<RectangleItem>().First(r => r.FillStyle == FillStyle.None);
        Assert.Equal((Mm(100), Mm(50), Mm(3)), (box.WidthMm, box.HeightMm, box.ThicknessMm));
        Assert.Single(doc.Items.OfType<LineItem>());
        Assert.Equal(Mm(50), Assert.Single(doc.Items.OfType<EllipseItem>()).WidthMm, 6);
        Assert.Single(doc.Items.OfType<InverseItem>());
        Assert.Contains(doc.Items, i => i is RectangleItem { FillStyle: FillStyle.Erase });
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "6");
        Assert.Empty(Entries(result.Report, ImportOutcome.Missing));
    }

    [Fact]
    public void Groesse_in_Zoll_und_Punkten_Endlos_und_Schwarzmarke()
    {
        var inch = ImportAs(PrinterLanguage.Tspl, "SIZE 2,1\r\nGAP 0,0\r\nCLS\r\nBAR 0,0,10,10\r\nPRINT 1\r\n").Document;
        Assert.Equal((50.8, 25.4, MediaType.Continuous), (inch.Setup.WidthMm, inch.Setup.HeightMm, inch.Setup.Media));
        var dots = ImportAs(PrinterLanguage.Tspl, "SIZE 400 dot,240 dot\r\nBLINE 3 mm,0\r\nCLS\r\nBAR 0,0,10,10\r\nPRINT 1\r\n").Document;
        Assert.Equal((Mm(400), Mm(240), MediaType.BlackMark), (dots.Setup.WidthMm, dots.Setup.HeightMm, dots.Setup.Media));
    }

    [Fact]
    public void Zaehler_und_Textblock()
    {
        var result = ImportAs(PrinterLanguage.Tspl,
            "SIZE 50 mm,30 mm\r\nSET COUNTER @1 1\r\n@1 = \"0005\"\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"Nr. \"+@1\r\nBLOCK 10,60,300,100,\"2\",0,1,1,\"Ein langer Text im Block\"\r\nPRINT 1\r\n");
        var text = result.Document.Items.OfType<TextItem>().Single();
        Assert.Equal("Nr. {Counter1}", text.Content);
        var counter = Assert.IsType<CounterVariable>(Assert.Single(result.Document.PrimaryLabel.Variables));
        Assert.Equal((5L, 1L, 4), (counter.Start, counter.Step, counter.Digits));
        var block = result.Document.Items.OfType<TextBoxItem>().Single();
        Assert.Equal((Mm(300), Mm(100), "Ein langer Text im Block"), (block.WidthMm, block.HeightMm, block.Content));
    }

    [Fact]
    public void Grafik_binaer_und_Rest_nach_PRINT()
    {
        byte[] data = [.. "SIZE 10 mm,5 mm\r\nCLS\r\nBITMAP 0,0,1,2,1,"u8, 0x0F, 0xF0, .. "\r\nPRINT 1\r\nCLS\r\nBAR 0,0,5,5\r\n"u8];
        var result = ImportAs(PrinterLanguage.Tspl, data);
        Assert.IsType<ImageItem>(Assert.Single(result.Document.Items));
        var raster = ZplImportSupport.Raster(result.Document);
        Assert.True(raster[0, 0] && !raster[0, 4] && !raster[1, 0] && raster[1, 4]);
        Assert.Contains(result.Report.Entries, e => e.Code == "notPrinted" && e.Outcome == ImportOutcome.Missing);
    }

    [Fact]
    public void Zeichensatz_UTF8()
    {
        byte[] data = [.. "SIZE 20 mm,10 mm\r\nCODEPAGE UTF-8\r\nCLS\r\nTEXT 0,0,\"2\",0,1,1,\""u8, .. Encoding.UTF8.GetBytes("Größe"), .. "\"\r\nPRINT 1\r\n"u8];
        var result = ImportAs(PrinterLanguage.Tspl, data);
        Assert.Equal("Größe", Assert.IsType<TextItem>(Assert.Single(result.Document.Items)).Content);
        Assert.DoesNotContain(result.Report.Entries, e => e.Code == "encoding");
    }
}
