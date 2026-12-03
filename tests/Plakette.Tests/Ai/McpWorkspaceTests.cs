// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Plakette.Ai;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.TestLabels;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Tests.Security;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Ai;

/// <summary>
/// C9: Arbeitsbereich und Werkzeuge im Einzelnen (Kennungen, Ansichten von label_get, Rückgängig, Schließen, Bibliothek nur
/// lesend, Katalog, Drucker, Argumente) sowie Abnahme 7 (Größen: seitenweise mit cursor, Bild, Druckercode, Eingabe),
/// Gleichzeitigkeit und Abbruch.
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class McpWorkspaceTests
{
    [Fact]
    public async Task Unbekannte_Kennung_mit_Hinweis_neu_oeffnen_und_Schliessen()
    {
        await using var host = await McpTestHost.StartAsync();
        const string Unknown = "doc_aaaaaaaaaaaaaaaaaaaaaaaaaa";
        var error = await host.FailAsync("label_get", new { document = Unknown });
        Assert.Equal(AutomationCodes.DocumentUnknown, (string?)error["code"]);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Document_Unknown, Unknown), (string?)error["message"]);
        var document = await host.NewLabelAsync();
        Assert.True((bool)(await host.OkAsync("label_close", new { document }))["closed"]!);
        Assert.Equal(AutomationCodes.DocumentUnknown, (string?)(await host.FailAsync("label_close", new { document }))["code"]);
    }

    [Fact]
    public async Task Ohne_ai_live_ist_live_abgeschaltet_mit_ai_live_nicht_verbunden()
    {
        await using var host = await McpTestHost.StartAsync();
        Assert.Equal(AutomationCodes.LiveDisabled, (string?)(await host.FailAsync("label_get", new { document = "live" }))["code"]);
        host.WriteSettings(host.Default() with { AiLive = true });
        Assert.Equal(AutomationCodes.LiveNotConnected, (string?)(await host.FailAsync("label_get", new { document = "live" }))["code"]);
        Assert.Equal(AutomationCodes.LiveNotConnected, (string?)(await host.FailAsync("label_edit", new JsonObject { ["document"] = "live:1234", ["operations"] = new JsonArray() }))["code"]);
        // C10: label_save speichert „live“ über die App – ohne Verbindung „nicht verbunden“
        Assert.Equal(AutomationCodes.LiveNotConnected, (string?)(await host.FailAsync("label_save", new { document = "live", path = Path.Combine(host.Output, "x.plakette") }))["code"]);
    }

    [Fact]
    public async Task Ansichten_von_label_get()
    {
        await using var host = await McpTestHost.StartAsync();
        var file = Path.Combine(host.Output, "einfach.plakette");
        LabelFile.Save(C8Documents.Simple(), file);
        var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;

        var outline = await host.OkAsync("label_get", new { document });
        Assert.Equal(document, (string?)outline["document"]);
        Assert.Equal("{Artikel}", (string?)outline["labels"]![0]!["pages"]![0]!["items"]![0]!["content"]);
        var full = await host.OkAsync("label_get", new { document, view = "full" });
        Assert.Single(full["file"]!["labels"]!.AsArray());
        var items = await host.OkAsync("label_get", new { document, view = "items", itemIds = new[] { "70000002", "fehlt" } });
        var item = items["labels"]![0]!["pages"]![0]!["items"]!.AsArray().Single()!;
        Assert.Equal("barcode", (string?)item["type"]);
        Assert.Equal(["fehlt"], items["notFound"]!.AsArray().Select(n => (string?)n));
        var setup = await host.OkAsync("label_get", new { document, view = "setup" });
        Assert.Equal(60, (double)setup["labels"]![0]!["setup"]!["widthMm"]!);
        var data = await host.OkAsync("label_get", new { document, view = "data" });
        Assert.Equal("Artikel", (string?)data["labels"]![0]!["variables"]![0]!["name"]);
        await host.OkAsync("label_get", new { document, view = "assets" });
        Assert.Equal(AutomationCodes.OperationNotFound, (string?)(await host.FailAsync("label_get", new { document, label = 3 }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_get", new { document, view = "alles" }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_get", new { document, path = file }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_get", new { document, unbekannt = 1 }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_get", new { document, label = "eins" }))["code"]);
        // Über den Pfad ohne Kennung
        var byPath = await host.OkAsync("label_get", new { path = file, view = "setup" });
        Assert.Null(byPath["document"]);
    }

    [Fact]
    public async Task Bearbeiten_Rueckgaengig_und_Revision()
    {
        await using var host = await McpTestHost.StartAsync();
        var document = await host.NewLabelAsync();
        var operations = JsonNode.Parse("""[{"op": "add", "item": {"type": "text", "id": "c9a", "x": 1, "y": 1, "content": "A"}}]""");
        await host.OkAsync("label_edit", new JsonObject { ["document"] = document, ["operations"] = operations!.DeepClone(), ["description"] = "erster Text" });
        var dry = await host.OkAsync("label_edit", new JsonObject { ["document"] = document, ["operations"] = JsonNode.Parse("""[{"op": "update", "id": "c9a", "set": {"x": 5}}]"""), ["dryRun"] = true });
        Assert.Equal(1, (int)dry["revision"]!);
        Assert.True((bool)dry["dryRun"]!);
        Assert.Equal(AutomationCodes.OperationRevision, (string?)(await host.FailAsync("label_edit", new JsonObject
        {
            ["document"] = document, ["operations"] = new JsonArray(), ["expectedRevision"] = 7,
        }))["code"]);
        var refused = await host.FailAsync("label_edit", new JsonObject { ["document"] = document, ["operations"] = JsonNode.Parse("""[{"op": "update", "id": "c9a", "set": {"farbe": 5}}]""") });
        Assert.Equal(AutomationCodes.OperationProperty, (string?)refused["code"]);
        Assert.NotNull(refused["path"]);
        var undo = await host.OkAsync("label_undo", new { document });
        Assert.Equal(2, (int)undo["revision"]!);
        Assert.Equal("erster Text", (string?)undo["undone"]![0]!["description"]);
        Assert.Empty((await host.OkAsync("label_undo", new { document }))["undone"]!.AsArray());
    }

    [Fact]
    public async Task Testetikett_der_KI_ist_das_ICT_Testetikett_fuer_Drucker_und_Groesse()
    {
        await using var host = await McpTestHost.StartAsync();
        var printer = new PrinterDefinition("c9druck1", "Versand", PrinterKind.File, Path.Combine(host.Output, "druck.zpl"), 300);
        host.WriteSettings(host.Default() with { Printers = [printer] });
        // Ohne Größe: das Vorgabeformat des Druckers (50 × 25 mm), in seiner Auflösung und an ihn gebunden
        var created = await host.OkAsync("label_new", new { testLabel = true, printerId = "c9druck1" });
        var label = created["outline"]!["labels"]![0]!;
        Assert.Equal((50.0, 25.0, 300), ((double)label["widthMm"]!, (double)label["heightMm"]!, (int)label["dpi"]!));
        Assert.Equal("c9druck1", (string?)label["printer"]!["printerId"]);
        var full = await host.OkAsync("label_get", new { document = (string)created["document"]!, view = "full" });
        var json = full.ToJsonString();
        Assert.Contains(TestLabelBrand.Url, json, StringComparison.Ordinal);
        Assert.Contains("Versand", json, StringComparison.Ordinal);
        // Mit Größe: dafür gestaltet (Versandetikett mit Werbetext und Fußzeile)
        var large = await host.OkAsync("label_new", new { testLabel = true, widthMm = 100, heightMm = 150 });
        var largeLabel = large["outline"]!["labels"]![0]!;
        Assert.Equal((100.0, 150.0, 203), ((double)largeLabel["widthMm"]!, (double)largeLabel["heightMm"]!, (int)largeLabel["dpi"]!));
        var largeJson = (await host.OkAsync("label_get", new { document = (string)large["document"]!, view = "full" })).ToJsonString();
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(PrinterStrings.Printers_TestLabel_Footer)[1..^1], largeJson, StringComparison.Ordinal);
        // Eine Größe, die keine Vorlage hat, bekommt die nächstpassende Gestaltung
        var odd = await host.OkAsync("label_new", new { testLabel = true, widthMm = 70, heightMm = 35 });
        Assert.Equal(70.0, (double)odd["outline"]!["labels"]![0]!["widthMm"]!);
    }

    [Fact]
    public async Task Neues_Etikett_aus_dem_Katalog_mit_Drucker()
    {
        await using var host = await McpTestHost.StartAsync();
        var printer = new PrinterDefinition("c9druck1", "Versand", PrinterKind.File, Path.Combine(host.Output, "druck.zpl"), 300);
        host.WriteSettings(host.Default() with { Printers = [printer], BlockedPrinters = ["Versand"] });
        var stocks = await host.OkAsync("stock_search", new { text = "100", limit = 3 });
        Assert.InRange(stocks["stocks"]!.AsArray().Count, 1, 3);
        var stock = stocks["stocks"]![0]!;
        var created = await host.OkAsync("label_new", new { stockId = (string)stock["id"]!, printerId = "c9druck1" });
        var label = created["outline"]!["labels"]![0]!;
        Assert.Equal((double)stock["widthMm"]!, (double)label["widthMm"]!);
        Assert.Equal(300, (int)label["dpi"]!);
        Assert.Equal("c9druck1", (string?)label["printer"]!["printerId"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_new", new { stockId = "gibt-es-nicht" }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_new", new { widthMm = 50 }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_new", new { widthMm = 50, heightMm = 30, dpi = 250 }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_new", new { printerId = "fehlt" }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("stock_search", new { source = "fremd" }))["code"]);

        var printers = await host.OkAsync("printer_list");
        var entry = printers["printers"]![0]!;
        Assert.Equal("c9druck1", (string?)entry["id"]);
        Assert.Equal("zpl", (string?)entry["language"]);
        Assert.True((bool)entry["blocked"]!);
        Assert.True((bool)entry["default"]!);
        Assert.DoesNotContain("druck.zpl", printers.ToJsonString(), StringComparison.Ordinal);
        // Profilwarnungen und Sprache über label_check mit Drucker
        var check = await host.OkAsync("label_check", new { document = (string)created["document"]!, printerId = "c9druck1" });
        Assert.NotNull(check["issues"]);
    }

    [Fact]
    public async Task Bibliothek_nur_lesend()
    {
        await using var host = await McpTestHost.StartAsync();
        var root = host.Temp.File("bibliothek");
        var library = TemplateLibrary.Create(root, new LibraryUser("tester", "rechner"), host.Environment.Clock, "Test");
        library.Add("Versand/paket.plakette", LabelFile.SerializeToUtf8(C8Documents.Simple()), "erste");
        var changed = C8Documents.Simple();
        changed.PrimaryLabel.Description = "zweite Fassung";
        library.Commit("Versand/paket.plakette", LabelFile.SerializeToUtf8(changed), "zweite");
        host.WriteSettings(host.Default() with { LibraryFolders = [root], AiFolders = [host.Output, root] });

        var list = await host.OkAsync("library_list");
        Assert.Equal("Versand/paket.plakette", (string?)list["templates"]![0]!["path"]);
        Assert.Equal(2, (int)list["templates"]![0]!["latestVersion"]!);
        Assert.Single((await host.OkAsync("library_list", new { search = "paket" }))["templates"]!.AsArray());
        Assert.Single((await host.OkAsync("library_list", new { library = "bibliothek", folder = "Versand" }))["templates"]!.AsArray());
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("library_list", new { library = "andere" }))["code"]);
        var history = await host.OkAsync("library_history", new { template = "Versand/paket.plakette" });
        Assert.Equal([1, 2], history["versions"]!.AsArray().Select(v => (int)v!["number"]!));

        var opened = await host.OkAsync("library_open", new { template = "Versand/paket.plakette", version = 1 });
        Assert.True((bool)opened["readOnly"]!);
        var document = (string)opened["document"]!;
        Assert.Equal(AutomationCodes.OperationProtected, (string?)(await host.FailAsync("label_edit", new JsonObject
        {
            ["document"] = document, ["operations"] = JsonNode.Parse("""[{"op": "add", "item": {"type": "text", "x": 1, "y": 1, "content": "A"}}]"""),
        }))["code"]);
        // Kopie außerhalb der Bibliothek ja, in den Bibliotheksordner nie
        await host.OkAsync("label_save", new { document, path = Path.Combine(host.Output, "kopie.plakette") });
        Assert.Equal(AutomationCodes.PathDenied, (string?)(await host.FailAsync("label_save", new { document, path = Path.Combine(root, "Versand", "neu.plakette") }))["code"]);
        Assert.StartsWith("library.", (string?)(await host.FailAsync("library_history", new { template = "fehlt.plakette" }))["code"], StringComparison.Ordinal);
        host.WriteSettings(host.Default());
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("library_list"))["code"]);
    }

    [Fact]
    public async Task Textergebnisse_ohne_maxResultSizeChars_haben_hoechstens_40000_Zeichen()
    {
        await using var host = await McpTestHost.StartAsync();
        // 500 Texte außerhalb des Etiketts: große Gliederung, viele Befunde, lange Auflösung
        var big = C8Documents.Simple();
        for (int i = 0; i < 500; i++)
            big.Items.Add(new TextItem { Id = "c9t" + i.ToString("D4", CultureInfo.InvariantCulture), X = 500, Y = 500, Content = new string('x', 150) + i, FontHeightMm = 1 });
        var file = Path.Combine(host.Output, "gross.plakette");
        LabelFile.Save(big, file);

        // label_open: ohne Gliederung (outlineTooLarge), Befunde gekürzt; die Gliederung seitenweise über label_get
        var open = await host.CallAsync("label_open", new { path = file });
        Assert.True(Chars(open) <= AutomationLimits.MaxTextChars, Chars(open).ToString(CultureInfo.InvariantCulture));
        var opened = JsonNode.Parse(McpTestHost.Text(open))!;
        var document = (string)opened["document"]!;
        Assert.True((bool)opened["outlineTooLarge"]!);
        Assert.Null(opened["outline"]);
        var outline = await host.CallAsync("label_get", new { document });
        Assert.Contains("c9t0499", McpTestHost.Text(outline), StringComparison.Ordinal);

        // label_check: höchstens 40 000 Zeichen, Fehler zuerst, Zähler über alle Befunde
        var check = await host.CallAsync("label_check", new { document });
        Assert.True(Chars(check) <= AutomationLimits.MaxTextChars, Chars(check).ToString(CultureInfo.InvariantCulture));
        var checkedResult = JsonNode.Parse(McpTestHost.Text(check))!;
        Assert.True((bool)checkedResult["truncated"]!);
        var issues = checkedResult["issues"]!.AsArray();
        Assert.True((int)checkedResult["errors"]! + (int)checkedResult["warnings"]! > issues.Count);
        Assert.Equal(issues.Select(i => (string?)i!["severity"] == "error" ? 0 : 1).Order(), issues.Select(i => (string?)i!["severity"] == "error" ? 0 : 1));
        Assert.Empty(SchemaCheck.Mismatches(check.StructuredContent!.Value, (await host.Client.ListToolsAsync()).Single(t => t.Name == "label_check").ProtocolTool.OutputSchema!.Value));

        // data_resolve: Seiten von höchstens 40 000 Zeichen, die zusammen das ganze JSON ergeben
        var text = new System.Text.StringBuilder();
        string? cursor = null;
        int pages = 0;
        do
        {
            var result = await host.CallAsync("data_resolve", cursor is null ? new { document } : new { document, cursor });
            Assert.True(result.IsError != true, McpTestHost.Text(result));
            Assert.True(Chars(result) <= AutomationLimits.MaxTextChars, Chars(result).ToString(CultureInfo.InvariantCulture));
            text.Append(McpTestHost.Text(result));
            cursor = (string?)JsonNode.Parse(((TextContentBlock)result.Content[1]).Text)!["nextCursor"];
            pages++;
        }
        while (cursor is not null);
        Assert.True(pages >= 2);
        Assert.Contains(JsonNode.Parse(text.ToString())!["items"]!.AsArray(), i => (string?)i!["id"] == "c9t0499");
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("data_resolve", new { document, cursor = "kaputt" }))["code"]);
        // Ein Cursor wie der von label_get (ohne Zeit der Auflösung) gilt hier nicht
        var getCursor = AutomationLimits.Page(new string('a', 100), null, 10).NextCursor;
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("data_resolve", new { document, cursor = getCursor }))["code"]);

        // label_import: dieselbe Grenze (ZPL mit 500 Feldern)
        var zpl = new System.Text.StringBuilder("^XA\n");
        for (int i = 0; i < 500; i++) zpl.Append("^FO10,").Append(10 + i).Append("^A0N,20,20^FD").Append(new string('y', 150)).Append(i).Append("^FS\n");
        zpl.Append("^XZ\n");
        var zplFile = Path.Combine(host.Output, "gross.zpl");
        File.WriteAllText(zplFile, zpl.ToString());
        var import = await host.CallAsync("label_import", new { path = zplFile });
        Assert.True(import.IsError != true, McpTestHost.Text(import));
        Assert.True(Chars(import) <= AutomationLimits.MaxTextChars, Chars(import).ToString(CultureInfo.InvariantCulture));
        Assert.True((bool)JsonNode.Parse(McpTestHost.Text(import))!["outlineTooLarge"]!);

        // library_open, library_list und library_history
        var root = host.Temp.File("bibliothek");
        var library = TemplateLibrary.Create(root, new LibraryUser("tester", "rechner"), host.Environment.Clock, "Test");
        for (int i = 0; i < 3; i++)
        {
            var path = "Gross/vorlage" + i.ToString(CultureInfo.InvariantCulture) + ".plakette";
            library.Add(path, LabelFile.SerializeToUtf8(big), new string('k', 20_000));
            // Neue Version nur bei geändertem Inhalt
            var changed = LabelFile.DeserializeExact(LabelFile.Serialize(big));
            changed.PrimaryLabel.Description = "zweite Fassung";
            library.Commit(path, LabelFile.SerializeToUtf8(changed), new string('l', 20_000));
            library.SetDescription(path, new string('d', 20_000));
        }
        // 300 Drucker (Dateidrucker, nie angesprochen): printer_list seitenweise
        var printers = Enumerable.Range(0, 300).Select(i => new PrinterDefinition("c9p" + i.ToString("D4", CultureInfo.InvariantCulture),
            "Drucker " + i.ToString(CultureInfo.InvariantCulture), PrinterKind.File, Path.Combine(host.Output, "d.zpl"), 203)).ToList();
        host.WriteSettings(host.Default() with { LibraryFolders = [root], Printers = printers });
        var libraryOpen = await host.CallAsync("library_open", new { template = "Gross/vorlage0.plakette" });
        Assert.True(Chars(libraryOpen) <= AutomationLimits.MaxTextChars, Chars(libraryOpen).ToString(CultureInfo.InvariantCulture));
        Assert.True((bool)JsonNode.Parse(McpTestHost.Text(libraryOpen))!["outlineTooLarge"]!);
        foreach (var (tool, arguments) in new (string, Func<string?, object>)[]
        {
            ("library_list", c => c is null ? new { } : new { cursor = c }),
            ("library_history", c => c is null ? new { template = "Gross/vorlage1.plakette" } : new { template = "Gross/vorlage1.plakette", cursor = c }),
            ("printer_list", c => c is null ? new { } : new { cursor = c }),
        })
        {
            text.Clear();
            cursor = null;
            pages = 0;
            do
            {
                var result = await host.CallAsync(tool, arguments(cursor));
                Assert.True(result.IsError != true, McpTestHost.Text(result));
                Assert.True(Chars(result) <= AutomationLimits.MaxTextChars, tool + ": " + Chars(result).ToString(CultureInfo.InvariantCulture));
                text.Append(McpTestHost.Text(result));
                cursor = result.Content.Count > 1 ? (string?)JsonNode.Parse(((TextContentBlock)result.Content[1]).Text)!["nextCursor"] : null;
                pages++;
            }
            while (cursor is not null);
            Assert.True(pages >= 2, tool);
            var joined = JsonNode.Parse(text.ToString());
            Assert.NotNull(joined);
            if (tool == "printer_list") Assert.Equal(300, joined["printers"]!.AsArray().Count);
            Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync(tool, arguments("kaputt")))["code"]);
        }

        static int Chars(CallToolResult result) => result.Content.OfType<TextContentBlock>().Sum(t => t.Text.Length);
    }

    [Fact]
    public async Task Kennungen_von_label_edit_und_Angaben_von_Vorschau_Export_und_Druckercode_sind_begrenzt()
    {
        await using var host = await McpTestHost.StartAsync();
        var outputSchema = (await host.Client.ListToolsAsync()).Single(t => t.Name == "label_edit").ProtocolTool.OutputSchema!.Value;

        // label_edit: eine Gruppe mit 4 000 Texten bringt alle Kennungen in created bzw. deleted
        var document = await host.NewLabelAsync(100, 100);
        var children = new JsonArray();
        for (int i = 0; i < 4000; i++)
            children.Add(new JsonObject { ["type"] = "text", ["id"] = "c9g" + i.ToString("D5", CultureInfo.InvariantCulture), ["x"] = 1, ["y"] = 1, ["content"] = "A" });
        var add = new JsonArray(new JsonObject { ["op"] = "add", ["item"] = new JsonObject { ["type"] = "group", ["id"] = "c9gruppe", ["items"] = children } });
        foreach (var operations in new[] { add, new JsonArray(new JsonObject { ["op"] = "delete", ["ids"] = new JsonArray("c9gruppe") }) })
        {
            var edit = await host.CallAsync("label_edit", new JsonObject { ["document"] = document, ["operations"] = operations });
            Assert.True(edit.IsError != true, McpTestHost.Text(edit));
            Assert.True(Chars(edit) <= AutomationLimits.MaxTextChars, Chars(edit).ToString(CultureInfo.InvariantCulture));
            Assert.True(edit.StructuredContent!.Value.GetRawText().Length <= AutomationLimits.MaxTextChars);
            Assert.Empty(SchemaCheck.Mismatches(edit.StructuredContent!.Value, outputSchema));
            var result = JsonNode.Parse(McpTestHost.Text(edit))!;
            Assert.True((bool)result["truncated"]!);
            var list = result["createdTotal"] is not null ? "created" : "deleted";
            Assert.Equal(4001, (int)result[list + "Total"]!);
            Assert.InRange(result[list]!.AsArray().Count, 1, 4000);
        }

        // 1 500 abgefragte Variablen ohne Wert: missing in Vorschau, Export und Druckercode gekürzt
        var many = C8Documents.Simple();
        for (int i = 0; i < 1500; i++)
            many.PrimaryLabel.Variables.Add(new PromptVariable { Name = "Abfrage_mit_langem_Namen_" + i.ToString("D4", CultureInfo.InvariantCulture), DefaultValue = "x" });
        var file = Path.Combine(host.Output, "viele.plakette");
        LabelFile.Save(many, file);
        var opened = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;
        var preview = await host.CallAsync("label_preview", new { document = opened, maxPx = 64 });
        Assert.True(preview.IsError != true, McpTestHost.Text(preview));
        Truncated(((TextContentBlock)preview.Content[1]).Text, AutomationLimits.MaxTextChars);
        var export = await host.CallAsync("label_export", new { document = opened, format = "zpl", outputPath = Path.Combine(host.Output, "viele.zpl") });
        Assert.True(export.IsError != true, McpTestHost.Text(export));
        Assert.Single(export.Content);
        Truncated(McpTestHost.Text(export), AutomationLimits.MaxTextChars);
        var code = await host.CallAsync("label_printer_code", new { document = opened });
        Assert.True(code.IsError != true, McpTestHost.Text(code));
        Truncated(((TextContentBlock)code.Content[1]).Text, AutomationLimits.MaxTextChars);

        // Druckercode nahe 200 000 Zeichen: Code und Angaben zusammen innerhalb von maxResultSizeChars. Die Länge je Text wird
        // zuerst gemessen (je nach Schrift als Text oder Grafik), dann so viele Texte, dass der Code knapp unter der Grenze bleibt.
        int baseChars = McpTestHost.Text(code).Length;
        var nearFile = Path.Combine(host.Output, "nahe.plakette");
        AddTexts(many, 0, 1);
        LabelFile.Save(many, nearFile);
        var one = await host.CallAsync("label_printer_code", new { path = nearFile });
        Assert.True(one.IsError != true, McpTestHost.Text(one));
        int perText = McpTestHost.Text(one).Length - baseChars;
        AddTexts(many, 1, (AutomationLimits.MaxPrinterCodeChars - 10_000 - baseChars) / perText);
        LabelFile.Save(many, nearFile);
        var near = await host.CallAsync("label_printer_code", new { path = nearFile });
        Assert.True(near.IsError != true, McpTestHost.Text(near));
        int codeChars = McpTestHost.Text(near).Length;
        Assert.InRange(codeChars, AutomationLimits.MaxPrinterCodeChars - 30_000, AutomationLimits.MaxPrinterCodeChars);
        Assert.True(Chars(near) <= PlaketteTools.MaxPrinterCodeResultChars, Chars(near).ToString(CultureInfo.InvariantCulture));
        Truncated(((TextContentBlock)near.Content[1]).Text, PlaketteTools.MaxPrinterCodeResultChars - codeChars);

        static void AddTexts(LabelDocument document, int from, int to)
        {
            for (int i = from; i < to; i++)
                document.Items.Add(new TextItem { Id = "c9t" + i.ToString("D4", CultureInfo.InvariantCulture), X = 1, Y = 1, Content = new string('x', 40) + i.ToString("D4", CultureInfo.InvariantCulture), FontHeightMm = 1 });
        }

        static void Truncated(string details, int maxChars)
        {
            Assert.True(details.Length <= maxChars, details.Length.ToString(CultureInfo.InvariantCulture));
            var info = JsonNode.Parse(details)!;
            Assert.True((bool)info["truncated"]!);
            Assert.Equal(1501, (int)info["missingTotal"]!);
            Assert.InRange(info["missing"]!.AsArray().Count, 0, 1500);
        }

        static int Chars(CallToolResult result) => result.Content.OfType<TextContentBlock>().Sum(t => t.Text.Length);
    }

    [Fact]
    public async Task Listen_von_label_edit_teilen_sich_den_Platz_kurze_bleiben_ganz()
    {
        await using var host = await McpTestHost.StartAsync();
        var document = await host.NewLabelAsync(100, 100);

        // Eine Gruppe mit 5 000 Texten, drei davon mit demselben Namen (Befund item.name.duplicate): die neuen Befunde bleiben
        // ganz, created wird gekürzt
        var children = new JsonArray();
        for (int i = 0; i < 5000; i++)
            children.Add(new JsonObject { ["type"] = "text", ["id"] = "c9u" + i.ToString("D5", CultureInfo.InvariantCulture), ["x"] = 1, ["y"] = 1, ["content"] = "A" });
        for (int i = 0; i < 3; i++)
            children.Add(new JsonObject { ["type"] = "text", ["id"] = "c9b" + i.ToString(CultureInfo.InvariantCulture), ["name"] = "c9doppelt", ["x"] = 1, ["y"] = 1, ["content"] = "B" });
        var add = new JsonArray(new JsonObject { ["op"] = "add", ["item"] = new JsonObject { ["type"] = "group", ["id"] = "c9gruppe", ["items"] = children } });
        var added = await host.CallAsync("label_edit", new JsonObject { ["document"] = document, ["operations"] = add });
        Assert.True(added.IsError != true, McpTestHost.Text(added));
        Assert.True(McpTestHost.Text(added).Length <= AutomationLimits.MaxTextChars);
        var result = JsonNode.Parse(McpTestHost.Text(added))!;
        Assert.True((bool)result["truncated"]!);
        Assert.Equal(5004, (int)result["createdTotal"]!);
        Assert.Contains(result["issues"]!["new"]!.AsArray(), i => ((string?)i!["itemId"])?.StartsWith("c9b", StringComparison.Ordinal) == true);
        Assert.Null(result["issues"]!["truncated"]);

        // ungroup: die Gruppe (eine Kennung) steht ganz in deleted, nur changed wird gekürzt
        var ungroup = await host.CallAsync("label_edit", new JsonObject { ["document"] = document, ["operations"] = new JsonArray(new JsonObject { ["op"] = "ungroup", ["id"] = "c9gruppe" }) });
        Assert.True(ungroup.IsError != true, McpTestHost.Text(ungroup));
        Assert.True(McpTestHost.Text(ungroup).Length <= AutomationLimits.MaxTextChars);
        var ungrouped = JsonNode.Parse(McpTestHost.Text(ungroup))!;
        Assert.Equal(["c9gruppe"], ungrouped["deleted"]!.AsArray().Select(n => (string?)n));
        Assert.Null(ungrouped["deletedTotal"]);
        Assert.True((bool)ungrouped["truncated"]!);
        Assert.Equal(5003, (int)ungrouped["changedTotal"]!);
        Assert.InRange(ungrouped["changed"]!.AsArray().Count, 1, 5002);
    }

    [Fact]
    public void Gemeinsames_Kuerzen_verteilt_den_Platz_und_laesst_kurze_Listen_ganz()
    {
        var info = new JsonObject
        {
            ["missing"] = new JsonArray([.. Enumerable.Range(0, 3).Select(i => (JsonNode)("m" + i))]),
            ["errors"] = new JsonArray([.. Enumerable.Range(0, 5000).Select(i => (JsonNode)("Fehler " + i.ToString("D5", CultureInfo.InvariantCulture)))]),
        };
        PlaketteTools.Details(info, 2000);
        Assert.True(info.ToJsonString(PlaketteTools.JsonText).Length <= 2000);
        Assert.Equal(3, info["missing"]!.AsArray().Count);
        Assert.Null(info["missingTotal"]);
        Assert.Equal(5000, (int)info["errorsTotal"]!);
        Assert.True((bool)info["truncated"]!);

        // Zwei lange Listen: beide gekürzt, beide mit Einträgen
        info["missing"] = new JsonArray([.. Enumerable.Range(0, 5000).Select(i => (JsonNode)("Abfrage " + i))]);
        info["errors"] = new JsonArray([.. Enumerable.Range(0, 5000).Select(i => (JsonNode)("Fehler " + i))]);
        info.Remove("errorsTotal");
        info.Remove("truncated");
        PlaketteTools.Details(info, 2000);
        Assert.True(info.ToJsonString(PlaketteTools.JsonText).Length <= 2000);
        Assert.InRange(info["missing"]!.AsArray().Count, 50, 4999);
        Assert.InRange(info["errors"]!.AsArray().Count, 50, 4999);
        Assert.Equal(5000, (int)info["missingTotal"]!);
        Assert.Equal(5000, (int)info["errorsTotal"]!);

        // Passt alles: nichts gekürzt, keine Merkmale
        var small = new JsonObject { ["missing"] = new JsonArray("a"), ["errors"] = new JsonArray("b") };
        PlaketteTools.Details(small, 2000);
        Assert.Equal("""{"missing":["a"],"errors":["b"]}""", small.ToJsonString(PlaketteTools.JsonText));
    }

    [Fact]
    public async Task Fehlertexte_vieler_ungueltiger_Strichcodes_haben_hoechstens_40000_Zeichen()
    {
        await using var host = await McpTestHost.StartAsync();
        var many = C8Documents.Simple();
        for (int i = 0; i < 3000; i++)
            many.Items.Add(new BarcodeItem { Id = "c9e" + i.ToString("D4", CultureInfo.InvariantCulture), X = 1, Y = 1, Symbology = Symbology.Ean13, Content = "ABC" + i.ToString("D4", CultureInfo.InvariantCulture), ModuleWidthDots = 2 });
        var file = Path.Combine(host.Output, "strichcodes.plakette");
        LabelFile.Save(many, file);
        var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;
        bool cut = false;
        var calls = new (string Tool, object Arguments)[]
        {
            ("label_export", new { document, format = "png", outputPath = Path.Combine(host.Output, "fehler.png") }),
            ("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "fehler.pdf") }),
            ("label_printer_code", new { document }),
            ("label_preview", new { document, maxPx = 64 }),
        };
        foreach (var (tool, arguments) in calls)
        {
            var result = await host.CallAsync(tool, arguments);
            foreach (var text in result.Content.OfType<TextContentBlock>().Skip(tool == "label_printer_code" && result.IsError != true ? 1 : 0))
                Assert.True(text.Text.Length <= AutomationLimits.MaxTextChars, tool + ": " + text.Text.Length.ToString(CultureInfo.InvariantCulture));
            if (result.IsError != true) continue;
            var error = JsonNode.Parse(McpTestHost.Text(result))!;
            Assert.False(string.IsNullOrEmpty((string?)error["code"]));
            // Manche Wege melden nur den ersten Fehler; lange Meldungen sind an ganzen Zeilen gekürzt
            if (error["truncated"] is null) continue;
            cut = true;
            int lines = (int)error["messageLines"]!;
            Assert.True(lines > 1000, tool);
            var message = (string)error["message"]!;
            int omitted = lines - (message.Split(Environment.NewLine).Length - 1);
            Assert.EndsWith(PlaketteTools.MoreLines(omitted), message, StringComparison.Ordinal);
            Assert.True(McpTestHost.Text(result).Length > AutomationLimits.MaxTextChars - 1000, tool);
        }
        // label_export (png) meldet alle Strichcodes (vorher über 200 000 Zeichen)
        Assert.True(cut);
    }

    [Fact]
    public void Fehlertext_einer_einzigen_langen_Zeile_wird_abgeschnitten()
    {
        var ex = new AutomationException(AutomationCodes.ItemError, new string('\u0001', 50_000)) { Details = new JsonObject { ["index"] = 3 } };
        var json = PlaketteTools.ErrorJson(ex);
        Assert.True(json.ToJsonString(PlaketteTools.JsonText).Length <= AutomationLimits.MaxTextChars);
        Assert.Equal(3, (int)json["index"]!);
        Assert.Equal(1, (int)json["messageLines"]!);
        Assert.EndsWith("…", (string)json["message"]!, StringComparison.Ordinal);
        // Zwei lange Zeilen: die erste bleibt, für die zweite steht der Hinweis in der Einzahl
        var two = PlaketteTools.ErrorJson(new AutomationException(AutomationCodes.ItemError, new string('x', 25_000) + Environment.NewLine + new string('y', 25_000)));
        Assert.True(two.ToJsonString(PlaketteTools.JsonText).Length <= AutomationLimits.MaxTextChars);
        Assert.Equal(2, (int)two["messageLines"]!);
        Assert.True((bool)two["truncated"]!);
        Assert.Equal(new string('x', 25_000) + Environment.NewLine + AiStrings.Ai_Message_MoreOne, (string)two["message"]!);
        Assert.DoesNotContain("{0}", AiStrings.Ai_Message_MoreOne, StringComparison.Ordinal);
        Assert.Equal(AiStrings.Ai_Message_MoreOne, PlaketteTools.MoreLines(1));
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Message_More, 2), PlaketteTools.MoreLines(2));
        // Kurze Fehler bleiben unverändert
        var small = PlaketteTools.ErrorJson(new AutomationException(AutomationCodes.ItemError, "a" + Environment.NewLine + "b"));
        Assert.Equal(["code", "message"], small.Select(p => p.Key));
    }

    [Fact]
    public async Task Abbruch_ohne_Wunsch_des_Clients_steht_nicht_als_ok_im_Protokoll()
    {
        await using var host = await McpTestHost.StartAsync();
        var tool = PlaketteTools.Describe("c9_probe", "Probe", "Probe.", """{"type": "object", "properties": {}}""", null, readOnly: true, destructive: false, idempotent: true, openWorld: false);
        var definition = new ToolDefinition(tool, [], _ => throw new OperationCanceledException());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Tools.CallAsync(definition, new JsonObject(), "c", CancellationToken.None));
        var line = host.LogLines().Single(l => (string?)l["tool"] == "c9_probe");
        Assert.Equal(AutomationCodes.Failed, (string?)line["code"]);
    }

    [Fact]
    public async Task Groessen_seitenweise_mit_cursor_Bild_Druckercode_und_Eingabe()
    {
        await using var host = await McpTestHost.StartAsync();
        var big = C8Documents.Simple();
        for (int i = 0; i < 500; i++)
            big.Items.Add(new TextItem { Id = "c9t" + i.ToString("D4", CultureInfo.InvariantCulture), X = 1, Y = 1, Content = new string('x', 450) + i, FontHeightMm = 1 });
        var file = Path.Combine(host.Output, "gross.plakette");
        LabelFile.Save(big, file);
        var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;

        // label_get „full“ ist größer als 200 000 Zeichen: seitenweise, die Seiten ergeben zusammen das ganze JSON
        var text = new System.Text.StringBuilder();
        string? cursor = null;
        int pages = 0;
        do
        {
            var result = await host.CallAsync("label_get", cursor is null ? new { document, view = "full" } : new { document, view = "full", cursor });
            Assert.True(result.IsError != true, McpTestHost.Text(result));
            var chunk = McpTestHost.Text(result);
            Assert.True(chunk.Length <= AutomationLimits.MaxLargeTextChars);
            text.Append(chunk);
            var info = JsonNode.Parse(((TextContentBlock)result.Content[1]).Text)!;
            cursor = (string?)info["nextCursor"];
            pages++;
        }
        while (cursor is not null);
        Assert.True(pages >= 2);
        Assert.Equal(501 + 2, JsonNode.Parse(text.ToString())!["file"]!["labels"]![0]!["pages"]![0]!["items"]!.AsArray().Count);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_get", new { document, view = "full", cursor = "kaputt" }))["code"]);

        // Druckercode über 200 000 Zeichen
        Assert.Equal(AutomationCodes.Size, (string?)(await host.FailAsync("label_printer_code", new { document }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_printer_code", new { document, quantity = 11 }))["code"]);

        // Bildgröße
        var small = await host.NewLabelAsync(100, 50);
        var preview = await host.CallAsync("label_preview", new { document = small, maxPx = 100 });
        var px = JsonNode.Parse(((TextContentBlock)preview.Content[1]).Text)!["px"]!.AsArray();
        Assert.True((int)px[0]! <= 100 && (int)px[1]! <= 100);
        Assert.True(((ImageContentBlock)preview.Content[0]).DecodedData.Length <= AutomationLimits.MaxPngBytes);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_preview", new { document = small, maxPx = 5000 }))["code"]);

        // Eingabe über 4 MiB
        var huge = await host.FailAsync("label_edit", new JsonObject
        {
            ["document"] = small, ["operations"] = new JsonArray(), ["description"] = new string('d', AutomationLimits.MaxInputBytes + 1),
        });
        Assert.Equal(AutomationCodes.Size, (string?)huge["code"]);
    }

    [Fact]
    public async Task Druckercode_in_anderen_Sprachen_und_Raster_abgelehnt()
    {
        await using var host = await McpTestHost.StartAsync();
        var document = await host.NewLabelAsync();
        await host.OkAsync("label_edit", new JsonObject
        {
            ["document"] = document, ["operations"] = JsonNode.Parse("""[{"op": "add", "item": {"type": "rectangle", "x": 1, "y": 1, "widthMm": 10, "heightMm": 5}}]"""),
        });
        var epl = await host.CallAsync("label_printer_code", new { document, language = "epl2", quantity = 2 });
        Assert.True(epl.IsError != true, McpTestHost.Text(epl));
        Assert.Equal("epl2", (string?)JsonNode.Parse(((TextContentBlock)epl.Content[1]).Text)!["language"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_printer_code", new { document, language = "raster" }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("label_printer_code", new { document, language = "postscript" }))["code"]);
    }

    [Fact]
    public async Task Gleichzeitige_Aufrufe_ergeben_keinen_Fehler()
    {
        await using var host = await McpTestHost.StartAsync();
        var documents = await Task.WhenAll(Enumerable.Range(0, AutomationLimits.MaxDocuments).Select(_ => host.NewLabelAsync()));
        Assert.Equal(AutomationLimits.MaxDocuments, documents.Distinct().Count());
        var reads = documents.SelectMany(d => new[]
        {
            host.CallAsync("label_get", new { document = d }),
            host.CallAsync("label_check", new { document = d }),
            host.CallAsync("label_edit", new JsonObject { ["document"] = d, ["operations"] = JsonNode.Parse("""[{"op": "add", "item": {"type": "text", "x": 1, "y": 1, "content": "A"}}]""") }),
        });
        var results = await Task.WhenAll(reads);
        Assert.All(results, r => Assert.True(r.IsError != true, McpTestHost.Text(r)));
        // Alle 16 haben Änderungen: ein 17. kommt nicht hinein
        Assert.Equal(AutomationCodes.DocumentLimit, (string?)(await host.FailAsync("label_new", new { widthMm = 10, heightMm = 10 }))["code"]);
    }

    [Fact]
    public async Task Abbruch_bricht_den_Aufruf_ab_und_steht_im_Protokoll()
    {
        await using var host = await McpTestHost.StartAsync();
        var definition = host.Tools.Definitions.Single(d => d.Tool.Name == "plakette_status");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Tools.CallAsync(definition, [], "test", cts.Token));
        Assert.Equal("cancelled", (string?)host.LogLines().Last()["code"]);
    }
}
