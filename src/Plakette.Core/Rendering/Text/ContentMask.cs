// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Rendering;

/// <summary>
/// Inhaltsmaske (Kapitel 14 OB-194 … OB-196, DA-105 … DA-108, UI-315): Jedes Maskenzeichen der Maske wird der Reihe nach
/// durch das nächste Schriftzeichen der Daten ersetzt, alle anderen Zeichen der Maske erscheinen so, wie sie dastehen –
/// Daten „AD951“ mit Maske „**C - **/*/“ ergeben „ADC - 95/1/“. Zeilenumbrüche der Daten gehen durch, ohne ein
/// Maskenzeichen zu verbrauchen. Gehen die Daten zu Ende, endet die Ausgabe nach dem letzten Datenzeichen (fester Text
/// davor erscheint nur vor einem Datenzeichen oder wenn die Daten die Maske ganz füllen); bleiben
/// Daten übrig, werden sie angehängt (nichts geht verloren). Für Text und – über denselben Aufruf – für Barcodes;
/// <see cref="ApplyRules"/> prüft vorher erlaubte Zeichen und Längen (<see cref="ContentRules"/>, DA-105 … DA-108, DA-575).
/// </summary>
public static class ContentMask
{
    /// <summary>Wendet die Maske aus <paramref name="rules"/> auf <paramref name="data"/> an; ohne Maske unverändert.</summary>
    public static string Apply(ContentRules? rules, string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (rules?.Mask is not { Length: > 0 } mask) return data;
        string maskCharacter = string.IsNullOrEmpty(rules.MaskCharacter) ? "*" : rules.MaskCharacter;
        return Apply(mask, maskCharacter, data);
    }

    /// <summary>Wendet <paramref name="mask"/> mit dem Maskenzeichen <paramref name="maskCharacter"/> auf <paramref name="data"/> an.</summary>
    public static string Apply(string mask, string maskCharacter, string data)
    {
        ArgumentNullException.ThrowIfNull(mask);
        ArgumentNullException.ThrowIfNull(data);
        var placeholder = FirstElement(string.IsNullOrEmpty(maskCharacter) ? "*" : maskCharacter);
        var source = Elements(data);
        int next = 0;
        var sb = new StringBuilder(mask.Length + data.Length);
        // Fester Text der Maske wartet auf das nächste Datenzeichen: Reichen die Daten nicht, fehlt er
        // („(####) ###-###“ mit 0721123 → „(0721) 123“, wie bei B6 und B8)
        var pending = new StringBuilder();
        bool filled = true;
        var maskElements = StringInfo.GetTextElementEnumerator(mask);
        while (maskElements.MoveNext())
        {
            string element = maskElements.GetTextElement();
            if (element != placeholder)
            {
                pending.Append(element);
                continue;
            }
            // Zeilenumbrüche der Daten übernehmen, ohne ein Maskenzeichen zu verbrauchen
            while (next < source.Count && source[next] is "\n" or "\r\n" or "\r") sb.Append(source[next++]);
            if (next >= source.Count)
            {
                filled = false;
                break;
            }
            sb.Append(pending).Append(source[next++]);
            pending.Clear();
        }
        if (filled) sb.Append(pending);
        while (next < source.Count) sb.Append(source[next++]);
        return sb.ToString();
    }

    /// <summary>
    /// Prüft und maskiert den Inhalt eines Objekts nach seinen Regeln; Fehler in der Sprache der Oberfläche oder null.
    /// Ohne Regeln bleibt der Inhalt.
    /// </summary>
    public static string ApplyRules(ContentRules? rules, string content, out string? error)
    {
        ArgumentNullException.ThrowIfNull(content);
        error = null;
        if (rules is null) return content;
        if (Disallowed(rules, content) is { } bad)
        {
            error = string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Rules_Character, Code128.Show(bad));
            return content;
        }
        int length = content.Length;
        if (rules.FixedLength && rules.MaxLength is { } fixedLength && length != fixedLength)
        {
            error = string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Rules_FixedLength, fixedLength, length);
            return content;
        }
        if (rules.MinLength is { } min && length < min)
        {
            error = string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Rules_MinLength, min, length);
            return content;
        }
        if (rules.MaxLength is { } max && length > max)
        {
            error = string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Rules_MaxLength, max, length);
            return content;
        }
        if (string.IsNullOrEmpty(rules.Mask)) return content;
        return Apply(rules, content);
    }

    /// <summary>Das erste Zeichen, das die Regel nicht erlaubt, sonst null.</summary>
    internal static char? Disallowed(ContentRules rules, string content)
    {
        foreach (char c in content)
        {
            bool ok = rules.Allowed switch
            {
                AllowedCharacters.Digits => char.IsAsciiDigit(c),
                AllowedCharacters.Alphanumeric => char.IsAsciiDigit(c) || char.IsLetter(c),
                AllowedCharacters.Letters => char.IsAsciiLetter(c),
                AllowedCharacters.Ascii7 => c <= '\u007F',
                AllowedCharacters.Hexadecimal => char.IsAsciiHexDigit(c),
                AllowedCharacters.DigitsAndUppercase => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c),
                AllowedCharacters.Custom => (rules.CustomCharacters ?? "").Contains(c, StringComparison.Ordinal),
                AllowedCharacters.Code39 => BarcodeRules.Code39Charset.Contains(c, StringComparison.Ordinal),
                AllowedCharacters.Code128A => Code128.ValueA(c) is not null,
                AllowedCharacters.Code128B => Code128.ValueB(c) is not null,
                AllowedCharacters.Code128C or AllowedCharacters.Interleaved2of5 => char.IsAsciiDigit(c),
                AllowedCharacters.Code128 => c <= '\u007F',
                AllowedCharacters.Codabar => "0123456789-$:/.+ABCD".Contains(c, StringComparison.Ordinal),
                AllowedCharacters.NumericField => char.IsAsciiDigit(c) || c == '-',
                AllowedCharacters.Smart => c is >= '\u0001' and <= 'ÿ',
                _ => true,
            };
            if (!ok) return c;
        }
        return null;
    }

    private static List<string> Elements(string text)
    {
        var list = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) list.Add(e.GetTextElement());
        return list;
    }

    private static string FirstElement(string text)
    {
        var e = StringInfo.GetTextElementEnumerator(text);
        return e.MoveNext() ? e.GetTextElement() : "*";
    }
}
