// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Catalog;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Designer;

/// <summary>
/// Längen in der Anzeigeeinheit (Einstellung „Einheit“ bzw. Anzeigeeinheit des Etiketts, B11): Das Modell bleibt in mm,
/// angezeigt und eingegeben wird in mm, Zoll, cm, Druckerpunkten, Pixeln, Punkt oder mil, mit Zahlen in der Schreibweise der eingestellten Kultur (de: „12,5“, en: „12.5“).
/// </summary>
internal static class DesignerUnits
{
    /// <summary>Zahlen: Vorzeichen, Dezimaltrennzeichen und Leerraum außen – keine Tausendertrennzeichen (sonst wäre „1.5“ im Deutschen 15).</summary>
    private const NumberStyles NumberStyle = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite |
                                             NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    /// <summary>
    /// Auflösung für die Einheit Druckerpunkte (B11): Der Designer setzt sie auf die des bearbeiteten Etiketts, sobald er
    /// die Einheit liest (<see cref="DesignerSession.Unit"/>); die Oberfläche läuft auf einem Thread.
    /// </summary>
    internal static int Dpi { get; set; } = 203;

    /// <summary>Kurzzeichen der Einheit („mm“, „Zoll“, „cm“, „Punkte“, „px“, „pt“, „mil“).</summary>
    public static string Symbol(MeasureUnit unit) => unit switch
    {
        MeasureUnit.Inch => Strings.App_Unit_Inch,
        MeasureUnit.Millimeter => Strings.App_Unit_Mm,
        _ => DisplayUnits.Symbol(DisplayUnits.FromSetting(unit)),
    };

    /// <summary>mm in die Anzeigeeinheit umgerechnet (ohne Rundung).</summary>
    public static double FromMm(double mm, MeasureUnit unit) => unit switch
    {
        MeasureUnit.Inch => Units.MmToInch(mm),
        MeasureUnit.Millimeter => mm,
        _ => DisplayUnits.FromMm(mm, DisplayUnits.FromSetting(unit), Dpi),
    };

    /// <summary>Wert der Anzeigeeinheit in mm.</summary>
    public static double ToMm(double value, MeasureUnit unit) => unit switch
    {
        MeasureUnit.Inch => Units.InchToMm(value),
        MeasureUnit.Millimeter => value,
        _ => DisplayUnits.ToMm(value, DisplayUnits.FromSetting(unit), Dpi),
    };

    /// <summary>Nachkommastellen der Anzeige: mm 2, Zoll 3, die übrigen Einheiten wie <see cref="DisplayUnits.Decimals"/>.</summary>
    public static int Digits(MeasureUnit unit) => unit switch
    {
        MeasureUnit.Inch => 3,
        MeasureUnit.Millimeter => 2,
        _ => DisplayUnits.Decimals(DisplayUnits.FromSetting(unit)),
    };

    /// <summary>Eine Länge als Text: mm mit höchstens 2, Zoll mit höchstens 3 Nachkommastellen (übrige Einheiten: <see cref="Digits"/>).</summary>
    public static string Format(double mm, MeasureUnit unit, CultureInfo culture)
    {
        double value = FromMm(mm, unit);
        int digits = Digits(unit);
        value = Math.Round(value, digits, MidpointRounding.AwayFromZero);
        if (value == 0) value = 0; // kein „-0“
        return value.ToString(digits == 0 ? "0" : "0." + new string('#', digits), culture);
    }

    /// <summary>
    /// Toleranz der Bereichsprüfung einer Länge in mm: eine halbe letzte Stelle der Anzeige (Zoll 0,0005″, mm 0,005 mm).
    /// So wird die gerundet angezeigte Grenze (z. B. 1,969″ für 50 mm) angenommen und auf die echte Grenze gesetzt.
    /// </summary>
    public static double RangeTolerance(MeasureUnit unit) => unit switch
    {
        MeasureUnit.Inch => Units.InchToMm(0.0005),
        MeasureUnit.Millimeter => 0.005,
        _ => ToMm(0.5 * Math.Pow(10, -Digits(unit)), unit),
    };

    /// <summary>Toleranz der Bereichsprüfung einer Zahl ohne Einheit: eine halbe letzte Stelle von <see cref="FormatNumber"/>.</summary>
    public const double NumberTolerance = 0.005;

    /// <summary>Eine Länge mit Einheit, z. B. „12,5 mm“.</summary>
    public static string FormatWithUnit(double mm, MeasureUnit unit, CultureInfo culture) => Format(mm, unit, culture) + " " + Symbol(unit);

    /// <summary>Liest eine Länge in der Anzeigeeinheit und liefert sie in mm; false bei ungültigem Text.</summary>
    public static bool TryParseLength(string? text, MeasureUnit unit, CultureInfo culture, out double mm)
    {
        mm = 0;
        if (!TryParseNumber(text, culture, out var value)) return false;
        mm = ToMm(value, unit);
        return double.IsFinite(mm);
    }

    /// <summary>Liest eine Zahl in der Schreibweise von <paramref name="culture"/>; false bei leerem oder ungültigem Text.</summary>
    public static bool TryParseNumber(string? text, CultureInfo culture, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!double.TryParse(Normalize(text, culture), NumberStyle, culture, out value)) return false;
        return double.IsFinite(value);
    }

    /// <summary>Liest eine ganze Zahl (mit Vorzeichen); false bei leerem oder ungültigem Text.</summary>
    public static bool TryParseInteger(string? text, CultureInfo culture, out long value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return long.TryParse(Normalize(text, culture), NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign,
            culture, out value);
    }

    /// <summary>Eine Zahl als Text ohne Gruppierung.</summary>
    public static string FormatNumber(double value, CultureInfo culture, int decimals = 2)
    {
        value = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (value == 0) value = 0;
        return value.ToString("0." + new string('#', Math.Max(1, decimals)), culture);
    }

    /// <summary>Das Minuszeichen der Tastatur (U+002D) gilt auch in Kulturen mit eigenem Minuszeichen (z. B. U+2212).</summary>
    private static string Normalize(string text, CultureInfo culture)
    {
        var minus = culture.NumberFormat.NegativeSign;
        text = text.Trim();
        if (minus != "-" && text.StartsWith('-')) text = minus + text[1..];
        return text;
    }
}
