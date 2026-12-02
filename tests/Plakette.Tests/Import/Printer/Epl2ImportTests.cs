// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;

namespace Plakette.Tests.Import.Printer;

/// <summary>Spezifikation §7 C18a: EPL2-Befehle von Hand (Texte, Barcodes, Linien, Grafik, Variablen, Zähler, Formulare).</summary>
public sealed class Epl2ImportTests
{
    private static double Mm(int dots, int dpi = 203) => Units.ToMm(dots, dpi);

    [Fact]
    public void Texte_mit_Schriftzelle_Drehung_und_Umkehrung()
    {
        var result = ImportAs(PrinterLanguage.Epl2, "\nN\nq400\nQ200,24\nA10,20,0,3,1,1,N,\"Hallo\"\nA100,100,1,2,1,1,R,\"Dreh\"\nP1\n");
        var texts = result.Document.Items.OfType<TextItem>().ToList();
        Assert.Equal(2, texts.Count);
        Assert.Equal("Hallo", texts[0].Content);
        Assert.Equal(Mm(10), texts[0].X, 6);
        Assert.Equal(Mm(20), texts[0].Y, 6);
        // Schrift 3 bei 203 dpi: Zelle 12 × 20 Punkte
        Assert.Equal(Mm(20), texts[0].FontHeightMm, 6);
        Assert.Equal(TextFont.Printer, texts[0].Font);
        Assert.Equal(90, texts[1].Angle);
        Assert.True(texts[1].Inverted);
        // Um den Anfangspunkt im Uhrzeigersinn gedreht: links davon um die Zellhöhe (16 Punkte, Schrift 2)
        Assert.InRange(texts[1].X, Mm(100 - 18), Mm(100 - 14));
        Assert.Equal(Mm(100), texts[1].Y, 6);
        Assert.Contains(result.Report.Entries, e => e.Code == "text.font" && e.Outcome == ImportOutcome.Approximated);
        Assert.Equal(50, result.Document.Setup.WidthMm, 6);
        Assert.Equal(25, result.Document.Setup.HeightMm, 6);
        Assert.Equal(MediaType.Gap, result.Document.Setup.Media);
    }

    [Fact]
    public void Breite_der_Zeichen_folgt_der_Zelle()
    {
        var result = ImportAs(PrinterLanguage.Epl2, "N\nq400\nQ200,24\nA0,0,0,4,1,1,N,\"ABCDEFGHIJ\"\nP1\n");
        var text = Assert.IsType<TextItem>(Assert.Single(result.Document.Items));
        using var drawing = Core.Rendering.LabelLayout.Prepare(text, text.Content, 203);
        // Schrift 4: 14 Punkte je Zeichen → 140 Punkte für zehn Zeichen
        Assert.InRange(drawing.Width, 136, 144);
    }

    [Fact]
    public void Barcodes_1D_und_2D()
    {
        var result = ImportAs(PrinterLanguage.Epl2,
            "N\nq400\nQ300,24\nB10,10,0,1,2,6,50,B,\"12345\"\nB10,100,0,3C,2,5,40,N,\"ABC\"\nb10,200,Q,s4,eH,\"https://example.org\"\nB10,250,0,2G,2,4,30,N,\"1\"\nP1\n");
        var codes = result.Document.Items.OfType<BarcodeItem>().ToList();
        Assert.Equal(3, codes.Count);
        Assert.Equal((Symbology.Code128, 2, HumanReadablePosition.Below), (codes[0].Symbology, codes[0].ModuleWidthDots, codes[0].HumanReadable));
        Assert.Equal(Mm(50), codes[0].HeightMm, 6);
        Assert.Equal((Symbology.Code39, true, 2.5, HumanReadablePosition.None), (codes[1].Symbology, codes[1].CheckDigit, codes[1].Ratio, codes[1].HumanReadable));
        Assert.Equal((Symbology.QrCode, 4, QrErrorCorrection.H, "https://example.org"), (codes[2].Symbology, codes[2].ModuleWidthDots, codes[2].QrErrorCorrection, codes[2].Content));
        Assert.Contains(result.Report.Entries, e => e.Code == "barcode.unsupported" && e.Outcome == ImportOutcome.Missing);
    }

    [Fact]
    public void Linien_Rahmen_Schraege_Loeschen_und_XOR()
    {
        var result = ImportAs(PrinterLanguage.Epl2, "N\nq400\nQ300,24\nLO10,10,200,4\nLW10,20,200,4\nLE10,30,50,50\nX10,100,3,110,200\nLS10,220,3,60,270\nP1\n");
        var items = result.Document.Items;
        var line = Assert.IsType<LineItem>(items[0]);
        Assert.Equal((Mm(200), Mm(4), LineStyle.Solid), (line.LengthMm, line.ThicknessMm, line.Style));
        Assert.Equal(LineStyle.Erase, Assert.IsType<LineItem>(items[1]).Style);
        Assert.IsType<InverseItem>(items[2]);
        var box = Assert.IsType<RectangleItem>(items[3]);
        Assert.Equal((Mm(100), Mm(100), Mm(3)), (box.WidthMm, box.HeightMm, box.ThicknessMm));
        Assert.Equal(45, Assert.IsType<LineItem>(items[4]).Angle, 6);
    }

    [Fact]
    public void Grafik_binaer_mit_Bit_0_schwarz()
    {
        byte[] data = [.. "N\nq80\nQ40,24\nGW0,0,2,2,"u8, 0x00, 0xFF, 0xFF, 0x00, .. "\nP1\n"u8];
        var result = ImportAs(PrinterLanguage.Epl2, data);
        Assert.IsType<ImageItem>(Assert.Single(result.Document.Items));
        var raster = ZplImportSupport.Raster(result.Document);
        Assert.True(raster[0, 0] && raster[0, 7] && !raster[0, 8] && !raster[1, 0] && raster[1, 8]);
    }

    [Fact]
    public void Formular_mit_Variablen_Zaehler_und_Werten()
    {
        var result = ImportAs(PrinterLanguage.Epl2,
            "FK\"ADR\"\nFS\"ADR\"\nV00,20,N,\"Name\"\nC0,4,L,+1,\"Start\"\nN\nq400\nQ200,24\nA10,10,0,3,1,1,N,\"Name: \"V00\nA10,50,0,3,1,1,N,C0\nP1\nFE\nFR\"ADR\"\n?\nMuster\n0010\nP2\n");
        var label = Assert.Single(result.Document.Labels);
        Assert.Equal("ADR", label.Name);
        var name = Assert.IsType<PromptVariable>(label.Variables.Single(v => v.Name == "V00"));
        Assert.Equal(("Name", "Muster"), (name.Prompt, name.DefaultValue));
        var counter = Assert.IsType<CounterVariable>(label.Variables.Single(v => v.Name == "C0"));
        Assert.Equal((10L, 1L, 4), (counter.Start, counter.Step, counter.Digits));
        var texts = label.MainPage.Items.OfType<TextItem>().ToList();
        Assert.Equal(["Name: {V00}", "{C0}"], texts.Select(t => t.Content));
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "2");
        Assert.Contains(result.Report.Entries, e => e.Code == "form.values");
    }

    [Fact]
    public void Nie_abgerufenes_Formular_wird_ein_Etikett()
    {
        var result = ImportAs(PrinterLanguage.Epl2, "FS\"LEER\"\nV00,5,N,\"Wert\"\nN\nq200\nQ100,24\nA0,0,0,2,1,1,N,V00\nP1\nFE\n");
        var label = Assert.Single(result.Document.Labels);
        Assert.Equal("LEER", label.Name);
        Assert.Single(label.Variables);
        Assert.Contains(result.Report.Entries, e => e.Code == "form.stored" && e.Outcome == ImportOutcome.Approximated);
    }

    [Fact]
    public void Mehrere_Etiketten_und_Auswahl()
    {
        const string data = "N\nq200\nQ100,24\nA0,0,0,2,1,1,N,\"Eins\"\nP1\nN\nA0,0,0,2,1,1,N,\"Zwei\"\nP1\n";
        Assert.Equal(2, ImportAs(PrinterLanguage.Epl2, data).Document.Labels.Count);
        var second = ImportAs(PrinterLanguage.Epl2, data, label: "2").Document;
        Assert.Equal("Zwei", Assert.IsType<TextItem>(Assert.Single(second.Items)).Content);
        Assert.Throws<LabelImportException>(() => ImportAs(PrinterLanguage.Epl2, data, label: "3"));
    }

    [Fact]
    public void Zeichensatz_aus_I8_und_Standard_437()
    {
        var windows = ImportAs(PrinterLanguage.Epl2, "I8,A,049\nN\nq200\nQ100,24\nA0,0,0,2,1,1,N,\"ä\"\nP1\n");
        Assert.Equal("ä", Assert.IsType<TextItem>(Assert.Single(windows.Document.Items)).Content);
        var dos = ImportAs(PrinterLanguage.Epl2, "N\nq200\nQ100,24\nA0,0,0,2,1,1,N,\"\u0084\"\nP1\n");
        Assert.Equal("ä", Assert.IsType<TextItem>(Assert.Single(dos.Document.Items)).Content);
        Assert.Contains(dos.Report.Entries, e => e.Code == "encoding" && e.Outcome == ImportOutcome.Approximated);
    }

    [Fact]
    public void Unbekanntes_ohne_Etikett_und_Aufloesung()
    {
        var result = ImportAs(PrinterLanguage.Epl2, "N\nq200\nQ100,24\nWAS DENN\nA0,0,0,2,1,1,N,\"x\"\nP1\n", dpi: null);
        Assert.Contains(result.Report.Entries, e => e.Code == "unknown" && e.Outcome == ImportOutcome.Missing);
        Assert.Contains(result.Report.Entries, e => e.Code == "setup.dpi" && e.Outcome == ImportOutcome.Approximated);
        Assert.Equal(203, result.Document.Setup.Dpi);
        Assert.Throws<LabelImportException>(() => ImportAs(PrinterLanguage.Epl2, "N\nq200\nQ100,24\nA0,0,0,2,1,1,N,\"x\"\n"));
    }
}
