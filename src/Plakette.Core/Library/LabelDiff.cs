// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Library;

/// <summary>Art einer Änderung zwischen zwei Fassungen.</summary>
public enum LabelChangeKind
{
    /// <summary>Neu in der zweiten Fassung.</summary>
    Added,
    /// <summary>Nur in der ersten Fassung.</summary>
    Removed,
    /// <summary>Wert geändert.</summary>
    Changed,
}

/// <summary>Eine geänderte Eigenschaft.</summary>
/// <param name="Kind">Hinzugefügt, entfernt oder geändert.</param>
/// <param name="Path">Stelle, lesbar, z. B. „Etikett 1 › Seite „body“ › Objekt „Titel“ › content“.</param>
/// <param name="Before">Wert vorher (JSON, Text ohne Anführungszeichen); null bei <see cref="LabelChangeKind.Added"/>.</param>
/// <param name="After">Wert nachher; null bei <see cref="LabelChangeKind.Removed"/>.</param>
public sealed record LabelChange(LabelChangeKind Kind, string Path, string? Before, string? After);

/// <summary>Vergleich zweier Fassungen eines Etiketts: Eigenschaften und Druckbild.</summary>
/// <param name="Changes">Geänderte Eigenschaften in der Reihenfolge der Datei.</param>
/// <param name="Image">Bildvergleich; null, wenn ein Etikett sich nicht zeichnen ließ.</param>
/// <param name="ImageProblem">Warum es keinen Bildvergleich gibt (übersetzt); sonst null.</param>
public sealed record LabelComparison(IReadOnlyList<LabelChange> Changes, LabelImageDifference? Image, string? ImageProblem)
{
    /// <summary>Gleiche Eigenschaften und gleiches Druckbild?</summary>
    public bool Same => Changes.Count == 0 && (Image?.Same ?? true);
}

/// <summary>
/// Eigenschaftsvergleich zweier Etiketten am Dateiformat (Version 2): Objekte, Ebenen, Seiten und Etiketten werden über
/// ihre Kennung zugeordnet, Variablen, Funktionen und Datenbanken über ihren Namen, alles andere über die Stelle.
/// Standardwerte fehlen in der Datei – eine auf den Standard zurückgesetzte Eigenschaft erscheint als „entfernt“.
/// </summary>
public static class LabelDiff
{
    /// <summary>Längster Wert in einer Änderung; längere werden gekürzt.</summary>
    public const int MaxValueLength = 200;

    /// <summary>Vergleicht Eigenschaften und Druckbild.</summary>
    public static LabelComparison Compare(LabelDocument before, LabelDocument after, Data.IClock clock)
    {
        var changes = Properties(before, after);
        try
        {
            return new LabelComparison(changes, LibraryImages.Compare(before, after, clock), null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InsufficientMemoryException)
        {
            return new LabelComparison(changes, null, ex.Message);
        }
    }

    /// <summary>Nur die Eigenschaften.</summary>
    public static IReadOnlyList<LabelChange> Properties(LabelDocument before, LabelDocument after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var a = JsonNode.Parse(LabelFile.Serialize(before));
        var b = JsonNode.Parse(LabelFile.Serialize(after));
        var result = new List<LabelChange>();
        Walk(a, b, [], result);
        return result;
    }

    private static void Walk(JsonNode? a, JsonNode? b, List<string> path, List<LabelChange> result)
    {
        if (a is JsonObject oa && b is JsonObject ob)
        {
            foreach (var (key, value) in oa)
            {
                path.Add(key);
                if (ob.TryGetPropertyValue(key, out var other)) Walk(value, other, path, result);
                else result.Add(new LabelChange(LabelChangeKind.Removed, Show(path), Text(value), null));
                path.RemoveAt(path.Count - 1);
            }
            foreach (var (key, value) in ob)
            {
                if (oa.ContainsKey(key)) continue;
                path.Add(key);
                result.Add(new LabelChange(LabelChangeKind.Added, Show(path), null, Text(value)));
                path.RemoveAt(path.Count - 1);
            }
            return;
        }
        if (a is JsonArray aa && b is JsonArray ab)
        {
            // Der Listenname („items“) wird durch die lesbare Stelle je Element ersetzt
            var field = path.Count == 0 ? "" : path[^1];
            if (path.Count > 0) path.RemoveAt(path.Count - 1);
            try
            {
                WalkArray(aa, ab, field, path, result);
            }
            finally
            {
                if (field.Length > 0) path.Add(field);
            }
            return;
        }
        if (!JsonNode.DeepEquals(a, b)) result.Add(new LabelChange(LabelChangeKind.Changed, Show(path), Text(a), Text(b)));
    }

    private static void WalkArray(JsonArray aa, JsonArray ab, string field, List<string> path, List<LabelChange> result)
    {
        if (KeyOf(aa, ab) is { } key)
        {
            var left = aa.OfType<JsonObject>().ToList();
            var right = ab.OfType<JsonObject>().ToList();
            foreach (var item in left)
            {
                var id = Id(item, key);
                path.Add(Label(field, item, id));
                var match = right.FirstOrDefault(r => Id(r, key) == id);
                if (match is null) result.Add(new LabelChange(LabelChangeKind.Removed, Show(path), Text(item), null));
                else Walk(item, match, path, result);
                path.RemoveAt(path.Count - 1);
            }
            foreach (var item in right)
            {
                var id = Id(item, key);
                if (left.Any(l => Id(l, key) == id)) continue;
                path.Add(Label(field, item, id));
                result.Add(new LabelChange(LabelChangeKind.Added, Show(path), null, Text(item)));
                path.RemoveAt(path.Count - 1);
            }
            return;
        }
        int count = Math.Max(aa.Count, ab.Count);
        for (int i = 0; i < count; i++)
        {
            path.Add(string.Format(CultureInfo.InvariantCulture, "{0}[{1}]", field, i + 1));
            if (i >= aa.Count) result.Add(new LabelChange(LabelChangeKind.Added, Show(path), null, Text(ab[i])));
            else if (i >= ab.Count) result.Add(new LabelChange(LabelChangeKind.Removed, Show(path), Text(aa[i]), null));
            else Walk(aa[i], ab[i], path, result);
            path.RemoveAt(path.Count - 1);
        }
    }

    /// <summary>Über welches Feld die Elemente zweier Listen zugeordnet werden („id“, sonst „name“); null = über die Stelle.</summary>
    private static string? KeyOf(JsonArray a, JsonArray b)
    {
        var all = a.Concat(b).ToList();
        if (all.Count == 0 || !all.All(n => n is JsonObject)) return null;
        foreach (var key in new[] { "id", "name" })
        {
            var ids = all.Cast<JsonObject>().Select(o => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).ToList();
            if (ids.All(i => i is not null)
                && a.Cast<JsonObject>().Select(o => Id(o, key)).Distinct(StringComparer.Ordinal).Count() == a.Count
                && b.Cast<JsonObject>().Select(o => Id(o, key)).Distinct(StringComparer.Ordinal).Count() == b.Count)
                return key;
        }
        return null;
    }

    private static string Id(JsonObject item, string key) => item[key]?.GetValue<string>() ?? "";

    /// <summary>Lesbarer Teil der Stelle: „Objekt „Titel““, „Variable „Kunde““, „Etikett „label-1““ …</summary>
    private static string Label(string field, JsonObject item, string id)
    {
        var name = item["name"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : id;
        var kind = LibraryStrings.ResourceManager.GetString("Library_Diff_Field_" + field, LibraryStrings.Culture);
        return kind is null ? string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Diff_Field_Other, field, name) : string.Format(CultureInfo.CurrentCulture, kind, name);
    }

    private static string Show(List<string> path) => path.Count == 0 ? "/" : string.Join(" › ", path);

    private static string? Text(JsonNode? node)
    {
        if (node is null) return null;
        var text = node is JsonValue value && value.TryGetValue<string>(out var s) ? s : node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        return text.Length > MaxValueLength ? text[..MaxValueLength] + "…" : text;
    }
}
