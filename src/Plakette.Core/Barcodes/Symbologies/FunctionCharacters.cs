// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>
/// Barcode-Funktionszeichen FNC1 … FNC4 (<see cref="SpecialCharacters.Fnc1"/> …) in den Kodierern (DA-615 … DA-618,
/// DA-623/624, DA-708): Code 128 kodiert alle vier als eigene Symbolzeichen; GS1-Typen und 2D-Codes werten FNC1 aus
/// (am Anfang GS1-Daten, sonst Gruppentrenner); alle anderen Typen melden ein Funktionszeichen als Fehler am Objekt.
/// </summary>
/// <remarks>
/// Wo ein Typ die Zeichen ¼ ½ ¾ ¿ selbst nicht kodieren kann (Code 128 und die Typen auf seiner Basis), gelten sie als
/// FNC1 … FNC4 wie in alten Vorlagen (Alt+0188, DA-623/624); in 2D-Codes bleiben sie Zeichen.
/// </remarks>
internal static class FunctionCharacters
{
    /// <summary>Enthält der Text ein Funktionszeichen?</summary>
    public static bool Contains(string content)
    {
        foreach (char c in content)
            if (SpecialCharacters.IsFunctionCharacter(c)) return true;
        return false;
    }

    /// <summary>Nummer 1 … 4 eines Funktionszeichens.</summary>
    public static int Number(char c) => c - SpecialCharacters.Fnc1 + 1;

    /// <summary>Code 128 und die Typen auf seiner Basis (ASCII-Zeichensatz, ¼ ½ ¾ ¿ gelten als FNC1 … FNC4).</summary>
    public static bool IsCode128Family(Symbology symbology) => symbology is Symbology.Code128 or Symbology.Code128A or Symbology.Code128B
        or Symbology.Code128C or Symbology.Gs1_128;

    /// <summary>
    /// Bereitet den Inhalt vor: ¼ ½ ¾ ¿ bei Code 128 als Funktionszeichen; ein Funktionszeichen in einem Typ, der es nicht
    /// kodiert, ist ein Fehler (<see cref="BarcodeEncodeException"/>).
    /// </summary>
    public static string Prepare(Symbology symbology, string content)
    {
        if (IsCode128Family(symbology)) content = SpecialCharacters.MapLegacyFnc(content);
        if (!Contains(content)) return content;
        foreach (char c in content)
        {
            if (!SpecialCharacters.IsFunctionCharacter(c)) continue;
            if (!Allowed(symbology, Number(c))) throw NotAllowed(symbology, Number(c));
        }
        return content;
    }

    /// <summary>Kodiert der Typ das Funktionszeichen <paramref name="number"/>?</summary>
    public static bool Allowed(Symbology symbology, int number) => symbology switch
    {
        Symbology.Code128 or Symbology.Code128A or Symbology.Code128B => true,
        // Code 128-C kennt nur FNC1; GS1-Typen nur FNC1 als Anfang und Trenner
        Symbology.Code128C or Symbology.Gs1_128 => number == 1,
        Symbology.QrCode or Symbology.Gs1QrCode or Symbology.DataMatrix or Symbology.Gs1DataMatrix or Symbology.Aztec => number == 1,
        _ => false,
    };

    /// <summary>Fehler „FNC{n} ist im Barcode-Typ … nicht erlaubt“.</summary>
    public static BarcodeEncodeException NotAllowed(Symbology symbology, int number) => new(string.Format(CultureInfo.CurrentCulture,
        BarcodeStrings.Barcode_Fnc_NotAllowed, number.ToString(CultureInfo.InvariantCulture), SymbologyNames.DisplayName(symbology)));

    /// <summary>Text ohne Funktionszeichen (Klarschrift).</summary>
    public static string Strip(string content)
    {
        if (!Contains(content)) return content;
        var sb = new StringBuilder(content.Length);
        foreach (char c in content)
            if (!SpecialCharacters.IsFunctionCharacter(c)) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>FNC1 als Gruppentrenner (U+001D), wie ein Leser ihn überträgt (FNC1 nicht am Anfang eines 2D-Codes).</summary>
    public static string Fnc1AsSeparator(string content) => content.Replace(SpecialCharacters.Fnc1, '\u001D');

    /// <summary>
    /// GS1-Daten mit Funktionszeichen in Klammerschreibweise: Klammerschreibweise mit FNC1 dazwischen (FNC1 entfällt,
    /// die Trenner setzt der Kodierer) oder unformatierte Daten „FNC1 01… FNC1 10…“ (Datenbezeichner nach dem Katalog,
    /// Trenner FNC1 oder U+001D). Ohne Funktionszeichen bleibt der Inhalt unverändert.
    /// </summary>
    /// <exception cref="BarcodeEncodeException">Unformatierte Daten lassen sich nicht in Datenbezeichner zerlegen.</exception>
    public static string Gs1Brackets(string content)
    {
        if (!Contains(content)) return content;
        string body = content.TrimStart(SpecialCharacters.Fnc1);
        if (body.StartsWith('(')) return Strip(body);
        var elements = Gs1.ParseRaw(body) ?? throw new BarcodeEncodeException(BarcodeStrings.Barcode_Fnc_Gs1Raw);
        return Gs1.Format(elements);
    }
}
