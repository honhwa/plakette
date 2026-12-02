// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Cpcl;
using Plakette.Core.Import.Epl2;
using Plakette.Core.Import.Printer;
using Plakette.Core.Import.Tspl;
using Plakette.Core.Model;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;

namespace Plakette.Tests.Import.Printer;

/// <summary>
/// Spezifikation §7 C18a, Prüfrunde 1: Kennungen im Bericht, manueller QR-Modus (CPCL, TSPL), ISO-Zeichensätze und
/// <c>DOWNLOAD</c> mit Speicherort (TSPL), Schriften laden (EPL2 <c>ES</c>), halbe Auflösung mit physischen Einheiten (CPCL),
/// Überlauf bei extremen Werten, Grenzen je Feld, Bindung an die Sprache und Erkennung von EPL2.
/// </summary>
public sealed class PrinterImportEdgeTests
{
    private static double Mm(int dots) => Units.ToMm(dots, 203);

    public static TheoryData<PrinterLanguage, string> Files() => new()
    {
        { PrinterLanguage.Epl2, "N\nq400\nQ240,24\nA10,10,0,3,1,1,N,\"Eins\"\nB10,60,0,1,2,6,40,N,\"123\"\nLO0,0,100,4\nP1\nA10,120,0,3,1,1,N,\"Zwei\"\nP1\nN\nA0,0,0,1,1,1,N,\"nie\"\n" },
        { PrinterLanguage.Epl2, "FS\"F\"\nV00,5,N,\"Wert\"\nA10,10,0,3,1,1,N,V00\nFE\nFR\"F\"\n?\nABC\nP1\nFR\"F\"\n?\nDEF\nP1\n" },
        { PrinterLanguage.Cpcl, "! 0 200 200 240 1\r\nTEXT 4 0 10 10 Eins\r\nBARCODE 128 1 1 50 10 100 123\r\nLINE 0 0 100 0 2\r\nPRINT\r\n! 0 200 200 240 1\r\nTEXT 4 0 10 10 Zwei\r\nPRINT\r\n" },
        { PrinterLanguage.Tspl, "SIZE 50 mm,30 mm\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"Eins\"\r\nBAR 0,0,100,4\r\nPRINT 1\r\nTEXT 10,60,\"3\",0,1,1,\"Zwei\"\r\nPRINT 1\r\nTEXT 10,100,\"3\",0,1,1,\"nie\"\r\n" },
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void Jede_Kennung_im_Bericht_steht_im_Dokument(PrinterLanguage language, string text)
    {
        var result = ImportAs(language, text);
        var ids = result.Document.Labels.SelectMany(l => l.Pages).SelectMany(p => p.Items).SelectMany(ItemTree.SelfAndDescendants)
            .Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var reported = result.Report.Entries.Where(e => e.ItemId is not null).Select(e => e.ItemId!).ToList();
        Assert.NotEmpty(reported);
        Assert.All(reported, id => Assert.Contains(id, ids));
        // Nie gedruckte Objekte haben keine Kennung im Bericht
        Assert.All(result.Report.Entries.Where(e => e.Code == "text" && e.Arguments[0] == "nie"), e => Assert.Null(e.ItemId));
    }

    [Theory]
    [InlineData("MA,Hello, World", QrErrorCorrection.M, "Hello, World", false)]
    [InlineData("M0A,Hello", QrErrorCorrection.M, "Hello", false)]
    [InlineData("LM,N123456789,AABCDEF", QrErrorCorrection.L, "123456789ABCDEF", false)]
    [InlineData("H8M,B0005a,b,cN42", QrErrorCorrection.H, "a,b,c42", false)]
    [InlineData("QM,N12,X?", QrErrorCorrection.Q, "12X?", true)]
    public void CPCL_QR_Datenzeile(string data, QrErrorCorrection level, string content, bool approximated)
    {
        var parsed = CpclInterpreter.QrData(data);
        Assert.NotNull(parsed);
        Assert.Equal((level, content, approximated), (parsed.Value.Level, parsed.Value.Data, parsed.Value.Approximated));
        var result = ImportAs(PrinterLanguage.Cpcl, "! 0 200 200 300 1\r\nB QR 10 10 M 2 U 4\r\n" + data + "\r\nENDQR\r\nPRINT\r\n");
        Assert.Equal(content, result.Document.Items.OfType<BarcodeItem>().Single().Content);
        Assert.Equal(approximated, result.Report.Entries.Any(e => e.Code == "barcode.approximated"));
    }

    [Theory]
    [InlineData("AHELLO!N12345", "HELLO12345", false)]
    [InlineData("N123!AABC!B0003a!b!N9", "123ABCa!b9", false)]
    [InlineData("B0012Product name", "Product name", false)]
    [InlineData("XYZ", "XYZ", true)]
    public void TSPL_QR_manueller_Modus(string data, string content, bool approximated)
    {
        var result = ImportAs(PrinterLanguage.Tspl, "SIZE 50 mm,30 mm\r\nCLS\r\nQRCODE 10,10,L,4,M,0,M2,S7,\"" + data + "\"\r\nPRINT 1\r\n");
        Assert.Equal(content, result.Document.Items.OfType<BarcodeItem>().Single().Content);
        Assert.Equal(approximated, result.Report.Entries.Any(e => e.Code == "barcode.approximated"));
    }

    [Theory]
    [InlineData("8859-1", 1252)]
    [InlineData("8859-2", 28592)]
    [InlineData("1250", 1250)]
    public void TSPL_ISO_Zeichensaetze(string name, int sourcePage)
    {
        var bytes = Encoding.Latin1.GetBytes("SIZE 50 mm,30 mm\r\nCODEPAGE " + name + "\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"")
            .Concat(CodePagesEncodingProvider.Instance.GetEncoding(sourcePage)?.GetBytes("Größe") ?? Encoding.Latin1.GetBytes("Größe"))
            .Concat(Encoding.Latin1.GetBytes("\"\r\nPRINT 1\r\n")).ToArray();
        var result = ImportAs(PrinterLanguage.Tspl, bytes);
        Assert.Equal("Größe", result.Document.Items.OfType<TextItem>().Single().Content);
        Assert.DoesNotContain(result.Report.Entries, e => e.Code == "encoding");
    }

    [Theory]
    [InlineData("DOWNLOAD F,\"LOGO.BMP\",12,")]
    [InlineData("DOWNLOAD E,\"A,B.BIN\",12,")]
    [InlineData("DOWNLOAD \"LOGO.BMP\",12,")]
    public void TSPL_DOWNLOAD_mit_und_ohne_Speicherort(string head)
    {
        // Zwölf Binärbytes mit Zeilenenden und Zeichen, die wie Befehle aussehen
        var data = Encoding.Latin1.GetBytes("\r\nBAR 0,0\nX\r");
        var bytes = Encoding.Latin1.GetBytes("SIZE 50 mm,30 mm\r\n" + head).Concat(data)
            .Concat(Encoding.Latin1.GetBytes("\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"x\"\r\nPRINT 1\r\n")).ToArray();
        var result = ImportAs(PrinterLanguage.Tspl, bytes);
        var file = Assert.Single(result.Report.Entries, e => e.Code == "file");
        Assert.Contains(file.Arguments[0], new[] { "LOGO.BMP", "A,B.BIN" });
        Assert.DoesNotContain(result.Report.Entries, e => e.Code is "unknown" or "syntax" or "expression");
        Assert.IsType<TextItem>(Assert.Single(result.Document.Items));
    }

    [Fact]
    public void EPL2_ES_ueberspringt_die_Schriftdaten()
    {
        // ES"a": 2 Zeichen, Drehung 0, Höhe 3 Punkte; je Zeichen Stelle, Abstand, Breite 10 Punkte (2 Bytes je Zeile) und 6 Bytes
        var font = new List<byte>();
        font.AddRange(Encoding.Latin1.GetBytes("ES\"a\""));
        font.AddRange([2, 0, 3]);
        font.AddRange([0x41, 12, 10, 0x0A, 0x50, 0x31, 0x0D, 0x41, 0x2C]);
        font.AddRange([0x42, 12, 10, 0x4E, 0x0A, 0x22, 0x0A, 0x58, 0x0D]);
        var bytes = Encoding.Latin1.GetBytes("N\nq400\nQ240,24\n").Concat(font).Concat(Encoding.Latin1.GetBytes("\nA10,10,0,3,1,1,N,\"x\"\nP1\n")).ToArray();
        var result = ImportAs(PrinterLanguage.Epl2, bytes);
        var entry = Assert.Single(result.Report.Entries, e => e.Code == "ignored");
        Assert.Equal("ES\"a\"", entry.Arguments[0]);
        Assert.DoesNotContain(result.Report.Entries, e => e.Code is "unknown" or "syntax");
        Assert.IsType<TextItem>(Assert.Single(result.Document.Items));
        Assert.Single(result.Document.Labels);
    }

    [Fact]
    public void CPCL_halbe_Aufloesung_mit_Millimetern()
    {
        var result = ImportAs(PrinterLanguage.Cpcl, "! 0 100 100 200 1\r\nIN-MILLIMETERS\r\nLINE 0 10 10 10 0\r\nIN-DOTS\r\nLINE 0 50 10 50 0\r\nPRINT\r\n");
        var lines = result.Document.Items.OfType<LineItem>().OrderBy(l => l.Y).ToList();
        // 10 mm bleiben 10 mm; 50 Punkte bei halber Auflösung sind 100 Punkte
        Assert.Equal(10, lines[0].Y, 1);
        Assert.InRange(lines[0].LengthMm, 10, 10.5);
        Assert.Equal(Mm(100), lines[1].Y, 6);
    }

    public static TheoryData<PrinterLanguage, string> Extreme() => new()
    {
        { PrinterLanguage.Epl2, "N\nq400\nLS0,0,1,-2147483648,0\nA10,10,0,3,1,1,N,\"x\"\nP1\n" },
        { PrinterLanguage.Tspl, "SIZE 50 mm,30 mm\nCLS\nDIAGONAL 0,0,-2147483648,0,1\nTEXT 10,10,\"3\",0,1,1,\"x\"\nPRINT 1\n" },
        { PrinterLanguage.Cpcl, "! 0 200 200 400 1\nLINE 0 1 -2147483648 1 14\nBOX 0 0 2147483647 -2147483648 1\nTEXT 4 0 10 10 x\nPRINT\n" },
        { PrinterLanguage.Cpcl, "! 0 200 200 400 1\nIN-MILLIMETERS\nLINE 0 1 99999999999999 1 1\nTEXT 4 0 1 1 x\nPRINT\n" },
        { PrinterLanguage.Epl2, "N\nq400\nA10,10,0,5,2147483647,2147483647,N,\"x\"\nP1\n" },
        { PrinterLanguage.Tspl, "SIZE 50 mm,30 mm\nCLS\nTEXT 10,10,\"5\",0,99999999999,99999999999,\"x\"\nTEXT 10,60,\"3\",0,1,1,\"y\"\nPRINT 1\n" },
    };

    [Theory]
    [MemberData(nameof(Extreme))]
    public void Extreme_Werte_ergeben_einen_Bericht_statt_eines_Absturzes(PrinterLanguage language, string text)
    {
        var result = ImportAs(language, text);
        Assert.NotEmpty(result.Document.Items.OfType<TextItem>());
        Assert.All(result.Document.Items, item => Assert.True(Math.Abs(item.X) < 1e6 && Math.Abs(item.Y) < 1e6));
    }

    [Fact]
    public void Ueberlange_Felder_werden_gekuerzt_und_gemeldet()
    {
        string longText = new('x', PrinterLabelBuilder.MaxFieldData + 10);
        var result = ImportAs(PrinterLanguage.Tspl, "SIZE 50 mm,30 mm\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"" + longText + "\"\r\nPRINT 1\r\n");
        Assert.Equal(PrinterLabelBuilder.MaxFieldData, result.Document.Items.OfType<TextItem>().Single().Content.Length);
        Assert.Contains(result.Report.Entries, e => e.Code == "field.truncated" && e.Outcome == ImportOutcome.Approximated);
    }

    [Fact]
    public void Ueber_der_Grenze_wird_nicht_mehr_gemessen()
    {
        var report = new ImportReport("epl2", "x");
        var builder = new PrinterLabelBuilder(PrinterLanguage.Epl2, 203, true, CultureInfo.InvariantCulture, report);
        var buffer = new LabelBuffer();
        for (int i = 0; i < PrinterLabelBuilder.MaxItemsPerLabel; i++) buffer.Items.Add(new LineItem());
        Assert.Null(builder.Text(buffer, "x", "x", 0, 0, 0, 0, 20, false, "a", null));
        Assert.Null(builder.Barcode(buffer, new BarcodeItem { Content = "1" }, "1", 0, 0, 0, "b", "Code128"));
        Assert.Equal(PrinterLabelBuilder.MaxItemsPerLabel, buffer.Items.Count);
        Assert.Single(report.Entries, e => e.Code == "limit.items");
    }

    [Theory]
    [InlineData(PrinterLanguage.Epl2, "N\nq400\nA10,10,0,3,1,1,N,\"x\"\nP1\n")]
    [InlineData(PrinterLanguage.Cpcl, "! 0 200 200 160 1\r\nTEXT 4 0 10 10 x\r\nPRINT\r\n")]
    [InlineData(PrinterLanguage.Tspl, "SIZE 40 mm,20 mm\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"x\"\r\nPRINT 1\r\n")]
    public void Bindung_an_die_Sprache_wird_als_angenaehert_gemeldet(PrinterLanguage language, string text)
    {
        var result = ImportAs(language, text);
        var entry = Assert.Single(result.Report.Entries, e => e.Code == "setup.language");
        Assert.Equal(ImportOutcome.Approximated, entry.Outcome);
        string message = For(language).Format("setup.language", entry.Arguments, CultureInfo.InvariantCulture)!;
        Assert.Contains("ZPL", message, StringComparison.Ordinal);
    }

    [Fact]
    public void EPL2_Erkennung_braucht_Inhalt_und_ignoriert_XA_im_Text()
    {
        var importer = new Epl2Importer();
        Assert.False(importer.CanImport("a.txt", Encoding.Latin1.GetBytes("Just a normal text file\nwith lines\nN\nP1\n")));
        Assert.True(importer.CanImport("a.prn", Encoding.Latin1.GetBytes("N\nq400\nA10,10,0,3,1,1,N,\"Preis ^XA\"\nP1\n")));
        Assert.False(importer.CanImport("a.prn", Encoding.Latin1.GetBytes("N\nq400\n^XA^FO10,10^FDx^FS^XZ\nP1\n")));
        Assert.False(new CpclImporter().CanImport("a.prn", Encoding.Latin1.GetBytes("N\nq400\nA10,10,0,3,1,1,N,\"x\"\nP1\n")));
        Assert.False(new TsplImporter().CanImport("a.prn", Encoding.Latin1.GetBytes("N\nq400\nA10,10,0,3,1,1,N,\"x\"\nP1\n")));
    }
}
