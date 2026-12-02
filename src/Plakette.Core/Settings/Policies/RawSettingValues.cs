// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Plakette.Core.Settings.Policies;

/// <summary>
/// Wandelt einfache Werte (Registry: Zahl, Text, mehrteiliger Text) in die JSON-Werte der Einstellungen um – nach dem Typ
/// der Einstellung: Zahl 0/1 → false/true, Text mit JSON-Liste oder -Objekt → Liste/Objekt, sonst Text mit Komma oder
/// Semikolon → Liste; „Name.Schlüssel“ füllt eine Zuordnung (z. B. <c>Links.Support</c>). Ohne Systemaufrufe – das
/// Lesen der Registry steckt in der App.
/// </summary>
public static class RawSettingValues
{
    private static readonly Dictionary<string, PropertyInfo> Properties = typeof(PlaketteSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
        .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Baut das JSON-Objekt aus Name-Wert-Paaren. Unbekannte Namen bleiben (unter ihrem Namen) drin, damit
    /// <see cref="SettingsLayers"/> sie meldet; Werte, die zu keinem Typ passen, ebenso (dann als Text).
    /// </summary>
    public static JsonObject ToJson(IEnumerable<KeyValuePair<string, object?>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var result = new JsonObject();
        foreach (var (rawName, raw) in values)
        {
            if (string.IsNullOrWhiteSpace(rawName) || raw is null) continue;
            var name = rawName.Trim();
            int dot = name.IndexOf('.');
            if (dot > 0 && Properties.TryGetValue(name[..dot], out var map) && IsDictionary(map.PropertyType, out var valueType))
            {
                // Links.Support = "https://…" → { "Links": { "Support": "https://…" } }
                if (result[map.Name] is not JsonObject target)
                {
                    target = new JsonObject();
                    result[map.Name] = target;
                }
                target[name[(dot + 1)..]] = Convert(raw, valueType);
                continue;
            }
            // Kurznamen der Richtlinien (z. B. devices.allowStore) wie in SettingsLayers
            if (SettingsLayers.Aliases.TryGetValue(name, out var alias)) name = alias;
            var key = Properties.TryGetValue(name, out var property) ? property.Name : name;
            result[key] = property is null ? Convert(raw, typeof(string)) : Convert(raw, property.PropertyType);
        }
        return result;
    }

    /// <summary>Ein Rohwert als JSON-Wert für den Zieltyp <paramref name="type"/>.</summary>
    public static JsonNode? Convert(object raw, Type type)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(type);
        var target = Nullable.GetUnderlyingType(type) ?? type;
        switch (raw)
        {
            case int or long or uint or ulong:
                long number = System.Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                if (target == typeof(bool)) return JsonValue.Create(number != 0);
                if (target == typeof(string)) return JsonValue.Create(number.ToString(CultureInfo.InvariantCulture));
                return JsonValue.Create(number);
            case string[] lines:
                return IsList(target) ? new JsonArray(lines.Select(l => (JsonNode?)JsonValue.Create(l.Trim())).ToArray()) : JsonValue.Create(string.Join(",", lines));
            case string text:
                return FromText(text.Trim(), target);
            default:
                return JsonValue.Create(System.Convert.ToString(raw, CultureInfo.InvariantCulture));
        }
    }

    private static JsonNode? FromText(string text, Type target)
    {
        if (target == typeof(string)) return JsonValue.Create(text);
        if (target == typeof(bool))
        {
            if (bool.TryParse(text, out var b)) return JsonValue.Create(b);
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return JsonValue.Create(n != 0);
            return JsonValue.Create(text);
        }
        if (target == typeof(int) || target == typeof(long) || target == typeof(double))
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? JsonValue.Create(d) : JsonValue.Create(text);
        }
        if (target.IsEnum) return JsonValue.Create(text);
        if (text.StartsWith('[') || text.StartsWith('{'))
        {
            try { return JsonNode.Parse(text); }
            catch (JsonException) { return JsonValue.Create(text); }
        }
        if (IsList(target))
        {
            var parts = text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new JsonArray(parts.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());
        }
        return JsonValue.Create(text);
    }

    private static bool IsList(Type type) =>
        type.IsArray || (type.IsGenericType && type.GetGenericTypeDefinition() is var d
                         && (d == typeof(IReadOnlyList<>) || d == typeof(IList<>) || d == typeof(List<>) || d == typeof(IEnumerable<>)));

    private static bool IsDictionary(Type type, out Type valueType)
    {
        valueType = typeof(string);
        if (!type.IsGenericType) return false;
        var d = type.GetGenericTypeDefinition();
        if (d != typeof(IReadOnlyDictionary<,>) && d != typeof(IDictionary<,>) && d != typeof(Dictionary<,>)) return false;
        valueType = type.GetGenericArguments()[1];
        return true;
    }
}
