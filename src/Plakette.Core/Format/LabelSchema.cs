// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using Plakette.Core.Model;

namespace Plakette.Core.Format;

/// <summary>
/// JSON-Schema (Draft 2020-12) des Dateiformats in der aktuellen Version, erzeugt aus dem Modell: Typen, Aufzählungen (als
/// Text in camelCase) und Standardwerte (was in der Datei fehlt, hat diesen Wert). Liegt als
/// <c>docs/schema/plakette-3.schema.json</c> im Repository; ein Test prüft, dass die Datei zum Modell passt. Spezifikation 0.3
/// §5.1: <c>plakette-2.schema.json</c> bleibt eingefroren; <c>formatVersion</c> ist 2 oder 3 (Entscheidung E1).
/// </summary>
public static class LabelSchema
{
    /// <summary>Kennung des Schemas.</summary>
    public const string SchemaId = "https://github.com/ict-baden/plakette/raw/main/docs/schema/plakette-3.schema.json";

    /// <summary>Das Schema als eingerückter JSON-Text mit Zeilenende <c>\n</c>.</summary>
    public static string Generate()
    {
        var options = LabelFile.JsonOptions;
        var definitions = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
        var exporter = new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (context, schema) => Reference(context, Transform(context, schema), definitions),
        };
        var node = options.GetJsonSchemaAsNode(typeof(LabelDocument), exporter);
        var root = new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["$id"] = SchemaId,
            ["title"] = "Plakette label file (.plakette), format version " + LabelDocument.CurrentFormatVersion,
        };
        // Die Wurzel ist selbst eine Definition (LabelDocument); ihr Inhalt kommt nach oben
        var document = definitions[nameof(LabelDocument)].AsObject();
        definitions.Remove(nameof(LabelDocument));
        foreach (var (key, value) in document.ToList())
        {
            document.Remove(key);
            root[key] = value;
        }
        var defs = new JsonObject();
        foreach (var (key, value) in definitions) defs[key] = value;
        root["$defs"] = defs;
        _ = node;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
    }

    /// <summary>
    /// Klassen des Modells stehen einmal unter <c>$defs</c> (nach Klassenname) und werden überall per <c>$ref</c> verwendet –
    /// sonst stünde z. B. die Beschreibung aller Objektarten an jeder Liste von Objekten erneut.
    /// </summary>
    private static JsonNode Reference(JsonSchemaExporterContext context, JsonNode schema, SortedDictionary<string, JsonNode> definitions)
    {
        var type = context.TypeInfo.Type;
        // Wiederholte Listen verweist der Exporter per JSON-Zeiger auf ihr erstes Vorkommen; mit $defs zeigt das ins Leere
        if (schema is JsonObject { Count: 1 } pointer && pointer["$ref"] is JsonValue target && ((string?)target)?.StartsWith("#/$defs/", StringComparison.Ordinal) == false)
        {
            if (context.TypeInfo.Kind == JsonTypeInfoKind.Enumerable && context.TypeInfo.ElementType is { } element)
                return new JsonObject { ["type"] = "array", ["items"] = Element(element) };
            if (context.TypeInfo.Kind == JsonTypeInfoKind.Dictionary)
                return new JsonObject { ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = "string" } };
        }
        if (context.TypeInfo.Kind != JsonTypeInfoKind.Object || type.Namespace?.StartsWith("Plakette.Core.", StringComparison.Ordinal) != true) return schema;
        bool nullable = schema is JsonObject { } obj && obj["type"] is JsonArray types && types.Any(t => (string?)t == "null");
        bool recursion = schema is JsonObject { Count: 1 } single && single.ContainsKey("$ref");
        if (!recursion && !definitions.ContainsKey(type.Name))
        {
            var copy = schema.DeepClone().AsObject();
            if (nullable && copy["type"] is JsonArray list)
            {
                var nonNull = list.Where(t => (string?)t != "null").Select(t => (string?)t).ToList();
                copy["type"] = nonNull.Count == 1 ? nonNull[0] : new JsonArray([.. nonNull.Select(t => (JsonNode?)t)]);
            }
            // Eigenschaft „default“ gehört an die Stelle der Verwendung, nicht an die Definition
            copy.Remove("default");
            definitions[type.Name] = copy;
        }
        JsonNode reference = new JsonObject { ["$ref"] = "#/$defs/" + type.Name };
        return nullable ? new JsonObject { ["anyOf"] = new JsonArray(reference, new JsonObject { ["type"] = "null" }) } : reference;
    }

    /// <summary>Schema eines Listenelements für eine wiederholte Liste.</summary>
    private static JsonNode Element(Type element) =>
        element.Namespace?.StartsWith("Plakette.Core.", StringComparison.Ordinal) == true
            ? new JsonObject { ["$ref"] = "#/$defs/" + element.Name }
            : element == typeof(string) ? new JsonObject { ["type"] = "string" } : new JsonObject();

    private static JsonNode Transform(JsonSchemaExporterContext context, JsonNode schema)
    {
        var type = context.TypeInfo.Type;
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        // Eigene Konverter (Aufzählungen als Text, Formatversion) kennt der Exporter nicht
        if (underlying.IsEnum)
        {
            var names = new JsonArray();
            foreach (var name in Enum.GetNames(underlying)) names.Add(JsonNamingPolicy.CamelCase.ConvertName(name));
            schema = new JsonObject { ["type"] = underlying == type ? "string" : new JsonArray("string", "null"), ["enum"] = names };
        }
        if (context.PropertyInfo is { } property)
        {
            if (type == typeof(int) && property.Name == "formatVersion" && property.DeclaringType == typeof(LabelDocument))
                schema = new JsonObject { ["type"] = "integer", ["enum"] = new JsonArray(LabelDocument.BaseFormatVersion, LabelDocument.CurrentFormatVersion) };
            if (schema is JsonObject withDefault && StandardValue(property) is { } standard) withDefault["default"] = standard;
        }
        return schema;
    }

    /// <summary>Standardwert einer Eigenschaft (Zahlen, Texte, Wahrheitswerte, Aufzählungen) für „default“; sonst null.</summary>
    private static JsonNode? StandardValue(JsonPropertyInfo property)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (!(type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal))) return null;
        // Bei Eigenschaften einer Basisklasse (z. B. LabelItem.Name) steht die Basisklasse da: ihre Standards sind in jeder Ableitung gleich
        var owner = property.DeclaringType;
        if (owner.IsAbstract)
            owner = owner.Assembly.GetTypes().FirstOrDefault(t => t.IsSubclassOf(owner) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null) ?? owner;
        if (property.Name == "id" || property.Get is not { } get || DefaultValues.DefaultOf(owner) is not { } instance) return null;
        var value = get(instance);
        return value is null ? null : JsonSerializer.SerializeToNode(value, property.PropertyType, LabelFile.JsonOptions);
    }
}
