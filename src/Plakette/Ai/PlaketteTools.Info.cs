// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Catalog;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Security;
using Plakette.Core.Settings;

namespace Plakette.Ai;

// Werkzeuge ohne Dokument: Zustand, Schema, Etikettenkatalog, Drucker (Spezifikation 0.3 §6.4)
internal sealed partial class PlaketteTools
{
    private void AddInfoTools(List<ToolDefinition> tools)
    {
        tools.Add(Define(Describe("plakette_status", "Plakette status",
            "Shows the Plakette version, the file format version, the operator mode, the effective AI settings (ai.*) with their origin (default, user or policy), the folders the AI may write into, the open document IDs and the running Plakette apps for the live connection. Call it first to learn what is allowed.",
            """{"type": "object", "properties": {}, "additionalProperties": false}""",
            StatusOutputSchema, readOnly: true, destructive: false, idempotent: true, openWorld: false), Status));

        tools.Add(Define(Describe("schema_get", "Get label file schema",
            "Returns a section of the JSON schema of the .plakette file format with a short explanation: \"overview\" (file, labels, pages, layers), \"setup\" (size, resolution, printer settings of a label), \"item:<type>\" (e.g. item:text, item:barcode), \"variable:<type>\", \"function:<type>\" or \"database\". Use it before label_edit to know the property names and types. Long sections come in pages: pass nextCursor as cursor.",
            """{"type": "object", "properties": {"section": {"type": "string", "description": "Section name, e.g. overview, setup, item:text, item:barcode, variable:counter, function:concatenate, database. Default: overview."}, "cursor": {"type": "string", "description": "nextCursor of the previous page."}}, "additionalProperties": false}""",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false, maxResultChars: AutomationLimits.MaxLargeTextChars), SchemaGet));

        tools.Add(Define(Describe("stock_search", "Search label stock",
            "Searches the label stock catalog (built-in, company and user entries) for label sizes. Returns stock IDs with size in mm, columns, rows and recommended dpi. Pass a stock ID to label_new to create a label of that size.",
            """{"type": "object", "properties": {"text": {"type": "string", "description": "Search text (name, manufacturer, part number, size such as \"100x50\")."}, "source": {"type": "string", "enum": ["builtIn", "company", "user"], "description": "Only entries of this catalog."}, "limit": {"type": "integer", "minimum": 1, "maximum": 50, "description": "Maximum number of results (default 20)."}}, "additionalProperties": false}""",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), StockSearch));

        tools.Add(Define(Describe("printer_list", "List printers",
            "Lists the printers set up in Plakette: ID, name, printer language, profile, dpi, kind, whether it is the default printer, whether a policy blocks it and the loaded labels Plakette remembers (loadedMedia). Printer addresses are not shown. Use a printer ID with label_new or label_check. Long lists come in pages: pass nextCursor as cursor.",
            "{\"type\": \"object\", \"properties\": {" + CursorProperty + "}, \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), PrinterList));
    }

    private const string StatusOutputSchema = """
        {
          "type": "object",
          "properties": {
            "version": {"type": "string"},
            "formatVersion": {"type": "integer"},
            "mode": {"type": "string", "enum": ["full", "readOnly", "noSave", "printOnly"]},
            "settings": {"type": "array", "items": {"type": "object", "properties": {"key": {"type": "string"}, "value": {}, "origin": {"type": "string", "enum": ["default", "user", "policy"]}}, "required": ["key", "value", "origin"]}},
            "writeFolders": {"type": "array", "items": {"type": "string"}},
            "documents": {"type": "array", "items": {"type": "object", "properties": {"document": {"type": "string"}, "revision": {"type": "integer"}, "origin": {"type": "string", "enum": ["new", "file", "import", "library"]}, "readOnly": {"type": "boolean"}, "protected": {"type": "boolean"}, "unsavedChanges": {"type": "boolean"}, "path": {"type": "string"}}, "required": ["document", "revision", "origin", "readOnly", "protected", "unsavedChanges"]}},
            "live": {"type": "array", "items": {"type": "object"}},
            "client": {"type": "string"}
          },
          "required": ["version", "formatVersion", "mode", "settings", "writeFolders", "documents", "live", "client"]
        }
        """;

    private ToolOutcome Status(ToolCall call)
    {
        var policy = call.Policy;
        var settings = new JsonArray();
        foreach (var value in policy.Values)
            settings.Add(new JsonObject { ["key"] = value.Key, ["value"] = value.Value?.DeepClone(), ["origin"] = value.OriginKey });
        var documents = new JsonArray();
        foreach (var document in _workspace.Documents)
        {
            var node = new JsonObject
            {
                ["document"] = document.Id,
                ["revision"] = document.Revision,
                ["origin"] = JsonNamingPolicy.CamelCase.ConvertName(document.Origin.ToString()),
                ["readOnly"] = document.ReadOnly,
                ["protected"] = document.Protected,
                ["unsavedChanges"] = document.HasUnsavedChanges,
            };
            if (document.Path is { } path) node["path"] = path;
            documents.Add(node);
        }
        JsonArray live;
        try
        {
            live = policy.Settings.AiLive ? _env.Live.Instances() : [];
        }
        catch (AutomationException)
        {
            live = [];
        }
        return Structured(new JsonObject
        {
            ["version"] = AppInfo.Version,
            ["formatVersion"] = LabelDocument.CurrentFormatVersion,
            ["mode"] = JsonNamingPolicy.CamelCase.ConvertName(policy.Mode.ToString()),
            ["settings"] = settings,
            ["writeFolders"] = new JsonArray([.. policy.WriteFolders.Select(f => (JsonNode)f)]),
            ["documents"] = documents,
            ["live"] = live,
            ["client"] = call.Client,
        });
    }

    private ToolOutcome SchemaGet(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Read);
        var section = call.Arguments.Text("section") ?? "overview";
        var cursor = call.Arguments.Text("cursor");
        JsonObject result;
        try
        {
            result = SchemaSections.Get(section);
        }
        catch (ArgumentException ex)
        {
            throw new AutomationException(AutomationCodes.Argument, ex.Message, ex);
        }
        return Paged(result.ToJsonString(JsonText), cursor, AutomationLimits.MaxLargeTextChars);
    }

    private ToolOutcome StockSearch(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Read);
        var args = call.Arguments;
        var text = args.Text("text");
        StockSource? source = args.Has("source")
            ? args.Choice("source", ["builtIn", "company", "user"]) switch { "company" => StockSource.Company, "user" => StockSource.User, _ => StockSource.BuiltIn }
            : null;
        int limit = args.Int("limit", 1, 50) ?? 20;
        var found = Catalog(call.Policy.Settings).Search(text, source);
        var stocks = new JsonArray();
        foreach (var stock in found.Take(limit))
        {
            var node = new JsonObject
            {
                ["id"] = stock.Id,
                ["name"] = stock.DisplayName,
                ["widthMm"] = stock.WidthMm,
                ["heightMm"] = stock.HeightMm,
                ["columns"] = stock.Columns,
                ["rows"] = stock.Rows,
                ["source"] = JsonNamingPolicy.CamelCase.ConvertName(stock.Source.ToString()),
            };
            if (stock.Dpi is { } dpi) node["dpi"] = dpi;
            if (stock.Family.Length > 0) node["family"] = stock.Family;
            if (stock.Manufacturer.Length > 0) node["manufacturer"] = stock.Manufacturer;
            if (stock.PartNumber.Length > 0) node["partNumber"] = stock.PartNumber;
            stocks.Add(node);
        }
        return Json(new JsonObject { ["stocks"] = stocks, ["total"] = found.Count });
    }

    /// <summary>
    /// Der Etikettenkatalog aus den Einstellungen: eigene Einträge und Firmenkatalog nur, wenn der Pfad-Wächter ihre Dateien
    /// im Bereich der KI zulässt (sonst fehlen sie, ohne Zugriff).
    /// </summary>
    internal static StockCatalog Catalog(PlaketteSettings settings)
    {
        var user = settings.UserStockCatalog.Length > 0 ? settings.UserStockCatalog : StockCatalog.DefaultUserPath;
        var company = settings.CompanyStockCatalog;
        return StockCatalog.Load(Allowed(user), Allowed(company));
    }

    private static string? Allowed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        using (PathGuard.TrustedHostsOnly()) return PathGuard.Denial(path.Trim()) is null ? path : null;
    }

    private ToolOutcome PrinterList(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Read);
        var settings = call.Policy.Settings;
        var restrictions = new PrinterRestrictions(settings.AllowedPrinters ?? [], settings.BlockedPrinters ?? []);
        var defaultId = settings.DefaultPrinterId ?? settings.Printers.FirstOrDefault()?.Id;
        var printers = new JsonArray();
        foreach (var printer in settings.Printers)
        {
            var node = new JsonObject
            {
                ["id"] = printer.Id,
                ["name"] = printer.Name,
                ["language"] = PrinterLanguageCatalog.Find(printer.Language)?.Key ?? "unknown",
                ["languageName"] = PrinterLanguages.DisplayName(printer.Language),
                ["profile"] = printer.Kind == PrinterKind.Group ? null : PrinterProfiles.For(printer).Id,
                ["dpi"] = printer.Dpi,
                ["kind"] = JsonNamingPolicy.CamelCase.ConvertName(printer.Kind.ToString()),
                ["default"] = printer.Id == defaultId,
            };
            var blocked = restrictions.Check(printer);
            node["blocked"] = blocked is not null;
            if (blocked is not null) node["blockedReason"] = blocked;
            if (PrinterLanguages.SendRefusal(printer) is { } refusal) node["notPrintable"] = refusal;
            if (printer.Kind == PrinterKind.Group) node["members"] = new JsonArray([.. printer.Members.Select(m => (JsonNode)m)]);
            // Einrichtung durch die KI: die gemerkte geladene Rolle
            if (printer.LoadedMedia is { } media) node["loadedMedia"] = MediaJson(media);
            printers.Add(node);
        }
        // §6.5: höchstens 40 000 Zeichen, sonst seitenweise
        return Paged(new JsonObject { ["printers"] = printers }.ToJsonString(JsonText), call.Arguments.Text("cursor"), AutomationLimits.MaxTextChars);
    }

    /// <summary>Der eingerichtete Drucker zur Kennung.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Argument"/>, wenn es ihn nicht gibt.</exception>
    private static PrinterDefinition FindPrinter(PlaketteSettings settings, string id) =>
        settings.Printers.FirstOrDefault(p => string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw ToolArguments.Error(AiStrings.Ai_Printer_NotFound, id, settings.Printers.Count == 0 ? "–" : string.Join(", ", settings.Printers.Select(p => p.Id)));

    private static string Format(string pattern, params object?[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
