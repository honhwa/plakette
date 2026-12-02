// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>
/// Die gemeinsamen Regeln aller Variablen (Kapitel 14 DA-013, DA-022, DA-041 … DA-056, DA-092 … DA-104, DA-593 … DA-603):
/// Prüfung des Werts (Pflicht, Bereich, Länge, Zeichensatz in dieser Reihenfolge) und die Ausgabekette Auffüllen →
/// Inhaltsmaske → Präfix/Suffix → mehrzeilig.
/// </summary>
public static class VariableRules
{
    /// <summary>Größte Zahl der Zeilen einer mehrzeiligen Ausgabe.</summary>
    public const int MaxLines = 999;

    /// <summary>Der Anzeigename eines Zeichensatzes in der Sprache der Oberfläche.</summary>
    public static string AllowedName(AllowedCharacters allowed) => allowed switch
    {
        AllowedCharacters.Any => DataStrings.Data_Allowed_Any,
        AllowedCharacters.Digits => DataStrings.Data_Allowed_Digits,
        AllowedCharacters.Alphanumeric => DataStrings.Data_Allowed_Alphanumeric,
        AllowedCharacters.Letters => DataStrings.Data_Allowed_Letters,
        AllowedCharacters.Ascii7 => DataStrings.Data_Allowed_Ascii7,
        AllowedCharacters.Hexadecimal => DataStrings.Data_Allowed_Hexadecimal,
        AllowedCharacters.DigitsAndUppercase => DataStrings.Data_Allowed_DigitsAndUppercase,
        AllowedCharacters.Custom => DataStrings.Data_Allowed_Custom,
        AllowedCharacters.Code39 => DataStrings.Data_Allowed_Code39,
        AllowedCharacters.Code128A => DataStrings.Data_Allowed_Code128A,
        AllowedCharacters.Code128B => DataStrings.Data_Allowed_Code128B,
        AllowedCharacters.Code128C => DataStrings.Data_Allowed_Code128C,
        AllowedCharacters.Code128 => DataStrings.Data_Allowed_Code128,
        AllowedCharacters.Codabar => DataStrings.Data_Allowed_Codabar,
        AllowedCharacters.Interleaved2of5 => DataStrings.Data_Allowed_Interleaved2of5,
        AllowedCharacters.NumericField => DataStrings.Data_Allowed_NumericField,
        AllowedCharacters.Smart => DataStrings.Data_Allowed_Smart,
        _ => allowed.ToString(),
    };

    /// <summary>
    /// Fehler der Einstellungen einer Variablen (Designfehler, DA-095/096/603): Grenze aktiviert, aber leer; Maximum
    /// kleiner als Minimum; Höchstlänge außerhalb 1 … 4000; Mindestlänge größer als Höchstlänge; feste Länge ohne Länge;
    /// eigener Zeichensatz ohne Zeichen; Füllzeichen nicht genau ein Zeichen; unbekannte Kultur.
    /// </summary>
    /// <param name="variable">Die Variable.</param>
    /// <param name="compare">Vergleich zweier Grenzwerte im Wertebereich der Variablen; null = nicht vergleichbar.</param>
    public static List<string> ConfigurationErrors(Variable variable, Func<string, string, int?>? compare)
    {
        ArgumentNullException.ThrowIfNull(variable);
        var errors = new List<string>();
        string name = variable.Name ?? "";
        if (variable.Minimum is { } min && min.Trim().Length == 0) errors.Add(Format(DataStrings.Data_Rule_MinimumEmpty, name));
        if (variable.Maximum is { } max && max.Trim().Length == 0) errors.Add(Format(DataStrings.Data_Rule_MaximumEmpty, name));
        if (!string.IsNullOrWhiteSpace(variable.Minimum) && !string.IsNullOrWhiteSpace(variable.Maximum) && compare?.Invoke(variable.Maximum, variable.Minimum) is < 0)
            errors.Add(Format(DataStrings.Data_Rule_MaximumBelowMinimum, name, variable.Maximum, variable.Minimum));
        if (variable.MaxLength is { } maxLength && (maxLength < 1 || maxLength > Variable.MaxLengthLimit))
            errors.Add(Format(Strings.Data_Prompt_MaxLengthInvalid, name, Variable.MaxLengthLimit));
        if (variable.MinLength is { } minLength && (minLength < 0 || (variable.MaxLength is { } m && minLength > m)))
            errors.Add(Format(DataStrings.Data_Rule_MinLengthInvalid, name, minLength));
        if (variable.FixedLength && variable.MaxLength is null) errors.Add(Format(DataStrings.Data_Rule_FixedWithoutLength, name));
        if (variable.Allowed == AllowedCharacters.Custom && string.IsNullOrEmpty(variable.CustomCharacters))
            errors.Add(Format(DataStrings.Data_Rule_CustomEmpty, name));
        if (variable.Padding != PaddingMode.None && (variable.PadCharacter ?? " ").Length != 1)
            errors.Add(Format(DataStrings.Data_Rule_PadCharacter, name, variable.PadCharacter ?? ""));
        if (variable.Padding != PaddingMode.None && variable.MaxLength is null)
            errors.Add(Format(DataStrings.Data_Rule_PadWithoutLength, name));
        if (variable.Mask is not null && (variable.MaskCharacter ?? "").Length != 1)
            errors.Add(Format(DataStrings.Data_Rule_MaskCharacter, name, variable.MaskCharacter ?? ""));
        if (variable.Culture is { } culture && TryCulture(culture) is null) errors.Add(Format(DataStrings.Data_Rule_CultureUnknown, name, culture));
        return errors;
    }

    /// <summary>Die Kultur zum Namen; null = unbekannt.</summary>
    public static CultureInfo? TryCulture(string name)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(name.Trim(), predefinedOnly: true);
            return culture;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Prüft Länge und Zeichensatz eines Werts (DA-596 … DA-599, Reihenfolge nach DA-602: zu lang → Format → zu kurz /
    /// feste Länge). Bei Zahlen zählt die Länge nur die Ziffern (DA-193).
    /// </summary>
    public static void CheckText(Variable variable, string value, bool isNumber, List<string> errors)
    {
        string name = variable.Name ?? "";
        int length = isNumber ? NumberFormatting.DigitCount(value) : CharacterSets.Length(value);
        if (variable.MaxLength is { } max and >= 1 && length > max && !variable.FixedLength)
            errors.Add(Format(Strings.Data_Prompt_TooLong, name, length, max));
        if (!CharacterSets.IsValid(value, variable.Allowed, variable.CustomCharacters))
        {
            errors.Add(variable.Allowed switch
            {
                AllowedCharacters.Digits => Format(Strings.Data_Prompt_DigitsOnly, name),
                AllowedCharacters.Alphanumeric => Format(Strings.Data_Prompt_AlphanumericOnly, name),
                _ => Format(DataStrings.Data_Rule_InvalidCharacters, name, AllowedName(variable.Allowed)),
            });
        }
        if (value.Length == 0) return;
        // Aufgefüllte Werte haben nach der Ausgabe die Höchstlänge
        int padded = variable.Padding != PaddingMode.None && variable.MaxLength is { } padTo ? Math.Max(length, padTo) : length;
        if (variable.FixedLength && variable.MaxLength is { } fixedLength and >= 1 && padded != fixedLength)
            errors.Add(Format(DataStrings.Data_Rule_FixedLength, name, length, fixedLength));
        else if (variable.MinLength is { } min and > 0 && padded < min)
            errors.Add(Format(DataStrings.Data_Rule_TooShort, name, length, min));
    }

    /// <summary>
    /// Prüft die Grenzen (DA-594/595) mit einem Vergleich im Wertebereich der Variablen (Zahl, Datum, Zähler, Text).
    /// </summary>
    public static void CheckRange(Variable variable, string value, Func<string, string, int?> compare, List<string> errors)
    {
        string name = variable.Name ?? "";
        if (!string.IsNullOrWhiteSpace(variable.Minimum) && compare(value, variable.Minimum) is < 0)
            errors.Add(Format(DataStrings.Data_Rule_BelowMinimum, name, value, variable.Minimum));
        if (!string.IsNullOrWhiteSpace(variable.Maximum) && compare(value, variable.Maximum) is > 0)
            errors.Add(Format(DataStrings.Data_Rule_AboveMaximum, name, value, variable.Maximum));
    }

    /// <summary>Vergleich als Zahl, wenn beide Werte Zahlen sind (invariant oder in der Kultur), sonst als Text (ordinal).</summary>
    public static int CompareNumberOrText(string a, string b, CultureInfo culture)
    {
        if (BasicFunctions.TryNumber(a, culture, out var x) && BasicFunctions.TryNumber(b, culture, out var y)) return x.CompareTo(y);
        return string.CompareOrdinal(a, b);
    }

    /// <summary>
    /// Die Ausgabekette (DA-022): Auffüllen auf die Höchstlänge (links, rechts oder beidseitig mit dem Füllzeichen), dann
    /// Präfix und Suffix, dann mehrzeilig (Zeilen zu höchstens <see cref="MultilineSettings.LineLength"/> Zeichen, an
    /// Wortgrenzen, höchstens <see cref="MultilineSettings.Lines"/> Zeilen, getrennt durch „\n“).
    /// </summary>
    public static string Output(Variable variable, string value)
    {
        ArgumentNullException.ThrowIfNull(variable);
        value ??= "";
        if (variable.Padding != PaddingMode.None && variable.MaxLength is { } length and >= 1 && (variable.PadCharacter ?? " ").Length == 1)
            value = Pad(value, length, variable.Padding, variable.PadCharacter![0]);
        if (variable.Mask is { Length: > 0 } mask && (variable.MaskCharacter ?? "*").Length == 1) value = ApplyMask(value, mask, variable.MaskCharacter![0]);
        value = (variable.Prefix ?? "") + value + (variable.Suffix ?? "");
        if (variable.Multiline is { } multiline) value = Wrap(value, multiline);
        return value;
    }

    /// <summary>
    /// Inhaltsmaske: dieselbe Regel wie bei Text und Barcodes (<see cref="Rendering.ContentMask"/>, eine Umsetzung für
    /// Objekte und Variablen) – jedes Maskenzeichen der Reihe nach durch ein Zeichen des Werts ersetzen, andere Zeichen
    /// der Maske bleiben; fehlen Zeichen, endet die Ausgabe vor dem nächsten Maskenzeichen, übrige Zeichen folgen am Ende.
    /// </summary>
    public static string ApplyMask(string value, string mask, char maskCharacter) =>
        Rendering.ContentMask.Apply(mask, maskCharacter.ToString(), value);

    /// <summary>Füllt auf <paramref name="length"/> Zeichen auf; ein längerer Wert bleibt.</summary>
    public static string Pad(string value, int length, PaddingMode mode, char pad)
    {
        int missing = length - CharacterSets.Length(value);
        if (missing <= 0) return value;
        return mode switch
        {
            PaddingMode.Left => new string(pad, missing) + value,
            PaddingMode.Right => value + new string(pad, missing),
            PaddingMode.Both => new string(pad, missing / 2) + value + new string(pad, missing - missing / 2),
            _ => value,
        };
    }

    /// <summary>Mehrzeilig umbrechen (DA-053 … DA-056); vorhandene Zeilenumbrüche bleiben.</summary>
    public static string Wrap(string value, MultilineSettings settings)
    {
        int width = Math.Clamp(settings.LineLength, 1, Variable.MaxLengthLimit);
        int maxLines = Math.Clamp(settings.Lines, 1, MaxLines);
        var lines = new List<string>();
        foreach (var paragraph in value.ReplaceLineEndings("\n").Split('\n'))
        {
            var rest = paragraph;
            if (rest.Length == 0) lines.Add("");
            while (rest.Length > 0)
            {
                if (rest.Length <= width)
                {
                    lines.Add(rest);
                    break;
                }
                int cut = width;
                if (settings.WordWrap)
                {
                    int space = rest.LastIndexOf(' ', width);
                    if (space > 0) cut = space;
                }
                lines.Add(rest[..cut].TrimEnd());
                rest = rest[cut..].TrimStart(' ');
            }
        }
        return string.Join("\n", lines.Take(maxLines));
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
