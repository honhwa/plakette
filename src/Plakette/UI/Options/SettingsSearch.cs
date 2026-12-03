// SPDX-License-Identifier: MIT
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Plakette.Core.Resources;
using Plakette.Core.Settings.Policies;

namespace Plakette.UI.Options;

/// <summary>
/// Suche auf der Seite Einstellungen: filtert beim Tippen alle Karten aller Bereiche nach Titel, Beschreibung, Texten
/// der Steuerelemente, Bereich, Name der Einstellung (z. B. <c>OpenLastOnStart</c>) und Kurzname der Richtlinie (z. B.
/// <c>ai.allowPrint</c>), dazu Synonymen und – als Rückfall – den englischen Texten. Treffer werden hervorgehoben,
/// Bereiche ohne Treffer eingeklappt. Groß-/Kleinschreibung und Akzente zählen nicht, mehrere Wörter müssen alle passen.
/// </summary>
internal sealed class SettingsSearch
{
    /// <summary>Klasse einer Karte, die zur Suche passt (Rahmen in Akzentfarbe, siehe Theme/Controls.axaml).</summary>
    internal const string HitClass = "searchHit";

    private sealed record Item(Control Control, bool IsHeader, int Section, string Text);

    private readonly IReadOnlyList<Panel> _roots;
    private readonly IReadOnlyDictionary<Control, string> _keys;
    private readonly IReadOnlyCollection<Control> _chrome;
    private readonly IReadOnlyCollection<Control> _ignore;
    private List<Item>? _items;
    // Sichtbarkeit vor der Suche (wird beim Leeren wiederhergestellt)
    private Dictionary<Control, bool>? _before;

    /// <summary>
    /// Suche über die Inhalte von <paramref name="roots"/> (verschachtelte Behälter werden durchlaufen). <paramref name="keys"/>
    /// nennt Einstellungen für Steuerelemente ohne eigenen Namen (Tag); <paramref name="chrome"/> wird während der Suche
    /// ausgeblendet (Sprungmarken, Ablageort), <paramref name="ignore"/> bleibt, wie es ist (Suchfeld, Meldungen).
    /// </summary>
    public SettingsSearch(IReadOnlyList<Panel> roots, IReadOnlyDictionary<Control, string> keys, IReadOnlyCollection<Control> chrome,
        IReadOnlyCollection<Control> ignore)
    {
        _roots = roots;
        _keys = keys;
        _chrome = chrome;
        _ignore = ignore;
    }

    /// <summary>Die Karten, die zur letzten Suche passen (Tests).</summary>
    public IReadOnlyList<Control> Hits { get; private set; } = [];

    /// <summary>Filtert nach <paramref name="query"/>; leer zeigt wieder alles. Rückgabe: Zahl der Treffer (ohne Suche −1).</summary>
    public int Apply(string? query)
    {
        var terms = Terms(query);
        _items ??= Index();
        foreach (var item in _items) item.Control.Classes.Remove(HitClass);
        if (terms.Count == 0)
        {
            Restore();
            Hits = [];
            return -1;
        }
        _before ??= _items.Select(i => i.Control).Concat(_chrome).Distinct().ToDictionary(c => c, c => c.IsVisible);
        var groups = terms.Select(Expand).ToList();
        var hits = new List<Control>();
        var sectionsWithHits = new HashSet<int>();
        foreach (var item in _items.Where(i => !i.IsHeader))
        {
            bool match = _before[item.Control] && groups.All(group => group.Any(item.Text.Contains));
            item.Control.IsVisible = match;
            if (!match) continue;
            item.Control.Classes.Add(HitClass);
            hits.Add(item.Control);
            sectionsWithHits.Add(item.Section);
        }
        foreach (var item in _items.Where(i => i.IsHeader)) item.Control.IsVisible = _before[item.Control] && sectionsWithHits.Contains(item.Section);
        foreach (var chrome in _chrome) chrome.IsVisible = false;
        Hits = hits;
        return hits.Count;
    }

    private void Restore()
    {
        if (_before is null) return;
        foreach (var (control, visible) in _before) control.IsVisible = visible;
        _before = null;
    }

    // ================= Verzeichnis =================

    private List<Item> Index()
    {
        var items = new List<Item>();
        int section = 0;
        string sectionTitle = "";
        void Walk(Panel panel)
        {
            foreach (var child in panel.Children.ToList())
            {
                if (_chrome.Contains(child) || _ignore.Contains(child)) continue;
                if (SectionTitle(child) is { } title)
                {
                    section++;
                    sectionTitle = title;
                    items.Add(new Item(child, true, section, Normalize(title)));
                }
                else if (child is SettingCard || child.Classes.Contains("card")) items.Add(new Item(child, false, section, Haystack(child, sectionTitle)));
                else if (child is StackPanel nested && !child.Classes.Contains("card")) Walk(nested);
                // Hinweise unter einer Überschrift gehören zum Bereich: nur ohne Suche sichtbar
                else if (child is TextBlock) items.Add(new Item(child, false, section, ""));
            }
        }
        foreach (var root in _roots) Walk(root);
        return items;
    }

    /// <summary>Titel, wenn <paramref name="control"/> eine Überschrift ist (TextBlock „section“ oder Zeile mit Hilfeknopf); sonst null.</summary>
    private static string? SectionTitle(Control control) => control switch
    {
        TextBlock { Text: { } text } block when block.Classes.Contains("section") => text,
        StackPanel { Orientation: Avalonia.Layout.Orientation.Horizontal } row when row.Children.FirstOrDefault() is TextBlock { Text: { } text } first
            && first.Classes.Contains("section") => text,
        _ => null,
    };

    /// <summary>Alles, wonach eine Karte gefunden wird (normalisiert).</summary>
    private string Haystack(Control card, string section)
    {
        var texts = new List<string> { section };
        if (card is SettingCard setting)
        {
            texts.Add(setting.Header);
            if (setting.Description is { } description) texts.Add(description);
        }
        var keys = new List<string>();
        foreach (var control in card.GetLogicalDescendants().OfType<Control>().Prepend(card))
        {
            switch (control)
            {
                case TextBlock { Text: { } text }: texts.Add(text); break;
                case ContentControl { Content: string content }: texts.Add(content); break;
                case TextBox { PlaceholderText: { } placeholder }: texts.Add(placeholder); break;
            }
            if (control.Tag is string tag && tag.Length > 0 && char.IsUpper(tag[0])) keys.Add(tag);
            if (_keys.TryGetValue(control, out var key)) keys.Add(key);
        }
        foreach (var key in keys.Distinct())
        {
            texts.Add(key);
            texts.AddRange(SettingsLayers.Aliases.Where(a => a.Value == key).Select(a => a.Key));
        }
        // Rückfall: dieselben Texte auf Englisch
        texts.AddRange(texts.Select(English).OfType<string>().ToList());
        return Normalize(string.Join(" \u0001 ", texts));
    }

    // ================= Begriffe =================

    private static List<string> Terms(string? query) =>
        Normalize(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>Ein Suchwort mit seinen Synonymen (aus <see cref="OptionsStrings.Options_Search_Synonyms"/>, auch englisch).</summary>
    private static IReadOnlyList<string> Expand(string term)
    {
        var result = new List<string> { term };
        foreach (var group in SynonymGroups())
            // Kurze Anfänge (ein, zwei Zeichen) ziehen keine Synonyme nach sich, sonst passte fast alles
            if (term.Length >= 3 && group.Any(word => word.StartsWith(term, StringComparison.Ordinal) || (word.Length >= 3 && term.StartsWith(word, StringComparison.Ordinal))))
                result.AddRange(group);
        return result.Distinct().ToList();
    }

    // Je Sprache der Oberfläche einmal aufgebaut (die Tests wechseln die Sprache in einem Prozess)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<string[]>> Synonyms = new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, string>> EnglishByCulture = new(StringComparer.Ordinal);

    private static List<string[]> SynonymGroups() => Synonyms.GetOrAdd(CultureInfo.CurrentUICulture.Name, _ =>
    {
        var groups = new List<string[]>();
        foreach (var text in new[] { OptionsStrings.Options_Search_Synonyms, OptionsStrings.ResourceManager.GetString(nameof(OptionsStrings.Options_Search_Synonyms), CultureInfo.InvariantCulture) })
            foreach (var group in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var words = group.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Normalize).Where(w => w.Length > 0).ToArray();
                if (words.Length > 1) groups.Add(words);
            }
        return groups;
    });

    /// <summary>Kleinbuchstaben ohne Akzente, Leerraum zusammengefasst.</summary>
    internal static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsWhiteSpace(c) ? ' ' : c);
        }
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    // ================= Englischer Rückfall =================

    /// <summary>Der englische Text zu einem Text der Oberfläche; null, wenn die Oberfläche englisch ist oder er unbekannt ist.</summary>
    private static string? English(string text) => EnglishTexts().TryGetValue(text, out var english) && english != text ? english : null;

    private static Dictionary<string, string> EnglishTexts() => EnglishByCulture.GetOrAdd(CultureInfo.CurrentUICulture.Name, _ =>
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var culture = CultureInfo.CurrentUICulture;
        if (culture.TwoLetterISOLanguageName == "en") return map;
        foreach (var type in typeof(Strings).Assembly.GetTypes().Where(t => t.Namespace == typeof(Strings).Namespace))
        {
            if (type.GetProperty("ResourceManager", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) is not ResourceManager manager) continue;
            ResourceSet? set;
            try { set = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: true); }
            catch (MissingManifestResourceException) { continue; }
            if (set is null) continue;
            foreach (DictionaryEntry entry in set)
                if (entry.Key is string key && entry.Value is string value && manager.GetString(key, CultureInfo.InvariantCulture) is { } english)
                    map.TryAdd(value, english);
        }
        return map;
    });
}
