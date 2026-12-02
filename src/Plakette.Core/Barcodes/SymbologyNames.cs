// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes;

/// <summary>Anzeigenamen der Barcode-Typen in der Sprache der Oberfläche.</summary>
public static class SymbologyNames
{
    /// <summary>Name des Typs, z. B. „Code 128“, „EAN-13 + 2“; ein undefinierter Wert ergibt seine Zahl.</summary>
    public static string DisplayName(Symbology symbology) => symbology switch
    {
        Symbology.Code128 => DesignerStrings.Designer_Symbology_Code128,
        Symbology.Gs1_128 => DesignerStrings.Designer_Symbology_Gs1_128,
        Symbology.Code39 => DesignerStrings.Designer_Symbology_Code39,
        Symbology.Code93 => DesignerStrings.Designer_Symbology_Code93,
        Symbology.Ean13 => DesignerStrings.Designer_Symbology_Ean13,
        Symbology.Ean8 => DesignerStrings.Designer_Symbology_Ean8,
        Symbology.UpcA => DesignerStrings.Designer_Symbology_UpcA,
        Symbology.UpcE => DesignerStrings.Designer_Symbology_UpcE,
        Symbology.Interleaved2of5 => DesignerStrings.Designer_Symbology_Interleaved2of5,
        Symbology.Codabar => DesignerStrings.Designer_Symbology_Codabar,
        Symbology.QrCode => DesignerStrings.Designer_Symbology_QrCode,
        Symbology.DataMatrix => DesignerStrings.Designer_Symbology_DataMatrix,
        Symbology.Gs1DataMatrix => DesignerStrings.Designer_Symbology_Gs1DataMatrix,
        Symbology.Pdf417 => DesignerStrings.Designer_Symbology_Pdf417,
        Symbology.Aztec => DesignerStrings.Designer_Symbology_Aztec,
        Symbology.Code128A => DesignerStrings.Designer_Symbology_Code128A,
        Symbology.Code128B => DesignerStrings.Designer_Symbology_Code128B,
        Symbology.Code128C => DesignerStrings.Designer_Symbology_Code128C,
        Symbology.Code32 => DesignerStrings.Designer_Symbology_Code32,
        Symbology.Code39FullAscii => DesignerStrings.Designer_Symbology_Code39FullAscii,
        Symbology.Code39TriOptic => DesignerStrings.Designer_Symbology_Code39TriOptic,
        Symbology.Dun14 => DesignerStrings.Designer_Symbology_Dun14,
        Symbology.Ean14 => DesignerStrings.Designer_Symbology_Ean14,
        Symbology.Itf14 => DesignerStrings.Designer_Symbology_Itf14,
        Symbology.Itf16 => DesignerStrings.Designer_Symbology_Itf16,
        Symbology.Sscc => DesignerStrings.Designer_Symbology_Sscc,
        Symbology.Sscc18 => DesignerStrings.Designer_Symbology_Sscc18,
        Symbology.UpcCaseCode => DesignerStrings.Designer_Symbology_UpcCaseCode,
        Symbology.Bookland => DesignerStrings.Designer_Symbology_Bookland,
        Symbology.Ean13Plus2 => DesignerStrings.Designer_Symbology_Ean13Plus2,
        Symbology.Ean13Plus5 => DesignerStrings.Designer_Symbology_Ean13Plus5,
        Symbology.Ean8Plus2 => DesignerStrings.Designer_Symbology_Ean8Plus2,
        Symbology.Ean8Plus5 => DesignerStrings.Designer_Symbology_Ean8Plus5,
        Symbology.UpcAPlus2 => DesignerStrings.Designer_Symbology_UpcAPlus2,
        Symbology.UpcAPlus5 => DesignerStrings.Designer_Symbology_UpcAPlus5,
        Symbology.UpcEPlus2 => DesignerStrings.Designer_Symbology_UpcEPlus2,
        Symbology.UpcEPlus5 => DesignerStrings.Designer_Symbology_UpcEPlus5,
        Symbology.Msi => DesignerStrings.Designer_Symbology_Msi,
        Symbology.Plessey => DesignerStrings.Designer_Symbology_Plessey,
        Symbology.Anker => DesignerStrings.Designer_Symbology_Anker,
        Symbology.IntelligentMail => DesignerStrings.Designer_Symbology_IntelligentMail,
        Symbology.Gs1DataBar => DesignerStrings.Designer_Symbology_Gs1DataBar,
        Symbology.Gs1DataBarExpandedStacked => DesignerStrings.Designer_Symbology_Gs1DataBarExpandedStacked,
        Symbology.Gs1QrCode => DesignerStrings.Designer_Symbology_Gs1QrCode,
        Symbology.MicroQrCode => DesignerStrings.Designer_Symbology_MicroQrCode,
        Symbology.MicroPdf417 => DesignerStrings.Designer_Symbology_MicroPdf417,
        Symbology.MaxiCode => DesignerStrings.Designer_Symbology_MaxiCode,
        Symbology.Gs1DigitalLinkQr => DesignerStrings.Designer_Symbology_Gs1DigitalLinkQr,
        Symbology.Gs1DigitalLinkDataMatrix => DesignerStrings.Designer_Symbology_Gs1DigitalLinkDataMatrix,
        Symbology.Postnet => DesignerStrings.Designer_Symbology_Postnet,
        Symbology.Planet => DesignerStrings.Designer_Symbology_Planet,
        Symbology.RoyalMail4State => DesignerStrings.Designer_Symbology_RoyalMail4State,
        Symbology.Kix => DesignerStrings.Designer_Symbology_Kix,
        Symbology.Pharmacode => DesignerStrings.Designer_Symbology_Pharmacode,
        Symbology.Bc412 => DesignerStrings.Designer_Symbology_Bc412,
        Symbology.CodablockF => DesignerStrings.Designer_Symbology_CodablockF,
        Symbology.GridMatrix => DesignerStrings.Designer_Symbology_GridMatrix,
        Symbology.UpcE1 => DesignerStrings.Designer_Symbology_UpcE1,
        _ => ((int)symbology).ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
