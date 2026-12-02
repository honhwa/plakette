// SPDX-License-Identifier: MIT
namespace Plakette.Core.Model;

/// <summary>Ein Objekt mit dem Ort, an dem es im Dokument liegt.</summary>
/// <param name="Item">Das Objekt.</param>
/// <param name="Label">Das Etikett.</param>
/// <param name="Page">Die Seite.</param>
/// <param name="Parent">Gruppe oder Tabelle, in der es liegt; null = direkt auf der Seite.</param>
/// <param name="Depth">0 = direkt auf der Seite, 1 = in einer Gruppe bzw. Tabelle usw.</param>
public sealed record ItemLocation(LabelItem Item, LabelDefinition Label, LabelPage Page, LabelItem? Parent, int Depth);

/// <summary>
/// Durchlaufen der Objekte in fester Reihenfolge (Etiketten, Seiten, Objekte in Listenreihenfolge, Kinder direkt nach
/// ihrer Gruppe bzw. Tabelle). Leere Einträge (null) werden übergangen.
/// </summary>
public static class ItemTree
{
    /// <summary>Die direkten Kinder: die Objekte einer Gruppe bzw. die Zellinhalte einer Tabelle; sonst keine.</summary>
    public static IEnumerable<LabelItem> Children(LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        switch (item)
        {
            case GroupItem group:
                foreach (var child in group.Items ?? [])
                    if (child is not null) yield return child;
                break;
            case TableItem table:
                foreach (var row in table.Rows ?? [])
                    foreach (var cell in row?.Cells ?? [])
                        if (cell?.Item is { } content) yield return content;
                break;
        }
    }

    /// <summary>Das Objekt und alle Nachkommen (Tiefensuche, Eltern zuerst).</summary>
    public static IEnumerable<LabelItem> SelfAndDescendants(LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        yield return item;
        foreach (var child in Children(item))
            foreach (var nested in SelfAndDescendants(child))
                yield return nested;
    }

    /// <summary>Alle Objekte einer Liste samt Nachkommen.</summary>
    public static IEnumerable<LabelItem> Flatten(IEnumerable<LabelItem?>? items)
    {
        foreach (var item in items ?? [])
        {
            if (item is null) continue;
            foreach (var nested in SelfAndDescendants(item)) yield return nested;
        }
    }

    /// <summary>Alle Objekte eines Etiketts (alle Seiten, samt Nachkommen) mit ihrem Ort.</summary>
    public static IEnumerable<ItemLocation> All(LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(label);
        foreach (var page in label.Pages ?? [])
        {
            if (page is null) continue;
            foreach (var item in page.Items ?? [])
            {
                if (item is null) continue;
                foreach (var location in Walk(item, label, page, null, 0)) yield return location;
            }
        }
    }

    /// <summary>Alle Objekte aller Etiketten der Datei mit ihrem Ort.</summary>
    public static IEnumerable<ItemLocation> All(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var label in document.Labels ?? [])
        {
            if (label is null) continue;
            foreach (var location in All(label)) yield return location;
        }
    }

    /// <summary>Das Objekt mit der Kennung im Etikett (ohne Groß-/Kleinschreibung); null, wenn es keins gibt.</summary>
    public static ItemLocation? Find(LabelDefinition label, string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return All(label).FirstOrDefault(l => string.Equals(l.Item.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<ItemLocation> Walk(LabelItem item, LabelDefinition label, LabelPage page, LabelItem? parent, int depth)
    {
        yield return new ItemLocation(item, label, page, parent, depth);
        foreach (var child in Children(item))
            foreach (var nested in Walk(child, label, page, item, depth + 1))
                yield return nested;
    }
}
