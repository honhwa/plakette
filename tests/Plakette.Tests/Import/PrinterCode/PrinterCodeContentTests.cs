// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using static Plakette.Tests.Import.PrinterCode.PrinterCodeImportSupport;

namespace Plakette.Tests.Import.PrinterCode;

/// <summary>
/// Spezifikation §7 C18b: Dateien, wie andere Programme sie schreiben – Texte mit Druckerschriften, Barcodes, Linien,
/// Rahmen, Bilder, Größe, Material, Menge, Zähler. Lage auf ±1 Punkt, Inhalte, Barcodeart und Größen.
/// </summary>
public sealed class PrinterCodeContentTests
{
    private static T Single<T>(LabelDocument doc) where T : LabelItem => Assert.Single(doc.Items.OfType<T>());

    private static void Near(double expected, double actual, int dpi = 203) => Assert.InRange(actual, expected - 25.4 / dpi, expected + 25.4 / dpi);

    // ================= DPL =================

    [Fact]
    public void DPL_Texte_Barcodes_Linien_Rahmen_Menge_und_Zaehler()
    {
        // Zeile/Spalte in 1/100 Zoll ab links unten (DGL „Print Area“)
        var data = Bytes("{STX}e{CR}{STX}L{CR}D11{CR}H15{CR}"
            + "1911A1000200010Hallo{CR}"
            + "1A31040005000201234{CR}"
            + "1X1100000100010l00500002{CR}"
            + "1X1100000500200b0100005000020002{CR}"
            + "121100000100010NR001{CR}+01{CR}"
            + "Q0003{CR}E{CR}");
        var result = Read(PrinterLanguage.Dpl, data, 203);
        var doc = result.Document;
        Assert.Equal(PrinterLanguage.Dpl, doc.Setup.Printer!.Language);
        Assert.Equal(15, doc.Setup.Darkness);
        Assert.Equal(MediaType.Gap, doc.Setup.Media);
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "3");
        Assert.Contains(result.Report.Entries, e => e.Code == "setup.size");

        double height = doc.Setup.HeightMm;
        // Rahmen 1,00 × 0,50 Zoll ab Zeile 0,50 / Spalte 2,00 Zoll – oberste Kante des Inhalts: 1,00 Zoll
        Near(25.4, height);
        var box = Single<RectangleItem>(doc);
        Near(25.4, box.WidthMm);
        Near(12.7, box.HeightMm);
        Near(0.508, box.ThicknessMm);
        Near(50.8, box.X);
        Near(height - 0.5 * 25.4 - 12.7, box.Y);

        var line = Single<LineItem>(doc);
        Near(12.7, line.LengthMm);
        Near(0.508, line.ThicknessMm);
        Near(height - 0.1 * 25.4 - 0.508, line.Y);

        var barcode = Single<BarcodeItem>(doc);
        Assert.Equal(Symbology.Code39, barcode.Symbology);
        Assert.Equal("1234", barcode.Content);
        Assert.Equal(HumanReadablePosition.Below, barcode.HumanReadable);
        Assert.Equal(1, barcode.ModuleWidthDots);
        Assert.Equal(3.0, barcode.Ratio);
        Near(0.4 * 25.4, barcode.HeightMm);
        Assert.Equal(AnchorPoint.BottomLeft, barcode.Anchor);
        Near(height - 0.5 * 25.4, barcode.Y);

        var texts = doc.Items.OfType<TextItem>().ToList();
        Assert.Equal(2, texts.Count);
        Assert.Equal("Hallo", texts[0].Content);
        Near(10 * 25.4 / 72, texts[0].FontHeightMm, 72);
        // Schrift 2: 18 Punkte hoch bei 203 dpi; Zähler aus „NR001“ mit +01
        Near(18 / 8.0, texts[1].FontHeightMm);
        var counter = Assert.Single(doc.Labels[0].Variables.OfType<CounterVariable>());
        Assert.Equal(Template.Placeholder(counter.Name), texts[1].Content);
        Assert.Equal((1L, 1L, 3, "NR"), (counter.Start, counter.Step, counter.Digits, counter.Prefix));
    }

    [Fact]
    public void DPL_Bild_im_Drucker_und_Drehungen()
    {
        var image = new MonoBitmap(16, 8);
        image.Fill(0, 0, 8, 8);
        var data = new List<byte>(Bytes("{STX}IDBLOGO{CR}"));
        data.AddRange(BitmapFormats.Bmp(image, BitmapFormats.DplPixelsPerMeter));
        data.AddRange(Bytes("{STX}L{CR}D11{CR}1Y2200000000000LOGO{CR}2911A1000500050quer{CR}1Y1100001000100FEHLT{CR}E{CR}"));
        var result = Read(PrinterLanguage.Dpl, [.. data], 203);
        var picture = Single<ImageItem>(result.Document);
        Near(32 / 8.0, picture.WidthMm);
        Near(16 / 8.0, picture.HeightMm);
        var text = Single<TextItem>(result.Document);
        Assert.Equal(270, text.Angle);
        Assert.Contains(result.Report.Entries, e => e.Code == "graphic.missing" && e.Arguments[0] == "FEHLT");
        Assert.Contains(result.Report.Entries, e => e.Code == "text.rotated" && e.Outcome == ImportOutcome.Approximated);
        // Das Bild liegt mit seiner linken unteren Ecke auf Zeile 0: unten bündig
        Near(result.Document.Setup.HeightMm, picture.Y + picture.HeightMm);
    }

    [Theory]
    [InlineData("B", Symbology.UpcA)]
    [InlineData("e", Symbology.Code128)]
    [InlineData("F", Symbology.Ean13)]
    [InlineData("O", Symbology.Code93)]
    [InlineData("Q", Symbology.Gs1_128)]
    [InlineData("W1d", Symbology.QrCode)]
    [InlineData("W1c", Symbology.DataMatrix)]
    public void DPL_Barcodearten(string id, Symbology expected)
    {
        var result = Read(PrinterLanguage.Dpl, Bytes("{STX}L{CR}1" + id + "4210000100010DATA12{CR}E{CR}"), 203);
        var barcode = Single<BarcodeItem>(result.Document);
        Assert.Equal(expected, barcode.Symbology);
        Assert.Equal(id.Length == 1 && char.IsLower(id[0]) || id.Length > 1 ? HumanReadablePosition.None : HumanReadablePosition.Below, barcode.HumanReadable);
        Assert.Equal("DATA12", barcode.Content);
    }

    // ================= SBPL =================

    [Fact]
    public void SBPL_Texte_Barcodes_Linien_Rahmen_Bild_Menge_und_Zaehler()
    {
        var data = Bytes("{ESC}A{ESC}A104000800{ESC}#E3{ESC}CS4"
            + "{ESC}H0050{ESC}V0030{ESC}L0202{ESC}XMHALLO {Welt}"
            + "{ESC}H0050{ESC}V0100{ESC}B103100*ABC*"
            + "{ESC}H0050{ESC}V0250{ESC}FW02H0300"
            + "{ESC}H0400{ESC}V0050{ESC}FW0303V0100H0200"
            + "{ESC}H0010{ESC}V0300{ESC}F001+001{ESC}L0101{ESC}M0007"
            + "{ESC}H0600{ESC}V0300{ESC}GH001001FF818181818181FF"
            + "{ESC}H0010{ESC}V0350{ESC}BG03080>GAB>C12"
            + "{ESC}Q2{ESC}Z");
        var result = Read(PrinterLanguage.Sbpl, data, 203);
        var doc = result.Document;
        Assert.Empty(Codes(result, ImportOutcome.Missing));
        Assert.Equal((100.0, 50.0), (doc.Setup.WidthMm, doc.Setup.HeightMm));
        Assert.Equal(4, doc.Setup.SpeedIps);
        Assert.Equal(15, doc.Setup.Darkness);
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "2");

        var texts = doc.Items.OfType<TextItem>().ToList();
        Assert.Equal("HALLO {{Welt}}", texts[0].Content);
        Assert.Equal((6.25, 3.75, 6.0, 6.0), (texts[0].X, texts[0].Y, texts[0].FontHeightMm, texts[0].FontWidthMm!.Value));
        var counter = Assert.Single(doc.Labels[0].Variables.OfType<CounterVariable>());
        Assert.Equal(Template.Placeholder(counter.Name), texts[1].Content);
        Assert.Equal((7L, 1L, 4), (counter.Start, counter.Step, counter.Digits));

        var barcodes = doc.Items.OfType<BarcodeItem>().ToList();
        Assert.Equal((Symbology.Code39, "ABC", 3, 12.5, HumanReadablePosition.None),
            (barcodes[0].Symbology, barcodes[0].Content, barcodes[0].ModuleWidthDots, barcodes[0].HeightMm, barcodes[0].HumanReadable));
        Assert.Equal((Symbology.Code128, "AB12"), (barcodes[1].Symbology, barcodes[1].Content));

        var line = Single<LineItem>(doc);
        Assert.Equal((6.25, 31.25, 37.5, 0.25), (line.X, line.Y, line.LengthMm, line.ThicknessMm));
        var box = Single<RectangleItem>(doc);
        Assert.Equal((50.0, 6.25, 25.0, 12.5, 0.375), (box.X, box.Y, box.WidthMm, box.HeightMm, box.ThicknessMm));
        var image = Single<ImageItem>(doc);
        Assert.Equal((75.0, 37.5, 1.0, 1.0), (image.X, image.Y, image.WidthMm, image.HeightMm));
    }

    [Fact]
    public void SBPL_Einstellungen_in_eigenem_Datenstrom_gelten_fuer_das_folgende_Etikett()
    {
        var data = Bytes("{STX}{ESC}A{ESC}CS6{ESC}Z{ETX}\r\n{STX}{ESC}A{ESC}%1{ESC}H0100{ESC}V0100{ESC}SX{ESC}D303100123456789012{ESC}Q1{ESC}Z{ETX}".Replace("{ETX}", "\u0003", StringComparison.Ordinal));
        Assert.True(new Core.Import.Sbpl.SbplImporter().CanImport("a.prn", data));
        var result = Read(PrinterLanguage.Sbpl, data, 203);
        Assert.Single(result.Document.Labels);
        Assert.Equal(6, result.Document.Setup.SpeedIps);
        Assert.Equal(270, Single<TextItem>(result.Document).Angle);
        var barcode = Single<BarcodeItem>(result.Document);
        Assert.Equal((Symbology.Ean13, 2.0), (barcode.Symbology, barcode.Ratio));
        Assert.Contains(result.Report.Entries, e => e.Code == "setup.size");
    }

    // ================= cab JScript =================

    [Fact]
    public void JScript_Texte_Barcodes_Grafiken_Bild_Schnitt_und_Menge()
    {
        var logo = new MonoBitmap(16, 16);
        logo.Fill(0, 0, 16, 16);
        string bmp = Convert.ToBase64String(BitmapFormats.Bmp(logo, BitmapFormats.PixelsPerMeter(300)));
        string text = "d BMP;LOGO\r\n<BASE64>\r\n" + bmp + "\r\n</BASE64>\r\n"
            + "m m\r\nJ\r\nH 100,5\r\nS l1;0,0,50,53,100\r\n"
            + "T:Titel;10,20,0,5,pt12;Hallo\r\n"
            + "B 10,25,0,EAN13,10,0.33;400638133393\r\n"
            + "B 60,10,0,datamatrix,0.5;ABC\r\n"
            + "G 5,5,0;R:90,40,0.5,0.5\r\n"
            + "G 5,48,0;L:80,0.3\r\n"
            + "G 80,30,0;C:5\r\n"
            + "I 70,35,0;LOGO\r\n"
            + "T 10,45,90,-2,x2,y2;[DATE]\r\n"
            + "C e\r\nA 3\r\n";
        var result = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes(text));
        var doc = result.Document;
        Assert.Equal(300, doc.Setup.Dpi);
        Assert.Contains(result.Report.Entries, e => e.Code == "setup.dpiFile");
        Assert.Equal((100.0, 50.0, MediaType.Gap), (doc.Setup.WidthMm, doc.Setup.HeightMm, doc.Setup.Media));
        Assert.Equal((4, 19), (doc.Setup.SpeedIps, doc.Setup.Darkness));
        Assert.Equal((CutMode.EndOfJob, PrintMode.Cutter), (doc.Setup.Cutter!.Mode, doc.Setup.PrintMode));
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "3");

        var texts = doc.Items.OfType<TextItem>().ToList();
        Assert.Equal(("Titel", "Hallo", true), (texts[0].Name, texts[0].Content, texts[0].Bold));
        Assert.Equal(12 * 25.4 / 72, texts[0].FontHeightMm, 6);
        Assert.Equal(20 - 0.8 * texts[0].FontHeightMm, texts[0].Y, 6);
        Assert.Equal(("[DATE]", 90.0), (texts[1].Content, texts[1].Angle));
        Assert.Contains(result.Report.Entries, e => e.Code == "text.functions");
        Assert.Equal(32 * 25.4 / 300, texts[1].FontHeightMm, 6);

        var barcodes = doc.Items.OfType<BarcodeItem>().ToList();
        Assert.Equal((Symbology.Ean13, "400638133393", 4, 10.0, HumanReadablePosition.Below),
            (barcodes[0].Symbology, barcodes[0].Content, barcodes[0].ModuleWidthDots, barcodes[0].HeightMm, barcodes[0].HumanReadable));
        Assert.Equal((Symbology.DataMatrix, 6, HumanReadablePosition.None), (barcodes[1].Symbology, barcodes[1].ModuleWidthDots, barcodes[1].HumanReadable));

        var rectangle = Single<RectangleItem>(doc);
        Assert.Equal((5.0, 5.0, 90.0, 40.0, 0.5), (rectangle.X, rectangle.Y, rectangle.WidthMm, rectangle.HeightMm, rectangle.ThicknessMm));
        var line = Single<LineItem>(doc);
        Assert.Equal((5.0, 80.0, 0.3), (line.X, line.LengthMm, line.ThicknessMm));
        Assert.Equal(47.85, line.Y, 6);
        var circle = Single<EllipseItem>(doc);
        Assert.Equal((75.0, 25.0, 10.0, true), (circle.X, circle.Y, circle.WidthMm, circle.Filled));
        var image = Single<ImageItem>(doc);
        Assert.Equal((70.0, 35.0), (image.X, image.Y));
        Assert.Equal(16 * 25.4 / 300, image.WidthMm, 6);
    }

    [Fact]
    public void JScript_in_Zoll_mit_Optionen()
    {
        var text = "m i\r\nJ Etikett\r\nS e;0,0,1,1,2\r\nO R,M\r\nP\r\nG 0.1,0.1,0;R:1,0.5\r\nW 1,1,0;x\r\nA\r\n";
        var result = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes(text), 203);
        var doc = result.Document;
        Assert.Equal(50.8, doc.Setup.WidthMm, 6);
        Assert.Equal(25.4, doc.Setup.HeightMm, 6);
        Assert.Equal((MediaType.Continuous, true, PrintMode.PeelOff), (doc.Setup.Media, doc.Setup.Rotate180, doc.Setup.PrintMode));
        var rectangle = Single<RectangleItem>(doc);
        Assert.Equal(2.54, rectangle.X, 6);
        Assert.Equal(25.4, rectangle.WidthMm, 6);
        Assert.Equal(12.7, rectangle.HeightMm, 6);
        Assert.True(rectangle.Filled);
        Assert.Contains(result.Report.Entries, e => e.Code == "printer" && e.Arguments[0] == "O M");
        Assert.Contains(result.Report.Entries, e => e.Code == "unknown" && e.Outcome == ImportOutcome.Missing);
    }
}
