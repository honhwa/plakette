// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data;

/// <summary>Ein Stück eines Inhalts: fester Text oder Platzhalter für die Variable <see cref="Text"/>.</summary>
/// <param name="IsPlaceholder">true = Platzhalter <c>{Name}</c>, <see cref="Text"/> ist dann der Name.</param>
/// <param name="Text">Fester Text (Klammern schon aufgelöst) oder Variablenname.</param>
public readonly record struct TemplatePart(bool IsPlaceholder, string Text);

/// <summary>Fehler in einem Inhalt mit Platzhaltern.</summary>
public sealed class TemplateException(string message) : Exception(message);

/// <summary>
/// Inhalt mit Platzhaltern (Spezifikation §4.4): <c>{Name}</c> steht für den Wert einer Datenquelle (Variable, Funktion;
/// <c>{Datenbank.Feld}</c> für ein Datenbankfeld), <c>{{</c> und
/// <c>}}</c> für eine Klammer als Text. Fester Text kennt die Sonderzeichen-Syntax (<see cref="SpecialCharacters"/>):
/// <see cref="Render"/> macht aus <c>&lt;CR&gt;</c> einen Wagenrücklauf, <see cref="Parts"/> zeigen den Text, wie er im Etikett steht. Eine ungeschlossene oder einzelne schließende Klammer, ein leerer oder
/// ungültiger Name sind Fehler; <see cref="Parse"/> wirft deswegen nicht, sondern meldet sie in <see cref="Error"/>.
/// Namen werden ohne Groß-/Kleinschreibung verglichen.
/// </summary>
public sealed class Template
{
    private Template(string source, IReadOnlyList<TemplatePart> parts, string? error)
    {
        Source = source;
        Parts = parts;
        Error = error;
        var names = new List<string>();
        foreach (var part in parts)
            if (part.IsPlaceholder && !names.Contains(part.Text, StringComparer.OrdinalIgnoreCase)) names.Add(part.Text);
        ReferencedNames = names;
    }

    /// <summary>Der Inhalt, wie er im Etikett steht.</summary>
    public string Source { get; }

    /// <summary>Die Stücke in Reihenfolge; bei einem Fehler die bis dahin gelesenen.</summary>
    public IReadOnlyList<TemplatePart> Parts { get; }

    /// <summary>Syntaxfehler (in der Sprache der Oberfläche) oder null.</summary>
    public string? Error { get; }

    /// <summary>Kein Syntaxfehler.</summary>
    public bool IsValid => Error is null;

    /// <summary>Die verwendeten Variablennamen, jeder einmal (in der Schreibweise des ersten Vorkommens).</summary>
    public IReadOnlyList<string> ReferencedNames { get; }

    /// <summary>Hat der Inhalt Platzhalter?</summary>
    public bool HasPlaceholders => ReferencedNames.Count > 0;

    /// <summary>Zerlegt einen Inhalt. Wirft nicht; ein Syntaxfehler steht in <see cref="Error"/>.</summary>
    public static Template Parse(string? text)
    {
        text ??= "";
        var parts = new List<TemplatePart>();
        var literal = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{')
                {
                    literal.Append('{');
                    i += 2;
                    continue;
                }
                int close = text.IndexOf('}', i + 1);
                if (close < 0) return Fail(text, parts, literal, string.Format(CultureInfo.CurrentCulture, Strings.Core_Template_Unclosed, i + 1));
                var name = text[(i + 1)..close];
                if (name.Length == 0) return Fail(text, parts, literal, string.Format(CultureInfo.CurrentCulture, Strings.Core_Template_EmptyName, i + 1));
                if (!IsValidReference(name))
                    return Fail(text, parts, literal, string.Format(CultureInfo.CurrentCulture, Strings.Core_Template_InvalidName, name, i + 1));
                Flush(parts, literal);
                parts.Add(new TemplatePart(true, name));
                i = close + 1;
            }
            else if (c == '}')
            {
                if (i + 1 < text.Length && text[i + 1] == '}')
                {
                    literal.Append('}');
                    i += 2;
                    continue;
                }
                return Fail(text, parts, literal, string.Format(CultureInfo.CurrentCulture, Strings.Core_Template_StrayClose, i + 1));
            }
            else
            {
                literal.Append(c);
                i++;
            }
        }
        Flush(parts, literal);
        return new Template(text, parts, null);
    }

    /// <summary>
    /// Fehler gegenüber den vorhandenen Variablen: der Syntaxfehler, sonst der erste unbekannte Name, sonst null.
    /// </summary>
    public string? Validate(IEnumerable<string> knownNames)
    {
        if (Error is not null) return Error;
        var known = knownNames as ICollection<string> ?? knownNames.ToList();
        foreach (var name in ReferencedNames)
            if (!known.Contains(name, StringComparer.OrdinalIgnoreCase))
                return string.Format(CultureInfo.CurrentCulture, Strings.Core_Template_UnknownName, name);
        return null;
    }

    /// <summary>
    /// Setzt die Werte ein. <see cref="TemplateException"/> bei einem Syntaxfehler oder einem fehlenden Wert – es wird nie
    /// stillschweigend etwas anderes gedruckt.
    /// </summary>
    public string Render(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (Error is not null) throw new TemplateException(Error);
        var sb = new StringBuilder();
        foreach (var part in Parts)
        {
            if (!part.IsPlaceholder)
            {
                // Sonderzeichen-Syntax (<CR>, <FNC1>, <#hh>, <<) nur im festen Text, nie in eingesetzten Werten
                sb.Append(SpecialCharacters.Decode(part.Text));
                continue;
            }
            if (!TryGetValue(values, part.Text, out var value))
                throw new TemplateException(string.Format(CultureInfo.CurrentCulture, Strings.Core_Template_UnknownName, part.Text));
            sb.Append(value);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Taugt <paramref name="name"/> als Verweis in einem Platzhalter? Ein Name einer Datenquelle (Variable, Funktion) oder
    /// <c>Datenbank.Feld</c> – zwei Namen mit einem Punkt (Spezifikation 0.2 §4.5).
    /// </summary>
    public static bool IsValidReference(string? name)
    {
        if (name is null) return false;
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? Variable.IsValidName(name) : Variable.IsValidName(name[..dot]) && Variable.IsValidName(name[(dot + 1)..]);
    }

    /// <summary>Text so schreiben, dass er als fester Text gilt (Klammern verdoppelt).</summary>
    public static string Escape(string? literal) => (literal ?? "").Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    /// <summary>Platzhalter für eine Variable (zum Einfügen im Designer).</summary>
    public static string Placeholder(string name) => "{" + name + "}";

    private static bool TryGetValue(IReadOnlyDictionary<string, string> values, string name, out string value)
    {
        if (values.TryGetValue(name, out var exact))
        {
            value = exact;
            return true;
        }
        foreach (var (key, candidate) in values)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = candidate;
                return true;
            }
        }
        value = "";
        return false;
    }

    private static void Flush(List<TemplatePart> parts, StringBuilder literal)
    {
        if (literal.Length == 0) return;
        parts.Add(new TemplatePart(false, literal.ToString()));
        literal.Clear();
    }

    private static Template Fail(string text, List<TemplatePart> parts, StringBuilder literal, string error)
    {
        Flush(parts, literal);
        return new Template(text, parts, error);
    }
}
