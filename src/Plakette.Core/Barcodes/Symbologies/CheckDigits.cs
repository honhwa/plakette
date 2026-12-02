// SPDX-License-Identifier: MIT
namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>
/// Prüfziffer-Verfahren der Strichcodes (öffentliche Normen: GS1 General Specifications, ISO/IEC 16388 Code 39,
/// ISO/IEC 16390 Interleaved 2 of 5, AIM USS Codabar, MSI/Plessey nach den Beschreibungen der Hersteller). Die Namen
/// sind die Werte von <c>checkDigitAlgorithm</c>.
/// </summary>
internal static class CheckDigits
{
    /// <summary>Modulo 10 mit Gewichten 3-1 von rechts (GS1, EAN/UPC, ITF).</summary>
    public const string Mod10 = "mod10";
    /// <summary>Modulo 10 nach Luhn (MSI: jede zweite Ziffer von rechts verdoppelt).</summary>
    public const string Luhn = "luhn";
    /// <summary>Zweimal Luhn (MSI „Mod 10/10“).</summary>
    public const string Mod1010 = "mod1010";
    /// <summary>Modulo 11 mit Gewichten 2 … 7 von rechts (MSI IBM), Rest 10 wird nicht kodiert.</summary>
    public const string Mod11 = "mod11";
    /// <summary>Modulo 11 und danach Luhn (MSI „Mod 11/10“).</summary>
    public const string Mod1110 = "mod1110";
    /// <summary>Modulo 43 (Code 39).</summary>
    public const string Mod43 = "mod43";
    /// <summary>Modulo 16 (Codabar).</summary>
    public const string Mod16 = "mod16";
    /// <summary>Modulo 7 (Codabar, Variante).</summary>
    public const string Mod7 = "mod7";
    /// <summary>CRC mit dem Polynom x⁸ + x⁷ + x⁶ + x⁵ + x³ + 1 (Plessey, zwei Hex-Zeichen).</summary>
    public const string PlesseyCrc = "crc";

    /// <summary>Modulo 10 mit Gewichten 3-1 von rechts (eine Rechnung mit der Formelfunktion, <see cref="Data.CheckDigits.Gs1Mod10"/>).</summary>
    public static int Gs1(string digits) => Data.CheckDigits.Gs1Mod10Unchecked(digits);

    /// <summary>Luhn: von rechts jede zweite Ziffer (beginnend mit der letzten) verdoppelt, Quersumme, Ergänzung zu 10.</summary>
    public static int LuhnDigit(string digits) => Data.CheckDigits.LuhnMod10Unchecked(digits);

    /// <summary>Modulo 11 mit Gewichten 2, 3, 4, 5, 6, 7, 2 … von rechts; Ergebnis 0 … 10 (10 ist bei MSI unzulässig).</summary>
    public static int Mod11Digit(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++) sum += (digits[digits.Length - 1 - i] - '0') * (2 + i % 6);
        return (11 - sum % 11) % 11;
    }

    /// <summary>Prüfzeichen Modulo 43 von Code 39.</summary>
    public static char Code39(string content) => BarcodeRules.Code39CheckCharacter(content);

    /// <summary>Codabar-Zeichen in der Reihenfolge ihrer Werte 0 … 19 (Modulo 16 über alle Zeichen samt Start/Stopp).</summary>
    private const string CodabarValues = "0123456789-$:/.+ABCD";

    /// <summary>Prüfzeichen Modulo 16 von Codabar über alle Zeichen samt Start- und Stoppzeichen; es steht vor dem Stoppzeichen.</summary>
    public static char Codabar16(string withStartStop)
    {
        int sum = 0;
        foreach (char c in withStartStop) sum += CodabarValues.IndexOf(char.ToUpperInvariant(c), StringComparison.Ordinal);
        return CodabarValues[(16 - sum % 16) % 16];
    }

    /// <summary>Prüfziffer Modulo 7 von Codabar über die Ziffern der Daten (ohne Start/Stopp).</summary>
    public static char Codabar7(string digits)
    {
        long value = 0;
        foreach (char c in digits) value = (value * 10 + (c - '0')) % 7;
        return (char)('0' + (7 - value) % 7);
    }

    /// <summary>
    /// Prüfziffer des italienischen Pharmacodes (Code 32): Ziffern an ungeraden Stellen einfach, an geraden verdoppelt
    /// (Quersumme), Summe Modulo 10.
    /// </summary>
    public static int Code32(string eightDigits)
    {
        int sum = 0;
        for (int i = 0; i < eightDigits.Length; i++)
        {
            int d = eightDigits[i] - '0';
            if (i % 2 == 1)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
        }
        return sum % 10;
    }

    /// <summary>
    /// CRC-8 von Plessey über die Bits der Hex-Ziffern (je Ziffer das niedrigste Bit zuerst), Polynom 0x1E9; Ergebnis acht
    /// Bits in Senderichtung.
    /// </summary>
    public static bool[] PlesseyCrcBits(IReadOnlyList<bool> dataBits)
    {
        // Polynom x^8 + x^7 + x^6 + x^5 + x^3 + 1 → 1 1110 1001
        bool[] poly = [true, true, true, true, false, true, false, false, true];
        var work = new bool[dataBits.Count + 8];
        for (int i = 0; i < dataBits.Count; i++) work[i] = dataBits[i];
        for (int i = 0; i < dataBits.Count; i++)
        {
            if (!work[i]) continue;
            for (int j = 0; j < poly.Length; j++) work[i + j] ^= poly[j];
        }
        return work[dataBits.Count..];
    }
}
