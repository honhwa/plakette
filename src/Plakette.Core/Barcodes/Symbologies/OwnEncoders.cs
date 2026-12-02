// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Ein Strich eines Post-Barcodes (Höhen in Spuren: oben, Mitte, unten).</summary>
internal enum PostalBar : byte
{
    /// <summary>Nur die mittlere Spur (Tracker; bei POSTNET/PLANET der halbe Strich).</summary>
    Tracker,
    /// <summary>Mitte und oben (Oberlänge).</summary>
    Ascender,
    /// <summary>Mitte und unten (Unterlänge).</summary>
    Descender,
    /// <summary>Ganze Höhe.</summary>
    Full,
}

/// <summary>
/// Eigene Kodierer für Typen, die zxing-cpp nicht erzeugt, nach öffentlichen Beschreibungen: MSI (Modified Plessey),
/// Plessey, Pharmacode (Laetus, einspurig), POSTNET/PLANET (USPS), RM4SCC (Royal Mail) und KIX (PostNL).
/// Strichcodes kommen als Module mit schmal = 1 und breit = 2 bzw. 3 Modulen; die Darstellung wertet sie mit dem
/// Verhältnis aus (<c>ratio</c>).
/// </summary>
internal static class OwnEncoders
{
    /// <summary>Ergebnis: Module bzw. Striche, Klarschrift und Daten, oder ein übersetzter Fehler.</summary>
    public sealed record Linear(bool[]? Modules, PostalBar[]? Bars, string? Text, string? Error)
    {
        public static Linear Fail(string error) => new(null, null, null, error);
    }

    // ---------------- MSI ----------------

    /// <summary>
    /// MSI: Start „breit, schmal“, je Ziffer vier Bits (höchstes zuerst; 1 = breiter Strich + schmale Lücke, 0 = schmaler
    /// Strich + breite Lücke), Stopp „schmal, breit, schmal“. Prüfziffern: keine, Luhn, zweimal Luhn, Modulo 11, Modulo 11 + Luhn.
    /// </summary>
    public static Linear Msi(string content, string? algorithm, bool checkDigit, bool provided)
    {
        if (Digits(content) is { } error) return Linear.Fail(error);
        if (content.Length == 0) return Linear.Fail(DesignerStrings.Barcode_Empty);
        if (content.Length > 65) return Linear.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_TooLong, 65));
        algorithm ??= CheckDigits.Luhn;
        string data = content;
        if (provided && checkDigit)
        {
            int count = algorithm is CheckDigits.Mod1010 or CheckDigits.Mod1110 ? 2 : 1;
            if (content.Length <= count) return Linear.Fail(DesignerStrings.Barcode_Empty);
            string body = content[..^count];
            string expected = MsiCheck(body, algorithm) ?? "";
            if (expected.Length == 0) return Linear.Fail(BarcodeStrings.Barcode_Msi_Mod11Ten);
            if (!content.EndsWith(expected, StringComparison.Ordinal))
                return Linear.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_CheckDigitWrong, expected, content[^count..]));
        }
        else if (checkDigit)
        {
            var check = MsiCheck(content, algorithm);
            if (check is null) return Linear.Fail(BarcodeStrings.Barcode_Msi_Mod11Ten);
            data = content + check;
        }
        var modules = new List<bool>();
        Append(modules, true, 2);
        Append(modules, false, 1);
        foreach (char c in data)
        {
            int d = c - '0';
            for (int bit = 3; bit >= 0; bit--)
            {
                bool one = ((d >> bit) & 1) == 1;
                Append(modules, true, one ? 2 : 1);
                Append(modules, false, one ? 1 : 2);
            }
        }
        Append(modules, true, 1);
        Append(modules, false, 2);
        Append(modules, true, 1);
        return new Linear([.. modules], null, data, null);
    }

    /// <summary>Prüfziffern von MSI nach Verfahren; null, wenn Modulo 11 den Rest 10 ergibt (nicht kodierbar).</summary>
    public static string? MsiCheck(string digits, string algorithm)
    {
        switch (algorithm)
        {
            case CheckDigits.Mod1010:
            {
                char first = (char)('0' + CheckDigits.LuhnDigit(digits));
                return first.ToString() + (char)('0' + CheckDigits.LuhnDigit(digits + first));
            }
            case CheckDigits.Mod11:
            {
                int m = CheckDigits.Mod11Digit(digits);
                return m == 10 ? null : ((char)('0' + m)).ToString();
            }
            case CheckDigits.Mod1110:
            {
                int m = CheckDigits.Mod11Digit(digits);
                if (m == 10) return null;
                char first = (char)('0' + m);
                return first.ToString() + (char)('0' + CheckDigits.LuhnDigit(digits + first));
            }
            default:
                return ((char)('0' + CheckDigits.LuhnDigit(digits))).ToString();
        }
    }

    // ---------------- Plessey ----------------

    private const string PlesseyStart = "31311331";
    private const string PlesseyStop = "331311313";

    /// <summary>
    /// Plessey: Hex-Ziffern 0–9, A–F; je Ziffer vier Bits, das niedrigste zuerst (0 = schmaler Strich + breite Lücke,
    /// 1 = breiter Strich + schmale Lücke); dahinter acht Prüfbits (CRC), Start- und Stoppmuster. Schmal = 1, breit = 3 Module.
    /// </summary>
    public static Linear Plessey(string content, bool appendCrc)
    {
        if (content.Length == 0) return Linear.Fail(DesignerStrings.Barcode_Empty);
        if (content.Length > 65) return Linear.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_TooLong, 65));
        var bits = new List<bool>();
        foreach (char raw in content)
        {
            char c = char.ToUpperInvariant(raw);
            int value = c is >= '0' and <= '9' ? c - '0' : c is >= 'A' and <= 'F' ? c - 'A' + 10 : -1;
            if (value < 0) return Linear.Fail(string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Plessey_Character, Code128.Show(raw)));
            for (int bit = 0; bit < 4; bit++) bits.Add(((value >> bit) & 1) == 1);
        }
        string text = content.ToUpperInvariant();
        var all = new List<bool>(bits);
        if (appendCrc)
        {
            var crc = CheckDigits.PlesseyCrcBits(bits);
            all.AddRange(crc);
            for (int i = 0; i < 2; i++)
            {
                int v = 0;
                for (int bit = 0; bit < 4; bit++) if (crc[i * 4 + bit]) v |= 1 << bit;
                text += "0123456789ABCDEF"[v];
            }
        }
        var modules = new List<bool>();
        AppendWidths(modules, PlesseyStart, true);
        foreach (bool b in all) AppendWidths(modules, b ? "31" : "13", true);
        AppendWidths(modules, PlesseyStop, true);
        return new Linear([.. modules], null, text, null);
    }

    // ---------------- Pharmacode ----------------

    /// <summary>Kleinster und größter Wert des einspurigen Pharmacodes.</summary>
    public const int PharmacodeMin = 3, PharmacodeMax = 131070;

    /// <summary>
    /// Pharmacode (einspurig): Zahl 3 … 131070; von rechts steht ein schmaler Strich für 2^i, ein breiter für 2^(i+1).
    /// Schmal = 1 Modul, Lücke = 2 Module, breit = 3 Module.
    /// </summary>
    public static Linear Pharmacode(string content)
    {
        if (Digits(content) is { } error) return Linear.Fail(error);
        if (content.Length == 0) return Linear.Fail(DesignerStrings.Barcode_Empty);
        if (content.Length > 6 || !int.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n is < PharmacodeMin or > PharmacodeMax)
            return Linear.Fail(string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Pharmacode_Range, PharmacodeMin, PharmacodeMax));
        var wide = new List<bool>();
        while (n > 0)
        {
            if (n % 2 == 0)
            {
                wide.Insert(0, true);
                n = (n - 2) / 2;
            }
            else
            {
                wide.Insert(0, false);
                n = (n - 1) / 2;
            }
        }
        var modules = new List<bool>();
        for (int i = 0; i < wide.Count; i++)
        {
            if (i > 0) Append(modules, false, 2);
            Append(modules, true, wide[i] ? 3 : 1);
        }
        return new Linear([.. modules], null, content.TrimStart('0'), null);
    }

    /// <summary>Wert eines Pharmacodes aus der Folge schmal/breit (Prüfung im Test).</summary>
    public static int PharmacodeValue(IReadOnlyList<bool> wideBars)
    {
        int value = 0;
        for (int i = 0; i < wideBars.Count; i++)
        {
            int power = wideBars.Count - 1 - i;
            value += wideBars[i] ? 2 << power : 1 << power;
        }
        return value;
    }

    // ---------------- POSTNET / PLANET ----------------

    private static readonly string[] s_postnet = ["11000", "00011", "00101", "00110", "01001", "01010", "01100", "10001", "10010", "10100"];

    /// <summary>
    /// POSTNET (5, 9 oder 11 Ziffern) bzw. PLANET (11 oder 13 Ziffern) mit Prüfziffer (Summe auf ein Vielfaches von 10)
    /// und Rahmenstrichen. POSTNET: je Ziffer zwei ganze und drei halbe Striche; PLANET umgekehrt.
    /// </summary>
    public static Linear PostnetPlanet(string content, bool planet, bool provided)
    {
        if (Digits(content) is { } error) return Linear.Fail(error);
        int[] lengths = planet ? [11, 13] : [5, 9, 11];
        string data = content;
        if (provided)
        {
            if (!lengths.Contains(content.Length - 1)) return Linear.Fail(LengthError(lengths, content.Length - 1));
            data = content[..^1];
            char expected = PostalCheck(data);
            if (content[^1] != expected) return Linear.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_CheckDigitWrong, expected, content[^1]));
        }
        else if (!lengths.Contains(content.Length)) return Linear.Fail(LengthError(lengths, content.Length));
        string full = data + PostalCheck(data);
        var bars = new List<PostalBar> { PostalBar.Full };
        foreach (char c in full)
            foreach (char bit in s_postnet[c - '0'])
                bars.Add((bit == '1') != planet ? PostalBar.Full : PostalBar.Tracker);
        bars.Add(PostalBar.Full);
        return new Linear(null, [.. bars], full, null);
    }

    private static char PostalCheck(string digits)
    {
        int sum = digits.Sum(c => c - '0');
        return (char)('0' + (10 - sum % 10) % 10);
    }

    private static string LengthError(int[] lengths, int actual) => string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Postal_Length,
        string.Join(", ", lengths.Select(l => l.ToString(CultureInfo.CurrentCulture))), actual);

    // ---------------- RM4SCC / KIX ----------------

    /// <summary>Zeichenvorrat von RM4SCC und KIX in der Reihenfolge der 6 × 6-Tafel (Zeile, Spalte).</summary>
    internal const string RoyalCharset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>Welche der vier Striche eines Zeichens die Ober- bzw. Unterlänge tragen, je Wert 1 … 5, 0 (Index = Wert).</summary>
    private static readonly int[][] s_royalPattern =
    [
        [0, 1], // 0: Striche 1 und 2
        [2, 3], // 1: Striche 3 und 4
        [1, 3], // 2: Striche 2 und 4
        [1, 2], // 3: Striche 2 und 3
        [0, 3], // 4: Striche 1 und 4
        [0, 2], // 5: Striche 1 und 3
    ];

    /// <summary>
    /// RM4SCC (mit Start-, Prüf- und Stoppstrich) bzw. KIX (ohne): je Zeichen vier Striche; die Zeile der Tafel bestimmt
    /// die Oberlängen, die Spalte die Unterlängen. Prüfzeichen: Summen der Zeilen- und Spaltenwerte Modulo 6.
    /// </summary>
    public static Linear Royal(string content, bool kix)
    {
        if (content.Length == 0) return Linear.Fail(DesignerStrings.Barcode_Empty);
        if (content.Length > 50) return Linear.Fail(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_TooLong, 50));
        string text = content.ToUpperInvariant();
        int top = 0, bottom = 0;
        var bars = new List<PostalBar>();
        if (!kix) bars.Add(PostalBar.Ascender);
        foreach (char c in text)
        {
            int k = RoyalCharset.IndexOf(c, StringComparison.Ordinal);
            if (k < 0) return Linear.Fail(string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Royal_Character, Code128.Show(c)));
            int row = (k / 6 + 1) % 6, column = (k % 6 + 1) % 6;
            top += row;
            bottom += column;
            AddRoyal(bars, row, column);
        }
        if (!kix)
        {
            int r = top % 6, c = bottom % 6;
            int k = (r + 5) % 6 * 6 + (c + 5) % 6;
            AddRoyal(bars, r, c);
            text += RoyalCharset[k];
            bars.Add(PostalBar.Full);
        }
        return new Linear(null, [.. bars], text, null);
    }

    private static void AddRoyal(List<PostalBar> bars, int row, int column)
    {
        for (int i = 0; i < 4; i++)
        {
            bool up = Array.IndexOf(s_royalPattern[row], i) >= 0, down = Array.IndexOf(s_royalPattern[column], i) >= 0;
            bars.Add(up && down ? PostalBar.Full : up ? PostalBar.Ascender : down ? PostalBar.Descender : PostalBar.Tracker);
        }
    }

    /// <summary>Zeichen aus vier Strichen (Umkehrung von <see cref="Royal"/>, für Prüfungen); null, wenn ungültig.</summary>
    public static char? RoyalCharacter(PostalBar[] four)
    {
        int Value(Func<PostalBar, bool> has)
        {
            var set = new List<int>();
            for (int i = 0; i < 4; i++) if (has(four[i])) set.Add(i);
            for (int v = 0; v < 6; v++) if (set.Count == 2 && s_royalPattern[v][0] == set[0] && s_royalPattern[v][1] == set[1]) return v;
            return -1;
        }
        int row = Value(b => b is PostalBar.Ascender or PostalBar.Full), column = Value(b => b is PostalBar.Descender or PostalBar.Full);
        if (row < 0 || column < 0) return null;
        return RoyalCharset[(row + 5) % 6 * 6 + (column + 5) % 6];
    }

    // ---------------- Hilfen ----------------

    private static void Append(List<bool> modules, bool bar, int count)
    {
        for (int i = 0; i < count; i++) modules.Add(bar);
    }

    private static void AppendWidths(List<bool> modules, string widths, bool startWithBar)
    {
        bool bar = startWithBar;
        foreach (char w in widths)
        {
            Append(modules, bar, w - '0');
            bar = !bar;
        }
    }

    private static string? Digits(string content)
    {
        foreach (char c in content)
            if (c is < '0' or > '9') return string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_DigitsOnly, Code128.Show(c));
        return null;
    }
}
