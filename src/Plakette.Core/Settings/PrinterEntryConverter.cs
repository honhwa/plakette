// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Plakette.Core.Model;
using Plakette.Core.Printing;

namespace Plakette.Core.Settings;

/// <summary>
/// Liest Druckereinträge der Einstellungen tolerant (Spezifikation 0.3 §5.3, Entscheidung E2): Eine Druckersprache, die
/// diese Plakette nicht kennt – ein unbekannter Text oder eine unbekannte Zahl, z. B. aus einer späteren Version –, entfernt
/// den Eintrag nicht und wird auch nicht still ZPL. Der Eintrag behält eine nicht definierte Sprache
/// (<see cref="PrinterDefinition.FromNewerVersion"/>), druckt nie und wird beim Speichern unverändert zurückgeschrieben –
/// geänderte bekannte Felder (z. B. ein neuer Name) ersetzen dabei nur ihr Feld im Rohdaten-Eintrag.
/// Gilt für <c>einstellungen.json</c> und die Richtlinie <c>Printers</c> (beide über <see cref="SettingsStore"/>).
/// </summary>
internal sealed class PrinterEntryConverter : JsonConverter<PrinterDefinition>
{
    /// <summary>Platzhalter für eine unbekannte Sprache als Text (kein Wert der Aufzählung).</summary>
    internal const PrinterLanguage UnknownText = (PrinterLanguage)(-1);

    private readonly Lazy<JsonSerializerOptions> _inner;

    /// <summary>Mit den Einstellungen <paramref name="options"/> (ohne diesen Konverter) für alle übrigen Felder.</summary>
    public PrinterEntryConverter(Func<JsonSerializerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _inner = new(() =>
        {
            var copy = new JsonSerializerOptions(options());
            for (int i = copy.Converters.Count - 1; i >= 0; i--)
                if (copy.Converters[i] is PrinterEntryConverter) copy.Converters.RemoveAt(i);
            return copy;
        });
    }

    /// <inheritdoc/>
    public override PrinterDefinition? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        var node = JsonNode.Parse(ref reader, new JsonNodeOptions { PropertyNameCaseInsensitive = true });
        if (node is not JsonObject entry) throw new JsonException("Druckereintrag: Objekt erwartet.");
        var language = Find(entry, nameof(PrinterDefinition.Language));
        if (language is null || Known(language.Value.Value) is not { } unknown)
            return entry.Deserialize<PrinterDefinition>(_inner.Value);
        // Unbekannte Sprache: alle übrigen Felder wie sonst, die Sprache als nicht definierter Wert, der Eintrag roh dazu
        var rest = (JsonObject)entry.DeepClone();
        rest.Remove(language.Value.Key);
        var printer = rest.Deserialize<PrinterDefinition>(_inner.Value) ?? throw new JsonException("Druckereintrag leer.");
        return printer with { Language = unknown, UnknownEntry = (JsonObject)entry.DeepClone() };
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, PrinterDefinition value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        if (value.FromNewerVersion && value.UnknownEntry is { } raw)
        {
            Merge(raw, value).WriteTo(writer, _inner.Value);
            return;
        }
        JsonSerializer.Serialize(writer, value, _inner.Value);
    }

    /// <summary>
    /// Der Rohdaten-Eintrag einer unbekannten Sprache mit den Änderungen, die seit dem Lesen an den bekannten Feldern gemacht
    /// wurden (Name, Adresse, Auflösung, TLS, Köpfe …): Unverändert bleibt er Byte für Byte, wie er gelesen wurde; ein
    /// geänderter Wert ersetzt nur sein Feld. Die Sprache und Felder, die diese Plakette nicht kennt, bleiben stets roh.
    /// </summary>
    private JsonObject Merge(JsonObject raw, PrinterDefinition value)
    {
        var languageKey = Find(raw, nameof(PrinterDefinition.Language))?.Key;
        var withoutLanguage = (JsonObject)raw.DeepClone();
        if (languageKey is not null) withoutLanguage.Remove(languageKey);
        // Beide Seiten in derselben Schreibweise vergleichen: so, wie diese Plakette den gelesenen bzw. den jetzigen Eintrag schriebe
        var read = withoutLanguage.Deserialize<PrinterDefinition>(_inner.Value);
        var before = read is null ? new JsonObject() : Normalized(read);
        var now = Normalized(value);
        var merged = (JsonObject)raw.DeepClone();
        foreach (var name in before.Select(p => p.Key).Union(now.Select(p => p.Key), StringComparer.OrdinalIgnoreCase).ToList())
        {
            if (name.Equals(nameof(PrinterDefinition.Language), StringComparison.OrdinalIgnoreCase)) continue;
            var old = Find(before, name)?.Value;
            var current = Find(now, name);
            if (JsonNode.DeepEquals(old, current?.Value)) continue;
            var key = Find(merged, name)?.Key;
            if (current is null)
            {
                if (key is not null) merged.Remove(key);
            }
            else merged[key ?? current.Value.Key] = current.Value.Value?.DeepClone();
        }
        return merged;
    }

    /// <summary>Ein Eintrag als JSON in der Schreibweise dieser Plakette, ohne Sprache.</summary>
    private JsonObject Normalized(PrinterDefinition printer)
    {
        var node = JsonSerializer.SerializeToNode(printer with { Language = PrinterLanguage.Zpl }, _inner.Value) as JsonObject ?? new JsonObject();
        if (Find(node, nameof(PrinterDefinition.Language))?.Key is { } key) node.Remove(key);
        return node;
    }

    /// <summary>
    /// null = die Sprache ist bekannt (oder kein lesbarer Wert, dann entscheidet der normale Leser); sonst der nicht
    /// definierte Wert, der für sie steht (die Zahl selbst bzw. <see cref="UnknownText"/>).
    /// </summary>
    private static PrinterLanguage? Known(JsonNode? value)
    {
        switch (value?.GetValueKind())
        {
            case JsonValueKind.String:
                var text = value.GetValue<string>().Trim();
                if (text.Length == 0) return null;
                if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int fromText))
                    return Enum.IsDefined((PrinterLanguage)fromText) ? null : (PrinterLanguage)fromText;
                return Enum.TryParse<PrinterLanguage>(text, ignoreCase: true, out var named) && Enum.IsDefined(named) ? null : UnknownText;
            case JsonValueKind.Number:
                if (!value.AsValue().TryGetValue<int>(out int number)) return UnknownText;
                return Enum.IsDefined((PrinterLanguage)number) ? null : (PrinterLanguage)number;
            default:
                return null;
        }
    }

    private static KeyValuePair<string, JsonNode?>? Find(JsonObject entry, string name)
    {
        foreach (var pair in entry)
            if (pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) return pair;
        return null;
    }
}
