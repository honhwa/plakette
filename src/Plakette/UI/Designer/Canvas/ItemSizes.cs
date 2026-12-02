// SPDX-License-Identifier: MIT
using Plakette.Core.Format;
using Plakette.Core.Model;

namespace Plakette.UI.Designer;

/// <summary>
/// Maße der Objekte im Modell (mm, vor der Drehung): welche Objektart eine eigene Breite bzw. Höhe hat, wie man sie liest
/// und setzt. Was keine eigene Größe hat (Barcode, einfacher Text), bekommt sie aus dem Layout.
/// </summary>
internal static class ItemSizes
{
    /// <summary>Breite des Objekts vor der Drehung, wenn es eine eigene hat (Rechteck, Bild, Linie, Textbox …), sonst null.</summary>
    public static double? Width(LabelItem item) => item switch
    {
        RectangleItem r => r.WidthMm,
        EllipseItem e => e.WidthMm,
        ImageItem i => i.WidthMm,
        LineItem l => l.LengthMm,
        TextItem { BoxWidthMm: { } box } => box,
        TextBoxItem t => t.WidthMm,
        RichTextItem r => r.WidthMm,
        InverseItem i => i.WidthMm,
        SymbolItem s => s.WidthMm,
        TracingImageItem t => t.WidthMm,
        GroupItem g => g.WidthMm,
        // Text auf Bogen und Polygon (B4, ObjectKinds)
        _ => ObjectKinds.Size(item)?.Width,
    };

    /// <summary>Höhe des Objekts vor der Drehung, wenn es eine eigene hat, sonst null.</summary>
    public static double? Height(LabelItem item) => item switch
    {
        RectangleItem r => r.HeightMm,
        EllipseItem e => e.HeightMm,
        ImageItem i => i.HeightMm,
        LineItem l => l.ThicknessMm,
        TextBoxItem t => t.HeightMm,
        RichTextItem r => r.HeightMm,
        InverseItem i => i.HeightMm,
        SymbolItem s => s.HeightMm,
        TracingImageItem t => t.HeightMm,
        GroupItem g => g.HeightMm,
        _ => ObjectKinds.Size(item)?.Height,
    };

    /// <summary>Lässt sich die Breite mit der Maus ändern (Griffe links/rechts)?</summary>
    public static bool CanResizeWidth(LabelItem item) => Width(item) is not null;

    /// <summary>Lässt sich die Höhe mit der Maus ändern (Griffe oben/unten)? Linien nur in der Länge.</summary>
    public static bool CanResizeHeight(LabelItem item) => item is not LineItem and not TextItem && Height(item) is not null;

    /// <summary>Kleinste und größte Länge eines Maßes (mm).</summary>
    public static double Clamp(LabelItem item, double value) => item is TextItem
        ? Math.Clamp(DesignerGeometry.Clean(value), LabelValidator.MinSizeMm, LabelSetup.MaxWidthMm)
        : Math.Clamp(DesignerGeometry.Clean(value), LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm);

    /// <summary>Setzt Breite und/oder Höhe vor der Drehung (null = unverändert); Gruppen skalieren ihre Kinder mit.</summary>
    public static void Set(LabelItem item, double? width, double? height)
    {
        if (item is GroupItem group)
        {
            ScaleGroup(group, width, height);
            return;
        }
        double w = width is { } a ? Clamp(item, a) : 0, h = height is { } b ? Clamp(item, b) : 0;
        switch (item)
        {
            case RectangleItem r: if (width is not null) r.WidthMm = w; if (height is not null) r.HeightMm = h; break;
            case EllipseItem e: if (width is not null) e.WidthMm = w; if (height is not null) e.HeightMm = h; break;
            case ImageItem i: if (width is not null) i.WidthMm = w; if (height is not null) i.HeightMm = h; break;
            case LineItem l: if (width is not null) l.LengthMm = w; break;
            case TextItem t: if (width is not null) t.BoxWidthMm = w; break;
            case TextBoxItem t: if (width is not null) t.WidthMm = w; if (height is not null) t.HeightMm = h; break;
            case RichTextItem r: if (width is not null) r.WidthMm = w; if (height is not null) r.HeightMm = h; break;
            case InverseItem i: if (width is not null) i.WidthMm = w; if (height is not null) i.HeightMm = h; break;
            case SymbolItem s: if (width is not null) s.WidthMm = w; if (height is not null) s.HeightMm = h; break;
            case TracingImageItem t: if (width is not null) t.WidthMm = w; if (height is not null) t.HeightMm = h; break;
            // Text auf Bogen, Polygon (gestreckt): B4
            default: ObjectKinds.SetSize(item, width is null ? null : w, height is null ? null : h); break;
        }
    }

    /// <summary>
    /// Größe einer Gruppe ändern (IC-419): Rahmen auf die neue Größe, die Kinder werden im selben Verhältnis verschoben und –
    /// wo sie eine eigene Größe bzw. Schrift haben – mit skaliert.
    /// </summary>
    private static void ScaleGroup(GroupItem group, double? width, double? height)
    {
        double oldW = group.WidthMm > 0 ? group.WidthMm : 1, oldH = group.HeightMm > 0 ? group.HeightMm : 1;
        double fx = width is { } w ? Math.Max(LabelValidator.MinSizeMm, w) / oldW : 1;
        double fy = height is { } h ? Math.Max(LabelValidator.MinSizeMm, h) / oldH : 1;
        if (width is not null) group.WidthMm = DesignerGeometry.Clean(oldW * fx);
        if (height is not null) group.HeightMm = DesignerGeometry.Clean(oldH * fy);
        foreach (var child in group.Items ?? [])
        {
            if (child is null) continue;
            child.X = DesignerGeometry.Clean(child.X * fx);
            child.Y = DesignerGeometry.Clean(child.Y * fy);
            if (child.RelativeX is { } rx) rx.OffsetMm = DesignerGeometry.Clean(rx.OffsetMm * fx);
            if (child.RelativeY is { } ry) ry.OffsetMm = DesignerGeometry.Clean(ry.OffsetMm * fy);
            bool quarter = ItemGeometry.QuarterTurnOf(child.Angle) is Rotation.R90 or Rotation.R270;
            double cw = quarter ? fy : fx, ch = quarter ? fx : fy;
            switch (child)
            {
                case TextItemBase text:
                    text.FontHeightMm = Math.Clamp(DesignerGeometry.Clean(text.FontHeightMm * ch), TextItem.MinFontMm, TextItem.MaxFontMm);
                    if (text.FontWidthMm is { } fw) text.FontWidthMm = Math.Clamp(DesignerGeometry.Clean(fw * cw), TextItem.MinFontMm, TextItem.MaxFontMm);
                    break;
                case BarcodeItem barcode:
                    barcode.HeightMm = Math.Clamp(DesignerGeometry.Clean(barcode.HeightMm * ch), 1, LabelValidator.MaxBarcodeHeightMm);
                    break;
            }
            if (child is GroupItem || Width(child) is not null)
                Set(child, Width(child) is { } own ? own * cw : null, child is LineItem || Height(child) is null ? null : Height(child)!.Value * ch);
        }
    }
}
