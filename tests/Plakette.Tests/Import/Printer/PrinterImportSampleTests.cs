// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;

namespace Plakette.Tests.Import.Printer;

/// <summary>
/// Spezifikation §7 C18 (Round-Trip, Teil Inhalte): Die Erzeuger von EPL2, CPCL und TSPL schreiben nur Balken und Grafiken.
/// Texte, Barcodearten, Variablen und Zähler prüfen deshalb selbst geschriebene Beispieldateien (nur nach den Handbüchern,
/// <c>Fixtures/beispiel.*</c>): Inhalt, Barcodeart, Lage (±1 Punkt) und Größen.
/// </summary>
public sealed class PrinterImportSampleTests
{
    private static double Mm(int dots) => Units.ToMm(dots, 203);

    private static ImportResult Sample(PrinterLanguage language, string extension) =>
        ImportAs(language, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Import", "Printer", "Fixtures", "beispiel" + extension)));

    /// <summary>Lage auf ±1 Punkt genau.</summary>
    private static void At(LabelItem item, int x, int y)
    {
        Assert.True(Math.Abs(item.X - Mm(x)) <= Mm(1) + 1e-9, $"X {item.X} statt {Mm(x)}");
        Assert.True(Math.Abs(item.Y - Mm(y)) <= Mm(1) + 1e-9, $"Y {item.Y} statt {Mm(y)}");
    }

    private static TextItem Text(LabelDocument doc, string content) => doc.Items.OfType<TextItem>().Single(t => t.Content == content);

    private static BarcodeItem Code(LabelDocument doc, Symbology symbology) => doc.Items.OfType<BarcodeItem>().Single(b => b.Symbology == symbology);

    private static void Common(ImportResult result, PrinterLanguage language)
    {
        var doc = result.Document;
        Assert.Single(doc.Labels);
        Assert.Equal((50.0, 30.0, MediaType.Gap, language), (doc.Setup.WidthMm, doc.Setup.HeightMm, doc.Setup.Media, doc.Setup.Printer!.Language));
        Assert.Empty(Entries(result.Report, ImportOutcome.Missing));
        Assert.All(result.Report.Entries, e => Assert.Contains(e.Code, KnownCodes(For(language))));
    }

    [Fact]
    public void EPL2_Beispiel()
    {
        var result = Sample(PrinterLanguage.Epl2, ".epl");
        Common(result, PrinterLanguage.Epl2);
        var doc = result.Document;
        var title = Text(doc, "Plakette");
        At(title, 20, 10);
        // Schrift 3: Zelle 12 × 20 Punkte
        Assert.Equal(Mm(20), title.FontHeightMm, 6);
        var variable = Text(doc, "{V00}");
        At(variable, 20, 40);
        Assert.Equal(Mm(48), variable.FontHeightMm, 6);
        var turned = Text(doc, "Drehung");
        Assert.Equal(90, turned.Angle);
        Assert.True(Math.Abs(turned.Y - Mm(20)) <= Mm(1));
        At(Text(doc, "Nr. {C0}"), 20, 220);
        var code128 = Code(doc, Symbology.Code128);
        At(code128, 20, 100);
        Assert.Equal(("ABC-123", 2, Mm(60), HumanReadablePosition.Below), (code128.Content, code128.ModuleWidthDots, code128.HeightMm, code128.HumanReadable));
        var ean = Code(doc, Symbology.Ean13);
        At(ean, 20, 180);
        Assert.Equal(("400638133393", Mm(40), HumanReadablePosition.None), (ean.Content, ean.HeightMm, ean.HumanReadable));
        var qr = Code(doc, Symbology.QrCode);
        At(qr, 250, 100);
        Assert.Equal(("https://example.com", 4, QrErrorCorrection.M), (qr.Content, qr.ModuleWidthDots, qr.QrErrorCorrection));
        var matrix = Code(doc, Symbology.DataMatrix);
        At(matrix, 330, 100);
        Assert.Equal(("DM-Inhalt", 5), (matrix.Content, matrix.ModuleWidthDots));
        var line = doc.Items.OfType<LineItem>().Single();
        At(line, 10, 5);
        Assert.Equal((Mm(380), Mm(2)), (line.LengthMm, line.ThicknessMm));
        var box = doc.Items.OfType<RectangleItem>().Single();
        At(box, 5, 2);
        Assert.Equal((Mm(390), Mm(233), Mm(3)), (box.WidthMm, box.HeightMm, box.ThicknessMm));
        var variables = doc.PrimaryLabel.Variables;
        Assert.Equal("Artikel", Assert.IsType<PromptVariable>(variables.Single(v => v.Name == "V00")).Prompt);
        Assert.Equal(1, Assert.IsType<CounterVariable>(variables.Single(v => v.Name == "C0")).Step);
    }

    [Fact]
    public void CPCL_Beispiel()
    {
        var result = Sample(PrinterLanguage.Cpcl, ".cpcl");
        Common(result, PrinterLanguage.Cpcl);
        var doc = result.Document;
        var title = Text(doc, "Plakette");
        At(title, 20, 10);
        // Schrift 4, Größe 0: 47 Punkte
        Assert.Equal(Mm(47), title.FontHeightMm, 6);
        var number = Text(doc, "Nr. {COUNT1}");
        At(number, 20, 70);
        Assert.Equal(Mm(24), number.FontHeightMm, 6);
        var counter = Assert.IsType<CounterVariable>(Assert.Single(doc.PrimaryLabel.Variables));
        Assert.Equal((1L, 1L, 4), (counter.Start, counter.Step, counter.Digits));
        var turned = Text(doc, "Drehung");
        Assert.Equal(270, turned.Angle);
        Assert.True(Math.Abs(turned.X - Mm(380)) <= Mm(1));
        var code128 = Code(doc, Symbology.Code128);
        At(code128, 20, 100);
        Assert.Equal(("ABC-123", 2, 2.0, Mm(60)), (code128.Content, code128.ModuleWidthDots, code128.Ratio, code128.HeightMm));
        var ean = Code(doc, Symbology.Ean13);
        At(ean, 20, 180);
        Assert.Equal(("400638133393", Mm(40)), (ean.Content, ean.HeightMm));
        var qr = Code(doc, Symbology.QrCode);
        At(qr, 250, 100);
        Assert.Equal(("https://example.com", 4, QrErrorCorrection.M), (qr.Content, qr.ModuleWidthDots, qr.QrErrorCorrection));
        // 6.17: Dicke Wert + 1, Endpunkt gehört dazu; 6.5: x1 gehört dazu, in Y einen Punkt höher
        var line = doc.Items.OfType<LineItem>().Single();
        At(line, 10, 5);
        Assert.Equal((Mm(381), Mm(3)), (line.LengthMm, line.ThicknessMm));
        var box = doc.Items.OfType<RectangleItem>().Single();
        At(box, 5, 1);
        Assert.Equal((Mm(391), Mm(234), Mm(3)), (box.WidthMm, box.HeightMm, box.ThicknessMm));
    }

    [Fact]
    public void TSPL_Beispiel()
    {
        var result = Sample(PrinterLanguage.Tspl, ".tspl");
        Common(result, PrinterLanguage.Tspl);
        var doc = result.Document;
        var title = Text(doc, "Plakette");
        At(title, 20, 10);
        // Schrift 3: Zelle 16 × 24 Punkte; Schrift 4 doppelt: 64 Punkte
        Assert.Equal(Mm(24), title.FontHeightMm, 6);
        var umlaut = Text(doc, "Größe");
        At(umlaut, 20, 40);
        Assert.Equal(Mm(64), umlaut.FontHeightMm, 6);
        Assert.Equal(90, Text(doc, "Drehung").Angle);
        At(Text(doc, "Nr. {Counter1}"), 20, 210);
        var counter = Assert.IsType<CounterVariable>(Assert.Single(doc.PrimaryLabel.Variables));
        Assert.Equal((1L, 1L, 4), (counter.Start, counter.Step, counter.Digits));
        var code128 = Code(doc, Symbology.Code128);
        At(code128, 20, 100);
        Assert.Equal(("ABC-123", 2, Mm(60), HumanReadablePosition.Below), (code128.Content, code128.ModuleWidthDots, code128.HeightMm, code128.HumanReadable));
        var ean = Code(doc, Symbology.Ean13);
        At(ean, 20, 170);
        Assert.Equal(("400638133393", Mm(30), HumanReadablePosition.None), (ean.Content, ean.HeightMm, ean.HumanReadable));
        var qr = Code(doc, Symbology.QrCode);
        At(qr, 250, 100);
        Assert.Equal(("https://example.com", 4, QrErrorCorrection.M), (qr.Content, qr.ModuleWidthDots, qr.QrErrorCorrection));
        var matrix = Code(doc, Symbology.DataMatrix);
        At(matrix, 330, 100);
        Assert.Equal(("DM-Inhalt", 5), (matrix.Content, matrix.ModuleWidthDots));
        var line = doc.Items.OfType<LineItem>().Single();
        At(line, 10, 5);
        Assert.Equal((Mm(380), Mm(2)), (line.LengthMm, line.ThicknessMm));
        var box = doc.Items.OfType<RectangleItem>().Single();
        At(box, 5, 2);
        Assert.Equal((Mm(390), Mm(233), Mm(3)), (box.WidthMm, box.HeightMm, box.ThicknessMm));
    }

    [Theory]
    [InlineData(PrinterLanguage.Epl2, ".epl")]
    [InlineData(PrinterLanguage.Cpcl, ".cpcl")]
    [InlineData(PrinterLanguage.Tspl, ".tspl")]
    public void Beispiele_werden_am_Inhalt_erkannt(PrinterLanguage language, string extension)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Import", "Printer", "Fixtures", "beispiel" + extension));
        foreach (var other in new[] { PrinterLanguage.Epl2, PrinterLanguage.Cpcl, PrinterLanguage.Tspl })
            Assert.Equal(other == language, For(other).CanImport("beispiel.prn", bytes));
        Assert.False(new Core.Import.Zpl.ZplImporter().CanImport("beispiel.prn", bytes));
    }
}
