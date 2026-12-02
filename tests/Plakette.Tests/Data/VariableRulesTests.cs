// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using static Plakette.Tests.Data.DataTestSupport;

namespace Plakette.Tests.Data;

/// <summary>Eingaben mit Datentypen und die gemeinsamen Regeln aller Variablen (Kapitel 14 DA-013 … DA-104, DA-593 … DA-603).</summary>
public sealed class VariableRulesTests
{
    private static Dictionary<string, string> Input(string name, string value) => new() { [name] = value };

    [Fact]
    public void Ausgabekette_Auffuellen_dann_Praefix_Suffix_dann_mehrzeilig()
    {
        var prompt = new PromptVariable { Name = "A", DefaultValue = "42", MaxLength = 5, Padding = PaddingMode.Left, PadCharacter = "0", Prefix = "Nr. ", Suffix = " Stk" };
        Assert.Equal("Nr. 00042 Stk", Value(Engine(Doc(prompt)), "A"));

        prompt.Padding = PaddingMode.Right;
        prompt.PadCharacter = "_";
        Assert.Equal("Nr. 42___ Stk", Value(Engine(Doc(prompt)), "A"));
        prompt.Padding = PaddingMode.Both;
        Assert.Equal("Nr. _42__ Stk", Value(Engine(Doc(prompt)), "A"));

        var lines = new PromptVariable { Name = "B", DefaultValue = "eins zwei drei vier", Multiline = new MultilineSettings { Lines = 2, LineLength = 9 } };
        Assert.Equal("eins zwei\ndrei vier", Value(Engine(Doc(lines)), "B"));
        lines.Multiline.WordWrap = false;
        lines.Multiline.LineLength = 6;
        Assert.Equal("eins z\nwei dr", Value(Engine(Doc(lines)), "B"));
    }

    [Fact]
    public void Praefix_und_Suffix_auch_bei_Datum_und_Zaehler()
    {
        var doc = Doc(
            new DateTimeVariable { Name = "D", Format = "yyyy", Prefix = "Jahr ", Suffix = "!" },
            new CounterVariable { Name = "N", Start = 7, Digits = 3, Prefix = "S", Suffix = "-X" });
        var engine = Engine(doc);
        Assert.Equal("Jahr 2026!", Value(engine, "D"));
        Assert.Equal(["S007-X", "S008-X"], Values(engine, "N", 2));
    }

    [Theory]
    [InlineData("12", null, 3)]
    [InlineData("", null, 3)]
    [InlineData("1234", "„A“: Die Eingabe für „A“ hat 4 Zeichen, erlaubt sind höchstens 3.", 3)]
    [InlineData("1", "„A“: Der Wert hat 1 Zeichen und ist kürzer als die Mindestlänge (2).", 3)]
    public void Laenge_und_Mindestlaenge(string input, string? expected, int max)
    {
        var doc = Doc(new PromptVariable { Name = "A", MaxLength = max, MinLength = 2 });
        var errors = Messages(Engine(doc, Input("A", input)).Validate());
        if (expected is null) Assert.Empty(errors);
        else Assert.Equal(expected.Replace("„A“: Die Eingabe", "Die Eingabe", StringComparison.Ordinal), Assert.Single(errors));
    }

    [Fact]
    public void Feste_Laenge()
    {
        var doc = Doc(new PromptVariable { Name = "A", MaxLength = 4, FixedLength = true });
        Assert.Empty(Engine(doc, Input("A", "abcd")).Validate());
        Assert.Equal(["„A“: Der Wert hat 3 Zeichen, die geforderte Länge ist 4."], Messages(Engine(doc, Input("A", "abc")).Validate()));
        Assert.Equal(["„A“: Der Wert hat 5 Zeichen, die geforderte Länge ist 4."], Messages(Engine(doc, Input("A", "abcde")).Validate()));
        // Mit Auffüllen hat der Wert die feste Länge
        doc.Variables[0].Padding = PaddingMode.Left;
        Assert.Empty(Engine(doc, Input("A", "ab")).Validate());
    }

    [Theory]
    [InlineData(AllowedCharacters.Hexadecimal, "0A9F", true)]
    [InlineData(AllowedCharacters.Hexadecimal, "0g", false)]
    [InlineData(AllowedCharacters.Code39, "ABC-1", true)]
    [InlineData(AllowedCharacters.Code39, "abc", false)]
    [InlineData(AllowedCharacters.Custom, "XYX", true)]
    [InlineData(AllowedCharacters.Custom, "XYZ", false)]
    public void Erlaubte_Zeichen(AllowedCharacters allowed, string input, bool ok)
    {
        var doc = Doc(new PromptVariable { Name = "A", Allowed = allowed, CustomCharacters = "XY" });
        var errors = Messages(Engine(doc, Input("A", input)).Validate());
        if (ok) Assert.Empty(errors);
        else Assert.StartsWith("„A“: Der Wert hat ein ungültiges Format", Assert.Single(errors));
    }

    [Theory]
    [InlineData(InputDataType.Text, "b", "a", "c", null)]
    [InlineData(InputDataType.Text, "d", "a", "c", "Maximum")]
    [InlineData(InputDataType.Integer, "9", "2", "10", null)]
    [InlineData(InputDataType.Integer, "11", "2", "10", "Maximum")]
    [InlineData(InputDataType.Integer, "1", "2", "10", "Minimum")]
    [InlineData(InputDataType.Number, "2,5", "1.5", "3", null)]
    [InlineData(InputDataType.Number, "3,5", "1.5", "3", "Maximum")]
    [InlineData(InputDataType.Date, "01.12.2026", "2026-11-01", "2026-12-31", null)]
    [InlineData(InputDataType.Date, "01.01.2027", "2026-11-01", "2026-12-31", "Maximum")]
    [InlineData(InputDataType.Time, "08:30", "08:00", "17:00", null)]
    [InlineData(InputDataType.Time, "07:59", "08:00", "17:00", "Minimum")]
    public void Wertebereich_je_Datentyp(InputDataType type, string input, string min, string max, string? violated)
    {
        var prompt = new PromptVariable { Name = "A", DataType = type, Minimum = min, Maximum = max, InputFormat = type == InputDataType.Time ? "HH:mm" : null };
        var errors = Messages(Engine(Doc(prompt), Input("A", input)).Validate());
        if (violated is null) Assert.Empty(errors);
        else Assert.Contains(errors, e => e.Contains("außerhalb des Bereichs, das " + violated, StringComparison.Ordinal));
    }

    [Fact]
    public void Designfehler_der_Grenzen_und_Einstellungen()
    {
        var doc = Doc(
            new PromptVariable { Name = "A", Minimum = "", Maximum = " " },
            new PromptVariable { Name = "B", Minimum = "10", Maximum = "2" },
            new PromptVariable { Name = "C", FixedLength = true },
            new PromptVariable { Name = "D", Allowed = AllowedCharacters.Custom },
            new PromptVariable { Name = "E", Padding = PaddingMode.Left },
            new PromptVariable { Name = "F", Culture = "xx-YY-ZZ" },
            new PromptVariable { Name = "G", MaxLength = 3, MinLength = 5 });
        var errors = Messages(Engine(doc).Validate());
        Assert.Contains("Variable „A“: Das Minimum ist eingeschaltet, aber leer.", errors);
        Assert.Contains("Variable „A“: Das Maximum ist eingeschaltet, aber leer.", errors);
        Assert.Contains("Variable „B“: Das Maximum „2“ ist kleiner als das Minimum „10“.", errors);
        Assert.Contains("Variable „C“: Eine feste Länge braucht eine Länge.", errors);
        Assert.Contains("Variable „D“: Der eigene Zeichenvorrat ist leer.", errors);
        Assert.Contains("Variable „E“: Auffüllen braucht eine Höchstlänge.", errors);
        Assert.Contains("Variable „F“: Die Sprache „xx-YY-ZZ“ ist unbekannt.", errors);
        Assert.Contains("Variable „G“: Die Mindestlänge 5 ist größer als die Höchstlänge.", errors);
    }

    [Fact]
    public void Pruefreihenfolge_Pflicht_vor_Bereich_vor_Laenge_vor_Format()
    {
        var doc = Doc(new PromptVariable { Name = "A", Required = true, MaxLength = 2, Allowed = AllowedCharacters.Digits, DataType = InputDataType.Integer, Maximum = "5" });
        Assert.Equal(["„A“ braucht eine Eingabe."], Messages(Engine(doc, Input("A", " ")).Validate()).Take(1));
        var errors = Messages(Engine(doc, Input("A", "123")).Validate());
        Assert.Equal(2, errors.Length);
        Assert.Contains("Maximum", errors[0], StringComparison.Ordinal);
        Assert.Contains("höchstens 2", errors[1], StringComparison.Ordinal);
        // Format nach Länge
        var format = Messages(Engine(doc, Input("A", "1a")).Validate());
        Assert.Equal(["Die Eingabe für „A“ darf nur die Ziffern 0–9 enthalten.", "„A“: „1a“ ist keine ganze Zahl."], format);
    }

    [Fact]
    public void Pflichtpruefung_laesst_sich_ueberspringen()
    {
        var doc = Doc(new PromptVariable { Name = "A", Required = true });
        Assert.Single(Engine(doc).Validate());
        Assert.Empty(Engine(doc, context: new DataContext { Options = new DataEngineOptions { SkipRequiredCheck = true } }).Validate());
    }

    [Fact]
    public void Datum_und_Uhrzeit_mit_Eingabe_und_Ausgabeformat()
    {
        var doc = Doc(
            new PromptVariable { Name = "D", DataType = InputDataType.Date, InputFormat = "dd.MM.yyyy", OutputFormat = "yyyy-MM-dd" },
            new PromptVariable { Name = "T", DataType = InputDataType.Time, InputFormat = "HH:mm", OutputFormat = "h:mm {AM,PM}" },
            new PromptVariable { Name = "Jetzt", DataType = InputDataType.Date, DefaultValue = ".", OutputFormat = "dd.MM.yy" },
            new PromptVariable { Name = "Frei", DataType = InputDataType.Date });
        var engine = Engine(doc, new Dictionary<string, string> { ["D"] = "24.12.2026", ["T"] = "18:05", ["Frei"] = "3.4.2026" });
        Assert.Equal("2026-12-24", Value(engine, "D"));
        Assert.Equal("6:05 PM", Value(engine, "T"));
        Assert.Equal("28.11.26", Value(engine, "Jetzt"));
        Assert.Equal("3.4.2026", Value(engine, "Frei")); // ohne Ausgabeformat wie eingegeben
        Assert.Empty(engine.Validate());

        var wrong = Engine(doc, new Dictionary<string, string> { ["D"] = "2026-12-24" });
        Assert.Equal(["„D“: „2026-12-24“ ist kein Datum (Format „dd.MM.yyyy“)."], Messages(wrong.Validate()));
    }

    [Fact]
    public void Ausgabesprache_je_Variable()
    {
        var doc = Doc(
            new DateTimeVariable { Name = "Fr", Format = "dddd d MMMM", Culture = "fr-FR" },
            new DateTimeVariable { Name = "En", Format = "dddd d MMMM", Culture = "en-GB" });
        var engine = Engine(doc);
        Assert.Equal("samedi 28 novembre", Value(engine, "Fr"));
        Assert.Equal("Saturday 28 November", Value(engine, "En"));
    }

    [Fact]
    public void Gleitkomma_und_Waehrung_mit_getrennten_Formaten()
    {
        var doc = Doc(
            new PromptVariable { Name = "Preis", DataType = InputDataType.Currency, OutputNumberFormat = new NumberFormatSettings { Decimals = 2, CurrencySymbol = "EUR", PositivePattern = "n $" } },
            new PromptVariable { Name = "Gewicht", DataType = InputDataType.Number, InputNumberFormat = new NumberFormatSettings { DecimalSeparator = "." }, OutputNumberFormat = new NumberFormatSettings { Decimals = 3, DecimalSeparator = "," } },
            new PromptVariable { Name = "Roh", DataType = InputDataType.Number });
        var engine = Engine(doc, new Dictionary<string, string> { ["Preis"] = "12,5 €", ["Gewicht"] = "1.25", ["Roh"] = "7,25" });
        Assert.Equal("12,50 EUR", Value(engine, "Preis"));
        Assert.Equal("1,250", Value(engine, "Gewicht"));
        Assert.Equal("7,25", Value(engine, "Roh"));
        Assert.Empty(engine.Validate());
        Assert.Equal(["„Roh“: „sieben“ ist keine Zahl."], Messages(Engine(doc, new Dictionary<string, string> { ["Roh"] = "sieben" }).Validate()));
    }

    [Fact]
    public void Laenge_zaehlt_bei_Zahlen_nur_Ziffern()
    {
        var doc = Doc(new PromptVariable { Name = "Z", DataType = InputDataType.Number, MaxLength = 4 });
        Assert.Empty(Engine(doc, Input("Z", "-12,34")).Validate());
        Assert.Single(Engine(doc, Input("Z", "123,45")).Validate());
    }

    [Fact]
    public void Auswahlliste_nur_Werte_aus_der_Liste()
    {
        var doc = Doc(new PromptVariable { Name = "Farbe", Choices = ["rot", "grün"], ChoicesOnly = true });
        Assert.Empty(Engine(doc, Input("Farbe", "grün")).Validate());
        Assert.Equal(["„Farbe“: „blau“ ist keiner der Werte der Auswahlliste."], Messages(Engine(doc, Input("Farbe", "blau")).Validate()));
        doc.Variables[0] = new PromptVariable { Name = "Farbe", Choices = ["rot"] };
        Assert.Empty(Engine(doc, Input("Farbe", "blau")).Validate()); // Liste als Vorschlag
    }

    [Fact]
    public void Abfragereihenfolge_und_abgefragte_Variablen()
    {
        var doc = new LabelDocument
        {
            Variables =
            [
                new PromptVariable { Name = "C", PromptOrder = 3 },
                new PromptVariable { Name = "Still", AskAtPrint = false },
                new PromptVariable { Name = "A", PromptOrder = 1 },
                new CounterVariable { Name = "Nr", PromptForStart = true },
                new CounterVariable { Name = "Fest" },
                new PromptVariable { Name = "B", PromptOrder = 2 },
            ],
        };
        Assert.Equal(["A", "B", "C", "Nr"], LabelDataEngine.PromptedVariables(doc).Select(v => v.Name));
    }

    [Fact]
    public void Verknuepfte_Datenquelle_folgt_dem_Wert()
    {
        var doc = Doc("{Kopie}", [new PromptVariable { Name = "Artikel", DefaultValue = "4711" }, new ConstantVariable { Name = "Kopie", Value = "Art. {Artikel}<CR>", MaxLength = 20, Prefix = "[" }]);
        var engine = Engine(doc);
        Assert.Equal("[Art. 4711\r", Value(engine, "Kopie"));
        Assert.Empty(engine.Validate());
    }
}
