// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using static Plakette.Tests.Import.PrinterCode.PrinterCodeImportSupport;

namespace Plakette.Tests.Import.PrinterCode;

/// <summary>
/// Spezifikation §7 C18b, Prüfrunde 1: Zeilen im Bericht, Auflösung aus der Datei gegen die Einstellung, Typnamen der
/// cab-Barcodes, Optionen von <c>A</c>, Download mit <c>ESC :</c>, umbrochene SBPL-Hexdaten und der Rest der
/// <c>&lt;STX&gt;L</c>-Zeile. Alle Dateien mit eigenen Werten.
/// </summary>
public sealed class PrinterCodeReviewTests
{
    private static string? LocationOf(ImportResult result, string argument) =>
        result.Report.Entries.First(e => e.Arguments.Any(a => a.Contains(argument, StringComparison.Ordinal))).Location;

    private static string Base64Bmp(int width, int height, int dpi)
    {
        var image = new MonoBitmap(width, height);
        image.Fill(0, 0, width, height);
        return Convert.ToBase64String(BitmapFormats.Bmp(image, BitmapFormats.PixelsPerMeter(dpi)));
    }

    // ================= cab JScript =================

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void JScript_Bericht_nennt_die_Zeile_wie_ein_Texteditor(string newline)
    {
        // Zeile 1–4: Bild in Base64 über mehrere Zeilen, 5 m m, 6 J, 7 S, 8 unbekannt, 9 A
        string[] lines =
        [
            "d BMP;PUNKT", "<BASE64>", Base64Bmp(8, 8, 203), "</BASE64>",
            "m m", "J", "S l1;0,0,20,23,40", "QQ 7", "A 1",
        ];
        var result = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes(string.Join(newline, lines) + newline));
        Assert.Equal("label 1, line 8, QQ 7", LocationOf(result, "QQ 7"));
        Assert.Equal("label 1, line 6, J", result.Report.Entries.Single(e => e.Code == "label").Location);
        Assert.Equal("line 1, d BMP;PUNKT", result.Report.Entries.Single(e => e.Code == "graphic.stored").Location);
    }

    [Fact]
    public void JScript_Aufloesung_des_Bildes_gewinnt_gegen_die_Einstellung()
    {
        string text = "d BMP;BREIT\r\n<BASE64>\r\n" + Base64Bmp(300, 8, 300) + "\r\n</BASE64>\r\n"
            + "m m\r\nJ\r\nS l1;0,0,20,23,40\r\nI 2,2,0;BREIT\r\nA 1\r\n";
        var result = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes(text), 203);
        var doc = result.Document;
        Assert.Equal(300, doc.Setup.Dpi);
        Assert.Equal(25.4, Assert.Single(doc.Items.OfType<ImageItem>()).WidthMm, 6);
        var entry = Assert.Single(result.Report.Entries, e => e.Code == "setup.dpiSetting");
        Assert.Equal(["300", "203"], entry.Arguments);
        Assert.Equal(ImportOutcome.Approximated, entry.Outcome);
        Assert.DoesNotContain(result.Report.Entries, e => e.Code is "setup.dpi" or "setup.dpiFile");

        // Gleiche Einstellung: nur übernommen
        var same = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes(text), 300);
        Assert.Contains(same.Report.Entries, e => e.Code == "setup.dpiFile");
        Assert.DoesNotContain(same.Report.Entries, e => e.Code == "setup.dpiSetting");
    }

    [Fact]
    public void JScript_Typnamen_der_Barcodeuebersicht_werden_erkannt()
    {
        var text = new StringBuilder("m m\r\nJ\r\nS l1;0,0,80,83,100\r\n");
        (string Type, string Data, Symbology Expected)[] cases =
        [
            ("MICROPDF+COLS2", "PLAKETTE7", Symbology.MicroPdf417),
            ("MICROQR", "PK42", Symbology.MicroQrCode),
            ("RSS14+STACKED", "0951234567891", Symbology.Gs1DataBar),
            ("RSSEXPANDED", "(01)09512345678901", Symbology.Gs1DataBar),
            ("RSSLIMITED", "0951234567891", Symbology.Gs1DataBar),
            ("GS1 OMNI", "0951234567891", Symbology.Gs1DataBar),
            ("C", "0425261", Symbology.UpcE),
            ("Y", "0425261", Symbology.UpcE),
        ];
        int y = 5;
        foreach (var (type, data, _) in cases)
        {
            text.Append("B 5,").Append(y).Append(",0,").Append(type).Append(",5,0.3;").Append(data).Append("\r\n");
            y += 9;
        }
        text.Append("A 1\r\n");
        var result = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes(text.ToString()), 203);
        Assert.DoesNotContain(result.Report.Entries, e => e.Code == "barcode.unsupported");
        Assert.Equal(cases.Select(c => c.Expected), result.Document.Items.OfType<BarcodeItem>().Select(b => b.Symbology));
        Assert.Contains(result.Report.Entries, e => e.Code == "barcode.approximated" && e.Arguments[0] == "+STACKED");
    }

    [Fact]
    public void JScript_A_mit_Optionen_schliesst_das_Etikett()
    {
        var text = "m m\r\nJ\r\nS l1;0,0,20,23,40\r\nT 5,10,0,3,3;Eins\r\nA [?]\r\n"
            + "J\r\nS l1;0,0,20,23,40\r\nT 5,10,0,3,3;Zwei\r\nA 10 [PREVIEW:9]\r\n";
        var result = Read(PrinterLanguage.Jscript, Encoding.ASCII.GetBytes(text), 203);
        Assert.Equal(2, result.Document.Labels.Count);
        Assert.DoesNotContain(result.Report.Entries, e => e.Code is "format.unterminated" or "unknown");
        Assert.Contains(result.Report.Entries, e => e.Code == "printer" && e.Arguments[0] == "A [?]");
        Assert.Contains(result.Report.Entries, e => e.Code == "printer" && e.Arguments[0] == "A [PREVIEW:9]");
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Arguments[0] == "10");
    }

    [Fact]
    public void JScript_Download_mit_ESC_Doppelpunkt_endet_mit_ESC_end_of_data()
    {
        var image = new MonoBitmap(16, 16);
        image.Fill(0, 0, 16, 16);
        var data = new List<byte>(Encoding.ASCII.GetBytes("d BMP;ROH\r\n\u001B:"));
        data.AddRange(BitmapFormats.Bmp(image, BitmapFormats.PixelsPerMeter(203)));
        // Bytes nach dem Bild, die wie Befehle aussehen, gehören noch zu den Daten
        data.AddRange(Encoding.ASCII.GetBytes("\nJ\nT 1,1,0,3,3;falsch\n"));
        data.AddRange(Encoding.ASCII.GetBytes("\u001Bend-of-data\r\nm m\r\nJ\r\nS l1;0,0,20,23,40\r\nI 2,2,0;ROH\r\nA 1\r\n"));
        var result = Read(PrinterLanguage.Jscript, [.. data], 203);
        Assert.Single(result.Document.Labels);
        Assert.Single(result.Document.Items.OfType<ImageItem>());
        Assert.Empty(result.Document.Items.OfType<TextItem>());
        Assert.DoesNotContain(result.Report.Entries, e => e.Code is "graphic.format" or "graphic.invalid" or "graphic.missing");
    }

    // ================= SBPL =================

    [Fact]
    public void SBPL_Hexdaten_mit_Zeilenumbruch_ergeben_das_Bild()
    {
        var data = Bytes("{ESC}A{ESC}H0010{ESC}V0010{ESC}GH001001F0 90\r\n9090\r\n\t909090F0{ESC}Q1{ESC}Z");
        var result = Read(PrinterLanguage.Sbpl, data, 203);
        Assert.Single(result.Document.Items.OfType<ImageItem>());
        Assert.DoesNotContain(result.Report.Entries, e => e.Code == "graphic.invalid");
    }

    // ================= DPL =================

    [Fact]
    public void DPL_Rest_der_STX_L_Zeile_gilt_als_Formatzeile_und_die_Zeile_des_Etiketts_stimmt()
    {
        var separate = Read(PrinterLanguage.Dpl, Bytes("{STX}L{CR}D11{CR}121100000100010AB{CR}E{CR}"), 203);
        var sameLine = Read(PrinterLanguage.Dpl, Bytes("{STX}LD11{CR}121100000100010AB{CR}E{CR}"), 203);
        Assert.Equal(Assert.Single(separate.Document.Items.OfType<TextItem>()).FontHeightMm,
            Assert.Single(sameLine.Document.Items.OfType<TextItem>()).FontHeightMm, 6);
        Assert.DoesNotContain(sameLine.Report.Entries, e => e.Code == "unknown");
        Assert.Equal("label 1, line 1, <STX>L", separate.Report.Entries.Single(e => e.Code == "label").Location);

        // Unbekannter Rest wird gemeldet, nicht verworfen
        var unknown = Read(PrinterLanguage.Dpl, Bytes("{STX}L!!{CR}121100000100010AB{CR}E{CR}"), 203);
        Assert.Contains(unknown.Report.Entries, e => e.Code == "unknown" && e.Location == "label 1, line 1, !!");
    }
}
