// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Data;

/// <summary>Ein Eintrag der Sonderzeichen-Liste (Einfügen-Menü an Eingabefeldern).</summary>
/// <param name="Token">Die Schreibweise im Inhalt, z. B. „&lt;CR&gt;“.</param>
/// <param name="Character">Das Zeichen, das daraus wird.</param>
/// <param name="Code">Der Zeichencode (bei FNC1–4 der Code der Schreibweise in alten Vorlagen, 188 … 191).</param>
public sealed record SpecialCharacterInfo(string Token, char Character, int Code);

/// <summary>
/// Sonderzeichen-Syntax in festen Texten (Kapitel 14 DA-611 … DA-625): Steuerzeichen als Kürzel in spitzen Klammern
/// (<c>&lt;CR&gt;</c>, <c>&lt;LF&gt;</c>, <c>&lt;GS&gt;</c> …), Barcode-Funktionszeichen <c>&lt;FNC1&gt;</c> …
/// <c>&lt;FNC4&gt;</c>, ein beliebiges Zeichen per Hexcode <c>&lt;#hh&gt;</c> und <c>&lt;&lt;</c> für ein
/// „&lt;“. Alles andere bleibt, wie es ist (auch ein einzelnes „&lt;“ vor unbekanntem Text).
/// </summary>
/// <remarks>
/// Die Funktionszeichen FNC1–4 sind intern eigene Zeichen aus dem privaten Bereich von Unicode
/// (<see cref="Fnc1"/> …), damit ein echtes „¼“ im Text nie zu FNC1 wird (DA-708). Die Barcode-Kodierung bildet sie an
/// der Druckergrenze ab; <see cref="MapLegacyFnc"/> macht aus den Zeichen ¼ ½ ¾ ¿ (Alt+0188 … 0191, DA-623/624) die
/// Funktionszeichen, wenn ein Barcode das so verlangt. <c>&lt;#BC&gt;</c> ergibt das Zeichen U+00BC, wie jeder Hexcode.
/// </remarks>
public static class SpecialCharacters
{
    /// <summary>Funktionszeichen FNC1 (intern).</summary>
    public const char Fnc1 = '';
    /// <summary>Funktionszeichen FNC2 (intern).</summary>
    public const char Fnc2 = '';
    /// <summary>Funktionszeichen FNC3 (intern).</summary>
    public const char Fnc3 = '';
    /// <summary>Funktionszeichen FNC4 (intern).</summary>
    public const char Fnc4 = '';

    private static readonly string[] s_control =
    [
        "NUL", "SOH", "STX", "ETX", "EOT", "ENQ", "ACK", "BEL", "BS", "HT", "LF", "VT", "FF", "CR", "SO", "SI",
        "DLE", "DC1", "DC2", "DC3", "DC4", "NAK", "SYN", "ETB", "CAN", "EM", "SUB", "ESC", "FS", "GS", "RS", "US",
    ];

    private static readonly Dictionary<string, char> s_byName = CreateNames();

    private static Dictionary<string, char> CreateNames()
    {
        var names = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase);
        // NUL bleibt ohne Kürzel (DA-611 beginnt bei SOH); als <#00> erreichbar
        for (int i = 1; i < s_control.Length; i++) names[s_control[i]] = (char)i;
        names["FNC1"] = Fnc1;
        names["FNC2"] = Fnc2;
        names["FNC3"] = Fnc3;
        names["FNC4"] = Fnc4;
        return names;
    }

    /// <summary>Alle Kürzel für das Einfügen-Menü: Steuerzeichen SOH … US, dann FNC1 … FNC4.</summary>
    public static IReadOnlyList<SpecialCharacterInfo> Catalog { get; } = CreateCatalog();

    private static List<SpecialCharacterInfo> CreateCatalog()
    {
        var list = new List<SpecialCharacterInfo>();
        for (int i = 1; i < s_control.Length; i++) list.Add(new SpecialCharacterInfo("<" + s_control[i] + ">", (char)i, i));
        for (int i = 0; i < 4; i++) list.Add(new SpecialCharacterInfo($"<FNC{i + 1}>", (char)(Fnc1 + i), 188 + i));
        return list;
    }

    /// <summary>Ist das Zeichen ein internes Funktionszeichen FNC1 … FNC4?</summary>
    public static bool IsFunctionCharacter(char c) => c is >= Fnc1 and <= Fnc4;

    /// <summary>
    /// Setzt die Sonderzeichen-Syntax um: <c>&lt;CR&gt;</c> → U+000D, <c>&lt;FNC1&gt;</c> → <see cref="Fnc1"/>,
    /// <c>&lt;#41&gt;</c> → „A“, <c>&lt;&lt;</c> → „&lt;“. Kürzel ohne Groß-/Kleinschreibung; Unbekanntes bleibt.
    /// </summary>
    public static string Decode(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('<', StringComparison.Ordinal) < 0) return text ?? "";
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '<' && TryToken(text, i, out char decoded, out int length))
            {
                sb.Append(decoded);
                i += length;
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    /// <summary>
    /// Für die Anzeige (DA-621): Steuerzeichen als Kürzel, Funktionszeichen als <c>&lt;FNCn&gt;</c>, andere nicht
    /// druckbare Zeichen als <c>&lt;#hh&gt;</c>, ein „&lt;“, das sonst als Kürzel gelesen würde, als <c>&lt;&lt;</c>.
    /// <see cref="Decode"/> macht daraus wieder genau den Text.
    /// </summary>
    /// <param name="text">Der Text.</param>
    /// <param name="keepLineBreaks">Zeilenumbrüche (CR, LF) unverändert lassen (mehrzeilige Felder, DA-622).</param>
    public static string Encode(string? text, bool keepLineBreaks = false)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (keepLineBreaks && c is '\r' or '\n') sb.Append(c);
            else if (c is >= '\u0001' and < ' ') sb.Append('<').Append(s_control[c]).Append('>');
            else if (IsFunctionCharacter(c)) sb.Append("<FNC").Append((char)('1' + (c - Fnc1))).Append('>');
            else if (c is '\0' or '\u007F' || (c is >= '\u0080' and <= '\u009F'))
                sb.Append("<#").Append(((int)c).ToString("X2", CultureInfo.InvariantCulture)).Append('>');
            else if (c == '<' && TryToken(text, i, out _, out _)) sb.Append("<<");
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Text als festen Text schreiben, sodass <see cref="Decode"/> ihn unverändert lässt: nur ein „&lt;“, das ein Kürzel
    /// einleiten würde (oder vor einem weiteren „&lt;“ steht), wird verdoppelt.
    /// </summary>
    public static string EscapeLiteral(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('<', StringComparison.Ordinal) < 0) return text ?? "";
        var sb = new StringBuilder(text.Length + 4);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '<' && (TryToken(text, i, out _, out _) || (i + 1 < text.Length && text[i + 1] == '<'))) sb.Append("<<");
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Die Zeichen ¼ ½ ¾ ¿ (Codes 188 … 191 alter Vorlagen, Alt+0188) als Funktionszeichen FNC1 … FNC4 (DA-624).</summary>
    public static string MapLegacyFnc(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] is >= '¼' and <= '¿') chars[i] = (char)(Fnc1 + (chars[i] - '¼'));
        return new string(chars);
    }

    /// <summary>Ein Kürzel ab <paramref name="start"/> (dort steht „&lt;“)?</summary>
    private static bool TryToken(string text, int start, out char decoded, out int length)
    {
        decoded = '\0';
        length = 0;
        if (start + 1 < text.Length && text[start + 1] == '<')
        {
            decoded = '<';
            length = 2;
            return true;
        }
        int close = text.IndexOf('>', start + 1);
        if (close < 0 || close - start > 6) return false;
        var name = text.AsSpan(start + 1, close - start - 1);
        if (name.Length == 3 && name[0] == '#' && IsHex(name[1]) && IsHex(name[2]))
        {
            decoded = (char)int.Parse(name[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            length = close - start + 1;
            return true;
        }
        if (s_byName.TryGetValue(name.ToString(), out decoded))
        {
            length = close - start + 1;
            return true;
        }
        return false;
    }

    private static bool IsHex(char c) => c is (>= '0' and <= '9') or (>= 'A' and <= 'F') or (>= 'a' and <= 'f');
}
