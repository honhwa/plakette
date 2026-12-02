// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Core.Catalog;

/// <summary>
/// Anzeigeeinheiten eines Etiketts (Kapitel 14 UI-785, Nachtrag B11): Millimeter, Zentimeter, Zoll, Druckerpunkte,
/// Bildschirmpixel, typografischer Punkt und mil. Das Modell bleibt in Millimetern; umgerechnet wird nur für Anzeige
/// und Eingabe. Druckerpunkte hängen von der Auflösung des Etiketts ab, Pixel gelten bei 100 % (96 je Zoll).
/// </summary>
public static class DisplayUnits
{
    /// <summary>Bildschirmpixel je Zoll bei 100 %.</summary>
    public const double PixelsPerInch = 96;

    /// <summary>Typografische Punkte je Zoll.</summary>
    public const double PointsPerInch = 72;

    /// <summary>Alle Einheiten in der Reihenfolge der Auswahllisten.</summary>
    public static IReadOnlyList<DisplayUnit> All { get; } =
        [DisplayUnit.Millimeter, DisplayUnit.Centimeter, DisplayUnit.Inch, DisplayUnit.Dots, DisplayUnit.Pixel, DisplayUnit.Point, DisplayUnit.Mil];

    /// <summary>Einheiten je Millimeter (bei <see cref="DisplayUnit.Dots"/> mit der Auflösung <paramref name="dpi"/>).</summary>
    public static double PerMm(DisplayUnit unit, int dpi) => unit switch
    {
        DisplayUnit.Centimeter => 0.1,
        DisplayUnit.Inch => 1 / Units.MmPerInch,
        DisplayUnit.Dots => Units.DotsPerMm(dpi > 0 ? dpi : 203),
        DisplayUnit.Pixel => PixelsPerInch / Units.MmPerInch,
        DisplayUnit.Point => PointsPerInch / Units.MmPerInch,
        DisplayUnit.Mil => 1000 / Units.MmPerInch,
        _ => 1,
    };

    /// <summary>Millimeter in der Einheit.</summary>
    public static double FromMm(double mm, DisplayUnit unit, int dpi) => mm * PerMm(unit, dpi);

    /// <summary>Ein Wert der Einheit in Millimetern.</summary>
    public static double ToMm(double value, DisplayUnit unit, int dpi) => value / PerMm(unit, dpi);

    /// <summary>Nachkommastellen der Anzeige (mm 2, cm und Zoll 3, Punkte, Pixel und Punkt 1, mil 0).</summary>
    public static int Decimals(DisplayUnit unit) => unit switch
    {
        DisplayUnit.Centimeter or DisplayUnit.Inch => 3,
        DisplayUnit.Dots or DisplayUnit.Pixel or DisplayUnit.Point => 1,
        DisplayUnit.Mil => 0,
        _ => 2,
    };

    /// <summary>Kurzzeichen der Einheit in der Sprache der Oberfläche („mm“, „cm“, „Zoll“, „Punkte“ …).</summary>
    public static string Symbol(DisplayUnit unit) => unit switch
    {
        DisplayUnit.Centimeter => CatalogStrings.Catalog_Unit_Cm,
        DisplayUnit.Inch => Strings.App_Unit_Inch,
        DisplayUnit.Dots => CatalogStrings.Catalog_Unit_Dots,
        DisplayUnit.Pixel => CatalogStrings.Catalog_Unit_Pixel,
        DisplayUnit.Point => CatalogStrings.Catalog_Unit_Point,
        DisplayUnit.Mil => CatalogStrings.Catalog_Unit_Mil,
        _ => Strings.App_Unit_Mm,
    };

    /// <summary>Name der Einheit für Auswahllisten („Millimeter“, „Druckerpunkte“ …).</summary>
    public static string DisplayName(DisplayUnit unit) => unit switch
    {
        DisplayUnit.Centimeter => CatalogStrings.Catalog_UnitName_Centimeter,
        DisplayUnit.Inch => CatalogStrings.Catalog_UnitName_Inch,
        DisplayUnit.Dots => CatalogStrings.Catalog_UnitName_Dots,
        DisplayUnit.Pixel => CatalogStrings.Catalog_UnitName_Pixel,
        DisplayUnit.Point => CatalogStrings.Catalog_UnitName_Point,
        DisplayUnit.Mil => CatalogStrings.Catalog_UnitName_Mil,
        _ => CatalogStrings.Catalog_UnitName_Millimeter,
    };

    /// <summary>Eine Länge als Text in der Einheit, ohne Tausendertrennzeichen, z. B. „101,6“.</summary>
    public static string Format(double mm, DisplayUnit unit, int dpi, CultureInfo culture)
    {
        int decimals = Decimals(unit);
        double value = Math.Round(FromMm(mm, unit, dpi), decimals, MidpointRounding.AwayFromZero);
        if (value == 0) value = 0; // kein „-0“
        return value.ToString(decimals == 0 ? "0" : "0." + new string('#', decimals), culture);
    }

    /// <summary>Eine Länge mit Kurzzeichen, z. B. „101,6 mm“.</summary>
    public static string FormatWithUnit(double mm, DisplayUnit unit, int dpi, CultureInfo culture) => Format(mm, unit, dpi, culture) + " " + Symbol(unit);

    /// <summary>Die Einheit der Einstellungen zur Anzeigeeinheit eines Etiketts.</summary>
    public static DisplayUnit FromSetting(MeasureUnit unit) => unit switch
    {
        MeasureUnit.Inch => DisplayUnit.Inch,
        MeasureUnit.Centimeter => DisplayUnit.Centimeter,
        MeasureUnit.Dots => DisplayUnit.Dots,
        MeasureUnit.Point => DisplayUnit.Point,
        MeasureUnit.Pixel => DisplayUnit.Pixel,
        MeasureUnit.Mil => DisplayUnit.Mil,
        _ => DisplayUnit.Millimeter,
    };

    /// <summary>Die Anzeigeeinheit eines Etiketts als Einheit der Oberfläche.</summary>
    public static MeasureUnit ToSetting(DisplayUnit unit) => unit switch
    {
        DisplayUnit.Inch => MeasureUnit.Inch,
        DisplayUnit.Centimeter => MeasureUnit.Centimeter,
        DisplayUnit.Dots => MeasureUnit.Dots,
        DisplayUnit.Point => MeasureUnit.Point,
        DisplayUnit.Pixel => MeasureUnit.Pixel,
        DisplayUnit.Mil => MeasureUnit.Mil,
        _ => MeasureUnit.Millimeter,
    };

    /// <summary>Die Einheit, in der ein Etikett angezeigt wird: seine eigene, sonst die der Einstellungen.</summary>
    public static DisplayUnit Effective(LabelSetup? setup, MeasureUnit setting) =>
        setup?.DisplayUnit is { } own && Enum.IsDefined(own) ? own : FromSetting(setting);
}
