// SPDX-License-Identifier: MIT
using Plakette.Core.Resources;

namespace Plakette.Core.Model;

/// <summary>Anzeigenamen der Objektarten in der Sprache der Oberfläche.</summary>
public static class ItemKinds
{
    /// <summary>Bezeichnung der Objektart („Text“, „Textfeld“, „Gruppe“ …).</summary>
    public static string DisplayName(LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item switch
        {
            TextItem => DesignerStrings.Designer_Type_Text,
            BarcodeItem => DesignerStrings.Designer_Type_Barcode,
            LineItem => DesignerStrings.Designer_Type_Line,
            RectangleItem => DesignerStrings.Designer_Type_Rectangle,
            EllipseItem => DesignerStrings.Designer_Type_Ellipse,
            ImageItem => DesignerStrings.Designer_Type_Image,
            TextBoxItem => DesignerStrings.Designer_Type_TextBox,
            RichTextItem => DesignerStrings.Designer_Type_RichText,
            ArcTextItem => DesignerStrings.Designer_Type_ArcText,
            InverseItem => DesignerStrings.Designer_Type_Inverse,
            PolygonItem => DesignerStrings.Designer_Type_Polygon,
            SymbolItem => DesignerStrings.Designer_Type_Symbol,
            TracingImageItem => DesignerStrings.Designer_Type_TracingImage,
            GroupItem => DesignerStrings.Designer_Type_Group,
            TableItem => DesignerStrings.Designer_Type_Table,
            RfidTagItem => DesignerStrings.Designer_Type_Rfid,
            NfcTagItem => DesignerStrings.Designer_Type_Nfc,
            _ => DesignerStrings.Designer_Type_Object,
        };
    }

    /// <summary>
    /// Name für Meldungen: der Name des Objekts, sonst sein automatischer Name wie in der Objektliste („Barcode 1“,
    /// <see cref="ItemNames"/>), erst ohne beides die Kennung.
    /// </summary>
    public static string MessageName(LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ItemNames.NameOf(item) ?? item.Id;
    }
}
