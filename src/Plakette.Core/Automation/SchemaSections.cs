// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Automation;

/// <summary>Ein Befund der Schemaprüfung eines Werts oder Patches.</summary>
/// <param name="Path">JSON-Pfad der Stelle, z. B. <c>operations[2].set.fontHeightMm</c>.</param>
/// <param name="Kind">Art: <see cref="SchemaSections.UnknownProperty"/>, <see cref="SchemaSections.WrongType"/>, <see cref="SchemaSections.Missing"/>.</param>
/// <param name="Schema">Der zulässige Schema-Ausschnitt an dieser Stelle (klein, ohne <c>$defs</c>).</param>
public sealed record SchemaProblem(string Path, string Kind, JsonNode? Schema);

/// <summary>
/// Das JSON-Schema des Dateiformats (<see cref="LabelSchema"/>, aus dem Modell erzeugt) in Abschnitten für KI-Assistenten
/// (Spezifikation 0.3 §6.4 <c>schema_get</c>): <c>overview</c>, <c>setup</c>, <c>item:&lt;typ&gt;</c>, <c>variable:&lt;typ&gt;</c>,
/// <c>function:&lt;typ&gt;</c>, <c>database</c>. Dazu die Prüfung von Werten und Merge-Patches gegen das Schema – mit JSON-Pfad
/// und zulässigem Ausschnitt (<see cref="LabelOperations"/>, Code <c>operation.property</c>).
/// </summary>
/// <remarks>
/// Die Kurzbeschreibungen der Abschnitte sind englisch und fest im Code: Sie sind Teil der Schnittstelle zum Modell wie die
/// Werkzeugbeschreibungen (Entscheidung E3). Meldungen an Menschen kommen aus <c>AutomationStrings</c>.
/// </remarks>
public static class SchemaSections
{
    /// <summary>Art eines Befunds: unbekannte Eigenschaft.</summary>
    public const string UnknownProperty = "unknownProperty";

    /// <summary>Art eines Befunds: falscher Typ oder Wert außerhalb der Aufzählung.</summary>
    public const string WrongType = "wrongType";

    /// <summary>Art eines Befunds: Pflichtfeld fehlt.</summary>
    public const string Missing = "missing";

    private static readonly Lazy<JsonObject> s_root = new(() => JsonNode.Parse(LabelSchema.Generate())!.AsObject(), LazyThreadSafetyMode.ExecutionAndPublication);

    // Definitionen, die in einem Abschnitt nicht mitkommen (sonst stünde unter jeder Gruppe das ganze Schema)
    private static readonly HashSet<string> s_stop = new(StringComparer.Ordinal)
    {
        nameof(LabelItem), nameof(Variable), nameof(DataFunction), nameof(LabelDefinition), nameof(LabelDocument), nameof(FormDefinition),
    };

    /// <summary>Objektarten: Typname im Dateiformat (z. B. „text“) → Klasse.</summary>
    public static IReadOnlyDictionary<string, Type> ItemTypes { get; } = Derived(typeof(LabelItem));

    /// <summary>Variablenarten: Typname (z. B. „counter“) → Klasse.</summary>
    public static IReadOnlyDictionary<string, Type> VariableTypes { get; } = Derived(typeof(Variable));

    /// <summary>Funktionsarten: Typname (z. B. „concatenate“) → Klasse.</summary>
    public static IReadOnlyDictionary<string, Type> FunctionTypes { get; } = Derived(typeof(DataFunction));

    /// <summary>Alle Abschnitte in fester Reihenfolge.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "overview", "setup",
        .. ItemTypes.Keys.Select(k => "item:" + k),
        .. VariableTypes.Keys.Select(k => "variable:" + k),
        .. FunctionTypes.Keys.Select(k => "function:" + k),
        "database",
    ];

    /// <summary>Das ganze Schema (nur lesen; jeder Aufruf bekommt eine Kopie über <see cref="Get"/>).</summary>
    internal static JsonObject Root => s_root.Value;

    private static JsonObject Defs => Root["$defs"]!.AsObject();

    /// <summary>
    /// Ein Abschnitt als JSON: <c>{section, summary, schema}</c>; das Schema hat die gebrauchten Definitionen unter <c>$defs</c>.
    /// Verweise auf Objekte, Variablen und Funktionen allgemein stehen als <c>$comment</c> mit dem passenden Abschnitt da.
    /// </summary>
    /// <exception cref="ArgumentException">Unbekannter Abschnitt (übersetzte Meldung mit der Liste der Abschnitte).</exception>
    public static JsonObject Get(string section)
    {
        ArgumentNullException.ThrowIfNull(section);
        var name = section.Trim();
        var known = Names.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Schema_Unknown, name, string.Join(", ", Names)), nameof(section));
        JsonObject schema;
        string summary;
        if (known == "overview")
        {
            schema = new JsonObject
            {
                ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
                ["type"] = "object",
                ["properties"] = Root["properties"]!.DeepClone(),
            };
            schema["$defs"] = Closure([nameof(LabelDefinition), nameof(LabelPage), nameof(Layer)], includeStart: true);
            summary = OverviewSummary;
        }
        else
        {
            var (definition, text) = known switch
            {
                "setup" => (nameof(LabelSetup), "Size, resolution, material and print settings of one label (op \"setup\" patches this object)."),
                "database" => (nameof(DatabaseSource), "A database of a label; its fields are data sources {Database.Field}. Reading records needs ai.readData."),
                _ when known.StartsWith("item:", StringComparison.Ordinal) => (ItemTypes[known[5..]].Name,
                    "An object of kind \"" + known[5..] + "\". x/y is its anchor point in mm (top left by default); inside a group relative to the group."),
                _ when known.StartsWith("variable:", StringComparison.Ordinal) => (VariableTypes[known[9..]].Name,
                    "A variable of kind \"" + known[9..] + "\"; placeholders {Name} in contents refer to it."),
                _ => (FunctionTypes[known[9..]].Name, "A function of kind \"" + known[9..] + "\"; it is a data source {Name} itself."),
            };
            schema = Defs[definition]!.DeepClone().AsObject();
            schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
            var defs = Closure([definition], includeStart: false);
            if (defs.Count > 0) schema["$defs"] = defs;
            summary = text;
        }
        var present = (schema["$defs"] as JsonObject)?.Select(d => d.Key).ToHashSet(StringComparer.Ordinal) ?? [];
        ReplaceStops(schema, present);
        return new JsonObject { ["section"] = known, ["summary"] = summary, ["units"] = UnitsText, ["schema"] = schema };
    }

    private const string OverviewSummary =
        "A .plakette file holds labels; each label has setup, data sources (variables, functions, databases) and pages with layers and items. "
        + "Edit with label_edit operations (add, update, delete, order, setup, addVariable, updateVariable, deleteVariable, addFunction, "
        + "updateFunction, deleteFunction, addDatabase, updateDatabase, deleteDatabase, group, ungroup). Default values are omitted in the file; "
        + "null in a patch resets a property to its default. Placeholders {Name} in contents refer to data sources.";

    private const string UnitsText = "Lengths in millimetres, origin top left of the label, y downwards, angles in degrees clockwise; dpi is 203, 300 or 600.";

    /// <summary>Die Klasse des Dateiformats zu einer Objektart, Variablenart oder Funktionsart; null = unbekannt.</summary>
    public static Type? ItemType(string? discriminator) => Find(ItemTypes, discriminator);

    /// <summary>Wie <see cref="ItemType"/> für Variablen.</summary>
    public static Type? VariableType(string? discriminator) => Find(VariableTypes, discriminator);

    /// <summary>Wie <see cref="ItemType"/> für Funktionen.</summary>
    public static Type? FunctionType(string? discriminator) => Find(FunctionTypes, discriminator);

    /// <summary>Das Schema einer Klasse des Modells als Verweis (für die Prüfung).</summary>
    internal static JsonNode Reference(Type type) => new JsonObject { ["$ref"] = "#/$defs/" + type.Name };

    /// <summary>Prüft einen ganzen Wert gegen <paramref name="schema"/> (unbekannte Eigenschaften, Typen, Pflichtfelder).</summary>
    internal static void ValidateValue(JsonNode? value, JsonNode schema, string path, List<SchemaProblem> problems)
    {
        var resolved = Resolve(schema);
        if (resolved is not JsonObject s) return;

        if (s["anyOf"] is JsonArray anyOf)
        {
            ValidateAnyOf(value, s, anyOf, path, problems);
            return;
        }
        if (s.TryGetPropertyValue("const", out var constant))
        {
            if (!JsonNode.DeepEquals(value, constant)) problems.Add(new SchemaProblem(path, WrongType, Excerpt(s)));
            return;
        }
        if (s["enum"] is JsonArray choices)
        {
            if (value is null && AllowsNull(s)) return;
            if (!choices.Any(c => JsonNode.DeepEquals(c, value))) problems.Add(new SchemaProblem(path, WrongType, Excerpt(s)));
            return;
        }
        if (!TypeMatches(value, s))
        {
            problems.Add(new SchemaProblem(path, WrongType, Excerpt(s)));
            return;
        }
        switch (value)
        {
            case JsonObject obj:
                ValidateObject(obj, s, path, problems, full: true);
                break;
            case JsonArray array when s["items"] is { } items:
                for (int i = 0; i < array.Count; i++) ValidateValue(array[i], items, path + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", problems);
                break;
        }
    }

    /// <summary>
    /// Prüft einen Merge-Patch (RFC 7396) gegen das Schema des Ziels: jeder Schlüssel muss eine Eigenschaft sein; <c>null</c>
    /// (zurück auf den Standard) ist immer erlaubt; Objekte über einem Objekt werden wieder als Patch geprüft, alle übrigen
    /// Werte ganz.
    /// </summary>
    internal static void ValidatePatch(JsonObject patch, JsonNode? target, JsonNode schema, string path, List<SchemaProblem> problems)
    {
        var s = Resolve(schema) as JsonObject;
        // Polymorph (Objekt, Variable, Funktion) bzw. „Objekt oder null“: der Zweig des Ziels
        if (s?["anyOf"] is JsonArray anyOf)
        {
            JsonObject? chosen = null;
            foreach (var branch in anyOf)
            {
                if (Resolve(branch!) is not JsonObject candidate || candidate["type"]?.ToString() == "null") continue;
                if (Discriminator(candidate) is { } constant && target is JsonObject t && !JsonNode.DeepEquals(t["type"], constant)) continue;
                chosen = candidate;
                break;
            }
            s = chosen;
        }
        if (s is null)
        {
            problems.Add(new SchemaProblem(path, WrongType, null));
            return;
        }
        var properties = s["properties"] as JsonObject;
        var additional = s["additionalProperties"];
        foreach (var (key, value) in patch)
        {
            var childPath = path + "." + key;
            JsonNode? sub = properties is not null && properties.TryGetPropertyValue(key, out var p) ? p : properties is null ? additional : null;
            if (sub is null)
            {
                problems.Add(new SchemaProblem(childPath, UnknownProperty, PropertyList(s)));
                continue;
            }
            if (value is null) continue;
            var current = target is JsonObject t ? t[key] : null;
            if (value is JsonObject inner && current is JsonObject)
                ValidatePatch(inner, current, sub, childPath, problems);
            else
                ValidateValue(MergePatch.Apply(current, value), sub, childPath, problems);
        }
    }

    private static void ValidateAnyOf(JsonNode? value, JsonObject s, JsonArray anyOf, string path, List<SchemaProblem> problems)
    {
        // „type: object, required: [type]“ neben anyOf (polymorphe Basisklasse)
        if (value is JsonObject obj && s["required"] is JsonArray required)
            foreach (var name in required.Select(r => r?.ToString()).OfType<string>())
                if (!obj.ContainsKey(name))
                {
                    problems.Add(new SchemaProblem(path + "." + name, Missing, DiscriminatorList(anyOf) ?? Excerpt(s)));
                    return;
                }
        List<SchemaProblem>? best = null;
        foreach (var branch in anyOf)
        {
            if (branch is null) continue;
            var candidate = Resolve(branch) as JsonObject;
            // Polymorph: nur der Zweig mit passender Typkennung zählt
            if (candidate is not null && Discriminator(candidate) is { } constant && value is JsonObject o)
            {
                if (!JsonNode.DeepEquals(o["type"], constant)) continue;
                var own = new List<SchemaProblem>();
                ValidateValue(value, branch, path, own);
                problems.AddRange(own);
                return;
            }
            var trial = new List<SchemaProblem>();
            ValidateValue(value, branch, path, trial);
            if (trial.Count == 0) return;
            if (best is null || trial.Count < best.Count) best = trial;
        }
        if (value is JsonObject && DiscriminatorList(anyOf) is { } types)
        {
            problems.Add(new SchemaProblem(path + ".type", WrongType, types));
            return;
        }
        // Wert passt zu keinem Zweig: bei „X oder null“ die Befunde von X, sonst der Ausschnitt
        if (best is not null && anyOf.Count == 2 && anyOf.Any(b => b?["type"]?.ToString() == "null")) problems.AddRange(best);
        else problems.Add(new SchemaProblem(path, WrongType, Excerpt(s)));
    }

    private static void ValidateObject(JsonObject obj, JsonObject s, string path, List<SchemaProblem> problems, bool full)
    {
        var properties = s["properties"] as JsonObject;
        var additional = s["additionalProperties"];
        if (s["required"] is JsonArray required)
            foreach (var name in required.Select(r => r?.ToString()).OfType<string>())
                if (!obj.ContainsKey(name)) problems.Add(new SchemaProblem(path + "." + name, Missing, Excerpt(s)));
        foreach (var (key, value) in obj)
        {
            var childPath = path + "." + key;
            if (properties is not null)
            {
                if (properties.TryGetPropertyValue(key, out var sub) && sub is not null)
                {
                    if (full) ValidateValue(value, sub, childPath, problems);
                }
                else problems.Add(new SchemaProblem(childPath, UnknownProperty, PropertyList(s)));
            }
            else if (additional is JsonObject)
            {
                ValidateValue(value, additional, childPath, problems);
            }
        }
    }

    private static bool TypeMatches(JsonNode? value, JsonObject s)
    {
        if (s["type"] is not { } type) return true;
        var names = type is JsonArray list ? list.Select(t => t?.ToString()).OfType<string>().ToList() : [type.ToString()];
        var kind = value?.GetValueKind() ?? JsonValueKind.Null;
        foreach (var name in names)
        {
            bool ok = name switch
            {
                "null" => kind == JsonValueKind.Null,
                "string" => kind == JsonValueKind.String,
                "boolean" => kind is JsonValueKind.True or JsonValueKind.False,
                "number" => kind == JsonValueKind.Number,
                "integer" => kind == JsonValueKind.Number && value!.AsValue().TryGetValue(out long _),
                "object" => kind == JsonValueKind.Object,
                "array" => kind == JsonValueKind.Array,
                _ => false,
            };
            if (ok) return true;
        }
        return false;
    }

    private static bool AllowsNull(JsonObject s) =>
        s["type"] is JsonArray types ? types.Any(t => t?.ToString() == "null") : s["type"]?.ToString() == "null";

    /// <summary>Folgt einem Verweis <c>#/$defs/X</c> (auch über eine Kette).</summary>
    private static JsonNode Resolve(JsonNode schema)
    {
        var current = schema;
        for (int i = 0; i < 8 && current is JsonObject { Count: 1 } r && r["$ref"]?.ToString() is { } target; i++)
        {
            var name = target.StartsWith("#/$defs/", StringComparison.Ordinal) ? target[8..] : null;
            if (name is null || Defs[name] is not { } def) break;
            current = def;
        }
        return current;
    }

    private static JsonNode? Discriminator(JsonObject schema) =>
        schema["properties"] is JsonObject p && p["type"] is JsonObject t && t.TryGetPropertyValue("const", out var c) ? c : null;

    private static JsonObject? DiscriminatorList(JsonArray anyOf)
    {
        var types = new JsonArray();
        foreach (var branch in anyOf)
            if (branch is not null && Resolve(branch) is JsonObject b && Discriminator(b) is { } d) types.Add(d.DeepClone());
        return types.Count == 0 ? null : new JsonObject { ["type"] = "string", ["enum"] = types };
    }

    /// <summary>Kleiner Ausschnitt: das Schema der Stelle ohne die Beschreibung der Eigenschaften eines Objekts.</summary>
    private static JsonNode Excerpt(JsonObject s)
    {
        if (s["properties"] is JsonObject) return PropertyList(s);
        var copy = s.DeepClone().AsObject();
        copy.Remove("default");
        return copy;
    }

    private static JsonObject PropertyList(JsonObject s)
    {
        var names = new JsonArray();
        if (s["properties"] is JsonObject properties)
            foreach (var (key, _) in properties) names.Add(key);
        return new JsonObject { ["type"] = "object", ["allowedProperties"] = names };
    }

    // Alle Definitionen, die von den Startdefinitionen aus erreichbar sind (ohne die Stopp-Definitionen)
    private static JsonObject Closure(IEnumerable<string> start, bool includeStart)
    {
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(start);
        var starts = start.ToHashSet(StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (!seen.Add(name) || Defs[name] is not { } def) continue;
            foreach (var reference in References(def))
                if (!s_stop.Contains(reference) && !seen.Contains(reference)) queue.Enqueue(reference);
        }
        var result = new JsonObject();
        foreach (var name in seen)
            if ((includeStart || !starts.Contains(name)) && Defs[name] is { } def) result[name] = def.DeepClone();
        return result;
    }

    private static IEnumerable<string> References(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                {
                    if (key == "$ref" && value?.ToString() is { } target && target.StartsWith("#/$defs/", StringComparison.Ordinal)) yield return target[8..];
                    else if (value is not null) foreach (var r in References(value)) yield return r;
                }
                break;
            case JsonArray array:
                foreach (var item in array)
                    if (item is not null) foreach (var r in References(item)) yield return r;
                break;
        }
    }

    // Verweise auf Definitionen, die nicht unter $defs mitkommen (allgemeine Objekte, Variablen, Funktionen): Hinweis auf
    // den passenden Abschnitt statt des ganzen Schemas
    private static void ReplaceStops(JsonNode node, IReadOnlySet<string> present)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList())
                {
                    if (MissingHint(value, present) is { } hint) obj[key] = hint;
                    else if (value is not null) ReplaceStops(value, present);
                }
                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                {
                    if (MissingHint(array[i], present) is { } hint) array[i] = hint;
                    else if (array[i] is { } item) ReplaceStops(item, present);
                }
                break;
        }
    }

    private static JsonObject? MissingHint(JsonNode? node, IReadOnlySet<string> present) =>
        node is JsonObject { Count: 1 } r && r["$ref"]?.ToString() is { } target && target.StartsWith("#/$defs/", StringComparison.Ordinal)
        && !present.Contains(target[8..])
            ? new JsonObject { ["type"] = "object", ["$comment"] = StopHint(target[8..]) }
            : null;

    private static string StopHint(string definition) => definition switch
    {
        nameof(LabelItem) => "Any object; see schema section item:<type>.",
        nameof(Variable) => "Any variable; see schema section variable:<type>.",
        nameof(DataFunction) => "Any function; see schema section function:<type>.",
        nameof(LabelDefinition) => "A label; see schema section overview.",
        nameof(FormDefinition) => "A form (not editable through AI assistants).",
        _ => "See schema section overview.",
    };

    private static Type? Find(IReadOnlyDictionary<string, Type> types, string? discriminator) =>
        discriminator is null ? null : types.FirstOrDefault(t => t.Key.Equals(discriminator.Trim(), StringComparison.OrdinalIgnoreCase)).Value;

    private static Dictionary<string, Type> Derived(Type baseType)
    {
        var result = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var attribute in baseType.GetCustomAttributes<JsonDerivedTypeAttribute>())
            if (attribute.TypeDiscriminator is string name) result[name] = attribute.DerivedType;
        return result;
    }
}
