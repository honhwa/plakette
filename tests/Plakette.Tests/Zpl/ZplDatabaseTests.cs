// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Zpl;

/// <summary>
/// Beispiele CSV und Excel Ende zu Ende (Abnahme B9): Etikett mit Datenbank speichern, über die Befehlszeile umwandeln,
/// ZPL gegen Golden Files (<c>b9_*.zpl</c>); dazu Auswahl und Suche über die Befehlszeile.
/// </summary>
public sealed class ZplDatabaseTests : IDisposable
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error) { SettingsPath = _temp.File("einstellungen.json"), Clock = Clock };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>60 × 30 mm: Name als Text, Nummer als Code 128; die Datenbank liegt neben dem Etikett (relativer Pfad).</summary>
    private string Label(DatabaseSource database, string name = "artikel.plakette")
    {
        var document = new LabelDocument { Setup = { WidthMm = 60, HeightMm = 30 } };
        document.PrimaryLabel.Databases = [database];
        document.Items.Add(new TextItem { Id = "0000000a", Name = "Name", Content = "{Artikel.Name}", X = 3, Y = 3 });
        document.Items.Add(new BarcodeItem { Id = "0000000b", Name = "Nummer", Content = "{Artikel.Nr}", X = 3, Y = 12, HeightMm = 10 });
        var path = _temp.File(name);
        LabelFile.Save(document, path);
        return path;
    }

    private static DatabaseSource Csv() => new()
    {
        Name = "Artikel",
        Kind = DatabaseKind.Csv,
        Connection = new DatabaseConnection { FilePath = "artikel.csv" },
        TextFile = new TextFileSettings { Delimiter = ";" },
        Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }, new DatabaseField { Name = "Name" }, new DatabaseField { Name = "Menge" }] }],
        Records = new RecordSelection { CopiesPerRecord = "{Artikel.Menge}" },
        SearchField = "Nr",
    };

    private string Convert(string label, params string[] more)
    {
        var target = _temp.File(Path.GetFileNameWithoutExtension(label) + ".zpl");
        var (code, _, error) = Run(["umwandeln", label, target, .. more]);
        Assert.True(code == CommandLine.ExitOk, error);
        return File.ReadAllText(target);
    }

    [Fact]
    public void Csv_Ende_zu_Ende_mit_Menge_aus_Feld_und_fuehrenden_Nullen()
    {
        File.WriteAllText(_temp.File("artikel.csv"), "Nr;Name;Menge\n00123;Schraube M4;2\n00045;Mutter;0\n00007;Scheibe „DIN“;1\n", new UTF8Encoding(false));
        var zpl = Convert(Label(Csv()));
        GoldenFiles.AssertMatches("b9_csv", zpl);
        // B10: die zwei Etiketten des Datensatzes als ein Block mit ^PQ2
        Assert.Equal(1, zpl.Split("^FD00123^FS").Length - 1);
        Assert.Contains("^PQ2,0,1,Y", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("00045", zpl);
        Assert.Contains("^FD00007^FS", zpl);

        var (code, output, _) = Run("umwandeln", _temp.File("artikel.plakette"), _temp.File("zwei.zpl"), "--datensaetze", "1,3");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Contains("3 Etikett(en)", output);
    }

    [Fact]
    public void Excel_Ende_zu_Ende_ohne_Office()
    {
        TestWorkbooks.Articles(_temp.File("artikel.xlsx"));
        var source = new DatabaseSource
        {
            Name = "Artikel",
            Kind = DatabaseKind.Excel,
            Connection = new DatabaseConnection { FilePath = "artikel.xlsx" },
            Tables = [new DatabaseTable { Name = "Artikel", Fields = [new DatabaseField { Name = "Nr" }, new DatabaseField { Name = "Name" }, new DatabaseField { Name = "Menge" }] }],
        };
        var zpl = Convert(Label(source, "excel.plakette"));
        GoldenFiles.AssertMatches("b9_excel", zpl);
        foreach (var number in new[] { "00123", "0045", "00007" }) Assert.Contains("^FD" + number + "^FS", zpl);
    }

    [Fact]
    public void Suche_ueber_die_Befehlszeile_und_Fehler_ohne_Treffer()
    {
        File.WriteAllText(_temp.File("artikel.csv"), "Nr;Name;Menge\n00123;Schraube;2\n00045;Mutter;1\n");
        var label = Label(Csv());
        var zpl = Convert(label, "--suche", "00045");
        Assert.Contains("^FDMutter^FS", zpl);
        Assert.DoesNotContain("Schraube", zpl);

        var (code, _, error) = Run("umwandeln", label, _temp.File("x.zpl"), "--suche", "Artikel=999");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("Kein Datensatz mit „999“ im Feld „Nr“", error);

        (code, _, error) = Run("umwandeln", label, _temp.File("x.zpl"), "--suche", "Lager=1");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("keine Datenbank „Lager“", error);

        (code, _, error) = Run("umwandeln", label, _temp.File("x.zpl"), "--datensaetze", "3-1");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("keine Liste von Datensätzen", error);
    }

    [Fact]
    public void Menge_begrenzt_und_darf_die_Datensaetze_nicht_uebersteigen()
    {
        File.WriteAllText(_temp.File("artikel.csv"), "Nr;Name;Menge\n1;A;1\n2;B;1\n3;C;1\n");
        var label = Label(Csv());
        var zpl = Convert(label, "--menge", "2");
        Assert.Contains("^FDB^FS", zpl);
        Assert.DoesNotContain("^FDC^FS", zpl);
        var (code, _, error) = Run("umwandeln", label, _temp.File("x.zpl"), "--menge", "5");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("Die Menge 5 übersteigt die Zahl der Etiketten aus den Datenbanken (3).", error);
    }

    [Fact]
    public void Fehlende_Datei_wird_gemeldet_und_nichts_gedruckt()
    {
        var label = Label(Csv());
        var (code, _, error) = Run("drucken", label, "--datei", _temp.File("x.zpl"));
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("Datenbank „Artikel“: Die Datei „", error);
        Assert.False(File.Exists(_temp.File("x.zpl")));
    }

    [Fact]
    public void Ohne_Datenbank_ist_Auswahl_ein_Aufruffehler_und_die_Hilfe_nennt_die_Optionen()
    {
        var path = _temp.File("leer.plakette");
        LabelFile.Save(new LabelDocument(), path);
        var (code, _, error) = Run("umwandeln", path, _temp.File("x.zpl"), "--datensaetze", "1");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("keine Datenbank", error);
        Assert.Contains("--datensaetze", CommandLine.HelpText());
        Assert.Contains("--suche", LabelCommandOptions.Usage(LabelCommandKind.Print));
    }

    [Fact]
    public void Druckdienst_druckt_mit_dem_Plan_der_Datenbanken()
    {
        File.WriteAllText(_temp.File("artikel.csv"), "Nr;Name;Menge\n1;A;1\n2;B;2\n");
        var document = LabelFile.Load(Label(Csv()));
        var context = new Core.Data.Databases.DatabaseContext { LabelFolder = _temp.Path };
        var plan = Core.Data.Databases.DatabaseJob.Load(document, context, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock, null, default);
        Assert.Equal(3, plan.LabelCount);
        var job = new PrintJob(document, plan.LabelCount, 1, new Dictionary<string, string>(), new Dictionary<string, long>()) { Databases = plan };
        var zpl = ZplWriter.WriteJob(job, Clock);
        // B10: gleiche Etiketten eines Datensatzes als ein Block mit Menge (DA-236)
        Assert.Equal(2, zpl.Split("^XA").Length - 1);
        Assert.Equal(1, zpl.Split("^FDB^FS").Length - 1);
        Assert.Contains("^PQ2,0,1,Y", zpl, StringComparison.Ordinal);
    }
}
