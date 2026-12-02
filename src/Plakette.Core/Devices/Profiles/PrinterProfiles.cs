// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices.Profiles;

/// <summary>Eine eingebaute Schrift einer Druckerfamilie für die Schriftliste (Kapitel 14 DR-461).</summary>
/// <param name="Name">Name bzw. Nummer in der Sprache (z. B. „3“, „XM“, „A“).</param>
/// <param name="Family">
/// Familie: ein technischer Name aus der Doku der Sprache (z. B. „OCR-A“, „U-L-D“) oder eines der Kennwörter
/// <c>mono</c>, <c>mono-upper</c>, <c>standard</c>, <c>scalable</c> (übersetzt in <see cref="Description"/>).
/// </param>
/// <param name="HeightDots">Zeichenhöhe in Punkten bei 203 dpi; null = nicht öffentlich bzw. skalierbar.</param>
/// <param name="WidthDots">Zeichenbreite in Punkten bei 203 dpi; null = nicht öffentlich bzw. skalierbar.</param>
public sealed record ProfileFont(string Name, string Family, int? HeightDots = null, int? WidthDots = null)
{
    /// <summary>Beschreibung in der Sprache der Oberfläche.</summary>
    public string Description => Family switch
    {
        "mono" => DeviceStrings.Device_Font_Monospace,
        "mono-upper" => DeviceStrings.Device_Font_MonospaceUpper,
        "standard" => DeviceStrings.Device_Font_Standard,
        "scalable" => DeviceStrings.Device_Font_Scalable,
        _ => Family,
    };
}

/// <summary>
/// Fähigkeiten einer Druckerfamilie (B17, Kapitel 14 DR-451 … DR-462) – ohne Herstellerdateien, nur aus der öffentlichen
/// Doku der Sprachen. Plakette druckt treiberlos; die Fähigkeiten zeigen, was eine Familie kann, und steuern Designer und
/// Druck (Drehschritt, Raster, Farben, Mehrkopf, Schriften).
/// </summary>
/// <param name="Id">Feste Kennung („zpl-4in“ …), gespeichert in <see cref="PrinterDefinition.ProfileId"/>.</param>
/// <param name="Language">Druckersprache.</param>
/// <param name="Resolutions">Mögliche Auflösungen in dpi.</param>
/// <param name="MaxPrintWidthMm">Größte Druckbreite in mm (Kopfbreite); null = durch das Papier begrenzt (Raster).</param>
/// <param name="MaxLabelLengthMm">Größte Etikettlänge in mm.</param>
/// <param name="MaxQuantity">Größte Menge in einem Druckbefehl („unbegrenzt“ ist mehr als diese Zahl in mehreren Blöcken).</param>
/// <param name="Fonts">Eingebaute Schriften.</param>
/// <param name="Notes">
/// Spezifikation 0.3 §4.4: Hinweis, ausgelassene Einstellungen, Einschränkungen der Fähigkeiten, Quelle; null = keine.
/// </param>
/// <remarks>
/// Spezifikation 0.3 §4.2: Die Fähigkeiten kommen aus der Beschreibung der Sprache (<see cref="PrinterLanguageCatalog"/>);
/// <see cref="Notes"/> darf sie nur einschränken.
/// </remarks>
public sealed record PrinterProfile(string Id, PrinterLanguage Language, IReadOnlyList<int> Resolutions, double? MaxPrintWidthMm,
    double MaxLabelLengthMm, long MaxQuantity, IReadOnlyList<ProfileFont> Fonts, ProfileNotes? Notes = null)
{
    /// <summary>Die Fähigkeiten der Sprache (unbekannte Sprache: keine).</summary>
    private LanguageCapabilities Capabilities => PrinterLanguageCatalog.Find(Language)?.Capabilities ?? LanguageCapabilities.None;

    /// <summary>Anzeigename in der Sprache der Oberfläche.</summary>
    public string DisplayName => PrinterProfiles.DisplayName(Id);

    /// <summary>Grafik (Bilder, alles, was keine Druckerelemente hat) wird unterstützt.</summary>
    public bool Graphics => true;

    /// <summary>Komprimierte Grafik (ZPL Z64/ACS); die anderen Sprachen nur unkomprimiert.</summary>
    public bool CompressedGraphics => Capabilities.CompressedGraphics && Notes?.CompressedGraphics != false;

    /// <summary>„Unbegrenzt“ drucken (bis der Drucker angehalten wird) ist möglich: in ZPL über <c>^PQ</c> mit großer Menge.</summary>
    public bool UnlimitedPrint => Capabilities.UnlimitedPrint;

    /// <summary>Drehschritt der Druckerelemente in Grad (Text, Barcode); alles andere geht als Grafik und ist frei drehbar.</summary>
    public int RotationStep => Capabilities.RotationStep;

    /// <summary>Positionsraster in Druckerpunkten.</summary>
    public int GridDots => 1;

    /// <summary>Doppelseitiger Druck: nur über den Treiber eines Systemdruckers (Raster).</summary>
    public bool Duplex => Capabilities.Duplex;

    /// <summary>Farben je Etikettenseite: Schwarz bei Thermodruckern, Vollfarbe bei Systemdruckern (Raster, falls der Drucker es kann).</summary>
    public bool FullColor => Capabilities.FullColor;

    /// <summary>Druckerzähler und Druckeruhr gehen nur mit ZPL-Elementen; ein Profil kann sie abschalten.</summary>
    public bool PrinterCounters => Capabilities.PrinterCounters && Notes?.PrinterCounters != false;

    /// <summary>RFID/NFC schreibt nur ZPL; ein Profil kann es abschalten.</summary>
    public bool Rfid => Capabilities.Rfid && Notes?.Rfid != false;

    /// <summary>
    /// Lässt sich der Drucker über das Netz abfragen (ZPL: Kennung, Status, Schriften über <c>~HI</c>, <c>~HS</c>,
    /// <c>^HW</c>; andere Sprachen mit Statusprotokoll nur den Status)? Ein Profil kann es abschalten – dann auch die
    /// Abfrage vor und nach dem Druck (Spezifikation 0.3 §4.4).
    /// </summary>
    public bool Query => Capabilities.Query && Notes?.Query != false;

    /// <summary>Systemschriften in der Schriftliste ausblenden (Thermodrucker: nur Druckerschriften und Grafikschrift).</summary>
    public bool HideSystemFonts => false;

    /// <summary>Standardschrift neuer Texte (Name aus <see cref="Fonts"/>; ZPL: skalierbare Schrift 0).</summary>
    public string DefaultFont => Fonts.Count > 0 ? Fonts[0].Name : "";
}

/// <summary>
/// Der Profilkatalog (B17): eine Familie je Sprache und Kopfbreite, aus der öffentlichen Doku der Sprachen (keine
/// Herstellerdateien, keine Modelllisten). <see cref="InterfaceVersion"/> ist der Versionsstand des Katalogs.
/// </summary>
/// <remarks>
/// Spezifikation 0.3 §4.4: Der Katalog setzt sich aus den Profilen von 0.2 (<c>s_core</c>, unverändert) und den Listen der
/// Sprachen aus 0.3 zusammen, je in einer eigenen Datei: <c>PrinterProfiles.Jscript.cs</c> (C2),
/// <c>PrinterProfiles.BrotherQl.cs</c> (C4), <c>PrinterProfiles.Emulations.cs</c> (C5). Jede Datei liefert ihre Profile
/// und deren Anzeigenamen über eine Eigenschaft bzw. Methode – keine statischen Felder, deren Reihenfolge über mehrere
/// Dateien hinweg nicht feststeht.
/// </remarks>
public static partial class PrinterProfiles
{
    /// <summary>Versionsstand des Profilkatalogs (DR-462; 2 = Katalog von Plakette 0.3 mit Profilhinweisen).</summary>
    public const int InterfaceVersion = 2;

    private static readonly IReadOnlyList<ProfileFont> s_zplFonts = PrinterFonts.BuiltIn
        .Select(f => new ProfileFont(f.Name, f.Family, PrinterFonts.Matrix(f.Name, 203)?.Height, PrinterFonts.Matrix(f.Name, 203)?.Width))
        .ToList();

    // EPL2: Schriften 1 … 5 (Matrix bei 203 dpi laut Programmieranleitung)
    private static readonly IReadOnlyList<ProfileFont> s_eplFonts =
    [
        new("1", "mono", 12, 8), new("2", "mono", 16, 10), new("3", "mono", 20, 12),
        new("4", "mono", 24, 14), new("5", "mono-upper", 48, 32),
    ];

    // CPCL: residente Schriften 0 … 7 (Größen je Schrift in der Anleitung als Liste, hier ohne Maße)
    private static readonly IReadOnlyList<ProfileFont> s_cpclFonts =
    [
        new("0", "standard"), new("1", "standard"), new("2", "OCR-A"), new("4", "standard"),
        new("5", "standard"), new("6", "MICR"), new("7", "standard"),
    ];

    // TSPL: Schriften 1 … 8 (Matrix bei 203 dpi laut Programmieranleitung) und die skalierbare Schrift
    private static readonly IReadOnlyList<ProfileFont> s_tsplFonts =
    [
        new("1", "mono", 12, 8), new("2", "mono", 20, 12), new("3", "mono", 24, 16), new("4", "mono", 32, 24),
        new("5", "mono", 48, 32), new("6", "OCR-B", 19, 14), new("7", "OCR-B", 27, 21), new("8", "OCR-A", 25, 14),
        new("ROMAN.TTF", "scalable"),
    ];

    // DPL: Schriften 0 … 9 und die skalierbare Schrift
    private static readonly IReadOnlyList<ProfileFont> s_dplFonts =
    [
        new("0", "standard"), new("1", "standard"), new("2", "standard"), new("3", "standard"), new("4", "standard"),
        new("5", "standard"), new("6", "standard"), new("7", "OCR-A"), new("8", "OCR-B"), new("9", "scalable"),
    ];

    // SBPL: eingebaute Schriften
    private static readonly IReadOnlyList<ProfileFont> s_sbplFonts =
    [
        new("XU", "standard"), new("XS", "standard"), new("XM", "standard"), new("XB", "standard"), new("XL", "standard"),
        new("OA", "OCR-A"), new("OB", "OCR-B"),
    ];

    /// <summary>Die Profile aus 0.2 (unverändert).</summary>
    private static readonly IReadOnlyList<PrinterProfile> s_core =
    [
        new("zpl-4in", PrinterLanguage.Zpl, [203, 300, 600], 104, 991, 99_999_999, s_zplFonts),
        new("zpl-6in", PrinterLanguage.Zpl, [203, 300], 168, 991, 99_999_999, s_zplFonts),
        new("zpl-8in", PrinterLanguage.Zpl, [203, 300], 216, 991, 99_999_999, s_zplFonts),
        new("zpl-mobile", PrinterLanguage.Zpl, [203], 72, 991, 99_999_999, s_zplFonts),
        new("epl2", PrinterLanguage.Epl2, [203, 300], 104, 991, 65_535, s_eplFonts),
        new("cpcl-mobile", PrinterLanguage.Cpcl, [203], 104, 1000, 1_024, s_cpclFonts),
        new("tspl", PrinterLanguage.Tspl, [203, 300, 600], 108, 1000, 999_999_999, s_tsplFonts),
        new("dpl", PrinterLanguage.Dpl, [203, 300, 600], 104, 1000, 9_999, s_dplFonts),
        new("sbpl", PrinterLanguage.Sbpl, [203, 300, 600], 104, 1000, 999_999, s_sbplFonts),
        new("raster", PrinterLanguage.Raster, [203, 300, 600], null, 1000, int.MaxValue, []),
    ];

    /// <summary>Alle Profile in der Reihenfolge der Auswahl: die aus 0.2, dann cab JScript, Brother QL, Brother P-touch (C14), Emulationen.</summary>
    public static IReadOnlyList<PrinterProfile> All => s_all.Value;

    /// <summary>Zusätzliche Profile nur für Tests (<see cref="UseForTests"/>); null = keine.</summary>
    private static volatile IReadOnlyList<PrinterProfile>? s_testProfiles;

    /// <summary>
    /// Nur Tests: <see cref="Find"/> und <see cref="For"/> kennen <paramref name="profiles"/> bis zum Freigeben des Ergebnisses
    /// (z. B. ein Profil mit <see cref="ProfileNotes.Query"/> = false, bevor C5 solche Profile anlegt); <see cref="All"/> und
    /// die Auswahl bleiben unverändert.
    /// </summary>
    internal static IDisposable UseForTests(params PrinterProfile[] profiles)
    {
        var before = s_testProfiles;
        s_testProfiles = [.. before ?? [], .. profiles];
        return new Restore(() => s_testProfiles = before);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    private static readonly Lazy<IReadOnlyList<PrinterProfile>> s_all = new(() =>
        [.. s_core, .. JscriptProfiles, .. BrotherQlProfiles, .. BrotherPtProfiles, .. EmulationProfiles]);

    /// <summary>Profil mit dieser Kennung; null = unbekannt.</summary>
    public static PrinterProfile? Find(string? id) =>
        id is null ? null : All.Concat(s_testProfiles ?? []).FirstOrDefault(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Das Profil eines Druckers: das eingestellte, sonst das Standardprofil der Sprache
    /// (<see cref="PrinterLanguageInfo.DefaultProfileId"/>), sonst das erste seiner Sprache. Hat die Sprache (noch) kein
    /// Profil – noch nicht gedruckt oder unbekannt –, gilt ein Ersatzprofil ohne Schriften mit den Fähigkeiten der Sprache.
    /// </summary>
    public static PrinterProfile For(PrinterDefinition printer)
    {
        ArgumentNullException.ThrowIfNull(printer);
        if (Find(printer.ProfileId) is { } profile && profile.Language == printer.Language) return profile;
        var info = PrinterLanguageCatalog.Find(printer.Language);
        if (Find(info?.DefaultProfileId) is { } standard && standard.Language == printer.Language) return standard;
        return All.FirstOrDefault(p => p.Language == printer.Language) ?? Fallback(printer.Language);
    }

    /// <summary>Ersatzprofil einer Sprache ohne Profil (Kennung = Kürzel der Sprache).</summary>
    private static PrinterProfile Fallback(PrinterLanguage language) =>
        new(PrinterLanguageCatalog.Find(language)?.Key ?? "unknown", language, Units.SupportedDpi, 104, 1000, 9_999, []);

    /// <summary>Anzeigename eines Profils in der Sprache der Oberfläche (unbekannte Kennung: die Kennung selbst).</summary>
    public static string DisplayName(string id) => CoreName(id) ?? JscriptName(id) ?? BrotherQlName(id) ?? BrotherPtName(id) ?? EmulationName(id) ?? id;

    /// <summary>Anzeigename eines Profils aus 0.2; null = keins davon.</summary>
    private static string? CoreName(string id) => id switch
    {
        "zpl-4in" => DeviceStrings.Device_Profile_Zpl4,
        "zpl-6in" => DeviceStrings.Device_Profile_Zpl6,
        "zpl-8in" => DeviceStrings.Device_Profile_Zpl8,
        "zpl-mobile" => DeviceStrings.Device_Profile_ZplMobile,
        "epl2" => DeviceStrings.Device_Profile_Epl2,
        "cpcl-mobile" => DeviceStrings.Device_Profile_Cpcl,
        "tspl" => DeviceStrings.Device_Profile_Tspl,
        "dpl" => DeviceStrings.Device_Profile_Dpl,
        "sbpl" => DeviceStrings.Device_Profile_Sbpl,
        "raster" => DeviceStrings.Device_Profile_Raster,
        _ => null,
    };

    /// <summary>
    /// Druckweg eines Systemdruckers nach seinem Treibernamen (DR-026, DR-027, DR-033, DR-045): ein Name, der eine
    /// Etikettensprache nennt, und der generische Text-/Rohdatentreiber senden Rohdaten; jeder andere Treiber bekommt Raster.
    /// </summary>
    /// <remarks>
    /// Spezifikation 0.3 §4.2: Die Wörter stehen in der Beschreibung jeder Sprache (<see cref="PrinterLanguageInfo.DriverKeywords"/>),
    /// geprüft in der Reihenfolge des Katalogs und nur für gedruckte Sprachen, als ganze Wörter ohne Groß-/Kleinschreibung
    /// (direkt davor und danach weder Buchstabe noch Ziffer).
    /// </remarks>
    public static PrinterLanguage SuggestLanguage(string? driverName)
    {
        if (string.IsNullOrWhiteSpace(driverName)) return PrinterLanguage.Raster;
        var name = driverName.ToUpperInvariant();
        foreach (var info in PrinterLanguageCatalog.Implemented)
            foreach (var keyword in info.DriverKeywords)
                if (HasWord(name, keyword)) return info.Language;
        // Generischer Text- bzw. Rohdatentreiber (Windows „Generic / Text Only“, CUPS „Raw Queue“): Rohdaten, Sprache ZPL
        if (name.Contains("GENERIC / TEXT", StringComparison.Ordinal) || name.Contains("TEXT ONLY", StringComparison.Ordinal)
            || name.Contains("RAW", StringComparison.Ordinal)) return PrinterLanguage.Zpl;
        return PrinterLanguage.Raster;
    }

    /// <summary>Steht <paramref name="keyword"/> als ganzes Wort in <paramref name="upperName"/> (in Großbuchstaben)?</summary>
    internal static bool HasWord(string upperName, string keyword) =>
        System.Text.RegularExpressions.Regex.IsMatch(upperName,
            @"(^|[^A-Z0-9])" + System.Text.RegularExpressions.Regex.Escape(keyword.ToUpperInvariant()) + @"($|[^A-Z0-9])");

    /// <summary>Ist der Treiber ein generischer Text-/Rohdatentreiber (DR-045)?</summary>
    public static bool IsGenericDriver(string? driverName) =>
        driverName is not null && (driverName.Contains("Generic / Text", StringComparison.OrdinalIgnoreCase)
            || driverName.Contains("Text Only", StringComparison.OrdinalIgnoreCase) || driverName.Contains("Raw", StringComparison.OrdinalIgnoreCase));
}
