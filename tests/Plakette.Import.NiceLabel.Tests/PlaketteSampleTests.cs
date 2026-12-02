// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Import.NiceLabel.Mapping;
using P = Plakette.Core.Model;
using PlaketteOptions = Plakette.Core.Extensibility.ImportOptions;
using PReport = Plakette.Core.Extensibility.ImportReport;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Jede Beispieldatei → Plakette-Dokument → .plakette → Laden ohne Verlust; Prüfung und Bericht.</summary>
public sealed class PlaketteSampleTests
{
    public static TheoryData<string> AllSamples => new(Samples.Names);

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void Beispiel_wird_Plakette_Dokument_und_ueberlebt_Speichern_und_Laden(string name)
    {
        var result = PlaketteSupport.ImportSample(name);
        Assert.Equal(P.LabelDocument.CurrentFormatVersion, result.Document.FormatVersion);
        Assert.NotEmpty(result.Document.Labels);
        var loaded = PlaketteSupport.Roundtrip(result.Document);
        // Normalisieren nach dem Laden ändert nichts mehr
        var again = LabelFile.Serialize(loaded);
        LabelValidator.Normalize(loaded);
        Assert.Equal(again, LabelFile.Serialize(loaded));
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void Beispiel_besteht_Pruefung_bis_auf_gemeldete_Faelle(string name)
    {
        var result = PlaketteSupport.ImportSample(name);
        PlaketteSupport.AssertOnlyReportedErrors(result.Document, result.Report);
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void Beispiel_hat_vollstaendigen_Bericht_in_fuenf_Sprachen(string name)
    {
        var result = PlaketteSupport.ImportSample(name);
        var report = result.Report;
        Assert.Equal("nicelabel", report.ImporterId);
        Assert.NotEmpty(report.Entries);
        PlaketteSupport.AssertTranslated(report);

        // Jedes Element der Quelle steht im Bericht
        var source = NiceLabelImporter.Import(Samples.Folder(name)).Document!;
        var locations = report.Entries.Select(e => e.Location ?? "").ToList();
        foreach (var label in source.Labels)
        {
            foreach (var item in label.Designs.SelectMany(d => d.Items).Cast<Model.LabelItem>().Concat(label.Groups).Concat(label.Designs.SelectMany(d => d.Layers)))
                Assert.Contains(locations, l => l.EndsWith("› " + item.Name, StringComparison.Ordinal));
            foreach (var ps in label.PrintScenarios) Assert.Contains(locations, l => l.EndsWith("› " + ps.Name, StringComparison.Ordinal));
        }
        foreach (var v in source.DataSources.Variables) Assert.Contains(locations, l => l.EndsWith("› " + v.Name, StringComparison.Ordinal));
        foreach (var f in source.DataSources.Functions) Assert.Contains(locations, l => l.EndsWith("› " + f.Name, StringComparison.Ordinal));
        foreach (var d in source.DataSources.Databases) Assert.Contains(locations, l => l.EndsWith("› " + d.Name, StringComparison.Ordinal));
        foreach (var f in source.Forms) Assert.Contains(report.Entries, e => e.Code == "form.mapped" && e.Arguments[0] == f.Name);

        // Jedes Objekt des Dokuments hat einen Eintrag mit seiner Kennung
        foreach (var item in PlaketteSupport.AllItems(result.Document))
            Assert.Contains(report.Entries, e => e.ItemId == item.Id);
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void Entpackt_und_als_Container_gleich(string name)
    {
        var container = PlaketteSupport.ImportSample(name);
        var folder = Samples.Folder(name);
        var slnx = Directory.GetFiles(folder, "*.slnx").Single();
        var expanded = LabelImport.ImportFile(PlaketteSupport.Catalog(), slnx, new PlaketteOptions(), CancellationToken.None);
        Assert.Equal(LabelFile.Serialize(container.Document), LabelFile.Serialize(expanded.Document));
    }

    [Fact]
    public void Address_Label_Variablen_Texte_Barcodes()
    {
        var doc = PlaketteSupport.ImportSample("Address_Label").Document;
        var label = doc.Labels.Single();
        Assert.Equal(100, label.Setup.WidthMm);
        Assert.Equal(150, label.Setup.HeightMm);
        Assert.Equal(203, label.Setup.Dpi);
        Assert.Equal(P.DisplayUnit.Centimeter, label.Setup.DisplayUnit);
        Assert.Equal(10, label.Variables.Count);
        // Inhalte der Original-Etiketten (Namen, Werte, Texte) stehen nicht im Quelltext: Objekte nach ihrer Struktur
        // wählen und gegen das gelesene Zwischenmodell prüfen
        var source = NiceLabelImporter.Import(Samples.Folder("Address_Label")).Document!;
        var sourcePhone = source.DataSources.Variables.Single(v => v.PromptOrder == 3);
        var phone = Assert.IsType<PromptVariable>(label.Variables.Single(v => v.Name == LabelScope.Sanitize(sourcePhone.Name, "Variable")));
        var sourceValue = ((Model.StringContents)sourcePhone.DefaultValue!).StringValue;
        Assert.False(string.IsNullOrEmpty(sourceValue));
        Assert.Equal(sourceValue, phone.DefaultValue);
        Assert.False(string.IsNullOrEmpty(phone.Prompt));
        Assert.Equal(sourcePhone.PromptText, phone.Prompt);
        Assert.Equal(3, phone.PromptOrder);
        // Namen mit Leerzeichen werden gültige Namen von Plakette
        var spaced = source.DataSources.Variables.Where(v => v.Name.Contains(' ', StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(spaced);
        foreach (var v in spaced) Assert.Contains(label.Variables, x => x.Name == LabelScope.Sanitize(v.Name, "Variable"));

        var items = label.MainPage.Items;
        var sourceToName = source.Labels.Single().Designs.Single().Items.OfType<Model.TextItem>()
            .First(t => t.Content.Source?.Kind == Model.RefTargetKind.Variable && t.Content.Source.Name?.Contains(' ', StringComparison.Ordinal) == true);
        var toName = Assert.IsType<P.TextItem>(items.Single(i => i.Name == sourceToName.Name));
        Assert.Equal("{" + LabelScope.Sanitize(sourceToName.Content.Source!.Name, "Variable") + "}", toName.Content);
        Assert.Equal(P.TextFont.Printer, toName.Font);
        Assert.Null(toName.PrinterFont);
        Assert.Equal(11 * 25.4 / 72, toName.FontHeightMm, 5);
        Assert.Equal(14.047725, toName.X, 5);
        var multi = Assert.IsType<P.TextItem>(items.Single(i => i.Name == "Text_3"));
        // Mehrzeiliger Text: Zeilen mit LF statt CR LF, sonst wie in der Quelle (die ersten beiden Zeilen)
        var sourceLines = source.Labels.Single().Designs.Single().Items.OfType<Model.TextItem>().Single(t => t.Name == "Text_3").Content.FixedText!
            .Split("\r\n");
        Assert.True(sourceLines.Length > 1);
        Assert.StartsWith(sourceLines[0] + "\n" + sourceLines[1], multi.Content, StringComparison.Ordinal);

        var barcode = items.OfType<P.BarcodeItem>().First(b => b.Symbology == P.Symbology.Code128 && label.Variables.Any(v => "{" + v.Name + "}" == b.Content));
        Assert.Equal(P.Symbology.Code128, barcode.Symbology);
        Assert.Contains(label.Variables, v => "{" + v.Name + "}" == barcode.Content);
        Assert.Equal(P.AnchorPoint.TopCenter, barcode.Anchor);
        Assert.Equal(P.PrintElementMode.AlwaysElement, barcode.PrintMode);

        var line = Assert.IsType<P.LineItem>(items.Single(i => i.Name == "Line"));
        var (start, end) = P.ItemGeometry.LineEndpoints(line);
        Assert.Equal(0, start.X, 4);
        Assert.Equal(25, start.Y, 4);
        Assert.Equal(100.00224, end.X, 4);
        Assert.Single(doc.Assets);
    }

    [Fact]
    public void Wristband_Datenbank_neu_verbinden_Gruppen_und_Bild()
    {
        var result = PlaketteSupport.ImportSample("Wristband GSRN");
        var label = result.Document.Labels.Single();
        Assert.Equal(300, label.Setup.Dpi);
        Assert.Equal(P.PaperKind.Sheet, label.Setup.Paper.Kind);
        Assert.Equal(P.PaperOrientation.Landscape, label.Setup.Paper.Orientation);
        Assert.Equal(30, label.Setup.Layout.MarginLeftMm);
        // Namen der Datenbank, der Tabelle und der Felder aus dem gelesenen Zwischenmodell, nicht aus dem Quelltext
        var source = NiceLabelImporter.Import(Samples.Folder("Wristband GSRN")).Document!;
        var sourceDb = source.DataSources.Databases.Single();
        var sourceFields = sourceDb.DataSets.Single().Fields;
        var file = Path.GetFileName(sourceDb.ServerName!.Replace('\\', '/'));
        var db = label.Databases.Single();
        Assert.Equal(LabelScope.Sanitize(sourceDb.Name, "Database"), db.Name);
        Assert.Equal(DatabaseKind.Excel, db.Kind);
        Assert.True(db.NeedsReconnect);
        Assert.Contains(file, db.ReconnectHint, StringComparison.Ordinal);
        Assert.Equal(file, db.Connection.FilePath);
        Assert.DoesNotContain(db.Connection.Parameters, p => p.Key.Contains("pass", StringComparison.OrdinalIgnoreCase));
        var table = db.Tables.Single();
        Assert.Equal(sourceDb.Reconnect!.Tables.Single(), table.Name);
        // Spalten mit Zeichen außerhalb gültiger Namen behalten die Spalte, bekommen aber einen gültigen Namen
        var plus = sourceFields.First(f => f.FieldName?.Contains('+', StringComparison.Ordinal) == true);
        var gsrn = table.Fields.Single(f => f.Column == plus.FieldName);
        Assert.Equal(LabelScope.Sanitize(plus.FieldName, "Field"), gsrn.Name);
        var date = sourceFields.Single(f => f.FieldType == "System.DateTime");
        Assert.Contains(table.Fields, f => f.Column == date.FieldName && f.Name == LabelScope.Sanitize(date.FieldName, "Field") && f.Type == DatabaseFieldType.Date);
        Assert.Contains(result.Report.Entries, e => e.Code == "database.reconnect" && e.Outcome == ImportOutcome.Missing);

        var concat = Assert.IsType<ConcatenateFunction>(label.Functions.Single());
        // ¼ ist im Barcode FNC1 (B8, DA-624): die Verkettung steht nur im Barcode
        var sourceConcat = Assert.IsType<Model.ConcatenateFunction>(source.DataSources.Functions.Single());
        var fixedPart = ((Model.StringContents)sourceConcat.DataValues[1].Fixed!).StringValue;
        Assert.Matches("^[0-9]+$", fixedPart);
        Assert.Equal([SpecialCharacters.Fnc1.ToString(), fixedPart, "{" + db.Name + "." + gsrn.Name + "}"], concat.Parts);
        Assert.Contains(result.Report.Entries, e => e.Code == "content.fnc" && e.Arguments[0] == "Barcode");
        var barcode = Assert.IsType<P.BarcodeItem>(label.MainPage.Items.Single(i => i.Name == "Barcode"));
        Assert.Equal(P.Symbology.DataMatrix, barcode.Symbology);
        Assert.Equal("{" + concat.Name + "}", barcode.Content);
        Assert.Equal(8, barcode.ModuleWidthDots);

        var groups = label.MainPage.Items.OfType<P.GroupItem>().ToList();
        Assert.Equal(2, groups.Count);
        Assert.All(groups, g => Assert.Equal(4, g.Items.Count));
        // Kinder relativ zum Ursprung der Gruppe: absolute Lage bleibt
        var group = groups.Single(g => g.Name == "Group_1");
        var child = group.Items.Single(i => i.Name == "Text_6");
        Assert.Equal(81.141978, group.X + child.X, 5);
        Assert.Equal(1.219287, group.Y + child.Y, 5);

        var image = Assert.IsType<P.ImageItem>(label.MainPage.Items.Single(i => i.Name == "Picture"));
        var asset = Assert.Single(result.Document.Assets);
        Assert.Equal(asset.Id, image.AssetId);
        Assert.Equal("image/jpeg", asset.MediaType);
        Assert.Equal(P.LabelAssets.IdOf(Convert.FromBase64String(asset.Data)), asset.Id);

        var issues = LabelValidator.Validate(result.Document);
        Assert.Contains(issues, i => i.Code == "database.reconnect" && i.Severity == IssueSeverity.Warning);
        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void GS1_128_Katalog_Kennungen_als_unbestaetigte_Anwendungsbezeichner()
    {
        var result = PlaketteSupport.ImportSample("GS1-128");
        var source = NiceLabelImporter.Import(Samples.Folder("GS1-128")).Document!;
        var sourceGs1 = Assert.IsType<Model.GS1128Function>(source.DataSources.Functions.Single());
        var label = result.Document.Labels.Single();
        var gs1 = Assert.IsType<Gs1Function>(label.Functions.Single());
        Assert.Equal(2, gs1.Elements.Count);
        // Unbestätigte Zuordnung: Kennung 2 mit Prüfziffer = AI 01, Kennung 4 = AI 10 (gemeldet)
        Assert.Equal(["01", "10"], gs1.Elements.Select(e => e.Ai));
        Assert.Equal("{" + LabelScope.Sanitize(sourceGs1.DataValues[0].Value.Source!.Name, "Variable") + "}", gs1.Elements[0].Value);
        Assert.True(gs1.Elements[0].AutoCheckDigit);
        Assert.Equal(2, result.Report.Entries.Count(e => e.Code == "function.gs1.ai.derived" && e.Outcome == ImportOutcome.Approximated));
        PlaketteSupport.AssertOnlyReportedErrors(result.Document, result.Report);
        var barcode = Assert.IsType<P.BarcodeItem>(label.MainPage.Items.Single(i => i.Name == "Barcode_1"));
        Assert.Equal(P.Symbology.Gs1_128, barcode.Symbology);
        Assert.Equal("{" + gs1.Name + "}", barcode.Content);
    }

    [Fact]
    public void Label_Objects_Formen_Drehung_Bild()
    {
        var result = PlaketteSupport.ImportSample("Label Objects");
        var items = result.Document.Labels.Single().MainPage.Items;
        var rect = Assert.IsType<P.RectangleItem>(items.Single(i => i.Name == "Rectangle1"));
        Assert.Equal(45.380353, rect.X, 5);
        Assert.Equal(17.816276, rect.WidthMm, 5);
        var ellipse = Assert.IsType<P.EllipseItem>(items.Single(i => i.Name == "Ellipse1"));
        Assert.Equal(15.27, ellipse.WidthMm, 5);
        Assert.Equal(79.517388 - 7.635, ellipse.X, 5);
        Assert.Equal(P.PrintElementMode.AlwaysGraphic, ellipse.PrintMode);
        var rotated = Assert.IsType<P.TextItem>(items.Single(i => i.Name == "Text_5"));
        Assert.Equal(354.1, rotated.Angle, 5);
        Assert.Equal(P.TextFont.Graphic, rotated.Font);
        Assert.Equal("Arial", rotated.FontFamily);
        Assert.Contains(result.Report.Entries, e => e.Code == "item.rotation.approx" && e.ItemId == rotated.Id);
        var qr = Assert.IsType<P.BarcodeItem>(items.Single(i => i.Name == "Barcode_2"));
        Assert.Equal(P.Symbology.QrCode, qr.Symbology);
        Assert.Equal(P.HumanReadablePosition.None, qr.HumanReadable);
        var image = Assert.IsType<P.ImageItem>(items.Single(i => i.Name == "Picture"));
        Assert.Equal("image/wmf", result.Document.Assets.Single(a => a.Id == image.AssetId).MediaType);
        // Zeichenreihenfolge nach der Z-Reihenfolge der Quelle (Text1 hat 0)
        Assert.Equal("Text1", items[0].Name);
    }

    [Fact]
    public void Druckformular_wird_Huelle_mit_Objekten_und_Aktionen()
    {
        var result = PlaketteSupport.ImportSample("DefaultPrintFormZebraV3_nsln");
        var source = NiceLabelImporter.Import(Samples.Folder("DefaultPrintFormZebraV3_nsln")).Document!;
        var form = Assert.Single(result.Document.Forms);
        Assert.False(string.IsNullOrEmpty(form.Name));
        Assert.Equal(source.Forms.Single().Name, form.Name);
        Assert.Equal(17, form.Objects.Count);
        // Alle Objektarten auf den Katalog von B16
        Assert.All(form.Objects, o => Assert.NotNull(Plakette.Core.Forms.FormCatalog.Object(o.Type)));
        Assert.Equal("957", form.Properties["width"]);
        Assert.Equal("screenCenter", form.Properties["windowPosition"]);
        Assert.Equal("#F1F1F1", form.Properties["backgroundColor"]);
        Assert.Equal("vbscript", form.ScriptLanguage);
        // Objekte nach Art und Rolle gewählt, nicht nach ihren Namen in der Quelle
        var print = form.Objects.Single(o => o.Type == "button" && o.Properties.GetValueOrDefault("isDefault") == "true");
        Assert.NotNull(P.LabelAssets.Find(result.Document, print.Properties["imageAsset"]));
        var open = Assert.Single(Assert.Single(print.Events).Actions);
        Assert.Equal("openLabel", open.Type);
        Assert.Equal(["setPrinter", "redirectToFile", "printLabel"], open.Actions.Select(a => a.Type));
        var printer = open.Actions[0].Parameters["printer"];
        Assert.False(string.IsNullOrEmpty(printer));
        Assert.Contains(printer, Samples.SourceTexts("DefaultPrintFormZebraV3_nsln"));
        Assert.Equal("true", open.Actions[1].Parameters["askFileName"]);
        Assert.Equal("false", open.Actions[1].Parameters["allFollowing"]);
        // Vorschau rechts verankert: linke obere Ecke = Ankerpunkt − Breite
        var preview = form.Objects.Single(o => o.Type == "labelPreview");
        Assert.Equal("topRight", preview.Properties["anchor"]);
        Assert.Equal("right", preview.Properties["positionXEdge"]);
        Assert.Equal("-18", preview.Properties["positionXOffset"]);
        Assert.Equal("399", preview.Properties["left"]);
        var prompt = form.Objects.Single(o => o.Type == "dataInitialization");
        Assert.Equal("bottomLeft", prompt.Properties["anchor"]);
        Assert.Contains(form.Objects, o => o.Type == "printQuantity" && o.Properties["showAdditional"] == "true");
        Assert.Contains(result.Report.Entries, e => e.Code == "form.action.external" && e.Arguments[1] == "openDocument");
        // Was ZD3 erst zur Laufzeit bindet (Etikett der Vorschau, Mengenvariable), meldet der Bericht
        Assert.Contains(result.Report.Entries, e => e.Code == "form.check" && e.ItemId == preview.Id);
        Assert.Contains(result.Report.Entries, e => e.Code == "form.caption.resource");
        Assert.Single(result.Document.Labels);
        Assert.Contains(result.Report.Entries, e => e.Code == "label.placeholder");
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void Ausgabe_enthaelt_kein_Passwort(string name)
    {
        var result = PlaketteSupport.ImportSample(name);
        var json = LabelFile.Serialize(result.Document);
        var report = string.Join('\n', result.Report.Entries.SelectMany(e => e.Arguments.Append(e.Location ?? "")));
        // Ohne Assert.DoesNotContain: dessen Fehlermeldung enthielte das gesuchte Passwort
        Samples.AssertNoSecret(TestContainers.TestPassword, "Dokument/Bericht (Testpasswort)", json, report);
        if (Samples.Password is { } password) Samples.AssertNoSecret(password, "Dokument/Bericht (Passwort der Original-Etiketten)", json, report);
    }

    [Fact]
    public void Bericht_wird_in_jeder_Sprache_beschrieben()
    {
        var result = PlaketteSupport.ImportSample("Wristband GSRN");
        var importer = PlaketteSupport.Catalog().Importers.Single();
        var entry = result.Report.Entries.First(e => e.Code == "database.reconnect");
        var de = PReport.Describe(entry, importer.Messages, CultureInfo.GetCultureInfo("de-DE"));
        var zh = PReport.Describe(entry, importer.Messages, CultureInfo.GetCultureInfo("zh-Hans"));
        var fr = PReport.Describe(entry, importer.Messages, CultureInfo.GetCultureInfo("fr-CH"));
        Assert.Contains("Verbindung neu eingeben", de, StringComparison.Ordinal);
        Assert.Contains("数据库", zh, StringComparison.Ordinal);
        Assert.Contains("connexion", fr, StringComparison.Ordinal);
        Assert.DoesNotContain("database.reconnect", de, StringComparison.Ordinal);
    }
}
