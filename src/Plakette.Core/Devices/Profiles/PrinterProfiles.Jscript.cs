// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices.Profiles;

// Spezifikation 0.3 §4.4, §7 C2: die Profile für cab JScript (Kennungen fest: jscript-4in, jscript-2in, jscript-6in,
// jscript-8in; jscript-4in ist das Standardprofil und steht an erster Stelle).
public static partial class PrinterProfiles
{
    /// <summary>
    /// Öffentliche Quellen der Profile für cab JScript (nicht übersetzt): Handbuch der Sprache und die technischen Daten der
    /// SQUIX-Reihe auf der Produktseite des Herstellers.
    /// </summary>
    internal const string JscriptSource =
        "cab JScript Programming Manual, edition 07/2026, firmware 5.48; cab product page SQUIX, technical data (cab.de, 12/2026)";

    /// <summary>
    /// Größte Etikettlänge der Profile in mm: die Grenze des Etikettenmodells (<see cref="LabelSetup.MaxHeightMm"/>); die
    /// technischen Daten nennen für jedes SQUIX-Modell mehr (mindestens 1 500 mm).
    /// </summary>
    private const double JscriptMaxLengthMm = LabelSetup.MaxHeightMm;

    /// <summary>
    /// Die Profile für cab JScript. Auflösungen und Druckbreiten aus den technischen Daten der SQUIX-Reihe (je Familie die
    /// kleinste Druckbreite ihrer Modelle und Auflösungen); für andere Modelle derselben Kopfbreite (MACH 4S, EOS, HERMES …)
    /// ist das nicht belegt, sondern angenommen (<c>docs/limitations.md</c>). Schriften gibt es keine: Plakette sendet das
    /// ganze Etikett als Bild.
    /// </summary>
    /// <remarks>
    /// Die Menge je Befehl ist keine Angabe des Druckers: Das Handbuch (4.1) nennt keine Höchstzahl, und §7 C2 verlangt die
    /// Blockgröße 9 999 als gewählte Erzeugerkonstante (<see cref="JscriptWriter.MaxCopies"/>), nicht als Profilangabe. Der
    /// Datensatz braucht trotzdem einen Wert; er ist deshalb genau diese Konstante (keine zweite Zahl), und der Hinweis der
    /// Karte sagt, dass Plakette sie gewählt hat (<see cref="JscriptHint"/>).
    /// </remarks>
    private static IReadOnlyList<PrinterProfile> JscriptProfiles =>
    [
        // SQUIX 4.3: 203/300 dpi, 104/108,4 mm; SQUIX 4: 300/600 dpi, 105,7 mm
        new("jscript-4in", PrinterLanguage.Jscript, [203, 300, 600], 104, JscriptMaxLengthMm, JscriptWriter.MaxCopies, [], JscriptNotes()),
        // SQUIX 2: 300/600 dpi, 56,9/54,1 mm
        new("jscript-2in", PrinterLanguage.Jscript, [300, 600], 54.1, JscriptMaxLengthMm, JscriptWriter.MaxCopies, [], JscriptNotes()),
        // SQUIX 6.3: 203/300 dpi, 168/162,6 mm
        new("jscript-6in", PrinterLanguage.Jscript, [203, 300], 162.6, JscriptMaxLengthMm, JscriptWriter.MaxCopies, [], JscriptNotes()),
        // SQUIX 8.3: 300 dpi, 216 mm
        new("jscript-8in", PrinterLanguage.Jscript, [300], 216, JscriptMaxLengthMm, JscriptWriter.MaxCopies, [], JscriptNotes()),
    ];

    /// <summary>Hinweis, Kennzeichen „nicht an echten Druckern geprüft“ und Quelle der Profile für cab JScript.</summary>
    private static ProfileNotes JscriptNotes() =>
        new(JscriptHint, [], NotCheckedOnHardware: true, Source: JscriptSource);

    /// <summary>
    /// Der Hinweis der Profile für cab JScript in der Sprache der Oberfläche: wie gedruckt wird und dass die Menge je Befehl
    /// von Plakette gewählt ist (damit „bis … je Befehl“ auf der Karte nicht als Angabe des Druckers gilt).
    /// </summary>
    internal static string JscriptHint() =>
        JscriptStrings.Jscript_Profile_Hint + " " + string.Format(CultureInfo.CurrentCulture, JscriptStrings.Jscript_Profile_BlockSize,
            JscriptWriter.MaxCopies.ToString("N0", CultureInfo.CurrentCulture));

    /// <summary>Anzeigename eines Profils für cab JScript; null = keins davon.</summary>
    private static string? JscriptName(string id) => id switch
    {
        "jscript-4in" => JscriptStrings.Jscript_Profile_4in,
        "jscript-2in" => JscriptStrings.Jscript_Profile_2in,
        "jscript-6in" => JscriptStrings.Jscript_Profile_6in,
        "jscript-8in" => JscriptStrings.Jscript_Profile_8in,
        _ => null,
    };
}
