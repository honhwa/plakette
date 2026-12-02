// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Export;

/// <summary>Druckwerte laden und speichern (B13: DR-107/108, DA-244 … 246, DF-046 … 049, DF-649, FO-023).</summary>
public sealed class PrintValuesTests
{
    private static PrintValueSet Parse(string text, Encoding? encoding = null) => PrintValues.Parse((encoding ?? new UTF8Encoding(false)).GetBytes(text), "test.values");

    private static LabelDocument Doc()
    {
        var doc = new LabelDocument();
        doc.Variables.Add(new PromptVariable { Name = "Kunde" });
        doc.Variables.Add(new PromptVariable { Name = "Menge" });
        doc.Variables.Add(new CounterVariable { Name = "Nr", PromptForStart = true });
        doc.Variables.Add(new CounterVariable { Name = "Fest" });
        return doc;
    }

    [Fact]
    public void Xml_mit_Elementen_variable_und_Attribut_name()
    {
        var set = Parse("""
            <?xml version="1.0" encoding="utf-8"?>
            <variables>
              <variable name="Kunde">Müller &amp; Söhne</variable>
              <variable name="Menge" value="5"/>
              <Variable Name="Nr"><value>100</value></Variable>
            </variables>
            """);
        Assert.Equal([new("Kunde", "Müller & Söhne"), new("Menge", "5"), new("Nr", "100")], set.Values);
    }

    [Fact]
    public void Zeilen_name_gleich_wert_mit_Kommentaren_und_Leerraum_im_Wert()
    {
        var set = Parse("# Kommentar\r\nKunde = Müller GmbH \r\n\r\n; auch Kommentar\nMenge=3=4\nLeer=\n");
        Assert.Equal([new("Kunde", " Müller GmbH "), new("Menge", "3=4"), new("Leer", "")], set.Values);
    }

    [Fact]
    public void Aeltere_Datei_in_Windows_1252_und_UTF_16()
    {
        var ansi = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        Assert.Equal("Größe", Parse("Kunde=Größe", ansi).Values[0].Value);
        Assert.Equal("Größe", PrintValues.Parse([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Kunde=Größe")], "x").Values[0].Value);
    }

    [Fact]
    public void Eigenes_JSON_hin_und_zurueck()
    {
        string json = PrintValues.ToJson([new("Kunde", "A \"B\""), new("Menge", "2")], [new("Nr", 42L)], "Versand");
        Assert.Contains("\"plaketteValues\": 1", json, StringComparison.Ordinal);
        Assert.EndsWith("\n", json, StringComparison.Ordinal);
        var set = PrintValues.Parse(Encoding.UTF8.GetBytes(json), "x");
        Assert.Equal([new("Kunde", "A \"B\""), new("Menge", "2"), new("Nr", "42")], set.Values);
        // Einfaches Objekt Name → Wert geht auch
        Assert.Equal([new("Kunde", "X"), new("Menge", "7")], Parse("{ \"Kunde\": \"X\", \"Menge\": 7 }").Values);
    }

    [Theory]
    [InlineData("<variables><variable>ohne Namen</variable></variables>")]
    [InlineData("<variables></variables>")]
    [InlineData("<variables><variable name='a'>")]
    [InlineData("nur Text ohne Gleich")]
    [InlineData("=wert")]
    [InlineData("{ \"Kunde\": { \"a\": 1 } }")]
    [InlineData("[1, 2]")]
    [InlineData("")]
    public void Ungueltige_Dateien_mit_Meldung(string text)
    {
        var ex = Assert.Throws<PrintValueException>(() => Parse(text));
        Assert.Contains("test.values", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Xml_mit_DTD_wird_abgelehnt()
    {
        Assert.Throws<PrintValueException>(() => Parse("<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY x \"y\">]><variables><variable name=\"a\">&x;</variable></variables>"));
    }

    [Fact]
    public void Zuordnung_zu_Eingaben_und_abgefragten_Zaehlern()
    {
        var set = Parse("kunde=K1\nNr=17\nFest=3\nUnbekannt=x\nKunde=K2\n");
        var match = PrintValues.Match(Doc(), set);
        // Schreibweise wie im Etikett, der letzte Wert gilt
        Assert.Equal("K2", match.Prompts["Kunde"]);
        Assert.Equal(17, match.Starts["Nr"]);
        Assert.Equal(["Fest", "Unbekannt"], match.Unused);
        Assert.Empty(match.Invalid);
        var invalid = PrintValues.Match(Doc(), Parse("Nr=abc"));
        Assert.Equal([new("Nr", "abc")], invalid.Invalid);
    }

    [Fact]
    public void Datei_laden_fehlend_und_zu_gross()
    {
        using var temp = new TempFolder();
        var path = temp.File("druck.defaults");
        File.WriteAllText(path, "Kunde=A");
        Assert.Single(PrintValues.Load(path).Values);
        Assert.Throws<PrintValueException>(() => PrintValues.Load(temp.File("fehlt.values")));
        var big = temp.File("gross.values");
        using (var stream = File.Create(big)) stream.SetLength(PrintValues.MaxBytes + 1);
        Assert.Throws<PrintValueException>(() => PrintValues.Load(big));
    }
}
