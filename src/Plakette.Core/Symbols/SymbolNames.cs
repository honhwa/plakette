// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Localization;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Symbols;

/// <summary>
/// Namen der Symbole und Bibliotheken in jeder Sprache der Oberfläche und die Suche danach (Spezifikation 0.3 §7 C16b): Die
/// Symbole aus 0.2 haben ihre Namen in <c>ObjectStrings</c> (<c>Object_Symbol_&lt;id&gt;</c>, Bibliotheken
/// <c>Object_SymbolLibrary_&lt;bibliothek&gt;</c>), die neuen in <c>SymbolStrings</c> (<c>Symbol_&lt;id&gt;</c> bzw.
/// <c>Symbol_Library_&lt;bibliothek&gt;</c>). Die Suche findet ein Symbol über seinen Namen in allen fünf Sprachen, den
/// Namen seiner Bibliothek und seine Kennung – unabhängig von Groß-/Kleinschreibung und Akzenten.
/// </summary>
public static class SymbolNames
{
    private static string Key(string id) => id.Replace('-', '_');

    /// <summary>Name des Symbols in <paramref name="culture"/>; ohne Eintrag die Kennung.</summary>
    public static string Name(SymbolDefinition symbol, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return Lookup(symbol.Id, culture) ?? symbol.Id;
    }

    /// <summary>Name des Symbols mit der Kennung <paramref name="id"/>; null, wenn es keinen gibt.</summary>
    internal static string? Lookup(string id, CultureInfo culture) =>
        SymbolStrings.ResourceManager.GetString("Symbol_" + Key(id), culture)
        ?? ObjectStrings.ResourceManager.GetString("Object_Symbol_" + Key(id), culture);

    /// <summary>Name einer Bibliothek in <paramref name="culture"/>; ohne Eintrag die Kennung.</summary>
    public static string LibraryName(string library, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(library);
        return ObjectStrings.ResourceManager.GetString("Object_SymbolLibrary_" + library, culture)
            ?? SymbolStrings.ResourceManager.GetString("Symbol_Library_" + Key(library), culture)
            ?? library;
    }

    /// <summary>
    /// Die Symbole, deren Name (in irgendeiner der fünf Sprachen), Bibliotheksname oder Kennung jedes Wort von
    /// <paramref name="query"/> enthält, in der Reihenfolge der Bibliothek; ein leerer Suchtext findet alle.
    /// <paramref name="library"/> begrenzt auf eine Bibliothek (null = alle).
    /// </summary>
    public static IReadOnlyList<SymbolDefinition> Search(string? query, string? library = null)
    {
        var words = Normalize(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return SymbolLibrary.All
            .Where(s => library is null || string.Equals(s.Library, library, StringComparison.OrdinalIgnoreCase))
            .Where(s => words.Length == 0 || words.All(w => Haystack(s).Contains(w, StringComparison.Ordinal)))
            .ToList();
    }

    private static readonly Dictionary<SymbolDefinition, string> s_haystacks = new(ReferenceEqualityComparer.Instance);
    private static readonly Lock s_lock = new();

    /// <summary>Alle Namen eines Symbols (normalisiert, durch Leerzeichen getrennt).</summary>
    private static string Haystack(SymbolDefinition symbol)
    {
        lock (s_lock)
        {
            if (s_haystacks.TryGetValue(symbol, out var cached)) return cached;
            var text = new StringBuilder(symbol.Id.Replace('-', ' ')).Append(' ').Append(symbol.Library);
            foreach (var culture in UiLanguage.SupportedCultures)
                text.Append(' ').Append(Name(symbol, culture)).Append(' ').Append(LibraryName(symbol.Library, culture));
            var haystack = Normalize(text.ToString());
            s_haystacks[symbol] = haystack;
            return haystack;
        }
    }

    /// <summary>Kleinbuchstaben ohne Akzente (ä → a, é → e), Satzzeichen als Leerzeichen.</summary>
    internal static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            result.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return result.ToString().Normalize(NormalizationForm.FormC);
    }
}
