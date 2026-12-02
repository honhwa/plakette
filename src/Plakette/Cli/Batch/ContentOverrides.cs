// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Cli.Batch;

/// <summary>
/// <c>--setzen</c>/<c>--set</c> (Kapitel 14 IC-601): setzt den Inhalt eines Objekts (Text, Textfeld, Bogentext, Barcode –
/// gefunden über Name, sonst Kennung) oder den Wert einer Konstanten nur für diesen Lauf. Die Datei wird nie
/// geändert – das Etikett ist schon geladen, gespeichert wird es von der Befehlszeile nicht.
/// </summary>
internal static class ContentOverrides
{
    /// <summary>Wendet die Angaben an; Unbekanntes kommt als Fehler nach <paramref name="problems"/>.</summary>
    public static void Apply(LabelDocument document, IReadOnlyList<KeyValuePair<string, string>> sets, List<string> problems)
    {
        if (sets.Count == 0) return;
        var items = ItemTree.All(document.PrimaryLabel).Select(l => l.Item).ToList();
        foreach (var (name, value) in sets)
        {
            var item = items.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? items.FirstOrDefault(i => string.Equals(i.Id, name, StringComparison.OrdinalIgnoreCase));
            switch (item)
            {
                case TextItemBase text:
                    text.Content = value;
                    continue;
                case BarcodeItem barcode:
                    barcode.Content = value;
                    continue;
                case not null:
                    problems.Add(string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_SetNoContent, item.Name.Length > 0 ? item.Name : item.Id));
                    continue;
            }
            if (document.Variables.FirstOrDefault(v => v is not null && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)) is ConstantVariable constant)
            {
                constant.Value = value;
                continue;
            }
            var names = items.Select(i => i.Name).Where(n => n.Length > 0)
                .Concat(document.Variables.OfType<ConstantVariable>().Select(v => v.Name)).ToList();
            problems.Add(names.Count == 0
                ? string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_SetUnknownNone, name)
                : string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Cli_SetUnknown, name, string.Join(CliStrings.Cli_ListSeparator, names)));
        }
    }
}
