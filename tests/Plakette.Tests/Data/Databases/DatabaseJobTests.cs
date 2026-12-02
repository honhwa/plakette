// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;

namespace Plakette.Tests.Data.Databases;

/// <summary>
/// Der Plan eines Auftrags: Datensatzauswahl (alle, erster, letzter, gewählte, genau einer, Suche), Überspringen, Kopien je
/// Datensatz (fest, aus Feld, 0), gleicher Datensatz, Sammeln, Verknüpfungen, mehrere Datenbanken, Fehler – und die Werte
/// in der Daten-Engine.
/// </summary>
public sealed class DatabaseJobTests
{
    private static readonly IReadOnlyDictionary<string, string> NoValues = new Dictionary<string, string>();
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(1));

    private static DatabaseSource Source(string name, params string[] fields) => new()
    {
        Name = name,
        Connection = new DatabaseConnection { FilePath = name + ".csv" },
        Tables = [new DatabaseTable { Fields = fields.Select(f => new DatabaseField { Name = f }).ToList() }],
    };

    private static RecordSet Records(string[] columns, params string?[][] rows) => new(columns, rows);

    private static readonly RecordSet ArticleRows = Records(["Nr", "Name", "Menge"],
        ["001", "Schraube", "2"], ["002", "Mutter", "0"], ["003", "Scheibe", "1"]);

    private static (LabelDocument Document, DatabaseData Data) Label(DatabaseSource source, RecordSet records, string content = "{Artikel.Nr} {Artikel.Name}")
    {
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [source];
        document.Items.Add(new TextItem { Id = "0000000a", Name = "Zeile", Content = content });
        return (document, DatabaseData.From([new LoadedDatabase(source, records, null, null)]));
    }

    private static List<string> Numbers(DatabaseJob job) =>
        Enumerable.Range(0, job.LabelCount).Select(i => job.Label(i)!.Values["Artikel.Nr"]).ToList();

    [Fact]
    public void Alle_Datensaetze_je_einer_ein_Etikett()
    {
        var (document, data) = Label(Source("Artikel", "Nr", "Name", "Menge"), ArticleRows);
        var job = DatabaseJob.Build(document, data, NoValues, null);
        Assert.Empty(job.Errors);
        Assert.True(job.DrivesQuantity);
        Assert.Equal(["001", "002", "003"], Numbers(job));
        Assert.Equal(1, job.Label(1)!.Records["Artikel"]);
    }

    [Theory]
    [InlineData(RecordSelectionMode.First, 0, new[] { "001" })]
    [InlineData(RecordSelectionMode.Last, 0, new[] { "003" })]
    [InlineData(RecordSelectionMode.All, 1, new[] { "002", "003" })]
    [InlineData(RecordSelectionMode.First, 2, new[] { "003" })]
    public void Modus_und_Ueberspringen(RecordSelectionMode mode, int skip, string[] expected)
    {
        var source = Source("Artikel", "Nr", "Name", "Menge");
        source.Records = new RecordSelection { Mode = mode, Skip = skip };
        var (document, data) = Label(source, ArticleRows);
        Assert.Equal(expected, Numbers(DatabaseJob.Build(document, data, NoValues, null)));
    }

    [Fact]
    public void Ueberspringen_ueber_die_Zahl_der_Datensaetze_und_leere_Datenbank_sind_Fehler()
    {
        var source = Source("Artikel", "Nr", "Name", "Menge");
        source.Records = new RecordSelection { Skip = 3 };
        var (document, data) = Label(source, ArticleRows);
        var job = DatabaseJob.Build(document, data, NoValues, null);
        Assert.Equal("Datenbank „Artikel“: Nach 3 übersprungenen Datensätzen bleibt nichts zu drucken (nur 3 Datensätze).", Assert.Single(job.Errors).Message);
        Assert.Equal("Artikel", job.Errors[0].VariableName);

        var (empty, emptyData) = Label(Source("Artikel", "Nr"), Records(["Nr"]));
        Assert.Equal("Die Datenbank „Artikel“ hat keine Datensätze; es wird nichts gedruckt.", Assert.Single(DatabaseJob.Build(empty, emptyData, NoValues, null).Errors).Message);
    }

    [Fact]
    public void Auswahl_beim_Druck_geht_vor_und_Modus_ausgewaehlte_verlangt_sie()
    {
        var source = Source("Artikel", "Nr", "Name", "Menge");
        source.Records = new RecordSelection { Mode = RecordSelectionMode.Selected, Skip = 2 };
        var (document, data) = Label(source, ArticleRows);
        Assert.Equal("Datenbank „Artikel“: Wählen Sie die Datensätze, die gedruckt werden sollen.", Assert.Single(DatabaseJob.Build(document, data, NoValues, null).Errors).Message);

        var selections = new Dictionary<string, DatabaseSelection>(StringComparer.OrdinalIgnoreCase) { ["artikel"] = new() { Rows = [2, 0, 7] } };
        Assert.Equal(["003", "001"], Numbers(DatabaseJob.Build(document, data, NoValues, selections)));

        source.Records.Mode = RecordSelectionMode.SingleSelected;
        Assert.Contains("Genau ein Datensatz", Assert.Single(DatabaseJob.Build(document, data, NoValues, selections).Errors).Message);
        selections["artikel"] = new() { Rows = [1] };
        Assert.Equal(["002"], Numbers(DatabaseJob.Build(document, data, NoValues, selections)));
        selections["artikel"] = new() { Rows = [] };
        Assert.Contains("kein Datensatz ausgewählt", Assert.Single(DatabaseJob.Build(document, data, NoValues, selections).Errors).Message);
    }

    [Fact]
    public void Nachschlagen_per_Scan_im_Suchfeld()
    {
        var source = Source("Artikel", "Nr", "Name", "Menge");
        source.SearchField = "Nr";
        var (document, data) = Label(source, ArticleRows);
        var found = DatabaseJob.Build(document, data, NoValues, new Dictionary<string, DatabaseSelection> { ["Artikel"] = new() { Search = " 002 " } });
        Assert.Equal(["002"], Numbers(found));
        var missing = DatabaseJob.Build(document, data, NoValues, new Dictionary<string, DatabaseSelection> { ["Artikel"] = new() { Search = "999" } });
        Assert.Equal("Datenbank „Artikel“: Kein Datensatz mit „999“ im Feld „Nr“.", Assert.Single(missing.Errors).Message);
        Assert.Equal([0], DatabaseJob.Search(source, ArticleRows, "001"));
    }

    [Fact]
    public void Kopien_je_Datensatz_fest_aus_Feld_0_ueberspringt_und_beim_Druck_geaendert()
    {
        var source = Source("Artikel", "Nr", "Name", "Menge");
        source.Records = new RecordSelection { CopiesPerRecord = "{Artikel.Menge}" };
        var (document, data) = Label(source, ArticleRows);
        Assert.Equal(["001", "001", "003"], Numbers(DatabaseJob.Build(document, data, NoValues, null)));

        source.Records.CopiesPerRecord = "2";
        Assert.Equal(6, DatabaseJob.Build(document, data, NoValues, null).LabelCount);

        source.Records.CopiesPerRecord = "{Kopien}";
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Kopien"] = "3" };
        Assert.Equal(9, DatabaseJob.Build(document, data, values, null).LabelCount);

        source.Records.CopiesChangeableAtPrint = true;
        Assert.Equal(3, DatabaseJob.Build(document, data, values, new Dictionary<string, DatabaseSelection> { ["Artikel"] = new() { Copies = 1 } }).LabelCount);

        source.Records.CopiesChangeableAtPrint = false;
        source.Records.CopiesPerRecord = "{Artikel.Name}";
        Assert.Equal("Datenbank „Artikel“: Etiketten je Datensatz „Schraube“ (Datensatz 1) ist keine ganze Zahl von 0 bis 99999.", DatabaseJob.Build(document, data, values, null).Errors[0].Message);

        source.Records.CopiesPerRecord = "0";
        Assert.Equal("Die Datenbanken ergeben keine Etiketten (jeder Datensatz hat 0 Etiketten).", Assert.Single(DatabaseJob.Build(document, data, values, null).Errors).Message);
    }

    [Fact]
    public void Gleicher_Datensatz_fuer_den_ganzen_Auftrag_bestimmt_die_Menge_nicht()
    {
        var source = Source("Artikel", "Nr", "Name", "Menge");
        source.Records = new RecordSelection { SameRecordForJob = true, Skip = 1 };
        var (document, data) = Label(source, ArticleRows);
        var job = DatabaseJob.Build(document, data, NoValues, null);
        Assert.False(job.DrivesQuantity);
        Assert.Equal(0, job.LabelCount);
        Assert.Equal("002", job.Label(0)!.Values["Artikel.Nr"]);
        Assert.Equal("002", job.Label(41)!.Values["Artikel.Nr"]);
    }

    [Theory]
    [InlineData(false, null, new[] { "001, 002, 003" })]
    [InlineData(false, 2, new[] { "001, 002" })]
    [InlineData(true, 2, new[] { "001, 002", "003" })]
    public void Datensaetze_sammeln(bool span, int? limit, string[] expected)
    {
        var source = Source("Artikel", "Nr", "Name", "Menge");
        source.Records = new RecordSelection { Collect = new CollectRecords { SpanLabels = span, Limit = limit } };
        var (document, data) = Label(source, ArticleRows);
        Assert.Equal(expected, Numbers(DatabaseJob.Build(document, data, NoValues, null)));
    }

    [Fact]
    public void Verknuepfung_je_Kopf_die_passenden_Details_ohne_Treffer_leer()
    {
        var head = Source("Auftrag", "Nr", "Kunde");
        var detail = Source("Pos", "Auftrag", "Artikel");
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [head, detail];
        document.PrimaryLabel.DatabaseLinks = [new DatabaseLink { Master = "Auftrag", MasterField = "Nr", Detail = "Pos", DetailField = "Auftrag" }];
        var data = DatabaseData.From([
            new LoadedDatabase(head, Records(["Nr", "Kunde"], ["1", "Meier"], ["2.0", "Schulz"], ["3", "Leer"]), null, null),
            new LoadedDatabase(detail, Records(["Auftrag", "Artikel"], ["1", "A"], ["2", "B"], ["1", "C"]), null, null),
        ]);
        var job = DatabaseJob.Build(document, data, NoValues, null);
        Assert.Empty(job.Errors);
        Assert.Equal([("Meier", "A"), ("Meier", "C"), ("Schulz", "B"), ("Leer", "")],
            Enumerable.Range(0, job.LabelCount).Select(i => (job.Label(i)!.Values["Auftrag.Kunde"], job.Label(i)!.Values["Pos.Artikel"])));

        detail.Records = new RecordSelection { Collect = new CollectRecords { Delimiter = "+" } };
        var collected = DatabaseJob.Build(document, data, NoValues, null);
        Assert.Equal(["A+C", "B", ""], Enumerable.Range(0, collected.LabelCount).Select(i => collected.Label(i)!.Values["Pos.Artikel"]));
    }

    [Fact]
    public void Mehrere_Hauptquellen_laufen_nebeneinander_die_kleinste_Zahl_gewinnt()
    {
        var a = Source("Artikel", "Nr");
        var b = Source("Lager", "Ort");
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [a, b];
        var data = DatabaseData.From([
            new LoadedDatabase(a, Records(["Nr"], ["1"], ["2"], ["3"]), null, null),
            new LoadedDatabase(b, Records(["Ort"], ["X"], ["Y"]), null, null),
        ]);
        var job = DatabaseJob.Build(document, data, NoValues, null);
        Assert.Equal(2, job.LabelCount);
        Assert.Equal(("2", "Y"), (job.Label(1)!.Values["Artikel.Nr"], job.Label(1)!.Values["Lager.Ort"]));
    }

    [Fact]
    public void Ladefehler_und_Kreis_aus_Verknuepfungen_verhindern_den_Druck()
    {
        var a = Source("Artikel", "Nr");
        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [a];
        var failed = DatabaseJob.Build(document, DatabaseData.From([new LoadedDatabase(a, null, "Die Datei „x“ wurde nicht gefunden.", DatabaseErrorKind.FileNotFound)]), NoValues, null);
        Assert.Equal("Datenbank „Artikel“: Die Datei „x“ wurde nicht gefunden.", Assert.Single(failed.Errors).Message);
        Assert.Equal("Die Datenbank „Artikel“ ist nicht geöffnet.", Assert.Single(DatabaseJob.Build(document, DatabaseData.Empty, NoValues, null).Errors).Message);

        var b = Source("Lager", "Nr");
        document.PrimaryLabel.Databases = [a, b];
        document.PrimaryLabel.DatabaseLinks = [new DatabaseLink { Master = "Artikel", MasterField = "Nr", Detail = "Lager", DetailField = "Nr" }, new DatabaseLink { Master = "Lager", MasterField = "Nr", Detail = "Artikel", DetailField = "Nr" }];
        var cycle = DatabaseJob.Build(document, DatabaseData.From([new LoadedDatabase(a, Records(["Nr"], ["1"]), null, null), new LoadedDatabase(b, Records(["Nr"], ["1"]), null, null)]), NoValues, null);
        Assert.Contains("Kreis", Assert.Single(cycle.Errors).Message);
    }

    [Theory]
    [InlineData("1", "1.0", true)]
    [InlineData("A1", "a1 ", true)]
    [InlineData("01", "1", true)]
    [InlineData("1", "2", false)]
    [InlineData(null, "1", false)]
    public void Schluessel_vergleichen(string? a, string b, bool same) => Assert.Equal(same, DatabaseJob.SameKey(a, b));

    // ================= Daten-Engine =================

    [Fact]
    public void Engine_setzt_die_Werte_je_Etikett_ein_und_haengt_vom_Index_ab()
    {
        var (document, data) = Label(Source("Artikel", "Nr", "Name", "Menge"), ArticleRows);
        var job = DatabaseJob.Build(document, data, NoValues, null);
        var engine = new LabelDataEngine(document, NoValues, new Dictionary<string, long>(), new FixedClock(Now), job);
        Assert.Empty(engine.Validate(3));
        Assert.True(engine.DependsOnIndex);
        Assert.True(engine.DatabasesDriveQuantity);
        Assert.Equal(3, engine.DatabaseLabelCount);
        Assert.Equal("002", engine.Resolve(1).Values["Artikel.Nr"]);
        Assert.Equal("Die Menge 4 übersteigt die Zahl der Etiketten aus den Datenbanken (3).", Assert.Single(engine.Validate(4)).Message);
        Assert.Empty(engine.Validate());
    }

    [Fact]
    public void Engine_ohne_Plan_meldet_die_Datenbank_als_nicht_geoeffnet_nur_wenn_verwendet()
    {
        var (document, _) = Label(Source("Artikel", "Nr", "Name"), ArticleRows);
        var engine = new LabelDataEngine(document, NoValues, new Dictionary<string, long>(), new FixedClock(Now));
        Assert.Equal(["Die Datenbank „Artikel“ ist nicht geöffnet."], engine.Validate().Select(e => e.Message).Distinct());
        Assert.False(engine.DependsOnIndex);

        var (unused, _) = Label(Source("Artikel", "Nr"), ArticleRows, content: "fest");
        Assert.Empty(new LabelDataEngine(unused, NoValues, new Dictionary<string, long>(), new FixedClock(Now)).Validate());
    }

    [Fact]
    public void Engine_meldet_ein_nicht_eingelesenes_Feld()
    {
        var source = Source("Artikel", "Nr", "Name");
        source.Tables[0].Fields[1].Include = false;
        var (document, data) = Label(source, Records(["Nr"], ["1"]));
        var job = DatabaseJob.Build(document, data, NoValues, null);
        var engine = new LabelDataEngine(document, NoValues, new Dictionary<string, long>(), new FixedClock(Now), job);
        Assert.Equal("Das Datenbankfeld „Artikel.Name“ wird nicht eingelesen („Feld einlesen“ ist aus).", Assert.Single(engine.Validate()).Message);
    }

    [Fact]
    public void Filter_im_Speicher_wie_SQL_Zahl_Datum_LIKE_ENTWEDER_ODER()
    {
        var source = new DatabaseSource
        {
            Name = "A",
            Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }, new DatabaseField { Name = "Menge", Type = DatabaseFieldType.Number }, new DatabaseField { Name = "Datum", Type = DatabaseFieldType.Date, DateFormat = "dd.MM.yyyy" }] }],
        };
        var records = Records(["Nr", "Menge", "Datum"], ["A1", "10", "01.02.2026"], ["b2", "9", "15.01.2026"], ["C3", null, "01.03.2026"], ["D4", "100", "01.01.2026"]);
        var culture = TestCulture.German;
        RecordSet Run(FilterGroup filter, params SortField[] sort)
        {
            source.Filter = filter;
            source.Sort = [.. sort];
            return RecordFilter.Apply(records, source, NoValues, culture);
        }
        Assert.Equal(["A1", "D4"], Run(new FilterGroup { Conditions = [new FilterCondition { Field = "Menge", Operator = FilterOperator.GreaterOrEqual, Value = "10" }] }).Rows.Select(r => r[0]));
        Assert.Equal(["C3", "A1"], Run(new FilterGroup { Conditions = [new FilterCondition { Field = "Datum", Operator = FilterOperator.Greater, Value = "31.01.2026" }] }, new SortField { Field = "Datum", Descending = true }).Rows.Select(r => r[0]));
        Assert.Equal(["b2"], Run(new FilterGroup { Conditions = [new FilterCondition { Field = "Nr", Operator = FilterOperator.Like, Value = "B_" }] }).Rows.Select(r => r[0]));
        Assert.Equal(["C3"], Run(new FilterGroup { Conditions = [new FilterCondition { Field = "Menge", Operator = FilterOperator.IsEmpty }] }).Rows.Select(r => r[0]));
        Assert.Equal(["b2", "C3"], Run(new FilterGroup { Logic = FilterLogic.Xor, Conditions = [new FilterCondition { Field = "Nr", Value = "a1" }, new FilterCondition { Field = "Menge", Operator = FilterOperator.LessOrEqual, Value = "10" }], Groups = [new FilterGroup { Negate = true, Conditions = [new FilterCondition { Field = "Menge", Operator = FilterOperator.IsNotEmpty }] }] }).Rows.Select(r => r[0]));
        Assert.Equal(["C3", "b2", "A1", "D4"], Run(new FilterGroup(), new SortField { Field = "Menge" }).Rows.Select(r => r[0]));
        Assert.Throws<DatabaseException>(() => Run(new FilterGroup { Conditions = [new FilterCondition { Field = "Menge", Value = "viel" }] }));
    }
}
