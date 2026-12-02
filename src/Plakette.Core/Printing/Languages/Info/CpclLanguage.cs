// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung der Sprache CPCL (öffentliche Programmieranleitung der Sprache, Erzeuger <see cref="CpclWriter"/>) – Sprache aus 0.2, Verhalten unverändert (Spezifikation 0.3 §4.2): nur die Grundliste der
/// Einstellungen, keine Fähigkeiten außer Grafik und Balken, Punktraster wie ZPL.
/// </summary>
internal static class CpclLanguage
{
    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Cpcl,
        "cpcl",
        () => DeviceStrings.Device_Language_Cpcl,
        ".cpcl",
        () => DeviceStrings.Device_FileType_Cpcl,
        Implemented: true,
        LanguageSupport.Basic,
        LanguageCapabilities.None,
        DriverKeywords: ["CPCL"],
        Status: null,
        MinFormatVersion: 2,
        DefaultProfileId: null,
        Units.DotsPerMm)
    {
        CreateWriter = document => new CpclWriter(document),
    };
}
