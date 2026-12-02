// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices.Profiles;

// Spezifikation 0.3 §4.4, §7 C5: die Profile für die ZPL- und DPL-Emulationen anderer Hersteller. Die vorhandenen Erzeuger
// (ZPL bzw. DPL) laufen weiter; ein Profil schränkt nur ein (ausgelassene Einstellungen, keine komprimierte Grafik, keine
// Statusabfrage, kein RFID, keine Druckerzähler), zeigt einen Hinweis auf der Druckerkarte und nennt seine öffentliche
// Quelle. Wo der Hersteller eine vollständige öffentliche Befehlsliste hat (cab, Brother), prüft EmulationCommandCheck die
// erzeugten Bytes gegen sie; sonst warnt jeder Auftrag pauschal (print.profileUnchecked).
//
// Auflösungen, Druckbreite, Etikettlänge und Höchstmenge: Ein Emulationsprofil gilt für viele Modelle mit verschiedenen
// Köpfen, kein einzelnes Datenblatt nennt Werte für das ganze Profil. Deshalb gelten die Werte des Profils zpl-4in aus 0.2
// (DSim: die des Profils dpl); docs/limitations.md sagt das.
public static partial class PrinterProfiles
{
    /// <summary>
    /// Öffentliche Befehlsliste der ZPL-Emulation von cab (cab „ZPL Emulation Manual“, Ausgabe 09/2026, Firmware 5.48.1,
    /// Abschnitt 4.1 „Command list“ und 4.2 „Special command“): alle Befehle der Liste ohne die Vermerke „Command ignored“,
    /// „Barcode not implemented“ bzw. „not supported“. Befehle mit Abweichungen im Verhalten stehen in der Liste; die für
    /// Plakette wichtigen sind Einschränkungen (<see cref="EmulationRestrictions"/>).
    /// </summary>
    private static readonly string[] s_cabZplCommands =
    [
        "^A", "^A@",
        "^B0", "^B2", "^B3", "^B7", "^B8", "^B9", "^BA", "^BB", "^BC", "^BD", "^BE", "^BF", "^BM", "^BO", "^BP", "^BQ", "^BR",
        "^BS", "^BU", "^BX", "^BY", "^BZ",
        "^CF", "^CI", "^CV", "^CW", "~CA",
        "^DF", "~DG", "~DT", "~DU", "~DY",
        "^FB", "^FC", "^FD", "^FE", "^FH", "^FN", "^FO", "^FP", "^FR", "^FS", "^FT", "^FV", "^FW", "^FX",
        "^GB", "^GC", "^GD", "^GE", "^GF", "^GS",
        "~HB", "~HD", "~HI", "~HM", "~HQ", "~HS", "^HZ",
        "^ID", "^IL", "^IM", "^IS",
        "~JA", "~JD", "~JE", "^JM", "~JP", "~JR", "^JZ",
        "^KL", "^KN",
        "^LH", "^LL", "^LR", "^LS", "^LT",
        "^MD", "^MM", "^MN", "^MT", "^MU",
        "~PF", "^PH", "~PH", "^PM", "~PM", "^PO", "^PP", "~PP", "^PQ", "^PR", "~PS", "^PW",
        "^RB", "^RF", "^RL", "^RS", "^RW",
        "~SD", "^SL", "^SN", "^SO", "^SS", "^ST",
        "~TA", "~TB", "~WC",
        "^XA", "^XB", "^XF", "^XG", "^XZ",
    ];

    /// <summary>
    /// Öffentliche Befehlsliste der ZPL-II-Emulation von Brother (P-touch Template 2.0 Command Reference, Version 4.00,
    /// TD-4/TD-2/RJ, Kapitel 11 „ZPL II Emulation Support Commands“): alle Befehle der Tabelle. Es fehlen u. a. <c>^PR</c>
    /// (Geschwindigkeit), <c>^PP</c>/<c>^PH</c> (Aktion am Stapelende), <c>^XB</c>, <c>^SO</c>, <c>^BP</c> und alle
    /// RFID-Befehle.
    /// </summary>
    private static readonly string[] s_brotherZplCommands =
    [
        "^A", "^A@",
        "^B0", "^B2", "^B3", "^B7", "^B8", "^B9", "^BA", "^BC", "^BD", "^BE", "^BF", "^BI", "^BJ", "^BK", "^BM", "^BO", "^BQ",
        "^BR", "^BS", "^BU", "^BX", "^BY", "^BZ",
        "^CC", "~CC", "^CD", "~CD", "^CF", "^CI", "^CT", "~CT", "^CW",
        "^DB", "~DB", "^DF", "^DG", "~DG", "~DY",
        "^EF", "~EF", "^EG", "~EG",
        "^FA", "^FB", "^FC", "^FD", "^FH", "^FN", "^FO", "^FP", "^FR", "^FS", "^FT", "^FV", "^FW", "^FX",
        "^GB", "^GC", "^GD", "^GE", "^GF", "^GS",
        "^HG", "~HI", "~HS", "^HY",
        "^ID", "^IL", "^IM", "^IS",
        "~JA", "^JB", "^JM", "~JP", "~JR", "^JU", "^JZ",
        "^KL",
        "^LH", "^LL", "^LR", "^LS", "^LT",
        "^MC", "^MF", "^MM", "^MN", "^MU",
        "^PM", "^PO", "^PQ", "^PW",
        "~SD", "^SF", "^SN", "^ST",
        "~TA", "^TB", "~WC", "^WD",
        "^XA", "^XF", "^XG", "^XZ",
    ];

    /// <summary>Die Profile für Emulationen anderer Hersteller (C5) in der Reihenfolge der Auswahl.</summary>
    private static IReadOnlyList<PrinterProfile> EmulationProfiles =>
    [
        EmulationZpl("cab-zpl", new ProfileNotes(
            () => EmulationJoin(EmulationStrings.Emulation_Hint_CabZpl, EmulationStrings.Emulation_Hint_Uncompressed),
            [],
            CompressedGraphics: false,
            NotCheckedOnHardware: true,
            Source: "cab: ZPL Emulation Manual, edition 09/2026, firmware 5.48.1, sections 1.4, 1.5 and 4; cab: data sheet \"cab printers support ZPL II\"",
            SupportedZplCommands: s_cabZplCommands)),
        EmulationZpl("honeywell-zsim", EmulationLimited(() => EmulationStrings.Emulation_Hint_HoneywellZsim,
            "Honeywell: PM43/PM43c industrial printer data sheet and product page (printer languages ZSim, DSim)")),
        new("honeywell-dsim", PrinterLanguage.Dpl, [203, 300, 600], 104, 1000, 9_999, s_dplFonts,
            EmulationLimited(() => EmulationStrings.Emulation_Hint_HoneywellDsim,
                "Honeywell: PM43/PM43c industrial printer data sheet and product page (printer languages ZSim, DSim)")),
        EmulationZpl("brother-td-zpl", new ProfileNotes(
            () => EmulationJoin(EmulationStrings.Emulation_Hint_BrotherTdZpl, EmulationStrings.Emulation_Hint_Uncompressed),
            ["setup.speedIps"],
            CompressedGraphics: false,
            Rfid: false,
            NotCheckedOnHardware: true,
            Source: "Brother: P-touch Template 2.0 Command Reference, version 4.00 (TD-4/TD-2/RJ), chapter 11 \"ZPL II Emulation Support Commands\"",
            SupportedZplCommands: s_brotherZplCommands)),
        EmulationZpl("bixolon-bplz", EmulationLimited(() => EmulationStrings.Emulation_Hint_BixolonBplz,
            "Bixolon: XD5-40 series data sheet (emulations SLCS, BPL-Z, BPL-E)")),
        EmulationZpl("godex-gzpl", EmulationLimited(() => EmulationStrings.Emulation_Hint_GodexGzpl,
            "Godex: EZ6000Plus series brochure (printer languages EZPL, GEPL, GZPL with automatic switching)")),
        EmulationZpl("citizen-zpl", EmulationLimited(() => EmulationStrings.Emulation_Hint_CitizenZpl,
            "Citizen: CL-E321 data sheet (Zebra ZPL II emulation, Cross-Emulation)")),
        EmulationZpl("toshiba-ba400-zpl", EmulationLimited(() => EmulationStrings.Emulation_Hint_ToshibaBa400Zpl,
            "Toshiba: BA400 series spec sheet (emulations including ZPL II)")),
        EmulationZpl("sato-szpl", EmulationLimited(() => EmulationStrings.Emulation_Hint_SatoSzpl,
            "SATO: CL4NX Plus data sheet (emulations SZPL, SDPL, SIPL, STCL, SEPL with automatic detection)")),
        EmulationZpl("printronix-zgl", EmulationLimited(() => EmulationStrings.Emulation_Hint_PrintronixZgl,
            "Printronix Auto ID: T4000 spec sheet (printer languages including ZGL)")),
    ];

    /// <summary>Ein Profil für eine ZPL-Emulation mit den Werten von <c>zpl-4in</c>.</summary>
    private static PrinterProfile EmulationZpl(string id, ProfileNotes notes) =>
        new(id, PrinterLanguage.Zpl, [203, 300, 600], 104, 991, 99_999_999, s_zplFonts, notes);

    /// <summary>
    /// Hinweise eines Profils ohne vollständige öffentliche Befehlsliste: keine komprimierte Grafik, keine Statusabfrage, kein
    /// RFID, keine Druckerzähler (Spezifikation 0.3 §7 C5: der Standard, solange keine Befehlsliste die Befehle nennt).
    /// </summary>
    private static ProfileNotes EmulationLimited(Func<string> hint, string source) => new(
        () => EmulationJoin(hint(), EmulationStrings.Emulation_Hint_Limited),
        [],
        CompressedGraphics: false,
        Query: false,
        Rfid: false,
        PrinterCounters: false,
        NotCheckedOnHardware: true,
        Source: source);

    private static string EmulationJoin(string first, string second) => first + " " + second;

    /// <summary>Anzeigename eines Profils für eine Emulation; null = keins davon.</summary>
    private static string? EmulationName(string id) => id switch
    {
        "cab-zpl" => EmulationStrings.Emulation_Profile_CabZpl,
        "honeywell-zsim" => EmulationStrings.Emulation_Profile_HoneywellZsim,
        "honeywell-dsim" => EmulationStrings.Emulation_Profile_HoneywellDsim,
        "brother-td-zpl" => EmulationStrings.Emulation_Profile_BrotherTdZpl,
        "bixolon-bplz" => EmulationStrings.Emulation_Profile_BixolonBplz,
        "godex-gzpl" => EmulationStrings.Emulation_Profile_GodexGzpl,
        "citizen-zpl" => EmulationStrings.Emulation_Profile_CitizenZpl,
        "toshiba-ba400-zpl" => EmulationStrings.Emulation_Profile_ToshibaBa400Zpl,
        "sato-szpl" => EmulationStrings.Emulation_Profile_SatoSzpl,
        "printronix-zgl" => EmulationStrings.Emulation_Profile_PrintronixZgl,
        _ => null,
    };

    /// <summary>
    /// Bekannte Einschränkungen einzelner Befehle, die die Emulation laut Befehlsliste kennt (Spezifikation 0.3 §7 C5); die
    /// Prüfung meldet sie als <c>print.profileOmitted</c> am Objekt bzw. an der Einstellung. Leer = keine bekannt.
    /// </summary>
    internal static IReadOnlyList<CommandRestriction> EmulationRestrictions(string? profileId) => profileId switch
    {
        "cab-zpl" => s_cabRestrictions,
        "brother-td-zpl" => s_brotherRestrictions,
        _ => [],
    };

    /// <summary>
    /// cab „ZPL Emulation Manual“ 09/2026, Abschnitt 4.1, Spalte „Deviation“ – nur, was Plakette senden kann bzw. was eigene
    /// Befehle des Benutzers treffen kann.
    /// </summary>
    private static readonly CommandRestriction[] s_cabRestrictions =
    [
        // ^BZ: keine Klarschrift, Modul, Verhältnis und Höhe werden ignoriert, nur Untertyp 0 (POSTNET)
        new("^BZ", (c, i) => EmulationParameter(c, i, 4) is { Length: > 0 } type && type != "0"
            ? EmulationStrings.Emulation_Restriction_Planet : EmulationStrings.Emulation_Restriction_Postal),
        // ^FC: die Kalenderwoche (%U, %W) gibt es nicht
        new("^FC", (c, i) => EmulationClockUsesWeek(c, i) ? EmulationStrings.Emulation_Restriction_ClockWeek : null),
        // ^FT: nur ohne Position (nach dem letzten Objekt)
        new("^FT", (c, i) => (EmulationParameter(c, i, 0) is { Length: > 0 } || EmulationParameter(c, i, 1) is { Length: > 0 })
            ? EmulationStrings.Emulation_Restriction_FieldTypeset : null),
        // ^CI: nur der erste Parameter
        new("^CI", (c, i) => c.Commands[i].Parameters.Contains(',', StringComparison.Ordinal)
            ? EmulationStrings.Emulation_Restriction_CharacterSetReplacements : null),
        // ^MM: K, L und U werden T, D wird C
        new("^MM", (c, i) => EmulationParameter(c, i, 0)?.ToUpperInvariant() switch
        {
            "K" or "L" or "U" => EmulationFormat(EmulationStrings.Emulation_Restriction_PrintMode, "^MM" + EmulationParameter(c, i, 0)!.ToUpperInvariant(), "^MMT"),
            "D" => EmulationFormat(EmulationStrings.Emulation_Restriction_PrintMode, "^MMD", "^MMC"),
            _ => null,
        }, setup => "setup.printMode"),
        // ^RL: Sperren einzelner Blöcke des Benutzerspeichers (^RLB) nicht
        new("^RL", (c, i) => EmulationParameter(c, i, 0)?.StartsWith('B') == true ? EmulationStrings.Emulation_Restriction_RfidBlockLock : null),
        // ^RS: nur Tag-Typ 8 (EPC Class 1 Gen 2)
        new("^RS", (c, i) => EmulationParameter(c, i, 0) is { Length: > 0 } type && type != "8" ? EmulationStrings.Emulation_Restriction_RfidTagType : null),
    ];

    /// <summary>Brother P-touch Template 2.0 Command Reference 4.00, Kapitel 11, Spalte „Note“.</summary>
    private static readonly CommandRestriction[] s_brotherRestrictions =
    [
        // ^BZ: nur POSTNET und Intelligent Mail („Compatible with Postnet and IMB“) – Untertyp 0 bzw. 3 der ZPL-Referenz
        new("^BZ", (c, i) => EmulationParameter(c, i, 4) is { Length: > 0 } type && type is not ("0" or "3")
            ? EmulationStrings.Emulation_Restriction_PostalBrother : null),
        // ^BQ: feste Maske, kein gemischter Modus
        new("^BQ", (c, i) => EmulationStrings.Emulation_Restriction_QrMask),
        // ^BU: ohne Klarschrift fehlen ggf. die verlängerten Begrenzungsbalken
        new("^BU", (c, i) => EmulationParameter(c, i, 2)?.ToUpperInvariant() == "N" ? EmulationStrings.Emulation_Restriction_UpcGuardBars : null),
        // ^FP: senkrechter Text in Feldblöcken nicht
        new("^FP", (c, i) => EmulationParameter(c, i, 0)?.ToUpperInvariant().StartsWith('V') == true ? EmulationStrings.Emulation_Restriction_VerticalText : null),
        // ^GF: komprimierte Binärdaten nicht
        new("^GF", (c, i) => EmulationParameter(c, i, 0)?.ToUpperInvariant() == "C" ? EmulationStrings.Emulation_Restriction_CompressedBinary : null),
        // ^PQ: keine Pause (vierter Parameter N = nach der Gruppe anhalten)
        new("^PQ", (c, i) => EmulationParameter(c, i, 3)?.ToUpperInvariant() == "N" ? EmulationStrings.Emulation_Restriction_Pause : null,
            setup => "setup.print.pauseEvery"),
    ];

    /// <summary>Parameter <paramref name="index"/> (durch Komma getrennt, ohne Leerraum) des Befehls <paramref name="i"/>; null = fehlt.</summary>
    private static string? EmulationParameter(EmulationCommandCheck.Context context, int i, int index)
    {
        var parts = context.Commands[i].Parameters.Split(',');
        return index < parts.Length ? parts[index].Trim() : null;
    }

    /// <summary>
    /// Nutzt die Druckeruhr (<c>^FC</c>, Kennzeichen a, b, c; Standard „%“) im Feld die Kalenderwoche (Kennzeichen + U bzw. W
    /// in den Felddaten bis <c>^FS</c>)?
    /// </summary>
    private static bool EmulationClockUsesWeek(EmulationCommandCheck.Context context, int i)
    {
        var indicators = context.Commands[i].Parameters.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).Select(p => p[0]).ToList();
        if (indicators.Count == 0) indicators.Add('%');
        for (int k = i + 1; k < context.Commands.Count; k++)
        {
            var command = context.Commands[k];
            if (command.Name == "^FS") break;
            if (command.Name is not ("^FD" or "^FV")) continue;
            foreach (char indicator in indicators)
                if (command.Parameters.Contains(indicator + "U", StringComparison.Ordinal) || command.Parameters.Contains(indicator + "W", StringComparison.Ordinal))
                    return true;
        }
        return false;
    }

    private static string EmulationFormat(string format, params object?[] args) => string.Format(System.Globalization.CultureInfo.CurrentCulture, format, args);
}
