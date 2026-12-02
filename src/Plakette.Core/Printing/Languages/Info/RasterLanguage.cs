// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung von Raster (B17, Spezifikation 0.3 §4.2): das Etikett als Bild an einen Systemdrucker über seinen Treiber
/// bzw. als PDF in eine Datei (<see cref="Raster.RasterPrinting"/>). Setzt zusätzlich Seitenlayout und Bogen
/// (<see cref="Raster.SheetComposer"/>) und den doppelseitigen Druck über den Treiber um; Vollfarbe, freie Drehung.
/// </summary>
internal static class RasterLanguage
{
    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Raster,
        "raster",
        () => DeviceStrings.Device_Language_Raster,
        ".pdf",
        () => DeviceStrings.Device_FileType_Raster,
        Implemented: true,
        new LanguageSupport(["layout", "paper"], ["duplex", "rotateBack"], LanguageSupport.All, LanguageSupport.All, null) { Pages = LanguagePages.DuplexBack },
        new LanguageCapabilities(Query: false, UnlimitedPrint: false, CompressedGraphics: false, PrinterCounters: false, Rfid: false,
            Duplex: true, FullColor: true, RotationStep: 1),
        DriverKeywords: [],
        Status: null,
        MinFormatVersion: 2,
        DefaultProfileId: null,
        Units.DotsPerMm)
    {
        Raw = false,
    };
}
