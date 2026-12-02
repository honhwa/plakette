// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.CompilerServices;
using Plakette.Core.Resources;

namespace Plakette.Core.Model;

/// <summary>
/// Lesbare Namen für Objekte ohne Namen („Barcode 1“, „Text 3“) – damit Objektliste, Etikett-Prüfung, Druckseite und
/// Befehlszeile dieselben Namen nennen statt der Kennungen (UX-003).
/// </summary>
/// <remarks>
/// Zwei Wege: <see cref="AssignMissing(LabelDocument?)"/> schreibt die Namen ins Dokument (Importe, neue Etiketten);
/// <see cref="Register(LabelDocument?)"/> merkt sie nur im Speicher (geöffnete Dateien, Befehlszeile) – die Datei und ihr
/// Fingerabdruck (Freigabe, Änderungsprotokoll) bleiben dann unverändert. Die Nummer ist die Stelle unter den Objekten
/// derselben Art auf der Seite (Tiefensuche, Gruppe vor ihren Kindern); ist der Name schon vergeben, gilt die nächste freie
/// Nummer. Vorhandene Namen bleiben unverändert.
/// </remarks>
public static class ItemNames
{
    // Namen nur im Speicher, je Objekt (fällt mit dem Objekt weg)
    private static readonly ConditionalWeakTable<LabelItem, string> s_transient = [];

    /// <summary>Der Name des Objekts: sein eigener, sonst der gemerkte automatische; null = keiner.</summary>
    public static string? NameOf(LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!string.IsNullOrWhiteSpace(item.Name)) return item.Name;
        return s_transient.TryGetValue(item, out var name) ? name : null;
    }

    /// <summary>Gibt allen Objekten ohne Namen in allen Etiketten und Seiten einen Namen im Dokument; Zahl der benannten Objekte.</summary>
    public static int AssignMissing(LabelDocument? document) => ForPages(document, items => AssignMissing(items));

    /// <summary>Gibt allen Objekten ohne Namen in <paramref name="items"/> (samt Gruppen und Tabellenzellen) einen Namen im Dokument.</summary>
    public static int AssignMissing(IEnumerable<LabelItem?>? items) => Name(items, (item, name) => item.Name = name);

    /// <summary>
    /// Merkt für alle Objekte ohne Namen einen automatischen Namen nur im Speicher (das Dokument bleibt unverändert);
    /// schon gemerkte Namen bleiben. Zahl der neu benannten Objekte.
    /// </summary>
    public static int Register(LabelDocument? document) => ForPages(document, items => Register(items));

    /// <summary>Wie <see cref="Register(LabelDocument?)"/> für die Objekte einer Seite.</summary>
    public static int Register(IEnumerable<LabelItem?>? items) => Name(items, (item, name) => s_transient.AddOrUpdate(item, name));

    private static int ForPages(LabelDocument? document, Func<IEnumerable<LabelItem?>, int> action)
    {
        if (document is null) return 0;
        int count = 0;
        foreach (var label in document.Labels ?? [])
            foreach (var page in label?.Pages ?? [])
                if (page?.Items is { } items) count += action(items);
        return count;
    }

    private static int Name(IEnumerable<LabelItem?>? items, Action<LabelItem, string> set)
    {
        if (items is null || AllNamed(items, 0)) return 0;
        var all = ItemTree.Flatten(items).ToList();
        var taken = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var item in all)
            if (NameOf(item) is { } name) taken.Add(name);
        var position = new Dictionary<Type, int>();
        int count = 0;
        foreach (var item in all)
        {
            int number = position[item.GetType()] = position.GetValueOrDefault(item.GetType()) + 1;
            if (NameOf(item) is not null) continue;
            string type = ItemKinds.DisplayName(item);
            string name;
            while (!taken.Add(name = Format(type, number))) number++;
            set(item, name);
            count++;
        }
        return count;
    }

    /// <summary>Haben alle Objekte (samt Gruppen und Zellen) einen Namen? Schnell, ohne Listen (bei jeder Änderung im Designer).</summary>
    private static bool AllNamed(IEnumerable<LabelItem?> items, int depth)
    {
        foreach (var item in items)
        {
            if (item is null) continue;
            if (NameOf(item) is null) return false;
            switch (item)
            {
                case GroupItem group when depth < 64 && !AllNamed(group.Items ?? [], depth + 1): return false;
                case TableItem table when depth < 64:
                    foreach (var row in table.Rows ?? [])
                        foreach (var cell in row?.Cells ?? [])
                            if (cell?.Item is { } content && !AllNamed([content], depth + 1)) return false;
                    break;
            }
        }
        return true;
    }

    /// <summary>Der Name „Art n“ in der Sprache der Oberfläche.</summary>
    public static string Format(string type, int number) =>
        string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_ItemName, type, Math.Max(1, number));
}
