// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung der Sprache DPL (öffentliche Programmieranleitung der Sprache, Erzeuger <see cref="DplWriter"/>) – Sprache aus 0.2, Verhalten unverändert (Spezifikation 0.3 §4.2): nur die Grundliste der
/// Einstellungen, keine Fähigkeiten außer Grafik und Balken, Punktraster wie ZPL.
/// </summary>
internal static class DplLanguage
{
    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Dpl,
        "dpl",
        () => DeviceStrings.Device_Language_Dpl,
        ".dpl",
        () => DeviceStrings.Device_FileType_Dpl,
        Implemented: true,
        LanguageSupport.Basic,
        LanguageCapabilities.None,
        DriverKeywords: ["DPL"],
        Status: null,
        MinFormatVersion: 2,
        DefaultProfileId: null,
        Units.DotsPerMm)
    {
        CreateWriter = document => new DplWriter(document),
    };
}
