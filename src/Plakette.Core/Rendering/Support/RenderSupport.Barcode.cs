// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

// Barcode: was Vorschau und Druck von BarcodeItem darstellen (B6)
internal static partial class RenderSupport
{
    private static ItemSupport BarcodeSupport => new(
        [
            "symbology",
            "content",
            // B10: Read & Print (ZplWriter.Rfid.cs)
            "readFromTag",
            "moduleWidthDots",
            "heightMm",
            "ratio",
            "spaceCorrectionDots",
            "quietZones",
            "descenderBars",
            "humanReadable",
            "humanReadableAlignment",
            "humanReadableFont",
            "humanReadableAutoScale",
            "checkDigit",
            "checkDigitProvided",
            "checkDigitInText",
            "checkDigitAlgorithm",
            "mirrorHorizontal",
            "mirrorVertical",
            "codePage",
            "bearerBar",
            "bearerBarThickness",
            "interCharacterGap",
            "showStartStop",
            "quietZoneMarkers",
            "upcENumberSystem",
            "code128Mode",
            "addOn",
            "qrErrorCorrection",
            "qrVersion",
            "qrEncoding",
            "dataMatrixShape",
            "dataMatrixRows",
            "dataMatrixColumns",
            "pdf417Security",
            "pdf417Columns",
            "pdf417Rows",
            "pdf417Truncated",
            "pdf417RowHeightFactor",
            "microPdfVersion",
            "microPdfReaderInit",
            "aztecErrorCorrectionPercent",
            "aztecFormat",
            "aztecLayers",
            "maxiCodeMode",
            "dataBarType",
            "dataBarSegmentsPerRow",
            "tildeEscapes",
            "rules",
        ],
        static item => item switch
        {
            BarcodeItem barcode when !BarcodeEncoder.IsSupported(barcode.Symbology) => "symbology",
            // Composite-Varianten (2D-Anteil CC-A/B/C) erzeugt die Bibliothek nicht
            BarcodeItem { Symbology: Symbology.Gs1DataBar, DataBarType: > DataBarType.ExpandedStacked } => "dataBarType",
            _ => null,
        },
        Colors: true);
}
