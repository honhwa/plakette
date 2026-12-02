// SPDX-License-Identifier: MIT
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Xml;

namespace Plakette.Import.NiceLabel.Nlbl;

/// <summary>Liest Etikettenobjekte, Geometrie, Schrift und Barcode-Daten.</summary>
internal static partial class ItemReaders
{
    /// <summary>Anzeigename eines Objekttyps (deutsch).</summary>
    internal static string KindText(string type) => type switch
    {
        "TextDocumentItem" => "Text",
        "BarcodeDocumentItem" => "Barcode",
        "RectangleDocumentItem" => "Rechteck",
        "LineDocumentItem" => "Linie",
        "EllipseDocumentItem" => "Ellipse",
        "InverseDocumentItem" => "Inversbereich",
        "GraphicDocumentItem" => "Bild",
        "BackgroundDocumentItem" => "Hintergrund",
        "Layer" => "Ebene",
        _ when type.StartsWith("SolutionItemReferenceCollectionWrapper", StringComparison.Ordinal) || type == "FormatGroupDocumentItem" => "Gruppe",
        _ => type,
    };

    /// <summary>Liest ein Objekt beliebigen Typs.</summary>
    internal static LabelItem ReadItem(ReadContext ctx, XElement e)
    {
        ctx.CountItem();
        var type = (string?)e.Attribute("Type") ?? "";
        var name = (string?)e.Element("Name") ?? "";
        var subject = $"{KindText(type)} „{name}“";
        var schemaType = type switch
        {
            _ when type.StartsWith("SolutionItemReferenceCollectionWrapper", StringComparison.Ordinal) || type == "FormatGroupDocumentItem"
                => "SolutionItemReferenceCollectionWrapper",
            _ => Schema.HasType(type) ? type : null,
        };
        if (schemaType is null)
        {
            var unknown = new UnknownItem { TypeName = type, Name = name, Raw = ctx.Raw(e) };
            if (Guid.TryParse((string?)e.Element("Id"), out var uid)) unknown.Id = uid;
            ctx.Register(unknown.Id, RefTargetKind.DocumentItem, name, e);
            ctx.Report.Missing(ReportCategory.Objekt, subject, $"unbekannter Objekttyp „{type}“, roh mitgeführt", ctx.Locate(e, name));
            return unknown;
        }
        var r = new NlReader(ctx, e, schemaType);
        LabelItem item = schemaType switch
        {
            "TextDocumentItem" => new TextItem(),
            "BarcodeDocumentItem" => new BarcodeItem(),
            "RectangleDocumentItem" => new RectangleItem(),
            "LineDocumentItem" => new LineItem(),
            "EllipseDocumentItem" => new EllipseItem(),
            "InverseDocumentItem" => new InverseItem(),
            "BackgroundDocumentItem" => new BackgroundItem(),
            "GraphicDocumentItem" => new GraphicItem(),
            "SolutionItemReferenceCollectionWrapper" => new GroupItem(),
            "Layer" => new LayerItem(),
            _ => throw new InvalidOperationException(schemaType),
        };
        ReadItemBase(ctx, r, item, subject);
        var notes = new List<string>();
        switch (item)
        {
            case TextItem t: ReadText(ctx, r, t, subject, notes); break;
            case BarcodeItem b: ReadBarcodeItem(ctx, r, b, subject, notes); break;
            case RectangleItem rect: ReadShape(r, rect); rect.Radius = r.Dbl("Radius"); break;
            case ShapeItem s: ReadShape(r, s); break;
            case InverseItem inv: inv.ClearSurface = r.Bool("ClearSurface"); break;
            case GraphicItem g: ReadGraphic(ctx, r, g, notes); break;
            case GroupItem grp:
                grp.AnchoringPoint = r.Enum<AnchoringPoint>("AnchoringPoint");
                var pos = r.Obj("Positioning", "ItemPositioning");
                if (pos is not null) grp.Positioning = ReadPositioning(ctx, pos, subject);
                grp.Members = r.List("SolutionItemReferences").Select(x => NlReader.RefFrom(ctx, x, subject)).OfType<Ref>().ToList();
                break;
            case LayerItem layer:
                layer.IsVisibleInDesignTime = r.Bool("IsVisibleInDesignTime");
                layer.PreviewMode = r.Enum<LayerPreviewMode>("PreviewMode");
                break;
        }
        item.Unknown = r.Finish(item.Unknown, subject);
        ctx.Register(item.Id, item switch
        {
            GroupItem => RefTargetKind.Group,
            LayerItem => RefTargetKind.Layer,
            _ => RefTargetKind.DocumentItem,
        }, item.Name, e);

        var loc = r.Location(item.Name);
        if (item.VisibilityCondition is not null) notes.Add("bedingte Sichtbarkeit");
        if (item.Geometry?.Positioning?.IsRelative == true) notes.Add("relative Position");
        if (!item.IsPrintable) notes.Add("nicht druckbar");
        if (!item.Visible) notes.Add("unsichtbar");
        if (item.IsItemOnBackSide) notes.Add("Rückseite");
        ctx.Report.Ok(ReportCategory.Objekt, subject, notes.Count == 0 ? "übernommen" : "übernommen (" + string.Join(", ", notes) + ")", loc);
        return item;
    }

    private static void ReadItemBase(ReadContext ctx, NlReader r, LabelItem item, string subject)
    {
        DataReaders.ReadDataSourceBase(ctx, r, item, subject);
        var g = r.Child("Geometry");
        if (g is not null) item.Geometry = ReadGeometry(ctx, g, subject, item);
        item.Color = r.Color("Color");
        item.ZOrder = r.Int("ZOrder");
        var hasUsage = r.Has("UsageType");
        item.UsageType = r.Enum<DeviceObjectsUsageType>("UsageType");
        item.PrintAsGraphics = r.BoolOrNull("PrintAsGraphics");
        if (!hasUsage && item.PrintAsGraphics == true && ctx.FileVersion < 42)
        {
            item.UsageType = DeviceObjectsUsageType.DoNotUseDeviceObject;
            ctx.Report.Approx(ReportCategory.Objekt, subject, "„als Grafik drucken“ aus veraltetem PrintAsGraphics abgeleitet (Dateiversion < 42)", r.Location());
        }
        item.IsPrintable = r.Bool("IsPrintable");
        item.Visible = r.Bool("Visible");
        item.PositionLocked = r.Bool("PositionLocked");
        item.KeepAspectRatio = r.Bool("KeepAspectRatio");
        item.IsItemOnBackSide = r.Bool("IsItemOnBackSide");
        var conditional = r.Bool("IsVisibilityConditional");
        var left = DataReaders.ReadDataValue(ctx, r.Child("VisibilityConditionLeftValue"), subject);
        var right = DataReaders.ReadDataValue(ctx, r.Child("VisibilityConditionRightValue"), subject);
        var op = r.Enum<ComparisonOperator>("VisibilityConditionOperator");
        if (conditional) item.VisibilityCondition = new VisibilityCondition { Left = left, Right = right, Operator = op };
        item.ChildReferences = r.List("ChildReferences").Select(x => NlReader.RefFrom(ctx, x, subject)).OfType<Ref>().ToList();
        r.Consume("IsDeviceInternalCounter");
    }

    // ------------------------------------------------------------ Geometrie

    internal static Geometry? ReadGeometry(ReadContext ctx, XElement e, string subject, LabelItem? owner = null)
    {
        var type = (string?)e.Attribute("Type") ?? "";
        if (type is not ("PositionGeometry" or "RectGeometry" or "PathGeometry" or "PointGeometry" or "EllipseGeometry"))
        {
            owner?.Unknown?.Add(ctx.Raw(e));
            ctx.Report.Missing(ReportCategory.Objekt, subject, $"unbekannte Geometrie „{type}“, Position fehlt", ctx.Locate(e));
            return null;
        }
        var r = new NlReader(ctx, e, type);
        Geometry geo;
        switch (type)
        {
            case "PositionGeometry":
                geo = new PositionGeometry { X = r.Dbl("X"), Y = r.Dbl("Y") };
                break;
            case "PointGeometry":
                geo = new PointGeometry
                {
                    StartPointX = r.Dbl("StartPointX"), StartPointY = r.Dbl("StartPointY"),
                    EndPointX = r.Dbl("EndPointX"), EndPointY = r.Dbl("EndPointY"),
                };
                break;
            case "EllipseGeometry":
                geo = new EllipseGeometry
                {
                    CenterPointX = r.Dbl("CenterPointX"), CenterPointY = r.Dbl("CenterPointY"),
                    RadiusX = r.Dbl("RadiusX"), RadiusY = r.Dbl("RadiusY"),
                };
                break;
            default:
                var rect = type == "PathGeometry"
                    ? new PathGeometry
                    {
                        PathWidth = r.Dbl("PathWidth"), PathHeight = r.Dbl("PathHeight"),
                        PathLeft = r.Dbl("PathLeft"), PathTop = r.Dbl("PathTop"),
                        StartAngle = r.Dbl("StartAngle"), TextAngle = r.Dbl("TextAngle"),
                        ClockwiseDirection = r.Bool("ClockwiseDirection"),
                    }
                    : new RectGeometry();
                rect.Left = r.Dbl("Left");
                rect.Top = r.Dbl("Top");
                rect.Width = r.Dbl("Width");
                rect.Height = r.Dbl("Height");
                geo = rect;
                break;
        }
        geo.Rotation = r.Dbl("Rotation");
        geo.AnchoringPoint = r.Enum<AnchoringPoint>("AnchoringPoint");
        var pos = r.Obj("Positioning", "ItemPositioning");
        if (pos is not null) geo.Positioning = ReadPositioning(ctx, pos, subject);
        var legacy = r.Obj("LegacyInfo", "LegacyInfo");
        if (legacy is not null)
        {
            geo.LegacyInfo = new LegacyRect(legacy.Dbl("Left"), legacy.Dbl("Top"), legacy.Dbl("Width"), legacy.Dbl("Height"));
            legacy.Finish(null, subject + ": LegacyInfo");
        }
        var clips = r.List("Clippings");
        if (clips.Count > 0)
        {
            geo.Clippings = [];
            foreach (var c in clips)
            {
                var cr = new NlReader(ctx, c, "Clipping");
                var pts = new List<PointUm>();
                foreach (var p in cr.List("Points"))
                {
                    var pr = new NlReader(ctx, p, "PointD");
                    pts.Add(new PointUm(pr.Dbl("X"), pr.Dbl("Y")));
                    pr.Finish(null, subject + ": Beschnitt");
                }
                cr.Finish(null, subject + ": Beschnitt");
                geo.Clippings.Add(pts);
            }
        }
        var unknown = r.Finish(null, subject + ": Geometrie");
        if (unknown is not null && owner is not null) (owner.Unknown ??= []).AddRange(unknown);
        return geo;
    }

    internal static ItemPositioning ReadPositioning(ReadContext ctx, NlReader r, string subject)
    {
        var p = new ItemPositioning
        {
            HorizontalPositioningKind = r.Enum<PositioningKind>("HorizontalPositioningKind"),
            VerticalPositioningKind = r.Enum<PositioningKind>("VerticalPositioningKind"),
            HorizontalBorderKind = r.Enum<BorderKind>("HorizontalBorderKind"),
            VerticalBorderKind = r.Enum<BorderKind>("VerticalBorderKind"),
            HorizontalOffset = r.Dbl("HorizontalOffset"),
            VerticalOffset = r.Dbl("VerticalOffset"),
            HorizontalRelativeItem = r.GuidRef("HorizontalRelativeItem", subject + " (relative Position)"),
            VerticalRelativeItem = r.GuidRef("VerticalRelativeItem", subject + " (relative Position)"),
        };
        r.Finish(null, subject + ": relative Position");
        return p;
    }

    // ------------------------------------------------------------ Schrift

    [GeneratedRegex(@"^(ZEBRA|ZDESIGNER|Zebra)\s+\S{1,3}$")]
    private static partial Regex PrinterFontPattern();

    internal static FontSpec ReadFont(ReadContext ctx, NlReader? r, string subject)
    {
        var f = new FontSpec();
        if (r is null) return f;
        f.Name = r.Str("Name");
        f.Height = r.Dbl("Height");
        f.Width = r.Dbl("Width");
        f.HorizontalSpacing = r.Dbl("HorizontalSpacing");
        f.VerticalSpacing = r.Dbl("VerticalSpacing");
        f.Color = r.Color("Color");
        var lf = r.Obj("LogFontWrapper", "LogFontWrapper");
        if (lf is not null)
        {
            f.LogFontHeight = lf.Int("Height");
            f.LogFontWidth = lf.Int("Width");
            f.Escapement = lf.Int("Escapement");
            f.Orientation = lf.Int("Orientation");
            f.Weight = lf.Int("Weight");
            f.Italic = lf.Bool("Italic");
            f.Underline = lf.Bool("Underline");
            f.Strikeout = lf.Bool("Strikeout");
            f.CharSet = lf.Int("CharSet");
            f.OutPrecision = lf.Int("OutPrecision");
            f.ClipPrecision = lf.Int("ClipPrecision");
            f.Quality = lf.Int("Quality");
            f.PitchAndFamily = lf.Int("PitchAndFamily");
            f.FaceName = lf.Str("FaceName");
            lf.Finish(null, subject + ": LOGFONT");
        }
        if (f.Height <= 0) f.Height = 10;
        f.IsLikelyPrinterFont = f.Name is not null && PrinterFontPattern().IsMatch(f.Name);
        r.Finish(null, subject + ": Schrift");
        _ = ctx;
        return f;
    }

    // ------------------------------------------------------------ Text

    private static ItemContent ReadContent(ReadContext ctx, NlReader r, LabelItem item, string subject, bool fixedIsLegacy)
    {
        var content = new ItemContent { Source = item.DataSourceReference };
        var dv = DataReaders.ReadDataValue(ctx, r.Child("Contents"), subject);
        if (dv is not null)
        {
            content.FixedText = DataReaders.TextOf(dv.Fixed);
            content.Source ??= dv.Source;
            content.EmbeddedSources = dv.Sources;
        }
        var fixedContents = r.Str("FixedContents");
        if (content.FixedText is null && fixedContents is not null)
        {
            content.FixedText = fixedContents;
            content.FromLegacyFixedContents = fixedIsLegacy;
        }
        return content;
    }

    private static void ReadText(ReadContext ctx, NlReader r, TextItem t, string subject, List<string> notes)
    {
        t.Font = ReadFont(ctx, r.Obj("FontDescriptor", "FontDescriptor"), subject);
        t.TextType = r.Enum<TextType>("TextType");
        t.Content = ReadContent(ctx, r, t, subject, fixedIsLegacy: true);
        if (t.Content.FromLegacyFixedContents)
            ctx.Report.Approx(ReportCategory.Objekt, subject, "Inhalt aus veraltetem FixedContents übernommen (Dateiversion < 3)", r.Location());
        t.ScaleFactor = r.Dbl("ScaleFactor");
        t.InverseText = r.Bool("InverseText");
        t.RTLPrinting = r.Bool("RTLPrinting");
        t.Mirror = r.Bool("Mirror");
        t.Stacked = r.Bool("Stacked");
        t.TextBoxAlignment = r.Enum<TextBoxAlignment>("TextBoxAlignment");
        t.BestFit = r.Enum<BestFitType>("BestFit");
        t.BestFitMinimumFontSize = r.Dbl("BestFitMinimumFontSize");
        t.BestFitMaximumFontSize = r.Dbl("BestFitMaximumFontSize");
        t.BestFitMinimumFontScaling = r.Dbl("BestFitMinimumFontScaling");
        t.BestFitMaximumFontScaling = r.Dbl("BestFitMaximumFontScaling");
        t.IgnoreExcessiveContent = r.Bool("IgnoreExcessiveContent");
        t.UseSameSize = r.Bool("UseSameSize");
        t.SizeGroup = r.StrOrEmpty("SizeGroup");
        t.LeftBoundaryShape = r.Enum<TextBoxBoundaryShape>("LeftBoundaryShape");
        t.RightBoundaryShape = r.Enum<TextBoxBoundaryShape>("RightBoundaryShape");
        t.LeftHorizontalCutout = r.Dbl("LeftHorizontalCutout");
        t.LeftVerticalCutout = r.Dbl("LeftVerticalCutout");
        t.RightHorizontalCutout = r.Dbl("RightHorizontalCutout");
        t.RightVerticalCutout = r.Dbl("RightVerticalCutout");
        t.RichTextFormatting = r.Bool("RichTextFormatting");
        t.AlternativeRendering = r.Bool("AlternativeRendering");
        t.Rfid = ReadRfidReadAndPrint(r);
        if (t.Variant != "Text") notes.Add(t.Variant);
        if (t.Font.IsLikelyPrinterFont) notes.Add($"Druckerschrift {t.Font.Name}");
        if (t.Content.Source is not null) notes.Add("Datenquelle");
        if (t.Rfid is not null) notes.Add("RFID Read&Print");
    }

    private static RfidReadAndPrint? ReadRfidReadAndPrint(NlReader r)
    {
        var any = new[] { "RfidReadAndPrintDataFormat", "RfidReadAndPrintPreview", "RfidDataStart", "RfidDataLength", "RfidReadSelectionType" }
            .Any(n => r.Element.Element(n) is not null);
        var rp = new RfidReadAndPrint
        {
            DataFormat = r.Enum<RfidReadAndPrintDataFormat>("RfidReadAndPrintDataFormat"),
            Preview = r.StrOrEmpty("RfidReadAndPrintPreview"),
            DataStart = r.Int("RfidDataStart"),
            DataLength = r.Int("RfidDataLength"),
            SelectionType = r.Enum<RfidReadAndPrintSelectionType>("RfidReadSelectionType"),
        };
        return any ? rp : null;
    }

    // ------------------------------------------------------------ Formen

    private static void ReadShape(NlReader r, ShapeItem s)
    {
        s.Thickness = r.Dbl("Thickness");
        s.LineStyle = r.Enum<LineStyles>("LineStyle");
        s.FillStyle = r.Enum<FillStyles>("FillStyle");
        s.FillColor = s.FillStyle is FillStyles.None or FillStyles.Clear ? r.ColorNoAssume("FillColor") : r.Color("FillColor");
    }

    // ------------------------------------------------------------ Bild

    private static void ReadGraphic(ReadContext ctx, NlReader r, GraphicItem g, List<string> notes)
    {
        g.GraphicFileName = r.Str("GraphicFileName");
        var emb = r.Obj("EmbeddedGraphicContents", "BinaryContents");
        if (emb is not null)
        {
            g.Embedded = emb.Bytes("Base64StringValue");
            emb.Consume("UserValue", "Culture");
            emb.Finish(null, "eingebettetes Bild");
        }
        var gref = r.Child("GraphicReference");
        if (gref is not null) (g.Unknown ??= []).Add(ctx.Raw(gref));
        g.ResizeMode = r.Enum<GraphicResizeMode>("ResizeMode");
        g.VerticalMirror = r.Bool("VerticalMirror");
        g.HorizontalMirror = r.Bool("HorizontalMirror");
        g.CropVariableGraphics = r.Bool("CropVariableGraphics");
        g.DitheringType = r.Enum<DitheringType>("DitheringType");
        g.DitheringValue = r.Int("DitheringValue");
        g.ForceColor = r.Bool("ForceColor");
        if (g is BackgroundItem bg)
        {
            bg.IsGraphicEnabled = r.Bool("IsGraphicEnabled");
            bg.IsGraphicPrinted = r.Bool("IsGraphicPrinted");
        }
        if (g.Embedded is not null) notes.Add($"eingebettet, {g.Embedded.DetectedFormat ?? "unbekanntes Format"}, {g.Embedded.Length} Byte");
        else if (!string.IsNullOrEmpty(g.GraphicFileName)) notes.Add("nur verknüpft");
        if (g.Embedded?.DetectedFormat is "wmf" or "emf") notes.Add("Vektorformat WMF/EMF");
        if (g.DataSourceReference is not null) notes.Add("variables Bild");

        var loc = r.Location(g.Name);
        if (g.Embedded is null && !string.IsNullOrEmpty(g.GraphicFileName) && g is not BackgroundItem)
            ctx.Report.Approx(ReportCategory.Objekt, $"Bild „{g.Name}“",
                $"nicht eingebettet; Datei „{Path.GetFileName(g.GraphicFileName)}“ muss beim Übernehmen neben dem Etikett liegen", loc);
        if (g.Embedded is not null && g.Embedded.DetectedFormat is null)
            ctx.Report.Approx(ReportCategory.Objekt, $"Bild „{g.Name}“", "Bildformat der eingebetteten Datei nicht erkannt", loc);
    }

    // ------------------------------------------------------------ Barcode

    private static void ReadBarcodeItem(ReadContext ctx, NlReader r, BarcodeItem b, string subject, List<string> notes)
    {
        b.Content = ReadContent(ctx, r, b, subject, fixedIsLegacy: false);
        var data = r.Child("BarcodeData");
        b.Barcode = data is null ? DefaultBarcode(ctx, r) : ReadBarcodeData(ctx, data, subject);
        b.Rfid = ReadRfidReadAndPrint(r);
        notes.Add(b.Barcode.SymbologyId ?? b.Barcode.TypeName);
        if (b.Content.Source is not null) notes.Add("Datenquelle");
        if (b.Rfid is not null) notes.Add("RFID Read&Print");
    }

    private static BarcodeData DefaultBarcode(ReadContext ctx, NlReader r)
    {
        ctx.Report.Approx(ReportCategory.Objekt, "Barcode", "BarcodeData fehlt; Standard Code 128 angenommen", r.Location(), "source.barcode.default");
        var el = new XElement("BarcodeData", new XAttribute("Type", "Code128BarcodeData"));
        return ReadBarcodeData(ctx, el, "Barcode");
    }

    internal static BarcodeData ReadBarcodeData(ReadContext ctx, XElement e, string subject)
    {
        var type = (string?)e.Attribute("Type") ?? "";
        var sym = Symbologies.Find(type);
        var bd = new BarcodeData { TypeName = type, SymbologyId = sym?.PluginId, Is2D = sym?.Is2D ?? false };
        if (sym is null)
        {
            ctx.Report.Missing(ReportCategory.Objekt, subject, $"unbekannte Symbologie „{type}“; Parameter roh mitgeführt", ctx.Locate(e));
            bd.Unknown = [ctx.Raw(e)];
            return bd;
        }
        var r = new NlReader(ctx, e, "~BarcodeData");
        bool B(string n, bool? over) => over.HasValue && e.Element(n) is null ? Mark(r, n, over.Value) : r.Bool(n);
        static bool Mark(NlReader rr, string n, bool v) { rr.Consume(n); return v; }

        bd.BaseBarWidth = r.Dbl("BaseBarWidth");
        bd.UserBarWidth = r.Dbl("UserBarWidth");
        bd.ModuleHeight = sym.Is2D && e.Element("ModuleHeight") is null ? MarkD(r, "ModuleHeight", 0) : r.Dbl("ModuleHeight");
        bd.Ratio = r.Dbl("Ratio");
        bd.UserRatio = r.Dbl("UserRatio");
        bd.SpaceCorrection = r.Dbl("SpaceCorrection");
        bd.HasQuietZones = B("HasQuietZones", sym.QuietZones);
        bd.HasDescenderBars = B("HasDescenderBars", sym.DescenderBars);
        bd.HumanInterpretationPosition = sym.Hri.HasValue && e.Element("HumanInterpretationPosition") is null
            ? MarkE(r, "HumanInterpretationPosition", sym.Hri.Value)
            : r.Enum<HumanInterpretationPosition>("HumanInterpretationPosition");
        bd.HumanInterpretationAlignment = r.Enum<HumanInterpretationAlignment>("HumanInterpretationAlignment");
        bd.IsCustomHumanReadableFont = r.Bool("IsCustomHumanReadableFont");
        var hri = r.Obj("HumanInterpretationFontDescriptor", "FontDescriptor");
        if (hri is not null) bd.HumanInterpretationFont = ReadFont(ctx, hri, subject + ": Klarschrift");
        bd.AutoFontScaling = r.Bool("AutoFontScaling");
        bd.AdjustHumanInterpretationSpaceToFont = r.Bool("AdjustHumanInterpretationSpaceToFont");
        bd.HasCheckDigit = r.Bool("HasCheckDigit");
        bd.AutomaticCheckDigit = B("AutomaticCheckDigit", sym.AutomaticCheckDigit);
        bd.DisplayCheckDigit = r.Bool("DisplayCheckDigit");
        bd.HasCustomCheckDigit = r.Bool("HasCustomCheckDigit");
        bd.CustomCheckDigitName = r.Str("CustomCheckDigitName");
        bd.HasHorizontalMirror = r.Bool("HasHorizontalMirror");
        bd.HasVerticalMirror = r.Bool("HasVerticalMirror");
        bd.CodePage = sym.CodePage.HasValue && e.Element("CodePage") is null ? MarkI(r, "CodePage", sym.CodePage.Value) : r.Int("CodePage");

        switch (sym.Family)
        {
            case BarcodeFamily.Code39:
                bd.Code39 = new Code39Options
                {
                    DisplayAsterisk = B("DisplayAsterisk", sym.DisplayAsterisk),
                    InterCharacterGap = r.Int("InterCharacterGap"),
                };
                break;
            case BarcodeFamily.Code128:
                bd.Code128 = new Code128Options
                {
                    HasManualEncoding = r.Bool("HasManualEncoding"),
                    CodingMode = r.EnumOrNull<Code128CodingMode>("CodingMode"),
                };
                break;
            case BarcodeFamily.EanUpc:
                bd.EanUpc = new EanUpcOptions
                {
                    HasEanWhiteSpaceEnabled = r.Bool("HasEanWhiteSpaceEnabled"),
                    NumberSystemOneEncoding = r.Bool("NumberSystemOneEncoding"),
                    LimitationType = r.EnumOrNull<BooklandLimitationType>("LimitationType"),
                };
                break;
            case BarcodeFamily.Itf:
                bd.BearerBar = new BearerBarOptions
                {
                    BearerBarHasFixedThickness = r.Bool("BearerBarHasFixedThickness"),
                    BearerBarHasVerticalBars = r.Bool("BearerBarHasVerticalBars"),
                    BearerBarThicknessMultiplier = r.Int("BearerBarThicknessMultiplier"),
                };
                break;
            case BarcodeFamily.Qr:
            case BarcodeFamily.MicroQr:
                bd.Qr = new QrOptions
                {
                    Version = sym.Family == BarcodeFamily.MicroQr ? r.Int("MicroQRBarcodeVersion") : r.Int("QRBarcodeVersion"),
                    Encoding = r.Enum<QrEncoding>("QRBarcodeEncoding"),
                    ErrorCorrectionLevel = r.Enum<QrErrorCorrectionLevel>("QRBarcodeErrorCorrectionLevel"),
                };
                break;
            case BarcodeFamily.Datamatrix:
                bd.Datamatrix = new DatamatrixOptions
                {
                    Encoding = r.Enum<DatamatrixEncoding>("DatamatrixEncoding"),
                    Format = r.Int("DatamatrixFormat"),
                };
                break;
            case BarcodeFamily.Pdf417:
                bd.Pdf417 = new Pdf417Options
                {
                    SecurityLevel = r.Int("SecurityLevel"),
                    CodeWordsPerRow = r.Int("CodeWordsPerRow"),
                    Rows = r.Int("Rows"),
                    TruncatedBarcode = r.Bool("TruncatedBarcode"),
                    CompactionMode = r.Enum<PdfCompactionMode>("CompactionMode"),
                    ElementWidth = r.Dbl("ElementWidth"),
                    ElementHeight = r.Dbl("ElementHeight"),
                };
                break;
            case BarcodeFamily.MicroPdf:
                bd.MicroPdf = new MicroPdfOptions
                {
                    Version = r.Int("MicroPdfVersion"),
                    CompactionMode = r.Enum<PdfCompactionMode>("CompactionMode"),
                    Emulation = r.Bool("Emulation"),
                    EnableMacroCharSubstitution = r.Bool("EnableMacroCharSubstitution"),
                    EnableReaderInitialization = r.Bool("EnableReaderInitialization"),
                };
                break;
            case BarcodeFamily.Aztec:
                bd.Aztec = new AztecOptions
                {
                    ErrorCorrection = r.Int("ErrorCorrection"),
                    Format = r.Int("AztecFormat"),
                    IsMenuSymbol = r.Bool("IsMenuSymbol"),
                    NumberOfSymbols = r.Int("NumberOfSymbols"),
                    AppendingId = r.Str("AppendingId"),
                    IsSimpleAztecRune = r.Bool("IsSimpleAztecRune"),
                };
                break;
            case BarcodeFamily.MaxiCode:
                bd.MaxiCode = new MaxiCodeOptions
                {
                    IsStructured = r.Bool("IsStructured"),
                    MaxiCodeMode = r.IntOrNull("MaxiCodeMode"),
                };
                break;
            case BarcodeFamily.DataBar:
                bd.DataBar = new DataBarOptions
                {
                    BarcodeSubtype = r.Enum<GS1DataBarSubtype>("BarcodeSubtype"),
                    IsComposite = r.Bool("IsComposite"),
                    SegmentsPerRow = r.Int("SegmentsPerRow"),
                };
                break;
        }
        r.Consume("UserElementWidth", "InternalUnits", "Options");
        bd.Unknown = r.Finish(null, subject + ": Barcode-Parameter");
        return bd;

        static double MarkD(NlReader rr, string n, double v) { rr.Consume(n); return v; }
        static int MarkI(NlReader rr, string n, int v) { rr.Consume(n); return v; }
        static HumanInterpretationPosition MarkE(NlReader rr, string n, HumanInterpretationPosition v) { rr.Consume(n); return v; }
    }
}
