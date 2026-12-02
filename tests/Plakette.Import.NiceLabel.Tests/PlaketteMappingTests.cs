// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Import.NiceLabel.Mapping;
using Plakette.Import.NiceLabel.Security;
using P = Plakette.Core.Model;
using PlaketteOptions = Plakette.Core.Extensibility.ImportOptions;
using PResult = Plakette.Core.Extensibility.ImportResult;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Abbildung der synthetischen Lösung (alle Objekte, 46 Barcode-Arten, alle Datenquellen) auf das Modell 0.2.</summary>
public sealed class PlaketteSyntheticTests
{
    private static readonly Lazy<PResult> Result = new(() => PlaketteSupport.ImportEntries(SyntheticFixture.Build(), "Alles.nlbl"));
    private static P.LabelDefinition Label => Result.Value.Document.Labels.Single();
    private static T Item<T>(string name) where T : P.LabelItem =>
        Assert.IsType<T>(PlaketteSupport.AllItems(Result.Value.Document).Single(i => i.Name == name));

    [Fact]
    public void Rundlauf_Pruefung_und_Bericht()
    {
        PlaketteSupport.Roundtrip(Result.Value.Document);
        PlaketteSupport.AssertOnlyReportedErrors(Result.Value.Document, Result.Value.Report);
        PlaketteSupport.AssertTranslated(Result.Value.Report);
    }

    [Fact]
    public void Alle_46_Barcode_Arten_haben_ein_Plakette_Gegenstueck()
    {
        foreach (var s in Nlbl.Symbologies.All)
        {
            var bc = Item<P.BarcodeItem>("BC_" + s.PluginId);
            Assert.DoesNotContain(Result.Value.Report.Entries, e => e.Code == "barcode.symbology.unknown" && e.ItemId == bc.Id);
            Assert.Contains(Result.Value.Report.Entries, e => e.Code == "barcode.symbology" && e.ItemId == bc.Id);
        }
        Assert.Equal(P.Symbology.Plessey, Item<P.BarcodeItem>("BC_Plessy").Symbology);
        Assert.Equal(P.Symbology.MicroQrCode, Item<P.BarcodeItem>("BC_Mqr").Symbology);
        Assert.Equal(P.Symbology.Ean13Plus5, Item<P.BarcodeItem>("BC_Ean13Addon5").Symbology);
        Assert.Equal(P.Symbology.Gs1DataBar, Item<P.BarcodeItem>("BC_GS1DataBar").Symbology);
        // 375,5 µm bei 300 dpi = 4,43 Punkte → 4, angenähert
        Assert.Equal(4, Item<P.BarcodeItem>("BC_Code128").ModuleWidthDots);
    }

    [Fact]
    public void Einrichtung_Medium_Layout_Drucker_Schneidwerk_ZPL()
    {
        var s = Label.Setup;
        Assert.Equal(100, s.WidthMm);
        Assert.Equal(50, s.HeightMm);
        Assert.Equal(300, s.Dpi);
        Assert.Equal(P.PaperKind.Sheet, s.Paper.Kind);
        Assert.Equal(210, s.Paper.WidthMm);
        Assert.Equal(P.PaperOrientation.Landscape, s.Paper.Orientation);
        Assert.Equal(2, s.Layout.Columns);
        Assert.Equal(5, s.Layout.Rows);
        Assert.Equal(3, s.Layout.HorizontalGapMm);
        Assert.Equal(P.LayoutOrder.Vertical, s.Layout.Order);
        Assert.Equal(P.LayoutCorner.TopRight, s.Layout.StartCorner);
        Assert.NotNull(s.VariableLength);
        Assert.True(s.Rotate180);
        Assert.Equal(P.CutMode.EveryN, s.Cutter!.Mode);
        Assert.Equal(5, s.Cutter.Count);
        Assert.False(s.Print.SendIdenticalAsCopies);
        Assert.Equal(@"C:\aus\druck.prn", s.Print.OutputFile);
        Assert.True(s.Print.AppendToFile);
        Assert.NotNull(s.Print.Recall);
        Assert.Equal("Testdrucker", s.Printer!.PrinterName);
        Assert.Equal("nicelabel.devmodew", s.Printer.DriverDataFormat);
        Assert.Equal(SyntheticFixture.DevModeBase64(), s.Printer.DriverData);
        Assert.Equal("^XA^MMT^XZ", s.ZplBefore!.Code);
        Assert.False(s.ZplAfter!.Enabled);
        Assert.Equal("#EEEEEE", s.Background!.Color);
        Assert.Equal(90, s.Background.Rotation);
        Assert.NotNull(P.LabelAssets.Find(Result.Value.Document, s.Background.AssetId));
        Assert.Equal("Test", Label.Author);
        Assert.Equal("Kommentar", Label.Comments);
        Assert.Equal("2019-02-06T12:00:00", Label.OriginalTimestamp);
    }

    [Fact]
    public void Seiten_Ebenen_Rueckseite_und_Kopf()
    {
        var front = Label.FindPage(P.PageRole.Body, P.PageSide.Front)!;
        var back = Label.FindPage(P.PageRole.Body, P.PageSide.Back)!;
        Assert.NotNull(Label.FindPage(P.PageRole.Header, P.PageSide.Front));
        Assert.Equal("Rahmen", Assert.Single(back.Items).Name);
        var layer = Assert.Single(front.Layers);
        Assert.Equal("Entwurf", layer.Name);
        Assert.False(layer.VisibleInDesigner);
        // Die Gruppe trägt die Ebene ihres Mitglieds „Titel“
        Assert.Equal(layer.Id, front.Items.OfType<P.GroupItem>().Single().LayerId);
    }

    [Fact]
    public void Verschachtelte_Gruppen_relative_Position_Bedingung_Maske()
    {
        var outer = Item<P.GroupItem>("Obergruppe");
        var inner = Assert.IsType<P.GroupItem>(Assert.Single(outer.Items));
        Assert.Equal("Gruppe", inner.Name);
        var title = Item<P.TextItem>("Titel");
        var box = Item<P.TextBoxItem>("Textfeld");
        Assert.Contains(title, inner.Items);
        Assert.Contains(box, inner.Items);
        // Titel: Anker Mitte bei (1, 2) mm absolut
        Assert.Equal(P.AnchorPoint.Center, title.Anchor);
        Assert.Equal(1, outer.X + inner.X + title.X, 6);
        Assert.Equal(2, outer.Y + inner.Y + title.Y, 6);
        Assert.Equal("Zeile 1\nZeile 2", title.Content);
        Assert.Equal(P.TextFont.Printer, title.Font);
        Assert.True(title.Bold);
        Assert.True(title.Italic);
        Assert.Equal(P.ConditionOperator.NotEqual, title.Condition!.Operator);
        Assert.Equal("{Text}", title.Condition.Left);
        Assert.Equal("X", title.Condition.Right);
        Assert.Equal("**-**", title.Rules!.Mask);
        Assert.NotNull(title.Clip);
        // Textfeld: relativ zum Titel (im selben Behälter), Unterkante + 0,5 mm
        Assert.Equal(P.PositionReference.Object, box.RelativeY!.Reference);
        Assert.Equal(title.Id, box.RelativeY.ObjectId);
        Assert.Equal(P.VerticalEdge.Bottom, box.RelativeY.Edge);
        Assert.Equal(0.5, box.RelativeY.OffsetMm);
        Assert.Equal("{Verkettet}", box.Content);
        Assert.False(box.Printable);
        Assert.Equal(P.TextAutoFit.FontSize, box.AutoFit);
        Assert.Equal(P.TextAlign.Justify, box.Alignment);
        Assert.Equal(P.TextContour.TopBevel, box.ContourLeft);
        Assert.Equal(40, box.WidthMm);
    }

    [Fact]
    public void Objektarten_Formen_Bilder_Text_auf_Bogen_Rich_Text()
    {
        var arc = Item<P.ArcTextItem>("Bogen");
        Assert.Equal(45, arc.StartAngle);
        Assert.False(arc.Clockwise);
        var rich = Item<P.RichTextItem>("Rtf");
        Assert.Equal("Hallo", rich.Paragraphs.Single().Runs.Single().Text);
        var rect = Item<P.RectangleItem>("Rahmen");
        Assert.Equal(P.LineStyle.Dotted, rect.OutlineStyle);
        Assert.Equal(P.FillStyle.Gray50, rect.FillStyle);
        Assert.Equal("#808080", rect.FillColor);
        Assert.Equal(2, rect.Rounding);
        Assert.True(rect.Locked);
        var line = Item<P.LineItem>("Schraeg");
        var (start, end) = P.ItemGeometry.LineEndpoints(line);
        Assert.Equal(0, start.X, 6);
        Assert.Equal(3, end.X, 6);
        Assert.Equal(4, end.Y, 6);
        var ellipse = Item<P.EllipseItem>("Kreis");
        Assert.Equal(4, ellipse.X, 6);
        Assert.Equal(2, ellipse.WidthMm);
        Assert.Equal(P.FillStyle.Solid, ellipse.FillStyle);
        Assert.Null(ellipse.FillColor);
        Item<P.InverseItem>("Invers");
        var logo = Item<P.ImageItem>("Logo");
        Assert.Equal(P.DitherMode.FloydSteinberg, logo.DitherMode);
        Assert.True(logo.MirrorHorizontal);
        Assert.Equal(Label.Setup.Background!.AssetId, logo.AssetId);
        Assert.Single(Result.Value.Document.Assets);
        var linked = Item<P.ImageItem>("Verknuepft");
        Assert.Equal("{Text}", linked.Path);
        Assert.Equal(P.ImageFit.Proportional, linked.Fit);
        var linkedBarcode = Item<P.BarcodeItem>("Verknuepfter Barcode");
        Assert.Equal(270, linkedBarcode.Angle);
        // Vierteldrehung: Ankerpunkt oben links wird im gedrehten Rechteck unten links
        Assert.Equal(P.AnchorPoint.BottomLeft, linkedBarcode.Anchor);
        Assert.False(linkedBarcode.ShowStartStop);
        Assert.Equal(3, linkedBarcode.InterCharacterGap);
        var link = Label.Functions.OfType<ObjectLinkFunction>().Single();
        Assert.Equal("{" + link.Name + "}", linkedBarcode.Content);
        Assert.Equal(Item<P.TextItem>("Titel").Id, link.ObjectId);
        Assert.NotNull(Item<P.TextItem>("Datum").ReadFromTag);
        var rfid = PlaketteSupport.AllItems(Result.Value.Document).OfType<P.RfidTagItem>().Single();
        var field = Assert.Single(rfid.Fields);
        Assert.Equal("{Text}", field.Data);
        Assert.Equal(P.RfidLockAction.Lock, field.Lock);
        Assert.Equal(2, field.StartBlock);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "item.unknown" && e.Arguments[0] == "ZukunftsDocumentItem");
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "source.element.unknown" && e.Arguments[0] == "ZukunftsEigenschaft");
        // Unbekanntes bleibt als Rohdaten
        Assert.Contains("ZukunftsDocumentItem", LabelFile.Serialize(Result.Value.Document), StringComparison.Ordinal);
    }

    [Fact]
    public void Variablen_Zaehler_Datum_Waehrung_Auswahl_Sonderquellen()
    {
        var text = Assert.IsType<PromptVariable>(Label.Variables.Single(v => v.Name == "Text"));
        Assert.Equal("abc", text.DefaultValue);
        Assert.Equal("[", text.Prefix);
        Assert.Equal(PaddingMode.Left, text.Padding);
        Assert.Equal("0", text.PadCharacter);
        Assert.Equal(8, text.MaxLength);
        Assert.True(text.Required);
        Assert.Equal(AllowedCharacters.Digits, text.Allowed);
        Assert.Equal(3, text.Multiline!.Lines);
        Assert.True(text.RememberLastValue);
        var counter = Assert.IsType<CounterVariable>(Label.Variables.Single(v => v.Name == "Zaehler"));
        Assert.Equal(1, counter.Start);
        Assert.Equal(3, counter.Digits);
        Assert.Equal(3, counter.Step);
        Assert.Equal(2, counter.RepeatEach);
        Assert.True(counter.RolloverAtLimits);
        Assert.Equal("999", counter.Maximum);
        Assert.Equal("Text", counter.ResetOnChangeOf);
        Assert.Equal(CounterResetKind.Date, counter.DateReset!.Kind);
        Assert.Equal(PrinterResourceUse.IfSupported, counter.PrinterCounter);
        var date = Assert.IsType<PromptVariable>(Label.Variables.Single(v => v.Name == "Datum"));
        Assert.Equal(InputDataType.Date, date.DataType);
        Assert.Equal("dd.MM.yyyy", date.OutputFormat);
        var now = Assert.IsType<DateTimeVariable>(Label.Variables.Single(v => v.Name == "Jetzt"));
        Assert.Equal(DateTimeContent.Time, now.Kind);
        Assert.Equal("HH:mm", now.Format);
        Assert.Equal(2, now.OffsetHours);
        Assert.Equal(PrinterResourceUse.Always, now.PrinterClock);
        var price = Assert.IsType<PromptVariable>(Label.Variables.Single(v => v.Name == "Preis"));
        Assert.Equal(InputDataType.Currency, price.DataType);
        Assert.Equal("€", price.OutputNumberFormat!.CurrencySymbol);
        Assert.Equal(2, price.OutputNumberFormat.Decimals);
        var pick = Assert.IsType<PromptVariable>(Label.Variables.Single(v => v.Name == "Auswahl"));
        Assert.Equal(["A", "B"], pick.Choices);
        Assert.True(pick.ChoicesOnly);
        Assert.Equal("B", pick.DefaultValue);
        var computer = Assert.IsType<SpecialVariable>(Label.Variables.Single(v => v.Name == "ComputerName"));
        Assert.Equal(SpecialValue.ComputerName, computer.Value);
        Assert.Equal("^FN1", text.ZplBefore!.Code);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "variable.zpl" && e.Arguments[0] == "Text");
        // B8: Wert aus einer anderen Datenquelle, abgeschaltet, Inhaltsmaske, Aktionen bei Änderung
        var copy = Label.Variables.Single(v => v.Name == "Kopie");
        Assert.Equal("Text", copy.ValueFrom);
        Assert.False(copy.Enabled);
        Assert.Equal("##-##", copy.Mask);
        Assert.Equal("#", copy.MaskCharacter);
        var action = Assert.Single(copy.OnChange);
        Assert.Equal(Plakette.Core.Forms.FormActionTypes.SetVariable, action.Type);
        Assert.Equal("Preis", action.Parameters["variable"]);
        Assert.Equal("1,50", action.Parameters["value"]);
    }

    [Fact]
    public void Funktionen_und_Datenbanken()
    {
        var concat = Assert.IsType<ConcatenateFunction>(Label.Functions.Single(f => f.Name == "Verkettet"));
        Assert.Equal(["{Text}", "{Daten_csv.Artikel}"], concat.Parts);
        Assert.Equal("-", concat.Separator);
        var sub = Assert.IsType<SubstringFunction>(Label.Functions.Single(f => f.Name == "Teil"));
        Assert.Equal("{Text}", sub.Input);
        Assert.Equal(2, sub.Offset);
        Assert.Equal(3, sub.Length);
        var plus = Assert.IsType<DateOffsetFunction>(Label.Functions.Single(f => f.Name == "Plus"));
        Assert.Equal("7", plus.Days);
        var linear = Assert.IsType<LinearFunction>(Label.Functions.Single(f => f.Name == "Linear"));
        Assert.Equal(LinearOperation.DivideAdd, linear.Operation);
        Assert.Equal(2.5m, linear.Factor);
        var file = Assert.IsType<FileLinkFunction>(Label.Functions.Single(f => f.Name == "Datei"));
        Assert.Equal("text.txt", file.FileName);
        Assert.Equal(FileEncoding.Utf8, file.Encoding);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "function.params" && e.Arguments[0] == "Hibc");
        // Skript über den echten Übersetzer von B8: „import os“ ist nicht übersetzbar, nie ausgeführt
        var script = Assert.IsType<FormulaFunction>(Label.Functions.Single(f => f.Name == "Skript"));
        Assert.Equal("", script.Expression);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "function.script.notTranslated" && e.Outcome == ImportOutcome.Missing && e.Arguments[0] == "Skript");
        var hibc = Assert.IsType<HibcFunction>(Label.Functions.Single(f => f.Name == "Hibc"));
        Assert.Equal(HibcMode.Primary, hibc.Mode);
        Assert.Equal("A123", hibc.LabelerId);
        var gs1 = Assert.IsType<Gs1Function>(Label.Functions.Single(f => f.Name == "GS1"));
        Assert.Equal("01", gs1.Elements.Single().Ai);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "function.gs1.ai.derived" && e.Outcome == ImportOutcome.Approximated);

        var csv = Label.Databases.Single(d => d.Name == "Daten_csv");
        Assert.Equal(DatabaseKind.Csv, csv.Kind);
        Assert.Equal("Daten.csv", csv.Connection.FilePath);
        Assert.Equal(";", csv.TextFile!.Delimiter);
        Assert.Equal(FileEncoding.Utf8, csv.TextFile.Encoding);
        Assert.Equal(RecordSelectionMode.First, csv.Records.Mode);
        Assert.Equal(2, csv.Records.Skip);
        // B9: Filter (Artikel LIKE A% ODER Artikel leer) und Sortierung absteigend
        Assert.Equal(FilterLogic.Or, csv.Filter!.Logic);
        Assert.Equal([FilterOperator.Like, FilterOperator.IsEmpty], csv.Filter.Conditions.Select(x => x.Operator));
        Assert.Equal("A%", csv.Filter.Conditions[0].Value);
        Assert.Equal("Artikel", csv.Filter.Conditions[0].Field);
        Assert.True(Assert.Single(csv.Sort).Descending);
        var odbc = Label.Databases.Single(d => d.Name == "Lager");
        Assert.Equal(DatabaseKind.Odbc, odbc.Kind);
        Assert.Equal("LAGER-DSN", odbc.Connection.Dsn);
        Assert.Equal("leser", odbc.Connection.UserName);
        Assert.True(odbc.NeedsReconnect);
        Assert.Null(odbc.Filter);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "database.filter.raw" && e.Arguments[0] == "Lager");
        Assert.Equal("SELECT * FROM Bestand", odbc.Query);
        var json = LabelFile.Serialize(Result.Value.Document);
        Assert.DoesNotContain("VERSCHLUESSELT", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Plakette_0_2_Erweiterungen_Druck_Text_Bild_Katalog()
    {
        var s = Label.Setup;
        // B11: Anzeigeeinheit Pixel, Name der Etikettenvorlage
        Assert.Equal(P.DisplayUnit.Pixel, s.DisplayUnit);
        Assert.Equal("Eigenes Material", Label.StockName);
        Assert.Contains(Result.Value.Report.Entries, e => e.Code == "label.stock.unknown");
        // B10/B16/B17: Store-Formular, Skriptsprache, Ersatzdrucker, Windows-Modus, Schneiden nach dem letzten Etikett
        Assert.True(Label.UseStoreForm);
        Assert.Equal("python", Label.ScriptLanguage);
        Assert.True(s.Printer!.WholeLabelAsGraphic);
        var alt = Assert.Single(s.AlternativePrinters);
        Assert.Equal("Ersatzdrucker", alt.PrinterName);
        Assert.Equal(P.PrinterLanguage.Zpl, alt.Language);
        Assert.Equal("Ersatz", alt.Options["nicelabel.scenario"]);
        Assert.True(s.Cutter!.CutAfterLast);
        Assert.True(s.Print.Recall!.InternalElementsOnly);
        // B5: Breitenfaktor und Abstände
        var title = Item<P.TextItem>("Titel");
        Assert.Equal(150, title.FontScalePercent);
        Assert.Null(title.FontWidthMm);
        Assert.Equal(0.5, title.CharacterSpacingMm);
        // B7: Beschnittkonturen am Bild, automatische Rasterung
        var logo = Item<P.ImageItem>("Logo");
        Assert.Equal(2, logo.ClipContours!.Count);
        Assert.Equal(1, logo.ClipContours[0][1].X, 6);
        Assert.Equal(P.DitherMode.Auto, Item<P.ImageItem>("Verknuepft").DitherMode);
        // B10: EPC-Header und Kennung der Kodierung, Treibereinstellungen des Tags
        var rfid = PlaketteSupport.AllItems(Result.Value.Document).OfType<P.RfidTagItem>().Single();
        Assert.Equal("30", rfid.Fields.Single().EpcHeader);
        Assert.Equal("nicelabel:7", rfid.Fields.Single().EncodingId);
        Assert.Equal("3", rfid.PrinterSettings["settings.NumberOfRetries"]);
    }

    [Fact]
    public void Skript_wird_mit_Uebersetzung_zur_Formel_und_nie_ausgefuehrt()
    {
        var engine = FormulaEngines.Current;
        var translator = FormulaEngines.Translator;
        try
        {
            FormulaEngines.Use(null, new FakeTranslator());
            var result = PlaketteSupport.ImportEntries(SyntheticFixture.Build(), "Alles.nlbl");
            var script = Assert.IsType<FormulaFunction>(result.Document.Labels.Single().Functions.Single(f => f.Name == "Skript"));
            Assert.Equal("\"1\"", script.Expression);
            Assert.Contains(result.Report.Entries, e => e.Code == "function.script.translated" && e.Outcome == ImportOutcome.Approximated);
        }
        finally
        {
            FormulaEngines.Use(engine, translator);
        }
    }

    private sealed class FakeTranslator : IScriptTranslator
    {
        public ScriptTranslation Translate(string script, ScriptLanguage language) =>
            language == ScriptLanguage.Python && script.Contains("Result.Value = '1'", StringComparison.Ordinal)
                ? new ScriptTranslation("\"1\"", null)
                : new ScriptTranslation(null, "script.unsupported");
    }
}

/// <summary>Modul, Schnittstelle, geheime Werte, .lbl/.xff, Befehlszeile, Texte.</summary>
public sealed class PlaketteModuleTests
{
    [Fact]
    public void Modul_laesst_sich_aus_dem_Programmordner_laden()
    {
        var catalog = new ModuleCatalog();
        catalog.LoadModule(Path.Combine(AppContext.BaseDirectory, "Plakette.Import.NiceLabel.dll"));
        Assert.Empty(catalog.Problems);
        Assert.Contains("Plakette.Import.NiceLabel", catalog.Modules);
        var importer = Assert.Single(catalog.Importers);
        Assert.Equal("nicelabel", importer.Id);
        Assert.Contains(".nlbl", importer.Extensions);
        Assert.Contains(".lbl", importer.Extensions);
        Assert.False(string.IsNullOrEmpty(importer.DisplayName));
        Assert.True(LabelImport.HasImporterFor(catalog, "x.nlbl"));
        Assert.NotNull(catalog.FindImporter("x.nlbl", "PK\x03\x04"u8));
        Assert.Null(catalog.FindImporter("x.nlbl", "SAMPLE"u8));
        Assert.NotNull(catalog.FindImporter("x.lbl", new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }));
    }

    [Fact]
    public void Container_Passwort_aus_geheimen_Werten_nie_in_Meldungen()
    {
        const string custom = "Eigenes-OEM-Passwort-123";
        var data = TestContainers.Zip(TestContainers.Minimal(), custom);
        var store = new MemorySecretStore();
        // Ohne Passwort: kein eingebauter Rückfall, sondern ein maschinenlesbarer Grund mit dem Schlüssel des Geheimnisses
        var ex = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(data, "oem.nlbl", new PlaketteOptions { Culture = CultureInfo.GetCultureInfo("de") }));
        Assert.Equal(ImportProblem.PasswordRequired, ex.Problem);
        Assert.Equal("nicelabel", ex.ImporterId);
        Assert.Equal(NiceLabelLabelImporter.ZipPasswordKey, ex.SecretKey);
        Assert.Contains("Standardpasswort des Herstellers", ex.Message, StringComparison.Ordinal);
        // Falsches Passwort: eigener Grund, Meldung ohne das Passwort
        store.Set("nicelabel", NiceLabelLabelImporter.ZipPasswordKey, "ganz-falsch-4711");
        var wrong = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(data, "oem.nlbl", new PlaketteOptions { Secrets = store, Culture = CultureInfo.GetCultureInfo("de") }));
        Assert.Equal(ImportProblem.PasswordWrong, wrong.Problem);
        Assert.Equal(NiceLabelLabelImporter.ZipPasswordKey, wrong.SecretKey);
        Assert.DoesNotContain("ganz-falsch-4711", wrong.Message, StringComparison.Ordinal);
        store.Set("nicelabel", NiceLabelLabelImporter.ZipPasswordKey, custom);
        var ok = PlaketteSupport.ImportBytes(data, "oem.nlbl", new PlaketteOptions { Secrets = store });
        Assert.Equal("Test", ok.Document.Labels.Single().Name);
        var json = LabelFile.Serialize(ok.Document);
        Assert.DoesNotContain(custom, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ok.Report.Entries.SelectMany(e => e.Arguments.Append(e.Location ?? "")), a => a.Contains(custom, StringComparison.Ordinal));
    }

    [Fact]
    public void Kaputte_und_zu_grosse_Dateien_werden_abgelehnt()
    {
        var culture = new PlaketteOptions { Culture = CultureInfo.GetCultureInfo("en") };
        Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes([.. "PK\x03\x04"u8, 1, 2, 3], "kaputt.nlbl", culture));
        var big = TestContainers.Zip(TestContainers.Minimal());
        var tooLarge = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(big, "gross.nlbl", new PlaketteOptions { MaxInputBytes = 100 }));
        Assert.NotNull(tooLarge.Message);
        // Pfad mit „..“ im Container: Eintrag ignoriert und gemeldet
        var entries = TestContainers.Minimal();
        entries["../../boese"] = [1];
        var result = PlaketteSupport.ImportEntries(entries);
        Assert.Contains(result.Report.Entries, e => e.Code == "source.container.path");
    }

    [Fact]
    public void Lbl_Kopf_und_Texte_Rest_als_nicht_uebernommen()
    {
        var data = new CfbBuilder()
            .Add("Contents", LblTests.Contents(texts: ["Versandetikett", "Grüße", "Müller"]))
            .Add("V2R5 Data", BitConverter.GetBytes((short)21))
            .Add("Embedded Graphics Data", new byte[100])
            .Build();
        var result = PlaketteSupport.ImportBytes(data, "alt.lbl");
        var label = result.Document.Labels.Single();
        Assert.Equal("Versandetikett", label.Name);
        Assert.Equal("Müller", label.Author);
        Assert.Equal("Grüße", label.Comments);
        Assert.Contains(result.Report.Entries, e => e.Code == "source.lbl.content" && e.Outcome == ImportOutcome.Missing);
        Assert.Contains(result.Report.Entries, e => e.Code == "source.lbl.stream.known" && e.Arguments[0] == "Embedded Graphics Data");
        Assert.Contains(result.Report.Entries, e => e.Code == "source.lbl.header");
        Assert.DoesNotContain(LabelValidator.Validate(result.Document), i => i.Severity == IssueSeverity.Error);
        PlaketteSupport.Roundtrip(result.Document);
        PlaketteSupport.AssertTranslated(result.Report);
    }

    [Fact]
    public void Lbl_mit_Nutzungssperre_oder_Passwort_wird_abgelehnt()
    {
        var locked = new CfbBuilder()
            .Add("Contents", LblTests.Contents("NiceLabel"))
            .Add("Label Usage Data", [1, 2, 3])
            .Build();
        var ex = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(locked, "gesperrt.lbl", new PlaketteOptions { Culture = CultureInfo.GetCultureInfo("de") }));
        Assert.Contains("Nutzungssperre", ex.Message, StringComparison.Ordinal);
        var protectedLbl = LblTests.ProtectedLbl("geheim", "ABCD");
        // Ohne Prüfschlüssel lässt sich kein Passwort prüfen: gewöhnlicher Fehler, keine Nachfrage
        var noKey = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(protectedLbl, "schutz.lbl"));
        Assert.Equal(ImportProblem.None, noKey.Problem);
        var store = new MemorySecretStore();
        // Prüfschlüssel mit falscher Länge: nicht prüfbar, also keine Nachfrage und kein „Passwort falsch“
        store.Set("nicelabel", NiceLabelLabelImporter.LblKeyKey, "ABC");
        store.Set("nicelabel", NiceLabelLabelImporter.LabelPasswordKey, "geheim");
        var badKey = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(protectedLbl, "schutz.lbl", new PlaketteOptions { Secrets = store }));
        Assert.Equal(ImportProblem.None, badKey.Problem);
        store.Remove("nicelabel", NiceLabelLabelImporter.LabelPasswordKey);
        store.Set("nicelabel", NiceLabelLabelImporter.LblKeyKey, "ABCD");
        var required = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(protectedLbl, "schutz.lbl", new PlaketteOptions { Secrets = store }));
        Assert.Equal((ImportProblem.PasswordRequired, NiceLabelLabelImporter.LabelPasswordKey), (required.Problem, required.SecretKey));
        store.Set("nicelabel", NiceLabelLabelImporter.LabelPasswordKey, "falsch-1234");
        var wrong = Assert.Throws<LabelImportException>(() => PlaketteSupport.ImportBytes(protectedLbl, "schutz.lbl", new PlaketteOptions { Secrets = store }));
        Assert.Equal((ImportProblem.PasswordWrong, NiceLabelLabelImporter.LabelPasswordKey), (wrong.Problem, wrong.SecretKey));
        Assert.DoesNotContain("falsch-1234", wrong.Message, StringComparison.Ordinal);
        store.Set("nicelabel", NiceLabelLabelImporter.LabelPasswordKey, "geheim");
        var ok = PlaketteSupport.ImportBytes(protectedLbl, "schutz.lbl", new PlaketteOptions { Secrets = store });
        Assert.Contains(ok.Report.Entries, e => e.Code == "source.lbl.password");
        Assert.DoesNotContain("geheim", LabelFile.Serialize(ok.Document), StringComparison.Ordinal);
    }

    [Fact]
    public void Xff_Formular_wird_Huelle_mit_Variablen()
    {
        const string xff = """
            <?xml version="1.0" encoding="utf-8"?>
            <Form>
              <General><FileVersion>6</FileVersion><Locked>False</Locked></General>
              <Window><Width>640</Width><Height>480</Height></Window>
              <Variables><PromptVariable><Name>Menge</Name></PromptVariable></Variables>
              <Objects>
                <Button><Name>Drucken</Name><EventActions><OnClick><Action><Type>VBScript</Type><Script>MsgBox "hi"</Script></Action></OnClick></EventActions></Button>
              </Objects>
            </Form>
            """;
        var result = PlaketteSupport.ImportBytes(Encoding.UTF8.GetBytes(xff), "alt.xff");
        var form = Assert.Single(result.Document.Forms);
        Assert.Equal("alt", form.Name);
        var button = Assert.Single(form.Objects);
        Assert.Equal(Plakette.Core.Forms.FormObjectTypes.Button, button.Type);
        Assert.Equal("Menge", Assert.Single(result.Document.SolutionVariables).Name);
        var script = Assert.Single(Assert.Single(button.Events).Actions);
        Assert.Equal(Plakette.Core.Forms.FormActionTypes.ExecuteScript, script.Type);
        Assert.Equal("vbscript", script.Parameters["scriptLanguage"]);
        Assert.Equal("MsgBox \"hi\"", script.Parameters["script"]);
        PlaketteSupport.AssertOnlyReportedErrors(result.Document, result.Report);
        PlaketteSupport.Roundtrip(result.Document);
        PlaketteSupport.AssertTranslated(result.Report);
    }

    [Fact]
    public void Gruppe_ueber_Vorder_und_Rueckseite_verliert_kein_Objekt_und_freie_Drehung_ist_exakt()
    {
        const string a = "a1000000-0000-0000-0000-000000000001", b = "a1000000-0000-0000-0000-000000000002";
        var format = $"""
            <PageLayout Type="SingleFormatLayout"><ElementWidth>80000</ElementWidth><ElementHeight>40000</ElementHeight></PageLayout>
            <DocumentDesigns><DocumentDesign Type="FormatDocumentDesign"><Name>Fläche</Name><Width>80000</Width><Height>40000</Height><Items>
              <Item Type="RectangleDocumentItem"><Id>{a}</Id><Name>Vorn</Name>
                <Geometry Type="RectGeometry"><Left>10000</Left><Top>10000</Top><Width>20000</Width><Height>10000</Height><Rotation>90</Rotation></Geometry>
                <Thickness>500</Thickness><LineStyle>1</LineStyle></Item>
              <Item Type="RectangleDocumentItem"><Id>{b}</Id><Name>Hinten</Name><IsItemOnBackSide>True</IsItemOnBackSide>
                <Geometry Type="RectGeometry"><Left>0</Left><Top>0</Top><Width>10000</Width><Height>10000</Height><Rotation>45</Rotation></Geometry>
                <Thickness>500</Thickness><LineStyle>1</LineStyle></Item>
            </Items></DocumentDesign></DocumentDesigns>
            <GroupedItems><Item Type="SolutionItemReferenceCollectionWrapper"><Id>a1000000-0000-0000-0000-0000000000a0</Id><Name>Beide</Name>
              <SolutionItemReferences><Item Type="SolutionItemReference"><Id>{a}</Id></Item><Item Type="SolutionItemReference"><Id>{b}</Id></Item></SolutionItemReferences>
            </Item></GroupedItems>
            """;
        var result = PlaketteSupport.ImportEntries(TestContainers.Minimal(format));
        var label = result.Document.Labels.Single();
        var group = Assert.IsType<P.GroupItem>(Assert.Single(label.FindPage(P.PageRole.Body, P.PageSide.Front)!.Items));
        var front = Assert.IsType<P.RectangleItem>(Assert.Single(group.Items));
        // 90° um die obere linke Ecke (10/10): Plakette-Anker oben rechts bei 10/10
        Assert.Equal(90, front.Angle);
        Assert.Equal(P.AnchorPoint.TopRight, front.Anchor);
        Assert.Equal(10, group.X + front.X, 6);
        Assert.Equal(10, group.Y + front.Y, 6);
        var back = Assert.IsType<P.RectangleItem>(Assert.Single(label.FindPage(P.PageRole.Body, P.PageSide.Back)!.Items));
        Assert.Equal("Hinten", back.Name);
        // 45° um 0/0: umschließendes Rechteck links bei −√50 ≈ −7,071 mm, oben bei 0
        Assert.Equal(P.AnchorPoint.TopLeft, back.Anchor);
        Assert.Equal(-Math.Sqrt(50), back.X, 5);
        Assert.Equal(0, back.Y, 5);
        Assert.Contains(result.Report.Entries, e => e.Code == "group.member.otherPage");
        PlaketteSupport.AssertOnlyReportedErrors(result.Document, result.Report);
        PlaketteSupport.Roundtrip(result.Document);
    }

    [Fact]
    public void Rtf_wird_in_Absaetze_und_Stuecke_gelesen()
    {
        const string rtf = @"{\rtf1\ansi{\fonttbl{\f0\fswiss Arial;}{\f1 Courier New;}}{\colortbl;\red255\green0\blue0;}" +
                           @"\pard\qc\f0\fs24 Hallo {\b fett}\par\pard\f1\fs20\cf1 rot \'e4\u8364?\par}";
        var paragraphs = RtfReader.Read(rtf, "Inter", 4);
        Assert.Equal(2, paragraphs.Count);
        Assert.Equal(P.TextAlign.Center, paragraphs[0].Alignment);
        Assert.Equal(["Hallo ", "fett"], paragraphs[0].Runs.Select(r => r.Text));
        Assert.True(paragraphs[0].Runs[1].Bold);
        Assert.Equal("Arial", paragraphs[0].Runs[0].FontFamily);
        Assert.Equal(12 * 25.4 / 72, paragraphs[0].Runs[0].FontHeightMm, 5);
        var red = paragraphs[1].Runs.Single();
        Assert.Equal("rot ä€", red.Text);
        Assert.Equal("#FF0000", red.Color);
        Assert.Equal("Courier New", red.FontFamily);
        Assert.Equal(P.TextAlign.Left, paragraphs[1].Alignment);
    }

    [Fact]
    public void Namen_werden_gueltig_und_eindeutig()
    {
        Assert.Equal("Order_No", Mapping.LabelScope.Sanitize("Order No", "V"));
        Assert.Equal("Order_Data", Mapping.LabelScope.Sanitize("'Order Data$'", "V"));
        Assert.Equal("_1abc", Mapping.LabelScope.Sanitize("1abc", "V"));
        Assert.Equal("V", Mapping.LabelScope.Sanitize("+++", "V"));
        Assert.Equal(50, Mapping.LabelScope.Sanitize(new string('a', 80), "V").Length);
        Assert.True(Variable.IsValidName(Mapping.LabelScope.Sanitize("Größe (mm)", "V")));
    }

    [Fact]
    public void Jeder_Code_hat_Texte_in_fuenf_Sprachen_mit_gleichen_Platzhaltern()
    {
        Assert.Equal(["es", "fr", "zh-Hans"], Messages.MachineTranslated);
        foreach (var (code, texts) in Messages.Catalog)
        {
            Assert.Equal(5, texts.Length);
            Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t), code));
            var expected = Placeholders(texts[0]);
            foreach (var t in texts) Assert.True(expected.SetEquals(Placeholders(t)), $"{code}: Platzhalter weichen ab");
        }
        // Jeder Code im Quelltext steht im Katalog
        string? root = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null && root is null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Plakette.Import.NiceLabel"))) root = Path.Combine(d.FullName, "src", "Plakette.Import.NiceLabel");
        Assert.NotNull(root);
        var pattern = new Regex("\"((?:source|label|setup|printer|print|page|layer|group|item|text|barcode|shape|inverse|image|rfid|variable|special|function|database|data|form|content|name|reference)\\.[A-Za-z0-9.]+)\"");
        var used = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => pattern.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).ToHashSet();
        Assert.NotEmpty(used);
        foreach (var code in used) Assert.True(Messages.Catalog.ContainsKey(code), $"Code ohne Text: {code}");
        foreach (var failure in Enum.GetNames<ImportFailure>()) Assert.True(Messages.Catalog.ContainsKey("failure." + failure), failure);
    }

    private static HashSet<string> Placeholders(string text) => Regex.Matches(text, @"\{(\d+)\}").Select(m => m.Groups[1].Value).ToHashSet();
}
