// SPDX-License-Identifier: MIT
using Plakette.Core.Data;

namespace Plakette.Tests.Data;

/// <summary>Platzhalter-Parser (Spezifikation §4.4): {Name}, {{ und }}, Fehler.</summary>
public sealed class TemplateTests
{
    private static readonly Dictionary<string, string> Values = new() { ["Artikel"] = "4711", ["Charge"] = "A-7", ["Leer"] = "" };

    [Theory]
    [InlineData("", "")]
    [InlineData("Nur Text", "Nur Text")]
    [InlineData("{Artikel}", "4711")]
    [InlineData("Art. {Artikel} / {Charge}", "Art. 4711 / A-7")]
    [InlineData("{Artikel}{Artikel}", "47114711")]
    [InlineData("{artikel}", "4711")]
    [InlineData("x{Leer}y", "xy")]
    [InlineData("{{Artikel}}", "{Artikel}")]
    [InlineData("{{{Artikel}}}", "{4711}")]
    [InlineData("a }} b {{ c", "a } b { c")]
    [InlineData("Zeile 1\nZeile {Charge}", "Zeile 1\nZeile A-7")]
    public void Setzt_Werte_ein(string text, string expected)
    {
        var template = Template.Parse(text);
        Assert.True(template.IsValid, template.Error);
        Assert.Equal(expected, template.Render(Values));
    }

    [Fact]
    public void Stuecke_und_verwendete_Namen()
    {
        var template = Template.Parse("A{x}B{{{y}}}{X}");

        Assert.Equal(
            [new TemplatePart(false, "A"), new TemplatePart(true, "x"), new TemplatePart(false, "B{"), new TemplatePart(true, "y"),
             new TemplatePart(false, "}"), new TemplatePart(true, "X")],
            template.Parts);
        Assert.Equal(["x", "y"], template.ReferencedNames); // ohne Groß-/Kleinschreibung je Name einmal
        Assert.True(template.HasPlaceholders);
        Assert.False(Template.Parse("{{nur}} Text").HasPlaceholders);
    }

    [Theory]
    [InlineData("{Artikel", "Stelle 1", "nicht geschlossen")]
    [InlineData("Wert: {", "Stelle 7", "nicht geschlossen")]
    [InlineData("a } b", "Stelle 3", "Schließende Klammer")]
    [InlineData("{Artikel}}", "Stelle 10", "Schließende Klammer")]
    [InlineData("x{}", "Stelle 2", "Leerer Platzhalter")]
    [InlineData("{mit Leer}", "Stelle 1", "kein gültiger Variablenname")]
    [InlineData("{a{b}", "Stelle 1", "kein gültiger Variablenname")]
    [InlineData("{1a}", "Stelle 1", "kein gültiger Variablenname")]
    public void Syntaxfehler_werden_gemeldet_nicht_geworfen(string text, string position, string message)
    {
        var template = Template.Parse(text);

        Assert.False(template.IsValid);
        Assert.Contains(position, template.Error);
        Assert.Contains(message, template.Error);
        var ex = Assert.Throws<TemplateException>(() => template.Render(Values));
        Assert.Equal(template.Error, ex.Message);
    }

    [Fact]
    public void Unbekannter_Name_ist_ein_Validierungsfehler()
    {
        var template = Template.Parse("{Artikel} {Gibtsnicht}");

        Assert.True(template.IsValid);
        Assert.Equal("Unbekannte Variable „Gibtsnicht“.", template.Validate(["artikel"]));
        Assert.Null(template.Validate(["Artikel", "GIBTSNICHT"]));
        var ex = Assert.Throws<TemplateException>(() => template.Render(Values));
        Assert.Contains("Gibtsnicht", ex.Message);
    }

    [Fact]
    public void Syntaxfehler_geht_bei_der_Pruefung_vor()
    {
        var template = Template.Parse("{Artikel");
        Assert.Equal(template.Error, template.Validate(["Artikel"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ohne Klammern")]
    [InlineData("{eins} und }zwei{")]
    [InlineData("{{{{}}}}")]
    public void Escape_ergibt_genau_den_Text(string literal)
    {
        var template = Template.Parse(Template.Escape(literal));
        Assert.True(template.IsValid);
        Assert.False(template.HasPlaceholders);
        Assert.Equal(literal, template.Render(new Dictionary<string, string>()));
    }

    [Fact]
    public void Null_ist_ein_leerer_Inhalt()
    {
        var template = Template.Parse(null);
        Assert.True(template.IsValid);
        Assert.Equal("", template.Render(Values));
        Assert.Equal("{Artikel}", Template.Placeholder("Artikel"));
    }
}
