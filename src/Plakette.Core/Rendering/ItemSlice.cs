// SPDX-License-Identifier: MIT
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;

namespace Plakette.Core.Rendering;

/// <summary>
/// Ein Etikett mit nur einem Objekt der Hauptseite, für die Prüfung je Objekt (Druckseite, Befehlszeile): so meldet der
/// ZPL-Erzeuger den Fehler genau dieses Objekts, ohne beim ersten Fehler eines anderen abzubrechen.
/// </summary>
/// <remarks>
/// Alles, was das Objekt beim Druck braucht, bleibt erhalten: Einrichtung, Variablen, Funktionen und Datenbanken des
/// Etiketts, die Ebenen der Seite (nur Entwurf, Druckbedingung), die eingebetteten Dateien und der Ordner für relative
/// Bildpfade. Objekte, auf die das Objekt über eine relative Position verweist (auch über mehrere Stufen), kommen als nicht
/// druckbare Kopien mit – sie legen die Lage fest, erzeugen aber kein Feld und keinen Fehler.
/// </remarks>
public static class ItemSlice
{
    /// <summary>Das Etikett von <paramref name="document"/> (erstes Etikett, Hauptseite) mit dem Objekt <paramref name="item"/> allein.</summary>
    public static LabelDocument ForItem(LabelDocument document, LabelItem item)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(item);
        var label = document.PrimaryLabel;
        var main = label.MainPage;
        var items = new List<LabelItem>();
        foreach (var reference in References(main.Items ?? [], item))
        {
            var copy = LabelFile.CloneItem(reference);
            copy.Printable = false;
            items.Add(copy);
        }
        items.Add(item);
        var page = new LabelPage
        {
            Id = main.Id,
            Name = main.Name,
            Role = PageRole.Body,
            Side = PageSide.Front,
            HeightMm = main.HeightMm,
            VerticalAlignment = main.VerticalAlignment,
            Layers = main.Layers ?? [],
            Items = items,
        };
        var slice = new LabelDefinition
        {
            Id = label.Id,
            Name = label.Name,
            Setup = label.Setup,
            Variables = label.Variables,
            Functions = label.Functions,
            Databases = label.Databases,
            DatabaseLinks = label.DatabaseLinks,
            ScriptLanguage = label.ScriptLanguage,
            Pages = [page],
        };
        var result = new LabelDocument
        {
            Labels = [slice],
            Assets = document.Assets,
            SolutionVariables = document.SolutionVariables,
        };
        LabelImages.SetBaseDirectory(result, LabelImages.BaseDirectory(document));
        return result;
    }

    /// <summary>Die Objekte der Seite, auf die <paramref name="item"/> über relative Positionen verweist, in Seitenreihenfolge.</summary>
    private static List<LabelItem> References(List<LabelItem> pageItems, LabelItem item)
    {
        if (item.RelativeX?.ObjectId is null && item.RelativeY?.ObjectId is null) return [];
        var byId = new Dictionary<string, LabelItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in pageItems)
            if (candidate is not null && !string.IsNullOrEmpty(candidate.Id)) byId.TryAdd(candidate.Id, candidate);
        var found = new HashSet<LabelItem>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<LabelItem>();
        pending.Push(item);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var id in new[] { current.RelativeX?.ObjectId, current.RelativeY?.ObjectId })
            {
                if (id is null || !byId.TryGetValue(id, out var target) || ReferenceEquals(target, item)) continue;
                if (found.Add(target)) pending.Push(target);
            }
        }
        return [.. pageItems.Where(found.Contains)];
    }
}
