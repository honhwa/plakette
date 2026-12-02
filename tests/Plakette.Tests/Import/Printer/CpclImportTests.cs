// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;

namespace Plakette.Tests.Import.Printer;

/// <summary>Spezifikation §7 C18a: CPCL-Befehle von Hand (Sitzung, Texte, Barcodes, Linien, Einheiten, COUNT).</summary>
public sealed class CpclImportTests
{
    private static double Mm(int dots, int dpi = 203) => Units.ToMm(dots, dpi);

    [Fact]
    public void Sitzung_mit_Texten_Barcodes_und_Linien()
    {
        var result = ImportAs(PrinterLanguage.Cpcl,
            "! 0 200 200 240 2\r\nPAGE-WIDTH 400\r\nTEXT 4 0 30 40 Hallo Welt\r\nT90 7 0 100 200 Dreh\r\nBARCODE 128 1 1 50 10 100 ABC123\r\n"
            + "VB 39 2 2 40 300 200 XYZ\r\nBOX 10 10 109 110 2\r\nLINE 10 150 209 150 1\r\nIL 0 0 50 0 9\r\nPRINT\r\n");
        var doc = result.Document;
        Assert.Equal((Mm(400), Mm(240)), (doc.Setup.WidthMm, doc.Setup.HeightMm));
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "2");
        var texts = doc.Items.OfType<TextItem>().ToList();
        Assert.Equal(["Hallo Welt", "Dreh"], texts.Select(t => t.Content));
        // Schrift 4, Größe 0: 47 Punkte hoch
        Assert.Equal(Mm(47), texts[0].FontHeightMm, 6);
        Assert.Equal((Mm(30), Mm(40)), (texts[0].X, texts[0].Y));
        // T90 dreht gegen den Uhrzeigersinn: 270° im Uhrzeigersinn, der Text liegt über dem Anfangspunkt
        Assert.Equal(270, texts[1].Angle);
        Assert.Equal(Mm(100), texts[1].X, 6);
        Assert.True(texts[1].Y < Mm(200));
        var codes = doc.Items.OfType<BarcodeItem>().ToList();
        Assert.Equal((Symbology.Code128, 1), (codes[0].Symbology, codes[0].ModuleWidthDots));
        Assert.Equal((Symbology.Code39, 2.5, 270.0), (codes[1].Symbology, codes[1].Ratio, codes[1].Angle));
        var box = doc.Items.OfType<RectangleItem>().Single();
        // 6.5: x1 gehört dazu, in Y einen Punkt höher
        Assert.Equal((Mm(10), Mm(9), Mm(100), Mm(101), Mm(2)), (box.X, box.Y, box.WidthMm, box.HeightMm, box.ThicknessMm));
        var line = doc.Items.OfType<LineItem>().Single();
        Assert.Equal((Mm(200), Mm(2)), (line.LengthMm, line.ThicknessMm));
        var inverse = doc.Items.OfType<InverseItem>().Single();
        Assert.Equal((Mm(51), Mm(10)), (inverse.WidthMm, inverse.HeightMm));
        Assert.Empty(Entries(result.Report, ImportOutcome.Missing));
    }

    [Fact]
    public void QR_und_PDF417_mit_Datenzeilen()
    {
        var result = ImportAs(PrinterLanguage.Cpcl,
            "! 0 200 200 300 1\r\nB QR 10 10 M 2 U 5\r\nHA,Hallo QR\r\nENDQR\r\nB PDF-417 10 150 XD 3 YD 9 C 3 S 2\r\nPDF Daten\r\nENDPDF\r\nPRINT\r\n");
        var codes = result.Document.Items.OfType<BarcodeItem>().ToList();
        Assert.Equal((Symbology.QrCode, "Hallo QR", 5, QrErrorCorrection.H), (codes[0].Symbology, codes[0].Content, codes[0].ModuleWidthDots, codes[0].QrErrorCorrection));
        Assert.Equal((Symbology.Pdf417, "PDF Daten", 3, 3), (codes[1].Symbology, codes[1].Content, codes[1].ModuleWidthDots, codes[1].Pdf417Columns));
    }

    [Fact]
    public void COUNT_macht_einen_Zaehler()
    {
        var result = ImportAs(PrinterLanguage.Cpcl, "! 0 200 200 100 3\r\nTEXT 4 0 10 10 Nr 0042\r\nCOUNT 1\r\nPRINT\r\n");
        var text = Assert.IsType<TextItem>(Assert.Single(result.Document.Items));
        Assert.Equal("Nr {COUNT1}", text.Content);
        var counter = Assert.IsType<CounterVariable>(Assert.Single(result.Document.PrimaryLabel.Variables));
        Assert.Equal((42L, 1L, 4), (counter.Start, counter.Step, counter.Digits));
    }

    [Fact]
    public void Einheiten_halbe_Aufloesung_und_Ausrichtung()
    {
        var mm = ImportAs(PrinterLanguage.Cpcl, "! 0 200 200 160 1\r\nIN-MILLIMETERS\r\nLINE 0 10 10 10 0\r\nPRINT\r\n");
        var line = Assert.IsType<LineItem>(Assert.Single(mm.Document.Items));
        Assert.Equal(Mm(81), line.LengthMm, 6);
        var half = ImportAs(PrinterLanguage.Cpcl, "! 0 100 100 50 1\r\nLINE 0 10 49 10 0\r\nPRINT\r\n");
        Assert.Equal(Mm(100), Assert.IsType<LineItem>(Assert.Single(half.Document.Items)).LengthMm, 6);
        Assert.Equal(Mm(100), half.Document.Setup.HeightMm, 6);
        var center = ImportAs(PrinterLanguage.Cpcl, "! 0 200 200 100 1\r\nPW 400\r\nCENTER\r\nTEXT 4 0 0 10 AB\r\nPRINT\r\n");
        var text = Assert.IsType<TextItem>(Assert.Single(center.Document.Items));
        using var drawing = Core.Rendering.LabelLayout.Prepare(text, text.Content, 203);
        Assert.InRange(Units.ToDots(text.X, 203), (400 - drawing.Width) / 2 - 1, (400 - drawing.Width) / 2 + 1);
    }

    [Fact]
    public void Ausserhalb_der_Sitzung_und_ohne_PRINT()
    {
        var result = ImportAs(PrinterLanguage.Cpcl, "TEXT 4 0 0 0 vorher\r\n! U1 SETVAR \"device.languages\" \"zpl\"\r\n! 0 200 200 100 1\r\nTEXT 4 0 0 0 drin\r\n");
        Assert.Contains(result.Report.Entries, e => e.Code == "outsideSession" && e.Outcome == ImportOutcome.Missing);
        Assert.Contains(result.Report.Entries, e => e.Code == "utility");
        Assert.Contains(result.Report.Entries, e => e.Code == "session.unterminated");
        Assert.Equal("drin", Assert.IsType<TextItem>(Assert.Single(result.Document.Items)).Content);
    }
}
