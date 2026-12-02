// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Tests.Security;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Automation;

/// <summary>
/// C8, Spezifikation 0.3 §6.8 (SEC-039, SEC-044): Dateien, die ein Etikett nennt („Mit Datei verknüpfen“, Datenbankdateien), gelten
/// im Bereich der KI wie lesende Pfade. Der Text verknüpfter Dateien kommt nur mit <c>ai.readData</c> und nur aus festen Namen
/// mit Text-Endung außerhalb versteckter Ordner zur KI – in Vorschau, Übersicht, Prüfung und aufgelösten Werten.
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class AutomationLinkedFilesTests : IDisposable
{
    private const string Secret = "API_TOKEN=c8-probe-geheim";
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.FromHours(1)));
    private static readonly AutomationPolicy Standard = new(new PlaketteSettings());
    private static readonly AutomationPolicy ReadData = new(new PlaketteSettings { AiReadData = true });
    private readonly C8TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Write(string name, string content)
    {
        var path = _temp.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    // Ein Etikett, dessen Text den Inhalt der verknüpften Datei zeigt
    private static LabelDocument Linked(string fileName)
    {
        var document = C8Documents.Simple();
        document.PrimaryLabel.Functions.Add(new FileLinkFunction { Name = "Geheim", FileName = fileName });
        document.Items.Add(new TextItem { Id = "70000020", X = 3, Y = 30, Content = "{Geheim}", FontHeightMm = 4 });
        return document;
    }

    private static void NoSecret(string text) => Assert.DoesNotContain("c8-probe-geheim", text, StringComparison.Ordinal);

    public static TheoryData<string> SecretFiles() => new() { ".env", "id_rsa", "etikett.txt" };

    [Theory]
    [MemberData(nameof(SecretFiles))]
    public void Ohne_ai_readData_wird_keine_verknuepfte_Datei_gelesen(string name)
    {
        var path = Write(name, Secret);
        var document = Linked(path);

        var shown = AutomationPreview.Render(document, new AutomationPreviewRequest(), Standard, Clock);
        File.WriteAllText(path, "");
        var empty = AutomationPreview.Render(document, new AutomationPreviewRequest(), Standard, Clock);
        File.Delete(path);
        var missing = AutomationPreview.Render(document, new AutomationPreviewRequest(), Standard, Clock);
        File.WriteAllText(path, Secret);

        // Das Bild hängt nicht von der Datei ab: weder vom Inhalt noch davon, ob es sie gibt
        Assert.Equal(empty.Png, shown.Png);
        Assert.Equal(missing.Png, shown.Png);
        Assert.Contains("Geheim", shown.Missing);
        Assert.Empty(shown.Errors);
        Assert.Empty(missing.Errors);

        // Übersicht, Prüfung, aufgelöste Werte (wie data_resolve) und bereinigte Werte
        NoSecret(LabelOutline.Build(document, clock: Clock).ToJsonString());
        foreach (var issue in AutomationIssues.Check(document)) NoSecret(issue.Message);
        foreach (var issue in AutomationIssues.Check(document, policy: Standard)) NoSecret(issue.Message);
        var guarded = AutomationLinkedFiles.Guard(document, readData: false);
        Assert.Equal(["Geheim"], guarded.Withheld);
        Assert.Equal("{Geheim}", LabelExport.PreviewData(guarded.Document, 0, Clock).Values["Geheim"]);
        var raw = LabelExport.PreviewData(document, 0, Clock).Values;
        Assert.DoesNotContain("Geheim", AutomationRedaction.Values(document, raw, readData: false).Keys);
        // Das Dokument selbst bleibt unverändert
        Assert.IsType<FileLinkFunction>(Assert.Single(document.PrimaryLabel.Functions));
    }

    [Fact]
    public void Mit_ai_readData_nur_feste_Namen_mit_Text_Endung_ausserhalb_versteckter_Ordner()
    {
        foreach (var path in new[] { Write(".env", Secret), Write("id_rsa", Secret), Write(Path.Combine(".ssh", "schluessel.txt"), Secret) })
        {
            var result = AutomationPreview.Render(Linked(path), new AutomationPreviewRequest(), ReadData, Clock);
            var error = Assert.Single(result.Errors);
            Assert.Contains("Geheim", error, StringComparison.Ordinal);
            NoSecret(error);
            Assert.Equal(AutomationPreview.Render(Linked(path), new AutomationPreviewRequest(), Standard, Clock).Png, result.Png);
            var check = AutomationIssues.Check(Linked(path), policy: ReadData);
            Assert.Contains(check, i => i.Code == AutomationCodes.PathDenied && i.DataSource == "Geheim");
            foreach (var issue in check) NoSecret(issue.Message);
        }
        // Platzhalter im Namen: nicht prüfbar, also nicht gelesen
        var dynamic = AutomationPreview.Render(Linked(Path.Combine(_temp.Path, "{Artikel}.txt")), new AutomationPreviewRequest(), ReadData, Clock);
        Assert.Contains("{Artikel}", Assert.Single(dynamic.Errors), StringComparison.Ordinal);

        // Eine erlaubte Textdatei wird mit ai.readData gezeigt
        var allowed = Write("artikel.txt", Secret);
        var withText = AutomationPreview.Render(Linked(allowed), new AutomationPreviewRequest(), ReadData, Clock);
        Assert.Empty(withText.Errors);
        Assert.DoesNotContain("Geheim", withText.Missing);
        File.WriteAllText(allowed, "");
        Assert.NotEqual(withText.Png, AutomationPreview.Render(Linked(allowed), new AutomationPreviewRequest(), ReadData, Clock).Png);
    }

    [Theory]
    [InlineData("C:/x/.ssh/a.txt", true)]
    [InlineData("../.config/a.txt", true)]
    [InlineData("daten/a.txt", false)]
    [InlineData("../daten/a.csv", false)]
    [InlineData("a.TXT", false)]
    [InlineData("a.env", true)]
    [InlineData("id_rsa", true)]
    [InlineData("{Ordner}/a.txt", true)]
    [InlineData("", false)]
    public void Pruefung_der_Namen_ohne_Zugriff(string name, bool refused)
    {
        Assert.Equal(refused, AutomationLinkedFiles.Denial(name, _temp.Path, AutomationLinkedFiles.TextExtensions) is not null);
    }

    [Fact]
    public void Ordner_des_Etiketts_darf_selbst_versteckt_sein()
    {
        Assert.Null(AutomationLinkedFiles.Denial("a.txt", Path.Combine(_temp.Path, ".versteckt"), AutomationLinkedFiles.TextExtensions));
    }

    /// <summary>Kurze Namen (8.3, „SSH~1“ für „.ssh“) und Datenströme verbergen unter Windows, welche Datei gemeint ist.</summary>
    [WindowsFact]
    public void Kurze_Namen_und_Datenstroeme_werden_unter_Windows_abgelehnt()
    {
        foreach (var name in new[] { @"C:\Users\c8\SSH~1\x.txt", @"SSH~1\x.txt", "../CLAUDE~1/a.txt", "DATEN~12.TXT", @"C:\x\a.exe:x.txt", "a.zpl:x.txt" })
            Assert.NotNull(AutomationLinkedFiles.Denial(name, _temp.Path, AutomationLinkedFiles.TextExtensions));
        // Eine Tilde ohne folgende Ziffer ist ein gewöhnlicher Name
        Assert.Null(AutomationLinkedFiles.Denial("a~b.txt", _temp.Path, AutomationLinkedFiles.TextExtensions));

        // Auch eine vorhandene Datei hinter einem kurzen Namen bleibt ungelesen (Prüfung nur am Namen)
        Write(Path.Combine("SSH~1", "x.txt"), Secret);
        var result = AutomationPreview.Render(Linked(Path.Combine(_temp.Path, "SSH~1", "x.txt")), new AutomationPreviewRequest(), ReadData, Clock);
        NoSecret(Assert.Single(result.Errors));

        var entry = new AutomationWorkspace().Open(C8Documents.Simple(), WorkspaceOrigin.New);
        foreach (var fileName in new[] { Path.Combine(_temp.Path, "SSH~1", "x.txt"), @"SSH~1\x.txt" })
        {
            var ex = Assert.Throws<AutomationException>(() => LabelOperations.Apply(entry, Op("addFunction", "function", new FileLinkFunction { Name = "Geheim", FileName = fileName }), Standard));
            Assert.Equal(AutomationCodes.PathDenied, ex.Code);
            NoSecret(ex.Message);
        }
        Assert.Empty(entry.Document.PrimaryLabel.Functions);
    }

    [Theory]
    [InlineData(@"C:\Users\c8\SSH~1\x.txt", true)]
    [InlineData(@"SSH~1\x.txt", true)]
    [InlineData("daten/PROGRA~2/a.txt", true)]
    [InlineData("a~b.txt", false)]
    [InlineData("a~.txt", false)]
    [InlineData("daten/a.txt", false)]
    public void Kurze_Namen_am_Namen_erkannt(string path, bool expected)
    {
        Assert.Equal(expected, AutomationLinkedFiles.HasShortName(path));
    }

    // ================= label_edit =================

    private static JsonNode Op(string op, string key, object value, string? name = null)
    {
        var node = new JsonObject { ["op"] = op };
        if (name is not null) node["name"] = name;
        node[key] = value switch
        {
            DataFunction f => JsonSerializer.SerializeToNode(f, LabelFile.JsonOptions),
            DatabaseSource d => JsonSerializer.SerializeToNode(d, LabelFile.JsonOptions),
            JsonNode n => n,
            _ => throw new ArgumentException(null, nameof(value)),
        };
        return new JsonArray(node);
    }

    [Fact]
    public void Bearbeiten_lehnt_verknuepfte_Dateien_ab_die_die_Pruefung_nicht_bestehen()
    {
        var workspace = new AutomationWorkspace();
        var entry = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.New);
        var secretFile = Write("id_rsa", Secret);
        var env = Write(".env", Secret);

        foreach (var fileName in new[] { secretFile, env, Path.Combine(_temp.Path, "{Artikel}.txt") })
        {
            var ex = Assert.Throws<AutomationException>(() => LabelOperations.Apply(entry, Op("addFunction", "function", new FileLinkFunction { Name = "Geheim", FileName = fileName }), Standard));
            Assert.Equal(AutomationCodes.PathDenied, ex.Code);
            NoSecret(ex.Message);
            Assert.Empty(entry.Document.PrimaryLabel.Functions);
        }
        var csv = Assert.Throws<AutomationException>(() => LabelOperations.Apply(entry, Op("addDatabase", "database",
            new DatabaseSource { Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = env } }), Standard));
        Assert.Equal(AutomationCodes.PathDenied, csv.Code);

        // Erlaubt: Textdatei mit passender Endung, Grafik-Verknüpfung (wird nur als Bild gelesen), CSV mit Endung
        var text = Write("artikel.txt", "x");
        LabelOperations.Apply(entry, Op("addFunction", "function", new FileLinkFunction { Name = "Text", FileName = text }), Standard);
        LabelOperations.Apply(entry, Op("addFunction", "function", new FileLinkFunction { Name = "Bild", FileName = secretFile, Content = FileLinkContent.Graphic }), Standard);
        LabelOperations.Apply(entry, Op("addDatabase", "database",
            new DatabaseSource { Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = Write("kunden.csv", "Name\n") } }), Standard);

        // Ändern: aus der Grafik wird Text, der Pfad einer Datenbank zeigt auf eine fremde Datei
        Assert.Equal(AutomationCodes.PathDenied, Assert.Throws<AutomationException>(() =>
            LabelOperations.Apply(entry, Op("updateFunction", "set", new JsonObject { ["content"] = "text" }, "Bild"), Standard)).Code);
        Assert.Equal(AutomationCodes.PathDenied, Assert.Throws<AutomationException>(() =>
            LabelOperations.Apply(entry, Op("updateDatabase", "set", new JsonObject { ["connection"] = new JsonObject { ["filePath"] = secretFile } }, "Kunden"), Standard)).Code);
    }

    [Fact]
    public void Vorhandene_Verknuepfung_eines_Imports_haelt_andere_Aenderungen_nicht_auf()
    {
        var workspace = new AutomationWorkspace();
        var entry = workspace.Open(Linked(Write("id_rsa", Secret)), WorkspaceOrigin.Import);

        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"update","id":"70000001","set":{"x":5}}]"""), Standard);
        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"updateFunction","name":"Geheim","set":{"description":"alt"}}]"""), Standard);

        Assert.Equal(2, entry.Revision);
    }

    [Fact]
    public void Datenbankdatei_ohne_Endung_ihrer_Art_wird_in_der_Vorschau_nicht_gelesen()
    {
        var env = Write(".env", "Name\n" + Secret + "\n");
        var document = C8Documents.Simple();
        document.PrimaryLabel.Databases.Add(new DatabaseSource
        {
            Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = env },
            Tables = [new DatabaseTable { Name = "kunden", Fields = [new DatabaseField { Name = "Name" }] }],
        });
        document.Items.Add(new TextItem { X = 3, Y = 30, Content = "{Kunden.Name}" });

        var ex = Assert.Throws<AutomationException>(() => AutomationPreview.Render(document, new AutomationPreviewRequest { Record = 1 }, ReadData, Clock));

        Assert.Equal(AutomationCodes.PathDenied, ex.Code);
        NoSecret(ex.Message);
    }
}
