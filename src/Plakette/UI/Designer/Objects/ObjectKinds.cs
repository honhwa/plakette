// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// Die Objektarten von B4 im Designer: Einträge des Menüs „Einfügen“, neue Objekte mit Standardwerten und die Maße, die
/// sich mit den Griffen ändern lassen.
/// </summary>
internal static class ObjectKinds
{
    /// <summary>Weitere Objektarten im Menü „Einfügen“ (nach Text, Barcode, Linie, Rechteck, Ellipse, Bild).</summary>
    public static IReadOnlyList<(string Header, ItemKind Kind)> Insertable =>
    [
        (DesignerStrings.Designer_Type_TextBox, ItemKind.TextBox),
        (DesignerStrings.Designer_Type_RichText, ItemKind.RichText),
        (ObjectStrings.Object_Insert_RichTextClipboard, ItemKind.RichTextFromClipboard),
        (DesignerStrings.Designer_Type_ArcText, ItemKind.ArcText),
        (DesignerStrings.Designer_Type_Table, ItemKind.Table),
        (DesignerStrings.Designer_Type_Polygon, ItemKind.Polygon),
        (ObjectStrings.Object_Insert_Arrow, ItemKind.Arrow),
        (DesignerStrings.Designer_Type_Inverse, ItemKind.Inverse),
        (ObjectStrings.Object_Insert_Symbol, ItemKind.Symbol),
        (ObjectStrings.Object_Insert_TracingImage, ItemKind.TracingImage),
        (DesignerStrings.Designer_Type_Rfid, ItemKind.Rfid),
        (DesignerStrings.Designer_Type_Nfc, ItemKind.Nfc),
    ];

    /// <summary>Neues Objekt einer Art von B4 mit sinnvollen Standardwerten; null für andere Arten.</summary>
    public static LabelItem? Create(ItemKind kind) => kind switch
    {
        ItemKind.TextBox => new TextBoxItem { Content = Template.Escape(DesignerStrings.Designer_Type_TextBox) },
        ItemKind.RichText => new RichTextItem
        {
            Paragraphs = [new RichTextParagraph { Runs = [new RichTextRun { Text = Template.Escape(DesignerStrings.Designer_Type_RichText), Bold = true }] }],
        },
        ItemKind.ArcText => new ArcTextItem { Content = Template.Escape(DesignerStrings.Designer_Type_ArcText), Font = TextFont.Graphic, Alignment = TextAlign.Center },
        ItemKind.Table => new TableItem
        {
            Columns = [new TableColumn(), new TableColumn()],
            Rows = [new TableRow { Cells = [new TableCell(), new TableCell()] }, new TableRow { Cells = [new TableCell(), new TableCell()] }],
        },
        ItemKind.Polygon => new PolygonItem { Points = [new PointMm(0, 10), new PointMm(10, 10), new PointMm(5, 0)] },
        ItemKind.Arrow => new PolygonItem { Closed = false, Points = [new PointMm(0, 2), new PointMm(20, 2)], ArrowEnd = ArrowHead.Filled },
        ItemKind.Inverse => new InverseItem(),
        ItemKind.Symbol => new SymbolItem { Library = SymbolLibrary.Ghs, SymbolId = "ghs07" },
        ItemKind.Rfid => new RfidTagItem { Fields = [new RfidDataField()] },
        ItemKind.Nfc => new NfcTagItem(),
        ItemKind.TracingImage => new TracingImageItem(),
        _ => null,
    };

    /// <summary>
    /// Formen merken sich die letzte Einstellung als Vorgabe (Kapitel 14 OB-269): Ein neues Objekt bekommt Strichstärke,
    /// Strich- und Füllart, Farben und Rundung des zuletzt angelegten Objekts derselben Art im Etikett (bei Polygonen
    /// derselben Form, offen oder geschlossen). Ergebnis: ob es ein solches Objekt gab.
    /// </summary>
    public static bool TakeStyle(LabelItem item, IEnumerable<LabelItem?> items)
    {
        var last = ItemTree.Flatten(items).LastOrDefault(i => i.GetType() == item.GetType() && (item is not PolygonItem p || ((PolygonItem)i).Closed == p.Closed));
        switch (item, last)
        {
            case (LineItem line, LineItem from):
                line.ThicknessMm = from.ThicknessMm;
                line.Style = from.Style;
                line.Color = from.Color;
                return true;
            case (RectangleItem rect, RectangleItem from):
                rect.ThicknessMm = from.ThicknessMm;
                rect.OutlineStyle = from.OutlineStyle;
                rect.FillStyle = from.FillStyle;
                rect.FillColor = from.FillColor;
                rect.Color = from.Color;
                rect.Rounding = from.Rounding;
                return true;
            case (EllipseItem ellipse, EllipseItem from):
                ellipse.ThicknessMm = from.ThicknessMm;
                ellipse.OutlineStyle = from.OutlineStyle;
                ellipse.FillStyle = from.FillStyle;
                ellipse.FillColor = from.FillColor;
                ellipse.Color = from.Color;
                return true;
            case (PolygonItem polygon, PolygonItem from):
                polygon.ThicknessMm = from.ThicknessMm;
                polygon.OutlineStyle = from.OutlineStyle;
                polygon.FillStyle = from.FillStyle;
                polygon.FillColor = from.FillColor;
                polygon.Color = from.Color;
                polygon.ArrowSizeMm = from.ArrowSizeMm;
                return true;
        }
        return false;
    }

    /// <summary>Breite und Höhe (mm, vor der Drehung) von Objekten mit Rahmen; null = kein solches Objekt.</summary>
    public static (double Width, double Height)? Size(LabelItem item) => item switch
    {
        TextBoxItem t => (t.WidthMm, t.HeightMm),
        RichTextItem r => (r.WidthMm, r.HeightMm),
        ArcTextItem a => (a.WidthMm, a.HeightMm),
        InverseItem i => (i.WidthMm, i.HeightMm),
        SymbolItem s => (s.WidthMm, s.HeightMm),
        TracingImageItem v => (v.WidthMm, v.HeightMm),
        PolygonItem { Points.Count: > 0 } p => (Math.Max(0.1, p.Points.Max(q => q.X)), Math.Max(0.1, p.Points.Max(q => q.Y))),
        _ => null,
    };

    /// <summary>Setzt Breite und/oder Höhe (null = bleibt); ein Polygon wird dafür gestreckt.</summary>
    public static void SetSize(LabelItem item, double? width, double? height)
    {
        switch (item)
        {
            case TextBoxItem t:
                t.WidthMm = width ?? t.WidthMm;
                t.HeightMm = height ?? t.HeightMm;
                break;
            case RichTextItem r:
                r.WidthMm = width ?? r.WidthMm;
                r.HeightMm = height ?? r.HeightMm;
                break;
            case ArcTextItem a:
                a.WidthMm = width ?? a.WidthMm;
                a.HeightMm = height ?? a.HeightMm;
                break;
            case InverseItem i:
                i.WidthMm = width ?? i.WidthMm;
                i.HeightMm = height ?? i.HeightMm;
                break;
            case SymbolItem s:
                s.WidthMm = width ?? s.WidthMm;
                s.HeightMm = height ?? s.HeightMm;
                break;
            case TracingImageItem v:
                v.WidthMm = width ?? v.WidthMm;
                v.HeightMm = height ?? v.HeightMm;
                break;
            case PolygonItem p when Size(p) is { } size:
                double fx = width is { } w ? w / size.Width : 1, fy = height is { } h ? h / size.Height : 1;
                p.Points = p.Points.Select(q => new PointMm(DesignerGeometry.Clean(q.X * fx), DesignerGeometry.Clean(q.Y * fy))).ToList();
                break;
        }
    }
}
