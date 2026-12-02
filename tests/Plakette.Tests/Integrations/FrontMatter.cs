// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Plakette.Tests.Integrations;

/// <summary>
/// Strenger Leser für die Kopfdaten eines <c>SKILL.md</c> (Spezifikation 0.3 §7 C12 Abnahme 2): nur die Teilmenge von YAML 1.2,
/// die der Skill nutzt – je Zeile ein Schlüssel mit einem einfachen Wert (ohne Anführungszeichen, in doppelten oder in
/// einfachen Anführungszeichen). Alles, was ein YAML-Leser anders oder gar nicht lesen würde (Doppelpunkt mit Leerzeichen
/// oder Kommentarzeichen im einfachen Wert, Zeichen, die eine Liste, ein Objekt oder einen Block beginnen, Tabulatoren,
/// doppelte Schlüssel, offene Anführungszeichen), ist ein <see cref="FormatException"/>. Ohne YAML-Bibliothek im Test.
/// </summary>
internal static class FrontMatter
{
    private static readonly Regex s_line = new(@"^(?<key>[A-Za-z_][A-Za-z0-9_-]*):(?: (?<value>.*))?$", RegexOptions.CultureInvariant);

    /// <summary>Liest die Zeilen zwischen den beiden <c>---</c>; Schlüssel in der Reihenfolge der Datei.</summary>
    /// <exception cref="FormatException">Die Zeilen sind kein gültiges YAML dieser Teilmenge.</exception>
    public static IReadOnlyDictionary<string, string> Parse(IEnumerable<string> lines)
    {
        var result = new OrderedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line.Contains('\t', StringComparison.Ordinal)) throw new FormatException("Tabulator in den Kopfdaten: " + line);
            if (line.Trim().Length == 0) continue;
            var match = s_line.Match(line);
            if (!match.Success) throw new FormatException("Keine Zeile „Schlüssel: Wert“: " + line);
            var key = match.Groups["key"].Value;
            if (result.ContainsKey(key)) throw new FormatException("Schlüssel doppelt: " + key);
            result.Add(key, Value(match.Groups["value"].Value));
        }
        return result;
    }

    private static string Value(string raw)
    {
        if (raw.Length == 0) throw new FormatException("Leerer Wert");
        if (raw != raw.TrimEnd()) throw new FormatException("Leerzeichen am Ende: " + raw);
        if (raw[0] == '"')
        {
            // Ein JSON-Text in doppelten Anführungszeichen ist auch ein YAML-Wert in doppelten Anführungszeichen
            if (raw.Length < 2 || raw[^1] != '"') throw new FormatException("Anführungszeichen nicht geschlossen: " + raw);
            try
            {
                return JsonSerializer.Deserialize<string>(raw) ?? throw new FormatException("Kein Text: " + raw);
            }
            catch (JsonException e)
            {
                throw new FormatException("Ungültiger Wert in doppelten Anführungszeichen: " + raw, e);
            }
        }
        if (raw[0] == '\'')
        {
            if (raw.Length < 2 || raw[^1] != '\'') throw new FormatException("Anführungszeichen nicht geschlossen: " + raw);
            var inner = raw[1..^1];
            if (inner.Replace("''", "", StringComparison.Ordinal).Contains('\'', StringComparison.Ordinal))
                throw new FormatException("Einzelnes ' im Wert: " + raw);
            return inner.Replace("''", "'", StringComparison.Ordinal);
        }
        // Einfacher Wert: darf nicht mit einem Zeichen beginnen, das in YAML etwas anderes bedeutet
        if ("-?:,[]{}#&*!|>%@`".Contains(raw[0], StringComparison.Ordinal)) throw new FormatException("Wert beginnt mit einem YAML-Zeichen: " + raw);
        if (raw.Contains(": ", StringComparison.Ordinal) || raw.Contains(" #", StringComparison.Ordinal) || raw.EndsWith(':'))
            throw new FormatException("Doppelpunkt oder Kommentar im einfachen Wert: " + raw);
        return raw;
    }
}
