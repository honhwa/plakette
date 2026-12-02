// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Settings;
using Plakette.UI.Designer;

namespace Plakette.Tests.Designer;

/// <summary>Längen in mm oder Zoll, Zahlen in deutscher und englischer Schreibweise.</summary>
public sealed class DesignerUnitsTests
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData(12.5, "12,5", "12.5")]
    [InlineData(100, "100", "100")]
    [InlineData(0.123, "0,12", "0.12")]
    [InlineData(-3.456, "-3,46", "-3.46")]
    [InlineData(-0.001, "0", "0")]
    public void Millimeter_anzeigen(double mm, string german, string english)
    {
        Assert.Equal(german, DesignerUnits.Format(mm, MeasureUnit.Millimeter, De));
        Assert.Equal(english, DesignerUnits.Format(mm, MeasureUnit.Millimeter, En));
    }

    [Theory]
    [InlineData(25.4, "1", "1")]
    [InlineData(101.6, "4", "4")]
    [InlineData(10, "0,394", "0.394")]
    [InlineData(152.4, "6", "6")]
    public void Zoll_anzeigen(double mm, string german, string english)
    {
        Assert.Equal(german, DesignerUnits.Format(mm, MeasureUnit.Inch, De));
        Assert.Equal(english, DesignerUnits.Format(mm, MeasureUnit.Inch, En));
    }

    [Fact]
    public void Einheit_mit_Zeichen()
    {
        Assert.Equal("12,5 mm", DesignerUnits.FormatWithUnit(12.5, MeasureUnit.Millimeter, De));
        Assert.Equal("1 Zoll", DesignerUnits.FormatWithUnit(25.4, MeasureUnit.Inch, De));
    }

    [Theory]
    [InlineData("12,5", 12.5)]
    [InlineData(" 7 ", 7)]
    [InlineData("-2,25", -2.25)]
    [InlineData("+3", 3)]
    public void Deutsche_Eingabe_in_mm(string text, double expected)
    {
        Assert.True(DesignerUnits.TryParseLength(text, MeasureUnit.Millimeter, De, out var mm));
        Assert.Equal(expected, mm, 9);
    }

    [Theory]
    [InlineData("12.5", 12.5)]
    [InlineData("0.1", 0.1)]
    [InlineData("-4", -4)]
    public void Englische_Eingabe_in_mm(string text, double expected)
    {
        Assert.True(DesignerUnits.TryParseLength(text, MeasureUnit.Millimeter, En, out var mm));
        Assert.Equal(expected, mm, 9);
    }

    [Theory]
    [InlineData("1,5", 38.1)]
    [InlineData("4", 101.6)]
    [InlineData("0,25", 6.35)]
    public void Zoll_werden_in_mm_umgerechnet(string text, double expected)
    {
        Assert.True(DesignerUnits.TryParseLength(text, MeasureUnit.Inch, De, out var mm));
        Assert.Equal(expected, mm, 9);
        Assert.True(DesignerUnits.TryParseLength(text.Replace(',', '.'), MeasureUnit.Inch, En, out mm));
        Assert.Equal(expected, mm, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("12mm")]
    [InlineData("1e3")]
    [InlineData("NaN")]
    [InlineData("∞")]
    [InlineData("1.000,5")]
    public void Ungueltige_Eingaben_werden_abgelehnt(string? text)
    {
        Assert.False(DesignerUnits.TryParseLength(text, MeasureUnit.Millimeter, De, out _));
        Assert.False(DesignerUnits.TryParseLength(text, MeasureUnit.Millimeter, En, out _));
    }

    [Fact]
    public void Punkt_und_Komma_gelten_nur_in_ihrer_Kultur()
    {
        // Ohne Tausendertrennzeichen: „12.5“ ist im Deutschen keine Zahl (statt still 125), „12,5“ im Englischen ebenso
        Assert.False(DesignerUnits.TryParseNumber("12.5", De, out _));
        Assert.False(DesignerUnits.TryParseNumber("12,5", En, out _));
        Assert.True(DesignerUnits.TryParseNumber("12,5", De, out var de));
        Assert.True(DesignerUnits.TryParseNumber("12.5", En, out var en));
        Assert.Equal(de, en);
    }

    [Fact]
    public void Rundlauf_Anzeige_und_Eingabe()
    {
        foreach (var culture in new[] { De, En })
            foreach (var unit in new[] { MeasureUnit.Millimeter, MeasureUnit.Inch })
                foreach (var mm in new[] { 0.0, 5, 12.7, 99.99, 400 })
                {
                    var text = DesignerUnits.Format(mm, unit, culture);
                    Assert.True(DesignerUnits.TryParseLength(text, unit, culture, out var back));
                    Assert.Equal(mm, back, unit == MeasureUnit.Inch ? 1 : 2);
                }
    }

    [Theory]
    [InlineData("42", 42)]
    [InlineData("-7", -7)]
    [InlineData(" 9223372036854775807 ", long.MaxValue)]
    public void Ganze_Zahlen(string text, long expected)
    {
        Assert.True(DesignerUnits.TryParseInteger(text, De, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("1,5")]
    [InlineData("1.000")]
    [InlineData("x")]
    [InlineData("")]
    [InlineData("99999999999999999999")]
    public void Ungueltige_ganze_Zahlen(string text)
    {
        Assert.False(DesignerUnits.TryParseInteger(text, De, out _));
    }

    [Fact]
    public void Minuszeichen_der_Tastatur_auch_bei_eigenem_Minuszeichen_der_Kultur()
    {
        var swedish = CultureInfo.GetCultureInfo("sv-SE"); // Minus ist dort U+2212
        Assert.True(DesignerUnits.TryParseNumber("-1,5", swedish, out var value));
        Assert.Equal(-1.5, value);
        Assert.True(DesignerUnits.TryParseInteger("-3", swedish, out var integer));
        Assert.Equal(-3, integer);
    }

    [Theory]
    [InlineData(0, 50, MeasureUnit.Inch)]
    [InlineData(1, 100, MeasureUnit.Inch)]
    [InlineData(0.1, 1000, MeasureUnit.Inch)]
    [InlineData(5, 400, MeasureUnit.Inch)]
    [InlineData(0.123, 49.996, MeasureUnit.Millimeter)]
    public void Die_angezeigten_Grenzen_liegen_in_der_Toleranz(double min, double max, MeasureUnit unit)
    {
        // Genau die gerundet angezeigte Grenze einzugeben, muss gehen (z. B. 50 mm = „1,969“ Zoll)
        double tolerance = DesignerUnits.RangeTolerance(unit);
        foreach (var culture in new[] { De, En })
        {
            Assert.True(DesignerUnits.TryParseLength(DesignerUnits.Format(min, unit, culture), unit, culture, out var low));
            Assert.True(DesignerUnits.TryParseLength(DesignerUnits.Format(max, unit, culture), unit, culture, out var high));
            Assert.InRange(low, min - tolerance, min + tolerance);
            Assert.InRange(high, max - tolerance, max + tolerance);
        }
        // Eine Stelle weiter liegt außerhalb
        double step = unit == MeasureUnit.Inch ? 25.4 * 0.001 : 0.01;
        Assert.True(max + step > max + tolerance);
    }
}
