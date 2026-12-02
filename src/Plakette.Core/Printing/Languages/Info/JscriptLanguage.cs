// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Status;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Beschreibung von cab JScript (Spezifikation 0.3 §4.1, §7 C2; Quelle: cab „JScript Programming Manual“, Ausgabe 07/2026,
/// Firmware 5.48). Erzeuger <see cref="JscriptWriter"/> (ganzes Etikett als ein Bild), Statusabfrage
/// <see cref="JscriptStatusProtocol"/> (<c>ESC s</c>), Profile in <c>PrinterProfiles.Jscript.cs</c>.
/// </summary>
/// <remarks>
/// Umgesetzt sind die Grundliste sowie eingeschränkt Druckmodus (Abreißen ohne Befehl, Spenden <c>P</c>, Schneiden über
/// <c>C</c>) und Schneidwerk (am Ende des Auftrags, nach je n). Was die Sprache davon nicht kann, meldet
/// <see cref="CheckValue"/> als „noch nicht gedruckt“; Regeln, die den Auftrag sehen müssen (<c>C n</c> nur in genau einem
/// Block), prüft der Erzeuger. Unbegrenzte Menge, Auftragseinstellungen, Druckerzähler, RFID und komprimierte Grafik gibt es
/// in 0.3 nicht (§4.3).
/// </remarks>
internal static class JscriptLanguage
{
    /// <summary>Einstellungen der Einrichtung, die cab JScript über die Grundliste hinaus (eingeschränkt) umsetzt.</summary>
    private static readonly string[] s_setup = ["printMode", "cutter"];

    /// <summary>§4.6: cab-Köpfe haben echte dpi (300 dpi = 11,81 Punkte je mm).</summary>
    public static double DotsPerMm(int dpi) => dpi / Units.MmPerInch;

    /// <summary>
    /// Werte, die cab JScript nicht kann, obwohl die Eigenschaft umgesetzt ist (Spezifikation 0.3 §7 C2): der Eigenschaftspfad
    /// bzw. null.
    /// </summary>
    internal static string? CheckValue(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        // Handbuch 4.8: die Wärme steht in H nur hinter der Geschwindigkeit
        if (setup.Darkness is not null && setup.SpeedIps is null) return "setup.darkness";
        // Abreißen ist der Druckerstandard, Spenden P (4.13), Schneiden über C (4.3); alles andere nicht
        if (setup.PrintMode is not (null or PrintMode.TearOff or PrintMode.PeelOff or PrintMode.Cutter)) return "setup.printMode";
        if (setup.Cutter is { } cutter)
        {
            // Wie beim ZPL-Erzeuger: ein Schneidwerk verträgt nur den Druckmodus Schneiden
            if (setup.PrintMode is not (null or PrintMode.Cutter)) return "setup.printMode";
            if (cutter.Mode is not (CutMode.EndOfJob or CutMode.EveryN)) return "setup.cutter.mode";
            if (cutter.Condition is not null) return "setup.cutter.condition";
            if (cutter.Mode == CutMode.EveryN && cutter.Count is < 1 or > JscriptWriter.MaxCutCount) return "setup.cutter.count";
        }
        return null;
    }

    /// <summary>Die Beschreibung.</summary>
    public static PrinterLanguageInfo Info { get; } = new(
        PrinterLanguage.Jscript,
        "jscript",
        () => DeviceStrings.Device_Language_Jscript,
        // Nicht „.lbl“: die Endung gehört dem Import von ZebraDesigner-/NiceLabel-Dateien
        ".jscript",
        () => DeviceStrings.Device_FileType_Jscript,
        Implemented: true,
        new LanguageSupport(s_setup, [], [], [], CheckValue),
        new LanguageCapabilities(Query: true, UnlimitedPrint: false, CompressedGraphics: false, PrinterCounters: false, Rfid: false,
            Duplex: false, FullColor: false, RotationStep: 90),
        // Herstellername und Gerätefamilien laut Handbuch (Familienliste am Anfang), ganze Wörter ohne Groß-/Kleinschreibung
        DriverKeywords: ["cab", "SQUIX", "MACH 4", "MACH 4S", "MACH 4.3S", "EOS", "EOS1", "EOS2", "EOS4", "EOS5", "HERMES", "AXON"],
        Status: JscriptStatusProtocol.Instance,
        // E1: eine Datei, die die Sprache bindet, braucht Formatversion 3
        MinFormatVersion: 3,
        DefaultProfileId: "jscript-4in",
        DotsPerMm)
    {
        CreateWriter = JscriptWriter.Create,
    };
}
