// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung der Sprache SBPL (öffentliche Programmieranleitung der Sprache, Erzeuger <see cref="SbplWriter"/>) – Sprache aus 0.2, Verhalten unverändert (Spezifikation 0.3 §4.2): nur die Grundliste der
/// Einstellungen, keine Fähigkeiten außer Grafik und Balken, Punktraster wie ZPL.
/// </summary>
internal static class SbplLanguage
{
    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Sbpl,
        "sbpl",
        () => DeviceStrings.Device_Language_Sbpl,
        ".sbpl",
        () => DeviceStrings.Device_FileType_Sbpl,
        Implemented: true,
        LanguageSupport.Basic,
        LanguageCapabilities.None,
        DriverKeywords: ["SBPL"],
        Status: null,
        MinFormatVersion: 2,
        DefaultProfileId: null,
        Units.DotsPerMm)
    {
        CreateWriter = document => new SbplWriter(document),
    };
}
