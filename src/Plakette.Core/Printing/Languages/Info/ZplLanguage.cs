// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Status;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung von ZPL (Spezifikation 0.3 §4.2): Der ZPL-Erzeuger (<c>ZplWriter</c>) setzt mit seiner Auftragsplanung (B10)
/// Druckmodus, Korrekturen, Material, variable Länge, Schneidwerk, eigene ZPL, Store/Recall, Duplex, Stapel, Kompression,
/// Reihenfolge und Pause um; ZPL kann Statusabfrage (<c>~HS</c>), unbegrenzten Druck, komprimierte Grafik, Druckerzähler
/// und RFID. „ZPL als ganze Grafik“ (<see cref="PrinterBinding.WholeLabelAsGraphic"/>) geht über
/// <see cref="ZplGraphicWriter"/> mit der Grundliste.
/// </summary>
internal static class ZplLanguage
{
    /// <summary>B10: Einstellungen der Einrichtung, die nur der ZPL-Erzeuger umsetzt (Auftragsplanung in ZplWriter.Job.cs).</summary>
    private static readonly string[] s_setup =
    [
        // B10: Druckmodus, Korrekturen, Seitenlayout, Material, variable Länge, Schneidwerk, eigene ZPL
        "topShiftMm",
        "leftShiftMm",
        "printMode",
        "paper",
        "variableLength",
        "cutter",
        "zplBefore",
        "zplAfter",
    ];

    /// <summary>B10: Optionen des Auftrags, die nur der ZPL-Erzeuger umsetzt.</summary>
    private static readonly string[] s_print =
    [
        // B10: Store/Recall, Duplex, Stapel, Kompression, Druckerelemente, Reihenfolge, Pause
        "recall",
        "duplex",
        "rotateBack",
        "batch",
        "graphicCompression",
        "variablesRequireElements",
        "reverseOrder",
        "pauseEvery",
    ];

    /// <summary>B10: Material, das der ZPL-Druck umsetzt (Epson-Medientyp und randlos: B17).</summary>
    private static readonly string[] s_paper =
    [
        "kind",
        "formatName",
        "widthMm",
        "heightMm",
        "orientation",
    ];

    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Zpl,
        "zpl",
        () => DeviceStrings.Device_Language_Zpl,
        ".zpl",
        () => DeviceStrings.Device_FileType_Zpl,
        Implemented: true,
        // B10: Seitenlayout ganz (mehrere Etiketten je Format), Material nach s_paper, Rückseite/Kopf/Fuß nach Plan
        new LanguageSupport(s_setup, s_print, LanguageSupport.All, s_paper, null) { Pages = LanguagePages.Planned },
        new LanguageCapabilities(Query: true, UnlimitedPrint: true, CompressedGraphics: true, PrinterCounters: true, Rfid: true,
            Duplex: false, FullColor: false, RotationStep: 90),
        DriverKeywords: ["ZPL", "ZPL II"],
        Status: ZplStatusProtocol.Instance,
        MinFormatVersion: 2,
        DefaultProfileId: null,
        Units.DotsPerMm)
    {
        // Nur für „ZPL als ganze Grafik“; sonst schreibt ZplWriter
        CreateWriter = document => new ZplGraphicWriter(document),
    };
}
