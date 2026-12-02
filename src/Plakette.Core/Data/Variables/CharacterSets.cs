// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Data;

/// <summary>
/// Die Zeichensätze der erlaubten Zeichen (Kapitel 14 DA-075 … DA-093): welche Zeichen ein Wert enthalten darf und –
/// für Zähler über den Zeichenvorrat – in welcher Reihenfolge gezählt wird (wie ein Kilometerzähler, …09 → …0A bei
/// hexadezimal).
/// </summary>
public static class CharacterSets
{
    private const string DigitChars = "0123456789";
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";

    /// <summary>Erfüllt <paramref name="value"/> den Zeichensatz? Leer ist immer erlaubt.</summary>
    /// <param name="value">Der Wert.</param>
    /// <param name="allowed">Der Zeichensatz.</param>
    /// <param name="custom">Der eigene Zeichenvorrat bei <see cref="AllowedCharacters.Custom"/>.</param>
    public static bool IsValid(string value, AllowedCharacters allowed, string? custom)
    {
        ArgumentNullException.ThrowIfNull(value);
        switch (allowed)
        {
            case AllowedCharacters.Any:
                return true;
            case AllowedCharacters.Alphanumeric:
                return IsAlphanumeric(value);
            case AllowedCharacters.Code128C:
                return value.All(char.IsAsciiDigit) && value.Length % 2 == 0;
            default:
                foreach (char c in value)
                    if (!Contains(allowed, custom, c)) return false;
                return true;
        }
    }

    /// <summary>Gehört das Zeichen zum Zeichensatz (ohne die Längenregel von Code 128 C)?</summary>
    public static bool Contains(AllowedCharacters allowed, string? custom, char c) => allowed switch
    {
        AllowedCharacters.Any => true,
        AllowedCharacters.Digits or AllowedCharacters.Interleaved2of5 or AllowedCharacters.Code128C => char.IsAsciiDigit(c),
        AllowedCharacters.Alphanumeric => char.IsLetter(c) || char.IsAsciiDigit(c),
        AllowedCharacters.Letters => char.IsAsciiLetter(c),
        AllowedCharacters.Ascii7 or AllowedCharacters.Code128 => c <= '\u007F',
        AllowedCharacters.Hexadecimal => char.IsAsciiDigit(c) || c is >= 'A' and <= 'F',
        AllowedCharacters.DigitsAndUppercase => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c),
        AllowedCharacters.Custom => !string.IsNullOrEmpty(custom) && custom.Contains(c, StringComparison.Ordinal),
        AllowedCharacters.Code39 => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c) || "-. $/+%".Contains(c, StringComparison.Ordinal),
        AllowedCharacters.Code128A => c <= '_' || SpecialCharacters.IsFunctionCharacter(c),
        AllowedCharacters.Code128B => (c is >= ' ' and <= '\u007F') || SpecialCharacters.IsFunctionCharacter(c),
        AllowedCharacters.Codabar => char.IsAsciiDigit(c) || "-$:/.+".Contains(c, StringComparison.Ordinal),
        AllowedCharacters.NumericField => char.IsAsciiDigit(c) || c == '-',
        AllowedCharacters.Smart => c is >= '\u0001' and <= 'ÿ',
        _ => false,
    };

    /// <summary>
    /// Der Zeichenvorrat zum Zählen in Zählreihenfolge (das erste Zeichen ist die „Null“); null = der Zeichensatz hat keinen
    /// festen Vorrat (<see cref="AllowedCharacters.Any"/>, <see cref="AllowedCharacters.Alphanumeric"/> mit Unicode).
    /// </summary>
    /// <remarks>
    /// Alphanumerisch zählt über 0–9, A–Z, a–z (DA-077); ein Minus beim numerischen Feld ist ein Vorzeichen, kein Zeichen
    /// des Vorrats. Ein eigener Vorrat behält seine Reihenfolge, doppelte Zeichen zählen einmal.
    /// </remarks>
    public static string? Alphabet(AllowedCharacters allowed, string? custom) => allowed switch
    {
        AllowedCharacters.Digits or AllowedCharacters.Interleaved2of5 or AllowedCharacters.Code128C or AllowedCharacters.NumericField => DigitChars,
        AllowedCharacters.Alphanumeric => DigitChars + Upper + Lower,
        AllowedCharacters.Letters => Upper + Lower,
        AllowedCharacters.Ascii7 or AllowedCharacters.Code128 => Range(0, 127),
        AllowedCharacters.Hexadecimal => DigitChars + "ABCDEF",
        AllowedCharacters.DigitsAndUppercase => DigitChars + Upper,
        AllowedCharacters.Custom => Distinct(custom),
        AllowedCharacters.Code39 => DigitChars + Upper + "-. $/+%",
        AllowedCharacters.Code128A => Range(0, 95),
        AllowedCharacters.Code128B => Range(32, 127),
        AllowedCharacters.Codabar => DigitChars + "-$:/.+",
        AllowedCharacters.Smart => Range(1, 255),
        _ => null,
    };

    private static string Range(int first, int last)
    {
        var sb = new StringBuilder(last - first + 1);
        for (int c = first; c <= last; c++) sb.Append((char)c);
        return sb.ToString();
    }

    private static string? Distinct(string? custom)
    {
        if (string.IsNullOrEmpty(custom)) return null;
        var sb = new StringBuilder();
        foreach (char c in custom)
            if (sb.ToString().IndexOf(c, StringComparison.Ordinal) < 0) sb.Append(c);
        return sb.Length >= 2 ? sb.ToString() : null;
    }

    /// <summary>
    /// Nur Buchstaben (Unicode, nach Normalform C, mit kombinierenden Zeichen hinter einem Buchstaben) und die Ziffern 0–9
    /// (leer erlaubt) – wie Plakette 0.1.
    /// </summary>
    internal static bool IsAlphanumeric(string value)
    {
        string normalized;
        try
        {
            normalized = value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return false; // ungültige UTF-16-Folge (einzelnes Ersatzzeichen)
        }
        bool afterLetter = false;
        foreach (var rune in normalized.EnumerateRunes())
        {
            if (Rune.IsLetter(rune))
            {
                afterLetter = true;
                continue;
            }
            if (rune.Value is >= '0' and <= '9')
            {
                afterLetter = false;
                continue;
            }
            var category = Rune.GetUnicodeCategory(rune);
            bool isMark = category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
            if (!isMark || !afterLetter) return false;
        }
        return true;
    }

    /// <summary>
    /// Länge in Zeichen: Unicode-Skalarwerte nach Normalform C, also zählt ein Emoji oder ein Zeichen außerhalb der
    /// Basisebene als eines, „u + kombinierendes Trema“ wie „ü“ als eines (wie Plakette 0.1).
    /// </summary>
    public static int Length(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string normalized;
        try
        {
            normalized = value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            normalized = value; // ungültige UTF-16-Folge: jedes einzelne Ersatzzeichen zählt als ein Zeichen
        }
        int count = 0;
        foreach (var _ in normalized.EnumerateRunes()) count++;
        return count;
    }
}
