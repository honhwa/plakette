// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Core.Format;

// Normalisieren der Objekte (gemeinsame Eigenschaften und je Objektart)
public static partial class LabelValidator
{
    private static void NormalizeItem(LabelItem item, bool nested)
    {
        item.Name ??= "";
        item.Description ??= "";
        item.X = Clamp(item.X, -MaxPositionMm, MaxPositionMm, 0);
        item.Y = Clamp(item.Y, -MaxPositionMm, MaxPositionMm, 0);
        item.Angle = ItemGeometry.NormalizeAngle(item.Angle);
        item.Anchor = Defined(item.Anchor, AnchorPoint.TopLeft);
        item.PrintMode = Defined(item.PrintMode, PrintElementMode.Auto);
        item.LayerId = NullIfBlank(item.LayerId?.Trim());
        // In Gruppen und Tabellen gilt die Ebene des Behälters
        if (nested) item.LayerId = null;
        item.Color = NullIfBlank(item.Color);
        if (item.RelativeX is { } rx)
        {
            rx.Reference = Defined(rx.Reference, PositionReference.Label);
            rx.Edge = Defined(rx.Edge, HorizontalEdge.Left);
            rx.OffsetMm = Clamp(rx.OffsetMm, -MaxPositionMm, MaxPositionMm, 0);
            rx.ObjectId = NullIfBlank(rx.ObjectId?.Trim());
        }
        if (item.RelativeY is { } ry)
        {
            ry.Reference = Defined(ry.Reference, PositionReference.Label);
            ry.Edge = Defined(ry.Edge, VerticalEdge.Top);
            ry.OffsetMm = Clamp(ry.OffsetMm, -MaxPositionMm, MaxPositionMm, 0);
            ry.ObjectId = NullIfBlank(ry.ObjectId?.Trim());
        }
        if (item.Condition is { } condition) NormalizeCondition(condition);
        if (item.Rules is { } rules)
        {
            rules.Allowed = Defined(rules.Allowed, AllowedCharacters.Any);
            rules.MaxLength = PositiveLength(rules.MaxLength);
            rules.MinLength = PositiveLength(rules.MinLength);
            if (string.IsNullOrEmpty(rules.Mask)) rules.Mask = null;
            if (string.IsNullOrEmpty(rules.MaskCharacter)) rules.MaskCharacter = "*";
        }
        if (item.Clip is { } clip) item.Clip = clip.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).ToList();
        if (item.FieldZpl is { } fieldZpl) fieldZpl.Code ??= "";

        switch (item)
        {
            case TextItemBase text:
                NormalizeTextBase(text);
                break;
            case BarcodeItem barcode:
                NormalizeBarcode(barcode);
                break;
            case LineItem line:
                line.LengthMm = Size(line.LengthMm, 30);
                line.ThicknessMm = Size(line.ThicknessMm, 0.5);
                line.Style = Defined(line.Style, LineStyle.Solid);
                break;
            case RectangleItem rectangle:
                rectangle.WidthMm = Size(rectangle.WidthMm, 30);
                rectangle.HeightMm = Size(rectangle.HeightMm, 20);
                rectangle.ThicknessMm = Size(rectangle.ThicknessMm, 0.5);
                rectangle.OutlineStyle = Defined(rectangle.OutlineStyle, LineStyle.Solid);
                rectangle.FillStyle = Defined(rectangle.FillStyle, FillStyle.None);
                rectangle.FillColor = NullIfBlank(rectangle.FillColor);
                rectangle.Rounding = Math.Clamp(rectangle.Rounding, 0, RectangleItem.MaxRounding);
                break;
            case EllipseItem ellipse:
                ellipse.WidthMm = Size(ellipse.WidthMm, 20);
                ellipse.HeightMm = Size(ellipse.HeightMm, 20);
                ellipse.ThicknessMm = Size(ellipse.ThicknessMm, 0.5);
                ellipse.OutlineStyle = Defined(ellipse.OutlineStyle, LineStyle.Solid);
                ellipse.FillStyle = Defined(ellipse.FillStyle, FillStyle.None);
                ellipse.FillColor = NullIfBlank(ellipse.FillColor);
                break;
            case ImageItem image:
                image.ImageBase64 ??= "";
                image.Path = NullIfBlank(image.Path);
                image.AssetId = NullIfBlank(image.AssetId);
                image.WidthMm = Size(image.WidthMm, 30);
                image.HeightMm = Size(image.HeightMm, 30);
                image.Fit = Defined(image.Fit, ImageFit.Stretch);
                image.DitherMode = Defined(image.DitherMode, DitherMode.FloydSteinberg);
                image.Threshold = Math.Clamp(image.Threshold, 0, 255);
                image.OriginalWidthMm = PositiveSize(image.OriginalWidthMm);
                image.OriginalHeightMm = PositiveSize(image.OriginalHeightMm);
                // B7: Seite der Datei (TIFF, PDF) ab 1, Speicher im Drucker nur mit bekanntem Wert
                image.Page = Math.Clamp(image.Page, 1, Rendering.Images.ImageLimits.MaxPage);
                if (image.StoreInPrinter is { } storage && !Enum.IsDefined(storage)) image.StoreInPrinter = PrinterStorage.Ram;
                // Beschnittkonturen: nur endliche Punkte, Konturen mit mindestens drei Punkten; keine übrig = kein Beschnitt
                if (image.ClipContours is { } contours)
                {
                    var kept = contours.Where(c => c is not null).Select(c => c.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).ToList())
                        .Where(c => c.Count >= 3).ToList();
                    image.ClipContours = kept.Count == 0 ? null : kept;
                }
                break;
            case RichTextItem rich:
                rich.WidthMm = Size(rich.WidthMm, 60);
                rich.HeightMm = Size(rich.HeightMm, 30);
                rich.AutoFit = Defined(rich.AutoFit, TextAutoFit.None);
                rich.AutoFitMinFontMm = NullableClamp(rich.AutoFitMinFontMm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
                rich.Paragraphs = (rich.Paragraphs ?? []).Where(p => p is not null).ToList();
                foreach (var paragraph in rich.Paragraphs)
                {
                    paragraph.Alignment = Defined(paragraph.Alignment, TextAlign.Left);
                    paragraph.LineSpacingMm = Clamp(paragraph.LineSpacingMm, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm, 0);
                    paragraph.Runs = (paragraph.Runs ?? []).Where(r => r is not null).ToList();
                    foreach (var run in paragraph.Runs)
                    {
                        run.Text ??= "";
                        run.FontFamily = NullIfBlank(run.FontFamily);
                        run.FontHeightMm = Clamp(run.FontHeightMm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm, 4.0);
                        run.Color = NullIfBlank(run.Color);
                    }
                }
                break;
            case InverseItem inverse:
                inverse.WidthMm = Size(inverse.WidthMm, 30);
                inverse.HeightMm = Size(inverse.HeightMm, 10);
                break;
            case PolygonItem polygon:
                polygon.Points = (polygon.Points ?? []).Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).ToList();
                polygon.ThicknessMm = Size(polygon.ThicknessMm, 0.5);
                polygon.OutlineStyle = Defined(polygon.OutlineStyle, LineStyle.Solid);
                polygon.FillStyle = Defined(polygon.FillStyle, FillStyle.None);
                polygon.FillColor = NullIfBlank(polygon.FillColor);
                polygon.ArrowStart = Defined(polygon.ArrowStart, ArrowHead.None);
                polygon.ArrowEnd = Defined(polygon.ArrowEnd, ArrowHead.None);
                polygon.ArrowSizeMm = Size(polygon.ArrowSizeMm, 3);
                break;
            case SymbolItem symbol:
                symbol.Library = symbol.Library?.Trim() ?? "";
                symbol.SymbolId = symbol.SymbolId?.Trim() ?? "";
                symbol.WidthMm = Size(symbol.WidthMm, 15);
                symbol.HeightMm = Size(symbol.HeightMm, 15);
                break;
            case TracingImageItem tracing:
                tracing.ImageBase64 ??= "";
                tracing.Path = NullIfBlank(tracing.Path);
                tracing.AssetId = NullIfBlank(tracing.AssetId);
                tracing.WidthMm = Size(tracing.WidthMm, 50);
                tracing.HeightMm = Size(tracing.HeightMm, 30);
                tracing.OpacityPercent = Math.Clamp(tracing.OpacityPercent, 1, 100);
                break;
            case GroupItem group:
                group.WidthMm = Clamp(group.WidthMm, 0, MaxSizeMm, 0);
                group.HeightMm = Clamp(group.HeightMm, 0, MaxSizeMm, 0);
                group.Items = (group.Items ?? []).Where(i => i is not null).ToList();
                foreach (var child in group.Items) NormalizeItem(child, nested: true);
                break;
            case TableItem table:
                table.Columns = (table.Columns ?? []).Where(c => c is not null).ToList();
                foreach (var column in table.Columns) column.WidthMm = Size(column.WidthMm, 20);
                table.Rows = (table.Rows ?? []).Where(r => r is not null).ToList();
                foreach (var row in table.Rows)
                {
                    row.HeightMm = Size(row.HeightMm, 8);
                    row.Cells = (row.Cells ?? []).Where(c => c is not null).ToList();
                    foreach (var cell in row.Cells)
                    {
                        cell.ColumnSpan = Math.Max(1, cell.ColumnSpan);
                        cell.RowSpan = Math.Max(1, cell.RowSpan);
                        if (cell.Item is { } content) NormalizeItem(content, nested: true);
                    }
                }
                table.BorderThicknessMm = Clamp(table.BorderThicknessMm, 0, MaxSizeMm, 0.3);
                table.BorderStyle = Defined(table.BorderStyle, LineStyle.Solid);
                table.CellPaddingMm = Clamp(table.CellPaddingMm, 0, MaxSizeMm, 0.5);
                break;
            case RfidTagItem rfid:
                rfid.TagType = NullIfBlank(rfid.TagType);
                rfid.Fields = (rfid.Fields ?? []).Where(f => f is not null).ToList();
                foreach (var field in rfid.Fields)
                {
                    field.Bank = Defined(field.Bank, RfidBank.Epc);
                    field.DataType = Defined(field.DataType, RfidDataType.Hex);
                    field.StartBlock = Math.Max(0, field.StartBlock);
                    field.Data ??= "";
                    field.Lock = Defined(field.Lock, RfidLockAction.Preserve);
                    field.LockBlocks = NullIfBlank(field.LockBlocks);
                    field.EpcHeader = NullIfBlank(field.EpcHeader);
                    field.EncodingId = NullIfBlank(field.EncodingId);
                }
                // B10: VOID-Länge, Fehlerverhalten, Treibereinstellungen
                rfid.VoidLengthMm = rfid.VoidLengthMm is { } voidLength && double.IsFinite(voidLength) ? Math.Clamp(voidLength, 0, MaxSizeMm) : null;
                if (rfid.ErrorHandling is { } handling) rfid.ErrorHandling = Defined(handling, RfidErrorHandling.None);
                rfid.PrinterSettings ??= new(StringComparer.Ordinal);
                rfid.PowerLevel = Defined(rfid.PowerLevel, RfidPowerLevel.Normal);
                if (rfid.Retries is { } retries) rfid.Retries = Math.Max(0, retries);
                if (rfid.MaxBadTags is { } bad) rfid.MaxBadTags = Math.Max(0, bad);
                break;
            case NfcTagItem nfc:
                nfc.Data ??= "";
                nfc.TagType = NullIfBlank(nfc.TagType);
                break;
        }
    }

    private static void NormalizeTextBase(TextItemBase text)
    {
        text.Content ??= "";
        text.Font = Defined(text.Font, TextFont.Printer);
        text.PrinterFont = NullIfBlank(text.PrinterFont?.Trim());
        text.FontHeightMm = Clamp(text.FontHeightMm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm, 4.0);
        if (text.FontWidthMm is { } width)
            text.FontWidthMm = double.IsFinite(width) && width > 0 ? Math.Clamp(width, TextItemBase.MinFontMm, TextItemBase.MaxFontMm) : null;
        if (string.IsNullOrWhiteSpace(text.FontFamily)) text.FontFamily = null;
        text.CharacterSpacingMm = Clamp(text.CharacterSpacingMm, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm, 0);
        text.LineSpacingMm = Clamp(text.LineSpacingMm, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm, 0);
        text.Alignment = Defined(text.Alignment, TextAlign.Left);
        if (text.ReadFromTag is { } read) NormalizeRead(read);
        text.FontScalePercent = Clamp(text.FontScalePercent, TextItemBase.MinFontScalePercent, TextItemBase.MaxFontScalePercent, 100);
        switch (text)
        {
            case TextItem item:
                if (item.BoxWidthMm is { } boxWidth)
                    item.BoxWidthMm = double.IsFinite(boxWidth) && boxWidth > 0 ? Math.Clamp(boxWidth, MinSizeMm, LabelSetup.MaxWidthMm) : null;
                item.MaxLines = Math.Clamp(item.MaxLines, 1, TextItem.MaxLinesLimit);
                item.AutoFit = Defined(item.AutoFit, TextAutoFit.None);
                item.AutoFitMinFontMm = NullableClamp(item.AutoFitMinFontMm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
                item.AutoFitMinScalePercent = Clamp(item.AutoFitMinScalePercent, 1, 100, 10);
                break;
            case TextBoxItem box:
                box.WidthMm = Size(box.WidthMm, 40);
                box.HeightMm = Size(box.HeightMm, 20);
                box.AutoFit = Defined(box.AutoFit, TextAutoFit.None);
                box.AutoFitMinFontMm = NullableClamp(box.AutoFitMinFontMm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
                box.AutoFitMaxFontMm = NullableClamp(box.AutoFitMaxFontMm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
                box.AutoFitMinScalePercent = Clamp(box.AutoFitMinScalePercent, 1, 100_000, 10);
                box.AutoFitMaxScalePercent = Clamp(box.AutoFitMaxScalePercent, 1, 100_000, 100);
                box.SizeGroup = NullIfBlank(box.SizeGroup);
                box.ContourLeft = Defined(box.ContourLeft, TextContour.Rectangular);
                box.ContourRight = Defined(box.ContourRight, TextContour.Rectangular);
                box.ContourLeftWidthMm = Size(box.ContourLeftWidthMm, 5);
                box.ContourLeftHeightMm = Size(box.ContourLeftHeightMm, 5);
                box.ContourRightWidthMm = Size(box.ContourRightWidthMm, 5);
                box.ContourRightHeightMm = Size(box.ContourRightHeightMm, 5);
                break;
            case ArcTextItem arc:
                arc.WidthMm = Size(arc.WidthMm, 40);
                arc.HeightMm = Size(arc.HeightMm, 40);
                arc.StartAngle = ItemGeometry.NormalizeAngle(arc.StartAngle);
                arc.CharacterAngle = Clamp(arc.CharacterAngle, -360, 360, 0);
                break;
        }
    }

    private static void NormalizeBarcode(BarcodeItem barcode)
    {
        barcode.Symbology = Defined(barcode.Symbology, Symbology.Code128);
        barcode.Content ??= "";
        barcode.ModuleWidthDots = Math.Clamp(barcode.ModuleWidthDots, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
        barcode.HeightMm = Clamp(barcode.HeightMm, 1, MaxBarcodeHeightMm, 15);
        barcode.HumanReadable = Defined(barcode.HumanReadable, HumanReadablePosition.Below);
        barcode.HumanReadableAlignment = Defined(barcode.HumanReadableAlignment, HumanReadableAlign.Center);
        if (barcode.HumanReadableFont is { } font)
        {
            font.Family = NullIfBlank(font.Family);
            font.HeightMm = Clamp(font.HeightMm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm, 2.5);
        }
        barcode.Ratio = Clamp(barcode.Ratio, BarcodeItem.MinRatio, BarcodeItem.MaxRatio, 3.0);
        barcode.SpaceCorrectionDots = Math.Clamp(barcode.SpaceCorrectionDots, 0, 4);
        barcode.CheckDigitAlgorithm = NullIfBlank(barcode.CheckDigitAlgorithm);
        barcode.BearerBar = Defined(barcode.BearerBar, BearerBar.None);
        barcode.BearerBarThickness = Math.Clamp(barcode.BearerBarThickness, 1, 10);
        barcode.InterCharacterGap = Math.Clamp(barcode.InterCharacterGap, 1, 5);
        if (barcode.UpcENumberSystem is { } system) barcode.UpcENumberSystem = system is 0 or 1 ? system : null;
        barcode.Code128Mode = Defined(barcode.Code128Mode, Code128Mode.Auto);
        barcode.AddOn = Defined(barcode.AddOn, AddOnLength.Auto);
        barcode.QrErrorCorrection = Defined(barcode.QrErrorCorrection, QrErrorCorrection.M);
        barcode.QrVersion = Math.Clamp(barcode.QrVersion, 0, 40);
        barcode.QrEncoding = Defined(barcode.QrEncoding, QrEncoding.Auto);
        barcode.DataMatrixEncoding = Defined(barcode.DataMatrixEncoding, DataMatrixEncoding.Auto);
        barcode.DataMatrixShape = Defined(barcode.DataMatrixShape, DataMatrixShape.Square);
        barcode.DataMatrixRows = Math.Clamp(barcode.DataMatrixRows, 0, 144);
        barcode.DataMatrixColumns = Math.Clamp(barcode.DataMatrixColumns, 0, 144);
        if (barcode.Pdf417Security is { } security) barcode.Pdf417Security = Math.Clamp(security, 0, 8);
        barcode.Pdf417Columns = Math.Clamp(barcode.Pdf417Columns, 0, 30);
        barcode.Pdf417Rows = barcode.Pdf417Rows <= 0 ? 0 : Math.Clamp(barcode.Pdf417Rows, 3, 90);
        barcode.Pdf417RowHeightFactor = NullableClamp(barcode.Pdf417RowHeightFactor, 1.5, 100);
        barcode.PdfCompaction = Defined(barcode.PdfCompaction, PdfCompaction.Auto);
        barcode.MicroPdfVersion = NullIfBlank(barcode.MicroPdfVersion);
        if (barcode.AztecErrorCorrectionPercent is { } aztec) barcode.AztecErrorCorrectionPercent = Math.Clamp(aztec, 5, 95);
        barcode.AztecFormat = Defined(barcode.AztecFormat, AztecFormat.Auto);
        barcode.AztecLayers = Math.Clamp(barcode.AztecLayers, 0, 32);
        barcode.AztecStructuredAppendCount = Math.Clamp(barcode.AztecStructuredAppendCount, 0, 26);
        barcode.AztecStructuredAppendId = NullIfBlank(barcode.AztecStructuredAppendId);
        barcode.MaxiCodeMode = Math.Clamp(barcode.MaxiCodeMode, 2, 6);
        barcode.DataBarType = Defined(barcode.DataBarType, DataBarType.Omnidirectional);
        barcode.Composite = Defined(barcode.Composite, CompositeComponent.None);
        barcode.CompositeContent = NullIfBlank(barcode.CompositeContent);
        barcode.DataBarSegmentsPerRow = Math.Clamp(barcode.DataBarSegmentsPerRow / 2 * 2, 2, 22);
        if (barcode.ReadFromTag is { } read) NormalizeRead(read);
    }

    private static void NormalizeRead(RfidReadSource read)
    {
        read.Source = Defined(read.Source, RfidReadSourceKind.Epc);
        read.Format = Defined(read.Format, RfidReadFormat.Hex);
        read.Unit = Defined(read.Unit, RfidReadUnit.Bytes);
        read.Start = Math.Max(0, read.Start);
        read.Length = Math.Max(0, read.Length);
    }

    private static int? PositiveLength(int? value) =>
        value is { } v ? v < 1 ? null : Math.Min(v, Variable.MaxLengthLimit) : null;
}
