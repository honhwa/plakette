// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices.Profiles;

// Spezifikation 0.3 §4.4, §7 C4: das Profil für Brother QL-Raster (Kennung brotherql-62mm). Maße aus der öffentlichen
// „Raster Command Reference QL-800/810W/820NWB“, Version 1.01 (§2.3.1–§2.3.5); die Medien stehen in BrotherQlMedia.
public static partial class PrinterProfiles
{
    /// <summary>Kennung des Profils für Brother QL-800/810W/820NWB (62-mm-Kopf, 300 dpi).</summary>
    internal const string BrotherQl62Id = "brotherql-62mm";

    /// <summary>Öffentliche Quelle des Profils (Titel, Ausgabe; nicht übersetzt).</summary>
    internal const string BrotherQlSource = "Brother, Software Developer's Manual – Raster Command Reference QL-800/810W/820NWB, Version 1.01";

    /// <summary>
    /// Die Profile für Brother QL-Raster (C4): QL-800/810W/820NWB mit 300 dpi, größte Druckbreite 58,9 mm (696 Punkte,
    /// §2.3.2), Endlosband bis 1 000 mm (§2.3.4), eine Seite je Druckbefehl; ohne Statusabfrage, nicht an echten Druckern
    /// geprüft.
    /// </summary>
    private static IReadOnlyList<PrinterProfile> BrotherQlProfiles =>
    [
        new(BrotherQl62Id, PrinterLanguage.BrotherQl, [300], 58.9, 1000, 1, [],
            new ProfileNotes(() => QlRasterStrings.QlRaster_Profile_Hint, [], CompressedGraphics: false, Query: false, Rfid: false,
                PrinterCounters: false, NotCheckedOnHardware: true, Source: BrotherQlSource)),
    ];

    /// <summary>Anzeigename eines Profils für Brother QL-Raster; null = keins davon.</summary>
    private static string? BrotherQlName(string id) => id == BrotherQl62Id ? QlRasterStrings.QlRaster_Profile_62mm : null;
}
