// SPDX-License-Identifier: MIT
namespace Plakette.Core.Data;

/// <summary>
/// Prüfziffern (Kapitel 14 DA-642 … DA-647, als Formelfunktionen statt Skriptbibliothek): Modulo 10 nach GS1
/// (EAN/UPC/GTIN/SSCC), Modulo 10 nach Luhn, Modulo 11, Modulo 23, Modulo 43 (Code 39), Modulo 103 (Code 128),
/// ISO/IEC 7064 Mod 37,2 und die Prüfung fertiger Codes.
/// </summary>
public static class CheckDigits
{
    private const string Code39Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";
    private const string Iso7064Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ*";

    /// <summary>Prüfziffer nach GS1 (Gewichte 3/1 von rechts) für eine Ziffernfolge.</summary>
    /// <exception cref="ArgumentException">Nicht nur Ziffern.</exception>
    public static int Gs1Mod10(string digits)
    {
        RequireDigits(digits);
        return Gs1Mod10Unchecked(digits);
    }

    /// <summary>Wie <see cref="Gs1Mod10"/> ohne Prüfung der Ziffern (auch für die Barcodes, B6; Nicht-Ziffern zählen mit ihrem Abstand zu „0“).</summary>
    internal static int Gs1Mod10Unchecked(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[digits.Length - 1 - i] - '0';
            sum += i % 2 == 0 ? d * 3 : d;
        }
        return (10 - sum % 10) % 10;
    }

    /// <summary>Prüfziffer nach Luhn (Modulo 10, Gewichte 2/1 von rechts, Quersumme).</summary>
    public static int LuhnMod10(string digits)
    {
        RequireDigits(digits);
        return LuhnMod10Unchecked(digits);
    }

    /// <summary>Wie <see cref="LuhnMod10"/> ohne Prüfung der Ziffern (auch für die Barcodes, B6; Nicht-Ziffern zählen mit ihrem Abstand zu „0“).</summary>
    internal static int LuhnMod10Unchecked(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 0)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
        }
        return (10 - sum % 10) % 10;
    }

    /// <summary>Prüfziffer Modulo 11 (Gewichte 2 … 7 von rechts, wiederholt); 10 ergibt „X“, 11 ergibt „0“.</summary>
    public static string Mod11(string digits)
    {
        RequireDigits(digits);
        int sum = 0;
        for (int i = 0; i < digits.Length; i++) sum += (digits[digits.Length - 1 - i] - '0') * (i % 6 + 2);
        int check = 11 - sum % 11;
        return check switch
        {
            10 => "X",
            11 => "0",
            _ => check.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Prüfbuchstabe Modulo 23 (Rest der Zahl durch 23 als Buchstabe A … W ohne I, O, U wie bei Ausweisnummern).</summary>
    public static char Mod23(string digits)
    {
        RequireDigits(digits);
        const string letters = "TRWAGMYFPDXBNJZSQVHLCKE";
        int rest = 0;
        foreach (char c in digits) rest = (rest * 10 + (c - '0')) % 23;
        return letters[rest];
    }

    /// <summary>Prüfzeichen Modulo 43 (Code 39, HIBC).</summary>
    /// <exception cref="ArgumentException">Ein Zeichen außerhalb von Code 39.</exception>
    public static char Mod43(string text)
    {
        int sum = 0;
        foreach (char c in text ?? "")
        {
            int value = Code39Chars.IndexOf(c, StringComparison.Ordinal);
            if (value < 0) throw new ArgumentException(c.ToString(), nameof(text));
            sum += value;
        }
        return Code39Chars[sum % 43];
    }

    /// <summary>Prüfwert Modulo 103 (Code 128 Codesatz B): Startwert 104 plus Wert × Stelle; Ergebnis 0 … 102.</summary>
    public static int Mod103(string text)
    {
        int sum = 104;
        int position = 1;
        foreach (char c in text ?? "")
        {
            if (c is < ' ' or > '\u007F') throw new ArgumentException(c.ToString(), nameof(text));
            sum += (c - 32) * position++;
        }
        return sum % 103;
    }

    /// <summary>Prüfzeichen nach ISO/IEC 7064 Mod 37,2 (0–9, A–Z, *), z. B. für ISBT 128.</summary>
    public static char Iso7064Mod37_2(string text)
    {
        int sum = 0;
        foreach (char c in (text ?? "").ToUpperInvariant())
        {
            int value = Iso7064Chars.IndexOf(c, StringComparison.Ordinal);
            if (value < 0 || value > 35) throw new ArgumentException(c.ToString(), nameof(text));
            sum = (sum + value) * 2 % 37;
        }
        return Iso7064Chars[(38 - sum) % 37];
    }

    /// <summary>
    /// Prüft einen fertigen Code mit Prüfziffer: <c>ean13</c>, <c>ean8</c>, <c>upca</c>, <c>upce</c>, <c>gtin</c>
    /// (8, 12, 13, 14 Stellen), <c>sscc</c>, <c>code39</c> (letztes Zeichen Mod 43), <c>itf</c> (Interleaved 2 of 5 mit
    /// GS1-Prüfziffer). Null, wenn die Art unbekannt ist.
    /// </summary>
    public static bool? IsValid(string kind, string code)
    {
        code ??= "";
        switch ((kind ?? "").Trim().ToLowerInvariant())
        {
            case "ean13": return code.Length == 13 && Gs1Ok(code);
            case "ean8": return code.Length == 8 && Gs1Ok(code);
            case "upca": return code.Length == 12 && Gs1Ok(code);
            case "upce": return code.Length == 8 && code.All(char.IsAsciiDigit) && Gs1Ok(ExpandUpcE(code));
            case "gtin": return code.Length is 8 or 12 or 13 or 14 && Gs1Ok(code);
            case "sscc": return code.Length == 18 && Gs1Ok(code);
            case "itf": return code.Length >= 2 && code.Length % 2 == 0 && Gs1Ok(code);
            case "code39":
                try
                {
                    return code.Length >= 2 && Mod43(code[..^1]) == code[^1];
                }
                catch (ArgumentException)
                {
                    return false;
                }
            default: return null;
        }
    }

    /// <summary>UPC-E (8 Stellen mit Zahlensystem und Prüfziffer) als UPC-A.</summary>
    public static string ExpandUpcE(string upcE)
    {
        if (upcE.Length != 8 || !upcE.All(char.IsAsciiDigit)) throw new ArgumentException(upcE, nameof(upcE));
        char s = upcE[0], c = upcE[7];
        string d = upcE[1..7];
        string body = d[5] switch
        {
            '0' or '1' or '2' => d[..2] + d[5] + "0000" + d[2..5],
            '3' => d[..3] + "00000" + d[3..5],
            '4' => d[..4] + "00000" + d[4],
            _ => d[..5] + "0000" + d[5],
        };
        return s + body + c;
    }

    private static bool Gs1Ok(string code) =>
        code.All(char.IsAsciiDigit) && Gs1Mod10(code[..^1]) == code[^1] - '0';

    private static void RequireDigits(string digits)
    {
        if (string.IsNullOrEmpty(digits) || !digits.All(char.IsAsciiDigit)) throw new ArgumentException(digits, nameof(digits));
    }
}
