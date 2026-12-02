// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>Verteilen im Designer.</summary>
internal enum DistributeMode
{
    /// <summary>Gleiche waagerechte Abstände.</summary>
    Horizontal,
    /// <summary>Gleiche senkrechte Abstände.</summary>
    Vertical,
}

/// <summary>
/// Ebenen und Anordnung (B2): Ebenen der Seite (E1: nur Entwurf, Druckbedingung, Farbe, Sperre), Z-Reihenfolge,
/// Gruppieren, Ausrichten an Objekten und am Etikett, Verteilen, Sperren, Sichtbar/Druckbar, Objekte im Baum verschieben
/// und die berechnete Lage relativ positionierter Objekte. Reihenfolge im Baum = Reihenfolge im ZPL.
/// </summary>
internal sealed partial class DesignerSession
{
    // Gewählte Ebene (Eigenschaften der Ebene), Ebene für neue Objekte, betretene Gruppe (Doppelklick)
    private string? _layerId;
    private string? _activeLayerId;
    private string? _enteredGroupId;

    // ================= Ebenen =================

    /// <summary>Die Ebenen der bearbeiteten Seite von unten nach oben (leer = eine Standardebene).</summary>
    public List<Layer> Layers => CurrentPage.Layers ??= [];

    /// <summary>Die Ebene mit der Kennung (ohne Groß-/Kleinschreibung), sonst null.</summary>
    public Layer? FindLayer(string? id) =>
        string.IsNullOrEmpty(id) ? null : Layers.FirstOrDefault(l => l is not null && string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Die Ebene, auf der ein Objekt liegt (Kinder von Gruppen: die der Gruppe); null = Standardebene ohne Eintrag.</summary>
    public Layer? LayerOf(LabelItem item)
    {
        var top = TopLevelOf(item);
        if (Layers.Count == 0) return null;
        return FindLayer(top.LayerId) ?? Layers[0];
    }

    /// <summary>Stelle der Ebene eines Objekts (unterste = 0).</summary>
    public int LayerIndexOf(LabelItem item) => LayerOf(item) is { } layer ? Layers.IndexOf(layer) : 0;

    /// <summary>Liegt das Objekt auf einer gesperrten Ebene (dann ist es im Designer nicht wählbar)?</summary>
    public bool IsOnLockedLayer(LabelItem item) => LayerOf(item) is { Locked: true };

    /// <summary>Liegt das Objekt auf einer sichtbaren, ungesperrten Ebene?</summary>
    public bool IsLayerShown(LabelItem item) => LayerOf(item) is not { Locked: true } and not { VisibleInDesigner: false };

    /// <summary>Die gewählte Ebene (Eigenschaften der Ebene rechts), sonst null.</summary>
    public Layer? SelectedLayer => FindLayer(_layerId);

    /// <summary>Die Ebene, auf die neue Objekte kommen (zuletzt gewählte Ebene), sonst null = unterste.</summary>
    public Layer? ActiveLayer => FindLayer(_activeLayerId);

    /// <summary>Kennung der Ebene für ein neues Objekt (null = unterste Ebene bzw. Standardebene).</summary>
    private string? InsertLayerId => ActiveLayer is { Locked: false } layer ? layer.Id : Layers.FirstOrDefault(l => !l.Locked)?.Id;

    /// <summary>Wählt eine Ebene (ihre Eigenschaften erscheinen, neue Objekte kommen auf sie); die Objektauswahl endet.</summary>
    public void SelectLayer(Layer? layer)
    {
        string? id = layer?.Id;
        if (id == _layerId && _selection.Count == 0) return;
        _layerId = id;
        if (id is not null) _activeLayerId = id;
        _selection.Clear();
        _variableIndex = -1;
        History.EndMerge();
        SelectionChanged?.Invoke();
    }

    /// <summary>Anzeigename einer Ebene: ihr Name, sonst „Ebene n“.</summary>
    public string LayerName(Layer layer)
    {
        if (!string.IsNullOrWhiteSpace(layer.Name)) return layer.Name;
        return string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_Layer_DefaultName, Math.Max(1, Layers.IndexOf(layer) + 1));
    }

    /// <summary>Freie Kennung „layer-n“ auf der Seite.</summary>
    private string NewLayerId()
    {
        for (int n = Layers.Count + 1; ; n++)
        {
            var id = "layer-" + n.ToString(CultureInfo.InvariantCulture);
            if (FindLayer(id) is null) return id;
        }
    }

    /// <summary>Freier Name „Ebene n“.</summary>
    private string NewLayerName()
    {
        var names = Layers.Select(LayerName).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        for (int n = 1; ; n++)
        {
            var name = string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_Layer_DefaultName, n);
            if (!names.Contains(name)) return name;
        }
    }

    /// <summary>
    /// Macht die Standardebene zu einem Eintrag (beim ersten eigenen Anlegen) und schreibt die Ebene in jedes Objekt der
    /// obersten Ebene, das keine hat – damit nach dem Umsortieren nichts die Ebene wechselt. Teil einer Änderung.
    /// </summary>
    private void PinLayers()
    {
        if (Layers.Count == 0)
            Layers.Add(new Layer { Id = NewLayerId(), Name = string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_Layer_DefaultName, 1) });
        var first = Layers[0].Id;
        foreach (var item in Items)
            if (item is not null && (string.IsNullOrEmpty(item.LayerId) || FindLayer(item.LayerId) is null)) item.LayerId = first;
    }

    /// <summary>Legt eine neue Ebene über der gewählten (bzw. ganz oben) an und wählt sie.</summary>
    public Layer AddLayer()
    {
        var layer = new Layer();
        Edit(_ =>
        {
            PinLayers();
            layer.Id = NewLayerId();
            layer.Name = NewLayerName();
            int at = SelectedLayer is { } selected ? Layers.IndexOf(selected) + 1 : Layers.Count;
            Layers.Insert(Math.Clamp(at, 0, Layers.Count), layer);
        }, description: string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_AddLayer, layer.Name));
        SelectLayer(layer);
        return layer;
    }

    /// <summary>
    /// Löscht eine Ebene; ihre Objekte kommen auf die Ebene darunter (bzw. darüber), nichts geht verloren. Die letzte
    /// Ebene lässt sich nicht löschen.
    /// </summary>
    public bool DeleteLayer(Layer layer)
    {
        if (Layers.Count <= 1 || !Layers.Contains(layer)) return false;
        bool changed = Edit(_ =>
        {
            PinLayers();
            int index = Layers.IndexOf(layer);
            var target = Layers[index > 0 ? index - 1 : 1];
            foreach (var item in Items)
                if (item is not null && string.Equals(item.LayerId, layer.Id, StringComparison.OrdinalIgnoreCase)) item.LayerId = target.Id;
            Layers.Remove(layer);
        }, description: string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_DeleteLayer, LayerName(layer)));
        if (_layerId == layer.Id) _layerId = null;
        if (_activeLayerId == layer.Id) _activeLayerId = null;
        SelectionChanged?.Invoke();
        return changed;
    }

    /// <summary>Benennt eine Ebene um.</summary>
    public bool RenameLayer(Layer layer, string name) =>
        Edit(_ => layer.Name = (name ?? "").Trim(), "layer-name:" + layer.Id, string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_RenameLayer, LayerName(layer)));

    /// <summary>Ändert eine Eigenschaft der Ebene als ein Schritt.</summary>
    public bool EditLayer(Layer layer, Action<Layer> change, string? mergeKey = null) =>
        Edit(_ => change(layer), mergeKey, string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_LayerProperty, LayerName(layer)));

    /// <summary>Kopiert eine Ebene samt ihren Objekten (neue Kennungen) direkt darüber und wählt sie.</summary>
    public Layer? DuplicateLayer(Layer layer)
    {
        if (!Layers.Contains(layer)) return null;
        Layer? copy = null;
        Edit(_ =>
        {
            PinLayers();
            copy = Core.Format.LabelFile.Deserialize(Core.Format.LabelFile.Serialize(new LabelDocument
            {
                Labels = [new LabelDefinition { Pages = [new LabelPage { Layers = [layer] }] }],
            })).PrimaryLabel.MainPage.Layers[0];
            copy.Id = NewLayerId();
            copy.Name = string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_Layer_CopyName, LayerName(layer));
            Layers.Insert(Layers.IndexOf(layer) + 1, copy);
            var taken = new List<string>();
            foreach (var item in Items.Where(i => i is not null && string.Equals(i.LayerId, layer.Id, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                var clone = item.Clone();
                clone.Name = "";
                clone.Name = NextName(clone, taken);
                taken.Add(clone.Name);
                clone.LayerId = copy.Id;
                Items.Add(clone);
            }
        }, description: string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_DuplicateLayer, LayerName(layer)));
        if (copy is not null) SelectLayer(copy);
        return copy;
    }

    /// <summary>Blendet alle anderen Ebenen im Designer aus (die Ebene selbst bleibt sichtbar).</summary>
    public bool HideOtherLayers(Layer layer) => Edit(_ =>
    {
        foreach (var other in Layers) other.VisibleInDesigner = ReferenceEquals(other, layer);
    }, description: ArrangeStrings.Arrange_History_HideOthers);

    /// <summary>Zeigt alle Ebenen im Designer.</summary>
    public bool ShowAllLayers() => Edit(_ =>
    {
        foreach (var layer in Layers) layer.VisibleInDesigner = true;
    }, description: ArrangeStrings.Arrange_History_ShowAll);

    /// <summary>Sperrt alle anderen Ebenen (die Ebene selbst wird entsperrt).</summary>
    public bool LockOtherLayers(Layer layer)
    {
        bool changed = Edit(_ =>
        {
            foreach (var other in Layers) other.Locked = !ReferenceEquals(other, layer);
        }, description: ArrangeStrings.Arrange_History_LockOthers);
        DropLockedFromSelection();
        return changed;
    }

    /// <summary>Entsperrt alle Ebenen.</summary>
    public bool UnlockAllLayers() => Edit(_ =>
    {
        foreach (var layer in Layers) layer.Locked = false;
    }, description: ArrangeStrings.Arrange_History_UnlockAll);

    /// <summary>Was auf gesperrten Ebenen liegt, fällt aus der Auswahl.</summary>
    private void DropLockedFromSelection()
    {
        if (_selection.RemoveAll(id => Find(id) is { } place && IsOnLockedLayer(place.Item)) > 0) SelectionChanged?.Invoke();
    }

    /// <summary>Schiebt eine Ebene eine Stelle nach oben (<paramref name="up"/>) bzw. nach unten.</summary>
    public bool MoveLayer(Layer layer, bool up)
    {
        int index = Layers.IndexOf(layer);
        int target = index + (up ? 1 : -1);
        if (index < 0 || target < 0 || target >= Layers.Count) return false;
        return Edit(_ =>
        {
            PinLayers();
            Layers.RemoveAt(index);
            Layers.Insert(target, layer);
        }, description: string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_MoveLayer, LayerName(layer)));
    }

    /// <summary>Legt die Ebene mit der darunter zusammen: ihre Objekte kommen oben auf die untere Ebene, die Ebene fällt weg.</summary>
    public bool MergeDown(Layer layer)
    {
        int index = Layers.IndexOf(layer);
        if (index <= 0) return false;
        var below = Layers[index - 1];
        bool changed = Edit(_ =>
        {
            PinLayers();
            // Die Objekte der oberen Ebene liegen danach über denen der unteren: ans Ende der Liste
            var moving = Items.Where(i => i is not null && string.Equals(i.LayerId, layer.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var item in moving)
            {
                Items.Remove(item);
                item.LayerId = below.Id;
                Items.Add(item);
            }
            Layers.Remove(layer);
        }, description: string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_MergeDown, LayerName(layer)));
        if (_layerId == layer.Id) _layerId = below.Id;
        if (_activeLayerId == layer.Id) _activeLayerId = below.Id;
        SelectionChanged?.Invoke();
        return changed;
    }

    /// <summary>Legt alle sichtbaren, ungesperrten Ebenen auf die unterste von ihnen zusammen (Reihenfolge bleibt).</summary>
    public bool MergeVisibleUnlocked()
    {
        var merging = Layers.Where(l => l.VisibleInDesigner && !l.Locked).ToList();
        if (merging.Count < 2) return false;
        var target = merging[0];
        var ids = merging.Select(l => l.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Edit(_ =>
        {
            PinLayers();
            // Zeichenreihenfolge erhalten: erst nach Ebene, dann nach Liste
            var moving = Items.Where(i => i is not null && ids.Contains(i.LayerId ?? "")).OrderBy(i => Layers.IndexOf(FindLayer(i.LayerId)!)).ToList();
            foreach (var item in moving) Items.Remove(item);
            foreach (var item in moving)
            {
                item.LayerId = target.Id;
                Items.Add(item);
            }
            Layers.RemoveAll(l => ids.Contains(l.Id) && !ReferenceEquals(l, target));
        }, description: ArrangeStrings.Arrange_History_MergeVisible);
    }

    /// <summary>Legt die gewählten Objekte (oberste Ebene der Seite) auf die Ebene <paramref name="layer"/> (oben auf ihr).</summary>
    public bool MoveSelectionToLayer(Layer layer)
    {
        if (!Layers.Contains(layer)) return false;
        var items = TopmostOfSelection().Select(TopLevelOf).Distinct().ToList();
        if (items.Count == 0) return false;
        bool changed = Edit(_ =>
        {
            PinLayers();
            foreach (var item in items)
            {
                Items.Remove(item);
                item.LayerId = layer.Id;
                Items.Add(item);
            }
        }, description: string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_MoveToLayer, LayerName(layer)));
        DropLockedFromSelection();
        return changed;
    }

    // ================= Sichtbar, druckbar, gesperrt =================

    /// <summary>Sperrt bzw. entsperrt die gewählten Objekte.</summary>
    public bool SetLocked(bool locked)
    {
        var items = TopmostOfSelection();
        if (items.Count == 0) return false;
        return Edit(_ =>
        {
            foreach (var item in items) item.Locked = locked;
        }, description: DescribeSelection(locked ? ArrangeStrings.Arrange_History_Lock : ArrangeStrings.Arrange_History_Unlock,
            locked ? ArrangeStrings.Arrange_History_LockMany : ArrangeStrings.Arrange_History_UnlockMany));
    }

    /// <summary>Sperrt alle gewählten, wenn eines frei ist, sonst entsperrt alle (Kontextmenü „Sperren/Entsperren“).</summary>
    public bool ToggleLocked() => SetLocked(TopmostOfSelection().Any(i => !i.Locked));

    /// <summary>Schaltet eine Eigenschaft eines Objekts im Objektbaum (Auge = sichtbar, Drucker = druckbar, Schloss = gesperrt).</summary>
    public bool SetItemFlag(LabelItem item, ItemFlag flag, bool value) => Edit(_ =>
    {
        switch (flag)
        {
            case ItemFlag.Visible: item.Visible = value; break;
            case ItemFlag.Printable: item.Printable = value; break;
            default: item.Locked = value; break;
        }
    }, description: Describe(flag switch
    {
        ItemFlag.Visible => value ? ArrangeStrings.Arrange_History_Show : ArrangeStrings.Arrange_History_Hide,
        ItemFlag.Printable => value ? ArrangeStrings.Arrange_History_Print : ArrangeStrings.Arrange_History_NoPrint,
        _ => value ? ArrangeStrings.Arrange_History_Lock : ArrangeStrings.Arrange_History_Unlock,
    }, item));

    /// <summary>Schaltet eine Eigenschaft einer Ebene im Objektbaum (Auge = im Designer sichtbar, Drucker = gedruckt, Schloss = gesperrt).</summary>
    public bool SetLayerFlag(Layer layer, ItemFlag flag, bool value)
    {
        bool changed = EditLayer(layer, l =>
        {
            switch (flag)
            {
                case ItemFlag.Visible: l.VisibleInDesigner = value; break;
                case ItemFlag.Printable: l.DesignOnly = !value; break;
                default: l.Locked = value; break;
            }
        });
        DropLockedFromSelection();
        return changed;
    }

    // ================= Z-Reihenfolge =================

    /// <summary>Gewählte Objekte einen Schritt nach vorn (<paramref name="forward"/>) bzw. nach hinten (in ihrer Ebene bzw. Gruppe).</summary>
    public bool MoveInOrder(bool forward) =>
        Reorder(list => DesignerGeometry.MoveInOrder(list, IsSelectedOrHolds, forward));

    /// <summary>Gewählte Objekte ganz nach vorn (in ihrer Ebene bzw. Gruppe), ihre Reihenfolge untereinander bleibt.</summary>
    public bool BringToFront() =>
        Reorder(list => [.. list.Where(i => !IsSelectedOrHolds(i)), .. list.Where(IsSelectedOrHolds)]);

    /// <summary>Gewählte Objekte ganz nach hinten (in ihrer Ebene bzw. Gruppe).</summary>
    public bool SendToBack() =>
        Reorder(list => [.. list.Where(IsSelectedOrHolds), .. list.Where(i => !IsSelectedOrHolds(i))]);

    private bool IsSelectedOrHolds(LabelItem item) => _selection.Contains(item.Id);

    /// <summary>
    /// Ordnet jede Liste mit gewählten Objekten neu: auf der Seite je Ebene (die Objekte anderer Ebenen bleiben an ihren
    /// Plätzen der Liste), in Gruppen die Kinder.
    /// </summary>
    private bool Reorder(Func<List<LabelItem>, List<LabelItem>> order)
    {
        if (_selection.Count == 0) return false;
        var containers = SelectedItems.Select(i => Find(i)!).Where(p => p is not null).Select(p => (p.Container, p.Parent)).Distinct().ToList();
        string description = DescribeSelection(ArrangeStrings.Arrange_History_Order, ArrangeStrings.Arrange_History_OrderMany);
        return Edit(_ =>
        {
            foreach (var (container, parent) in containers)
            {
                if (parent is not null || Layers.Count == 0)
                {
                    var next = order(container.Where(i => i is not null).ToList());
                    container.Clear();
                    container.AddRange(next);
                    continue;
                }
                // Seite mit Ebenen: je Ebene die Teilfolge umordnen und in dieselben Plätze zurückschreiben
                foreach (var group in container.Select((item, index) => (item, index)).Where(e => e.item is not null).GroupBy(e => LayerIndexOf(e.item)))
                {
                    var slots = group.Select(e => e.index).ToList();
                    var next = order(group.Select(e => e.item).ToList());
                    for (int i = 0; i < slots.Count; i++) container[slots[i]] = next[i];
                }
            }
        }, description: description);
    }

    /// <summary>
    /// Verschiebt ein Objekt im Objektbaum (Ziehen): in die Gruppe <paramref name="group"/> (null = auf die Seite, dann auf
    /// <paramref name="layer"/>) an die Stelle <paramref name="index"/> der Liste. Die Lage auf dem Etikett bleibt.
    /// </summary>
    public bool MoveItem(LabelItem item, GroupItem? group, Layer? layer, int index)
    {
        if (Find(item) is not { } place) return false;
        // Nicht in sich selbst oder eine eigene Untergruppe
        if (group is not null && (ReferenceEquals(group, item) || AncestorsOf(group).Any(g => ReferenceEquals(g, item)))) return false;
        var origin = ContainerOrigin(item);
        var target = group is null ? Items : (group.Items ??= []);
        bool changed = Edit(_ =>
        {
            if (group is null && layer is not null) PinLayers();
            int old = place.Container.IndexOf(item);
            place.Container.RemoveAt(old);
            if (ReferenceEquals(place.Container, target) && old < index) index--;
            // In der neuen Liste an der Stelle: Lage auf dem Etikett erhalten (anderer Ursprung)
            var newOrigin = group is null ? (0.0, 0.0) : GroupChildOrigin(group);
            DetachRelative(item, ReferenceEquals(place.Container, target));
            item.X = DesignerGeometry.Clean(item.X + origin.X - newOrigin.Item1);
            item.Y = DesignerGeometry.Clean(item.Y + origin.Y - newOrigin.Item2);
            item.LayerId = group is null ? (layer?.Id ?? (Layers.Count > 0 ? item.LayerId ?? Layers[0].Id : null)) : null;
            target.Insert(Math.Clamp(index, 0, target.Count), item);
            if (place.Parent is { } oldGroup && !ReferenceEquals(oldGroup, group)) FitGroupFrame(oldGroup);
            if (group is not null) FitGroupFrame(group);
        }, description: Describe(ArrangeStrings.Arrange_History_Order, item));
        return changed;
    }

    /// <summary>Ursprung der Kinder einer Gruppe auf der Seite (mm).</summary>
    private (double, double) GroupChildOrigin(GroupItem group)
    {
        var (ox, oy) = ContainerOrigin(group);
        var (ax, ay) = AnchorPositionMm(group);
        var (fx, fy) = ItemGeometry.AnchorFraction(group.Anchor);
        return (ox + ax - fx * group.WidthMm, oy + ay - fy * group.HeightMm);
    }

    /// <summary>
    /// Ein Objekt verlässt seinen Behälter: relative Bezüge über die Behältergrenze gibt es nicht (Spezifikation §3) – sie werden
    /// absolut an der berechneten Lage. Auch Objekte, die sich auf dieses beziehen und zurückbleiben.
    /// </summary>
    private void DetachRelative(LabelItem item, bool sameContainer)
    {
        if (sameContainer) return;
        var (ax, ay) = AnchorPositionMm(item);
        if (item.RelativeX is not null)
        {
            item.X = DesignerGeometry.Clean(ax);
            item.RelativeX = null;
        }
        if (item.RelativeY is not null)
        {
            item.Y = DesignerGeometry.Clean(ay);
            item.RelativeY = null;
        }
        foreach (var other in AllItems.ToList())
        {
            if (ReferenceEquals(other, item)) continue;
            var (ox, oy) = AnchorPositionMm(other);
            if (other.RelativeX is { Reference: PositionReference.Object } rx && string.Equals(rx.ObjectId, item.Id, StringComparison.OrdinalIgnoreCase))
            {
                other.X = DesignerGeometry.Clean(ox);
                other.RelativeX = null;
            }
            if (other.RelativeY is { Reference: PositionReference.Object } ry && string.Equals(ry.ObjectId, item.Id, StringComparison.OrdinalIgnoreCase))
            {
                other.Y = DesignerGeometry.Clean(oy);
                other.RelativeY = null;
            }
        }
    }

    // ================= Gruppieren =================

    /// <summary>Kann die Auswahl gruppiert werden (mindestens zwei Objekte im selben Behälter)?</summary>
    public bool CanGroup
    {
        get
        {
            var items = TopmostOfSelection();
            return items.Count >= 2 && items.Select(i => Find(i)?.Container).Distinct().Count() == 1;
        }
    }

    /// <summary>
    /// Gruppiert die gewählten Objekte: eine Gruppe mit dem Rahmen um alle (Spezifikation §3) an der Stelle des obersten, die
    /// Kinder in ihren Koordinaten. Relative Bezüge über die Gruppengrenze werden absolut. Die Gruppe wird gewählt.
    /// </summary>
    public GroupItem? GroupSelection()
    {
        if (!CanGroup) return null;
        var items = TopmostOfSelection();
        var place = Find(items[0])!;
        var container = place.Container;
        var bounds = RectMm.Union(items.Select(ModelBoundsOf));
        var origin = ContainerOrigin(items[0]);
        var group = new GroupItem();
        group.Name = NextName(group);
        var ids = items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        Edit(_ =>
        {
            // Bezüge über die Grenze (auch der Rand des Etiketts – in der Gruppe wäre es ihr Rahmen) werden absolut
            foreach (var item in items)
            {
                var (ax, ay) = AnchorPositionMm(item);
                if (item.RelativeX is { } rx && (rx.Reference == PositionReference.Label || !ids.Contains(rx.ObjectId ?? "")))
                {
                    item.X = DesignerGeometry.Clean(ax);
                    item.RelativeX = null;
                }
                if (item.RelativeY is { } ry && (ry.Reference == PositionReference.Label || !ids.Contains(ry.ObjectId ?? "")))
                {
                    item.Y = DesignerGeometry.Clean(ay);
                    item.RelativeY = null;
                }
            }
            foreach (var other in container.Where(i => i is not null && !ids.Contains(i.Id)))
            {
                var (ox, oy) = AnchorPositionMm(other);
                if (other.RelativeX is { Reference: PositionReference.Object } rx && ids.Contains(rx.ObjectId ?? ""))
                {
                    other.X = DesignerGeometry.Clean(ox);
                    other.RelativeX = null;
                }
                if (other.RelativeY is { Reference: PositionReference.Object } ry && ids.Contains(ry.ObjectId ?? ""))
                {
                    other.Y = DesignerGeometry.Clean(oy);
                    other.RelativeY = null;
                }
            }
            double gx = DesignerGeometry.Clean(bounds.X - origin.X), gy = DesignerGeometry.Clean(bounds.Y - origin.Y);
            group.X = gx;
            group.Y = gy;
            group.WidthMm = DesignerGeometry.Clean(Math.Max(bounds.Width, Core.Format.LabelValidator.MinSizeMm));
            group.HeightMm = DesignerGeometry.Clean(Math.Max(bounds.Height, Core.Format.LabelValidator.MinSizeMm));
            // Ebene: die des obersten Objekts (alle kommen auf sie)
            group.LayerId = place.Parent is null ? items.OrderBy(LayerIndexOf).Last().LayerId : null;
            int index = items.Max(i => container.IndexOf(i));
            container.Insert(index + 1, group);
            foreach (var item in items)
            {
                container.Remove(item);
                item.X = DesignerGeometry.Clean(item.X - gx);
                item.Y = DesignerGeometry.Clean(item.Y - gy);
                item.LayerId = null;
                group.Items.Add(item);
            }
        }, description: string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_Group, items.Count));
        Select([group.Id]);
        return group;
    }

    /// <summary>Sind Gruppen gewählt, die sich auflösen lassen?</summary>
    public bool CanUngroup => SelectedItems.OfType<GroupItem>().Any();

    /// <summary>
    /// Löst die gewählten Gruppen auf: die Kinder kommen an die Stelle der Gruppe (Lage auf dem Etikett bleibt), erben
    /// Ebene, Sichtbarkeit, Druckbarkeit, Sperre und Bedingung der Gruppe. Die Kinder werden gewählt.
    /// </summary>
    public bool UngroupSelection()
    {
        var groups = SelectedItems.OfType<GroupItem>().ToList();
        if (groups.Count == 0) return false;
        var children = new List<string>();
        bool changed = Edit(_ =>
        {
            foreach (var group in groups)
            {
                if (Find(group) is not { } place) continue;
                var (cx, cy) = GroupChildOrigin(group);
                var (ox, oy) = ContainerOrigin(group);
                // Bezug „Etikett“ meinte in der Gruppe ihren Rahmen: absolut an der berechneten Lage
                foreach (var child in group.Items.Where(c => c is not null))
                {
                    var (ax, ay) = AnchorPositionMm(child);
                    if (child.RelativeX is { Reference: PositionReference.Label })
                    {
                        child.X = DesignerGeometry.Clean(ax);
                        child.RelativeX = null;
                    }
                    if (child.RelativeY is { Reference: PositionReference.Label })
                    {
                        child.Y = DesignerGeometry.Clean(ay);
                        child.RelativeY = null;
                    }
                }
                DetachRelative(group, sameContainer: false);
                int index = place.Container.IndexOf(group);
                place.Container.RemoveAt(index);
                foreach (var child in group.Items.Where(c => c is not null))
                {
                    // Nur X/Y: ein Bezug auf ein Geschwister bleibt mit seinem Abstand gültig (beide wandern gleich)
                    child.X = DesignerGeometry.Clean(child.X + cx - ox);
                    child.Y = DesignerGeometry.Clean(child.Y + cy - oy);
                    child.LayerId = place.Parent is null ? group.LayerId : null;
                    child.Visible &= group.Visible;
                    child.Printable &= group.Printable;
                    child.Locked |= group.Locked;
                    child.Condition ??= group.Condition;
                    place.Container.Insert(index++, child);
                    children.Add(child.Id);
                }
            }
        }, description: groups.Count == 1
            ? Describe(ArrangeStrings.Arrange_History_Ungroup, groups[0])
            : string.Format(CultureInfo.CurrentCulture, ArrangeStrings.Arrange_History_UngroupMany, groups.Count));
        Select(children);
        return changed;
    }

    /// <summary>Setzt den Rahmen einer Gruppe auf das Rechteck ihrer Kinder (die Kinder bleiben auf dem Etikett, wo sie sind).</summary>
    private void FitGroupFrame(GroupItem group)
    {
        var children = (group.Items ?? []).Where(c => c is not null).ToList();
        if (children.Count == 0) return;
        var bounds = RectMm.Union(children.Select(ModelBoundsOf));
        var (cx, cy) = GroupChildOrigin(group);
        double dx = bounds.X - cx, dy = bounds.Y - cy;
        var (fx, fy) = ItemGeometry.AnchorFraction(group.Anchor);
        double width = Math.Max(bounds.Width, Core.Format.LabelValidator.MinSizeMm), height = Math.Max(bounds.Height, Core.Format.LabelValidator.MinSizeMm);
        foreach (var child in children)
        {
            child.X = DesignerGeometry.Clean(child.X - dx);
            child.Y = DesignerGeometry.Clean(child.Y - dy);
        }
        MoveBy(group, dx + fx * (width - group.WidthMm), dy + fy * (height - group.HeightMm));
        group.WidthMm = DesignerGeometry.Clean(width);
        group.HeightMm = DesignerGeometry.Clean(height);
    }

    // ================= Betretene Gruppe =================

    /// <summary>Die Gruppe, in der Klicks auf der Fläche die Kinder wählen (Doppelklick auf eine Gruppe); null = Seite.</summary>
    public GroupItem? EnteredGroup => Find(_enteredGroupId)?.Item as GroupItem;

    /// <summary>Betritt eine Gruppe (Klicks wählen ihre Kinder) bzw. verlässt sie (null).</summary>
    public void EnterGroup(GroupItem? group)
    {
        _enteredGroupId = group?.Id;
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// Das Objekt, das ein Klick auf <paramref name="hit"/> wählt: das oberste Objekt im aktuellen Behälter (Seite oder
    /// betretene Gruppe), in dem es liegt; mit <paramref name="deep"/> (Alt) das Objekt selbst.
    /// </summary>
    public LabelItem SelectableFor(LabelItem hit, bool deep)
    {
        if (deep) return hit;
        var entered = EnteredGroup;
        var chain = AncestorsOf(hit).Cast<LabelItem>().Append(hit).ToList();
        if (entered is not null)
        {
            int at = chain.FindIndex(i => ReferenceEquals(i, entered));
            if (at >= 0 && at + 1 < chain.Count) return chain[at + 1];
        }
        return chain[0];
    }

    // ================= Ausrichten und Verteilen =================

    /// <summary>
    /// Richtet die Auswahl aus: ein Objekt am Etikett, mehrere aneinander – Kanten an der äußersten Kante aller gewählten,
    /// Mitten an der Mitte des zuerst gewählten Objekts. Gesperrte Objekte bleiben stehen.
    /// </summary>
    public bool Align(AlignMode mode) => Align(mode, toLabel: false);

    /// <summary>Wie <see cref="Align(AlignMode)"/>; mit <paramref name="toLabel"/> (Strg+Klick) immer am Etikett.</summary>
    public bool Align(AlignMode mode, bool toLabel)
    {
        var selected = TopmostOfSelection();
        var items = MovableSelection;
        if (items.Count == 0) return false;
        var (width, height) = PageSizeMm;
        RectMm reference;
        if (toLabel || selected.Count == 1) reference = new RectMm(0, 0, width, height);
        else if (mode is AlignMode.CenterHorizontal or AlignMode.CenterVertical)
            reference = ModelBoundsOf(SelectedInOrder.FirstOrDefault(i => selected.Contains(i)) ?? selected[0]);
        else reference = RectMm.Union(selected.Select(ModelBoundsOf));
        // Im Modell rechnen (mm), nicht mit den auf Punkte gerundeten Layout-Rechtecken: ausgerichtet wird exakt
        var offsets = DesignerGeometry.Align(items.Select(ModelBoundsOf).ToList(), reference, mode);
        string pattern = mode switch
        {
            AlignMode.Left => ArrangeStrings.Arrange_History_AlignLeft,
            AlignMode.CenterHorizontal => ArrangeStrings.Arrange_History_AlignCenterH,
            AlignMode.Right => ArrangeStrings.Arrange_History_AlignRight,
            AlignMode.Top => ArrangeStrings.Arrange_History_AlignTop,
            AlignMode.CenterVertical => ArrangeStrings.Arrange_History_AlignCenterV,
            _ => ArrangeStrings.Arrange_History_AlignBottom,
        };
        return Edit(_ =>
        {
            for (int i = 0; i < items.Count; i++) MoveBy(items[i], offsets[i].Dx, offsets[i].Dy);
        }, description: pattern);
    }

    /// <summary>
    /// Verteilt die Auswahl mit gleichen Abständen: zwischen den äußersten Objekten (mindestens drei) bzw. mit
    /// <paramref name="toLabel"/> über das ganze Etikett (auch zu den Rändern gleich, ab einem Objekt).
    /// </summary>
    public bool Distribute(DistributeMode mode, bool toLabel)
    {
        var items = MovableSelection;
        if (items.Count < (toLabel ? 1 : 3)) return false;
        bool horizontal = mode == DistributeMode.Horizontal;
        var rects = items.Select(i => (Item: i, Rect: ModelBoundsOf(i))).OrderBy(e => horizontal ? e.Rect.X : e.Rect.Y).ToList();
        double Size(RectMm r) => horizontal ? r.Width : r.Height;
        double Start(RectMm r) => horizontal ? r.X : r.Y;
        double total = rects.Sum(e => Size(e.Rect));
        double from, gap;
        if (toLabel)
        {
            double length = horizontal ? PageSizeMm.Width : PageSizeMm.Height;
            gap = (length - total) / (rects.Count + 1);
            from = gap;
        }
        else
        {
            double first = Start(rects[0].Rect), last = rects.Max(e => Start(e.Rect) + Size(e.Rect));
            gap = (last - first - total) / (rects.Count - 1);
            from = first;
        }
        return Edit(_ =>
        {
            double at = from;
            foreach (var (item, rect) in rects)
            {
                double delta = at - Start(rect);
                if (horizontal) MoveBy(item, delta, 0);
                else MoveBy(item, 0, delta);
                at += Size(rect) + gap;
            }
        }, description: horizontal ? ArrangeStrings.Arrange_History_DistributeH : ArrangeStrings.Arrange_History_DistributeV);
    }

    // ================= Relative Position =================

    /// <summary>
    /// Schreibt die berechnete Lage relativ positionierter Objekte der bearbeiteten Seite in X/Y (Spezifikation §3: „der
    /// Designer schreibt dort die berechnete Lage hinein“). Teil jeder Änderung, ohne eigenen Schritt.
    /// </summary>
    private void SyncRelativePositions()
    {
        if (!AllItems.Any(i => i.RelativeX is not null || i.RelativeY is not null)) return;
        _analysis = null;
        var analysis = Analysis;
        foreach (var item in AllItems)
        {
            if (analysis.For(item) is not { } info) continue;
            if (item.RelativeX is not null) item.X = DesignerGeometry.Clean(info.AnchorMm.X);
            if (item.RelativeY is not null) item.Y = DesignerGeometry.Clean(info.AnchorMm.Y);
        }
    }

    /// <summary>
    /// Setzt bzw. löscht die relative Lage einer Achse und hält das Objekt dabei an seiner Stelle: der Abstand zum neuen
    /// Bezug ergibt sich aus der jetzigen Lage (Eigenschaften „Relative Position“).
    /// </summary>
    public bool SetRelative(LabelItem item, bool horizontal, PositionReference? reference, string? objectId, bool farEdge)
    {
        var (ax, ay) = AnchorPositionMm(item);
        double edge = 0;
        if (reference == PositionReference.Object && Find(objectId) is { } target && Find(item) is { } place && ReferenceEquals(target.Container, place.Container))
        {
            var r = ModelBoundsOf(target.Item);
            var (ox, oy) = ContainerOrigin(item);
            edge = horizontal ? (farEdge ? r.Right : r.X) - ox : (farEdge ? r.Bottom : r.Y) - oy;
        }
        else if (reference == PositionReference.Label)
        {
            var frame = Find(item)?.Parent is { } group ? (group.WidthMm, group.HeightMm) : PageSizeMm;
            edge = farEdge ? (horizontal ? frame.Item1 : frame.Item2) : 0;
        }
        return Edit(_ =>
        {
            if (horizontal)
            {
                item.X = DesignerGeometry.Clean(ax);
                item.RelativeX = reference is { } rx
                    ? new HorizontalPlacement { Reference = rx, ObjectId = rx == PositionReference.Object ? objectId : null, Edge = farEdge ? HorizontalEdge.Right : HorizontalEdge.Left, OffsetMm = DesignerGeometry.Clean(ax - edge) }
                    : null;
            }
            else
            {
                item.Y = DesignerGeometry.Clean(ay);
                item.RelativeY = reference is { } ry
                    ? new VerticalPlacement { Reference = ry, ObjectId = ry == PositionReference.Object ? objectId : null, Edge = farEdge ? VerticalEdge.Bottom : VerticalEdge.Top, OffsetMm = DesignerGeometry.Clean(ay - edge) }
                    : null;
            }
        }, description: Describe(ArrangeStrings.Arrange_History_Relative, item));
    }
}

/// <summary>Schalter eines Objekts bzw. einer Ebene im Objektbaum.</summary>
internal enum ItemFlag
{
    /// <summary>Auge: sichtbar (Ebene: im Designer sichtbar).</summary>
    Visible,
    /// <summary>Drucker: druckbar (Ebene: nicht „nur Entwurf“).</summary>
    Printable,
    /// <summary>Schloss: gesperrt.</summary>
    Locked,
}
