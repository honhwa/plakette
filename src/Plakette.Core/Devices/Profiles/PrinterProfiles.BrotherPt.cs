// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices.Profiles;

// Spezifikation 0.3 §7 C14 (Nachtrag): das Profil für Brother P-touch-Raster (Kennung brother-pt-p710bt). Maße aus dem
// öffentlichen „Software Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02
// (§2.3.1–§2.3.5); die Bänder stehen in BrotherPtMedia. PT-E550W und PT-P750W behandelt das Handbuch nicht gleich
// (ESC i ! und ESC i S fehlen dort, ESC i A gibt es nur dort), deshalb gilt das Profil nur für den PT-P710BT.
public static partial class PrinterProfiles
{
    /// <summary>Kennung des Profils für den Brother PT-P710BT (128 Nadeln, 180 dpi, TZe-Bänder).</summary>
    internal const string BrotherPtP710btId = "brother-pt-p710bt";

    /// <summary>Öffentliche Quelle des Profils (Titel, Ausgabe; nicht übersetzt).</summary>
    internal const string BrotherPtSource = "Brother, Software Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT, Version 1.02";

    /// <summary>
    /// Die Profile für Brother P-touch-Raster (C14): PT-P710BT mit 180 dpi, größte Druckbreite 18,1 mm (128 Nadeln beim
    /// 24-mm-Band, §2.3.2 (a)), Etiketten bis 400 mm lang (das Handbuch erlaubt 1 000 mm, §2.3.4; Etiketten von Plakette
    /// sind höchstens 400 mm breit), eine Seite je Druckbefehl; ohne Statusabfrage, nicht an echten Druckern geprüft.
    /// </summary>
    private static IReadOnlyList<PrinterProfile> BrotherPtProfiles =>
    [
        new(BrotherPtP710btId, PrinterLanguage.BrotherPt, [180], 18.1, LabelSetup.MaxWidthMm, 1, [],
            new ProfileNotes(() => PtRasterStrings.PtRaster_Profile_Hint, [], CompressedGraphics: false, Query: false, Rfid: false,
                PrinterCounters: false, NotCheckedOnHardware: true, Source: BrotherPtSource)),
    ];

    /// <summary>Anzeigename eines Profils für Brother P-touch-Raster; null = keins davon.</summary>
    private static string? BrotherPtName(string id) => id == BrotherPtP710btId ? PtRasterStrings.PtRaster_Profile_P710bt : null;
}
