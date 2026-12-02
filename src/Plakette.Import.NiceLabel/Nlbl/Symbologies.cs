// SPDX-License-Identifier: MIT
using Plakette.Import.NiceLabel.Model;

namespace Plakette.Import.NiceLabel.Nlbl;

/// <summary>Familie einer Symbologie (bestimmt die typspezifischen Parameter).</summary>
internal enum BarcodeFamily { Linear, Code39, Code128, EanUpc, Itf, Qr, MicroQr, Datamatrix, Pdf417, MicroPdf, Aztec, MaxiCode, DataBar, IntelligentMail }

/// <summary>Eine Symbologie mit ihren typabhängigen Standardwerten.</summary>
internal sealed record Symbology(
    string ClassName,
    string PluginId,
    BarcodeFamily Family,
    bool Is2D = false,
    bool? QuietZones = null,
    bool? DescenderBars = null,
    HumanInterpretationPosition? Hri = null,
    int? CodePage = null,
    bool? AutomaticCheckDigit = null,
    bool? DisplayAsterisk = null);

/// <summary>Alle 46 Barcode-Datenklassen.</summary>
internal static class Symbologies
{
    private static readonly HumanInterpretationPosition None = HumanInterpretationPosition.NoInterpretation;

    internal static readonly IReadOnlyList<Symbology> All =
    [
        new("AnkerBarcodeData", "Anker", BarcodeFamily.Linear),
        new("BooklandBarcodeData", "Bookland", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true, Hri: HumanInterpretationPosition.Above),
        new("CodabarBarcodeData", "Codabar", BarcodeFamily.Linear),
        new("Code93BarcodeData", "Code93", BarcodeFamily.Linear),
        new("Code128BarcodeData", "Code128", BarcodeFamily.Code128),
        new("Code128ABarcodeData", "Code128A", BarcodeFamily.Code128),
        new("Code128BBarcodeData", "Code128B", BarcodeFamily.Code128),
        new("Code128CBarcodeData", "Code128C", BarcodeFamily.Code128),
        new("Code32BarcodeData", "Code32", BarcodeFamily.Code39, DisplayAsterisk: false),
        new("Code39BarcodeData", "Code39", BarcodeFamily.Code39),
        new("Code39FullAsciiBarcodeData", "Code39FullAscii", BarcodeFamily.Code39),
        new("Code39TriOpticBarcodeData", "Code39TriOptic", BarcodeFamily.Code39),
        new("Dun14BarcodeData", "Dun14", BarcodeFamily.Code128),
        new("Ean13BarcodeData", "Ean13", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("Ean13Addon2BarcodeData", "Ean13Addon2", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("Ean13Addon5BarcodeData", "Ean13Addon5", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("Ean14BarcodeData", "Ean14", BarcodeFamily.Code128, AutomaticCheckDigit: true),
        new("Ean8BarcodeData", "Ean8", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("Ean8Addon2BarcodeData", "Ean8Addon2", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("Ean8Addon5BarcodeData", "Ean8Addon5", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("GS1128BarcodeData", "GS1128", BarcodeFamily.Code128, QuietZones: true, Hri: None),
        new("Interleaved2of5BarcodeData", "Interleaved2of5", BarcodeFamily.Linear),
        new("Itf14BarcodeData", "Itf14", BarcodeFamily.Itf, QuietZones: false),
        new("Itf16BarcodeData", "Itf16", BarcodeFamily.Itf, QuietZones: false),
        new("MsiBarcodeData", "Msi", BarcodeFamily.Linear),
        new("PlesseyBarcodeData", "Plessy", BarcodeFamily.Linear),
        new("SsccBarcodeData", "Sscc", BarcodeFamily.Code128, QuietZones: true, Hri: None),
        new("Sscc18BarcodeData", "Sscc18", BarcodeFamily.Code128, QuietZones: true),
        new("UpcCaseCodeBarcodeData", "UpcCaseCode", BarcodeFamily.Code128),
        new("UpcABarcodeData", "UpcA", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("UpcAAddon2BarcodeData", "UpcAAddon2", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("UpcAAddon5BarcodeData", "UpcAAddon5", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("UpcEBarcodeData", "UpcE", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("UpcEAddon2BarcodeData", "UpcEAddon2", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("UpcEAddon5BarcodeData", "UpcEAddon5", BarcodeFamily.EanUpc, QuietZones: true, DescenderBars: true),
        new("IntelligentMailBarcodeData", "IntelligentMailBarcode", BarcodeFamily.IntelligentMail, Hri: None),
        new("AztecBarcodeData", "Aztec", BarcodeFamily.Aztec, Is2D: true, Hri: None),
        new("DatamatrixBarcodeData", "Datamatrix", BarcodeFamily.Datamatrix, Is2D: true, Hri: None),
        new("GS1DatamatrixBarcodeData", "GS1Datamatrix", BarcodeFamily.Datamatrix, Is2D: true, Hri: None),
        new("QRBarcodeData", "QR", BarcodeFamily.Qr, Is2D: true, Hri: None, CodePage: 932),
        new("GS1QRBarcodeData", "GS1QR", BarcodeFamily.Qr, Is2D: true, Hri: None, CodePage: 932),
        new("MicroQRBarcodeData", "Mqr", BarcodeFamily.MicroQr, Is2D: true, Hri: None, CodePage: 932),
        new("Pdf417BarcodeData", "Pdf417", BarcodeFamily.Pdf417, Is2D: true, Hri: None),
        new("MicroPdfBarcodeData", "MicroPDF", BarcodeFamily.MicroPdf, Is2D: true, Hri: None),
        new("MaxiCodeBarcodeData", "MaxiCode", BarcodeFamily.MaxiCode, Is2D: true, Hri: None),
        new("GS1DataBarBarcodeData", "GS1DataBar", BarcodeFamily.DataBar, Is2D: true, DescenderBars: true, Hri: None, AutomaticCheckDigit: false),
    ];

    private static readonly Dictionary<string, Symbology> ByClass = All.ToDictionary(s => s.ClassName, StringComparer.Ordinal);

    /// <summary>Symbologie zum Klassennamen oder null.</summary>
    internal static Symbology? Find(string className) => ByClass.GetValueOrDefault(className);
}
