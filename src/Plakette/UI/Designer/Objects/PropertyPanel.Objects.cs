// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

// B4: Eigenschaftskarten für Linie, Rechteck, Ellipse und die Objektarten ab Formatversion 2 (Textfeld, formatierter
// Text, Text auf Bogen, Invertierungsfläche, Polygon/Pfeil, Symbol, Tabelle, Vorlagenbild, RFID, NFC)
internal sealed partial class PropertyPanel
{
    /// <summary>Wählt der Benutzer beim Vorlagenbild „Bild laden“, wird diese Aufgabe gestartet (Dateidialog der Seite).</summary>
    public Action<TracingImageItem>? LoadTracingImage { get; set; }

    /// <summary>„Bilddatei verknüpfen …“ eines Vorlagenbilds (Dialog der Seite).</summary>
    public Action<TracingImageItem>? LinkTracingImage { get; set; }

    /// <summary>„Bearbeiten …“ beim formatierten Text: öffnet den Editor (Fenster der Seite).</summary>
    public Action<RichTextItem>? EditRichText { get; set; }

    /// <summary>„RTF einfügen“ beim formatierten Text: liest die Zwischenablage (Seite).</summary>
    public Action<RichTextItem>? PasteRichText { get; set; }

    /// <summary>Gewählte Zelle der Tabelle im Zellen-Editor (Zeile, Spalte ab 0).</summary>
    private (string TableId, int Row, int Column) _tableCell;

    /// <summary>Karten der Objektarten von B4; false = keine dieser Arten.</summary>
    private bool BuildObject(LabelItem item)
    {
        switch (item)
        {
            case TextBoxItem textBox: BuildTextBox(textBox); break;
            case RichTextItem richText: BuildRichText(richText); break;
            case ArcTextItem arcText: BuildArcText(arcText); break;
            case InverseItem inverse: BuildInverse(inverse); break;
            case PolygonItem polygon: BuildPolygon(polygon); break;
            case SymbolItem symbol: BuildSymbol(symbol); break;
            case TableItem table: BuildTable(table); break;
            case TracingImageItem tracing: BuildTracingImage(tracing); break;
            case RfidTagItem rfid: BuildRfid(rfid); break;
            case NfcTagItem nfc: BuildNfc(nfc); break;
            default: return false;
        }
        return true;
    }

    // ================= Gemeinsame Felder =================

    private static IReadOnlyList<(string, LineStyle)> LineStyles(bool none) =>
    [
        .. none ? new[] { (ObjectStrings.Object_LineStyle_None, LineStyle.None) } : [],
        (ObjectStrings.Object_LineStyle_Solid, LineStyle.Solid),
        (ObjectStrings.Object_LineStyle_Dashed, LineStyle.Dashed),
        (ObjectStrings.Object_LineStyle_Dotted, LineStyle.Dotted),
        (ObjectStrings.Object_LineStyle_DashDot, LineStyle.DashDot),
        (ObjectStrings.Object_LineStyle_DashDotDot, LineStyle.DashDotDot),
        (ObjectStrings.Object_LineStyle_Erase, LineStyle.Erase),
    ];

    private static IReadOnlyList<(string, FillStyle)> FillStyles =>
    [
        (ObjectStrings.Object_FillStyle_None, FillStyle.None),
        (ObjectStrings.Object_FillStyle_Solid, FillStyle.Solid),
        (ObjectStrings.Object_FillStyle_Erase, FillStyle.Erase),
        (ObjectStrings.Object_FillStyle_Gray25, FillStyle.Gray25),
        (ObjectStrings.Object_FillStyle_Gray50, FillStyle.Gray50),
        (ObjectStrings.Object_FillStyle_Gray75, FillStyle.Gray75),
        (ObjectStrings.Object_FillStyle_HatchRightDiagonal, FillStyle.HatchRightDiagonal),
        (ObjectStrings.Object_FillStyle_HatchLeftDiagonal, FillStyle.HatchLeftDiagonal),
        (ObjectStrings.Object_FillStyle_HatchVertical, FillStyle.HatchVertical),
        (ObjectStrings.Object_FillStyle_HatchHorizontal, FillStyle.HatchHorizontal),
        (ObjectStrings.Object_FillStyle_HatchCross, FillStyle.HatchCross),
        (ObjectStrings.Object_FillStyle_HatchDiagonalCross, FillStyle.HatchDiagonalCross),
    ];

    private static IReadOnlyList<(string, TextAlign)> Alignments =>
    [
        (DesignerStrings.Designer_TextAlign_Left, TextAlign.Left),
        (DesignerStrings.Designer_TextAlign_Center, TextAlign.Center),
        (DesignerStrings.Designer_TextAlign_Right, TextAlign.Right),
        (DesignerStrings.Designer_TextAlign_Justify, TextAlign.Justify),
    ];

    /// <summary>Farbe als <c>#RRGGBB</c> (leer = Standard); Hinweis, wie sie gedruckt wird.</summary>
    private TextField ColorField(string label, string key, Func<string?> get, Action<string?> set) =>
        Add(new TextField(_context, label, key, () => get() ?? "", v =>
        {
            string? value = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            if (value is not null && !LabelColor.TryParse(value, out _)) return ObjectStrings.Object_Props_ColorInvalid;
            set(value);
            return null;
        }, live: false, placeholder: ObjectStrings.Object_Props_ColorDefault));

    /// <summary>Winkel in Grad (0 … &lt; 360).</summary>
    private NumberField AngleField(string label, Func<double> get, Action<double> set) =>
        Add(new NumberField(_context, label, NumberKind.Decimal, -360, 360, () => get(), v => set(ItemGeometry.NormalizeAngle(v ?? 0)),
            suffix: ObjectStrings.Object_Props_DegreeUnit));

    private NumberField Thickness(Func<double> get, Action<double> set) =>
        Add(new NumberField(_context, DesignerStrings.Designer_Props_Thickness, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm,
            () => get(), v => set(v!.Value)));

    /// <summary>Karte „Umriss und Füllung“ (Rechteck, Ellipse, Polygon).</summary>
    private void StyleCard(LabelItem item, Func<LineStyle> outline, Action<LineStyle> setOutline, Func<FillStyle>? fill, Action<FillStyle>? setFill,
        Func<string?>? fillColor, Action<string?>? setFillColor, params Control[] extra)
    {
        var rows = new List<Control>();
        rows.AddRange(extra);
        rows.Add(Add(new ChoiceField<LineStyle>(_context, ObjectStrings.Object_Props_OutlineStyle, LineStyles(none: true), outline, setOutline)).View);
        rows.Add(ColorField(ObjectStrings.Object_Props_OutlineColor, "color:" + item.Id, () => item.Color, v => item.Color = v).View);
        if (fill is not null && setFill is not null)
        {
            rows.Add(Add(new ChoiceField<FillStyle>(_context, ObjectStrings.Object_Props_FillStyle, FillStyles, fill, setFill)).View);
            rows.Add(ColorField(ObjectStrings.Object_Props_FillColor, "fill:" + item.Id, fillColor!, setFillColor!).View);
        }
        rows.Add(FieldLayout.Caption(ObjectStrings.Object_Props_ColorHint));
        AddCard(ObjectStrings.Object_Props_Style, rows.ToArray());
    }

    // ================= Linie, Rechteck, Ellipse =================

    private void BuildLine(LineItem line)
    {
        var length = Size(DesignerStrings.Designer_Props_Length, () => line.LengthMm, v => line.LengthMm = v);
        var thickness = Thickness(() => line.ThicknessMm, v => line.ThicknessMm = v);
        var angle = AngleField(ObjectStrings.Object_Props_Angle, () => line.Angle, v => line.Angle = v);
        NumberField End(string label, bool start, bool x) => Add(new NumberField(_context, label, NumberKind.Length, -LabelValidator.MaxPositionMm, LabelValidator.MaxPositionMm,
            () =>
            {
                var (s, e) = ItemGeometry.LineEndpoints(line);
                var p = start ? s : e;
                return DesignerGeometry.Clean(x ? p.X : p.Y);
            },
            v =>
            {
                var (s, e) = ItemGeometry.LineEndpoints(line);
                var p = start ? s : e;
                p = x ? new PointMm(v!.Value, p.Y) : new PointMm(p.X, v!.Value);
                ItemGeometry.SetLineEndpoints(line, start ? p : s, start ? e : p);
                line.X = DesignerGeometry.Clean(line.X);
                line.Y = DesignerGeometry.Clean(line.Y);
                line.LengthMm = DesignerGeometry.Clean(line.LengthMm);
            }));
        var startX = End(ObjectStrings.Object_Props_StartX, true, true);
        var startY = End(ObjectStrings.Object_Props_StartY, true, false);
        var endX = End(ObjectStrings.Object_Props_EndX, false, true);
        var endY = End(ObjectStrings.Object_Props_EndY, false, false);
        AddCard(DesignerStrings.Designer_Props_Size, FieldLayout.Pair(length.View, thickness.View), angle.View,
            FieldLayout.Pair(startX.View, startY.View), FieldLayout.Pair(endX.View, endY.View), FieldLayout.Caption(ObjectStrings.Object_Props_LineHint));
        var style = Add(new ChoiceField<LineStyle>(_context, ObjectStrings.Object_Props_LineStyle, LineStyles(none: false), () => line.Style, v => line.Style = v));
        var color = ColorField(ObjectStrings.Object_Props_LineColor, "color:" + line.Id, () => line.Color, v => line.Color = v);
        AddCard(ObjectStrings.Object_Props_Stroke, style.View, color.View, FieldLayout.Caption(ObjectStrings.Object_Props_ColorHint));
    }

    private void BuildRectangle(RectangleItem rectangle)
    {
        var width = Size(DesignerStrings.Designer_Props_Width, () => rectangle.WidthMm, v => rectangle.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => rectangle.HeightMm, v => rectangle.HeightMm = v);
        var thickness = Thickness(() => rectangle.ThicknessMm, v => rectangle.ThicknessMm = v);
        // Eckenradius in mm; gespeichert wird die Stufe 0 … 8 von ^GB (Radius = Stufe/8 × halbe kleinere Kante)
        double Half() => Math.Max(0.01, Math.Min(rectangle.WidthMm, rectangle.HeightMm) / 2);
        var radius = Add(new NumberField(_context, ObjectStrings.Object_Props_CornerRadius, NumberKind.Length, 0, LabelValidator.MaxSizeMm,
            () => DesignerGeometry.Clean(Math.Clamp(rectangle.Rounding, 0, RectangleItem.MaxRounding) / (double)RectangleItem.MaxRounding * Half()),
            v => rectangle.Rounding = (int)Math.Clamp(Math.Round((v ?? 0) / Half() * RectangleItem.MaxRounding, MidpointRounding.AwayFromZero), 0, RectangleItem.MaxRounding)));
        AddCard(DesignerStrings.Designer_Props_Size, FieldLayout.Pair(width.View, height.View), FieldLayout.Pair(thickness.View, radius.View),
            FieldLayout.Caption(ObjectStrings.Object_Props_CornerRadiusHint));
        StyleCard(rectangle, () => rectangle.OutlineStyle, v => rectangle.OutlineStyle = v, () => rectangle.FillStyle, v => rectangle.FillStyle = v,
            () => rectangle.FillColor, v => rectangle.FillColor = v);
    }

    private void BuildEllipse(EllipseItem ellipse)
    {
        var width = Size(DesignerStrings.Designer_Props_Width, () => ellipse.WidthMm, v => ellipse.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => ellipse.HeightMm, v => ellipse.HeightMm = v);
        var thickness = Thickness(() => ellipse.ThicknessMm, v => ellipse.ThicknessMm = v);
        AddCard(DesignerStrings.Designer_Props_Size, FieldLayout.Pair(width.View, height.View), thickness.View);
        StyleCard(ellipse, () => ellipse.OutlineStyle, v => ellipse.OutlineStyle = v, () => ellipse.FillStyle, v => ellipse.FillStyle = v,
            () => ellipse.FillColor, v => ellipse.FillColor = v);
    }

    private void BuildInverse(InverseItem inverse)
    {
        var width = Size(DesignerStrings.Designer_Props_Width, () => inverse.WidthMm, v => inverse.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => inverse.HeightMm, v => inverse.HeightMm = v);
        AddCard(DesignerStrings.Designer_Props_Size, FieldLayout.Pair(width.View, height.View), FieldLayout.Caption(ObjectStrings.Object_Props_InverseHint));
    }

    // ================= Polygon und Pfeil =================

    private void BuildPolygon(PolygonItem polygon)
    {
        var closed = Add(new CheckField(_context, ObjectStrings.Object_Props_Closed, () => polygon.Closed, v => polygon.Closed = v, rebuild: true));
        var points = Add(new TextField(_context, ObjectStrings.Object_Props_Points, "points:" + polygon.Id, () => FormatPoints(polygon.Points), v =>
        {
            if (ParsePoints(v) is not { } list) return ObjectStrings.Object_Props_PointsInvalid;
            polygon.Points = list;
            return null;
        }, live: false, multiline: true));
        var thickness = Thickness(() => polygon.ThicknessMm, v => polygon.ThicknessMm = v);
        AddCard(DesignerTypeName(polygon), closed.View, points.View, FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Props_PointsHint, DesignerUnits.Symbol(_session.Unit))), thickness.View);
        if (polygon.Closed)
        {
            StyleCard(polygon, () => polygon.OutlineStyle, v => polygon.OutlineStyle = v, () => polygon.FillStyle, v => polygon.FillStyle = v,
                () => polygon.FillColor, v => polygon.FillColor = v);
            return;
        }
        var heads = new (string, ArrowHead)[]
        {
            (ObjectStrings.Object_Arrow_None, ArrowHead.None),
            (ObjectStrings.Object_Arrow_Filled, ArrowHead.Filled),
            (ObjectStrings.Object_Arrow_Open, ArrowHead.Open),
        };
        var start = Add(new ChoiceField<ArrowHead>(_context, ObjectStrings.Object_Props_ArrowStart, heads, () => polygon.ArrowStart, v => polygon.ArrowStart = v));
        var end = Add(new ChoiceField<ArrowHead>(_context, ObjectStrings.Object_Props_ArrowEnd, heads, () => polygon.ArrowEnd, v => polygon.ArrowEnd = v));
        var size = Size(ObjectStrings.Object_Props_ArrowSize, () => polygon.ArrowSizeMm, v => polygon.ArrowSizeMm = v);
        AddCard(ObjectStrings.Object_Props_Arrow, FieldLayout.Pair(start.View, end.View), size.View);
        StyleCard(polygon, () => polygon.OutlineStyle, v => polygon.OutlineStyle = v, null, null, null, null);
    }

    private static string DesignerTypeName(LabelItem item) => ItemKinds.DisplayName(item);

    /// <summary>Ecken als Zeilen „x; y“ in der Anzeigeeinheit.</summary>
    private string FormatPoints(IEnumerable<PointMm> points) => string.Join("\n", points.Select(p =>
        DesignerUnits.Format(p.X, _session.Unit, CultureInfo.CurrentCulture) + "; " + DesignerUnits.Format(p.Y, _session.Unit, CultureInfo.CurrentCulture)));

    /// <summary>Liest Ecken „x; y“ je Zeile (Anzeigeeinheit, Zahlen der Sprache); null bei einem Fehler.</summary>
    internal List<PointMm>? ParsePoints(string text)
    {
        var list = new List<PointMm>();
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(';');
            if (parts.Length != 2
                || !DesignerUnits.TryParseLength(parts[0].Trim(), _session.Unit, CultureInfo.CurrentCulture, out var x)
                || !DesignerUnits.TryParseLength(parts[1].Trim(), _session.Unit, CultureInfo.CurrentCulture, out var y)
                || x < 0 || y < 0 || x > LabelValidator.MaxSizeMm || y > LabelValidator.MaxSizeMm)
                return null;
            list.Add(new PointMm(DesignerGeometry.Clean(x), DesignerGeometry.Clean(y)));
        }
        return list.Count >= 2 ? list : null;
    }

    // ================= Textfeld =================

    /// <summary>Schrift-Karte der Textobjekte mit einer Schrift (Textfeld, Text auf Bogen).</summary>
    private void FontCard(TextItemBase text)
    {
        var font = Add(new ChoiceField<TextFont>(_context, DesignerStrings.Designer_Props_Font,
        [
            (DesignerStrings.Designer_Font_Printer, TextFont.Printer),
            (DesignerStrings.Designer_Font_Graphic, TextFont.Graphic),
        ], () => text.Font, v => text.Font = v, rebuild: true));
        var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_FontHeight, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
            () => text.FontHeightMm, v => text.FontHeightMm = v!.Value));
        var width = Add(new NumberField(_context, DesignerStrings.Designer_Props_FontWidth, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
            () => text.FontWidthMm, v => text.FontWidthMm = v, optional: true, placeholder: DesignerStrings.Designer_Props_SameAsHeight));
        var rows = new List<Control> { font.View, FieldLayout.Pair(height.View, width.View) };
        if (text.Font == TextFont.Graphic)
        {
            var family = Add(new TextField(_context, DesignerStrings.Designer_Props_FontFamily, "family:" + text.Id,
                () => text.FontFamily ?? "", v => { text.FontFamily = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; },
                live: false, placeholder: "Inter"));
            rows.Add(family.View);
            rows.Add(Add(new CheckField(_context, DesignerStrings.Designer_Props_Bold, () => text.Bold, v => text.Bold = v)).View);
            rows.Add(Add(new CheckField(_context, DesignerStrings.Designer_Props_Italic, () => text.Italic, v => text.Italic = v)).View);
        }
        else rows.Add(FieldLayout.Caption(DesignerStrings.Designer_Props_PrinterFontHint));
        rows.Add(Add(new ChoiceField<TextAlign>(_context, DesignerStrings.Designer_Props_Alignment, Alignments, () => text.Alignment, v => text.Alignment = v)).View);
        rows.Add(ColorField(ObjectStrings.Object_Props_TextColor, "color:" + text.Id, () => text.Color, v => text.Color = v).View);
        AddCard(DesignerStrings.Designer_Props_Font, rows.ToArray());
    }

    private void BuildTextBox(TextBoxItem box)
    {
        // Schrift, Stile und Abstände wie beim Text (B5: Schriftliste, Größe in pt, Effekte am Ende)
        BuildContent(box, () => box.Content, v => box.Content = v, multiline: true);
        BuildFontCards(box);
        var width = Size(DesignerStrings.Designer_Props_Width, () => box.WidthMm, v => box.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => box.HeightMm, v => box.HeightMm = v);
        AddCard(ObjectStrings.Object_Props_Frame, FieldLayout.Pair(width.View, height.View));

        var mode = Add(new ChoiceField<TextAutoFit>(_context, ObjectStrings.Object_Props_AutoFit,
        [
            (ObjectStrings.Object_AutoFit_None, TextAutoFit.None),
            (ObjectStrings.Object_AutoFit_FontSize, TextAutoFit.FontSize),
            (ObjectStrings.Object_AutoFit_FontScale, TextAutoFit.FontScale),
            (ObjectStrings.Object_AutoFit_Height, TextAutoFit.Height),
        ], () => box.AutoFit, v => box.AutoFit = v, rebuild: true));
        var rows = new List<Control> { mode.View };
        switch (box.AutoFit)
        {
            case TextAutoFit.FontSize:
                var min = Add(new NumberField(_context, ObjectStrings.Object_Props_MinFont, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
                    () => box.AutoFitMinFontMm, v => box.AutoFitMinFontMm = v, optional: true, placeholder: DesignerUnits.Format(RichTextDrawing.DefaultMinFontMm, _session.Unit, CultureInfo.CurrentCulture)));
                var max = Add(new NumberField(_context, ObjectStrings.Object_Props_MaxFont, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
                    () => box.AutoFitMaxFontMm, v => box.AutoFitMaxFontMm = v, optional: true, placeholder: ObjectStrings.Object_Props_MaxFontDefault));
                rows.Add(FieldLayout.Pair(min.View, max.View));
                break;
            case TextAutoFit.FontScale:
                var minScale = Add(new NumberField(_context, ObjectStrings.Object_Props_MinScale, NumberKind.Decimal, 1, 100000,
                    () => box.AutoFitMinScalePercent, v => box.AutoFitMinScalePercent = v!.Value, suffix: "%"));
                var maxScale = Add(new NumberField(_context, ObjectStrings.Object_Props_MaxScale, NumberKind.Decimal, 1, 100000,
                    () => box.AutoFitMaxScalePercent, v => box.AutoFitMaxScalePercent = v!.Value, suffix: "%"));
                rows.Add(FieldLayout.Pair(minScale.View, maxScale.View));
                break;
        }
        if (box.AutoFit is TextAutoFit.FontSize or TextAutoFit.FontScale)
        {
            var group = Add(new TextField(_context, ObjectStrings.Object_Props_SizeGroup, "group:" + box.Id, () => box.SizeGroup ?? "",
                v => { box.SizeGroup = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; }, live: false, placeholder: ObjectStrings.Object_Props_SizeGroupNone));
            rows.Add(group.View);
            rows.Add(FieldLayout.Caption(ObjectStrings.Object_Props_SizeGroupHint));
        }
        rows.Add(Add(new CheckField(_context, ObjectStrings.Object_Props_IgnoreOverflow, () => box.IgnoreOverflow, v => box.IgnoreOverflow = v)).View);
        AddCard(ObjectStrings.Object_Props_TextFit, rows.ToArray());

        // Umfließ-Konturen links und rechts mit Vorschau (Kontur-Editor)
        var contours = new (string, TextContour)[]
        {
            (ObjectStrings.Object_Contour_Rectangular, TextContour.Rectangular),
            (ObjectStrings.Object_Contour_TopBevel, TextContour.TopBevel),
            (ObjectStrings.Object_Contour_BottomBevel, TextContour.BottomBevel),
            (ObjectStrings.Object_Contour_MiddleCut, TextContour.MiddleCut),
            (ObjectStrings.Object_Contour_TopCut, TextContour.TopCut),
            (ObjectStrings.Object_Contour_BottomCut, TextContour.BottomCut),
        };
        var left = Add(new ChoiceField<TextContour>(_context, ObjectStrings.Object_Props_ContourLeft, contours, () => box.ContourLeft, v => box.ContourLeft = v));
        var right = Add(new ChoiceField<TextContour>(_context, ObjectStrings.Object_Props_ContourRight, contours, () => box.ContourRight, v => box.ContourRight = v));
        var leftWidth = Size(ObjectStrings.Object_Props_ContourWidth, () => box.ContourLeftWidthMm, v => box.ContourLeftWidthMm = v);
        var leftHeight = Size(ObjectStrings.Object_Props_ContourHeight, () => box.ContourLeftHeightMm, v => box.ContourLeftHeightMm = v);
        var rightWidth = Size(ObjectStrings.Object_Props_ContourWidth, () => box.ContourRightWidthMm, v => box.ContourRightWidthMm = v);
        var rightHeight = Size(ObjectStrings.Object_Props_ContourHeight, () => box.ContourRightHeightMm, v => box.ContourRightHeightMm = v);
        var preview = Add(new ContourPreviewField(box));
        AddCard(ObjectStrings.Object_Props_Boundaries, preview.View, left.View, FieldLayout.Pair(leftWidth.View, leftHeight.View),
            right.View, FieldLayout.Pair(rightWidth.View, rightHeight.View), FieldLayout.Caption(ObjectStrings.Object_Props_BoundariesHint));

        BuildEffectCards(box);
    }

    // ================= Formatierter Text =================

    private void BuildRichText(RichTextItem rich)
    {
        var edit = new Button { Content = ObjectStrings.Object_Props_EditRichText, Margin = new Thickness(0, 0, 8, 10) };
        Avalonia.Automation.AutomationProperties.SetName(edit, ObjectStrings.Object_Props_EditRichText);
        edit.Click += (_, _) => EditRichText?.Invoke(rich);
        var paste = new Button { Content = ObjectStrings.Object_Props_PasteRtf, Margin = new Thickness(0, 0, 0, 10) };
        Avalonia.Automation.AutomationProperties.SetName(paste, ObjectStrings.Object_Props_PasteRtf);
        paste.Click += (_, _) => PasteRichText?.Invoke(rich);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(edit);
        buttons.Children.Add(paste);
        var summary = Add(new InfoField(() =>
        {
            var text = string.Join(" ¶ ", (rich.Paragraphs ?? []).Select(p => string.Concat((p.Runs ?? []).Select(r => r.Text))));
            return string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Props_RichSummary, (rich.Paragraphs ?? []).Count,
                text.Length > 120 ? text[..120] + "…" : text);
        }));
        AddCard(DesignerStrings.Designer_Props_Content, buttons, summary.View);

        var width = Size(DesignerStrings.Designer_Props_Width, () => rich.WidthMm, v => rich.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => rich.HeightMm, v => rich.HeightMm = v);
        var mode = Add(new ChoiceField<TextAutoFit>(_context, ObjectStrings.Object_Props_AutoFit,
        [
            (ObjectStrings.Object_AutoFit_None, TextAutoFit.None),
            (ObjectStrings.Object_AutoFit_FontSize, TextAutoFit.FontSize),
            (ObjectStrings.Object_AutoFit_Height, TextAutoFit.Height),
        ], () => rich.AutoFit == TextAutoFit.FontScale ? TextAutoFit.FontSize : rich.AutoFit, v => rich.AutoFit = v, rebuild: true));
        var rows = new List<Control> { FieldLayout.Pair(width.View, height.View), mode.View };
        if (rich.AutoFit is TextAutoFit.FontSize or TextAutoFit.FontScale)
        {
            rows.Add(Add(new NumberField(_context, ObjectStrings.Object_Props_MinFont, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
                () => rich.AutoFitMinFontMm, v => rich.AutoFitMinFontMm = v, optional: true,
                placeholder: DesignerUnits.Format(RichTextDrawing.DefaultMinFontMm, _session.Unit, CultureInfo.CurrentCulture))).View);
        }
        rows.Add(Add(new CheckField(_context, ObjectStrings.Object_Props_IgnoreOverflow, () => rich.IgnoreOverflow, v => rich.IgnoreOverflow = v)).View);
        rows.Add(ColorField(ObjectStrings.Object_Props_TextColor, "color:" + rich.Id, () => rich.Color, v => rich.Color = v).View);
        AddCard(ObjectStrings.Object_Props_Frame, rows.ToArray());
    }

    // ================= Text auf Bogen =================

    private void BuildArcText(ArcTextItem arc)
    {
        BuildContent(arc, () => arc.Content, v => arc.Content = v, multiline: false);
        FontCard(arc);
        var width = Size(DesignerStrings.Designer_Props_Width, () => arc.WidthMm, v => arc.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => arc.HeightMm, v => arc.HeightMm = v);
        var start = AngleField(ObjectStrings.Object_Props_StartAngle, () => arc.StartAngle, v => arc.StartAngle = v);
        var character = Add(new NumberField(_context, ObjectStrings.Object_Props_CharacterAngle, NumberKind.Decimal, -360, 360,
            () => arc.CharacterAngle, v => arc.CharacterAngle = v ?? 0, suffix: ObjectStrings.Object_Props_DegreeUnit));
        var spacing = Add(new NumberField(_context, ObjectStrings.Object_Props_CharacterSpacing, NumberKind.Length, -TextItemBase.MaxSpacingMm, TextItemBase.MaxSpacingMm,
            () => arc.CharacterSpacingMm, v => arc.CharacterSpacingMm = v ?? 0));
        var clockwise = Add(new CheckField(_context, ObjectStrings.Object_Props_Clockwise, () => arc.Clockwise, v => arc.Clockwise = v));
        AddCard(ObjectStrings.Object_Props_Arc, FieldLayout.Pair(width.View, height.View), FieldLayout.Pair(start.View, character.View), spacing.View,
            clockwise.View, FieldLayout.Caption(ObjectStrings.Object_Props_ArcHint));
    }

    // ================= Symbol =================

    private void BuildSymbol(SymbolItem symbol)
    {
        var library = Add(new ChoiceField<string>(_context, ObjectStrings.Object_Props_SymbolLibrary,
            SymbolLibrary.Libraries.Select(l => (SymbolLibrary.LibraryName(l), l)).ToList(),
            () => SymbolLibrary.Libraries.FirstOrDefault(l => string.Equals(l, symbol.Library, StringComparison.OrdinalIgnoreCase)) ?? symbol.Library,
            v =>
            {
                symbol.Library = v;
                symbol.SymbolId = SymbolLibrary.In(v).FirstOrDefault()?.Id ?? "";
            }, rebuild: true));
        var choice = Add(new ChoiceField<string>(_context, ObjectStrings.Object_Props_Symbol,
            SymbolLibrary.In(symbol.Library).Select(s => (s.DisplayName, s.Id)).ToList(),
            () => SymbolLibrary.Find(symbol.Library, symbol.SymbolId)?.Id ?? symbol.SymbolId, v => symbol.SymbolId = v));
        var width = Size(DesignerStrings.Designer_Props_Width, () => symbol.WidthMm, v => symbol.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => symbol.HeightMm, v => symbol.HeightMm = v);
        var color = ColorField(ObjectStrings.Object_Props_LineColor, "color:" + symbol.Id, () => symbol.Color, v => symbol.Color = v);
        // Spezifikation 0.3 §7 C16b: Symbolbibliothek mit Suche und Vorschau (Symbols/PropertyPanel.Symbols.cs)
        AddCard(ItemKinds.DisplayName(symbol), SymbolPickButton(symbol), library.View, choice.View, FieldLayout.Pair(width.View, height.View), color.View,
            FieldLayout.Caption(ObjectStrings.Object_Props_SymbolHint));
    }

    // ================= Tabelle =================

    private void BuildTable(TableItem table)
    {
        var columns = Add(new IntegerField(_context, ObjectStrings.Object_Props_Columns, 1, TableEditing.MaxCount, () => table.Columns.Count,
            v => { TableEditing.SetColumns(table, (int)v!.Value); return null; }));
        var rows = Add(new IntegerField(_context, ObjectStrings.Object_Props_Rows, 1, TableEditing.MaxCount, () => table.Rows.Count,
            v => { TableEditing.SetRows(table, (int)v!.Value); return null; }));
        var widths = Add(new TextField(_context, ObjectStrings.Object_Props_ColumnWidths, "columns:" + table.Id,
            () => TableEditing.FormatSizes(table.Columns.Select(c => c.WidthMm), _session.Unit),
            v => TableEditing.ParseSizes(v, table.Columns.Count, _session.Unit) is { } list
                ? Set(() => { for (int i = 0; i < list.Count; i++) table.Columns[i].WidthMm = list[i]; })
                : ObjectStrings.Object_Props_SizesInvalid, live: false));
        var heights = Add(new TextField(_context, ObjectStrings.Object_Props_RowHeights, "rows:" + table.Id,
            () => TableEditing.FormatSizes(table.Rows.Select(r => r.HeightMm), _session.Unit),
            v => TableEditing.ParseSizes(v, table.Rows.Count, _session.Unit) is { } list
                ? Set(() => { for (int i = 0; i < list.Count; i++) table.Rows[i].HeightMm = list[i]; })
                : ObjectStrings.Object_Props_SizesInvalid, live: false));
        AddCard(ItemKinds.DisplayName(table), FieldLayout.Pair(columns.View, rows.View), widths.View, heights.View,
            FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Props_SizesHint, DesignerUnits.Symbol(_session.Unit))));

        var thickness = Add(new NumberField(_context, DesignerStrings.Designer_Props_Thickness, NumberKind.Length, 0, LabelValidator.MaxSizeMm,
            () => table.BorderThicknessMm, v => table.BorderThicknessMm = v ?? 0));
        var style = Add(new ChoiceField<LineStyle>(_context, ObjectStrings.Object_Props_LineStyle, LineStyles(none: true), () => table.BorderStyle, v => table.BorderStyle = v));
        var inner = Add(new CheckField(_context, ObjectStrings.Object_Props_InnerBorders, () => table.InnerBorders, v => table.InnerBorders = v));
        var padding = Add(new NumberField(_context, ObjectStrings.Object_Props_CellPadding, NumberKind.Length, 0, LabelValidator.MaxSizeMm,
            () => table.CellPaddingMm, v => table.CellPaddingMm = v ?? 0));
        var color = ColorField(ObjectStrings.Object_Props_LineColor, "color:" + table.Id, () => table.Color, v => table.Color = v);
        AddCard(ObjectStrings.Object_Props_Borders, FieldLayout.Pair(thickness.View, padding.View), style.View, inner.View, color.View);

        // Zellen-Editor: Zelle wählen (Zeile, Spalte), Inhalt Text oder Barcode, verbinden
        if (_tableCell.TableId != table.Id) _tableCell = (table.Id, 0, 0);
        var cellRow = Add(new IntegerField(_context, ObjectStrings.Object_Props_CellRow, 1, Math.Max(1, table.Rows.Count), () => _tableCell.Row + 1,
            v => { _tableCell = (table.Id, (int)v!.Value - 1, _tableCell.Column); RequestRebuild(); return null; }));
        var cellColumn = Add(new IntegerField(_context, ObjectStrings.Object_Props_CellColumn, 1, Math.Max(1, table.Columns.Count), () => _tableCell.Column + 1,
            v => { _tableCell = (table.Id, _tableCell.Row, (int)v!.Value - 1); RequestRebuild(); return null; }));
        var cellRows = new List<Control> { FieldLayout.Pair(cellRow.View, cellColumn.View) };
        if (TableEditing.CellAt(table, _tableCell.Row, _tableCell.Column) is { } cell)
        {
            var kind = Add(new ChoiceField<CellContent>(_context, ObjectStrings.Object_Props_CellContent,
            [
                (ObjectStrings.Object_Cell_Empty, CellContent.Empty),
                (DesignerStrings.Designer_Type_Text, CellContent.Text),
                (DesignerStrings.Designer_Type_Barcode, CellContent.Barcode),
            ], () => TableEditing.ContentOf(cell), v => TableEditing.SetContent(table, cell, v), rebuild: true));
            cellRows.Add(kind.View);
            switch (cell.Item)
            {
                case TextItem text:
                    cellRows.Add(Add(new TextField(_context, DesignerStrings.Designer_Props_Content, "cell:" + text.Id, () => text.Content,
                        v => { text.Content = v; return null; }, multiline: true)).View);
                    cellRows.Add(Add(new NumberField(_context, DesignerStrings.Designer_Props_FontHeight, NumberKind.Length, TextItemBase.MinFontMm, TextItemBase.MaxFontMm,
                        () => text.FontHeightMm, v => text.FontHeightMm = v!.Value)).View);
                    break;
                case BarcodeItem barcode:
                    cellRows.Add(Add(new TextField(_context, DesignerStrings.Designer_Props_Content, "cell:" + barcode.Id, () => barcode.Content,
                        v => { barcode.Content = v; return null; })).View);
                    cellRows.Add(Add(new ChoiceField<Core.Model.Symbology>(_context, DesignerStrings.Designer_Props_Symbology,
                        OfferedSymbologies(barcode.Symbology).Select(s => (SymbologyLabel(s), s)).ToList(),
                        () => barcode.Symbology, v => barcode.Symbology = v)).View);
                    cellRows.Add(Add(new NumberField(_context, DesignerStrings.Designer_Props_BarHeight, NumberKind.Length, 1, LabelValidator.MaxBarcodeHeightMm,
                        () => barcode.HeightMm, v => barcode.HeightMm = v!.Value)).View);
                    break;
            }
            var span = Add(new IntegerField(_context, ObjectStrings.Object_Props_ColumnSpan, 1, TableEditing.MaxCount, () => cell.ColumnSpan,
                v => { cell.ColumnSpan = (int)v!.Value; return null; }));
            var rowSpan = Add(new IntegerField(_context, ObjectStrings.Object_Props_RowSpan, 1, TableEditing.MaxCount, () => cell.RowSpan,
                v => { cell.RowSpan = (int)v!.Value; return null; }));
            cellRows.Add(FieldLayout.Pair(span.View, rowSpan.View));
        }
        else cellRows.Add(FieldLayout.Caption(ObjectStrings.Object_Props_CellCovered));
        cellRows.Add(FieldLayout.Caption(ObjectStrings.Object_Props_CellHint));
        AddCard(ObjectStrings.Object_Props_Cell, cellRows.ToArray());

        static string? Set(Action action)
        {
            action();
            return null;
        }
    }

    // ================= Vorlagenbild, RFID, NFC =================

    private void BuildTracingImage(TracingImageItem tracing)
    {
        var load = new Button { Content = DesignerStrings.Designer_Props_LoadImage, Margin = new Thickness(0, 0, 0, 10) };
        Avalonia.Automation.AutomationProperties.SetName(load, DesignerStrings.Designer_Props_LoadImage);
        load.Click += (_, _) => LoadTracingImage?.Invoke(tracing);
        var link = new Button { Content = ImageStrings.Image_Background_LinkFile, Margin = new Thickness(0, 0, 0, 10) };
        Avalonia.Automation.AutomationProperties.SetName(link, ImageStrings.Image_Background_LinkFile);
        link.Click += (_, _) => LinkTracingImage?.Invoke(tracing);
        var width = Size(DesignerStrings.Designer_Props_Width, () => tracing.WidthMm, v => tracing.WidthMm = v);
        var height = Size(DesignerStrings.Designer_Props_Height, () => tracing.HeightMm, v => tracing.HeightMm = v);
        var opacity = Add(new IntegerField(_context, ObjectStrings.Object_Props_Opacity, 1, 100, () => tracing.OpacityPercent,
            v => { tracing.OpacityPercent = (int)v!.Value; return null; }, suffix: "%"));
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Children = { load, link } };
        var rows = new List<Control> { buttons };
        // Verknüpfte Datei: ihr Pfad (Hilfe bei fehlenden Dateien)
        if (string.IsNullOrWhiteSpace(tracing.ImageBase64) && tracing.Path is { Length: > 0 } path)
            rows.Add(FieldLayout.Caption(ImageStrings.Image_Source_Linked + ": " + path));
        rows.AddRange([FieldLayout.Pair(width.View, height.View), opacity.View, FieldLayout.Caption(ObjectStrings.Object_Props_TracingHint)]);
        AddCard(ItemKinds.DisplayName(tracing), [.. rows]);
    }

    private void BuildRfid(RfidTagItem rfid)
    {
        var write = Add(new CheckField(_context, ObjectStrings.Object_Props_RfidWrite, () => rfid.WriteEnabled, v => rfid.WriteEnabled = v));
        var tagType = Add(new TextField(_context, ObjectStrings.Object_Props_TagType, "tag:" + rfid.Id, () => rfid.TagType ?? "",
            v => { rfid.TagType = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; }, live: false, placeholder: ObjectStrings.Object_Props_PrinterSetting));
        var rows = new List<Control> { write.View, tagType.View };
        if (rfid.Fields.Count == 0) rfid.Fields.Add(new RfidDataField());
        var field = rfid.Fields[0];
        rows.Add(Add(new ChoiceField<RfidBank>(_context, ObjectStrings.Object_Props_RfidBank,
            Enum.GetValues<RfidBank>().Select(b => (b.ToString().ToUpperInvariant(), b)).ToList(), () => field.Bank, v => field.Bank = v)).View);
        rows.Add(Add(new TextField(_context, ObjectStrings.Object_Props_RfidData, "rfid:" + rfid.Id, () => field.Data,
            v => { field.Data = v; return null; }, placeholder: "3000…")).View);
        rows.Add(FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Props_TagHint, rfid.Fields.Count)));
        AddCard(ItemKinds.DisplayName(rfid), rows.ToArray());
    }

    private void BuildNfc(NfcTagItem nfc)
    {
        var data = Add(new TextField(_context, ObjectStrings.Object_Props_NfcData, "nfc:" + nfc.Id, () => nfc.Data, v => { nfc.Data = v; return null; }));
        var tagType = Add(new TextField(_context, ObjectStrings.Object_Props_TagType, "tag:" + nfc.Id, () => nfc.TagType ?? "",
            v => { nfc.TagType = string.IsNullOrWhiteSpace(v) ? null : v.Trim(); return null; }, live: false, placeholder: ObjectStrings.Object_Props_PrinterSetting));
        var lockTag = Add(new CheckField(_context, ObjectStrings.Object_Props_NfcLock, () => nfc.Lock, v => nfc.Lock = v));
        AddCard(ItemKinds.DisplayName(nfc), data.View, tagType.View, lockTag.View, FieldLayout.Caption(ObjectStrings.Object_Props_NfcHint));
    }
}
