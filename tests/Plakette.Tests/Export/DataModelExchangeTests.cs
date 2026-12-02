// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Export;

/// <summary>Datenmodell exportieren und importieren (B13: DA-301 … 318, DF-017/019, DF-625 … 637, IC-635).</summary>
public sealed class DataModelExchangeTests
{
    private static LabelDefinition Label()
    {
        var label = new LabelDefinition();
        label.Variables.Add(new PromptVariable { Name = "Artikel", Description = "Nummer", DefaultValue = "4711", Required = true, MaxLength = 8, Prefix = "A-", Choices = ["4711", "4712"] });
        label.Variables.Add(new CounterVariable { Name = "Nr", Start = 5, Step = 2, RepeatEach = 3, ResetOnChangeOf = "Artikel" });
        label.Variables.Add(new DateTimeVariable { Name = "Heute", Format = "dd.MM.yyyy", OffsetDays = 1 });
        label.Variables.Add(new PromptVariable { Name = "Kopie", DefaultValue = "{Artikel}" });
        label.Functions.Add(new ConcatenateFunction { Name = "Kette", Parts = ["{Artikel}", "-", "{Nr}"] });
        label.Functions.Add(new ConcatenateFunction { Name = "Fest", Parts = ["X"] });
        return label;
    }

    [Fact]
    public void Verweise_auf_andere_Datenquellen_werden_erkannt()
    {
        var label = Label();
        Assert.Empty(DataModelExchange.References(label, label.Variables[0]));
        Assert.Equal(["Artikel"], DataModelExchange.References(label, label.Variables[1]));
        Assert.Equal(["Artikel"], DataModelExchange.References(label, label.Variables[3]));
        Assert.Equal(["Artikel", "Nr"], DataModelExchange.References(label, label.Functions[0]));
        Assert.Empty(DataModelExchange.References(label, label.Functions[1]));
    }

    [Fact]
    public void Export_nur_ohne_Verweise_mit_Bericht()
    {
        var label = Label();
        var all = DataModelExchange.Export(label, independentOnly: false);
        Assert.Equal(6, all.ExportedCount);
        var independent = DataModelExchange.Export(label, independentOnly: true);
        Assert.Equal(3, independent.ExportedCount);
        var skipped = independent.Report.Where(r => !r.Exported).ToList();
        Assert.Equal(["Nr", "Kopie", "Kette"], skipped.Select(r => r.Name));
        Assert.Equal(["Artikel", "Nr"], skipped[2].References);
        var set = DataModelExchange.Parse(independent.Json, "x");
        Assert.Equal(["Artikel", "Heute"], set.Variables.Select(v => v.Name));
        Assert.Equal(["Fest"], set.Functions.Select(f => f.Name));
        // Alle Eigenschaften bleiben (Rundlauf)
        var artikel = Assert.IsType<PromptVariable>(set.Variables[0]);
        Assert.Equal("A-", artikel.Prefix);
        Assert.Equal(["4711", "4712"], artikel.Choices);
        Assert.True(artikel.Required);
        // Nur bestimmte Namen
        Assert.Single(DataModelExchange.Export(label, false, ["heute"]).Report);
    }

    [Fact]
    public void Csv_Liste_der_Variablen()
    {
        var csv = DataModelExchange.ExportCsv(Label());
        Assert.Equal(Encoding.UTF8.GetPreamble(), csv[..3]);
        var lines = Encoding.UTF8.GetString(csv, 3, csv.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("\"name\";\"type\";\"description\"", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"Artikel\";\"prompt\";\"Nummer\";\"text\";\"4711\"", lines[1], StringComparison.Ordinal);
        Assert.Contains("\"4711|4712\"", lines[1], StringComparison.Ordinal);
        Assert.Contains("\"Nr\";\"counter\"", lines[2], StringComparison.Ordinal);
        Assert.EndsWith("\"Artikel\"", lines[2], StringComparison.Ordinal);
        Assert.Contains("\"dd.MM.yyyy\"", lines[3], StringComparison.Ordinal);
        Assert.Contains("\"{Artikel}\"", lines[4], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[]", "JSON")]
    [InlineData("{ \"etwas\": 1 }", "plaketteDataSources")]
    [InlineData("{ \"plaketteDataSources\": 2 }", "plaketteDataSources")]
    [InlineData("{ \"plaketteDataSources\": 1, \"variables\": {} }", "$.variables")]
    [InlineData("{ \"plaketteDataSources\": 1, \"variables\": [ 1 ] }", "$.variables[0]")]
    [InlineData("{ \"plaketteDataSources\": 1, \"variables\": [ { \"name\": \"A\" } ] }", "type")]
    [InlineData("{ \"plaketteDataSources\": 1, \"variables\": [ { \"type\": \"prompt\", \"name\": \"1 A\" } ] }", "$.variables[0]")]
    [InlineData("{ \"plaketteDataSources\": 1, \"variables\": [ { \"type\": \"prompt\", \"name\": \"A\" } ], \"functions\": [ { \"type\": \"concatenate\", \"name\": \"a\" } ] }", "$.functions[0]")]
    [InlineData("{ \"plaketteDataSources\": 1, \"variables\": [ { \"type\": \"zauberei\", \"name\": \"A\" } ] }", "zauberei")]
    [InlineData("{ kaputt", "test.plakette-data")]
    public void Ungueltige_Struktur_wird_vor_dem_Import_gemeldet(string json, string inMessage)
    {
        var ex = Assert.Throws<DataModelException>(() => DataModelExchange.Parse(json, "test.plakette-data"));
        Assert.Contains(inMessage, ex.Message, StringComparison.Ordinal);
        Assert.Contains("test.plakette-data", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Import_ersetzt_gleichnamige_gleicher_Art_und_benennt_andere_um()
    {
        var label = Label();
        var incoming = new DataSourceSet(
            [new PromptVariable { Name = "ARTIKEL", DefaultValue = "9999" }, new PromptVariable { Name = "Nr", DefaultValue = "x" }, new ConstantVariable { Name = "Neu", Value = "{Nr}" }],
            [new ConcatenateFunction { Name = "Kette", Parts = ["neu"] }]);
        var result = DataModelExchange.Merge(label, incoming, DataMergeMode.Replace);
        Assert.Equal(["Artikel", "Kette"], result.Replaced);
        // „Nr“ ist dort ein Zähler: andere Art → neuer Name; der Verweis von „Neu“ folgt
        Assert.Equal([new("Nr", "Nr_2")], result.Renamed);
        Assert.Equal(["Nr_2", "Neu"], result.Added);
        Assert.Equal(4, result.Count);
        var artikel = Assert.IsType<PromptVariable>(label.Variables[0]);
        Assert.Equal("Artikel", artikel.Name);
        Assert.Equal("9999", artikel.DefaultValue);
        Assert.Equal("{Nr_2}", Assert.IsType<ConstantVariable>(label.Variables.Single(v => v.Name == "Neu")).Value);
        Assert.Equal(["neu"], Assert.IsType<ConcatenateFunction>(label.Functions[0]).Parts);
        Assert.IsType<CounterVariable>(label.Variables[1]);

        // Umbenennen statt ersetzen
        var other = Label();
        var renamed = DataModelExchange.Merge(other, new DataSourceSet([new PromptVariable { Name = "Artikel" }], []), DataMergeMode.Rename);
        Assert.Empty(renamed.Replaced);
        Assert.Equal(["Artikel_2"], renamed.Added);
    }

    [Fact]
    public void Laden_aus_Datei_Etikett_und_Importmodul()
    {
        using var temp = new TempFolder();
        var data = temp.File("daten.plakette-data");
        File.WriteAllText(data, DataModelExchange.Export(Label(), false).Json);
        Assert.Equal(4, DataModelExchange.Load(data).Variables.Count);

        var doc = new LabelDocument();
        doc.Variables.Add(new PromptVariable { Name = "AusEtikett" });
        var labelPath = temp.File("etikett.plakette");
        LabelFile.Save(doc, labelPath);
        Assert.Equal("AusEtikett", DataModelExchange.Load(labelPath).Variables[0].Name);

        Assert.Throws<DataModelException>(() => DataModelExchange.Load(temp.File("fehlt.plakette-data")));

        // Eine Datei eines Importmoduls (hier das Beispielmodul der Tests)
        var catalog = new ModuleCatalog();
        catalog.AddImporter(new VariablesImporter());
        var foreign = temp.File("liste.vars");
        File.WriteAllText(foreign, "Fremd1\nFremd2");
        var set = DataModelExchange.Load(foreign, catalog);
        Assert.Equal(["Fremd1", "Fremd2"], set.Variables.Select(v => v.Name));
    }

    /// <summary>Ein Importer, der je Zeile eine Eingabe-Variable anlegt.</summary>
    private sealed class VariablesImporter : ILabelImporter
    {
        public string Id => "vars";
        public string DisplayName => "Variablen";
        public IReadOnlyList<string> Extensions { get; } = [".vars"];
        public IImportMessages? Messages => null;
        public bool CanImport(string fileName, ReadOnlySpan<byte> header) => true;

        public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(input);
            var doc = new LabelDocument();
            foreach (var line in reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                doc.Variables.Add(new PromptVariable { Name = line });
            return new ImportResult(doc, new ImportReport(Id, sourceName));
        }
    }
}
