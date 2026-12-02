// SPDX-License-Identifier: MIT
using Microsoft.Data.Sqlite;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Data.Databases;

/// <summary>
/// Abfragen: Quotierung und Begrenzung je Dialekt, Filter als Parameter (nie im SQL-Text), eigene Abfrage mit Parametern,
/// und SQLite als echte Datenbank (Datei im Temp-Ordner).
/// </summary>
public sealed class SqlQueryTests
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase) { ["Lager"] = "A", ["Min"] = "2" };

    private static DatabaseSource Articles(DatabaseKind kind = DatabaseKind.SqlServer) => new()
    {
        Name = "Artikel",
        Kind = kind,
        Tables =
        [
            new DatabaseTable
            {
                Name = "dbo.Artikel",
                Fields =
                [
                    new DatabaseField { Name = "Nr" },
                    new DatabaseField { Name = "Name", Column = "Bezeichnung" },
                    new DatabaseField { Name = "Menge", Type = DatabaseFieldType.Number },
                    new DatabaseField { Name = "Intern", Include = false },
                ],
            },
        ],
    };

    [Fact]
    public void Tabelle_mit_Feldern_Sortierung_und_Begrenzung_je_Dialekt()
    {
        var source = Articles();
        source.Sort = [new SortField { Field = "Name" }, new SortField { Field = "Menge", Descending = true }];
        var culture = TestCulture.German;
        Assert.Equal("SELECT TOP 5 [Nr], [Bezeichnung], [Menge] FROM [dbo].[Artikel] ORDER BY [Bezeichnung] ASC, [Menge] DESC",
            SqlQueryBuilder.Build(source, SqlDialect.SqlServer, Values, 5, culture).Text);
        Assert.Equal("SELECT `Nr`, `Bezeichnung`, `Menge` FROM `dbo`.`Artikel` ORDER BY `Bezeichnung` ASC, `Menge` DESC LIMIT 5",
            SqlQueryBuilder.Build(source, SqlDialect.MySql, Values, 5, culture).Text);
        Assert.Equal("SELECT \"Nr\", \"Bezeichnung\", \"Menge\" FROM \"dbo\".\"Artikel\" ORDER BY \"Bezeichnung\" ASC, \"Menge\" DESC FETCH FIRST 5 ROWS ONLY",
            SqlQueryBuilder.Build(source, SqlDialect.ForOdbcDriver("Oracle in OraClient19Home1"), Values, 5, culture).Text);
        Assert.Equal("SELECT \"Nr\", \"Bezeichnung\", \"Menge\" FROM \"dbo\".\"Artikel\" ORDER BY \"Bezeichnung\" ASC, \"Menge\" DESC",
            SqlQueryBuilder.Build(source, SqlDialect.OdbcStandard, Values, null, culture).Text);
    }

    [Theory]
    [InlineData("SQL Server", "odbc:sqlServer")]
    [InlineData("ODBC Driver 18 for SQL Server", "odbc:sqlServer")]
    [InlineData("MySQL ODBC 8.0 Unicode Driver", "odbc:mySql")]
    [InlineData("MariaDB ODBC 3.1 Driver", "odbc:mySql")]
    [InlineData("Microsoft Access Driver (*.mdb, *.accdb)", "odbc:access")]
    [InlineData("PostgreSQL Unicode(x64)", "odbc:postgreSql")]
    [InlineData("Microsoft Visual FoxPro Driver", "odbc:foxPro")]
    [InlineData("IBM INFORMIX ODBC DRIVER", "odbc:informix")]
    [InlineData("Gupta SQLBase", "odbc:gupta")]
    [InlineData("Irgendein Treiber", "odbc")]
    public void Dialekt_folgt_dem_ODBC_Treiber(string driver, string dialect) =>
        Assert.Equal(dialect, SqlDialect.ForOdbcDriver(driver).Name);

    [Fact]
    public void Namen_mit_Quotierungszeichen_werden_verdoppelt()
    {
        Assert.Equal("[a]]b]", SqlDialect.SqlServer.Quote("a]b"));
        Assert.Equal("\"a\"\"b\"", SqlDialect.Sqlite.Quote("a\"b"));
        Assert.Equal("[schon].[da]", SqlDialect.SqlServer.Quote("[schon].da"));
    }

    [Fact]
    public void Filter_als_Parameter_verschachtelt_mit_NICHT_und_ENTWEDER_ODER()
    {
        var source = Articles();
        source.Filter = new FilterGroup
        {
            Conditions =
            [
                new FilterCondition { Field = "Menge", Operator = FilterOperator.GreaterOrEqual, Value = "{Min}" },
                new FilterCondition { Field = "Name", Operator = FilterOperator.Like, Value = "S%" },
            ],
            Groups =
            [
                new FilterGroup { Logic = FilterLogic.Or, Negate = true, Conditions = [new FilterCondition { Field = "Nr", Operator = FilterOperator.IsEmpty }, new FilterCondition { Field = "Nr", Value = "x'; DROP TABLE Artikel; --" }] },
                new FilterGroup { Logic = FilterLogic.Xor, Conditions = [new FilterCondition { Field = "Nr", Operator = FilterOperator.NotEqual, Value = "1" }, new FilterCondition { Field = "Menge", Operator = FilterOperator.Less, Value = "9" }] },
            ],
        };
        var query = SqlQueryBuilder.Build(source, SqlDialect.SqlServer, Values, null, TestCulture.German);
        Assert.Equal("SELECT [Nr], [Bezeichnung], [Menge] FROM [dbo].[Artikel] WHERE ([Menge] >= @p0 AND [Bezeichnung] LIKE @p1"
            + " AND NOT (([Nr] IS NULL OR [Nr] = '') OR [Nr] = @p2)"
            + " AND ((CASE WHEN [Nr] <> @p3 THEN 1 ELSE 0 END + CASE WHEN [Menge] < @p4 THEN 1 ELSE 0 END) % 2 = 1))", query.Text);
        Assert.Equal([2m, "S%", "x'; DROP TABLE Artikel; --", "1", 9m], query.Parameters.Select(p => p.Value));
        Assert.DoesNotContain("DROP", query.Text);

        var odbc = SqlQueryBuilder.Build(source, SqlDialect.OdbcStandard, Values, null, TestCulture.German);
        Assert.Contains("\"Menge\" >= ?", odbc.Text);
        Assert.Contains("{fn MOD(", odbc.Text);
        Assert.Equal(5, odbc.Parameters.Count);
    }

    [Fact]
    public void Filterwert_der_nicht_zum_Datentyp_passt_ist_ein_Fehler()
    {
        var source = Articles();
        source.Filter = new FilterGroup { Conditions = [new FilterCondition { Field = "Menge", Value = "viel" }] };
        var ex = Assert.Throws<DatabaseException>(() => SqlQueryBuilder.Build(source, SqlDialect.SqlServer, Values, null, TestCulture.German));
        Assert.Equal("Der Filterwert „viel“ passt nicht zum Feld „Menge“ (Zahl).", ex.Message);

        source.Filter = new FilterGroup { Conditions = [new FilterCondition { Field = "Nr", Value = "{Fehlt}" }] };
        Assert.Contains("„Fehlt“", Assert.Throws<DatabaseException>(() => SqlQueryBuilder.Build(source, SqlDialect.SqlServer, Values, null, TestCulture.German)).Message);
    }

    [Fact]
    public void Eigene_Abfrage_mit_Parametern_und_ODBC_Fragezeichen()
    {
        var source = Articles();
        source.Query = "SELECT * FROM Artikel WHERE Lager = @lager AND Name <> '@lager' AND Menge >= :min AND x::int = 1 OR Lager = @Lager";
        source.QueryParameters = [new QueryParameter { Name = "lager", Value = "{Lager}" }, new QueryParameter { Name = ":min", Value = "{Min}" }];
        var named = SqlQueryBuilder.Build(source, SqlDialect.SqlServer, Values, null, TestCulture.German);
        Assert.Equal("SELECT * FROM Artikel WHERE Lager = @lager AND Name <> '@lager' AND Menge >= @min AND x::int = 1 OR Lager = @Lager", named.Text);
        Assert.Equal([("lager", "A"), ("min", "2")], named.Parameters.Select(p => (p.Name, (string)p.Value!)));

        var odbc = SqlQueryBuilder.Build(source, SqlDialect.OdbcStandard, Values, null, TestCulture.German);
        Assert.Equal("SELECT * FROM Artikel WHERE Lager = ? AND Name <> '@lager' AND Menge >= ? AND x::int = 1 OR Lager = ?", odbc.Text);
        Assert.Equal(["A", "2", "A"], odbc.Parameters.Select(p => (string)p.Value!));

        source.Sort = [new SortField { Field = "Name" }];
        var wrapped = SqlQueryBuilder.Build(source, SqlDialect.Sqlite, Values, 10, TestCulture.German);
        Assert.StartsWith("SELECT * FROM (SELECT * FROM Artikel WHERE", wrapped.Text);
        Assert.EndsWith(") plakette_q ORDER BY \"Bezeichnung\" ASC LIMIT 10", wrapped.Text);
    }

    // ================= SQLite als echte Datenbank =================

    private static string CreateSqlite(TempFolder folder)
    {
        var path = folder.File("lager.db");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Artikel (Nr TEXT, Bezeichnung TEXT, Menge INTEGER, Preis REAL, Lager TEXT);
                INSERT INTO Artikel VALUES ('00123', 'Schraube', 2, 1.5, 'A'), ('0045', 'Mutter', 0, 0.25, 'B'), ('7', 'Scheibe', 3, 10, 'A');
                CREATE TABLE Lager (Ort TEXT, Name TEXT);
                INSERT INTO Lager VALUES ('A', 'Halle 1'), ('B', 'Halle 2');
                CREATE VIEW Teuer AS SELECT * FROM Artikel WHERE Preis > 1;
                """;
            command.ExecuteNonQuery();
        }
        return path;
    }

    [Fact]
    public void Sqlite_Tabellen_Felder_mit_Typen_und_Datensaetze_mit_Filter_und_Sortierung()
    {
        using var folder = new TempFolder();
        var path = CreateSqlite(folder);
        var context = new DatabaseContext { LabelFolder = folder.Path, Culture = TestCulture.German };
        var source = new DatabaseSource { Name = "Lager", Kind = DatabaseKind.Sqlite, Connection = new DatabaseConnection { FilePath = "lager.db" } };

        Assert.Equal(["Artikel", "Lager", "Teuer"], DatabaseReader.Tables(source, context, default));
        var fields = DatabaseReader.Fields(source, "Artikel", context, Values, default);
        Assert.Equal(["Nr", "Bezeichnung", "Menge", "Preis", "Lager"], fields.Select(f => f.Name));
        Assert.Equal(DatabaseFieldType.Number, fields[2].Type);
        Assert.Equal("INTEGER", fields[2].NativeType);

        source.Tables = [new DatabaseTable { Name = "Artikel", Fields = [.. fields] }];
        source.Filter = new FilterGroup { Conditions = [new FilterCondition { Field = "Lager", Value = "{Lager}" }] };
        source.Sort = [new SortField { Field = "Menge", Descending = true }];
        var records = DatabaseReader.Read(source, context, Values, null, default);
        Assert.Equal(["Scheibe", "Schraube"], records.Rows.Select(r => r[1]));
        Assert.Equal("00123", records.Value(1, 0));
        Assert.Equal("1,5", records.Value(1, 3));

        Assert.Equal(2, DatabaseReader.ReadRaw(source, context, Values, 2, default).Count);
        DatabaseReader.Test(source, context, default);
    }

    [Fact]
    public void Sqlite_eigene_Abfrage_mit_Parameter_aus_Variable()
    {
        using var folder = new TempFolder();
        var path = CreateSqlite(folder);
        var source = new DatabaseSource
        {
            Name = "Lager",
            Kind = DatabaseKind.Sqlite,
            Connection = new DatabaseConnection { FilePath = path },
            Query = "SELECT a.Nr, l.Name AS Halle FROM Artikel a JOIN Lager l ON l.Ort = a.Lager WHERE a.Menge >= @min ORDER BY a.Nr",
            QueryParameters = [new QueryParameter { Name = "min", Value = "{Min}" }],
            Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }, new DatabaseField { Name = "Halle" }] }],
        };
        // SEC-005: eigenes SQL nur bestätigt bzw. im vertrauenswürdigen Rahmen
        var records = DatabaseReader.Read(source, new DatabaseContext { AllowCustomQueries = true }, Values, null, default);
        Assert.Equal([("00123", "Halle 1"), ("7", "Halle 1")], records.Rows.Select(r => (r[0], r[1])));
    }

    [Fact]
    public void Sqlite_ist_nur_lesend_und_meldet_fehlende_Tabellen_und_Spalten()
    {
        using var folder = new TempFolder();
        var path = CreateSqlite(folder);
        var context = new DatabaseContext();
        var source = new DatabaseSource { Name = "Lager", Kind = DatabaseKind.Sqlite, Connection = new DatabaseConnection { FilePath = path } };

        source.Query = "DELETE FROM Artikel";
        Assert.Throws<DatabaseException>(() => DatabaseReader.Read(source, context, Values, null, default));
        source.Query = null;
        Assert.Equal(3, DatabaseReader.ReadRaw(new DatabaseSource { Name = "x", Kind = DatabaseKind.Sqlite, Connection = new DatabaseConnection { FilePath = path }, Tables = [new DatabaseTable { Name = "Artikel" }] }, context, Values, null, default).Count);

        source.Tables = [new DatabaseTable { Name = "Fehlt", Fields = [new DatabaseField { Name = "Nr" }] }];
        Assert.Equal(DatabaseErrorKind.TableNotOpened, Assert.Throws<DatabaseException>(() => DatabaseReader.Read(source, context, Values, null, default)).Kind);
        source.Tables = [new DatabaseTable { Name = "Artikel", Fields = [new DatabaseField { Name = "Gibtsnicht" }] }];
        Assert.Equal(DatabaseErrorKind.FieldMissing, Assert.Throws<DatabaseException>(() => DatabaseReader.Read(source, context, Values, null, default)).Kind);

        var notDb = folder.File("text.db");
        File.WriteAllText(notDb, "keine Datenbank, nur Text, der lang genug ist, um als Datei erkannt zu werden.");
        var wrong = new DatabaseSource { Name = "x", Kind = DatabaseKind.Sqlite, Connection = new DatabaseConnection { FilePath = notDb }, Tables = [new DatabaseTable { Name = "A" }] };
        Assert.Equal(DatabaseErrorKind.InvalidFormat, Assert.Throws<DatabaseException>(() => DatabaseReader.Read(wrong, context, Values, null, default)).Kind);

        var missing = new DatabaseSource { Name = "x", Kind = DatabaseKind.Sqlite, Connection = new DatabaseConnection { FilePath = folder.File("fehlt.db") } };
        Assert.Equal(DatabaseErrorKind.FileNotFound, Assert.Throws<DatabaseException>(() => DatabaseReader.Test(missing, context, default)).Kind);
    }
}
