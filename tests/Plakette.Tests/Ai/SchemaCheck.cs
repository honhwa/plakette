// SPDX-License-Identifier: MIT
using System.Text.Json;

namespace Plakette.Tests.Ai;

/// <summary>
/// Prüfung der Werkzeugschemata ohne fremde Bibliothek (Spezifikation 0.3 §7 C9 Abnahme 1): ein Schema ist gültiges JSON Schema
/// 2020-12, wenn es nur bekannte Schlüsselwörter mit Werten des richtigen Typs nutzt (Meta-Schema im Kleinen), jede Pflicht-
/// eigenschaft beschrieben ist und jeder <c>$ref</c> auf eine vorhandene Definition zeigt. Dazu ein kleiner Prüfer, ob ein
/// Wert zu einem Schema passt (<c>type</c>, <c>enum</c>, <c>properties</c>, <c>required</c>, <c>items</c>, <c>$ref</c>).
/// </summary>
internal static class SchemaCheck
{
    private static readonly HashSet<string> Keywords =
    [
        "$schema", "$id", "$ref", "$defs", "$comment", "type", "properties", "required", "additionalProperties", "items", "enum", "const",
        "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "minItems", "maxItems", "minLength", "maxLength", "pattern",
        "description", "title", "default", "examples", "anyOf", "oneOf", "allOf", "not", "format",
    ];

    private static readonly HashSet<string> Types = ["object", "array", "string", "number", "integer", "boolean", "null"];

    /// <summary>Alle Probleme des Schemas (leer = gültig).</summary>
    public static List<string> Problems(JsonElement schema)
    {
        var problems = new List<string>();
        if (schema.ValueKind != JsonValueKind.Object) return ["Wurzel ist kein Objekt"];
        if (!schema.TryGetProperty("$schema", out var dialect) || dialect.GetString() != "https://json-schema.org/draft/2020-12/schema")
            problems.Add("$schema ist nicht 2020-12");
        var defs = schema.TryGetProperty("$defs", out var d) && d.ValueKind == JsonValueKind.Object ? d : default;
        Walk(schema, "#", defs, problems);
        return problems;
    }

    private static void Walk(JsonElement schema, string path, JsonElement defs, List<string> problems)
    {
        if (schema.ValueKind is JsonValueKind.True or JsonValueKind.False) return;
        if (schema.ValueKind != JsonValueKind.Object)
        {
            problems.Add(path + ": kein Schema");
            return;
        }
        foreach (var property in schema.EnumerateObject())
        {
            var at = path + "/" + property.Name;
            var value = property.Value;
            if (!Keywords.Contains(property.Name))
            {
                problems.Add(at + ": unbekanntes Schlüsselwort");
                continue;
            }
            switch (property.Name)
            {
                case "type":
                    if (value.ValueKind == JsonValueKind.String) Check(Types.Contains(value.GetString()!), at, problems);
                    else if (value.ValueKind == JsonValueKind.Array) Check(value.EnumerateArray().All(t => t.ValueKind == JsonValueKind.String && Types.Contains(t.GetString()!)), at, problems);
                    else problems.Add(at + ": falscher Typ");
                    break;
                case "properties" or "$defs":
                    if (value.ValueKind != JsonValueKind.Object) problems.Add(at + ": kein Objekt");
                    else foreach (var child in value.EnumerateObject()) Walk(child.Value, at + "/" + child.Name, defs, problems);
                    break;
                case "required":
                    Check(value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(r => r.ValueKind == JsonValueKind.String), at, problems);
                    if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("properties", out var props))
                        foreach (var name in value.EnumerateArray())
                            Check(props.TryGetProperty(name.GetString()!, out _), at + "/" + name.GetString(), problems);
                    break;
                case "items" or "additionalProperties" or "not":
                    Walk(value, at, defs, problems);
                    break;
                case "anyOf" or "oneOf" or "allOf":
                    if (value.ValueKind != JsonValueKind.Array) problems.Add(at + ": keine Liste");
                    else foreach (var (child, i) in value.EnumerateArray().Select((c, i) => (c, i))) Walk(child, at + "/" + i, defs, problems);
                    break;
                case "enum":
                    Check(value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0, at, problems);
                    break;
                case "minimum" or "maximum" or "exclusiveMinimum" or "exclusiveMaximum":
                    Check(value.ValueKind == JsonValueKind.Number, at, problems);
                    break;
                case "minItems" or "maxItems" or "minLength" or "maxLength":
                    Check(value.ValueKind == JsonValueKind.Number && value.GetInt32() >= 0, at, problems);
                    break;
                case "$ref":
                    var reference = value.GetString() ?? "";
                    Check(reference.StartsWith("#/$defs/", StringComparison.Ordinal) && defs.ValueKind == JsonValueKind.Object
                        && defs.TryGetProperty(reference["#/$defs/".Length..], out _), at, problems);
                    break;
                case "$schema" or "$id" or "$comment" or "description" or "title" or "pattern" or "format":
                    Check(value.ValueKind == JsonValueKind.String, at, problems);
                    break;
            }
        }
    }

    private static void Check(bool ok, string path, List<string> problems)
    {
        if (!ok) problems.Add(path + ": ungültig");
    }

    /// <summary>Alle Stellen, an denen <paramref name="value"/> nicht zu <paramref name="schema"/> passt (leer = passt).</summary>
    public static List<string> Mismatches(JsonElement value, JsonElement schema)
    {
        var problems = new List<string>();
        var defs = schema.TryGetProperty("$defs", out var d) ? d : default;
        Match(value, schema, "$", defs, problems);
        return problems;
    }

    private static void Match(JsonElement value, JsonElement schema, string path, JsonElement defs, List<string> problems)
    {
        if (schema.ValueKind != JsonValueKind.Object) return;
        if (schema.TryGetProperty("$ref", out var reference))
        {
            Match(value, defs.GetProperty(reference.GetString()!["#/$defs/".Length..]), path, defs, problems);
            return;
        }
        if (schema.TryGetProperty("type", out var type))
        {
            var allowed = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToList() : [type.GetString()!];
            if (!allowed.Any(t => Is(value, t))) problems.Add(path + ": erwartet " + string.Join("|", allowed) + ", ist " + value.ValueKind);
        }
        if (schema.TryGetProperty("enum", out var values) && !values.EnumerateArray().Any(v => v.GetRawText() == value.GetRawText()))
            problems.Add(path + ": nicht in enum");
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray())
                    if (!value.TryGetProperty(name.GetString()!, out _)) problems.Add(path + "." + name.GetString() + ": fehlt");
            if (schema.TryGetProperty("properties", out var properties))
                foreach (var property in value.EnumerateObject())
                    if (properties.TryGetProperty(property.Name, out var sub)) Match(property.Value, sub, path + "." + property.Name, defs, problems);
        }
        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            int i = 0;
            foreach (var item in value.EnumerateArray()) Match(item, items, path + "[" + i++ + "]", defs, problems);
        }
    }

    private static bool Is(JsonElement value, string type) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => false,
    };
}
