// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Cpcl;
using Plakette.Core.Import.Epl2;
using Plakette.Core.Import.Printer;
using Plakette.Core.Import.Tspl;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Import.Printer.PrinterImportSupport;

namespace Plakette.Tests.Import.Printer;

/// <summary>Spezifikation §7 C18a: Erkennung am Inhalt, Katalog, Druck in Datei, Bericht, Grenzen, Stapel-Umwandlung.</summary>
public sealed class PrinterImportCommonTests
{
    private const string Zpl = "^XA^FO10,10^A0N,30,30^FDx^FS^XZ";
    private const string Epl2 = "\nN\nq320\nQ160,24\nA10,10,0,3,1,1,N,\"x\"\nP1\n";
    private const string Cpcl = "! 0 200 200 160 1\r\nTEXT 4 0 10 10 x\r\nPRINT\r\n";
    private const string Tspl = "SIZE 40 mm,20 mm\r\nGAP 3 mm,0 mm\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"x\"\r\nPRINT 1,1\r\n";
    private const string Jscript = "m m\r\nJ\r\nS l1;0,0,20,23,40\r\nA 1\r\n";
    private const string Dpl = "\u0002L\rD11\r1911A1000100010x\rE\r";

    private static ModuleCatalog Catalog()
    {
        var catalog = new ModuleCatalog();
        ZplImporter.Register(catalog);
        Epl2Importer.Register(catalog);
        CpclImporter.Register(catalog);
        TsplImporter.Register(catalog);
        return catalog;
    }

    [Fact]
    public void Erkennung_am_Inhalt_ist_eindeutig()
    {
        var samples = new Dictionary<string, string?>
        {
            [Zpl] = "zpl", [Epl2] = "epl2", [Cpcl] = "cpcl", [Tspl] = "tspl", [Jscript] = null, [Dpl] = null, ["Liebe Grüße\r\nN\r\n"] = null,
        };
        var catalog = Catalog();
        foreach (var (text, expected) in samples)
        {
            var found = catalog.FindImporter("daten.prn", Encoding.Latin1.GetBytes(text));
            Assert.Equal(expected, found?.Id);
            Assert.Equal(expected, catalog.FindImporter("daten.txt", Encoding.Latin1.GetBytes(text))?.Id);
        }
        // Die eigene Endung nennt die Sprache, die Erkennung gilt trotzdem
        Assert.Equal("epl2", catalog.FindImporter("a.epl", Encoding.Latin1.GetBytes(Epl2))?.Id);
        Assert.Null(catalog.FindImporter("a.epl", Encoding.Latin1.GetBytes(Tspl)));
        Assert.Equal("cpcl", catalog.FindImporter("a.cpcl", Encoding.Latin1.GetBytes(Cpcl))?.Id);
        Assert.Equal("tspl", catalog.FindImporter("a.tspl", Encoding.Latin1.GetBytes(Tspl))?.Id);
    }

    [Fact]
    public void Druck_in_Datei_darf_Druckdaten_weiter_schreiben()
    {
        var catalog = Catalog();
        foreach (var name in new[] { "a.prn", "a.txt", "a.epl", "a.cpcl", "a.tspl", "a.zpl" })
            Assert.False(PrintToFile.IsLabelTarget(name, catalog), name);
        Assert.True(PrintToFile.IsLabelTarget("a.plakette", catalog));
    }

    [Fact]
    public void Bericht_hat_fuer_jeden_Code_einen_Text_in_jeder_Sprache()
    {
        foreach (var importer in new PrinterDataImporter[] { new Epl2Importer(), new CpclImporter(), new TsplImporter() })
        {
            foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" }.Select(CultureInfo.GetCultureInfo))
            {
                foreach (var code in KnownCodes(importer))
                {
                    var text = importer.Format(code, ["1", "2", "3", "4"], culture);
                    Assert.False(string.IsNullOrWhiteSpace(text), importer.Id + " " + code + " " + culture);
                    Assert.DoesNotContain("{", text, StringComparison.Ordinal);
                }
                Assert.False(string.IsNullOrWhiteSpace(importer.DisplayName));
            }
            Assert.Null(importer.Format("gibt.es.nicht", [], CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void Grenzen_gegen_Bomben()
    {
        // Riesige Grafik laut Kopf ohne die Daten: abgelehnt, der Rest der Datei bleibt lesbar
        var huge = ImportAs(PrinterLanguage.Epl2, "N\nq80\nQ40,24\nGW0,0,60000,60000,\nA0,0,0,1,1,1,N,\"x\"\nP1\n");
        Assert.Contains(huge.Report.Entries, e => e.Code == "graphic.invalid" && e.Outcome == ImportOutcome.Missing);
        Assert.IsType<TextItem>(Assert.Single(huge.Document.Items));
        // Datei über der Grenze der Optionen
        var options = new ImportOptions { MaxInputBytes = 16 };
        Assert.Throws<LabelImportException>(() => new TsplImporter().Import(new MemoryStream(Encoding.ASCII.GetBytes(Tspl)), "a.tspl", options, CancellationToken.None));
        // Unbekannte Auflösung
        var bad = new ImportOptions { Settings = new Dictionary<string, string> { [PrinterDataImporter.DpiSetting] = "250" } };
        Assert.Throws<LabelImportException>(() => new CpclImporter().Import(new MemoryStream(Encoding.ASCII.GetBytes(Cpcl)), "a.cpcl", bad, CancellationToken.None));
        // Grafik-Budget
        var report = new ImportReport("epl2", "x");
        var builder = new PrinterLabelBuilder(PrinterLanguage.Epl2, 203, true, CultureInfo.InvariantCulture, report, graphicBudget: 100);
        Assert.True(builder.ReserveGraphic(8, 8, "a"));
        Assert.False(builder.ReserveGraphic(8, 8, "b"));
        Assert.Contains(report.Entries, e => e.Code == "graphic.budget");
        Assert.False(builder.ReserveGraphic(100_000, 1, "c"));
        Assert.Contains(report.Entries, e => e.Code == "graphic.tooLarge");
    }

    [Fact]
    public void Stapel_Umwandlung_und_Oeffnen_ueber_den_Katalog()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("a.epl"), Epl2, Encoding.Latin1);
        File.WriteAllText(temp.File("b.cpcl"), Cpcl, Encoding.Latin1);
        File.WriteAllText(temp.File("c.tspl"), Tspl, Encoding.Latin1);
        File.WriteAllText(temp.File("d.prn"), Tspl, Encoding.Latin1);
        var catalog = Catalog();
        var result = LabelImport.ImportFile(catalog, temp.File("d.prn"), new ImportOptions(), CancellationToken.None);
        Assert.Equal("tspl", result.Report.ImporterId);
        Assert.Equal(PrinterLanguage.Tspl, result.Document.Setup.Printer!.Language);
        Assert.Equal("d.prn", result.Document.PrimaryLabel.OriginalFileName);
        var output = Directory.CreateDirectory(temp.File("aus")).FullName;
        var batch = LabelImport.ConvertFolder(catalog, temp.Path, output, new ImportOptions(), recursive: false, overwrite: false, CancellationToken.None);
        Assert.Equal(4, batch.Count(b => b.Target is not null));
        Assert.All(batch, b => Assert.Null(b.Error));
    }
}
