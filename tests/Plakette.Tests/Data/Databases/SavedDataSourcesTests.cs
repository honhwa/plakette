// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Security;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Data.Databases;

/// <summary>
/// Gespeicherte Datenquellen (Seite Datenquellen): Datei hin und zurück ohne Passwort, Verweis im Etikett (Kennung, Name,
/// fehlende Datenquelle → Kopie im Etikett), Kompatibilität älterer Dateien, Firmenvorgabe und Bibliothek nur lesend,
/// Vertrauen in eigene Ziele (nie im Bereich der KI) und die Kopie im Etikett auf dem aktuellen Stand.
/// </summary>
public sealed class SavedDataSourcesTests : IDisposable
{
    private static readonly IReadOnlyDictionary<string, string> NoValues = new Dictionary<string, string>();
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Csv(string name, string content)
    {
        var path = _temp.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static SavedDataSource Articles(string path, string name = "Artikel-DB") => new()
    {
        Name = name,
        Description = "Artikel aus der Warenwirtschaft",
        Definition = new DatabaseSource
        {
            Name = "Artikel",
            Kind = DatabaseKind.Csv,
            Connection = new DatabaseConnection { FilePath = path },
            TextFile = new TextFileSettings { Delimiter = ";" },
            Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nr" }, new DatabaseField { Name = "Name" }] }],
            SearchField = "Nr",
        },
    };

    private SavedDataSources Catalog(params SharedDataSourceFile[] shared) => new(_temp.File("einstellungen", SavedDataSources.FileName), shared);

    [Fact]
    public async Task Mit_Pruefung_der_Dateien_sieht_der_MCP_Server_Aenderungen_der_App_ohne_Neustart()
    {
        // Der MCP-Server liest einmal beim Start; die App legt danach eine Datenquelle an und ändert sie
        var csv = Csv("artikel.csv", "Nr;Name\n1;Schraube\n");
        var app = Catalog();
        var mcp = new SavedDataSources(app.UserFile, []) { RefreshOnChange = true };
        var plain = new SavedDataSources(app.UserFile, []);
        Assert.Empty(mcp.Entries);
        Assert.Empty(plain.Entries);

        var saved = app.Save(Articles(csv));
        await Eventually(() => mcp.Entries.Count == 1);
        Assert.Equal(saved.Source.Id, Assert.Single(mcp.Entries).Source.Id);
        // Ohne Prüfung bleibt der gelesene Stand (die App liest nach dem eigenen Speichern selbst neu)
        Assert.Empty(plain.Entries);

        var changed = SavedDataSources.Clone(saved.Source);
        changed.Definition.Connection.FilePath = Csv("neu.csv", "Nr;Name\n2;Mutter\n");
        app.Save(changed);
        await Eventually(() => mcp.Find(saved.Source.Id)?.Source.Definition.Connection.FilePath == changed.Definition.Connection.FilePath);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var until = DateTime.UtcNow + SavedDataSources.RefreshInterval * 5;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Änderung nicht gesehen");
            await Task.Delay(100);
        }
    }

    [Fact]
    public void Speichern_und_Lesen_hin_und_zurueck_ohne_Passwort_mit_unbekannten_Feldern()
    {
        var csv = Csv("artikel.csv", "Nr;Name\n1;Schraube\n");
        var source = Articles(csv);
        source.Definition.Connection.Authentication = DatabaseAuthentication.CredentialStore;
        source.Definition.Connection.CredentialKey = "plakette/datenquelle/x";
        source.Definition.Connection.UserName = "lager";
        var catalog = Catalog();
        var saved = catalog.Save(source);

        Assert.StartsWith("ds-", saved.Source.Id, StringComparison.Ordinal);
        Assert.Equal(SavedDataSourceOrigin.User, saved.Origin);
        var text = File.ReadAllText(catalog.UserFile!);
        Assert.Contains("\"plaketteDataSources\": 1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);

        // Unbekanntes Feld einer neueren Version bleibt erhalten
        var node = JsonNode.Parse(text)!;
        node["dataSources"]![0]!["future"] = "bleibt";
        File.WriteAllText(catalog.UserFile!, node.ToJsonString());

        var again = new SavedDataSources(catalog.UserFile, []);
        var entry = Assert.Single(again.Entries);
        Assert.Equal("Artikel-DB", entry.Source.Name);
        Assert.Equal(saved.Source.Id, entry.Source.Id);
        Assert.Equal("Artikel", entry.Source.Definition.Name);
        Assert.Equal(DatabaseAuthentication.CredentialStore, entry.Source.Definition.Connection.Authentication);
        Assert.Equal("lager", entry.Source.Definition.Connection.UserName);
        Assert.Equal(["Nr", "Name"], entry.Source.Definition.Tables[0].Fields.Select(f => f.Name));
        Assert.Equal("Nr", entry.Source.Definition.SearchField);
        Assert.True(entry.Source.Extra!.ContainsKey("future"));

        // Umbenennen behält die Kennung; die Datei behält das unbekannte Feld
        entry.Source.Name = "Artikel";
        again.Save(entry.Source);
        Assert.Equal("Artikel", Assert.Single(new SavedDataSources(catalog.UserFile, []).Entries).Source.Name);
        Assert.Contains("\"future\": \"bleibt\"", File.ReadAllText(catalog.UserFile!), StringComparison.Ordinal);
    }

    [Fact]
    public void Pruefung_Name_fehlt_vergeben_zu_lang_und_Passwort_in_Parametern()
    {
        var catalog = Catalog();
        catalog.Save(Articles("a.csv"));
        Assert.Throws<SavedDataSourceException>(() => catalog.Save(Articles("b.csv", name: " ")));
        var taken = Assert.Throws<SavedDataSourceException>(() => catalog.Save(Articles("b.csv", name: "artikel-db")));
        Assert.Contains("Artikel-DB", taken.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<SavedDataSourceException>(() => catalog.Save(Articles("b.csv", name: new string('x', SavedDataSources.MaxNameLength + 1))));
        var secret = Articles("b.csv", name: "Mit Passwort");
        secret.Definition.Connection.Parameters["Password"] = "geheim";
        Assert.Throws<SavedDataSourceException>(() => catalog.Save(secret));
        Assert.DoesNotContain("geheim", File.ReadAllText(catalog.UserFile!), StringComparison.Ordinal);
        Assert.Single(catalog.Entries);
    }

    [Fact]
    public void Zwei_Plakette_speichern_in_dieselbe_Datei_ohne_Verlust()
    {
        var first = Catalog();
        var second = Catalog();
        Assert.Empty(second.Entries);
        first.Save(Articles("a.csv", "Erste"));
        second.Save(Articles("b.csv", "Zweite"));
        Assert.Equal(["Erste", "Zweite"], new SavedDataSources(first.UserFile, []).Entries.Select(e => e.Source.Name));
        second.Remove(second.Find("Erste")!.Source.Id);
        Assert.Equal(["Zweite"], new SavedDataSources(first.UserFile, []).Entries.Select(e => e.Source.Name));
    }

    [Fact]
    public void Etikett_mit_Verweis_hin_und_zurueck_und_ohne_Verweis_unveraendert()
    {
        var document = new LabelDocument();
        document.PrimaryLabel.Databases.Add(new DatabaseSource { Name = "Artikel", Connection = new DatabaseConnection { FilePath = "alt.csv" } });
        var without = LabelFile.Serialize(document);
        Assert.DoesNotContain("savedSource", without, StringComparison.Ordinal);

        document.PrimaryLabel.Databases[0].SavedSource = new DataSourceReference { Id = "ds-0123456789ab", Name = "Artikel-DB" };
        var json = LabelFile.Serialize(document);
        Assert.Contains("\"savedSource\"", json, StringComparison.Ordinal);
        // Version 2 bleibt Version 2 (ältere Plakette behalten den Verweis als unbekanntes Feld und nutzen die Kopie)
        Assert.Equal(2, JsonNode.Parse(json)!["formatVersion"]!.GetValue<int>());
        var back = LabelFile.Deserialize(json);
        var reference = back.PrimaryLabel.Databases[0].SavedSource!;
        Assert.Equal("ds-0123456789ab", reference.Id);
        Assert.Equal("Artikel-DB", reference.Name);
        Assert.Equal("alt.csv", back.PrimaryLabel.Databases[0].Connection.FilePath);
        Assert.DoesNotContain(LabelValidator.Validate(back), i => i.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Verweis_oeffnet_die_Verbindung_der_Datenquelle_und_ohne_sie_die_Kopie()
    {
        var current = Csv("neu/artikel.csv", "Nr;Name\n1;Schraube\n2;Mutter\n3;Scheibe\n");
        var old = Csv("alt.csv", "Nr;Name\n9;Alt\n");
        var catalog = Catalog();
        var saved = catalog.Save(Articles(current));

        var document = new LabelDocument();
        var database = SavedDataSources.ForLabel(saved, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        database.Connection.FilePath = old;
        document.PrimaryLabel.Databases.Add(database);
        Assert.Equal("Artikel", database.Name);
        Assert.Equal(saved.Source.Id, database.SavedSource!.Id);

        var data = DatabaseData.Load(document, new DatabaseContext { DataSources = catalog }, NoValues, CancellationToken.None);
        var loaded = data.Databases["Artikel"];
        Assert.Null(loaded.Error);
        Assert.Equal(3, loaded.Records!.Count);
        Assert.Equal(current, loaded.Source.Connection.FilePath);

        // Eine Änderung an der Datenquelle (Pfad) wirkt auf das Etikett
        var changed = SavedDataSources.Clone(saved.Source);
        changed.Definition.Connection.FilePath = old;
        catalog.Save(changed);
        Assert.Equal(1, DatabaseData.Load(document, new DatabaseContext { DataSources = catalog }, NoValues, CancellationToken.None).Databases["Artikel"].Records!.Count);

        // Anderer Rechner ohne die Datenquelle: die mitgenommene Kopie gilt
        database.Connection.FilePath = current;
        var elsewhere = new SavedDataSources(null, []);
        var resolution = elsewhere.Resolve(database);
        Assert.True(resolution.Missing);
        Assert.Same(database, resolution.Effective);
        Assert.Equal(3, DatabaseData.Load(document, new DatabaseContext { DataSources = elsewhere }, NoValues, CancellationToken.None).Databases["Artikel"].Records!.Count);
    }

    [Fact]
    public void Verweis_per_Name_wenn_die_Kennung_nicht_passt()
    {
        var csv = Csv("artikel.csv", "Nr;Name\n1;Schraube\n");
        var catalog = Catalog();
        catalog.Save(Articles(csv));
        var database = new DatabaseSource
        {
            Name = "Artikel",
            Connection = new DatabaseConnection { FilePath = "fehlt.csv" },
            SavedSource = new DataSourceReference { Id = "ds-anderer00000", Name = "ARTIKEL-DB" },
        };
        var resolution = catalog.Resolve(database);
        Assert.False(resolution.Missing);
        Assert.Equal(csv, resolution.Effective.Connection.FilePath);
        Assert.Equal(DatabaseKind.Csv, resolution.Effective.Kind);
        Assert.Equal(";", resolution.Effective.TextFile!.Delimiter);
        // Das Etikett selbst bleibt unverändert
        Assert.Equal("fehlt.csv", database.Connection.FilePath);
    }

    [Fact]
    public void Alte_Etiketten_mit_eingebetteter_Datenbank_laden_wie_bisher()
    {
        var csv = Csv("liste.csv", "Nr;Name\n1;A\n2;B\n");
        // So schreibt Plakette 1.1 eine Datenbank (ohne savedSource)
        var json = """
            {
              "formatVersion": 2,
              "labels": [
                {
                  "setup": { "widthMm": 50, "heightMm": 25 },
                  "databases": [ { "name": "Liste", "connection": { "filePath": "liste.csv" }, "textFile": { "delimiter": ";" } } ],
                  "pages": [ { "items": [ { "type": "text", "content": "{Liste.Name}" } ] } ]
                }
              ]
            }
            """;
        var document = LabelFile.Deserialize(json);
        var catalog = Catalog();
        catalog.Save(Articles(csv, "Liste"));
        var data = DatabaseData.Load(document, new DatabaseContext { LabelFolder = _temp.Path, DataSources = catalog }, NoValues, CancellationToken.None);
        Assert.Equal(2, data.Databases["Liste"].Records!.Count);
        Assert.Null(document.PrimaryLabel.Databases[0].SavedSource);
        Assert.False(catalog.RefreshEmbedded(document));
    }

    [Fact]
    public void Kopie_im_Etikett_folgt_der_Datenquelle_vor_dem_Speichern()
    {
        var catalog = Catalog();
        var saved = catalog.Save(Articles(Csv("a.csv", "Nr;Name\n1;A\n")));
        var document = new LabelDocument();
        var database = SavedDataSources.ForLabel(saved, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        document.PrimaryLabel.Databases.Add(database);

        var changed = SavedDataSources.Clone(saved.Source);
        changed.Name = "Artikel neu";
        changed.Definition.Connection.FilePath = _temp.File("b.csv");
        changed.Definition.Connection.UserName = "lager";
        catalog.Save(changed);
        Assert.True(catalog.RefreshEmbedded(document));
        Assert.Equal(_temp.File("b.csv"), database.Connection.FilePath);
        Assert.Equal("lager", database.Connection.UserName);
        Assert.Equal("Artikel neu", database.SavedSource!.Name);
        Assert.False(catalog.RefreshEmbedded(document));
        Assert.DoesNotContain("password", LabelFile.Serialize(document), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Firmenvorgabe_und_Bibliothek_nur_lesend_mit_Vorrang_und_relativen_Pfaden()
    {
        var companyFile = _temp.File("firma", SavedDataSources.FileName);
        var libraryFile = _temp.File("bibliothek", SavedDataSources.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(companyFile)!);
        Directory.CreateDirectory(Path.GetDirectoryName(libraryFile)!);
        File.WriteAllText(companyFile, SavedDataSources.Serialize([Articles("artikel.csv", "Firmen-DB")]));
        var shared = Articles("kunden.csv", "Kundenliste.xlsx");
        File.WriteAllText(libraryFile, SavedDataSources.Serialize([shared, Articles("x.csv", "Firmen-DB")]));

        var catalog = Catalog(new SharedDataSourceFile(companyFile, SavedDataSourceOrigin.Company), new SharedDataSourceFile(libraryFile, SavedDataSourceOrigin.Library),
            new SharedDataSourceFile(_temp.File("fehlt", SavedDataSources.FileName), SavedDataSourceOrigin.Library));
        Assert.Empty(catalog.Problems);
        Assert.Equal(["Firmen-DB", "Kundenliste.xlsx"], catalog.Entries.Select(e => e.Source.Name));
        var company = catalog.Find("firmen-db")!;
        Assert.Equal(SavedDataSourceOrigin.Company, company.Origin);
        Assert.True(company.ReadOnly);
        Assert.True(company.Trusted);
        // Relative Pfade gelten ab dem Ordner der gemeinsamen Datei
        Assert.Equal(_temp.File("firma", "artikel.csv"), company.Source.Definition.Connection.FilePath);
        var library = catalog.Find("Kundenliste.xlsx")!;
        Assert.False(library.Trusted);
        Assert.Equal(_temp.File("bibliothek", "kunden.csv"), library.Source.Definition.Connection.FilePath);
        // Ohne Kennung in der Datei: gleich bei jedem Lesen
        Assert.Equal(library.Source.Id, Catalog(new SharedDataSourceFile(libraryFile, SavedDataSourceOrigin.Library)).Find("Kundenliste.xlsx")!.Source.Id);

        Assert.Throws<SavedDataSourceException>(() => catalog.Remove(company.Source.Id));
        Assert.Throws<SavedDataSourceException>(() => catalog.Save(company.Source));
        // Ein Name, den eine Firmenvorgabe oder Bibliothek schon trägt, ist vergeben
        Assert.Throws<SavedDataSourceException>(() => catalog.Save(Articles("eigen.csv", "Firmen-DB")));
        catalog.Save(Articles("eigen.csv", "Eigene"));
        Assert.Equal(3, catalog.Entries.Count);

        // Kaputte Datei: Hinweis, die anderen bleiben
        File.WriteAllText(libraryFile, "{ kein json");
        catalog.Reload();
        Assert.Single(catalog.Problems);
        Assert.Equal(["Eigene", "Firmen-DB"], catalog.Entries.Select(e => e.Source.Name));
    }

    [Fact]
    public void Gemeinsame_Dateien_aus_Einstellungen_Firmenvorgabe_und_Bibliotheken()
    {
        var settings = new PlaketteSettings { DataSourcesFile = @"\\server\plakette\datenquellen.json", LibraryFolders = [_temp.File("lib")] };
        var shared = SavedDataSources.SharedFiles(settings);
        Assert.Equal([SavedDataSourceOrigin.Company, SavedDataSourceOrigin.Library], shared.Select(s => s.Origin));
        Assert.Equal(_temp.File("lib", SavedDataSources.FileName), shared[1].Path);
        var catalog = SavedDataSources.ForSettings(_temp.File("einstellungen.json"), settings);
        Assert.Equal(_temp.File(SavedDataSources.FileName), catalog.UserFile);
    }

    [WindowsFact]
    public void Ziel_einer_eigenen_Datenquelle_gilt_als_bestaetigt_nicht_im_Bereich_der_KI_und_nicht_aus_der_Bibliothek()
    {
        var unc = @"\\fileserver\daten\artikel.csv";
        var libraryFile = _temp.File("bibliothek", SavedDataSources.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(libraryFile)!);
        File.WriteAllText(libraryFile, SavedDataSources.Serialize([Articles(unc, "Bibliotheks-DB")]));
        var catalog = Catalog(new SharedDataSourceFile(libraryFile, SavedDataSourceOrigin.Library));
        catalog.Save(Articles(unc));
        var context = new DatabaseContext { DataSources = catalog };

        var own = new DatabaseSource { Name = "Artikel", SavedSource = new DataSourceReference { Name = "Artikel-DB" } };
        var (effective, trusted, _) = context.Effective(own);
        Assert.Equal(unc, effective.Connection.FilePath);
        Assert.Contains(DatabaseConnector.RemoteTarget(effective, context)!, trusted.ConfirmedTargets);

        var shared = new DatabaseSource { Name = "Artikel", SavedSource = new DataSourceReference { Name = "Bibliotheks-DB" } };
        Assert.Empty(context.Effective(shared).Context.ConfirmedTargets);

        using (PathGuard.TrustedHostsOnly()) Assert.Empty(context.Effective(own).Context.ConfirmedTargets);
    }

    [Fact]
    public void Kaputte_eigene_Datei_wird_gemeldet_und_nicht_ueberschrieben()
    {
        var catalog = Catalog();
        Directory.CreateDirectory(Path.GetDirectoryName(catalog.UserFile!)!);
        File.WriteAllText(catalog.UserFile!, "{\"etwas\": 1}");
        Assert.Empty(catalog.Entries);
        Assert.Single(catalog.Problems);
        Assert.Throws<SavedDataSourceException>(() => catalog.Save(Articles("a.csv")));
        Assert.Equal("{\"etwas\": 1}", File.ReadAllText(catalog.UserFile!));
    }
}
