// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung der Sprache EPL2 (öffentliche Programmieranleitung der Sprache, Erzeuger <see cref="Epl2Writer"/>) – Sprache aus 0.2, Verhalten unverändert (Spezifikation 0.3 §4.2): nur die Grundliste der
/// Einstellungen, keine Fähigkeiten außer Grafik und Balken, Punktraster wie ZPL.
/// </summary>
internal static class Epl2Language
{
    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Epl2,
        "epl2",
        () => DeviceStrings.Device_Language_Epl2,
        ".epl",
        () => DeviceStrings.Device_FileType_Epl2,
        Implemented: true,
        LanguageSupport.Basic,
        LanguageCapabilities.None,
        DriverKeywords: ["EPL", "EPL2"],
        Status: null,
        MinFormatVersion: 2,
        DefaultProfileId: null,
        Units.DotsPerMm)
    {
        CreateWriter = document => new Epl2Writer(document),
    };
}
