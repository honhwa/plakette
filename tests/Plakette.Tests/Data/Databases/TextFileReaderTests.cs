// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Data.Databases;

/// <summary>Textdateien (CSV, feste Breite): Trennzeichen, Qualifizierer, Kopfzeile, Startzeile, Kodierung, Vorschläge.</summary>
public sealed class TextFileReaderTests
{
    static TextFileReaderTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static RecordSet Parse(string text, TextFileSettings? settings = null, params DatabaseField[] fields) =>
        TextFileReader.Parse(text, settings, fields, 1000, null, CancellationToken.None);

    [Fact]
    public void Kopfzeile_gibt_die_Spalten_und_Werte_bleiben_Text_mit_fuehrenden_Nullen()
    {
        var records = Parse("Nr;Name\n00123;Schraube\n0042;Mutter\n", new TextFileSettings { Delimiter = ";" });
        Assert.Equal(["Nr", "Name"], records.Columns);
        Assert.Equal(2, records.Count);
        Assert.Equal("00123", records.Value(0, 0));
        Assert.Equal("Mutter", records.Value(1, 1));
    }

    [Fact]
    public void Qualifizierer_umschliessen_Trenner_Zeilenumbrueche_und_verdoppelte_Zeichen()
    {
        var records = Parse("A,B\n\"x, y\",\"Zeile 1\r\nZeile 2\"\n\"sagt \"\"Hallo\"\"\",z\n");
        Assert.Equal(2, records.Count);
        Assert.Equal("x, y", records.Value(0, 0));
        Assert.Equal("Zeile 1\r\nZeile 2", records.Value(0, 1));
        Assert.Equal("sagt \"Hallo\"", records.Value(1, 0));
    }

    [Fact]
    public void Ohne_Qualifizierer_bleiben_Anfuehrungszeichen_im_Wert()
    {
        var records = Parse("A;B\n\"x\";y\n", new TextFileSettings { Delimiter = ";", Qualifier = "" });
        Assert.Equal("\"x\"", records.Value(0, 0));
    }

    [Theory]
    [InlineData("\t")]
    [InlineData("\\t")]
    public void Tabulator_als_Zeichen_oder_als_Schreibweise(string delimiter)
    {
        var records = Parse("A\tB\n1\t2\n", new TextFileSettings { Delimiter = delimiter });
        Assert.Equal(["A", "B"], records.Columns);
        Assert.Equal("2", records.Value(0, 1));
    }

    [Fact]
    public void Mehrzeichiger_Trenner_und_andere_Trenner()
    {
        var records = Parse("A||B\n1||2\n", new TextFileSettings { Delimiter = "||" });
        Assert.Equal("2", records.Value(0, 1));
    }

    [Fact]
    public void Ohne_Kopfzeile_heissen_die_Spalten_nach_ihrer_Nummer()
    {
        var records = Parse("1,2\n3,4,5\n", new TextFileSettings { HeaderRow = false });
        Assert.Equal(["#1", "#2", "#3"], records.Columns);
        Assert.Equal(1, records.IndexOf("#2"));
        Assert.Equal("5", records.Value(1, 2));
    }

    [Fact]
    public void Startzeile_ueberspringt_Zeilen_vor_der_Kopfzeile_und_leere_Zeilen()
    {
        var records = Parse("Export vom 1.1.\n\nNr,Name\n\n1,A\n", new TextFileSettings { StartRow = 3 });
        Assert.Equal(["Nr", "Name"], records.Columns);
        Assert.Single(records.Rows);
    }

    [Fact]
    public void Doppelte_und_leere_Spaltennamen_werden_eindeutig()
    {
        var records = Parse("Nr,Nr,\n1,2,3\n");
        Assert.Equal(["Nr", "Nr_2", "#3"], records.Columns);
    }

    [Fact]
    public void Feste_Breite_mit_Offset_und_Breite_je_Feld()
    {
        var settings = new TextFileSettings { Structure = TextFileStructure.FixedWidth, HeaderRow = false };
        var records = Parse("00123Schraube  12\n00045Mutter     3\n", settings,
            new DatabaseField { Name = "Nr", Offset = 0, Width = 5 },
            new DatabaseField { Name = "Name", Offset = 5, Width = 10 },
            new DatabaseField { Name = "Menge", Offset = 15, Width = 3 },
            new DatabaseField { Name = "Aus", Offset = 0, Width = 1, Include = false });
        Assert.Equal(["Nr", "Name", "Menge"], records.Columns);
        Assert.Equal("00123", records.Value(0, 0));
        Assert.Equal("Mutter", records.Value(1, 1));
        Assert.Equal("3", records.Value(1, 2));
    }

    [Fact]
    public void Feste_Breite_mit_Kopfzeile_ueberspringt_sie()
    {
        var settings = new TextFileSettings { Structure = TextFileStructure.FixedWidth, HeaderRow = true };
        var records = Parse("NR   NAME\n00001A\n", settings, new DatabaseField { Name = "Nr", Offset = 0, Width = 5 });
        Assert.Single(records.Rows);
        Assert.Equal("00001", records.Value(0, 0));
    }

    [Fact]
    public void Spaltenumbrueche_werden_vorgeschlagen_und_ergeben_Felder()
    {
        var lines = new[] { "00123 Schraube  12", "00045 Mutter     3" };
        var breaks = TextFileReader.SuggestBreaks(lines);
        Assert.Contains(6, breaks);
        var fields = TextFileReader.FieldsFromBreaks([6, 16], 18, i => "F" + i);
        Assert.Equal([(0, 6), (6, 10), (16, 2)], fields.Select(f => (f.Offset!.Value, f.Width!.Value)));
        Assert.Equal(["F1", "F2", "F3"], fields.Select(f => f.Name));
    }

    [Theory]
    [InlineData("Nr;Name;Menge\n1;A;2\n2;B;3\n", ";", true)]
    [InlineData("1\tA\n2\tB\n", "\t", false)]
    [InlineData("a,b\nc,d\n", ",", true)]
    public void Einstellungen_werden_vorgeschlagen(string text, string delimiter, bool header)
    {
        var settings = TextFileReader.Suggest(text);
        Assert.Equal(delimiter, settings.Delimiter);
        Assert.Equal(header, settings.HeaderRow);
    }

    [Fact]
    public void Kodierung_automatisch_BOM_UTF8_sonst_Windows1252()
    {
        using var folder = new TempFolder();
        var context = new DatabaseContext();
        var utf8 = folder.File("utf8.csv");
        File.WriteAllText(utf8, "Name\nGrüße\n", new UTF8Encoding(false));
        Assert.Equal("Grüße", TextFileReader.Read(utf8, null, [], context, null, default).Value(0, 0));

        var bom = folder.File("bom.csv");
        File.WriteAllText(bom, "Name\nGrüße\n", Encoding.Unicode);
        Assert.Equal("Grüße", TextFileReader.Read(bom, null, [], context, null, default).Value(0, 0));

        var ansi = folder.File("ansi.csv");
        File.WriteAllBytes(ansi, Encoding.GetEncoding(1252).GetBytes("Name\nGrüße\n"));
        Assert.Equal("Grüße", TextFileReader.Read(ansi, null, [], context, null, default).Value(0, 0));
    }

    [Fact]
    public void Codepage_geht_der_Kodierung_vor()
    {
        using var folder = new TempFolder();
        var path = folder.File("dos.csv");
        File.WriteAllBytes(path, Encoding.GetEncoding(850).GetBytes("Name\nÄrger\n"));
        var settings = new TextFileSettings { Encoding = FileEncoding.Utf8, CodePage = 850 };
        Assert.Equal("Ärger", TextFileReader.Read(path, settings, [], new DatabaseContext(), null, default).Value(0, 0));

        var unknown = new TextFileSettings { CodePage = 1 };
        var ex = Assert.Throws<DatabaseException>(() => TextFileReader.Read(path, unknown, [], new DatabaseContext(), null, default));
        Assert.Equal(DatabaseErrorKind.Invalid, ex.Kind);
        Assert.Contains("Codepage 1", ex.Message);
    }

    [Fact]
    public void Fehlende_und_zu_grosse_Dateien_melden_uebersetzt()
    {
        using var folder = new TempFolder();
        var missing = Assert.Throws<DatabaseException>(() => TextFileReader.Read(folder.File("fehlt.csv"), null, [], new DatabaseContext(), null, default));
        Assert.Equal(DatabaseErrorKind.FileNotFound, missing.Kind);
        Assert.StartsWith("Die Datei „", missing.Message);

        var big = folder.File("gross.csv");
        File.WriteAllText(big, new string('x', 2000));
        var tooLarge = Assert.Throws<DatabaseException>(() => TextFileReader.Read(big, null, [], new DatabaseContext { MaxFileBytes = 1000 }, null, default));
        Assert.Equal(DatabaseErrorKind.TooLarge, tooLarge.Kind);
    }

    [Fact]
    public void Hoechstzahl_der_Datensaetze_und_Vorschau_mit_Grenze()
    {
        var text = "N\n" + string.Join("\n", Enumerable.Range(1, 20));
        var preview = TextFileReader.Parse(text, null, [], 1000, 5, default);
        Assert.Equal(5, preview.Count);
        Assert.True(preview.Truncated);
        var ex = Assert.Throws<DatabaseException>(() => TextFileReader.Parse(text, null, [], 10, null, default));
        Assert.Equal(DatabaseErrorKind.TooLarge, ex.Kind);
    }
}
