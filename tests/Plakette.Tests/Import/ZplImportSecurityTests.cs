// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using static Plakette.Tests.Import.ZplImportSupport;

namespace Plakette.Tests.Import;

/// <summary>
/// B12, IC-597/IC-599: Der Import liest nur. Befehle, die den Drucker verändern oder dort etwas auslösen, landen nie im
/// Etikett (auch nicht als eigene ZPL), und bösartige Dateien (Größe, Grafik-Bomben, endlose Formate, Unmengen von
/// Objekten) werden mit Grenzen gelesen oder abgelehnt.
/// </summary>
public sealed class ZplImportSecurityTests
{
    [Theory]
    [InlineData("^JUS")]
    [InlineData("^JUF")]
    [InlineData("~JR")]
    [InlineData("^NC1")]
    [InlineData("^NS,192.168.0.10,255.255.255.0")]
    [InlineData("^KP1234")]
    [InlineData("^IDE:*.*")]
    [InlineData("~JB")]
    [InlineData("^STJ,01,01,2026")]
    [InlineData("^SZ1")]
    [InlineData("~EG")]
    [InlineData("^JI")]
    public void Befehle_die_den_Drucker_veraendern_werden_nie_uebernommen(string command)
    {
        var result = ImportZpl("^XA" + command + "^FO10,10^A0N,30,30^FDText^FS^XZ" + command);
        Assert.Contains(result.Report.Entries, e => e.Code == "printer" && e.Outcome == ImportOutcome.Missing);
        var json = LabelFile.Serialize(result.Document);
        Assert.DoesNotContain(command, json, StringComparison.Ordinal);
        AssertNoCustomCode(result.Document);
    }

    [Theory]
    [InlineData("~HS")]
    [InlineData("~WC")]
    [InlineData("~PS")]
    [InlineData("^PH")]
    [InlineData("~JA")]
    [InlineData("^HH")]
    public void Aktionen_am_Drucker_werden_nicht_uebernommen(string command)
    {
        var result = ImportZpl("^XA" + command + "^FO10,10^A0N,30,30^FDText^FS^XZ");
        Assert.Contains(result.Report.Entries, e => e.Code == "action" && e.Arguments[0] == command);
        AssertNoCustomCode(result.Document);
    }

    [Fact]
    public void Unbekannte_Befehle_stehen_mit_Stelle_im_Bericht()
    {
        var result = ImportZpl("^XA\n^FO10,10^A0N,30,30^FDText^FS\n^QQ123\n^XZ");
        var entry = Assert.Single(result.Report.Entries, e => e.Code == "unknown");
        Assert.Equal(ImportOutcome.Missing, entry.Outcome);
        Assert.StartsWith("^QQ123", entry.Arguments[0], StringComparison.Ordinal);
        Assert.Contains("3", entry.Location, StringComparison.Ordinal);
    }

    /// <summary>Weder Etikett noch Variablen noch Objekte tragen eigene Druckerbefehle aus der Datei.</summary>
    private static void AssertNoCustomCode(LabelDocument document)
    {
        foreach (var label in document.Labels)
        {
            Assert.Null(label.Setup.ZplBefore);
            Assert.Null(label.Setup.ZplAfter);
            Assert.All(label.Variables, v => Assert.Null(v.ZplBefore));
            Assert.All(label.Variables, v => Assert.Null(v.ZplAfter));
            Assert.All(label.Pages.SelectMany(p => p.Items), i => Assert.Null(i.FieldZpl));
        }
    }

    [Fact]
    public void Zu_grosse_Datei_wird_abgelehnt_auch_ohne_bekannte_Laenge()
    {
        var data = new byte[2 * 1024 * 1024];
        "^XA"u8.CopyTo(data);
        var options = new ImportOptions { MaxInputBytes = 1024 * 1024 };
        Assert.Throws<LabelImportException>(() => new ZplImporter().Import(new MemoryStream(data), "gross.zpl", options, CancellationToken.None));
        Assert.Throws<LabelImportException>(() => new ZplImporter().Import(new UnseekableStream(data), "gross.zpl", options, CancellationToken.None));
    }

    [Fact]
    public void Unmengen_von_Formaten_und_Objekten_sind_begrenzt()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < ZplInterpreter.MaxLabels + 5; i++) sb.Append("^XA^FO1,1^GB10,10,1^FS^XZ");
        var result = ImportZpl(sb.ToString());
        Assert.Equal(ZplInterpreter.MaxLabels, result.Document.Labels.Count);
        Assert.Contains(result.Report.Entries, e => e.Code == "limit.labels");

        var many = new StringBuilder("^XA");
        for (int i = 0; i < ZplInterpreter.MaxItemsPerLabel + 3; i++) many.Append("^FO1,1^GB2,2,1^FS");
        many.Append("^XZ");
        var items = ImportZpl(many.ToString());
        Assert.Equal(ZplInterpreter.MaxItemsPerLabel, items.Document.Items.Count);
        Assert.Contains(items.Report.Entries, e => e.Code == "limit.items");
        Assert.True(items.Report.Entries.Count <= ZplInterpreter.MaxReportEntries + 3);
        Assert.Contains(items.Report.Entries, e => e.Code == "report.truncated");
    }

    [Fact]
    public void Ewig_offene_Formate_und_Abrufe_ohne_Ende_halten_den_Import_nicht_auf()
    {
        // ^XA ohne ^XZ, tief „verschachtelt“, und ein Format, das sich selbst abruft
        var nested = string.Concat(Enumerable.Repeat("^XA^FO1,1^A0N,30,30^FDx^FS", 200));
        var result = ImportZpl(nested);
        Assert.Equal(200, result.Document.Labels.Count);
        var self = ImportZpl("^XA^DFR:S.ZPL^FS^XFR:S.ZPL^FS^FO1,1^A0N,30,30^FDs^FS^XZ^XA^XFR:S.ZPL^FS^XFR:S.ZPL^FS^XZ");
        Assert.Contains(self.Report.Entries, e => e.Code == "recall.formatMissing");
        Assert.Contains(self.Report.Entries, e => e.Code == "recall.second");
    }

    [Fact]
    public void Lange_Felddaten_werden_abgeschnitten()
    {
        var result = ImportZpl("^XA^FO1,1^A0N,30,30^FD" + new string('x', ZplInterpreter.MaxFieldData + 10) + "^FS^XZ");
        Assert.Contains(result.Report.Entries, e => e.Code == "field.truncated");
        Assert.Equal(ZplInterpreter.MaxFieldData, ((TextItem)result.Document.Items[0]).Content.Length);
    }

    [Fact]
    public void Namen_aus_der_Datei_werden_nie_Pfade()
    {
        Assert.Equal("R:PASSWD.GRF", ZplInterpreter.StoredName("R:../../etc/passwd", ".GRF"));
        Assert.Equal("R:UNKNOWN.ZPL", ZplInterpreter.StoredName("C:\\..\\", ".ZPL"));
        Assert.Equal("E:LOGO.GRF", ZplInterpreter.StoredName("e:logo.grf,1,1", ".ZPL"));
    }

    [Fact]
    public void Binaerdaten_und_Unsinn_bringen_den_Import_nicht_zum_Absturz()
    {
        var random = new Random(12);
        for (int round = 0; round < 50; round++)
        {
            var data = new byte[2000];
            random.NextBytes(data);
            // Mit eingestreuten Befehlen, damit der Interpreter wirklich arbeitet
            var text = "^XA^FO10,10" + Encoding.Latin1.GetString(data) + "^GFB,9999,9999,10," + "^XZ~DY" + "^XA^FO1,1^A0N,30,30^FDok^FS^XZ";
            var result = ImportZpl(Encoding.Latin1.GetBytes(text));
            Assert.NotEmpty(result.Document.Labels);
        }
    }

    private sealed class UnseekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }
}
