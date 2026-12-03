// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;

namespace Plakette.Ai;

// Gespeicherte Datenquellen (Seite Datenquellen) nur lesend: auflisten, mit der Datenbank zum Einfügen per label_edit. Anlegen,
// Ändern und Passwörter gibt es über die KI nicht; Datensätze liest wie bisher nur data_resolve/label_preview mit ai.readData.
internal sealed partial class PlaketteTools
{
    private void AddDataSourceTools(List<ToolDefinition> tools)
    {
        tools.Add(Define(Describe("datasource_list", "List saved data sources",
            "Lists the data sources saved in Plakette (the user's own, company defaults and those of template libraries; read only): id, name, description, origin, kind, target (file, server or DSN; never a password), the field names and the search field. Each entry has a ready database object: add it to a label's databases with label_edit to use the data source there - the label then refers to it by savedSource and follows its changes. name limits the list to one data source. Records are only read by data_resolve and label_preview with ai.readData.",
            "{\"type\": \"object\", \"properties\": {\"name\": {\"type\": \"string\", \"description\": \"Name or id of a saved data source.\"}, " + CursorProperty + "}, \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), DataSourceList));
    }

    private ToolOutcome DataSourceList(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Read);
        var catalog = SavedDataSources.Current;
        var entries = catalog.Entries;
        if (call.Arguments.Text("name") is { } wanted && wanted.Trim().Length > 0)
        {
            entries = catalog.Find(wanted) is { } found ? [found] : [];
            if (entries.Count == 0)
                throw ToolArguments.Error(Core.Resources.DatabaseStrings.Database_Cli_UnknownSource, wanted.Trim(),
                    catalog.Entries.Count == 0 ? "-" : string.Join(", ", catalog.Entries.Select(e => e.Source.Name)));
        }
        var list = new JsonArray();
        foreach (var entry in entries)
        {
            var d = entry.Source.Definition ?? new DatabaseSource();
            var fields = new JsonArray();
            foreach (var field in SqlQueryBuilder.AllFields(d).Where(f => f.Include)) fields.Add(field.Name);
            var database = SavedDataSources.ForLabel(entry, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            list.Add(new JsonObject
            {
                ["id"] = entry.Source.Id,
                ["name"] = entry.Source.Name,
                ["description"] = entry.Source.Description,
                ["origin"] = JsonNamingPolicy.CamelCase.ConvertName(entry.Origin.ToString()),
                ["kind"] = JsonNamingPolicy.CamelCase.ConvertName(d.Kind.ToString()),
                ["target"] = DatabaseConnector.DescribeTarget(d),
                ["fields"] = fields,
                ["searchField"] = d.SearchField,
                ["database"] = JsonSerializer.SerializeToNode(database, LabelFile.JsonOptions),
            });
        }
        var result = new JsonObject { ["dataSources"] = list, ["total"] = entries.Count };
        if (catalog.Problems.Count > 0) result["problems"] = new JsonArray([.. catalog.Problems.Select(p => (JsonNode?)p)]);
        return Paged(result.ToJsonString(JsonText), call.Arguments.Text("cursor"), AutomationLimits.MaxTextChars);
    }
}
