// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Serialization;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Jedes Original-Etikett (optional, PLAKETTE_NLBL_SAMPLES): entpackt (.slnx) und als nachgebauter Container (.nlbl/.nsln).</summary>
public sealed class SampleTests
{
    public static TheoryData<string> AllSamples => new(Samples.Names);

    private static ImportResult Slnx(string name) => NiceLabelImporter.Import(Samples.Folder(name));

    private static ImportResult Container(string name)
    {
        var ext = name.EndsWith("_nsln", StringComparison.Ordinal) ? ".nsln" : ".nlbl";
        return TestContainers.ImportZip(Samples.Entries(name), name + ext);
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void Beispiel_wird_entpackt_und_als_Container_gleich_gelesen(string name)
    {
        var a = Slnx(name);
        var b = Container(name);
        Assert.True(a.Succeeded, a.Message);
        Assert.True(b.Succeeded, b.Message);
        Assert.Equal(Normalize(a.Document!), Normalize(b.Document!));
        Assert.Equal(a.Report.Entries.Select(e => (e.Status, e.Subject, e.Reason)), b.Report.Entries.Select(e => (e.Status, e.Subject, e.Reason)));
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void Beispiel_hat_vollstaendigen_Bericht_ohne_unbekannte_Elemente(string name)
    {
        var r = Container(name);
        Assert.True(r.Succeeded, r.Message);
        Assert.NotEmpty(r.Report.Entries);
        Assert.DoesNotContain(r.Report.Entries, e => e.Reason.Contains("unbekannt", StringComparison.Ordinal));
        Assert.DoesNotContain(r.Report.Entries, e => e.Category == ReportCategory.Verweis && e.Status == ReportStatus.NichtUebernommen);
        Assert.All(r.Report.Entries, e => Assert.False(string.IsNullOrWhiteSpace(e.Reason)));
        var text = ReportText.Format(r);
        Assert.Contains("Übernommen:", text, StringComparison.Ordinal);
        var json = JsonNode.Parse(ImportJson.Serialize(r.Report))!;
        Assert.Equal(r.Report.Entries.Count, json["entries"]!.AsArray().Count);
    }

    [Fact]
    public void Address_Label_Variablen_Texte_Bilder_Barcodes()
    {
        var doc = Container("Address_Label").Document!;
        Assert.Equal(46, doc.Solution.FileVersion);
        Assert.Equal(SolutionType.Label, doc.Solution.SolutionType);
        Assert.Equal(10, doc.DataSources.Variables.Count);
        // Inhalte der Original-Etiketten (Namen, Werte, Texte) stehen nicht im Quelltext: Objekte nach ihrer Struktur
        // wählen und Werte gegen die Quelle prüfen
        var source = Samples.SourceTexts("Address_Label");
        var phone = doc.DataSources.Variables.Single(v => v.PromptOrder == 3);
        var phoneValue = ((StringContents)phone.DefaultValue!).StringValue;
        Assert.False(string.IsNullOrEmpty(phoneValue));
        Assert.Contains(phoneValue, source);
        Assert.False(phone.IsMultiline);
        Assert.False(string.IsNullOrEmpty(phone.PromptText));
        Assert.Contains(phone.PromptText, source);
        Assert.Equal(VariableType.String, phone.Kind);
        Assert.Contains(doc.DataSources.Variables, v => v.DefaultValue is null);

        var label = Assert.Single(doc.Labels);
        Assert.Equal(100000, label.Media.Width);
        Assert.Equal(150000, label.Media.Height);
        Assert.Equal(MediaType.Roll, label.Media.Type);
        Assert.Equal(MeasurementUnit.Centimeter, label.Media.MediaUnit);
        Assert.Equal(1000, label.PageLayout.HorizontalRadius);
        var items = label.Designs.Single().Items;
        var multiline = items.OfType<TextItem>().Single(t => t.Name == "Text_3");
        // Mehrzeiliger fester Text: Zeilen mit CR LF getrennt, wörtlich aus der Quelle
        var lines = multiline.Content.FixedText!.Split("\r\n");
        Assert.True(lines.Length > 1 && lines[0].Length > 0);
        Assert.Contains(source, t => t.Contains(lines[0], StringComparison.Ordinal) && t.Contains(lines[1], StringComparison.Ordinal));
        var toName = items.OfType<TextItem>().First(t => t.Content.Source?.Kind == RefTargetKind.Variable);
        Assert.Contains(doc.DataSources.Variables, v => v.Name == toName.Content.Source!.Name);
        Assert.Equal("ZEBRA 0", toName.Font.Name);
        Assert.True(toName.Font.IsLikelyPrinterFont);
        var pic = items.OfType<GraphicItem>().Single();
        Assert.Equal("png", pic.Embedded!.DetectedFormat);
        var bc = items.OfType<BarcodeItem>().First(b => b.Barcode.SymbologyId == "Code128" && b.Content.Source?.Kind == RefTargetKind.Variable);
        Assert.Equal("Code128", bc.Barcode.SymbologyId);
        Assert.Equal(RefTargetKind.Variable, bc.Content.Source!.Kind);
        var printer = label.PrintScenarios.Single().Printer!;
        Assert.Equal(203, printer.Dpi);
        Assert.Equal("devmode", printer.DpiSource);
        Assert.Equal(1000, printer.DevMode!.PaperWidth);
        Assert.Equal(1500, printer.DevMode.PaperLength);
        Assert.Equal(10011, printer.DevMode.DriverExtra);
        Assert.Equal(PrintRotationType.Normal, label.PrintScenarios[0].PrintRotation);
        Assert.Equal(CutterProcessingType.None, label.PrintScenarios[0].Cutter!.CutterProcessingType);
    }

    [Fact]
    public void GS1_128_Funktion_mit_Anwendungsbezeichnern_und_Gruppe()
    {
        var doc = Container("GS1-128").Document!;
        var f = Assert.IsType<GS1128Function>(Assert.Single(doc.DataSources.Functions));
        Assert.Equal(2, f.DataValues.Count);
        Assert.Equal(2, f.DataValues[0].ApplicationIdentifierId);
        Assert.True(f.DataValues[0].AutoCheckDigitCalculation);
        // Beide Werte verweisen auf Variablen des Etiketts (Namen aus der Quelle, nicht aus dem Quelltext)
        Assert.All(f.DataValues, d => Assert.Contains(doc.DataSources.Variables, v => v.Name == d.Value.Source!.Name));
        Assert.Equal(2, f.DataValues.Select(d => d.Value.Source!.Name).Distinct().Count());
        var gtin = doc.DataSources.Variables.Single(v => v.Name == f.DataValues[0].Value.Source!.Name);
        Assert.Equal(13, gtin.Constraints!.Length);
        Assert.True(gtin.Constraints.FixedLength);
        Assert.Equal("", gtin.PromptText);

        var label = doc.Labels.Single();
        var bc = label.Designs[0].Items.OfType<BarcodeItem>().Single(b => b.Barcode.SymbologyId == "GS1128");
        Assert.Equal(RefTargetKind.Function, bc.Content.Source!.Kind);
        Assert.True(bc.Barcode.HasQuietZones);
        Assert.Equal(HumanInterpretationPosition.NoInterpretation, bc.Barcode.HumanInterpretationPosition);
        var group = Assert.Single(label.Groups);
        Assert.Equal(3, group.Members.Count);
        Assert.All(group.Members, m => Assert.Equal(RefTargetKind.DocumentItem, m.Kind));
        Assert.Equal(DeviceObjectsUsageType.DoNotUseDeviceObject, group.UsageType);
    }

    [Fact]
    public void Label_Objects_alle_Objekttypen_und_RFID()
    {
        var label = Container("Label Objects").Document!.Labels.Single();
        var source = Samples.SourceTexts("Label Objects");
        var items = label.Designs.Single().Items;
        Assert.Contains(items, i => i is LineItem);
        Assert.Contains(items, i => i is RectangleItem);
        var ellipse = items.OfType<EllipseItem>().Single();
        Assert.Equal(DeviceObjectsUsageType.DoNotUseDeviceObject, ellipse.UsageType);
        Assert.Equal(7635, ((EllipseGeometry)ellipse.Geometry!).RadiusX);
        var rotated = items.OfType<TextItem>().Single(t => t.Name == "Text_5");
        Assert.Equal(354.1, rotated.Geometry!.Rotation, 3);
        Assert.Equal("Arial", rotated.Font.Name);
        Assert.False(rotated.Font.IsLikelyPrinterFont);
        var dashed = items.OfType<LineItem>().Single(l => l.Name == "Line");
        Assert.Equal(LineStyles.Dash, dashed.LineStyle);
        Assert.Equal(800, dashed.Thickness);
        var qr = items.OfType<BarcodeItem>().Single(b => b.Barcode.SymbologyId == "QR");
        Assert.Equal(932, qr.Barcode.CodePage);
        Assert.True(qr.Barcode.Is2D);
        Assert.Equal(QrErrorCorrectionLevel.LevelL, qr.Barcode.Qr!.ErrorCorrectionLevel);
        var upc = items.OfType<BarcodeItem>().Single(b => b.Barcode.SymbologyId == "UpcA");
        Assert.True(upc.Barcode.HasDescenderBars);
        Assert.Matches("^[0-9]{11,12}$", upc.Content.FixedText);
        Assert.Contains(upc.Content.FixedText!, source);
        var wmf = items.OfType<GraphicItem>().Single(g => g is not BackgroundItem);
        Assert.Equal("wmf", wmf.Embedded!.DetectedFormat);
        Assert.EndsWith(".wmf", wmf.GraphicFileName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(wmf.GraphicFileName!, source);
        Assert.Equal(GraphicResizeMode.Fill, wmf.ResizeMode);
        Assert.False(wmf.CropVariableGraphics);
        Assert.True(wmf.KeepAspectRatio);
        Assert.Equal("FFFFFFFF", label.Background!.Color);
        var rfid = label.Media.Rfid!;
        Assert.Single(rfid.DataFields);
        var locking = Assert.Single(rfid.Security!.LockingItems);
        Assert.False(string.IsNullOrEmpty(locking.Name));
        Assert.Contains(locking.Name, source);
        Assert.Equal(ScriptType.VBScript, label.ScriptType);
        var author = label.DocumentProperties!.Author;
        Assert.False(string.IsNullOrEmpty(author));
        Assert.Contains(author, source);
        Assert.Equal(970, label.PageLayout.HorizontalRadius);
    }

    [Fact]
    public void Wristband_Datenbank_ohne_verschluesselte_Verbindung()
    {
        var r = Container("Wristband GSRN");
        var doc = r.Document!;
        var source = Samples.SourceTexts("Wristband GSRN");
        var db = Assert.Single(doc.DataSources.Databases);
        Assert.Equal(DatabaseType.Excel, db.DatabaseType);
        Assert.EndsWith(".xlsx", db.ServerName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(db.ServerName!, source);
        Assert.Equal("Microsoft.ACE.OLEDB.12.0", db.Driver);
        Assert.True(db.HadEncryptedConnectionString);
        Assert.NotNull(db.Reconnect);
        // Tabelle eines Excel-Blatts: 'Name$'
        var table = Assert.Single(db.Reconnect!.Tables);
        Assert.Matches("^'.+\\$'$", table);
        var ds = db.DataSets.Single();
        Assert.Equal(8, ds.Fields.Count);
        Assert.Single(ds.Fields, f => f.FieldType == "System.DateTime");
        Assert.Equal(1, ((IntegerContents)ds.Usage!.LabelsPerRecord!.Fixed!).Int32Value);
        Assert.Contains(r.Report.Entries, e => e.Status == ReportStatus.NichtUebernommen && e.Category == ReportCategory.Sicherheit
                                               && e.Reason.Contains("Verbindung bitte neu eingeben", StringComparison.Ordinal));
        // Der verschlüsselte Text (aus der Quelle gelesen, nie im Quelltext) darf nirgends im Modell stehen – auch kein Stück davon
        var encrypted = Samples.SourceTexts("Wristband GSRN", "ConnectionString").Where(t => t.Length >= 16).ToList();
        Assert.NotEmpty(encrypted);
        var model = ImportJson.Serialize(doc, includeBinary: true);
        foreach (var text in encrypted)
        {
            Assert.DoesNotContain(text, model, StringComparison.Ordinal);
            Assert.DoesNotContain(text[..16], model, StringComparison.Ordinal);
        }

        var concat = Assert.IsType<ConcatenateFunction>(doc.DataSources.Functions.Single());
        Assert.True(concat.IgnoreEmptyValues);
        Assert.Equal("¼", ((StringContents)concat.DataValues[0].Fixed!).StringValue);
        Assert.Equal(RefTargetKind.DatabaseField, concat.DataValues[2].Source!.Kind);

        var label = doc.Labels.Single();
        Assert.Equal(MediaType.Sheet, label.Media.Type);
        Assert.Equal(2, label.Media.Orientation);
        Assert.Equal(MeasurementUnit.Millimeter, label.Media.MediaUnit);
        Assert.Equal(30000, label.PageLayout.HorizontalOffset);
        Assert.Contains(label.Designs[0].Items.OfType<BarcodeItem>(), b => b.Barcode.SymbologyId == "Datamatrix");
        Assert.Contains(label.Designs[0].Items.OfType<TextItem>(), t => t.InverseText);
        Assert.Contains(label.Designs[0].Items.OfType<GraphicItem>(), g => g.Embedded?.DetectedFormat == "jpeg");
        Assert.Equal(300, label.PrintScenarios[0].Printer!.Dpi);
    }

    [Fact]
    public void Druckformular_nur_Struktur_Aktionen_nicht_ausgefuehrt()
    {
        var r = Container("DefaultPrintFormZebraV3_nsln");
        var doc = r.Document!;
        Assert.Equal(SourceFormat.Nsln, doc.SourceFormat);
        Assert.Empty(doc.Labels);
        var form = Assert.Single(doc.Forms);
        Assert.False(string.IsNullOrEmpty(form.Name));
        Assert.Contains(form.Name, Samples.SourceTexts("DefaultPrintFormZebraV3_nsln"));
        Assert.Equal(957, form.Width);
        Assert.Equal(RefTargetKind.Form, doc.Solution.DefaultItem!.Kind);
        Assert.Contains(form.Objects, o => o.TypeName == "Preview");
        // Ein Knopf öffnet das Etikett, stellt den Drucker ein und druckt (Aktionen nur als Struktur, nie ausgeführt)
        var opens = form.Objects.SelectMany(o => o.Events).SelectMany(e => e.Actions).Where(a => a.TypeName == "OpenFormatAction").ToList();
        Assert.Contains(opens, open => open.Actions.Any(a => a.TypeName == "PrintFormatAction") && open.Actions.Any(a => a.TypeName == "SetPrinterPortAction"));
        Assert.Contains(r.Report.Entries, e => e.Category == ReportCategory.Skript && e.Subject.Contains("OpenProgramAction", StringComparison.Ordinal));
    }

    private static string Normalize(ImportedDocument d)
    {
        var node = JsonNode.Parse(ImportJson.Serialize(d))!.AsObject();
        node.Remove("fileName");
        node.Remove("sourceFormat");
        return node.ToJsonString();
    }
}
