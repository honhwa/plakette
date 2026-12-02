// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Library;

/// <summary>Ergebnis eines Konsolenbefehls.</summary>
/// <param name="Changed">Das Etikett wurde geändert.</param>
/// <param name="Output">Antwort der Konsole (mehrzeilig möglich).</param>
/// <param name="Error">Der Befehl war falsch oder fand nichts.</param>
public sealed record ConsoleResult(bool Changed, string Output, bool Error = false);

/// <summary>
/// Versteckte Entwickler-Konsole (Kapitel 14 UI-933): Textbefehle, die das offene Etikett ändern – zum schnellen
/// Aufbauen von Testetiketten. Befehle deutsch und englisch: <c>hilfe</c>/<c>help</c>, <c>liste</c>/<c>list</c>,
/// <c>text</c>/<c>add text</c> (Inhalt), <c>barcode</c>/<c>add barcode</c> (Inhalt), <c>variable</c>/<c>add variable</c>
/// (Name, Standardwert), <c>inhalt</c>/<c>set</c> (Objekt, Inhalt), <c>entfernen</c>/<c>remove</c> (Objekt oder Variable).
/// Objekte werden über Name oder Kennung gefunden. Führt nie Code aus.
/// </summary>
public static class DocumentConsole
{
    /// <summary>Führt eine Zeile aus.</summary>
    public static ConsoleResult Execute(LabelDocument document, string line)
    {
        ArgumentNullException.ThrowIfNull(document);
        var text = (line ?? "").Trim();
        if (text.Length == 0) return new ConsoleResult(false, "");
        var (word, rest) = Split(text);
        var lower = word.ToLowerInvariant();
        if (lower is "add" or "neu")
        {
            var (what, value) = Split(rest);
            lower = what.ToLowerInvariant();
            rest = value;
        }
        return lower switch
        {
            "hilfe" or "help" or "?" => new ConsoleResult(false, LibraryStrings.Library_Console_Help),
            "liste" or "list" => new ConsoleResult(false, List(document)),
            "text" => AddText(document, rest),
            "barcode" => AddBarcode(document, rest),
            "variable" => AddVariable(document, rest),
            "inhalt" or "set" => SetContent(document, rest),
            "entfernen" or "remove" or "delete" => Remove(document, rest),
            _ => new ConsoleResult(false, Format(LibraryStrings.Library_Console_Unknown, word), Error: true),
        };
    }

    private static ConsoleResult AddText(LabelDocument document, string content)
    {
        if (content.Length == 0) return Missing();
        var item = new TextItem { Name = NextName(document, LibraryStrings.Library_Console_TextName), Content = content, X = 2, Y = NextY(document) };
        document.Items.Add(item);
        return new ConsoleResult(true, Format(LibraryStrings.Library_Console_Added, item.Name, item.Id));
    }

    private static ConsoleResult AddBarcode(LabelDocument document, string content)
    {
        if (content.Length == 0) return Missing();
        var item = new BarcodeItem { Name = NextName(document, LibraryStrings.Library_Console_BarcodeName), Content = content, X = 2, Y = NextY(document) };
        document.Items.Add(item);
        return new ConsoleResult(true, Format(LibraryStrings.Library_Console_Added, item.Name, item.Id));
    }

    private static ConsoleResult AddVariable(LabelDocument document, string rest)
    {
        var (name, value) = Split(rest);
        if (name.Length == 0) return Missing();
        if (!Variable.IsValidName(name)) return new ConsoleResult(false, Format(LibraryStrings.Library_Console_BadName, name), Error: true);
        var label = document.PrimaryLabel;
        if (label.Variables.Any(v => v is not null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
            || label.Functions.Any(f => f is not null && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
            || label.Databases.Any(d => d is not null && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
            return new ConsoleResult(false, Format(LibraryStrings.Library_Console_NameTaken, name), Error: true);
        label.Variables.Add(new PromptVariable { Name = name, DefaultValue = value });
        return new ConsoleResult(true, Format(LibraryStrings.Library_Console_VariableAdded, name));
    }

    private static ConsoleResult SetContent(LabelDocument document, string rest)
    {
        var (target, content) = Split(rest);
        if (target.Length == 0) return Missing();
        switch (Find(document, target))
        {
            case TextItem text:
                text.Content = content;
                return new ConsoleResult(true, Format(LibraryStrings.Library_Console_Set, text.Name));
            case BarcodeItem barcode:
                barcode.Content = content;
                return new ConsoleResult(true, Format(LibraryStrings.Library_Console_Set, barcode.Name));
            case null:
                return NotFound(target);
            default:
                return new ConsoleResult(false, Format(LibraryStrings.Library_Console_NoContent, target), Error: true);
        }
    }

    private static ConsoleResult Remove(LabelDocument document, string target)
    {
        if (target.Length == 0) return Missing();
        if (Find(document, target) is { } item)
        {
            foreach (var page in document.PrimaryLabel.Pages)
                if (page is not null && page.Items.Remove(item)) return new ConsoleResult(true, Format(LibraryStrings.Library_Console_Removed, item.Name));
        }
        var variables = document.PrimaryLabel.Variables;
        var variable = variables.FirstOrDefault(v => v is not null && string.Equals(v.Name, target, StringComparison.OrdinalIgnoreCase));
        if (variable is not null)
        {
            variables.Remove(variable);
            return new ConsoleResult(true, Format(LibraryStrings.Library_Console_Removed, variable.Name));
        }
        return NotFound(target);
    }

    private static string List(LabelDocument document)
    {
        var text = new StringBuilder();
        foreach (var location in ItemTree.All(document.PrimaryLabel))
        {
            var item = location.Item;
            string content = item switch { TextItem t => t.Content, BarcodeItem b => b.Content, _ => "" } ?? "";
            text.AppendLine(Format(LibraryStrings.Library_Console_ListItem, item.Id, ItemKinds.DisplayName(item), item.Name, content));
        }
        foreach (var variable in document.PrimaryLabel.Variables)
            if (variable is not null) text.AppendLine(Format(LibraryStrings.Library_Console_ListVariable, variable.Name));
        return text.Length == 0 ? LibraryStrings.Library_Console_Empty : text.ToString().TrimEnd();
    }

    private static LabelItem? Find(LabelDocument document, string target)
    {
        var all = ItemTree.All(document.PrimaryLabel).Select(l => l.Item).ToList();
        return all.FirstOrDefault(i => string.Equals(i.Id, target, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(i => string.Equals(i.Name, target, StringComparison.OrdinalIgnoreCase));
    }

    private static string NextName(LabelDocument document, string prefix)
    {
        var names = ItemTree.All(document.PrimaryLabel).Select(l => l.Item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int n = 1; ; n++)
        {
            var name = Format(LibraryStrings.Library_Console_NumberedName, prefix, n);
            if (!names.Contains(name)) return name;
        }
    }

    /// <summary>Neue Objekte untereinander, je 6 mm tiefer, innerhalb des Etiketts.</summary>
    private static double NextY(LabelDocument document)
    {
        double y = 2 + 6 * document.Items.Count;
        return y < document.Setup.HeightMm - 2 ? y : 2;
    }

    private static (string Word, string Remainder) Split(string text)
    {
        text = text.Trim();
        int space = text.IndexOfAny([' ', '\t']);
        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..].Trim());
    }

    private static ConsoleResult Missing() => new(false, LibraryStrings.Library_Console_Missing, Error: true);

    private static ConsoleResult NotFound(string target) => new(false, Format(LibraryStrings.Library_Console_NotFound, target), Error: true);

    private static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);
}
