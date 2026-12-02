// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung von Brother P-touch-Raster (Spezifikation 0.3 §7 C14, Nachtrag) für den PT-P710BT nach dem öffentlichen
/// „Software Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT“, Version 1.02: Erzeuger
/// <see cref="BrotherPtWriter"/>, Bandtabelle <see cref="BrotherPtMedia"/>. Umgesetzt sind die Grundliste ohne Schwärzung
/// und Geschwindigkeit (die Raster-Befehle kennen beide nicht), das Schneidwerk (nach jedem Etikett, am Ende des Auftrags)
/// und Endlosband; gedruckt wird immer mit 180 dpi. Keine Statusabfrage über das Statusprotokoll der Sprache (Plakette liest
/// über die Windows-Warteschlange nichts zurück); nur der direkte Weg über USB fragt den Status ab (<see cref="BrotherPtUsb"/>,
/// Spezifikation 0.3 §7 C17). Keine unbegrenzte Menge.
/// </summary>
internal static class BrotherPtLanguage
{
    /// <summary>Punkte je mm des Kopfs: 180 dpi (§2.3.1), unabhängig von der Auflösung des Etiketts.</summary>
    internal const double DotsPerMm = BrotherPtMedia.Dpi / Units.MmPerInch;

    /// <summary>
    /// Druckt <paramref name="language"/> in einem festen Raster, gleich welche Auflösung Etikett und Drucker haben (Brother
    /// P-touch: immer 180 dpi, §2.3.1)? Dann sagt ein Unterschied zwischen der Auflösung des Etiketts und der des Druckers
    /// nichts über den Druck, und Seite Drucken und Druckerkarte zeigen keinen Hinweis darauf.
    /// </summary>
    internal static bool IgnoresLabelDpi(PrinterLanguage language) => language == PrinterLanguage.BrotherPt;

    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.BrotherPt,
        "brotherPt",
        () => PtRasterStrings.PtRaster_Language,
        ".bin",
        () => PtRasterStrings.PtRaster_FileType,
        Implemented: true,
        // §7 C14: Schneidwerk (nach jedem Etikett, am Ende); Band, Länge, Materialart, Schwärzung, Geschwindigkeit und
        // Schnittwerte prüft die Bandtabelle
        new LanguageSupport(["cutter"], [], [], [], BrotherPtMedia.CheckValue),
        // Das ganze Etikett geht als ein Bild: jede Drehung wird gedruckt wie in der Vorschau (Drehschritt 1° wie Raster)
        LanguageCapabilities.None with { RotationStep = 1 },
        // Nur das abgedeckte Modell: „Brother PT-P710BT“ als ganzes Wort im Treibernamen. Andere P-touch-Treiber (PT-P900W
        // mit anderem Kopf, PT-E550W/PT-P750W ohne ESC i !) behalten ihren bisherigen Vorschlag; Brother QL und TD bleiben
        // unberührt
        DriverKeywords: ["Brother PT-P710BT"],
        Status: null,
        // E1: eine Datei, die die Sprache bindet, braucht Formatversion 3
        MinFormatVersion: 3,
        DefaultProfileId: "brother-pt-p710bt",
        // §4.6, §2.3.1 des Handbuchs: der Kopf hat 180 dpi (7,09 Punkte je mm) – gerendert wird immer in diesem Raster,
        // gleich, welche Auflösung (203/300/600 dpi) das Etikett hat
        _ => DotsPerMm)
    {
        CreateWriter = BrotherPtWriter.Create,
    };
}
