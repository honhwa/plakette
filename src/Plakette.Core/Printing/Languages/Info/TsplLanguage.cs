// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung der Sprache TSPL/TSPL2 (öffentliche Programmieranleitung der Sprache, Erzeuger <see cref="TsplWriter"/>) – Sprache aus 0.2, Verhalten unverändert (Spezifikation 0.3 §4.2): nur die Grundliste der
/// Einstellungen, keine Fähigkeiten außer Grafik und Balken, Punktraster wie ZPL.
/// </summary>
internal static class TsplLanguage
{
    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Tspl,
        "tspl",
        () => DeviceStrings.Device_Language_Tspl,
        ".tspl",
        () => DeviceStrings.Device_FileType_Tspl,
        Implemented: true,
        LanguageSupport.Basic,
        LanguageCapabilities.None,
        DriverKeywords: ["TSPL", "TSPL2"],
        Status: null,
        MinFormatVersion: 2,
        DefaultProfileId: null,
        Units.DotsPerMm)
    {
        CreateWriter = document => new TsplWriter(document),
    };
}
