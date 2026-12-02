// SPDX-License-Identifier: MIT
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Plakette.UI.Print;

/// <summary>
/// Ganze Zahlen in einem <see cref="NumericUpDown"/> der Seite Drucken (Menge, Kopien, Startwert eines Zählers).
/// Das Feld behält bei getipptem Text, den es nicht lesen kann („12abc“) oder der außerhalb der Grenzen liegt, still
/// den alten Wert und setzt den Text beim Verlassen darauf zurück. Hier gilt deshalb der getippte Text: Nur wenn er
/// genau den Wert des Felds ergibt, ist die Eingabe gültig; sonst ist sie ungültig (Fehler am Feld, kein Druck), und
/// das Zurücksetzen beim Verlassen wird gemeldet. Tausendertrennzeichen gelten nur an den richtigen Stellen
/// („1.000“ im Deutschen); „1.5“ oder „1.0.0“ sind ungültig und nicht still 15 bzw. 100.
/// </summary>
internal static class NumberInput
{
    /// <summary>
    /// Der gültige Wert des Felds: ganz, innerhalb von <paramref name="min"/> … <paramref name="max"/>, und der getippte
    /// Text ergibt genau diesen Wert. Null bei leerem, unlesbarem oder zu großem/kleinem Text.
    /// </summary>
    public static long? Read(NumericUpDown box, long min, long max)
    {
        if (box.Value is not { } value || decimal.Truncate(value) != value || value < min || value > max) return null;
        // Text null: das Feld hat noch keinen Text gebildet – dann gilt der Wert
        if (box.Text is not { } text) return (long)value;
        return Parse(text, Format(box)) == value ? (long)value : null;
    }

    /// <summary>
    /// Liest getippten Text des Felds streng (<see cref="Parse"/> statt der eigenen, zu nachsichtigen Zahlerkennung des
    /// Felds) und meldet Änderungen (Wert oder getippter Text) an <paramref name="changed"/> und ein Zurücksetzen
    /// ungültigen Texts beim Verlassen an <paramref name="reverted"/> (getippter Text, jetzt angezeigter Text).
    /// </summary>
    public static void Watch(NumericUpDown box, Action changed, Action<string, string> reverted)
    {
        box.TextConverter = new StrictConverter(box);
        box.ValueChanged += (_, _) => changed();
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property != NumericUpDown.TextProperty) return;
            var old = e.OldValue as string;
            var now = e.NewValue as string;
            changed();
            // Das Feld setzt beim Verlassen ungültigen Text auf den alten Wert zurück; das soll man merken
            if (!box.IsKeyboardFocusWithin && !string.IsNullOrWhiteSpace(old) && !IsValid(old, box)
                && !string.IsNullOrEmpty(now) && IsValid(now, box))
                reverted(old.Trim(), now);
        };
    }

    /// <summary>Ergibt <paramref name="text"/> eine ganze Zahl innerhalb der Grenzen des Felds?</summary>
    internal static bool IsValid(string text, NumericUpDown box) =>
        Parse(text, Format(box)) is { } value && value >= box.Minimum && value <= box.Maximum;

    /// <summary>
    /// Liest <paramref name="text"/> als ganze Zahl im Zahlformat <paramref name="format"/>: Leerraum außen, ein
    /// Vorzeichen („+“, „-“ oder das der Kultur) und ASCII-Ziffern – ohne Tausendertrennzeichen oder mit ihnen genau
    /// zwischen Dreiergruppen (^[+-]?\d{1,3}(SEP\d{3})+$). Null, wenn das nicht geht.
    /// </summary>
    internal static decimal? Parse(string text, NumberFormatInfo format)
    {
        var t = text.Trim();
        // Vorzeichen der Kultur (z. B. U+2212) wie die Tastenzeichen behandeln
        if (format.NegativeSign is { Length: > 0 } minus && minus != "-" && t.StartsWith(minus, StringComparison.Ordinal))
            t = "-" + t[minus.Length..];
        else if (format.PositiveSign is { Length: > 0 } plus && plus != "+" && t.StartsWith(plus, StringComparison.Ordinal))
            t = "+" + t[plus.Length..];
        var separators = Separators(format.NumberGroupSeparator);
        var pattern = separators.Length == 0
            ? "^[+-]?[0-9]+$"
            : "^[+-]?(?:[0-9]+|[0-9]{1,3}(?:(?:" + string.Join("|", separators.Select(Regex.Escape)) + ")[0-9]{3})+)$";
        if (!Regex.IsMatch(t, pattern, RegexOptions.CultureInvariant)) return null;
        foreach (var separator in separators) t = t.Replace(separator, "", StringComparison.Ordinal);
        return decimal.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>
    /// Die Zeichen, die als Tausendertrennzeichen gelten: das der Kultur, bei einem Leerzeichen-Trenner (fr: U+202F,
    /// andere: U+00A0) auch das gewöhnliche und die geschützten Leerzeichen, weil man sie auf der Tastatur nicht tippen kann.
    /// </summary>
    private static string[] Separators(string? group)
    {
        if (string.IsNullOrEmpty(group)) return [];
        // U+00A0 und U+202F sind Leerraum im Sinne von Trim
        return group.Trim().Length == 0 ? [" ", "\u00A0", "\u202F"] : [group];
    }

    /// <summary>Das Zahlformat des Felds (wie das Feld selbst; sonst das der aktuellen Kultur).</summary>
    private static NumberFormatInfo Format(NumericUpDown box) => box.NumberFormat ?? NumberFormatInfo.CurrentInfo;

    /// <summary>
    /// Text ↔ Wert für das Feld. Achtung, bei <see cref="NumericUpDown.TextConverter"/> ist es umgekehrt als gewohnt:
    /// <c>Convert</c> liest Text, <c>ConvertBack</c> bildet den Text eines Werts. Unlesbarer Text wirft – das Feld
    /// behält dann den alten Wert, wie bei „12abc“.
    /// </summary>
    private sealed class StrictConverter(NumericUpDown box) : IValueConverter
    {
        /// <summary>Text → Wert.</summary>
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is string text && Parse(text, Format(box)) is { } number
                ? number
                : throw new InvalidDataException("Ungültige Zahl");

        /// <summary>Wert → Text („0“, ohne Gruppierung).</summary>
        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is decimal number ? number.ToString("0", Format(box)) : null;
    }
}
