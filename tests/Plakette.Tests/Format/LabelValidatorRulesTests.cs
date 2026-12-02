// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;

namespace Plakette.Tests.Format;

/// <summary>Prüfregeln des Formats 0.2 (LabelValidator.Validate).</summary>
public sealed class LabelValidatorRulesTests
{
    private static List<ValidationIssue> Validate(LabelDocument document) => [.. LabelValidator.Validate(LabelValidator.Normalize(document))];

    private static RectangleItem Box(string id) => new() { Id = id, Name = id };

    [Fact]
    public void Leeres_und_0_1_Dokument_ohne_Befund()
    {
        Assert.Empty(Validate(new LabelDocument()));
        Assert.Empty(Validate(LabelFile.Deserialize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Format", "Golden", "v1", "variables.plakette")))));
    }

    [Fact]
    public void Zyklen_der_relativen_Position_sind_Fehler_am_Objekt()
    {
        var a = Box("a");
        a.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "b" };
        var b = Box("b");
        b.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "c" };
        var c = Box("c");
        c.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "a" };
        var y = Box("y");
        y.RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "y" };

        var issues = Validate(new LabelDocument { Items = [a, b, c, y] });

        Assert.Equal(["a", "b", "c", "y"], issues.Where(i => i.Code == "item.reference.cycle").Select(i => i.ItemId).Order());
        Assert.All(issues, i => Assert.Equal(IssueSeverity.Error, i.Severity));
    }

    [Fact]
    public void Bezug_muss_im_selben_Behaelter_liegen()
    {
        var child = Box("kind");
        child.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "aussen" };
        var noId = Box("ohne");
        noId.RelativeY = new VerticalPlacement { Reference = PositionReference.Object };
        var document = new LabelDocument { Items = [Box("aussen"), new GroupItem { Id = "g", Items = [child] }, noId] };

        var issues = Validate(document);

        var missing = Assert.Single(issues, i => i.Code == "item.reference.unknown");
        Assert.Equal("kind", missing.ItemId);
        Assert.Equal("Objekt „kind“: Das Bezugsobjekt „aussen“ der relativen Position gibt es auf dieser Seite bzw. in dieser Gruppe nicht.", missing.Message);
        Assert.Contains(issues, i => i.Code == "item.required" && i.ItemId == "ohne" && i.Message == "„ohne“: Die Angabe „relativeY.objectId“ fehlt.");
    }

    [Fact]
    public void Doppelte_Objektnamen_sind_eine_Warnung_am_weiteren_Objekt()
    {
        var back = new LabelPage { Id = "back", Side = PageSide.Back, Items = [new TextItem { Id = "r", Name = "preis" }] };
        var document = new LabelDocument { Items = [Box("a"), new TextItem { Id = "p", Name = "Preis" }, new GroupItem { Id = "g", Items = [new TextItem { Id = "k", Name = " PREIS " }] }, new TextItem { Id = "o1" }, new TextItem { Id = "o2" }] };
        document.PrimaryLabel.Pages.Add(back);

        var issues = Validate(document).Where(i => i.Code == "item.name.duplicate").ToList();

        // Alle Seiten und Gruppen, ohne Groß-/Kleinschreibung; das erste Objekt mit dem Namen und Objekte ohne Namen bleiben ohne Befund
        Assert.Equal(["k", "r"], issues.Select(i => i.ItemId).Order());
        Assert.All(issues, i => Assert.Equal(IssueSeverity.Warning, i.Severity));
        Assert.Equal("Mehrere Objekte heißen „PREIS“; Befehle, die ein Objekt über seinen Namen suchen, nehmen das erste.", issues.Single(i => i.ItemId == "k").Message);
    }

    [Fact]
    public void Ebene_muss_es_auf_der_Seite_geben()
    {
        var item = Box("a");
        item.LayerId = "fehlt";
        var issue = Assert.Single(Validate(new LabelDocument { Items = [item] }));
        Assert.Equal(("item.layer.unknown", "a"), (issue.Code, issue.ItemId));
    }

    [Fact]
    public void Zyklen_ueber_Funktionen_und_Verknuepfungen_mit_Objekten()
    {
        var document = new LabelDocument { Items = [new TextItem { Id = "t", Name = "Titel", Content = "{Kopie}" }] };
        document.PrimaryLabel.Functions =
        [
            new ObjectLinkFunction { Name = "Kopie", ObjectId = "t" },
            new ConcatenateFunction { Name = "A", Parts = ["{B}"] },
            new ConcatenateFunction { Name = "B", Parts = ["{A}", "x"] },
            new ConcatenateFunction { Name = "Frei", Parts = ["{A}"] },
        ];

        var cycles = Validate(document).Where(i => i.Code == "data.cycle").ToList();

        Assert.Equal(["A", "B", "Kopie"], cycles.Where(i => i.DataSource is not null).Select(i => i.DataSource).Order());
        Assert.Equal("t", Assert.Single(cycles, i => i.ItemId is not null).ItemId);
    }

    [Fact]
    public void Namen_teilen_sich_einen_Namensraum()
    {
        var document = new LabelDocument { Variables = [new PromptVariable { Name = "X" }, new PromptVariable { Name = "1x" }] };
        document.PrimaryLabel.Functions = [new FormulaFunction { Name = "x", Expression = "1" }];
        document.PrimaryLabel.Databases = [new DatabaseSource { Name = "X", Connection = new DatabaseConnection { FilePath = "a.csv" } }];

        var issues = Validate(document);

        Assert.Equal(2, issues.Count(i => i.Code == "data.name.duplicate"));
        Assert.Single(issues, i => i.Code == "data.name.invalid" && i.DataSource == "1x");
    }

    [Fact]
    public void Verweise_auf_Datenquellen_Formulare_und_Dateien()
    {
        var document = new LabelDocument
        {
            StartFormId = "fehlt",
            Variables = [new CounterVariable { Name = "N", ResetOnChangeOf = "Fehlt" }],
            Items = [new TextItem { Id = "t", Name = "T", Content = "{Unbekannt} {Artikel.Nummer}" }, new ImageItem { Id = "i", Name = "I", ImageBase64 = "", AssetId = "zz" }],
        };
        document.PrimaryLabel.PrintFormId = "auch";
        document.PrimaryLabel.Functions = [new SubstringFunction { Name = "S", Input = "{Weg}" }];
        document.PrimaryLabel.Databases = [new DatabaseSource { Name = "Artikel", Connection = new DatabaseConnection { FilePath = "a.csv" }, Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nummer" }] }] }];

        var codes = Validate(document).Select(i => (i.Code, i.ItemId ?? i.DataSource)).ToList();

        Assert.Contains(("doc.startForm", null), codes);
        Assert.Contains(("label.printForm", null), codes);
        Assert.Contains(("data.reference.unknown", "N"), codes);
        Assert.Contains(("data.reference.unknown", "S"), codes);
        Assert.Contains(("item.placeholder", "t"), codes);
        Assert.Contains(("item.asset.unknown", "i"), codes);
        // {Artikel.Nummer} ist ein Feld der Datenbank
        Assert.Single(codes, c => c == ("item.placeholder", "t"));
    }

    [Fact]
    public void Pflichtangaben_der_Objekte_und_Funktionen()
    {
        var document = new LabelDocument
        {
            Items =
            [
                new ImageItem { Id = "bild", ImageBase64 = "" },
                new SymbolItem { Id = "sym" },
                new PolygonItem { Id = "poly", Points = [new(0, 0), new(1, 1)] },
                new TableItem { Id = "tab" },
                new RectangleItem { Id = "leer", OutlineStyle = LineStyle.None },
                new RfidTagItem { Id = "rfid" },
            ],
        };
        document.PrimaryLabel.Functions =
        [
            new LinearFunction { Name = "L", Input = "1", Operation = LinearOperation.DivideAdd, Factor = 0 },
            new Gs1Function { Name = "G", Elements = [new Gs1Element { Ai = "0x" }] },
            new FormulaFunction { Name = "F" },
            new ObjectLinkFunction { Name = "O", ObjectId = "weg" },
        ];

        var issues = Validate(document);

        foreach (var id in new[] { "bild", "poly", "tab", "rfid" })
            Assert.Contains(issues, i => i.Code == "item.required" && i.ItemId == id);
        Assert.Equal(2, issues.Count(i => i.Code == "item.required" && i.ItemId == "sym"));
        Assert.Contains(issues, i => i.Code == "item.noStyle" && i.ItemId == "leer");
        Assert.Contains(issues, i => i.Code == "data.linear.divideByZero" && i.DataSource == "L");
        Assert.Contains(issues, i => i.Code == "data.required" && i.DataSource == "G");
        Assert.Contains(issues, i => i.Code == "data.required" && i.DataSource == "F");
        Assert.Contains(issues, i => i.Code == "data.reference.unknown" && i.DataSource == "O");
    }

    [Fact]
    public void Datenbanken_ohne_Geheimnisse_und_mit_Verbindung()
    {
        var document = new LabelDocument();
        document.PrimaryLabel.Databases =
        [
            new DatabaseSource { Name = "Erp", Kind = DatabaseKind.SqlServer, Connection = new DatabaseConnection { Server = "sql", Parameters = new(StringComparer.Ordinal) { ["Password"] = "geheim", ["Encrypt"] = "true" } } },
            new DatabaseSource { Name = "Ohne", Kind = DatabaseKind.Odbc, Connection = new DatabaseConnection { Authentication = DatabaseAuthentication.CredentialStore } },
            new DatabaseSource { Name = "Import", Kind = DatabaseKind.Access, NeedsReconnect = true, Sort = [new SortField { Field = "Fehlt" }], Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }] }] },
        ];
        document.PrimaryLabel.DatabaseLinks = [new DatabaseLink { Master = "Import", MasterField = "Nr", Detail = "Weg", DetailField = "Nr" }];

        var issues = Validate(document);

        var secret = Assert.Single(issues, i => i.Code == "database.secret");
        Assert.DoesNotContain("geheim", secret.Message, StringComparison.Ordinal);
        Assert.Equal("Datenbank „Erp“: Der Parameter „Password“ sieht nach einem Geheimnis aus; Passwörter gehören nicht in die Datei.", secret.Message);
        Assert.Equal(2, issues.Count(i => i.Code == "data.required" && i.DataSource == "Ohne"));
        var reconnect = Assert.Single(issues, i => i.Code == "database.reconnect");
        Assert.Equal(IssueSeverity.Warning, reconnect.Severity);
        Assert.Contains(issues, i => i.Code == "database.field.unknown" && i.DataSource == "Import");
        Assert.Contains(issues, i => i.Code == "database.link");
    }

    [Fact]
    public void Doppelte_Seiten_und_falsche_Kennung_einer_Datei()
    {
        var document = new LabelDocument { Assets = [new LabelAsset { Id = "falsch", Data = "AQID" }] };
        document.PrimaryLabel.Pages.Add(new LabelPage { Id = "zwei" });

        var issues = Validate(document);

        Assert.Contains(issues, i => i.Code == "label.page.duplicate");
        Assert.Contains(issues, i => i.Code == "doc.asset.id" && i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void Formel_Engine_prueft_Formeln_wenn_es_sie_gibt()
    {
        // Die eingebaute Formel-Engine (B8) ist Standard; ein Ersatz über FormulaEngines.Use würde parallele Tests stören
        var document = new LabelDocument();
        document.PrimaryLabel.Functions = [new FormulaFunction { Name = "F", Expression = "[G] +" }, new FormulaFunction { Name = "G", Expression = "[K] & 1" }, new FormulaFunction { Name = "K", Expression = "LEN([G])" }];
        var issues = Validate(document);
        Assert.Contains(issues, i => i.Code == "data.formula" && i.DataSource == "F");
        Assert.DoesNotContain(issues, i => i.Code == "data.formula" && i.DataSource != "F");
        Assert.Equal(["G", "K"], issues.Where(i => i.Code == "data.cycle").Select(i => i.DataSource).Order());
        Assert.NotNull(FakeEngine.Instance.Check("[x]", ["x"]));
    }

    private sealed class FakeEngine : IFormulaEngine
    {
        public static FakeEngine Instance { get; } = new();

        public FormulaCheck Check(string expression, IReadOnlyCollection<string> knownNames) =>
            new(expression.EndsWith('+') ? "Ausdruck unvollständig" : null,
                [.. System.Text.RegularExpressions.Regex.Matches(expression, @"\[(\w+)\]").Select(m => m.Groups[1].Value)]);

        public FormulaResult Evaluate(string expression, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken) => new("", null);
    }
}
