// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>
/// Gespeicherte Datenquellen auf der Befehlszeile: <c>datenquellen</c> listet sie (ohne Passwörter), ein Etikett mit
/// Verweis druckt aus der Datenquelle, <c>--datenquelle</c> verbindet eine Datenbank des Etiketts für einen Lauf per Name.
/// </summary>
public sealed class DataSourcesCommandTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string SettingsPath => _temp.File("einstellungen.json");

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error) { SettingsPath = SettingsPath, Layers = SettingsLayers.Empty };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private SavedDataSourceEntry Save(string name, string csvName, string content)
    {
        var csv = _temp.File(csvName);
        File.WriteAllText(csv, content, new UTF8Encoding(false));
        var catalog = SavedDataSources.ForSettings(SettingsPath, new PlaketteSettings());
        return catalog.Save(new SavedDataSource
        {
            Name = name,
            Definition = new DatabaseSource
            {
                Name = "Artikel",
                Connection = new DatabaseConnection { FilePath = csv, Authentication = DatabaseAuthentication.CredentialStore, CredentialKey = "plakette/x", UserName = "lager" },
                TextFile = new TextFileSettings { Delimiter = ";" },
                Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }] }],
            },
        });
    }

    private string Label(DataSourceReference? reference, string embedded = "fehlt.csv")
    {
        var document = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        document.PrimaryLabel.Databases.Add(new DatabaseSource
        {
            Name = "Artikel",
            Connection = new DatabaseConnection { FilePath = embedded },
            TextFile = new TextFileSettings { Delimiter = ";" },
            Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }] }],
            SavedSource = reference,
        });
        document.Items.Add(new TextItem { Content = "{Artikel.Nr}", X = 2, Y = 2 });
        var path = _temp.File("etikett.plakette");
        LabelFile.Save(document, path);
        return path;
    }

    [Fact]
    public void Datenquellen_auflisten_als_Text_und_JSON_ohne_Passwort()
    {
        var saved = Save("Artikel-DB", "artikel.csv", "Nr\n1\n");
        var (code, output, _) = Run("datenquellen");
        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Contains("Artikel-DB", output, StringComparison.Ordinal);

        (code, output, _) = Run("data-sources", "artikel-db", "--json");
        Assert.Equal(CommandLine.ExitOk, code);
        var entry = JsonNode.Parse(output)!["result"]!["dataSources"]![0]!;
        Assert.Equal(saved.Source.Id, (string?)entry["id"]);
        Assert.Equal("user", (string?)entry["origin"]);
        Assert.Equal("credentialStore", (string?)entry["authentication"]);
        Assert.Equal("Nr", (string?)entry["fields"]![0]);
        Assert.DoesNotContain("password", output, StringComparison.OrdinalIgnoreCase);

        (code, _, var error) = Run("datenquellen", "Fehlt");
        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("Artikel-DB", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Etikett_mit_Verweis_druckt_aus_der_Datenquelle()
    {
        var saved = Save("Artikel-DB", "artikel.csv", "Nr\n101\n102\n103\n");
        var label = Label(new DataSourceReference { Id = saved.Source.Id, Name = saved.Source.Name });
        var target = _temp.File("aus.zpl");
        var (code, _, error) = Run("drucken", label, "--datei", target);
        Assert.True(code == CommandLine.ExitOk, error);
        var zpl = File.ReadAllText(target);
        Assert.Contains("101", zpl, StringComparison.Ordinal);
        Assert.Contains("103", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Datenquelle_per_Name_fuer_einen_Lauf_verbinden()
    {
        Save("Kundenliste", "kunden.csv", "Nr\n7\n");
        var label = Label(null);
        var target = _temp.File("aus.zpl");
        // Ohne Verbindung fehlt die Datei der Kopie
        Assert.NotEqual(CommandLine.ExitOk, Run("drucken", label, "--datei", target).Code);

        var (code, _, error) = Run("drucken", label, "--datei", target, "--datenquelle", "kundenliste");
        Assert.True(code == CommandLine.ExitOk, error);
        Assert.Contains("7", File.ReadAllText(target), StringComparison.Ordinal);
        // Die Datei bleibt unverändert
        Assert.Null(LabelFile.Load(label).PrimaryLabel.Databases[0].SavedSource);

        Assert.Equal(CommandLine.ExitOk, Run("umwandeln", label, _temp.File("b.zpl"), "--data-source", "Artikel=Kundenliste").Code);
        (code, _, error) = Run("drucken", label, "--datei", target, "--datenquelle", "Gibt-es-nicht");
        Assert.NotEqual(CommandLine.ExitOk, code);
        Assert.Contains("Kundenliste", error, StringComparison.Ordinal);
    }
}
