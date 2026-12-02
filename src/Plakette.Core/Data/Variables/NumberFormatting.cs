// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Data;

/// <summary>
/// Zahlen- und Währungsformat (Kapitel 14 DA-184 … DA-192): Dezimaltrenner, Nachkommastellen, Tausendertrenner,
/// Währungssymbol und seine Lage bei positiven und negativen Werten. Gerechnet wird mit <see cref="decimal"/>, gerundet
/// kaufmännisch (Hälften von null weg).
/// </summary>
public static class NumberFormatting
{
    /// <summary>Größte Zahl der Nachkommastellen.</summary>
    public const int MaxDecimals = 15;

    /// <summary>
    /// Formatiert eine Zahl. Ohne <paramref name="format"/> mit so vielen Nachkommastellen wie nötig und dem Dezimaltrenner
    /// der Kultur; mit Format und ohne <see cref="NumberFormatSettings.Decimals"/> mit der Stellenzahl der Kultur (DA-186).
    /// </summary>
    /// <param name="value">Der Wert.</param>
    /// <param name="format">Das Format; null = Kultur.</param>
    /// <param name="culture">Die Kultur für alles, was das Format offen lässt.</param>
    /// <param name="currency">Währung: Symbol und Muster der Kultur als Standard.</param>
    public static string Format(decimal value, NumberFormatSettings? format, CultureInfo culture, bool currency)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var info = culture.NumberFormat;
        if (format is null && !currency)
            return value.ToString("0.############################", culture);

        int decimals = Math.Clamp(format?.Decimals ?? (currency ? info.CurrencyDecimalDigits : info.NumberDecimalDigits), 0, MaxDecimals);
        decimal rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        decimal magnitude = Math.Abs(rounded);
        string decimalSeparator = format?.DecimalSeparator ?? (currency ? info.CurrencyDecimalSeparator : info.NumberDecimalSeparator);
        string groupSeparator = format?.ThousandsSeparator ?? (currency ? info.CurrencyGroupSeparator : info.NumberGroupSeparator);
        bool group = format?.UseThousandsSeparator ?? currency;

        string digits = magnitude.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        int point = digits.IndexOf('.', StringComparison.Ordinal);
        string integer = point < 0 ? digits : digits[..point];
        string fraction = point < 0 ? "" : digits[(point + 1)..];
        var number = new StringBuilder();
        if (group && integer.Length > 3)
        {
            int first = integer.Length % 3;
            if (first > 0) number.Append(integer, 0, first);
            for (int i = first; i < integer.Length; i += 3)
            {
                if (number.Length > 0) number.Append(groupSeparator);
                number.Append(integer, i, 3);
            }
        }
        else number.Append(integer);
        if (decimals > 0) number.Append(decimalSeparator).Append(fraction);

        string symbol = format?.CurrencySymbol ?? (currency ? info.CurrencySymbol : "");
        bool negative = rounded < 0;
        string pattern = negative
            ? format?.NegativePattern ?? (currency ? NegativeCurrencyPattern(info.CurrencyNegativePattern) : "-n")
            : format?.PositivePattern ?? (currency ? PositiveCurrencyPattern(info.CurrencyPositivePattern) : "n");
        return ApplyPattern(pattern, number.ToString(), symbol, negative ? info.NegativeSign : "");
    }

    /// <summary>
    /// Liest eine Zahl nach dem Eingabeformat (DA-099): Dezimal- und Tausendertrenner des Formats bzw. der Kultur,
    /// Währungssymbol, Minus vorn oder hinten, Klammern für negative Werte. Leerraum ist erlaubt.
    /// </summary>
    public static bool TryParse(string? text, NumberFormatSettings? format, CultureInfo culture, bool currency, out decimal value)
    {
        ArgumentNullException.ThrowIfNull(culture);
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var info = culture.NumberFormat;
        string decimalSeparator = format?.DecimalSeparator ?? (currency ? info.CurrencyDecimalSeparator : info.NumberDecimalSeparator);
        string groupSeparator = format?.ThousandsSeparator ?? (currency ? info.CurrencyGroupSeparator : info.NumberGroupSeparator);
        string s = text.Trim();
        foreach (var symbol in new[] { format?.CurrencySymbol, currency ? info.CurrencySymbol : null })
            if (!string.IsNullOrEmpty(symbol)) s = s.Replace(symbol, "", StringComparison.Ordinal);
        bool negative = false;
        s = s.Trim();
        if (s.StartsWith('(') && s.EndsWith(')'))
        {
            negative = true;
            s = s[1..^1].Trim();
        }
        foreach (var sign in new[] { info.NegativeSign, "-", "−" })
        {
            if (string.IsNullOrEmpty(sign)) continue;
            if (s.StartsWith(sign, StringComparison.Ordinal)) { negative = !negative; s = s[sign.Length..].Trim(); break; }
            if (s.EndsWith(sign, StringComparison.Ordinal)) { negative = !negative; s = s[..^sign.Length].Trim(); break; }
        }
        if (s.StartsWith('+')) s = s[1..].Trim();
        if (groupSeparator.Length > 0 && groupSeparator != decimalSeparator)
        {
            s = s.Replace(groupSeparator, "", StringComparison.Ordinal);
            // Ein schmales oder geschütztes Leerzeichen der Kultur auch als normales Leerzeichen
            if (groupSeparator.Trim().Length == 0) s = s.Replace(" ", "", StringComparison.Ordinal);
        }
        if (decimalSeparator.Length > 0 && decimalSeparator != ".") s = s.Replace(decimalSeparator, ".", StringComparison.Ordinal);
        if (s.Length == 0 || !s.All(c => char.IsAsciiDigit(c) || c == '.')) return false;
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)) return false;
        value = negative ? -parsed : parsed;
        return true;
    }

    /// <summary>Anzahl der Ziffern einer Zahl als Text (ohne Vorzeichen, Trenner und Symbol) – für „Länge begrenzen“ bei Zahlen (DA-193).</summary>
    public static int DigitCount(string text) => (text ?? "").Count(char.IsAsciiDigit);

    private static string ApplyPattern(string pattern, string number, string symbol, string negativeSign)
    {
        var sb = new StringBuilder();
        foreach (char c in pattern)
        {
            switch (c)
            {
                case 'n': sb.Append(number); break;
                case '$': sb.Append(symbol); break;
                case '-': sb.Append(negativeSign.Length > 0 ? negativeSign : "-"); break;
                default: sb.Append(c); break;
            }
        }
        // Ohne Symbol kein doppelter Leerraum
        return symbol.Length == 0 ? sb.ToString().Trim() : sb.ToString();
    }

    private static string PositiveCurrencyPattern(int pattern) => pattern switch
    {
        0 => "$n",
        1 => "n$",
        2 => "$ n",
        _ => "n $",
    };

    private static string NegativeCurrencyPattern(int pattern) => pattern switch
    {
        0 => "($n)",
        1 => "-$n",
        2 => "$-n",
        3 => "$n-",
        4 => "(n$)",
        5 => "-n$",
        6 => "n-$",
        7 => "n$-",
        8 => "-n $",
        9 => "-$ n",
        10 => "n $-",
        11 => "$ n-",
        12 => "$ -n",
        13 => "n- $",
        14 => "($ n)",
        15 => "(n $)",
        _ => "$- n",
    };
}
