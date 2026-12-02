// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>
/// Code 128 nach ISO/IEC 15417 auf Ebene der Symbolzeichen: Muster der 107 Zeichen, Prüfzeichen Modulo 103, feste
/// Codesätze A/B/C, manuelle Kodierung mit Umschaltzeichen und das Zurückrechnen der Zeichen aus einer Modulfolge
/// (damit der Druckerbefehl <c>^BC</c> genau dieselben Codesätze erhält wie die Vorschau).
/// </summary>
internal static class Code128
{
    /// <summary>Wert des Zeichens Code C (99).</summary>
    public const int CodeC = 99;
    /// <summary>Wert des Zeichens Code B bzw. FNC4 im Codesatz B (100).</summary>
    public const int CodeB = 100;
    /// <summary>Wert des Zeichens Code A bzw. FNC4 im Codesatz A (101).</summary>
    public const int CodeA = 101;
    /// <summary>Wert von FNC1 (102).</summary>
    public const int Fnc1 = 102;
    /// <summary>Wert von FNC2 (97, Codesätze A und B).</summary>
    public const int Fnc2 = 97;
    /// <summary>Wert von FNC3 (96, Codesätze A und B).</summary>
    public const int Fnc3 = 96;
    /// <summary>Wert von Shift (98, Codesätze A und B).</summary>
    public const int Shift = 98;
    /// <summary>Startzeichen A (103).</summary>
    public const int StartA = 103;
    /// <summary>Startzeichen B (104).</summary>
    public const int StartB = 104;
    /// <summary>Startzeichen C (105).</summary>
    public const int StartC = 105;
    /// <summary>Stoppzeichen (106).</summary>
    public const int Stop = 106;

    /// <summary>Höchstzahl der Symbolzeichen vor Prüf- und Stoppzeichen (wie die Bibliothek: Start und Daten).</summary>
    public const int MaxSymbols = 102;

    /// <summary>
    /// Breiten der Elemente je Zeichen 0 … 106 (Strich, Lücke, Strich …) in Modulen; das Stoppzeichen hat sieben Elemente
    /// (mit dem Abschlussstrich). Jedes Zeichen ist 11 Module breit, das Stoppzeichen 13.
    /// </summary>
    private static readonly string[] s_patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    private static readonly Dictionary<string, int> s_byPattern = BuildIndex();

    private static Dictionary<string, int> BuildIndex()
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < s_patterns.Length; i++) index[s_patterns[i]] = i;
        return index;
    }

    /// <summary>Prüfzeichen: Startwert plus Summe aus Position × Wert, Modulo 103.</summary>
    public static int CheckValue(IReadOnlyList<int> symbols)
    {
        long sum = symbols[0];
        for (int i = 1; i < symbols.Count; i++) sum += (long)i * symbols[i];
        return (int)(sum % 103);
    }

    /// <summary>Module (true = Strich) zu Start- und Datenzeichen; Prüf- und Stoppzeichen werden angehängt.</summary>
    public static bool[] Modules(IReadOnlyList<int> symbols)
    {
        var all = new List<int>(symbols) { CheckValue(symbols), Stop };
        var modules = new List<bool>(all.Count * 11 + 2);
        foreach (int value in all)
        {
            string pattern = s_patterns[value];
            for (int e = 0; e < pattern.Length; e++)
                for (int m = 0; m < pattern[e] - '0'; m++) modules.Add(e % 2 == 0);
        }
        return [.. modules];
    }

    /// <summary>
    /// Die Zeichen (Start und Daten, ohne Prüf- und Stoppzeichen) einer Modulfolge; null, wenn sie kein gültiges Code 128 ist.
    /// </summary>
    public static int[]? Decode(bool[] modules)
    {
        var runs = new List<int>();
        int run = 1;
        for (int i = 1; i <= modules.Length; i++)
        {
            if (i < modules.Length && modules[i] == modules[i - 1]) run++;
            else
            {
                runs.Add(run);
                run = 1;
            }
        }
        if (modules.Length == 0 || !modules[0] || (runs.Count - 7) % 6 != 0 || runs.Count < 7 + 12) return null;
        var values = new List<int>();
        for (int i = 0; i < runs.Count - 7; i += 6)
        {
            var sb = new StringBuilder(6);
            for (int e = 0; e < 6; e++)
            {
                if (runs[i + e] is < 1 or > 4) return null;
                sb.Append((char)('0' + runs[i + e]));
            }
            if (!s_byPattern.TryGetValue(sb.ToString(), out int value)) return null;
            values.Add(value);
        }
        var stop = new StringBuilder(7);
        for (int e = runs.Count - 7; e < runs.Count; e++) stop.Append((char)('0' + Math.Min(runs[e], 9)));
        if (stop.ToString() != s_patterns[Stop] && !(stop.ToString().StartsWith("233111", StringComparison.Ordinal))) return null;
        // Der letzte gelesene Wert ist das Prüfzeichen
        if (values.Count < 2) return null;
        var data = values.Take(values.Count - 1).ToArray();
        if (data[0] is < StartA or > StartC || CheckValue(data) != values[^1]) return null;
        return data;
    }

    /// <summary>Ergebnis einer Kodierung: die Zeichen (Start und Daten) oder ein übersetzter Fehler.</summary>
    public readonly record struct Symbols(int[]? Values, string? Error)
    {
        public static Symbols Fail(string error) => new(null, error);
    }

    /// <summary>
    /// Fester Codesatz: A (Großbuchstaben, Ziffern, Satz- und Steuerzeichen U+0000 … U+005F), B (U+0020 … U+007F) oder C
    /// (Ziffernpaare). Andere Zeichen sind ein Fehler, ebenso eine ungerade Zahl von Ziffern bei C.
    /// </summary>
    public static Symbols EncodeFixed(char set, string content)
    {
        var values = new List<int> { set switch { 'A' => StartA, 'B' => StartB, _ => StartC } };
        if (set == 'C')
        {
            // FNC1 zwischen den Ziffernpaaren; die Ziffern zwischen zwei FNC1 müssen paarweise aufgehen
            foreach (char c in content)
                if (c is < '0' or > '9' && c != Data.SpecialCharacters.Fnc1) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128C_Digits, Show(c)));
            foreach (string digits in content.Split(Data.SpecialCharacters.Fnc1))
                if (digits.Length % 2 != 0) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128C_Even, digits.Length));
            for (int i = 0; i < content.Length;)
            {
                if (content[i] == Data.SpecialCharacters.Fnc1)
                {
                    values.Add(Fnc1);
                    i++;
                    continue;
                }
                values.Add((content[i] - '0') * 10 + content[i + 1] - '0');
                i += 2;
            }
        }
        else
        {
            foreach (char c in content)
            {
                if (IsFunction(c))
                {
                    values.Add(Number(c) switch { 1 => Fnc1, 2 => Fnc2, 3 => Fnc3, _ => set == 'A' ? CodeA : CodeB });
                    continue;
                }
                int? value = set == 'A' ? ValueA(c) : ValueB(c);
                if (value is null) return Symbols.Fail(Format(set == 'A' ? BarcodeStrings.Barcode_Code128A_Character : BarcodeStrings.Barcode_Code128B_Character, Show(c)));
                values.Add(value.Value);
            }
        }
        return Capacity(values);
    }

    /// <summary>
    /// Manuelle Kodierung mit den Umschaltfolgen von ZPL <c>^BC</c> (Modus N, öffentliche ZPL-Referenz, Tabelle der
    /// Invocation Codes): <c>&gt;9</c>/<c>&gt;:</c>/<c>&gt;;</c> Start A/B/C (nur am Anfang; ohne Start gilt B),
    /// <c>&gt;5</c> Code C, <c>&gt;6</c> Code B (in A und C) bzw. FNC4 (in B), <c>&gt;7</c> Code A (in B und C) bzw.
    /// FNC4 (in A), <c>&gt;8</c> FNC1, <c>&gt;3</c> FNC2, <c>&gt;2</c> FNC3, <c>&gt;4</c> Shift, <c>&gt;0</c> Wert 30
    /// („&gt;“), <c>&gt;&lt;</c> Wert 62 („^“), <c>&gt;=</c> Wert 94 („~“ in B), <c>&gt;1</c> Wert 95 (DEL in B).
    /// In den Codesätzen A und C sind die Daten Ziffernpaare (A: der Symbolwert 00 … 95, z. B. 33 = „A“), in B die
    /// Zeichen selbst; das eine Zeichen nach Shift gilt im anderen Codesatz.
    /// </summary>
    public static Symbols EncodeManual(string content)
    {
        var values = new List<int>();
        char set = 'B';
        int i = 0;
        if (content.Length >= 2 && content[0] == '>' && content[1] is '9' or ':' or ';')
        {
            set = content[1] == '9' ? 'A' : content[1] == ':' ? 'B' : 'C';
            values.Add(set == 'A' ? StartA : set == 'B' ? StartB : StartC);
            i = 2;
        }
        else values.Add(StartB);

        bool shifted = false;
        while (i < content.Length)
        {
            char c = content[i];
            char current = shifted ? (set == 'A' ? 'B' : 'A') : set;
            if (c == '>')
            {
                if (i + 1 >= content.Length) return Symbols.Fail(BarcodeStrings.Barcode_Code128Manual_Incomplete);
                char code = content[i + 1];
                i += 2;
                string sequence = ">" + code;
                switch (code)
                {
                    case '5':
                        if (set == 'C' || shifted) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, sequence));
                        values.Add(CodeC);
                        set = 'C';
                        break;
                    case '6':
                        if (shifted) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, sequence));
                        // In B ist 100 FNC4, sonst der Wechsel nach B
                        values.Add(CodeB);
                        set = 'B';
                        break;
                    case '7':
                        if (shifted) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, sequence));
                        // In A ist 101 FNC4, sonst der Wechsel nach A
                        values.Add(CodeA);
                        set = 'A';
                        break;
                    case '8':
                        if (shifted) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, sequence));
                        values.Add(Fnc1);
                        break;
                    case '3':
                    case '2':
                    case '4':
                        if (set == 'C' || shifted) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, sequence));
                        values.Add(code == '3' ? Fnc2 : code == '2' ? Fnc3 : Shift);
                        if (code == '4')
                        {
                            shifted = true;
                            continue;
                        }
                        break;
                    case '0' or '<' or '=' or '1':
                        // Zeichen, die in den Felddaten von ZPL nicht direkt stehen können (gleicher Wert in A und B)
                        if (set == 'C' && !shifted) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, sequence));
                        values.Add(code switch { '0' => 30, '<' => 62, '=' => 94, _ => 95 });
                        break;
                    default:
                        return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, sequence));
                }
                shifted = false;
                continue;
            }
            if (IsFunction(c))
            {
                // Funktionszeichen im Inhalt wie >8 (FNC1), >3 (FNC2), >2 (FNC3) und FNC4 (>7 in A, >6 in B)
                int fnc = Number(c);
                if (current == 'C' && fnc != 1) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_Invalid, "FNC" + fnc.ToString(CultureInfo.InvariantCulture)));
                values.Add(fnc switch { 1 => Fnc1, 2 => Fnc2, 3 => Fnc3, _ => current == 'A' ? CodeA : CodeB });
                shifted = false;
                i++;
                continue;
            }
            if (current is 'C' or 'A')
            {
                // Ziffernpaare: C 00 … 99, A der Symbolwert 00 … 95 (96 … 102 nur als Umschaltfolge)
                if (i + 1 >= content.Length || !char.IsAsciiDigit(c) || !char.IsAsciiDigit(content[i + 1]))
                {
                    char wrong = i + 1 < content.Length && char.IsAsciiDigit(c) ? content[i + 1] : c;
                    return Symbols.Fail(current == 'C'
                        ? Format(BarcodeStrings.Barcode_Code128C_Digits, Show(wrong))
                        : Format(BarcodeStrings.Barcode_Code128Manual_PairsA, Show(wrong)));
                }
                int pair = (c - '0') * 10 + content[i + 1] - '0';
                if (current == 'A' && pair > 95) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128Manual_PairsA, content.Substring(i, 2)));
                values.Add(pair);
                i += 2;
                shifted = false;
                continue;
            }
            int? value = ValueB(c);
            if (value is null) return Symbols.Fail(Format(BarcodeStrings.Barcode_Code128B_Character, Show(c)));
            values.Add(value.Value);
            shifted = false;
            i++;
        }
        if (shifted) return Symbols.Fail(BarcodeStrings.Barcode_Code128Manual_Incomplete);
        return Capacity(values);
    }

    /// <summary>
    /// Automatische Kodierung mit Funktionszeichen (FNC1 … FNC4 als <see cref="Data.SpecialCharacters.Fnc1"/> …) nach den
    /// Regeln von ISO/IEC 15417 Anhang E: Start C bei mindestens vier Ziffern am Anfang, sonst A, wenn ein Steuerzeichen
    /// vor dem ersten Kleinbuchstaben kommt, sonst B; mitten im Text nach C ab sechs Ziffern (vier am Ende), bei ungerader
    /// Zahl nach der ersten Ziffer; ein einzelnes Zeichen des anderen Codesatzes mit Shift. FNC1 gilt in allen Codesätzen,
    /// FNC2 … FNC4 nur in A und B.
    /// </summary>
    public static Symbols EncodeAuto(string content)
    {
        foreach (char c in content)
            if (!IsFunction(c) && c > '\u007F') return Symbols.Fail(Format(DesignerStrings.Barcode_AsciiOnly, Show(c)));
        var values = new List<int>();
        char set;
        if (DigitRun(content, 0) >= 4 || (content.Length > 0 && content[0] == Data.SpecialCharacters.Fnc1 && DigitRun(content, 1) >= 4))
        {
            set = 'C';
            values.Add(StartC);
        }
        else
        {
            set = PreferA(content, 0) ? 'A' : 'B';
            values.Add(set == 'A' ? StartA : StartB);
        }
        int i = 0;
        while (i < content.Length)
        {
            char c = content[i];
            if (set == 'C')
            {
                if (c == Data.SpecialCharacters.Fnc1)
                {
                    values.Add(Fnc1);
                    i++;
                    continue;
                }
                if (DigitRun(content, i) >= 2)
                {
                    values.Add((c - '0') * 10 + content[i + 1] - '0');
                    i += 2;
                    continue;
                }
                set = PreferA(content, i) ? 'A' : 'B';
                values.Add(set == 'A' ? CodeA : CodeB);
                continue;
            }
            int run = DigitRun(content, i);
            if (run >= 6 || (run >= 4 && i + run == content.Length))
            {
                if (run % 2 == 1)
                {
                    values.Add(c - ' ');
                    i++;
                }
                values.Add(CodeC);
                set = 'C';
                continue;
            }
            if (IsFunction(c))
            {
                values.Add(Number(c) switch { 1 => Fnc1, 2 => Fnc2, 3 => Fnc3, _ => set == 'A' ? CodeA : CodeB });
                i++;
                continue;
            }
            int? value = set == 'A' ? ValueA(c) : ValueB(c);
            if (value is not null)
            {
                values.Add(value.Value);
                i++;
                continue;
            }
            // Zeichen nur im anderen Codesatz: ein einzelnes mit Shift, sonst umschalten
            char other = set == 'A' ? 'B' : 'A';
            bool single = i + 1 >= content.Length || IsFunction(content[i + 1])
                || (set == 'A' ? ValueA(content[i + 1]) : ValueB(content[i + 1])) is not null;
            if (single)
            {
                values.Add(Shift);
                values.Add((other == 'A' ? ValueA(c) : ValueB(c))!.Value);
                i++;
                continue;
            }
            values.Add(other == 'A' ? CodeA : CodeB);
            set = other;
        }
        return Capacity(values);
    }

    private static bool IsFunction(char c) => Data.SpecialCharacters.IsFunctionCharacter(c);

    private static int Number(char c) => c - Data.SpecialCharacters.Fnc1 + 1;

    /// <summary>Zahl der Ziffern ab <paramref name="start"/>.</summary>
    private static int DigitRun(string content, int start)
    {
        int n = 0;
        while (start + n < content.Length && char.IsAsciiDigit(content[start + n])) n++;
        return n;
    }

    /// <summary>Codesatz A, wenn ab <paramref name="start"/> ein Steuerzeichen vor dem ersten Kleinbuchstaben kommt.</summary>
    private static bool PreferA(string content, int start)
    {
        for (int i = start; i < content.Length; i++)
        {
            char c = content[i];
            if (c < ' ') return true;
            if (c is >= '`' and <= '\u007F') return false;
        }
        return false;
    }

    /// <summary>Wert eines Zeichens im Codesatz A, sonst null.</summary>
    public static int? ValueA(char c) => c switch
    {
        >= ' ' and <= '_' => c - ' ',
        < ' ' => c + 64,
        _ => null,
    };

    /// <summary>Wert eines Zeichens im Codesatz B, sonst null.</summary>
    public static int? ValueB(char c) => c is >= ' ' and <= '\u007F' ? c - ' ' : null;

    /// <summary>
    /// Text der Daten für <c>^BC</c> im Modus N (ohne Modus, mit Umschaltfolgen) zu den Zeichen der Vorschau, nach der
    /// öffentlichen ZPL-Referenz: in den Codesätzen A und C je Zeichen ein Ziffernpaar (A: der Symbolwert, auch für das
    /// eine Zeichen nach Shift), in B das Zeichen selbst, außer „&gt;“ (<c>&gt;0</c>), „^“ (<c>&gt;&lt;</c>), „~“
    /// (<c>&gt;=</c>) und DEL (<c>&gt;1</c>); Funktions- und Umschaltzeichen als <c>&gt;2</c> … <c>&gt;8</c>.
    /// Umkehrung von <see cref="EncodeManual"/>. Null, wenn sich die Zeichen so nicht schreiben lassen.
    /// </summary>
    public static string? ZplData(IReadOnlyList<int> symbols)
    {
        if (symbols.Count == 0) return null;
        var sb = new StringBuilder(symbols.Count * 2);
        char set = symbols[0] switch { StartA => 'A', StartB => 'B', StartC => 'C', _ => '?' };
        if (set == '?') return null;
        sb.Append(set switch { 'A' => ">9", 'B' => ">:", _ => ">;" });
        bool shifted = false;
        for (int i = 1; i < symbols.Count; i++)
        {
            int v = symbols[i];
            if (v is < 0 or > Fnc1) return null;
            char current = shifted ? (set == 'A' ? 'B' : 'A') : set;
            bool wasShifted = shifted;
            shifted = false;
            if (current == 'C')
            {
                switch (v)
                {
                    case < 100:
                        sb.Append(v.ToString("00", CultureInfo.InvariantCulture));
                        break;
                    case CodeB:
                        sb.Append(">6");
                        set = 'B';
                        break;
                    case CodeA:
                        sb.Append(">7");
                        set = 'A';
                        break;
                    default:
                        sb.Append(">8");
                        break;
                }
                continue;
            }
            switch (v)
            {
                case Fnc3:
                    sb.Append(">2");
                    break;
                case Fnc2:
                    sb.Append(">3");
                    break;
                case Shift:
                    if (wasShifted) return null;
                    sb.Append(">4");
                    shifted = true;
                    break;
                case CodeC:
                    if (wasShifted) return null;
                    sb.Append(">5");
                    set = 'C';
                    break;
                case CodeB:
                    // In A wechselt 100 nach B, in B ist es FNC4 (beides >6)
                    if (wasShifted) return null;
                    sb.Append(">6");
                    set = 'B';
                    break;
                case CodeA:
                    // In B wechselt 101 nach A, in A ist es FNC4 (beides >7)
                    if (wasShifted) return null;
                    sb.Append(">7");
                    set = 'A';
                    break;
                case Fnc1:
                    sb.Append(">8");
                    break;
                default:
                    if (current == 'A')
                    {
                        // Codesatz A: der Symbolwert als Ziffernpaar (33 = „A“, 73 = Tabulator)
                        sb.Append(v.ToString("00", CultureInfo.InvariantCulture));
                        break;
                    }
                    sb.Append(v switch
                    {
                        30 => ">0",
                        62 => "><",
                        94 => ">=",
                        95 => ">1",
                        _ => ((char)(v + 32)).ToString(),
                    });
                    break;
            }
        }
        // Shift ohne folgendes Zeichen
        return shifted ? null : sb.ToString();
    }

    private static Symbols Capacity(List<int> values)
    {
        if (values.Count < 2) return Symbols.Fail(DesignerStrings.Barcode_Empty);
        if (values.Count > MaxSymbols) return Symbols.Fail(DesignerStrings.Barcode_TooLongCapacity);
        return new Symbols([.. values], null);
    }

    /// <summary>Ein Zeichen für die Meldung; Steuerzeichen als U+XXXX.</summary>
    internal static string Show(char c) =>
        char.IsControl(c) || char.IsWhiteSpace(c) || char.IsSurrogate(c)
            ? "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture)
            : c.ToString();

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
