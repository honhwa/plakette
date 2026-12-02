// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using static Plakette.Tests.Import.ZplImportSupport;

namespace Plakette.Tests.Import;

/// <summary>B12: Einrichtung, mehrere Etiketten, gespeicherte Formate und Abrufe, Zähler, Bericht und Einstellungen des Importers.</summary>
public sealed class ZplImportFormatTests
{
    private static double Mm(int dots, int dpi = 203) => Units.ToMm(dots, dpi);

    [Fact]
    public void Einrichtung_aus_den_Befehlen_des_Formats()
    {
        var setup = ImportZpl("~SD20^XA^PW609^LL406^LH8,16^LT-8^LS16^MNM^MMC^POI^PR6^FO1,1^A0N,30,30^FDx^FS^XZ", 300).Document.Setup;
        Assert.Equal(300, setup.Dpi);
        Assert.Equal(Mm(609, 300), setup.WidthMm, 9);
        Assert.Equal(Mm(406, 300), setup.HeightMm, 9);
        Assert.Equal(Mm(8, 300), setup.OffsetXMm, 9);
        Assert.Equal(Mm(16, 300), setup.OffsetYMm, 9);
        Assert.Equal(Mm(-8, 300), setup.TopShiftMm!.Value, 9);
        Assert.Equal(Mm(16, 300), setup.LeftShiftMm!.Value, 9);
        Assert.Equal(MediaType.BlackMark, setup.Media);
        Assert.Equal(PrintMode.Cutter, setup.PrintMode);
        Assert.True(setup.Rotate180);
        Assert.Equal(6, setup.SpeedIps);
        Assert.Equal(20, setup.Darkness);
    }

    [Fact]
    public void Ohne_PW_und_LL_schaetzt_der_Import_die_Groesse_aus_dem_Inhalt()
    {
        var result = ImportZpl("^XA^FO100,100^GB400,200,4^FS^XZ");
        Assert.Equal(Mm(500), result.Document.Setup.WidthMm, 9);
        Assert.Equal(Mm(300), result.Document.Setup.HeightMm, 9);
        Assert.Contains(result.Report.Entries, e => e.Code == "setup.size" && e.Outcome == ImportOutcome.Approximated);
    }

    [Fact]
    public void Ohne_Angabe_gilt_203_dpi_mit_Hinweis()
    {
        var result = new ZplImporter().Import(new MemoryStream("^XA^FO1,1^A0N,30,30^FDx^FS^XZ"u8.ToArray()), "a.zpl",
            new ImportOptions { Culture = CultureInfo.InvariantCulture }, CancellationToken.None);
        Assert.Equal(203, result.Document.Setup.Dpi);
        Assert.Single(result.Report.Entries, e => e.Code == "setup.dpi");
        Assert.Throws<LabelImportException>(() => ImportZpl("^XA^XZ", 150));
    }

    [Fact]
    public void Jedes_Format_wird_ein_Etikett_Einstellungen_bleiben_wie_im_Drucker()
    {
        var doc = ImportZpl("^XA^PW400^LL200^FO1,1^A0N,30,30^FDeins^FS^XZ^XA^FO1,1^A0N,30,30^FDzwei^FS^XZ^XA^PW600^FO1,1^A0N,30,30^FDdrei^FS^XZ").Document;
        Assert.Equal(3, doc.Labels.Count);
        Assert.Equal(["Etikett 1", "Etikett 2", "Etikett 3"], doc.Labels.Select(l => l.Name));
        Assert.Equal(Mm(400), doc.Labels[1].Setup.WidthMm, 9);
        Assert.Equal(Mm(600), doc.Labels[2].Setup.WidthMm, 9);
        Assert.Equal(Mm(200), doc.Labels[2].Setup.HeightMm, 9);
        Assert.All(doc.Labels, l => Assert.Equal("test.zpl", l.OriginalFileName));

        // Auswahl eines Etiketts
        var second = ImportZpl("^XA^FO1,1^A0N,30,30^FDeins^FS^XZ^XA^FO1,1^A0N,30,30^FDzwei^FS^XZ", label: "2").Document;
        Assert.Equal("zwei", ((TextItem)Assert.Single(second.Labels).MainPage.Items[0]).Content);
        Assert.Throws<LabelImportException>(() => ImportZpl("^XA^FO1,1^A0N,30,30^FDeins^FS^XZ", label: "2"));
    }

    [Fact]
    public void Format_nur_mit_Einstellungen_gilt_fuer_die_folgenden()
    {
        var result = ImportZpl("^XA^PW500^LL300^MNN^XZ^XA^FO1,1^A0N,30,30^FDx^FS^XZ");
        var label = Assert.Single(result.Document.Labels);
        Assert.Equal(Mm(500), label.Setup.WidthMm, 9);
        Assert.Equal(MediaType.Continuous, label.Setup.Media);
        Assert.Equal("Etikett 1", label.Name);
        Assert.Contains(result.Report.Entries, e => e.Code == "settingsBlock");
    }

    [Fact]
    public void Gespeichertes_Format_mit_Feldnummern_und_Abrufen()
    {
        const string zpl = """
            ^XA^CI28^DFE:VERSAND.ZPL^FS^PW400^LL200
            ^FO10,10^A0N,30,30^FN1"Empfänger"^FDMuster^FS
            ^FO10,60^A0N,30,30^FN2^FS
            ^XZ
            ^XA^XFE:VERSAND.ZPL^FS^FN1^FDAnna^FS^FN2^FDBerlin^FS^XZ
            ^XA^XFE:VERSAND.ZPL^FS^FN1^FDBen^FS^FO10,120^A0N,30,30^FDzusätzlich^FS^XZ
            """;
        var doc = ImportZpl(zpl).Document;
        Assert.Equal(2, doc.Labels.Count);
        Assert.Equal("VERSAND (2)", doc.Labels[0].Name);
        var first = doc.Labels[0];
        var fn1 = Assert.IsType<PromptVariable>(first.Variables.Single(v => v.Name == "FN1"));
        Assert.Equal("Empfänger", fn1.Prompt);
        Assert.Equal("Anna", fn1.DefaultValue);
        Assert.Equal("Berlin", ((PromptVariable)first.Variables.Single(v => v.Name == "FN2")).DefaultValue);
        Assert.Equal(["{FN1}", "{FN2}"], first.MainPage.Items.Cast<TextItem>().Select(t => t.Content));
        var second = doc.Labels[1];
        Assert.Equal("Ben", ((PromptVariable)second.Variables.Single(v => v.Name == "FN1")).DefaultValue);
        Assert.Equal(3, second.MainPage.Items.Count);
        Assert.Equal(Mm(400), second.Setup.WidthMm, 9);

        // Nie abgerufen: das Format selbst ist das Etikett, mit seinen Standardwerten
        var alone = ImportZpl("^XA^DFR:A.ZPL^FS^FO10,10^A0N,30,30^FN3^FDStandard^FS^XZ");
        var label = Assert.Single(alone.Document.Labels);
        Assert.Equal("A", label.Name);
        Assert.Equal("Standard", ((PromptVariable)Assert.Single(label.Variables)).DefaultValue);
        Assert.Contains(alone.Report.Entries, e => e.Code == "storedFormat");
    }

    [Fact]
    public void Abruf_eines_fehlenden_Formats_steht_im_Bericht()
    {
        var result = ImportZpl("^XA^XFR:FEHLT.ZPL^FS^FO10,10^A0N,30,30^FDeigen^FS^XZ");
        Assert.Contains(result.Report.Entries, e => e.Code == "recall.formatMissing");
        Assert.Single(result.Document.Items);
    }

    [Fact]
    public void SN_und_SF_werden_Zaehler()
    {
        var doc = ImportZpl("^XA^FO1,1^A0N,30,30^SNNr0007,2,Y^FS^FO1,40^A0N,30,30^FDLOS-0042^SF%%%%dd,1^FS^XZ").Document;
        var sn = Assert.IsType<CounterVariable>(doc.Variables[0]);
        Assert.Equal(7, sn.Start);
        Assert.Equal(2, sn.Step);
        Assert.Equal(4, sn.Digits);
        Assert.Equal("Nr", sn.Prefix);
        var sf = Assert.IsType<CounterVariable>(doc.Variables[1]);
        Assert.Equal("LOS-00", sf.Prefix);
        Assert.Equal(42, sf.Start);
        var data = Values(doc);
        Assert.Equal("Nr0007", data.Values["SN1"]);
        Assert.Equal("LOS-0042", data.Values["SN2"]);
    }

    [Fact]
    public void PQ_bleibt_als_Rohdatum_und_FX_als_Kommentar()
    {
        var result = ImportZpl("^XA^FXErster Kommentar^FO1,1^A0N,30,30^FDx^FS^FXZweiter^PQ12,0,1,Y^XZ");
        var label = result.Document.PrimaryLabel;
        Assert.Equal("Erster Kommentar\nZweiter", label.Comments);
        Assert.Equal(12, label.Extra!["x-zpl"].GetProperty("printQuantity").GetInt32());
        Assert.Contains(result.Report.Entries, e => e.Code == "quantity" && e.Outcome == ImportOutcome.Approximated);
        // Das Rohdatum übersteht Speichern und Laden
        var again = LabelFile.Deserialize(LabelFile.Serialize(result.Document));
        Assert.Equal(12, again.PrimaryLabel.Extra!["x-zpl"].GetProperty("printQuantity").GetInt32());
    }

    [Fact]
    public void Format_ohne_XZ_endet_am_naechsten_XA()
    {
        var result = ImportZpl("^XA^FO1,1^A0N,30,30^FDeins^FS^XA^FO1,1^A0N,30,30^FDzwei^FS");
        Assert.Equal(2, result.Document.Labels.Count);
        Assert.Equal(2, result.Report.Entries.Count(e => e.Code == "format.unterminated"));
    }

    [Fact]
    public void Praefixe_umgestellt_mit_CC_CT_und_CD()
    {
        var doc = ImportZpl("^CD;^CC+\n+XA+FO10;10+A0N;30;30+FDmit Plus+FS+XZ").Document;
        var text = Assert.IsType<TextItem>(Assert.Single(doc.Items));
        Assert.Equal("mit Plus", text.Content);
        Assert.Equal(Mm(10), text.X, 9);
    }

    [Fact]
    public void Ohne_Etikett_lehnt_der_Import_ab()
    {
        var ex = Assert.Throws<LabelImportException>(() => ImportZpl("~JR\n^HH"));
        Assert.Contains("test.zpl", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Erkennung_am_Kopf_der_Datei()
    {
        var importer = new ZplImporter();
        Assert.True(importer.CanImport("a.zpl", "\r\n^XA^FO"u8));
        Assert.True(importer.CanImport("a.prn", "^xa"u8));
        Assert.True(importer.CanImport("a.zpl", "~DGR:A.GRF,1,1,FF"u8));
        Assert.True(importer.CanImport("a.zpl", "^CC+"u8));
        Assert.False(importer.CanImport("a.txt", "Liebe Grüße"u8));
        Assert.False(importer.CanImport("a.prn", "\u001BE\u001B&l0O"u8));
        Assert.Equal([".zpl", ".prn", ".txt"], importer.Extensions);
        Assert.Equal(ZplImporter.ImporterId, importer.Id);
    }

    [Fact]
    public void Import_ueber_den_Katalog_mit_Normalisieren()
    {
        using var temp = new TestSupport.TempFolder();
        var path = temp.File("etikett.prn");
        File.WriteAllText(path, "^XA^FO10,10^A0N,30,30^FDDatei^FS^XZ", Encoding.ASCII);
        var catalog = new ModuleCatalog();
        ZplImporter.Register(catalog);
        Assert.True(LabelImport.HasImporterFor(catalog, path));
        var result = LabelImport.ImportFile(catalog, path, new ImportOptions(), CancellationToken.None);
        Assert.Equal("Datei", ((TextItem)result.Document.Items[0]).Content);
        Assert.Equal("etikett.prn", result.Document.PrimaryLabel.OriginalFileName);

        // Stapel-Umwandlung (E13) kann ZPL damit auch
        var output = Directory.CreateDirectory(temp.File("aus")).FullName;
        var batch = LabelImport.ConvertFolder(catalog, temp.Path, output, new ImportOptions(), recursive: false, overwrite: false, CancellationToken.None);
        Assert.Contains(batch, b => b.Target is not null && b.Target.EndsWith("etikett.plakette", StringComparison.Ordinal));
    }

    [Fact]
    public void Bericht_hat_fuer_jeden_Code_einen_Text_in_jeder_Sprache()
    {
        var importer = new ZplImporter();
        foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" }.Select(CultureInfo.GetCultureInfo))
        {
            foreach (var code in ZplImporter.Codes)
            {
                var text = importer.Format(code, ["1", "2", "3", "4"], culture);
                Assert.False(string.IsNullOrWhiteSpace(text), code + " " + culture);
                Assert.DoesNotContain("{", text, StringComparison.Ordinal);
            }
        }
        Assert.Null(importer.Format("gibt.es.nicht", [], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Jeder_Code_im_Bericht_ist_bekannt()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Import", "Zpl"), "*.zpl"))
        {
            var result = ImportZpl(File.ReadAllBytes(file));
            Assert.All(result.Report.Entries, e => Assert.Contains(e.Code, ZplImporter.Codes));
        }
    }
}
