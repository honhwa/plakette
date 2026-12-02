// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Tests.Zpl.Independent;

/// <summary>
/// Die Barcodebefehle für <see cref="ZplReferenceReader"/>: aus den Felddaten (nach <c>^FH</c>) und den Parametern die
/// Nachricht, die ein Leser meldet – nach der öffentlichen ZPL-Referenz je Befehl und den Normen der Symbologien
/// (Prüfziffern, UPC-E-Unterdrückung, Code 39 Full ASCII, MaxiCode-Primärnachricht). Kein Code von Plakette.
/// </summary>
internal static class ZplReferenceBarcodes
{
    private const char Gs = '\u001D';

    /// <summary>Dekodiert das Barcodefeld; Unklares landet in <see cref="ZplReferenceField.Problems"/>.</summary>
    public static void Decode(ZplReferenceField f)
    {
        var p = f.BarcodeParameters;
        string data = f.Data;
        switch (f.Barcode)
        {
            case "BC":
                if (Param(p, 4, "N") != "N") f.Problems.Add("^BC: UCC-Prüfziffer (e) nicht unterstützt");
                if (Param(p, 5, "N") != "N") f.Problems.Add("^BC: nur Modus N");
                Code128(f, data);
                break;
            case "B3":
                Charset(f, data, "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%", "^B3");
                f.Message = Param(p, 1, "N") == "Y" ? data + Mod43(data) : data;
                break;
            case "BA":
                Charset(f, data, "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%", "^BA");
                f.Message = data;
                break;
            case "BE":
                f.Message = Gtin(f, data, 12, "^BE");
                break;
            case "B8":
                f.Message = Gtin(f, data, 7, "^B8");
                break;
            case "BU":
                f.Message = Gtin(f, data, 11, "^BU");
                break;
            case "B9":
                f.Message = UpcE(f, data);
                break;
            case "BS":
                if (data.Length is not (2 or 5) || !data.All(char.IsAsciiDigit)) f.Problems.Add("^BS: 2 oder 5 Ziffern");
                f.Message = data;
                break;
            case "B2":
                if (!data.All(char.IsAsciiDigit) || data.Length % 2 != 0) f.Problems.Add("^B2: gerade Zahl von Ziffern");
                f.Message = Param(p, 4, "N") == "Y" ? data + Mod10(data) : data;
                break;
            case "BK":
                Charset(f, data, "0123456789-$:/.+", "^BK");
                f.Message = Param(p, 5, "A") + data + Param(p, 6, "A");
                break;
            case "BM":
                if (!data.All(char.IsAsciiDigit)) f.Problems.Add("^BM: nur Ziffern");
                f.Message = Param(p, 1, "B") switch
                {
                    "A" => data,
                    "B" => data + Luhn(data),
                    "C" => data + Luhn(data) + Luhn(data + Luhn(data)),
                    _ => Msi11(data) is { } c11 ? data + c11 + Luhn(data + c11) : null,
                };
                break;
            case "BP":
                Charset(f, data, "0123456789ABCDEF", "^BP");
                f.Message = data;
                break;
            case "BZ":
            case "BR":
            case "B7":
            case "BF":
                f.Message = data;
                break;
            case "BO":
                if (Param(p, 2, "N") != "N") f.Problems.Add("^BO: ECIC-Escape nicht unterstützt");
                f.Message = data;
                break;
            case "BQ":
                Qr(f, data);
                break;
            case "BX":
                DataMatrix(f, data);
                break;
            case "BD":
                MaxiCode(f, data, int.Parse(Param(p, 0, "2"), CultureInfo.InvariantCulture));
                break;
            default:
                f.Problems.Add("Barcodebefehl ^" + f.Barcode + " kennt der unabhängige Leser nicht");
                break;
        }
    }

    private static string Param(string[] p, int index, string fallback) => index < p.Length && p[index].Trim().Length > 0 ? p[index].Trim().ToUpperInvariant() : fallback;

    private static void Charset(ZplReferenceField f, string data, string allowed, string command)
    {
        foreach (char c in data)
            if (!allowed.Contains(c, StringComparison.Ordinal)) f.Problems.Add(command + ": Zeichen außerhalb des Zeichensatzes: U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture));
    }

    // ================= Code 128 (^BC, Modus N) =================

    /// <summary>
    /// Felddaten von <c>^BC</c> nach der Tabelle der Invocation Codes: <c>&gt;9 &gt;: &gt;;</c> Start A/B/C (sonst B),
    /// <c>&gt;0</c> 30, <c>&gt;&lt;</c> 62, <c>&gt;=</c> 94, <c>&gt;1</c> 95, <c>&gt;2</c> … <c>&gt;8</c> 96 … 102;
    /// „Subsets A and C are programmed in pairs of digits“, B mit den Zeichen selbst.
    /// </summary>
    private static void Code128(ZplReferenceField f, string data)
    {
        var values = new List<int>();
        char set = 'B';
        int i = 0;
        if (data.Length >= 2 && data[0] == '>' && data[1] is '9' or ':' or ';')
        {
            set = data[1] == '9' ? 'A' : data[1] == ':' ? 'B' : 'C';
            i = 2;
        }
        values.Add(set == 'A' ? 103 : set == 'B' ? 104 : 105);
        var message = new StringBuilder();
        bool shift = false;
        while (i < data.Length)
        {
            char current = shift ? (set == 'A' ? 'B' : 'A') : set;
            int value;
            if (data[i] == '>')
            {
                if (i + 1 >= data.Length)
                {
                    f.Problems.Add("^BC: „>“ am Ende");
                    break;
                }
                char code = data[i + 1];
                i += 2;
                int? invoked = code switch
                {
                    '0' => 30, '<' => 62, '=' => 94, '1' => 95, '2' => 96, '3' => 97, '4' => 98,
                    '5' => 99, '6' => 100, '7' => 101, '8' => 102, _ => null,
                };
                if (invoked is null || (current == 'C' && invoked < 100))
                {
                    f.Problems.Add("^BC: Folge >" + code + " im Codesatz " + current);
                    continue;
                }
                value = invoked.Value;
            }
            else if (current is 'A' or 'C')
            {
                if (i + 1 >= data.Length || !char.IsAsciiDigit(data[i]) || !char.IsAsciiDigit(data[i + 1]))
                {
                    f.Problems.Add("^BC: im Codesatz " + current + " kein Ziffernpaar an Stelle " + i.ToString(CultureInfo.InvariantCulture));
                    i++;
                    continue;
                }
                value = (data[i] - '0') * 10 + data[i + 1] - '0';
                i += 2;
                if (current == 'A' && value > 95) f.Problems.Add("^BC: Ziffernpaar über 95 im Codesatz A");
            }
            else
            {
                char c = data[i++];
                if (c is < ' ' or > '\u007F') f.Problems.Add("^BC: Zeichen außerhalb von Codesatz B: U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture));
                value = c - 32;
            }
            values.Add(value);
            bool wasShift = shift;
            shift = false;
            // Bedeutung des Werts im aktuellen Codesatz (ISO/IEC 15417, Tabelle der Zeichen)
            switch (value)
            {
                case 102:
                    message.Append(ZplReferenceReader.Fnc1);
                    break;
                case 101 when current == 'A':
                case 100 when current == 'B':
                    message.Append(ZplReferenceReader.Fnc4);
                    break;
                case 101:
                    if (!wasShift) set = 'A';
                    break;
                case 100:
                    if (!wasShift) set = 'B';
                    break;
                case 99 when current != 'C':
                    if (!wasShift) set = 'C';
                    break;
                case 98 when current != 'C':
                    if (wasShift) f.Problems.Add("^BC: Shift nach Shift");
                    shift = true;
                    break;
                case 97 when current != 'C':
                    message.Append(ZplReferenceReader.Fnc2);
                    break;
                case 96 when current != 'C':
                    message.Append(ZplReferenceReader.Fnc3);
                    break;
                default:
                    if (current == 'C') message.Append(value.ToString("00", CultureInfo.InvariantCulture));
                    else if (current == 'A') message.Append((char)(value < 64 ? value + 32 : value - 64));
                    else message.Append((char)(value + 32));
                    break;
            }
        }
        if (shift) f.Problems.Add("^BC: Shift am Ende");
        f.Code128Values = values;
        f.Message = message.ToString();
    }

    // ================= EAN/UPC =================

    /// <summary>Prüfziffer nach GS1 (Gewichte 3/1 von rechts).</summary>
    public static char GtinCheck(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[digits.Length - 1 - i] - '0';
            sum += i % 2 == 0 ? d * 3 : d;
        }
        return (char)('0' + (10 - sum % 10) % 10);
    }

    private static string? Gtin(ZplReferenceField f, string data, int length, string command)
    {
        if (data.Length != length || !data.All(char.IsAsciiDigit))
        {
            f.Problems.Add(command + ": " + length.ToString(CultureInfo.InvariantCulture) + " Ziffern erwartet, nicht „" + data + "“");
            return null;
        }
        return data + GtinCheck(data);
    }

    /// <summary>
    /// <c>^B9</c>: zehn Ziffern (Hersteller und Artikel des UPC-A, Zahlensystem 0); der Drucker unterdrückt die Nullen
    /// nach den Regeln von UPC-E. Nachricht: „0“, sechs Ziffern, Prüfziffer des UPC-A.
    /// </summary>
    private static string? UpcE(ZplReferenceField f, string data)
    {
        if (data.Length != 10 || !data.All(char.IsAsciiDigit))
        {
            f.Problems.Add("^B9: zehn Ziffern erwartet");
            return null;
        }
        string m = data[..5], p = data[5..];
        string? six = null;
        if (m[2..] is "000" or "100" or "200" && p[..2] == "00") six = m[..2] + p[2..] + m[2];
        else if (m[3..] == "00" && p[..3] == "000") six = m[..3] + p[3..] + "3";
        else if (m[4] == '0' && p[..4] == "0000") six = m[..4] + p[4] + "4";
        else if (p[..4] == "0000" && p[4] >= '5') six = m + p[4];
        if (six is null)
        {
            f.Problems.Add("^B9: nicht als UPC-E darstellbar");
            return null;
        }
        return "0" + six + GtinCheck("0" + data);
    }

    // ================= Prüfziffern =================

    private const string Code39Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    private static char Mod43(string data) => Code39Chars[data.Sum(c => Code39Chars.IndexOf(c, StringComparison.Ordinal)) % 43];

    private static char Mod10(string data) => GtinCheck(data);

    /// <summary>Luhn (MSI Modulo 10): jede zweite Ziffer von rechts verdoppelt.</summary>
    private static char Luhn(string digits)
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
        return (char)('0' + (10 - sum % 10) % 10);
    }

    /// <summary>MSI Modulo 11 (Gewichte 2 … 7 von rechts); null, wenn die Prüfziffer 10 wäre.</summary>
    private static string? Msi11(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++) sum += (digits[digits.Length - 1 - i] - '0') * (2 + i % 6);
        int check = (11 - sum % 11) % 11;
        return check == 10 ? null : ((char)('0' + check)).ToString();
    }

    /// <summary>Code 39 Full ASCII (ISO/IEC 16388, Anhang): die Zeichenpaare <c>$ % / +</c> zu ASCII.</summary>
    public static string? Code39FullAscii(string data)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < data.Length; i++)
        {
            char c = data[i];
            if (c is not ('$' or '%' or '/' or '+'))
            {
                sb.Append(c);
                continue;
            }
            if (i + 1 >= data.Length) return null;
            char n = data[++i];
            char? r = (c, n) switch
            {
                ('$', >= 'A' and <= 'Z') => (char)(n - 'A' + 1),
                ('+', >= 'A' and <= 'Z') => (char)(n - 'A' + 'a'),
                ('/', >= 'A' and <= 'O') => (char)(n - 'A' + '!'),
                ('/', 'Z') => ':',
                ('%', >= 'A' and <= 'E') => (char)(n - 'A' + 0x1B),
                ('%', >= 'F' and <= 'J') => (char)(n - 'F' + ';'),
                ('%', >= 'K' and <= 'O') => (char)(n - 'K' + '['),
                ('%', >= 'P' and <= 'T') => (char)(n - 'P' + '{'),
                ('%', 'U') => '\0',
                ('%', 'V') => '@',
                ('%', 'W') => '`',
                ('%', >= 'X' and <= 'Z') => '\u007F',
                _ => null,
            };
            if (r is null) return null;
            sb.Append(r.Value);
        }
        return sb.ToString();
    }

    // ================= 2D =================

    /// <summary><c>^BQ</c>: Felddaten „Fehlerkorrektur, Eingabemodus, Komma, Daten“; nur der automatische Modus A.</summary>
    private static void Qr(ZplReferenceField f, string data)
    {
        if (data.Length < 3 || data[0] is not ('H' or 'Q' or 'M' or 'L') || data[1] != 'A' || data[2] != ',')
        {
            f.Problems.Add("^BQ: Felddaten nicht „<H|Q|M|L>A,…“");
            f.Message = data;
            return;
        }
        f.Message = data[3..];
    }

    /// <summary>
    /// <c>^BX</c> (ECC 200): mit dem Escape-Zeichen g (Standard „~“) ist g1 FNC1, gX ein Steuerzeichen (X = @ … _),
    /// gdNNN das ASCII-Zeichen NNN; alles andere ist hier ein Problem.
    /// </summary>
    private static void DataMatrix(ZplReferenceField f, string data)
    {
        var p = f.BarcodeParameters;
        if (Param(p, 2, "0") != "200") f.Problems.Add("^BX: nur ECC 200");
        char escape = p.Length > 6 && p[6].Length > 0 ? p[6][0] : '~';
        var sb = new StringBuilder();
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] != escape)
            {
                sb.Append(data[i]);
                continue;
            }
            if (i + 1 >= data.Length)
            {
                f.Problems.Add("^BX: Escape am Ende");
                break;
            }
            char n = data[++i];
            if (n == '1') sb.Append(ZplReferenceReader.Fnc1);
            else if (n == 'd' && i + 3 < data.Length && data.Substring(i + 1, 3).All(char.IsAsciiDigit))
            {
                sb.Append((char)int.Parse(data.Substring(i + 1, 3), CultureInfo.InvariantCulture));
                i += 3;
            }
            else if (n is >= '@' and <= '_') sb.Append((char)(n - 64));
            else f.Problems.Add("^BX: unbekannte Escape-Folge " + escape + n);
        }
        f.Message = sb.ToString();
    }

    /// <summary>
    /// <c>^BD</c> Modus 2/3 (Referenz: „The hpm syntax must match exactly“): Modus 2 aaabbbcccccdddd (Klasse, Land,
    /// neun Ziffern), Modus 3 aaabbbcccccc (sechs Zeichen A–Z, 0–9, aufgefüllt mit Leerzeichen); danach die übrige
    /// Nachricht. Ein Leser meldet nach ISO/IEC 16023 Kopf „[)&gt;RS01GSyy“ (falls vorhanden), Postleitzahl GS Land GS
    /// Klasse GS und den Rest.
    /// </summary>
    private static void MaxiCode(ZplReferenceField f, string data, int mode)
    {
        if (mode is not (2 or 3))
        {
            f.Message = data;
            return;
        }
        int postalLength = mode == 2 ? 9 : 6;
        if (data.Length < 6 + postalLength)
        {
            f.Problems.Add("^BD: hpm zu kurz");
            return;
        }
        string service = data[..3], country = data[3..6], postal = data[6..(6 + postalLength)], rest = data[(6 + postalLength)..];
        bool ok = service.All(char.IsAsciiDigit) && country.All(char.IsAsciiDigit)
            && (mode == 2 ? postal.All(char.IsAsciiDigit) : postal.TrimEnd(' ').All(c => char.IsAsciiDigit(c) || c is >= 'A' and <= 'Z') && postal.TrimEnd(' ').Length > 0);
        if (!ok) f.Problems.Add("^BD: hpm passt nicht zu Modus " + mode.ToString(CultureInfo.InvariantCulture) + ": „" + data[..Math.Min(data.Length, 6 + postalLength)] + "“");
        const string header = "[)>\u001E01\u001D";
        string head = "";
        if (rest.StartsWith(header, StringComparison.Ordinal) && rest.Length >= header.Length + 2)
        {
            head = rest[..(header.Length + 2)];
            rest = rest[(header.Length + 2)..];
        }
        f.Message = head + postal + Gs + country + Gs + service + Gs + rest;
    }
}
