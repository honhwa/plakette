// SPDX-License-Identifier: MIT
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Nlbl;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Serialization;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Abdeckung des Zwischenmodells mit der synthetischen Lösung (alle Objekte, Barcodes, Datenquellen).</summary>
public sealed class SyntheticTests
{
    private static readonly Lazy<ImportResult> Result = new(() => TestContainers.ImportZip(SyntheticFixture.Build(), "Alles.nlbl"));
    private static ImportedDocument Doc => Result.Value.Document ?? throw new InvalidOperationException(Result.Value.Message);
    private static Label Label => Doc.Labels.Single();
    private static List<LabelItem> Items => Label.Designs[0].Items;
    private static T Item<T>(string name) where T : LabelItem => Items.OfType<T>().Single(i => i.Name == name);

    [Fact]
    public void Import_gelingt() => Assert.True(Result.Value.Succeeded, Result.Value.Message);

    [Fact]
    public void Alle_46_Barcode_Datenarten_werden_erkannt()
    {
        Assert.Equal(46, Symbologies.All.Count);
        Assert.Equal(46, Symbologies.All.Select(s => s.PluginId).Distinct().Count());
        foreach (var s in Symbologies.All)
        {
            var b = Item<BarcodeItem>("BC_" + s.PluginId);
            Assert.Equal(s.PluginId, b.Barcode.SymbologyId);
            Assert.Equal(s.Is2D, b.Barcode.Is2D);
            Assert.Equal("12345", b.Content.FixedText);
            Assert.Equal(375.5, b.Barcode.BaseBarWidth);
            Assert.Null(b.Barcode.Unknown);
        }
        Assert.Equal(932, Item<BarcodeItem>("BC_Mqr").Barcode.CodePage);
        Assert.Equal(0, Item<BarcodeItem>("BC_Code128").Barcode.CodePage);
        Assert.Equal(20000, Item<BarcodeItem>("BC_Code128").Barcode.ModuleHeight);
        Assert.Equal(0, Item<BarcodeItem>("BC_QR").Barcode.ModuleHeight);
        Assert.True(Item<BarcodeItem>("BC_Ean13").Barcode.HasQuietZones);
        Assert.False(Item<BarcodeItem>("BC_Code128").Barcode.HasQuietZones);
        Assert.False(Item<BarcodeItem>("BC_Itf14").Barcode.HasQuietZones);
        Assert.Equal(2, Item<BarcodeItem>("BC_Itf14").Barcode.BearerBar!.BearerBarThicknessMultiplier);
        Assert.False(Item<BarcodeItem>("BC_Code32").Barcode.Code39!.DisplayAsterisk);
        Assert.Equal(HumanInterpretationPosition.Above, Item<BarcodeItem>("BC_Bookland").Barcode.HumanInterpretationPosition);
        Assert.Equal(HumanInterpretationPosition.Below, Item<BarcodeItem>("BC_Code93").Barcode.HumanInterpretationPosition);
        Assert.False(Item<BarcodeItem>("BC_GS1DataBar").Barcode.AutomaticCheckDigit);
        Assert.Equal(2, Item<BarcodeItem>("BC_Pdf417").Barcode.Pdf417!.SecurityLevel);
        Assert.True(Item<BarcodeItem>("BC_MaxiCode").Barcode.MaxiCode!.IsStructured);
        Assert.Equal(22, Item<BarcodeItem>("BC_GS1DataBar").Barcode.DataBar!.SegmentsPerRow);
        Assert.NotNull(Item<BarcodeItem>("BC_Datamatrix").Barcode.Datamatrix);
        Assert.NotNull(Item<BarcodeItem>("BC_Aztec").Barcode.Aztec);
        Assert.NotNull(Item<BarcodeItem>("BC_MicroPDF").Barcode.MicroPdf);
        Assert.NotNull(Item<BarcodeItem>("BC_UpcE").Barcode.EanUpc);
        Assert.NotNull(Item<BarcodeItem>("BC_GS1128").Barcode.Code128);
        Assert.Equal("Arial", Item<BarcodeItem>("BC_Anker").Barcode.HumanInterpretationFont!.Name);
    }

    [Fact]
    public void Textvarianten_Bedingung_Maske_Ebene()
    {
        var title = Item<TextItem>("Titel");
        Assert.Equal("Zeile 1\r\nZeile 2", title.Content.FixedText);
        Assert.Equal("Text", title.Variant);
        Assert.Equal(700, title.Font.Weight);
        Assert.True(title.Font.Italic);
        Assert.Equal(AnchoringPoint.CenterMiddle, title.Geometry!.AnchoringPoint);
        Assert.NotNull(title.VisibilityCondition);
        Assert.Equal(ComparisonOperator.Unequals, title.VisibilityCondition!.Operator);
        Assert.Equal("Text", title.VisibilityCondition.Left!.Source!.Name);
        Assert.Equal("**-**", title.Mask!.ContentsMask);
        Assert.Equal("*", title.Mask.MaskValue);
        Assert.Equal("Entwurf", title.Layer!.Name);
        var layer = Label.Designs[0].Layers.Single();
        Assert.False(layer.IsVisibleInDesignTime);

        var box = Item<TextItem>("Textfeld");
        Assert.Equal("TextBox", box.Variant);
        Assert.Equal(BestFitType.ScaleByFontSize, box.BestFit);
        Assert.Equal(TextBoxAlignment.Justified, box.TextBoxAlignment);
        Assert.Equal(TextBoxBoundaryShape.TopCut, box.LeftBoundaryShape);
        Assert.False(box.IsPrintable);
        Assert.Equal(RefTargetKind.Function, box.Content.Source!.Kind);
        var pos = box.Geometry!.Positioning!;
        Assert.Equal(PositioningKind.RelativeToDocumentItem, pos.VerticalPositioningKind);
        Assert.Equal("Titel", pos.VerticalRelativeItem!.Name);

        var arc = Item<TextItem>("Bogen");
        Assert.Equal("TextOnPath", arc.Variant);
        var path = Assert.IsType<PathGeometry>(arc.Geometry);
        Assert.Equal(45, path.StartAngle);
        Assert.False(path.ClockwiseDirection);

        var rtf = Item<TextItem>("Rtf");
        Assert.Equal("RichText", rtf.Variant);
        Assert.Equal(SyntheticFixture.Rtf, rtf.Content.FixedText);

        var date = Item<TextItem>("Datum");
        Assert.Equal(RfidReadAndPrintDataFormat.Ascii, date.Rfid!.DataFormat);
        Assert.Equal(12, date.Rfid.DataLength);
    }

    [Fact]
    public void Formen_Bilder_Inverse_Hintergrund_Gruppen()
    {
        var rect = Item<RectangleItem>("Rahmen");
        Assert.Equal(500, rect.Radius);
        Assert.Equal(LineStyles.Dot, rect.LineStyle);
        Assert.Equal(FillStyles.Gray50, rect.FillStyle);
        Assert.Equal("FF808080", rect.FillColor);
        Assert.True(rect.IsItemOnBackSide);
        Assert.True(rect.PositionLocked);
        var line = Item<LineItem>("Schraeg");
        Assert.Equal(4000, ((PointGeometry)line.Geometry!).EndPointY);
        var circle = Item<EllipseItem>("Kreis");
        Assert.Equal(FillStyles.Solid, circle.FillStyle);
        Assert.Equal(-1, Item<InverseItem>("Invers").ZOrder);
        var logo = Item<GraphicItem>("Logo");
        Assert.Equal("png", logo.Embedded!.DetectedFormat);
        Assert.Equal(DitheringType.FloydSteinberg, logo.DitheringType);
        Assert.Equal(128, logo.DitheringValue);
        Assert.True(logo.HorizontalMirror);
        var linked = Item<GraphicItem>("Verknuepft");
        Assert.Null(linked.Embedded);
        Assert.Equal(@".\bild.png", linked.GraphicFileName);
        Assert.Equal(RefTargetKind.Variable, linked.DataSourceReference!.Kind);
        Assert.Contains(Result.Value.Report.Entries, e => e.Status == ReportStatus.Angenaehert && e.Subject == "Bild „Verknuepft“");
        var bg = Label.Background!;
        Assert.True(bg.IsGraphicEnabled);
        Assert.Equal("FFEEEEEE", bg.Color);
        Assert.Equal(90, bg.Geometry!.Rotation);

        Assert.Equal(2, Label.Groups.Count);
        var inner = Label.Groups.Single(g => g.Name == "Gruppe");
        Assert.Equal(1, inner.Depth);
        Assert.Equal(["Titel", "Textfeld"], inner.Members.Select(m => m.Name));
        var outer = Label.Groups.Single(g => g.Name == "Obergruppe");
        Assert.Equal(0, outer.Depth);
        Assert.Equal(RefTargetKind.Group, outer.Members.Single().Kind);
    }

    [Fact]
    public void Verknuepfung_mit_anderem_Objekt_und_Zyklus_der_relativen_Position()
    {
        var bc = Item<BarcodeItem>("Verknuepfter Barcode");
        Assert.Equal(RefTargetKind.DocumentItem, bc.Content.Source!.Kind);
        Assert.Equal(270, bc.Geometry!.Rotation);
        Assert.Equal(3, bc.Barcode.Code39!.InterCharacterGap);
        Assert.Contains(Result.Value.Report.Entries, e => e.Category == ReportCategory.Verweis && e.Reason.Contains("mit anderem Objekt", StringComparison.Ordinal));
        Assert.Contains(Result.Value.Report.Entries, e => e.Reason.Contains("Zyklus in der relativen Positionierung", StringComparison.Ordinal) && e.Subject.Contains("ZyklusA", StringComparison.Ordinal));
    }

    [Fact]
    public void Unbekanntes_wird_roh_mitgefuehrt_und_gemeldet()
    {
        var t = Item<TextItem>("MitUnbekanntem");
        var raw = Assert.Single(t.Unknown!);
        Assert.Equal("ZukunftsEigenschaft", raw.Element);
        Assert.Contains("<Wert>42</Wert>", raw.Xml, StringComparison.Ordinal);
        var u = Item<UnknownItem>("Neuartig");
        Assert.Equal("ZukunftsDocumentItem", u.TypeName);
        Assert.Contains("ZukunftsDocumentItem", u.Raw!.Xml, StringComparison.Ordinal);
        Assert.Contains(Result.Value.Report.Entries, e => e.Status == ReportStatus.NichtUebernommen && e.Reason.Contains("unbekannter Objekttyp", StringComparison.Ordinal));
        Assert.Contains(Result.Value.Report.Entries, e => e.Status == ReportStatus.NichtUebernommen && e.Subject.Contains("ZukunftsEigenschaft", StringComparison.Ordinal));
    }

    [Fact]
    public void Medium_Layout_Seiten_Druck_Schneidwerk_ZPL()
    {
        Assert.Equal(MediaType.Sheet, Label.Media.Type);
        Assert.True(Label.Media.IsVariableLabelSizeEnabled);
        Assert.Equal(2000, Label.Media.VariableLabelSizeOffset);
        Assert.Equal("WebFormatLayout", Label.PageLayout.TypeName);
        Assert.Equal(2, Label.PageLayout.HorizontalCount);
        Assert.Equal(5, Label.PageLayout.VerticalCount);
        Assert.Equal(3000, Label.PageLayout.HorizontalGap);
        Assert.Equal(38, Label.PageLayout.WebSettings);
        Assert.Equal("Eigenes Material", Label.PageLayout.StockName);
        Assert.Equal(FormatType.Header, Label.Designs[1].Type);
        Assert.Equal(FormatType.Main, Label.Designs[0].EffectiveType);

        Assert.Equal(2, Label.PrintScenarios.Count);
        var ps = Label.PrintScenarios[0];
        Assert.Equal(PrintRotationType.UpsideDown, ps.PrintRotation);
        Assert.False(ps.OptimizeSameCopies);
        Assert.Equal(@"C:\aus\druck.prn", ps.OutputFileName);
        Assert.True(ps.AppendOutputFile);
        Assert.True(ps.Cutter!.Enabled);
        Assert.Equal(CutterProcessingType.EveryFixedNumberOfLabels | CutterProcessingType.AtEndOfPrintJob, ps.Cutter.CutterProcessingType);
        Assert.Equal(5, ps.Cutter.NumberOfLabelsToCutBy);
        Assert.Equal(PrintType.RecallPrint, ps.Printer!.PrintType);
        Assert.Equal(300, ps.Printer.Dpi);
        Assert.Equal("Testdrucker 300dpi", ps.Printer.DevMode!.DeviceName);
        Assert.Equal(2, ps.Printer.DevMode.Orientation);
        Assert.Equal(800, ps.Printer.DevMode.PaperWidth);
        Assert.Equal(16, ps.Printer.DevMode.DriverExtra);

        Assert.True(Label.HeaderZpl!.Enabled);
        Assert.Equal("^XA^MMT^XZ", Label.HeaderZpl.Script);
        Assert.False(Label.FooterZpl!.Enabled);
        Assert.Equal(ScriptType.Python, Label.ScriptType);
        Assert.Equal(new DateTime(2019, 2, 6, 12, 0, 0), Label.OriginalTimeStamp);
        Assert.Equal("Kommentar", Label.DocumentProperties!.Comments);
    }

    [Fact]
    public void Rfid_Tag_mit_Datenfeld_und_Block()
    {
        var rfid = Label.Media.Rfid!;
        Assert.True(rfid.IsRfidWriteEnabled);
        var field = rfid.DataFields.Single();
        Assert.True(field.IsEpcEnabled);
        Assert.Equal(7, field.EpcEncodingId);
        var block = field.Blocks.Single();
        Assert.Equal("3034", block.FixedData);
        Assert.Equal(RfidBlockLockType.Lock, block.BlockLockType);
        Assert.Equal("Text", block.DataSourceReference!.Name);
        Assert.NotNull(rfid.Settings);
        Assert.Equal(1, rfid.Security!.Version);
    }

    [Fact]
    public void Variablen_Zaehler_Datum_Zeit_Waehrung()
    {
        var vars = Doc.DataSources.Variables.ToDictionary(v => v.Name);
        var text = vars["Text"];
        Assert.Equal(VariableType.String, text.Kind);
        Assert.Equal("[", text.Prefix);
        Assert.Equal(VariablePadding.Left, text.Padding);
        Assert.Equal(8, text.Constraints!.Length);
        Assert.True(text.Constraints.IsRequired);
        Assert.Equal("Numeric", text.FormatName);
        Assert.True(text.MultilineEnabled);
        Assert.Equal(3, text.MultilineNumberOfLines);
        Assert.True(text.IsDynamicValue);
        Assert.Equal("^FN1", text.ZplScriptDefinition);

        var counter = vars["Zaehler"];
        Assert.Equal(VariableType.Counter, counter.Kind);
        Assert.Equal(3, counter.Step);
        Assert.Equal(2, counter.Count);
        Assert.True(counter.HasRolloverOnDateChange);
        Assert.Equal(DateRolloverType.Date, counter.DateRolloverChangeType);
        Assert.Equal("999", ((StringContents)counter.MaximumValue!).StringValue);
        Assert.Equal(DeviceObjectsUsageType.UseDeviceObjectIfPossible, counter.DeviceInternalCounterType);
        Assert.Equal("Text", counter.VariableChangeDataSourceReference!.Name);

        var date = vars["Datum"];
        Assert.Equal(VariableType.Date, date.Kind);
        var dc = (DateTimeContents)date.DefaultValue!;
        Assert.Equal(new DateTime(2000, 1, 1), dc.DateTimeValue);
        Assert.Equal("dd.MM.yyyy", dc.OutputFormat);

        var now = vars["Jetzt"];
        Assert.Equal(VariableType.CurrentTime, now.Kind);
        var sc = (SystemDateTimeContents)now.DefaultValue!;
        Assert.Equal(2, sc.Offset!.Hours);
        Assert.Equal(DeviceObjectsUsageType.AlwaysUseDeviceObject, sc.UsageType);
        Assert.True(now.IsNotPrompted);

        var price = vars["Preis"];
        Assert.Equal(VariableType.Currency, price.Kind);
        Assert.Equal(9.99, ((DoubleContents)price.DefaultValue!).DoubleValue);

        Assert.Equal("ComputerName", Doc.DataSources.Special.Single().Name);
    }

    [Fact]
    public void Funktionen_alle_Arten_Skript_nur_als_Text()
    {
        var fns = Doc.DataSources.Functions.ToDictionary(f => f.Name);
        var concat = Assert.IsType<ConcatenateFunction>(fns["Verkettet"]);
        Assert.Equal("-", concat.Separator);
        Assert.Equal(RefTargetKind.DatabaseField, concat.DataValues[1].Source!.Kind);
        Assert.Equal("123", ((StringContents)Assert.IsType<GS1128Function>(fns["GS1"]).DataValues[0].Value.Fixed!).StringValue);
        var script = Assert.IsType<ScriptFunction>(fns["Skript"]);
        Assert.Equal(ScriptType.Python, script.ScriptType);
        Assert.Contains("os.system", script.Script, StringComparison.Ordinal);
        Assert.Contains(Result.Value.Report.Entries, e => e.Category == ReportCategory.Skript && e.Reason.Contains("nicht ausgeführt", StringComparison.Ordinal));
        var sub = Assert.IsType<SubsetFunction>(fns["Teil"]);
        Assert.Equal(2, sub.Offset);
        Assert.Equal("Text", sub.InputDataSourceReferences.Single().Name);
        Assert.Equal(7, ((IntegerContents)Assert.IsType<DateAddFunction>(fns["Plus"]).Day!.Fixed!).Int32Value);
        var lin = Assert.IsType<LinearFunction>(fns["Linear"]);
        Assert.Equal(LinearMode.DivideAdd, lin.Mode);
        Assert.Equal(2.5, lin.Multiplier);
        Assert.Equal(FileEncoding.Utf8, Assert.IsType<LinkToFileFunction>(fns["Datei"]).Encoding);
        var hibc = Assert.IsType<GenericFunction>(fns["Hibc"]);
        Assert.Equal("0", hibc.Parameters["Mode"]);
        Assert.Equal("A123", ((StringContents)hibc.DataParameters["LabelerIdCode"].Fixed!).StringValue);
        Assert.Equal("Text", hibc.DataParameters["PrimaryFunctionReference"].Source!.Name);
    }

    [Fact]
    public void Datenbanken_ohne_verschluesselte_Felder()
    {
        var csv = Doc.DataSources.Databases.Single(d => d.TypeName == "CSV");
        Assert.Equal(@".\Daten.csv", csv.FileName);
        Assert.Equal(FileEncoding.Utf8, csv.FileEncoding);
        var ds = csv.DataSets.Single();
        Assert.Equal(";", ds.Separator);
        Assert.True(ds.HasHeaderRow);
        Assert.Equal(RecordRetrieving.FirstOnly, ds.Usage!.RecordRetrieving);
        Assert.Equal(2, ds.Usage.SkipFirstRecords);
        Assert.Equal("System.String", ds.Fields.Single().FieldType);

        var odbc = Doc.DataSources.Databases.Single(d => d.TypeName == "Odbc");
        Assert.True(odbc.HadEncryptedConnectionString);
        Assert.True(odbc.HadEncryptedPassword);
        Assert.Equal("leser", odbc.Username);
        Assert.Equal("LAGER-DSN", odbc.Reconnect!.FileName);
        var bestand = odbc.DataSets.Single();
        Assert.True(bestand.IsCustomSql);
        Assert.Equal("SELECT * FROM Bestand", bestand.CustomSql);
        Assert.Single(bestand.Filters);
        var json = ImportJson.Serialize(Doc, includeBinary: true);
        Assert.DoesNotContain("VERSCHLUESSELT", json, StringComparison.Ordinal);
        Assert.DoesNotContain("VERSCHLUESSELT", ReportText.Format(Result.Value), StringComparison.Ordinal);
    }

    [Fact]
    public void Auswahlliste_Maske_Altgeometrie_und_bekanntes_ohne_Auswertung()
    {
        var pick = Doc.DataSources.Variables.Single(v => v.Name == "Auswahl");
        Assert.Equal(VariableType.PickList, pick.Kind);
        Assert.Equal(["A", "B"], ((PickListContents)pick.DefaultValue!).Values);
        Assert.Equal("AB12", ((MaskedStringContents)pick.SampleValue!).NonMaskedValue);
        var geo = Item<TextItem>("Titel").Geometry!;
        Assert.Equal(new LegacyRect(1, 2, 3, 4), geo.LegacyInfo);
        Assert.Equal(new PointUm(10, 5), geo.Clippings!.Single()[1]);
        Assert.Contains(Doc.Solution.Unknown!, u => u.Element == "PrintForm");
        Assert.Contains(Result.Value.Report.Entries, e => e.Subject.EndsWith("PrintForm", StringComparison.Ordinal) && e.Reason.Contains("ohne Auswertung", StringComparison.Ordinal));
        Assert.DoesNotContain(Result.Value.Report.Entries, e => e.Subject.Contains("EditorHeights", StringComparison.Ordinal) || e.Subject.Contains("FieldsSampleValueCache", StringComparison.Ordinal));
    }

    [Fact]
    public void Vorschaubild_wird_gemeldet_nicht_uebernommen()
    {
        Assert.Contains(Doc.OtherEntries, e => e.Name.StartsWith("Thumbnails/", StringComparison.Ordinal));
        Assert.Contains(Result.Value.Report.Entries, e => e.Status == ReportStatus.NichtUebernommen && e.Subject.StartsWith("Thumbnails/", StringComparison.Ordinal));
    }

    [Fact]
    public void Alle_Verweise_bis_auf_Absicht_aufgeloest()
    {
        Assert.DoesNotContain(Result.Value.Report.Entries, e => e.Reason.Contains("nicht auflösbar", StringComparison.Ordinal));
    }

    [Fact]
    public void Json_ist_gueltig_und_Binaerdaten_nur_auf_Wunsch()
    {
        var lean = ImportJson.Serialize(Doc);
        var full = ImportJson.Serialize(Doc, includeBinary: true);
        Assert.DoesNotContain(SyntheticFixture.PngBase64, lean, StringComparison.Ordinal);
        Assert.Contains(SyntheticFixture.PngBase64, full, StringComparison.Ordinal);
        Assert.Contains("\"sha256\"", lean, StringComparison.Ordinal);
        Assert.NotNull(System.Text.Json.Nodes.JsonNode.Parse(lean));
    }
}
