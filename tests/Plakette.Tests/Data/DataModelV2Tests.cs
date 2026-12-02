// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.Data;

/// <summary>Daten-Engine mit dem Datenmodell 0.2: gemeinsamer Namensraum, was noch nicht ausgewertet wird, Bedingungen.</summary>
public sealed class DataModelV2Tests
{
    private static readonly FixedClock s_clock = new(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));

    private static LabelDataEngine Engine(LabelDocument document) =>
        new(document, new Dictionary<string, string>(), new Dictionary<string, long>(), s_clock);

    [Fact]
    public void Fester_Wert_wird_ausgewertet()
    {
        var document = new LabelDocument { Variables = [new ConstantVariable { Name = "Firma", Value = "ICT" }], Items = [new TextItem { Content = "{Firma}" }] };
        var engine = Engine(document);
        Assert.Empty(engine.Validate());
        Assert.Equal("ICT", engine.Resolve(0).Values["Firma"]);
    }

    [Fact]
    public void Datenbankfelder_sind_noch_nicht_ausgewertet_Funktionen_und_Sondervariablen_schon()
    {
        var document = new LabelDocument
        {
            Variables = [new SpecialVariable { Name = "Menge", Value = SpecialValue.Quantity }, new GlobalVariableReference { Name = "Serie" }],
            Items = [new TextItem { Content = "{Kette} {Artikel.Nummer} {Menge} {Serie}" }],
        };
        document.PrimaryLabel.Functions = [new ConcatenateFunction { Name = "Kette" }];
        document.PrimaryLabel.Databases = [new DatabaseSource { Name = "Artikel", Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nummer" }] }] }];

        var errors = Engine(document).Validate();

        Assert.Equal(
        [
            "Variable „Serie“: Die globalen Variablen sind nicht geladen (globale Variable „Serie“).",
            // B9: Datenbankfelder wertet die Engine aus; ohne geöffnete Datenbank ist das der Fehler
            "Die Datenbank „Artikel“ ist nicht geöffnet.",
        ], errors.Select(e => e.Message));
        Assert.Equal("Serie", errors[0].VariableName);
        var values = Engine(document).Resolve(0).Values;
        Assert.Equal("", values["Kette"]);
        Assert.Equal("1", values["Menge"]);
    }

    [Fact]
    public void Nicht_verwendete_Datenquellen_stoeren_nicht()
    {
        var document = new LabelDocument { Variables = [new PromptVariable { Name = "P", Prefix = "A-" }], Items = [new TextItem { Content = "fest" }] };
        document.PrimaryLabel.Functions = [new FormulaFunction { Name = "F", Expression = "1" }];
        Assert.Empty(Engine(document).Validate());
    }

    [Fact]
    public void Alle_Eigenschaften_der_Variablen_werden_ausgewertet()
    {
        // Seit B8 kennt die Engine jede Eigenschaft (DataSupport); ein Fall „noch nicht ausgewertet“ bleibt für künftige Felder
        var document = new LabelDocument
        {
            Variables = [new PromptVariable { Name = "P", Prefix = "A-" }, new CounterVariable { Name = "N", RolloverAtLimits = true, Maximum = "3" }, new DateTimeVariable { Name = "D", OffsetMonths = 1, Format = "yyyy-MM" }, new PromptVariable { Name = "H", Allowed = AllowedCharacters.Hexadecimal, DefaultValue = "0A" }],
            Items = [new TextItem { Content = "{P}{N}{D}{H}" }],
        };

        var engine = Engine(document);
        Assert.Empty(engine.Validate(5));
        Assert.Equal(["A-", "1", "2026-12", "0A"], new[] { "P", "N", "D", "H" }.Select(n => engine.Resolve(0).Values[n]));
        Assert.Equal("1", engine.Resolve(3).Values["N"]);
    }

    [Fact]
    public void Eigenschaften_der_Abfrage_aendern_den_Wert_nicht_und_gelten_als_ausgewertet()
    {
        var document = new LabelDocument
        {
            Variables = [new PromptVariable { Name = "P", PromptOrder = 3, RememberLastValue = true, SampleValue = "x", Choices = ["a"], AskAtPrint = false }],
            Items = [new TextItem { Content = "{P}" }],
        };
        Assert.Empty(Engine(document).Validate());
    }

    [Fact]
    public void Inhalte_in_Gruppen_und_Bedingungen_werden_geprueft()
    {
        var hidden = new TextItem { Id = "t", Name = "Kind", Content = "{Fehlt}" };
        var box = new RectangleItem { Id = "r", Name = "Box", Condition = new LabelCondition { Left = "{AuchFehlt}" } };
        var document = new LabelDocument { Items = [new GroupItem { Items = [hidden] }, box] };

        var errors = Engine(document).Validate();

        Assert.Equal([("t", "Objekt „Kind“: Unbekannte Variable „Fehlt“."), ("r", "Objekt „Box“: Unbekannte Variable „AuchFehlt“.")], errors.Select(e => (e.ItemId, e.Message)));
    }

    [Fact]
    public void Zaehler_in_einer_Bedingung_macht_jedes_Etikett_eigen()
    {
        var document = new LabelDocument
        {
            Variables = [new CounterVariable { Name = "N" }],
            Items = [new RectangleItem { Condition = new LabelCondition { Left = "{N}", Right = "2" } }],
        };
        Assert.True(Engine(document).DependsOnIndex);
    }

    [Theory]
    [InlineData(ConditionOperator.Equal, "a", "a", false, true)]
    [InlineData(ConditionOperator.Equal, "a", "A", false, false)]
    [InlineData(ConditionOperator.Equal, "a", "A", true, true)]
    [InlineData(ConditionOperator.NotEqual, "a", "b", false, true)]
    [InlineData(ConditionOperator.Empty, "", "x", false, true)]
    [InlineData(ConditionOperator.NotEmpty, "", "x", false, false)]
    [InlineData(ConditionOperator.Contains, "Hallo", "all", false, true)]
    [InlineData(ConditionOperator.NotContains, "Hallo", "x", false, true)]
    public void Bedingungen_vergleichen_Text(ConditionOperator op, string left, string right, bool ignoreCase, bool expected)
    {
        var data = new ResolvedLabel(new Dictionary<string, string> { ["L"] = left });
        var condition = new LabelCondition { Left = "{L}", Operator = op, Right = right, IgnoreCase = ignoreCase };
        Assert.Equal(expected, ConditionEvaluator.Evaluate(condition, data, out var error));
        Assert.Null(error);
        Assert.True(ConditionEvaluator.Evaluate(null, data, out _));
    }

    [Fact]
    public void Platzhalter_fuer_Datenbankfelder()
    {
        Assert.True(Template.IsValidReference("Artikel.Nummer"));
        Assert.False(Template.IsValidReference("a.b.c"));
        Assert.False(Template.IsValidReference(".b"));
        Assert.Equal(["Artikel.Nummer"], Template.Parse("{Artikel.Nummer}").ReferencedNames);
        Assert.False(Template.Parse("{a.}").IsValid);
    }
}
