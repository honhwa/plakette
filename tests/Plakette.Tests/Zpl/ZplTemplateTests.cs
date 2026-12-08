// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using static Plakette.Tests.Import.ZplImportSupport;

namespace Plakette.Tests.Zpl;

/// <summary>
/// 1.5: ZPL-Vorlage mit Feldern – derselbe Store wie „Im Drucker speichern“, dazu die Zuordnung Feldnummer → Variable als
/// <c>^FX</c>-Kommentare und ein Abruf-Beispiel; der ZPL-Import gibt den Variablen damit ihre Namen zurück.
/// </summary>
public sealed class ZplTemplateTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.FromHours(1)));

    private static LabelDocument Versand()
    {
        var doc = new LabelDocument
        {
            Items =
            [
                new TextItem { Id = "fest", Content = "Versand", X = 2, Y = 2, FontHeightMm = 3 },
                new TextItem { Id = "name", Content = "{Name}", X = 2, Y = 8, FontHeightMm = 3 },
                new BarcodeItem { Id = "code", Content = "{Nr}", X = 2, Y = 14, HeightMm = 6 },
            ],
        };
        doc.Setup.WidthMm = 50;
        doc.Setup.HeightMm = 25;
        doc.PrimaryLabel.Name = "Versand 1";
        doc.Variables.Add(new PromptVariable { Name = "Name", DefaultValue = "Muster" });
        doc.Variables.Add(new PromptVariable { Name = "Nr", DefaultValue = "123" });
        return doc;
    }

    private static ZplTemplateResult Template(LabelDocument doc) => ZplTemplate.WritePreview(doc, 0, Clock);

    private static string Text(ZplTemplateResult result) => Encoding.UTF8.GetString(result.Bytes);

    private static string Store(LabelDocument doc) =>
        ZplWriter.WriteJob(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()) { Settings = new JobSettings { Store = StoreMode.Store } }, Clock);

    [Fact]
    public void Vorlage_ist_der_Store_mit_Kopf_aus_Zuordnung_und_Abrufbeispiel()
    {
        var doc = Versand();
        var result = Template(doc);
        string zpl = Text(result);

        Assert.StartsWith("^XA\n^DFR:VERSAND_1.ZPL^FS\n^CI28\n^FX plakette-template 1^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^FX FN1 = Name^FS\n", zpl, StringComparison.Ordinal);
        // Barcode: Striche (11) und Klarschrift (12) – beide gehören zur Variablen Nr
        Assert.Contains("^FX FN11 = Nr^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^FX FN12 = Nr^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains(" XFR:VERSAND_1.ZPL FS FN1 FDMuster FS", zpl, StringComparison.Ordinal);
        Assert.Contains("FN12 FD123 FS PQ1 XZ^FS\n", zpl, StringComparison.Ordinal);
        Assert.Equal("R:VERSAND_1.ZPL", result.FormatPath);
        Assert.Equal([1, 11, 12], result.Fields.Select(f => f.Number));

        // Nichts doppelt gebaut: ohne die Kommentarzeilen genau der Store von „Im Drucker speichern“
        var withoutHeader = string.Join("\n", zpl.Split('\n').Where(l => !l.StartsWith("^FX", StringComparison.Ordinal)));
        Assert.Equal(Store(Versand()), withoutHeader);
    }

    [Fact]
    public void Kommentare_enthalten_keine_Befehlszeichen()
    {
        var doc = Versand();
        doc.Variables.OfType<PromptVariable>().Single(v => v.Name == "Name").DefaultValue = "A^B~C";
        string zpl = Text(Template(doc));
        foreach (var line in zpl.Split('\n').Where(l => l.StartsWith("^FX", StringComparison.Ordinal)))
        {
            var inner = line["^FX".Length..^"^FS".Length];
            Assert.DoesNotContain('^', inner);
            Assert.DoesNotContain('~', inner);
        }
        Assert.Contains("FN1 FDA?B?C FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_mit_Werten_wird_ein_Feld_des_Objekts_mit_Hinweis()
    {
        var doc = Versand();
        doc.Items.Add(new TextItem { Id = "zeile", Name = "Zeile", Content = "Nr. {Nr} für {Name}", X = 2, Y = 20, FontHeightMm = 2 });
        var result = Template(doc);
        string zpl = Text(result);
        Assert.Contains("^FX FN21 = Zeile (Nr. {Nr} für {Name})^FS", zpl, StringComparison.Ordinal);
        var field = result.Fields.Single(f => f.Number == 21);
        Assert.Equal("Nr. 123 für Muster", field.Sample);
        Assert.Contains(result.Notes, n => n == string.Format(ExportStrings.Export_Template_NoteWholeObject, "FN21 Zeile"));
    }

    [Fact]
    public void Hinweise_zu_Zaehlern_Grafik_weiteren_Etiketten_und_Formularen()
    {
        var doc = Versand();
        doc.Variables.Add(new CounterVariable { Name = "Lfd", Start = 1, Digits = 3 });
        doc.Items.Add(new TextItem { Id = "lfd", Content = "{Lfd}", X = 30, Y = 2, FontHeightMm = 3 });
        doc.Items.Add(new TextItem { Id = "grafik", Name = "Grafiktext", Content = "{Name}", Font = TextFont.Graphic, X = 30, Y = 8, FontHeightMm = 3 });
        doc.Labels.Add(new LabelDefinition { Id = "label-2", Name = "Zweites" });
        doc.Forms.Add(new FormDefinition { Id = "station", Name = "Station" });
        var result = Template(doc);
        Assert.Contains(string.Format(ExportStrings.Export_Template_NoteCalculated, "Lfd"), result.Notes);
        Assert.Contains(string.Format(ExportStrings.Export_Template_NoteGraphic, "Grafiktext"), result.Notes);
        Assert.Contains(string.Format(ExportStrings.Export_Template_NoteOtherLabels, "Versand 1", 2), result.Notes);
        Assert.Contains(ExportStrings.Export_Template_NoteForms, result.Notes);
        // Die Grafik geht mit dem Vorschauwert in die Vorlage, nicht als Feld
        Assert.DoesNotContain(result.Fields, f => f.ItemId == "grafik");
    }

    [Fact]
    public void Ohne_Datenquellen_keine_Felder_mit_Hinweis()
    {
        var doc = new LabelDocument { Items = [new TextItem { Id = "t", Content = "Fest", X = 2, Y = 2, FontHeightMm = 3 }] };
        var result = Template(doc);
        Assert.Empty(result.Fields);
        Assert.Contains(ExportStrings.Export_Template_NoFields, result.Notes);
        Assert.Contains("^FX plakette-template 1^FS", Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public void Andere_Druckersprache_oder_ganze_Grafik_ist_keine_Vorlage()
    {
        var epl = Versand();
        epl.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Epl2 };
        Assert.False(ZplTemplate.IsSupported(epl));
        var error = Assert.Throws<ZplException>(() => Template(epl));
        Assert.Contains("EPL2", error.Message, StringComparison.Ordinal);

        var graphic = Versand();
        graphic.Setup.Printer = new PrinterBinding { WholeLabelAsGraphic = true };
        Assert.Equal(ExportStrings.Export_Template_WholeGraphic, ZplTemplate.Refusal(graphic));
        Assert.True(ZplTemplate.IsSupported(Versand()));
    }

    [Theory]
    [InlineData("FN1 = Artikelnummer", 1, "Artikelnummer")]
    [InlineData("FN21 = Zeile (Nr. {Nr})", 21, "Zeile")]
    [InlineData(" FN3 =Größe ", 3, "Größe")]
    public void Zuordnung_wird_gelesen(string comment, int number, string name)
    {
        Assert.True(ZplTemplate.TryParseMapping(comment, out int n, out string v));
        Assert.Equal(number, n);
        Assert.Equal(name, v);
    }

    [Theory]
    [InlineData("Kommentar")]
    [InlineData("FN = Name")]
    [InlineData("FN0 = Name")]
    [InlineData("FN2 = 1abc")]
    [InlineData("FNx = Name")]
    public void Keine_Zuordnung(string comment) => Assert.False(ZplTemplate.TryParseMapping(comment, out _, out _));

    [Fact]
    public void Rundweg_ueber_den_ZPL_Import_mit_den_Namen_der_Variablen()
    {
        var doc = Versand();
        doc.Variables.Add(new PromptVariable { Name = "Größe", DefaultValue = "XL" });
        doc.Items.Add(new TextItem { Id = "groesse", Content = "{Größe}", X = 30, Y = 2, FontHeightMm = 3 });
        doc.Items.Add(new TextItem { Id = "nochmal", Content = "{Name}", X = 30, Y = 8, FontHeightMm = 3 });
        var result = ImportZpl(Template(doc).Bytes);

        var label = Assert.Single(result.Document.Labels);
        Assert.Equal(["Name", "Nr", "Größe"], label.Variables.Select(v => v.Name));
        var contents = label.MainPage.Items.OfType<TextItem>().Select(t => t.Content).ToList();
        // Dieselbe Variable in zwei Feldern bleibt eine Variable
        Assert.Equal(2, contents.Count(c => c == "{Name}"));
        Assert.Contains("{Größe}", contents);
        Assert.Equal("{Nr}", Assert.Single(label.MainPage.Items.OfType<BarcodeItem>()).Content);
        // Der Kopf gehört nicht in die Kommentare des Etiketts, steht aber im Bericht
        Assert.True(string.IsNullOrEmpty(label.Comments));
        Assert.Contains(result.Report.Entries, e => e.Code == "template");
    }

    [Fact]
    public void Ohne_Kopf_von_Plakette_bleiben_die_Feldnummern_die_Namen()
    {
        // Der Store von „Im Drucker speichern“ hat keinen Kopf: Variablen FN1, FN11 … wie bisher
        var result = ImportZpl(Store(Versand()));
        Assert.Equal(["FN1", "FN11", "FN12"], Assert.Single(result.Document.Labels).Variables.Select(v => v.Name));

        // Zuordnungen ohne Kennung von Plakette gelten nicht; Kommentare bleiben Kommentare
        var foreign = ImportZpl("^XA^DFR:A.ZPL^FS^FX FN1 = Kunde^FS^FO10,10^A0N,30,30^FN1^FS^XZ");
        var label = Assert.Single(foreign.Document.Labels);
        Assert.Equal("FN1", Assert.Single(label.Variables).Name);
        Assert.Equal("FN1 = Kunde", label.Comments);
    }

    [Fact]
    public void Abruf_einer_Vorlage_setzt_die_Werte_der_benannten_Variablen()
    {
        string zpl = Text(Template(Versand())) + "^XA\n^XFR:VERSAND_1.ZPL^FS\n^FN1^FDMeier^FS\n^PQ1\n^XZ\n";
        var label = Assert.Single(ImportZpl(zpl).Document.Labels);
        Assert.Equal("Meier", ((PromptVariable)label.Variables.Single(v => v.Name == "Name")).DefaultValue);
    }

    [Fact]
    public void Ungueltiger_oder_verdeckender_Name_wird_FN()
    {
        // Ein Name, den schon eine andere Variable trägt (hier ein Zähler aus ^SN), wird nicht übernommen
        var result = ImportZpl("^XA^DFR:A.ZPL^FS^FX plakette-template 1^FS^FX FN1 = 9x^FS^FX FN2 = Kunde^FS^FO10,10^A0N,30,30^FN1^FS^FO10,50^A0N,30,30^FN2^FS^XZ");
        var label = Assert.Single(result.Document.Labels);
        Assert.Equal(["FN1", "Kunde"], label.Variables.Select(v => v.Name));
    }
}
