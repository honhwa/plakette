// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes;

/// <summary>
/// Die Feinheiten je Barcode-Typ (Spezifikation §4.3): erlaubte Zeichen, Ziffernlängen, Prüfziffern (Code 39 Modulo 43,
/// EAN/UPC/ITF Modulo 10 mit Gewichten 3-1), UPC-E-Regeln und GS1-Klammersyntax samt den Datenbezeichnern fester Länge,
/// Zeichensatz 82, Prüfziffern der GS1-Schlüssel und Datumsangaben.
/// Was hier durchgeht, prüft zxing-cpp noch einmal (z. B. Höchstlängen, Längen der übrigen GS1-Datenbezeichner); deren
/// Meldungen übersetzt <see cref="BarcodeEncoder"/>.
/// </summary>
internal static class BarcodeRules
{
    /// <summary>Zeichensatz von Code 39 in der Reihenfolge der Werte 0 … 42 (für die Prüfziffer Modulo 43).</summary>
    internal const string Code39Charset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    /// <summary>
    /// GS1-Zeichensatz 82 (GS1 General Specifications, Abbildung 7.11-1): Ziffern, Buchstaben A–Z/a–z und
    /// <c>!"%&amp;'()*+,-./:;&lt;=&gt;?_</c> – kein Leerzeichen. Die Zeichensätze 39 und 64 sind Teilmengen davon.
    /// </summary>
    internal const string Gs1Charset82 = "!\"%&'()*+,-./0123456789:;<=>?ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghijklmnopqrstuvwxyz";

    private const string CodabarData = "0123456789-$:/.+";
    private const string CodabarStartStop = "ABCD";

    /// <summary>Prüfziffer Modulo 10 mit Gewichten 3-1 von rechts (EAN, UPC, GS1, Interleaved 2 of 5).</summary>
    public static int Mod10CheckDigit(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[digits.Length - 1 - i] - '0';
            sum += i % 2 == 0 ? 3 * d : d;
        }
        return (10 - sum % 10) % 10;
    }

    /// <summary>Prüfzeichen von Code 39: Summe der Zeichenwerte Modulo 43.</summary>
    public static char Code39CheckCharacter(string content)
    {
        int sum = 0;
        foreach (char c in content) sum += Code39Charset.IndexOf(c, StringComparison.Ordinal);
        return Code39Charset[sum % 43];
    }

    /// <summary>
    /// UPC-E (Zahlensystem + 6 Ziffern) zu den 11 Ziffern von UPC-A ohne Prüfziffer, nach den GS1-Regeln der letzten
    /// Ziffer (0–2, 3, 4, 5–9).
    /// </summary>
    public static string ExpandUpcE(char numberSystem, string six)
    {
        string d = six;
        string body = d[5] switch
        {
            '0' or '1' or '2' => $"{d[0]}{d[1]}{d[5]}0000{d[2]}{d[3]}{d[4]}",
            '3' => $"{d[0]}{d[1]}{d[2]}00000{d[3]}{d[4]}",
            '4' => $"{d[0]}{d[1]}{d[2]}{d[3]}00000{d[4]}",
            _ => $"{d[0]}{d[1]}{d[2]}{d[3]}{d[4]}0000{d[5]}",
        };
        return numberSystem + body;
    }




    /// <summary>
    /// Regeln der Nullunterdrückung (GS1): Die letzte der sechs Ziffern bestimmt die Form. Bei 3 darf die dritte Ziffer
    /// nicht 0, 1 oder 2 sein (sonst gälte die Form 0–2), bei 4 die vierte nicht 0, bei 5–9 die fünfte nicht 0 – sonst
    /// wäre die Ziffernfolge keine gültige Kurzform eines UPC-A (zxing-cpp lehnt sie mit englischer Meldung ab).
    /// </summary>
    internal static string? UpcEZeroSuppression(string six)
    {
        (int position, int minimum) = six[5] switch
        {
            '0' or '1' or '2' => (0, 0),
            '3' => (3, 3),
            '4' => (4, 1),
            _ => (5, 1),
        };
        if (position == 0 || six[position - 1] - '0' >= minimum) return null;
        return Format(DesignerStrings.Barcode_UpcE_ZeroSuppression, six, six[5], position, minimum);
    }



    internal static string? Ascii(string content)
    {
        foreach (char c in content)
            if (c > 0x7F) return Format(DesignerStrings.Barcode_AsciiOnly, Show(c));
        return null;
    }

    /// <summary>
    /// GS1-Klammersyntax: Folge von „(AI)Daten“, AI mit 2 bis 4 Ziffern, Daten nicht leer und ohne Steuerzeichen; „(“
    /// beginnt immer den nächsten Datenbezeichner, „)“ in den Daten ist ein Fehler (Klammern sind in Zeichensatz 82
    /// erlaubt, lassen sich in der Klammerschreibweise aber nicht von den Datenbezeichnern trennen). Datenbezeichner fester Länge (<see cref="Gs1FixedLength"/>) brauchen
    /// genau so viele Ziffern; alle Daten nur aus <see cref="Gs1Charset82"/>; Schlüssel mit Prüfziffer
    /// (<see cref="Gs1KeyLength"/>) und Datumsangaben müssen stimmen.
    /// </summary>
    internal static string? Gs1(string content)
    {
        if (Ascii(content) is { } error) return error;
        if (!content.StartsWith('(')) return DesignerStrings.Barcode_Gs1_Syntax;
        foreach (char c in content)
            if (char.IsControl(c)) return DesignerStrings.Barcode_Gs1_Control;

        int position = 0;
        while (position < content.Length)
        {
            if (content[position] != '(') return DesignerStrings.Barcode_Gs1_Syntax;
            int close = content.IndexOf(')', position + 1);
            int nextOpen = content.IndexOf('(', position + 1);
            if (close < 0 || (nextOpen >= 0 && nextOpen < close)) return DesignerStrings.Barcode_Gs1_Syntax;
            string ai = content[(position + 1)..close];
            if (ai.Length is < 2 or > 4 || !ai.All(char.IsAsciiDigit)) return Format(DesignerStrings.Barcode_Gs1_AiFormat, ai);
            int end = content.IndexOf('(', close + 1);
            if (end < 0) end = content.Length;
            string data = content[(close + 1)..end];
            if (data.Length == 0) return Format(DesignerStrings.Barcode_Gs1_EmptyData, ai);
            // ^BC Modus D kodiert Klammern nicht mit – eine Klammer in den Daten ergäbe einen anderen Druck als die Vorschau
            if (data.Contains(')', StringComparison.Ordinal)) return Format(DesignerStrings.Barcode_Gs1_Parenthesis, ai);
            if (Gs1FixedLength(ai) is { } length)
            {
                // UX-010: mit dem gelesenen Wert und dem Hinweis auf Excel-Zahlen
                if (!data.All(char.IsAsciiDigit)) return Format(DesignerStrings.Barcode_Gs1_Digits, ai, data);
                if (data.Length != length) return Format(DesignerStrings.Barcode_Gs1_FixedLength, ai, length, data.Length);
            }
            // Datenbezeichner mit Zeichensatz 39 oder 64 (z. B. (8010), (8030)) prüft der Katalog
            bool otherSet = Symbologies.Gs1Catalog.Find(ai)?.Parts.Any(p => p.Set is Symbologies.Gs1CharacterSet.Set39 or Symbologies.Gs1CharacterSet.Set64) == true;
            if (!otherSet)
                foreach (char c in data)
                    if (!Gs1Charset82.Contains(c, StringComparison.Ordinal)) return Format(DesignerStrings.Barcode_Gs1_Character, ai, Show(c));
            if (Gs1Key(ai, data) is { } keyError) return keyError;
            if (Gs1Date(ai, data) is { } dateError) return dateError;
            // Übrige Datenbezeichner des Katalogs: Länge, Zeichensatz 39/64, Prüfziffer
            if (Symbologies.Gs1.ValidateElement(ai, data) is { } catalogError) return catalogError;
            position = end;
        }
        return null;
    }

    /// <summary>
    /// Prüfziffer eines GS1-Schlüssels am Anfang der Daten (Modulo 10 wie EAN). Der Schlüssel ist die erste
    /// <see cref="Gs1KeyLength"/> Ziffern; zu kurz oder mit anderen Zeichen ist ein Fehler.
    /// </summary>
    private static string? Gs1Key(string ai, string data)
    {
        if (Gs1KeyLength(ai) is not { } length) return null;
        if (data.Length < length) return Format(DesignerStrings.Barcode_Gs1_AiLength, ai);
        string key = data[..length];
        if (!key.All(char.IsAsciiDigit)) return Format(DesignerStrings.Barcode_Gs1_Digits, ai, data);
        char expected = (char)('0' + Mod10CheckDigit(key[..^1]));
        return key[^1] == expected ? null : Format(DesignerStrings.Barcode_Gs1_CheckDigit, ai, expected, key[^1]);
    }

    /// <summary>
    /// Datenbezeichner, deren Daten mit einem Schlüssel samt Prüfziffer beginnen (GS1 General Specifications), und die
    /// Länge des Schlüssels: (00) SSCC und (8017)/(8018) GSRN 18, (01)/(02) GTIN sowie (8003) GRAI, (8006)/(8026) ITIP
    /// 14, (402) GSIN 17, (410)–(417) GLN sowie (253) GDTI und (255) GCN 13. Sonst null.
    /// </summary>
    internal static int? Gs1KeyLength(string ai) => ai switch
    {
        "00" or "8017" or "8018" => 18,
        "01" or "02" or "8003" or "8006" or "8026" => 14,
        "402" => 17,
        "253" or "255" => 13,
        { Length: 3 } when ai[0] == '4' && ai[1] == '1' && ai[2] is >= '0' and <= '7' => 13,
        _ => null,
    };

    /// <summary>
    /// Datum am Anfang der Daten: (11)–(17) JJMMTT (Tag 00 = ohne Tag erlaubt), (4326) und (7006) JJMMTT, (7003),
    /// (4324), (4325) JJMMTTHHMM ((4324)/(4325): HHMM = 9999 für „nur Datum“). Februar hat in durch 4 teilbaren
    /// Jahren 29 Tage. Daten anderer Länge prüft zxing-cpp.
    /// </summary>
    private static string? Gs1Date(string ai, string data)
    {
        (int length, bool dayZero, bool timeUnknown) = ai switch
        {
            "11" or "12" or "13" or "15" or "16" or "17" => (6, true, false),
            "4326" or "7006" => (6, false, false),
            "7003" => (10, false, false),
            "4324" or "4325" => (10, false, true),
            _ => (0, false, false),
        };
        if (length == 0 || data.Length != length || !data.All(char.IsAsciiDigit)) return null;
        int year = Number(data, 0), month = Number(data, 2), day = Number(data, 4);
        int days = month switch
        {
            2 => year % 4 == 0 ? 29 : 28,
            4 or 6 or 9 or 11 => 30,
            _ => 31,
        };
        bool valid = month is >= 1 and <= 12 && day <= days && (day >= 1 || dayZero);
        if (valid && length == 10)
        {
            int hour = Number(data, 6), minute = Number(data, 8);
            valid = (hour <= 23 && minute <= 59) || (timeUnknown && hour == 99 && minute == 99);
        }
        if (valid) return null;
        return Format(length == 10 ? DesignerStrings.Barcode_Gs1_DateTime : DesignerStrings.Barcode_Gs1_Date, ai, data);
    }

    private static int Number(string digits, int start) => (digits[start] - '0') * 10 + digits[start + 1] - '0';

    /// <summary>
    /// Datenbezeichner mit fester Länge nur aus Ziffern (GS1 General Specifications): (00) SSCC 18, (01)/(02) GTIN 14,
    /// (11)–(13), (15)–(17) Datum JJMMTT 6, (20) Variante 2, (31nn)–(36nn) Maße 6, (410)–(417) GLN 13. Sonst null.
    /// </summary>
    internal static int? Gs1FixedLength(string ai) => ai switch
    {
        "00" => 18,
        "01" or "02" => 14,
        "11" or "12" or "13" or "15" or "16" or "17" => 6,
        "20" => 2,
        { Length: 3 } when ai[0] == '4' && ai[1] == '1' && ai[2] is >= '0' and <= '7' => 13,
        { Length: 4 } when ai[0] == '3' && ai[1] is >= '1' and <= '6' => 6,
        _ => null,
    };

    internal static string? Digits(string content)
    {
        foreach (char c in content)
            if (c is < '0' or > '9') return Format(DesignerStrings.Barcode_DigitsOnly, Show(c));
        return null;
    }




    /// <summary>Zeichen von Code 39 (Grundzeichensatz) prüfen; null = in Ordnung.</summary>
    internal static string? Code39Characters(string content)
    {
        foreach (char c in content)
            if (Code39Charset.IndexOf(c, StringComparison.Ordinal) < 0)
                return Format(DesignerStrings.Barcode_Code39_Character, Show(c));
        return null;
    }

    /// <summary>Codabar: Start- und Stoppzeichen A–D, mindestens ein Datenzeichen aus 0–9 - $ : / . +.</summary>
    internal static string? CodabarCheck(string content)
    {
        if (content.Length < 2 || !CodabarStartStop.Contains(content[0], StringComparison.Ordinal)
            || !CodabarStartStop.Contains(content[^1], StringComparison.Ordinal))
            return DesignerStrings.Barcode_Codabar_StartStop;
        if (content.Length < 3) return DesignerStrings.Barcode_Codabar_NoData;
        for (int i = 1; i < content.Length - 1; i++)
            if (!CodabarData.Contains(content[i], StringComparison.Ordinal))
                return Format(DesignerStrings.Barcode_Codabar_Character, Show(content[i]));
        return null;
    }

    /// <summary>Ein Zeichen für die Meldung; Steuerzeichen als U+XXXX.</summary>
    private static string Show(char c) =>
        char.IsControl(c) || char.IsWhiteSpace(c) || char.IsSurrogate(c)
            ? "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture)
            : c.ToString();

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
