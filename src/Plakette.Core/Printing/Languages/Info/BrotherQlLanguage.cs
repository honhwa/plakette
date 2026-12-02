// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung von Brother QL-Raster (Spezifikation 0.3 §4.1, §7 C4) für QL-800/810W/820NWB nach der öffentlichen „Raster
/// Command Reference QL-800/810W/820NWB“, Version 1.01: Erzeuger <see cref="BrotherQlWriter"/>, Medientabelle
/// <see cref="BrotherQlMedia"/>. Umgesetzt sind die Grundliste ohne Schwärzung und Geschwindigkeit (die Raster-Befehle
/// kennen beide nicht), das Schneidwerk (alle n Etiketten, am Ende des Auftrags) und die Medienarten Lücke (gestanzt) und
/// Endlos; nur 300 dpi. Keine Statusabfrage (die Referenz beschreibt keine über das Netz), keine unbegrenzte Menge.
/// </summary>
internal static class BrotherQlLanguage
{
    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.BrotherQl,
        "brotherQl",
        () => DeviceStrings.Device_Language_BrotherQl,
        ".bin",
        () => DeviceStrings.Device_FileType_BrotherQl,
        Implemented: true,
        // §7 C4: Schneidwerk (everyN, endOfJob); Format, Auflösung, Länge, Schwarzmarke, Schwärzung, Geschwindigkeit und
        // Schnittwerte prüft die Medientabelle
        new LanguageSupport(["cutter"], [], [], [], BrotherQlMedia.CheckValue),
        // Das ganze Etikett geht als ein Bild: jede Drehung wird gedruckt wie in der Vorschau (Drehschritt 1° wie Raster)
        LanguageCapabilities.None with { RotationStep = 1 },
        // Ganzes Wort „Brother QL“ im Treibernamen (z. B. „Brother QL-820NWB“)
        DriverKeywords: ["Brother QL"],
        Status: null,
        // E1: eine Datei, die die Sprache bindet, braucht Formatversion 3
        MinFormatVersion: 3,
        DefaultProfileId: "brotherql-62mm",
        // §4.6: Brother-Köpfe haben laut Raster-Referenz echte 300 dpi (11,81 Punkte je mm)
        dpi => dpi / Units.MmPerInch)
    {
        CreateWriter = BrotherQlWriter.Create,
    };
}
