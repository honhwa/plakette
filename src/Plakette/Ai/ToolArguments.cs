// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Resources;

namespace Plakette.Ai;

/// <summary>
/// Die Argumente eines Werkzeugaufrufs, geprüft: unbekannte Namen, falsche Typen und Werte außerhalb des Bereichs werden mit
/// <see cref="AutomationCodes.Argument"/> und übersetzter Meldung abgelehnt – als fachlicher Fehler, damit das Modell den
/// Aufruf verbessern kann (MCP: Fehler der Eingabe sind Fehler des Werkzeugs, keine Protokollfehler).
/// </summary>
internal sealed class ToolArguments
{
    private readonly JsonObject _values;

    /// <summary>Mit den Argumenten (null = keine) und den erlaubten Namen.</summary>
    /// <exception cref="AutomationException">Ein Argument ist unbekannt.</exception>
    public ToolArguments(JsonObject? values, IReadOnlyCollection<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        _values = values ?? [];
        foreach (var (name, _) in _values)
            if (!allowed.Contains(name, StringComparer.Ordinal))
                throw Error(AiStrings.Ai_Argument_Unknown, name, allowed.Count == 0 ? "–" : string.Join(", ", allowed));
    }

    /// <summary>Wurde das Argument angegeben (auch mit <c>null</c>)?</summary>
    public bool Has(string name) => _values.ContainsKey(name) && _values[name] is not null;

    /// <summary>Der Wert als JSON (null = fehlt).</summary>
    public JsonNode? Node(string name) => _values[name];

    /// <summary>Ein Text; null = fehlt. Leerraum am Rand bleibt.</summary>
    public string? Text(string name)
    {
        var node = _values[name];
        if (node is null) return null;
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.String) return value.GetValue<string>();
        throw Error(AiStrings.Ai_Argument_NotText, name);
    }

    /// <summary>Ein Text, der nicht fehlen und nicht leer sein darf.</summary>
    public string RequiredText(string name)
    {
        var text = Text(name);
        if (string.IsNullOrWhiteSpace(text)) throw Error(AiStrings.Ai_Argument_Missing, name);
        return text;
    }

    /// <summary>Eine ganze Zahl im Bereich; null = fehlt.</summary>
    public int? Int(string name, int min, int max)
    {
        var node = _values[name];
        if (node is null) return null;
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<double>(out var number)
            && number == Math.Floor(number) && number >= min && number <= max)
            return (int)number;
        throw Error(AiStrings.Ai_Argument_NotInteger, name, min, max);
    }

    /// <summary>Eine Zahl im Bereich; null = fehlt.</summary>
    public double? Number(string name, double min, double max)
    {
        var node = _values[name];
        if (node is null) return null;
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<double>(out var number)
            && double.IsFinite(number) && number >= min && number <= max)
            return number;
        throw Error(AiStrings.Ai_Argument_NotNumber, name, min.ToString(CultureInfo.CurrentCulture), max.ToString(CultureInfo.CurrentCulture));
    }

    /// <summary>Ein Wahrheitswert; <paramref name="fallback"/>, wenn er fehlt.</summary>
    public bool Bool(string name, bool fallback = false)
    {
        var node = _values[name];
        if (node is null) return fallback;
        if (node is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False) return value.GetValue<bool>();
        throw Error(AiStrings.Ai_Argument_NotBoolean, name);
    }

    /// <summary>Einer der erlaubten Texte (ohne Groß-/Kleinschreibung, Ergebnis in der Schreibweise der Liste); <paramref name="fallback"/>, wenn er fehlt.</summary>
    public string Choice(string name, IReadOnlyList<string> allowed, string? fallback = null)
    {
        var text = Text(name);
        if (text is null)
            return fallback ?? throw Error(AiStrings.Ai_Argument_Missing, name);
        return allowed.FirstOrDefault(a => a.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw Error(AiStrings.Ai_Argument_OneOf, name, string.Join(", ", allowed));
    }

    /// <summary>
    /// Werte der Abfragen als Objekt Name → Wert (Texte; Zahlen und Wahrheitswerte werden zu Text); null = fehlt.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Values(string name)
    {
        var node = _values[name];
        if (node is null) return null;
        if (node is not JsonObject obj) throw Error(AiStrings.Ai_Argument_NotObject, name);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in obj)
        {
            result[key] = value switch
            {
                null => "",
                JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
                JsonValue v when v.GetValueKind() is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.ToJsonString(),
                _ => throw Error(AiStrings.Ai_Argument_NotObject, name),
            };
        }
        return result;
    }

    /// <summary>Eine Liste von Texten; null = fehlt.</summary>
    public IReadOnlyList<string>? TextList(string name)
    {
        var node = _values[name];
        if (node is null) return null;
        if (node is not JsonArray array) throw Error(AiStrings.Ai_Argument_NotList, name);
        var result = new List<string>();
        foreach (var item in array)
        {
            if (item is JsonValue v && v.GetValueKind() == JsonValueKind.String) result.Add(v.GetValue<string>());
            else throw Error(AiStrings.Ai_Argument_NotList, name);
        }
        return result;
    }

    /// <summary>Fehler mit Code <see cref="AutomationCodes.Argument"/>.</summary>
    public static AutomationException Error(string pattern, params object[] args) =>
        new(AutomationCodes.Argument, string.Format(CultureInfo.CurrentCulture, pattern, args));
}
