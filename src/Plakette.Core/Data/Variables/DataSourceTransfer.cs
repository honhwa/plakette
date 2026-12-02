// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Plakette.Core.Format;
using Plakette.Core.Model;

namespace Plakette.Core.Data;

/// <summary>Variablen und Funktionen zum Austausch (Zwischenablage, Datei, Import aus einem anderen Etikett).</summary>
/// <param name="Variables">Die Variablen.</param>
/// <param name="Functions">Die Funktionen.</param>
public sealed record DataSourceSet(IReadOnlyList<Variable> Variables, IReadOnlyList<DataFunction> Functions);

/// <summary>
/// Datenmodell exportieren und importieren (Kapitel 14 UI-112, UI-147, UI-540): eine JSON-Datei bzw. ein Text in der
/// Zwischenablage mit der Kennung <c>"plaketteDataSources": 1</c>, gleiche Schreibweise wie in <c>.plakette</c>.
/// Beim Einfügen bekommen Namen, die es schon gibt, eine Nummer; Verweise innerhalb der eingefügten Datenquellen werden
/// mit umbenannt. Umbenennen im Etikett passt alle Verweise an (Platzhalter, Formeln, Namensfelder).
/// </summary>
public static partial class DataSourceTransfer
{
    /// <summary>Kennung des Formats.</summary>
    public const string Marker = "plaketteDataSources";

    /// <summary>Endung der Datei.</summary>
    public const string Extension = ".plakette-data";

    /// <summary>Schreibt die Datenquellen als JSON.</summary>
    public static string Export(IEnumerable<Variable> variables, IEnumerable<DataFunction> functions)
    {
        var root = new JsonObject
        {
            [Marker] = 1,
            ["variables"] = JsonSerializer.SerializeToNode(variables.ToList(), LabelFile.JsonOptions),
            ["functions"] = JsonSerializer.SerializeToNode(functions.ToList(), LabelFile.JsonOptions),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n";
    }

    /// <summary>Liest Datenquellen aus JSON (eigenes Format oder eine ganze <c>.plakette</c>-Datei: das erste Etikett); null = kein passendes Format.</summary>
    public static DataSourceSet? Import(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (node is JsonObject obj && obj.ContainsKey(Marker))
            {
                var variables = obj["variables"]?.Deserialize<List<Variable>>(LabelFile.JsonOptions) ?? [];
                var functions = obj["functions"]?.Deserialize<List<DataFunction>>(LabelFile.JsonOptions) ?? [];
                return new DataSourceSet(variables.Where(v => v is not null).ToList(), functions.Where(f => f is not null).ToList());
            }
            var document = LabelFile.Deserialize(json);
            var label = document.PrimaryLabel;
            return new DataSourceSet(label.Variables ?? [], label.Functions ?? []);
        }
        catch (Exception ex) when (ex is JsonException or LabelFileException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fügt Datenquellen in ein Etikett ein: Namen, die es im Namensraum schon gibt, bekommen „_2“, „_3“ …; Verweise der
    /// eingefügten Datenquellen untereinander folgen der Umbenennung. Liefert die eingefügten Namen.
    /// </summary>
    public static IReadOnlyList<string> Merge(LabelDefinition label, DataSourceSet set)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(set);
        var taken = new HashSet<string>(Names(label), StringComparer.OrdinalIgnoreCase);
        var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var copy = Import(Export(set.Variables, set.Functions))!;
        foreach (var name in copy.Variables.Select(v => v.Name).Concat(copy.Functions.Select(f => f.Name)))
        {
            string target = FreeName(name, taken);
            taken.Add(target);
            if (!string.Equals(target, name, StringComparison.Ordinal)) renames[name] = target;
        }
        var json = Export(copy.Variables, copy.Functions);
        foreach (var (from, to) in renames) json = RenameInJson(json, from, to, renameOwnNames: true);
        var renamed = Import(json)!;
        label.Variables.AddRange(renamed.Variables);
        label.Functions.AddRange(renamed.Functions);
        return renamed.Variables.Select(v => v.Name).Concat(renamed.Functions.Select(f => f.Name)).ToList();
    }

    /// <summary>Alle Namen des Namensraums eines Etiketts (Variablen, Funktionen, Datenbanken).</summary>
    public static IEnumerable<string> Names(LabelDefinition label) =>
        (label.Variables ?? []).Where(v => v is not null).Select(v => v.Name)
            .Concat((label.Functions ?? []).Where(f => f is not null).Select(f => f.Name))
            .Concat((label.Databases ?? []).Where(d => d is not null).Select(d => d.Name));

    /// <summary>Ein freier Name: <paramref name="name"/> selbst oder mit „_2“, „_3“ … (gekürzt auf 50 Zeichen).</summary>
    public static string FreeName(string name, ICollection<string> taken)
    {
        if (!taken.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        for (int n = 2; ; n++)
        {
            string suffix = "_" + n.ToString(CultureInfo.InvariantCulture);
            string candidate = (name.Length + suffix.Length > Variable.MaxNameLength ? name[..(Variable.MaxNameLength - suffix.Length)] : name) + suffix;
            if (!taken.Contains(candidate, StringComparer.OrdinalIgnoreCase)) return candidate;
        }
    }

    /// <summary>
    /// Benennt eine Datenquelle im ganzen Etikett um: Platzhalter in allen Inhalten und Eingängen, Datenquellen in Formeln
    /// (<c>[Name]</c> und Name), Namensfelder (<c>resetOnChangeOf</c>, <c>valueFrom</c>, <c>primaryFunction</c>,
    /// <c>variableName</c>, <c>errorVariable</c>, <c>globalName</c> bleibt). Der Name der Datenquelle selbst bleibt
    /// unverändert (setzt der Aufrufer).
    /// </summary>
    public static void RenameReferences(LabelDefinition label, string oldName, string newName)
    {
        ArgumentNullException.ThrowIfNull(label);
        RenameInPlace(label, oldName, newName, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    /// <summary>Geht das Objekt (Modellklassen, Listen, Zuordnungen) durch und benennt in seinen Texten um – ohne neue Objekte.</summary>
    private static void RenameInPlace(object node, string oldName, string newName, HashSet<object> seen)
    {
        if (!seen.Add(node)) return;
        switch (node)
        {
            case List<string> list:
                for (int i = 0; i < list.Count; i++) list[i] = RenamePlaceholder(list[i] ?? "", oldName, newName);
                return;
            case IDictionary<string, string> map:
                foreach (var key in map.Keys.ToList()) map[key] = RenamePlaceholder(map[key] ?? "", oldName, newName);
                return;
            case System.Collections.IList items:
                foreach (var item in items)
                    if (item is not null && IsModel(item.GetType())) RenameInPlace(item, oldName, newName, seen);
                return;
        }
        foreach (var property in node.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true)) continue;
            if (property.PropertyType == typeof(string))
            {
                if (!property.CanWrite || property.GetValue(node) is not string text) continue;
                string key = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
                string replaced = Rename(key, text, oldName, newName, renameOwnNames: false);
                if (replaced != text) property.SetValue(node, replaced);
            }
            else if (property.GetValue(node) is { } value && (value is System.Collections.IEnumerable || IsModel(value.GetType())))
            {
                if (value is string) continue;
                RenameInPlace(value, oldName, newName, seen);
            }
        }
    }

    private static bool IsModel(Type type) => type.Namespace is { } ns && (ns.StartsWith("Plakette.Core.Model", StringComparison.Ordinal) || ns.StartsWith("Plakette.Core.Data", StringComparison.Ordinal));

    private static string Rename(string key, string text, string oldName, string newName, bool renameOwnNames) => key switch
    {
        "name" when renameOwnNames && string.Equals(text, oldName, StringComparison.OrdinalIgnoreCase) => newName,
        "name" or "id" or "type" or "description" or "event" or "code" or "imageBase64" => text,
        "expression" or "formula" or "condition" => RenameInFormula(text, oldName, newName),
        _ when s_nameFields.Contains(key) => string.Equals(text, oldName, StringComparison.OrdinalIgnoreCase) ? newName : text,
        _ => RenamePlaceholder(text, oldName, newName),
    };

    private static readonly HashSet<string> s_nameFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "resetOnChangeOf", "valueFrom", "primaryFunction", "variableName", "errorVariable",
    };

    private static string RenameInJson(string json, string oldName, string newName, bool renameOwnNames)
    {
        var node = JsonNode.Parse(json)!;
        void Visit(JsonNode? current, string? key)
        {
            switch (current)
            {
                case JsonObject obj:
                    foreach (var property in obj.ToList())
                    {
                        if (property.Value is JsonValue value && value.TryGetValue<string>(out var text))
                        {
                            string replaced = Rename(property.Key, text, oldName, newName, renameOwnNames);
                            if (replaced != text) obj[property.Key] = replaced;
                        }
                        else Visit(property.Value, property.Key);
                    }
                    break;
                case JsonArray array:
                    for (int i = 0; i < array.Count; i++)
                    {
                        if (array[i] is JsonValue value && value.TryGetValue<string>(out var text))
                        {
                            var replaced = RenamePlaceholder(text, oldName, newName);
                            if (replaced != text) array[i] = replaced;
                        }
                        else Visit(array[i], key);
                    }
                    break;
            }
        }
        Visit(node, null);
        return node.ToJsonString();
    }

    /// <summary>Ersetzt <c>{alt}</c> bzw. <c>{alt.Feld}</c> durch den neuen Namen; Inhalte mit Syntaxfehler bleiben.</summary>
    public static string RenamePlaceholder(string content, string oldName, string newName)
    {
        var template = Template.Parse(content);
        if (!template.IsValid || !template.ReferencedNames.Any(n => Matches(n, oldName))) return content;
        var result = new System.Text.StringBuilder();
        foreach (var part in template.Parts)
        {
            if (!part.IsPlaceholder) result.Append(Template.Escape(part.Text));
            else result.Append(Template.Placeholder(Matches(part.Text, oldName) ? newName + part.Text[oldName.Length..] : part.Text));
        }
        return result.ToString();
    }

    private static bool Matches(string reference, string name) =>
        string.Equals(reference, name, StringComparison.OrdinalIgnoreCase)
        || (reference.Length > name.Length && reference[name.Length] == '.' && reference.StartsWith(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Datenquellen in einer Formel umbenennen: <c>[alt]</c> und das Wort alt außerhalb von Texten.</summary>
    public static string RenameInFormula(string formula, string oldName, string newName)
    {
        var parts = Regex.Split(formula, "(\"(?:[^\"]|\"\")*\")");
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].StartsWith('"')) continue;
            parts[i] = Regex.Replace(parts[i], @"(?<![\p{L}\p{Nd}_.])" + Regex.Escape(oldName) + @"(?![\p{L}\p{Nd}_(])", newName, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return string.Concat(parts);
    }
}
