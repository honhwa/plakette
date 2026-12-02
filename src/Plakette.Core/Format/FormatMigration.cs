// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Plakette.Core.Format;

/// <summary>Ein Wert einer älteren Datei ließ sich nicht umstellen; <see cref="Path"/> ist die Stelle in der Datei.</summary>
internal sealed class FormatMigrationException(string path) : Exception(path)
{
    /// <summary>JSON-Pfad in der Originaldatei, z. B. <c>$.items[2].filled</c>.</summary>
    public string Path { get; } = path;
}

/// <summary>
/// Bringt den JSON-Baum einer älteren Formatversion auf die aktuelle, bevor er gelesen wird. Deterministisch: dieselbe
/// Datei ergibt immer denselben Baum. Unbekannte Felder bleiben, wo sie waren (im Objekt bzw. an der Wurzel).
/// </summary>
/// <remarks>
/// Version 1 → 2: <c>setup</c>, <c>variables</c>, <c>description</c> und <c>items</c> der Wurzel kommen in das erste
/// (einzige) Etikett <c>labels[0]</c>, die Objekte auf dessen Hauptseite <c>pages[0].items</c>. In den Objekten wird
/// <c>rotation</c> (<c>r0</c> … <c>r270</c>) zu <c>angle</c> in Grad, <c>filled</c> von Rechteck und Ellipse zu
/// <c>fillStyle</c> und <c>dither</c> von Bildern zu <c>ditherMode</c>.
/// </remarks>
internal static class FormatMigration
{
    /// <summary>Präfixe der Pfade, die Version 1 → 2 verschiebt: neu (Version 2) → alt (Version 1).</summary>
    private static readonly (string V2, string V1)[] s_movedV1 =
    [
        ("$.labels[0].pages[0].items", "$.items"),
        ("$.labels[0].setup", "$.setup"),
        ("$.labels[0].variables", "$.variables"),
        ("$.labels[0].description", "$.description"),
    ];

    /// <summary>
    /// Die Formatversion, nach deren Aufbau der Baum gelesen wird: die angegebene (abgerundet), bei fehlender Angabe 2, wenn
    /// es <c>labels</c> gibt, sonst 1. Eine unlesbare Angabe zählt als aktuelle Version (der Leser meldet sie dann).
    /// </summary>
    public static int SourceVersion(JsonObject root)
    {
        if (!TryFind(root, "formatVersion", out var version))
            return TryFind(root, "labels", out _) ? Model.LabelDocument.CurrentFormatVersion : 1;
        string? text = version?.GetValueKind() switch
        {
            JsonValueKind.Number => version!.ToJsonString(),
            JsonValueKind.String => version!.GetValue<string>(),
            _ => null,
        };
        if (!FormatVersionConverter.TryParse(text, out var number)) return Model.LabelDocument.CurrentFormatVersion;
        return number >= Model.LabelDocument.CurrentFormatVersion ? Model.LabelDocument.CurrentFormatVersion : (int)Math.Max(Math.Floor(number), int.MinValue);
    }

    /// <summary>
    /// Stellt den Baum von <paramref name="sourceVersion"/> auf die aktuelle Version um (an Ort und Stelle), als Kette
    /// 1 → 2 → 3. Der Schritt 2 → 3 ist leer (Spezifikation 0.3 §5.1): Version 3 bringt nur die zwei neuen Druckersprachen;
    /// die geschriebene Version bestimmt danach <see cref="LabelFile.RequiredVersion"/>.
    /// </summary>
    /// <exception cref="FormatMigrationException">Ein Wert hat einen Typ, den die alte Version nicht gelesen hätte.</exception>
    public static void Migrate(JsonObject root, int sourceVersion)
    {
        if (sourceVersion < 2) FromV1(root);
        // 2 → 3: nichts umzustellen
    }

    /// <summary>
    /// Ein Pfad einer Fehlermeldung (im Baum der aktuellen Version) als Stelle in der Originaldatei der Version
    /// <paramref name="sourceVersion"/>.
    /// </summary>
    public static string MapPath(string path, int sourceVersion)
    {
        if (sourceVersion >= 2) return path;
        foreach (var (v2, v1) in s_movedV1)
            if (path.StartsWith(v2, StringComparison.Ordinal) && (path.Length == v2.Length || path[v2.Length] is '.' or '['))
                return v1 + path[v2.Length..];
        return path;
    }

    private static void FromV1(JsonObject root)
    {
        var label = new JsonObject();
        var page = new JsonObject();
        foreach (var name in new[] { "description", "setup", "variables" })
        {
            var (key, value) = Take(root, name);
            if (key is not null) label[name] = value;
        }
        var (itemsKey, items) = Take(root, "items");
        if (items is JsonArray array)
        {
            for (int i = 0; i < array.Count; i++)
                if (array[i] is JsonObject item) MigrateItemV1(item, i);
        }
        if (itemsKey is not null) page["items"] = items;
        label["pages"] = new JsonArray(page);

        // Die Version steht vorn, die Etiketten danach; unbekannte Felder der Wurzel bleiben an der Wurzel
        Take(root, "formatVersion");
        var rest = root.ToList();
        root.Clear();
        // Ergebnis des Schritts 1 → 2; die zu schreibende Version bestimmt nach dem Lesen LabelFile.RequiredVersion
        root["formatVersion"] = Model.LabelDocument.BaseFormatVersion;
        root["labels"] = new JsonArray(label);
        foreach (var (key, value) in rest) root[key] = value;
    }

    private static void MigrateItemV1(JsonObject item, int index)
    {
        var (rotationKey, rotation) = Take(item, "rotation");
        if (rotationKey is not null && !TryFind(item, "angle", out _))
        {
            int degrees = QuarterTurnV1(rotation);
            if (degrees != 0) item["angle"] = degrees;
        }

        string type = TryFind(item, "type", out var typeNode) && typeNode?.GetValueKind() == JsonValueKind.String ? typeNode.GetValue<string>() : "";
        if (type.Equals("rectangle", StringComparison.OrdinalIgnoreCase) || type.Equals("ellipse", StringComparison.OrdinalIgnoreCase))
        {
            var (filledKey, filled) = Take(item, "filled");
            if (filledKey is not null && Bool(filled, $"$.items[{index}].{filledKey}") == true && !TryFind(item, "fillStyle", out _))
                item["fillStyle"] = "solid";
        }
        else if (type.Equals("image", StringComparison.OrdinalIgnoreCase))
        {
            var (ditherKey, dither) = Take(item, "dither");
            if (ditherKey is not null && Bool(dither, $"$.items[{index}].{ditherKey}") == false && !TryFind(item, "ditherMode", out _))
                item["ditherMode"] = "threshold";
        }
    }

    /// <summary>Drehung aus Version 1 in Grad; ein unbekannter Wert wird 0 (wie dort ein unbekannter Aufzählungstext).</summary>
    private static int QuarterTurnV1(JsonNode? value)
    {
        switch (value?.GetValueKind())
        {
            case JsonValueKind.String:
                var text = value.GetValue<string>().Trim();
                foreach (var (name, degrees) in new[] { ("r0", 0), ("r90", 90), ("r180", 180), ("r270", 270) })
                    if (text.Equals(name, StringComparison.OrdinalIgnoreCase)) return degrees;
                return 0;
            case JsonValueKind.Number:
                return value.AsValue().TryGetValue(out long number) && number is >= 0 and <= 3 ? (int)number * 90 : 0;
            default:
                return 0;
        }
    }

    /// <summary>Ein Wahrheitswert (null = nicht gesetzt); andere Typen hätte Version 1 nicht gelesen.</summary>
    private static bool? Bool(JsonNode? value, string path) => value?.GetValueKind() switch
    {
        null or JsonValueKind.Null => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new FormatMigrationException(path),
    };

    /// <summary>Feld ohne Groß-/Kleinschreibung (das erste von mehreren); <paramref name="value"/> ist null bei JSON-<c>null</c>.</summary>
    internal static bool TryFind(JsonObject node, string name, out JsonNode? value)
    {
        foreach (var (key, found) in node)
        {
            if (!key.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            value = found;
            return true;
        }
        value = null;
        return false;
    }

    /// <summary>Nimmt das Feld (ohne Groß-/Kleinschreibung) heraus; Schlüssel null, wenn es fehlt.</summary>
    private static (string? Key, JsonNode? Value) Take(JsonObject node, string name)
    {
        foreach (var (key, value) in node)
        {
            if (!key.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            node.Remove(key);
            return (key, value);
        }
        return (null, null);
    }
}
