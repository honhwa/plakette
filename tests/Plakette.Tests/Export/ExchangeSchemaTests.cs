// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Export;

namespace Plakette.Tests.Export;

/// <summary>Mitgelieferte Schemata der Austauschdateien (B13: DF-625, DF-636).</summary>
public sealed class ExchangeSchemaTests
{
    private static JsonNode Load(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Schema", name)))!;

    [Fact]
    public void Datenquellen_Schema_verweist_auf_die_Definitionen_des_Formats()
    {
        var schema = Load("plakette-data-1.schema.json");
        var format = Load("plakette-2.schema.json")["$defs"]!.AsObject();
        Assert.Equal(DataSourceTransfer.Marker, schema["required"]![0]!.GetValue<string>());
        foreach (var key in new[] { "variables", "functions" })
        {
            string target = schema["properties"]![key]!["items"]!["$ref"]!.GetValue<string>();
            Assert.StartsWith("plakette-2.schema.json#/$defs/", target, StringComparison.Ordinal);
            Assert.True(format.ContainsKey(target["plakette-2.schema.json#/$defs/".Length..]), target);
        }
        // Eine exportierte Datei hat genau die Schlüssel des Schemas
        var label = new Core.Model.LabelDefinition();
        label.Variables.Add(new PromptVariable { Name = "A" });
        var exported = JsonNode.Parse(DataModelExchange.Export(label, false).Json)!.AsObject();
        var allowed = schema["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
        Assert.All(exported.Select(p => p.Key), k => Assert.Contains(k, allowed));
    }

    [Fact]
    public void Schema_der_gespeicherten_Datenquellen_passt_zur_Datei()
    {
        var schema = Load("plakette-datasources-1.schema.json");
        Assert.Equal(Core.Data.Databases.SavedDataSources.Marker, schema["required"]![0]!.GetValue<string>());
        string target = schema["properties"]!["dataSources"]!["items"]!["properties"]!["definition"]!["$ref"]!.GetValue<string>();
        Assert.Equal("plakette-3.schema.json#/$defs/DatabaseSource", target);
        Assert.True(Load("plakette-3.schema.json")["$defs"]!.AsObject().ContainsKey("DatabaseSource"));
        var file = JsonNode.Parse(Core.Data.Databases.SavedDataSources.Serialize([new Core.Data.Databases.SavedDataSource
        {
            Id = "ds-000000000001", Name = "Artikel-DB", Description = "x", Definition = new DatabaseSource { Name = "Artikel" },
        }]))!.AsObject();
        var allowed = schema["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
        Assert.All(file.Select(p => p.Key), k => Assert.Contains(k, allowed));
        var entryKeys = schema["properties"]!["dataSources"]!["items"]!["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
        Assert.All(file["dataSources"]![0]!.AsObject().Select(p => p.Key), k => Assert.Contains(k, entryKeys));
    }

    [Fact]
    public void Werte_Schema_passt_zum_eigenen_Format()
    {
        var schema = Load("plakette-values-1.schema.json");
        Assert.Equal(PrintValues.Marker, schema["required"]![0]!.GetValue<string>());
        var saved = JsonNode.Parse(PrintValues.ToJson([new("A", "1")], [new("Nr", 5L)], "x.plakette"))!.AsObject();
        var allowed = schema["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
        Assert.All(saved.Select(p => p.Key), k => Assert.Contains(k, allowed));
    }
}
