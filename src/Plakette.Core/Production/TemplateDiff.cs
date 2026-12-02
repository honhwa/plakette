// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Production;

/// <summary>
/// Vergleicht zwei Fassungen einer Vorlage für das Änderungsprotokoll (IC-613): Objekte (über alle Seiten und Gruppen,
/// erkannt an der Kennung), Variablen, Funktionen und Datenbanken (erkannt am Namen), Einrichtung, Seiten und Ebenen.
/// Ergebnis sind sprachunabhängige <see cref="TemplateChange"/>s; <see cref="Describe"/> übersetzt sie.
/// </summary>
public static class TemplateDiff
{
    /// <summary>Codes der Änderungen.</summary>
    public const string Created = "created", ItemAdded = "itemAdded", ItemRemoved = "itemRemoved", ItemChanged = "itemChanged",
        DataAdded = "dataAdded", DataRemoved = "dataRemoved", DataChanged = "dataChanged", SetupChanged = "setupChanged",
        LabelChanged = "labelChanged", LabelAdded = "labelAdded", LabelRemoved = "labelRemoved", DocumentChanged = "documentChanged";

    /// <summary>Höchstzahl der Einträge je Vergleich (Rest als „… und n weitere“ im letzten Eintrag).</summary>
    public const int MaxChanges = 200;

    /// <summary>Die Änderungen von <paramref name="before"/> (null = neue Vorlage) nach <paramref name="after"/>.</summary>
    public static IReadOnlyList<TemplateChange> Compare(LabelDocument? before, LabelDocument after)
    {
        ArgumentNullException.ThrowIfNull(after);
        if (before is null) return [new TemplateChange(Created, after.PrimaryLabel.Name ?? "")];
        var a = Tree(before);
        var b = Tree(after);
        var changes = new List<TemplateChange>();
        var labelsA = Array(a, "labels");
        var labelsB = Array(b, "labels");
        for (int i = 0; i < Math.Max(labelsA.Count, labelsB.Count); i++)
        {
            string labelName = Label(i < labelsB.Count ? labelsB[i] : labelsA[i], i);
            if (i >= labelsA.Count) { changes.Add(new(LabelAdded, labelName)); continue; }
            if (i >= labelsB.Count) { changes.Add(new(LabelRemoved, labelName)); continue; }
            CompareLabel(labelsA[i]!.AsObject(), labelsB[i]!.AsObject(), labelName, changes);
        }
        var restA = Without(a, "labels");
        var restB = Without(b, "labels");
        var docProps = ChangedProperties(restA, restB);
        if (docProps.Count > 0) changes.Add(new(DocumentChanged, "", string.Join(",", docProps)));
        if (changes.Count > MaxChanges)
        {
            int more = changes.Count - MaxChanges + 1;
            changes = changes.Take(MaxChanges - 1).ToList();
            changes.Add(new(DocumentChanged, "", "+" + more.ToString(CultureInfo.InvariantCulture)));
        }
        return changes;
    }

    /// <summary>Eine Änderung als Satz in der Sprache der Oberfläche.</summary>
    public static string Describe(TemplateChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        string detail = change.Detail ?? "";
        string pattern = change.Code switch
        {
            Created => ProductionStrings.Production_Change_Created,
            ItemAdded => ProductionStrings.Production_Change_ItemAdded,
            ItemRemoved => ProductionStrings.Production_Change_ItemRemoved,
            ItemChanged => ProductionStrings.Production_Change_ItemChanged,
            DataAdded => ProductionStrings.Production_Change_DataAdded,
            DataRemoved => ProductionStrings.Production_Change_DataRemoved,
            DataChanged => ProductionStrings.Production_Change_DataChanged,
            SetupChanged => ProductionStrings.Production_Change_SetupChanged,
            LabelChanged => ProductionStrings.Production_Change_LabelChanged,
            LabelAdded => ProductionStrings.Production_Change_LabelAdded,
            LabelRemoved => ProductionStrings.Production_Change_LabelRemoved,
            _ => detail.StartsWith('+') ? ProductionStrings.Production_Change_More : ProductionStrings.Production_Change_DocumentChanged,
        };
        return string.Format(CultureInfo.CurrentCulture, pattern, change.Subject, detail.TrimStart('+'));
    }

    private static void CompareLabel(JsonObject a, JsonObject b, string label, List<TemplateChange> changes)
    {
        var setup = ChangedProperties(a["setup"] as JsonObject, b["setup"] as JsonObject);
        if (setup.Count > 0) changes.Add(new(SetupChanged, label, string.Join(",", setup)));

        // Datenquellen über den Namen
        foreach (var list in new[] { "variables", "functions", "databases" })
            CompareNamed(Array(a, list), Array(b, list), changes);

        // Objekte über die Kennung, in allen Seiten und Gruppen
        var itemsA = Items(a);
        var itemsB = Items(b);
        foreach (var (id, item) in itemsB)
        {
            if (!itemsA.TryGetValue(id, out var old)) changes.Add(new(ItemAdded, ItemName(item)));
            else
            {
                var props = ChangedProperties(WithoutChildren(old), WithoutChildren(item));
                if (props.Count > 0) changes.Add(new(ItemChanged, ItemName(item), string.Join(",", props)));
            }
        }
        foreach (var (id, item) in itemsA)
            if (!itemsB.ContainsKey(id)) changes.Add(new(ItemRemoved, ItemName(item)));

        // Übriges am Etikett (Name, Beschreibung, Seiten, Ebenen, Verknüpfungen …)
        var rest = ChangedProperties(LabelRest(a), LabelRest(b));
        if (rest.Count > 0) changes.Add(new(LabelChanged, label, string.Join(",", rest)));
    }

    private static void CompareNamed(JsonArray a, JsonArray b, List<TemplateChange> changes)
    {
        var byNameA = Named(a);
        var byNameB = Named(b);
        foreach (var (name, node) in byNameB)
        {
            if (!byNameA.TryGetValue(name, out var old)) changes.Add(new(DataAdded, name));
            else
            {
                var props = ChangedProperties(old as JsonObject, node as JsonObject);
                if (props.Count > 0) changes.Add(new(DataChanged, name, string.Join(",", props)));
            }
        }
        foreach (var name in byNameA.Keys)
            if (!byNameB.ContainsKey(name)) changes.Add(new(DataRemoved, name));
    }

    private static Dictionary<string, JsonNode?> Named(JsonArray list)
    {
        var map = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        foreach (var node in list)
        {
            index++;
            string name = node?["name"]?.GetValue<string>() ?? "#" + index.ToString(CultureInfo.InvariantCulture);
            map.TryAdd(name, node);
        }
        return map;
    }

    /// <summary>Alle Objekte des Etiketts (Seiten, Gruppen, Tabellen) nach Kennung.</summary>
    private static Dictionary<string, JsonObject> Items(JsonObject label)
    {
        var map = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var page in Array(label, "pages"))
            if (page is JsonObject p) Collect(Array(p, "items"), map);
        return map;

        static void Collect(JsonArray items, Dictionary<string, JsonObject> map)
        {
            foreach (var node in items)
            {
                if (node is not JsonObject item) continue;
                string id = item["id"]?.GetValue<string>() ?? "#" + map.Count.ToString(CultureInfo.InvariantCulture);
                map.TryAdd(id, item);
                Collect(Array(item, "items"), map);
                foreach (var row in Array(item, "cells"))
                    if (row is JsonObject cell && cell["item"] is JsonObject inner) Collect(new JsonArray(inner.DeepClone()), map);
            }
        }
    }

    private static string ItemName(JsonObject item)
    {
        string? name = item["name"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(name)) return name;
        return (item["type"]?.GetValue<string>() ?? "") + " " + (item["id"]?.GetValue<string>() ?? "");
    }

    private static string Label(JsonNode? label, int index) =>
        label?["name"]?.GetValue<string>() is { Length: > 0 } name ? name : (index + 1).ToString(CultureInfo.InvariantCulture);

    private static JsonObject WithoutChildren(JsonObject item)
    {
        var copy = item.DeepClone().AsObject();
        copy.Remove("items");
        return copy;
    }

    private static JsonObject LabelRest(JsonObject label)
    {
        var copy = label.DeepClone().AsObject();
        foreach (var key in new[] { "setup", "variables", "functions", "databases" }) copy.Remove(key);
        // Seiten ohne ihre Objekte (die zählen oben einzeln)
        if (copy["pages"] is JsonArray pages)
            foreach (var page in pages)
                if (page is JsonObject p) p.Remove("items");
        return copy;
    }

    /// <summary>Namen der Eigenschaften, die sich unterscheiden (fehlend = Standard), sortiert.</summary>
    private static List<string> ChangedProperties(JsonObject? a, JsonObject? b)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (key, value) in a ?? []) if (!JsonNode.DeepEquals(value, b?[key])) names.Add(key);
        foreach (var (key, value) in b ?? []) if (!JsonNode.DeepEquals(value, a?[key])) names.Add(key);
        return names.ToList();
    }

    private static JsonObject Tree(LabelDocument document) => JsonNode.Parse(LabelFile.Serialize(document))!.AsObject();

    private static JsonArray Array(JsonNode? node, string name) => node?[name] as JsonArray ?? [];

    private static JsonObject Without(JsonObject node, string name)
    {
        var copy = node.DeepClone().AsObject();
        copy.Remove(name);
        return copy;
    }
}
