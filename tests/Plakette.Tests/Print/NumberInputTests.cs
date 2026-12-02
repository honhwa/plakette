// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.UI.Print;

namespace Plakette.Tests.Print;

/// <summary>Strenges Lesen ganzer Zahlen der Seite Drucken: Tausendertrennzeichen nur zwischen Dreiergruppen.</summary>
public sealed class NumberInputTests
{
    [Theory]
    [InlineData("de-DE", "1.000", 1000)]
    [InlineData("de-DE", "12.345.678", 12345678)]
    [InlineData("de-DE", " 42 ", 42)]
    [InlineData("de-DE", "-1.000", -1000)]
    [InlineData("de-DE", "+7", 7)]
    [InlineData("de-DE", "0001", 1)]
    [InlineData("en-US", "1,000", 1000)]
    [InlineData("fr-FR", "1 000", 1000)]
    [InlineData("fr-FR", "1 000", 1000)]
    [InlineData("fr-FR", "1 000", 1000)]
    public void Gueltige_Zahlen_werden_gelesen(string culture, string text, long expected) =>
        Assert.Equal(expected, NumberInput.Parse(text, CultureInfo.GetCultureInfo(culture).NumberFormat));

    [Theory]
    [InlineData("de-DE", "1.5")]
    [InlineData("de-DE", "1.0.0")]
    [InlineData("de-DE", "10.00")]
    [InlineData("de-DE", "1000.000.0")]
    [InlineData("de-DE", ".000")]
    [InlineData("de-DE", "1.000.")]
    [InlineData("de-DE", "1,000")]
    [InlineData("de-DE", "1,5")]
    [InlineData("de-DE", "12abc")]
    [InlineData("de-DE", "")]
    [InlineData("de-DE", "--1")]
    [InlineData("de-DE", "١٢")]
    [InlineData("en-US", "1,5")]
    [InlineData("en-US", "1,0,0")]
    [InlineData("en-US", "1.000")]
    [InlineData("fr-FR", "1 5")]
    public void Falsch_gesetzte_Tausendertrennzeichen_sind_ungueltig(string culture, string text) =>
        Assert.Null(NumberInput.Parse(text, CultureInfo.GetCultureInfo(culture).NumberFormat));
}
