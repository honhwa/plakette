// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.UI.Designer;

namespace Plakette.UI.Pages;

/// <summary>Befehle für Ebenen und Anordnung (B2): Ausrichten, Verteilen, Reihenfolge, Gruppieren, Sperren, Ebenen-Menüs.</summary>
public partial class DesignerPage
{
    // Zuletzt gesehene Zusatztasten (Strg+Klick auf Ausrichten/Verteilen = am Etikett)
    private KeyModifiers _modifiers;

    private static KeyModifiers PrimaryKey => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Wurde der letzte Klick mit Strg (macOS: Befehlstaste) gemacht?</summary>
    internal bool CtrlClick => (_modifiers & PrimaryKey) != 0;

    private void InitializeArrange()
    {
        AddHandler(PointerPressedEvent, (_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, (_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
        FillAlignMenu(AlignMenu.Items);
        FillArrangeMenu(ArrangeMenu.Items);
        ArrangeMenu.Opening += (_, _) =>
        {
            ArrangeMenu.Items.Clear();
            FillArrangeMenu(ArrangeMenu.Items);
        };
        var treeMenu = new ContextMenu();
        treeMenu.Opening += (_, _) => FillTreeMenu(treeMenu.Items);
        ObjectList.ContextMenu = treeMenu;
    }

    /// <summary>Kontextmenü des Objektbaums: Ebenenbefehle auf einer Ebene, sonst die Objektbefehle (Tests: direkt).</summary>
    internal void FillTreeMenu(ItemCollection items)
    {
        items.Clear();
        if (_session.SelectedLayer is { } layer && _session.Selection.Count == 0) FillLayerMenu(items, layer);
        else if (_session.Selection.Count > 0) FillObjectMenu(items);
        else
        {
            items.Add(Entry(ArrangeStrings.Arrange_Command_NewLayer, () => _session.AddLayer()));
            if (_session.Layers.Count > 0) FillLayerMenu(items, null);
        }
    }

    private static MenuItem Entry(string header, Action action, bool enabled = true, string? gesture = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        if (gesture is not null) item.InputGesture = KeyGesture.Parse(gesture);
        item.Click += (_, _) => action();
        return item;
    }

    private static string Primary(string key) => (OperatingSystem.IsMacOS() ? "Cmd+" : "Ctrl+") + key;

    /// <summary>Ausrichten und Verteilen; Strg+Klick richtet am Etikett aus (UI-123/UI-124), dazu eigene Einträge „am Etikett“.</summary>
    private void FillAlignMenu(ItemCollection items)
    {
        foreach (var (header, mode) in AlignModes)
            items.Add(Entry(header, () => _session.Align(mode, CtrlClick)));
        items.Add(new Separator());
        items.Add(Entry(ArrangeStrings.Arrange_Command_DistributeH, () => _session.Distribute(DistributeMode.Horizontal, CtrlClick)));
        items.Add(Entry(ArrangeStrings.Arrange_Command_DistributeV, () => _session.Distribute(DistributeMode.Vertical, CtrlClick)));
        items.Add(new Separator());
        var toLabel = new MenuItem { Header = ArrangeStrings.Arrange_Command_ToLabel };
        foreach (var (header, mode) in AlignModes) toLabel.Items.Add(Entry(header, () => _session.Align(mode, toLabel: true)));
        toLabel.Items.Add(new Separator());
        toLabel.Items.Add(Entry(ArrangeStrings.Arrange_Command_DistributeH, () => _session.Distribute(DistributeMode.Horizontal, toLabel: true)));
        toLabel.Items.Add(Entry(ArrangeStrings.Arrange_Command_DistributeV, () => _session.Distribute(DistributeMode.Vertical, toLabel: true)));
        items.Add(toLabel);
    }

    private static (string Header, AlignMode Mode)[] AlignModes =>
    [
        (DesignerStrings.Designer_Align_Left, AlignMode.Left), (DesignerStrings.Designer_Align_CenterH, AlignMode.CenterHorizontal),
        (DesignerStrings.Designer_Align_Right, AlignMode.Right), (DesignerStrings.Designer_Align_Top, AlignMode.Top),
        (DesignerStrings.Designer_Align_CenterV, AlignMode.CenterVertical), (DesignerStrings.Designer_Align_Bottom, AlignMode.Bottom),
    ];

    /// <summary>Reihenfolge, Sperren und Ebene (Befehlsleiste „Anordnen“ und Kontextmenü).</summary>
    private void FillArrangeMenu(ItemCollection items)
    {
        bool any = _session.Selection.Count > 0;
        items.Add(Entry(ArrangeStrings.Arrange_Command_Front, () => _session.BringToFront(), any, Primary("PageUp")));
        items.Add(Entry(DesignerStrings.Designer_Command_Forward, () => _session.MoveInOrder(true), any, "PageUp"));
        items.Add(Entry(DesignerStrings.Designer_Command_Backward, () => _session.MoveInOrder(false), any, "PageDown"));
        items.Add(Entry(ArrangeStrings.Arrange_Command_Back, () => _session.SendToBack(), any, Primary("PageDown")));
        items.Add(new Separator());
        bool locked = _session.TopmostOfSelection().Any() && _session.TopmostOfSelection().All(i => i.Locked);
        items.Add(Entry(locked ? ArrangeStrings.Arrange_Command_Unlock : ArrangeStrings.Arrange_Command_Lock, () => _session.ToggleLocked(), any, Primary("L")));
        if (_session.Layers.Count > 0 && any)
        {
            var move = new MenuItem { Header = ArrangeStrings.Arrange_Command_MoveToLayer };
            foreach (var layer in Enumerable.Reverse(_session.Layers))
                move.Items.Add(Entry(_session.LayerName(layer), () => _session.MoveSelectionToLayer(layer), !layer.Locked));
            items.Add(move);
        }
    }

    /// <summary>Kontextmenü eines Objekts bzw. der Mehrfachauswahl (Fläche und Baum).</summary>
    private void FillObjectMenu(ItemCollection items)
    {
        bool any = _session.Selection.Count > 0;
        bool movable = _session.MovableSelection.Count > 0;
        bool multiple = _session.TopmostOfSelection().Count > 1;
        items.Add(Entry(CanvasStrings.Canvas_Command_Properties, () => ShowProperties(), any, "F4"));
        items.Add(new Separator());
        items.Add(Entry(CanvasStrings.Canvas_Command_Cut, () => Ui.Run(_state, CutAsync, CanvasStrings.Canvas_Command_Cut), any, Primary("X")));
        items.Add(Entry(CanvasStrings.Canvas_Command_Copy, () => Ui.Run(_state, CopyAsync, CanvasStrings.Canvas_Command_Copy), any, Primary("C")));
        items.Add(Entry(CanvasStrings.Canvas_Command_Paste, () => Ui.Run(_state, () => PasteAsync(Canvas.ContextPointMm), CanvasStrings.Canvas_Command_Paste), true, Primary("V")));
        items.Add(Entry(DesignerStrings.Designer_Command_Duplicate, () => _session.DuplicateSelection(), any, Primary("D")));
        items.Add(Entry(DesignerStrings.Designer_Command_Delete, () => _session.DeleteSelection(), any, "Delete"));
        items.Add(new Separator());
        var arrange = new MenuItem { Header = ArrangeStrings.Arrange_Command_Arrange };
        FillArrangeMenu(arrange.Items);
        foreach (var entry in arrange.Items.OfType<MenuItem>().Where(m => m.Header is string h && (h == ArrangeStrings.Arrange_Command_Lock || h == ArrangeStrings.Arrange_Command_Unlock || h == ArrangeStrings.Arrange_Command_MoveToLayer)).ToList())
            arrange.Items.Remove(entry);
        while (arrange.Items.LastOrDefault() is Separator) arrange.Items.RemoveAt(arrange.Items.Count - 1);
        items.Add(arrange);
        bool locked = _session.TopmostOfSelection().Any() && _session.TopmostOfSelection().All(i => i.Locked);
        items.Add(Entry(locked ? ArrangeStrings.Arrange_Command_Unlock : ArrangeStrings.Arrange_Command_Lock, () => _session.ToggleLocked(), any, Primary("L")));
        if (multiple || movable)
        {
            var align = new MenuItem { Header = DesignerStrings.Designer_Command_Align, IsEnabled = movable };
            FillAlignMenu(align.Items);
            items.Add(align);
        }
        if (_session.CanGroup) items.Add(Entry(ArrangeStrings.Arrange_Command_Group, () => _session.GroupSelection(), true, Primary("G")));
        if (_session.CanUngroup) items.Add(Entry(ArrangeStrings.Arrange_Command_Ungroup, () => _session.UngroupSelection(), true, Primary("Shift+G")));
        if (_session.Layers.Count > 0)
        {
            var move = new MenuItem { Header = ArrangeStrings.Arrange_Command_MoveToLayer };
            foreach (var layer in Enumerable.Reverse(_session.Layers))
                move.Items.Add(Entry(_session.LayerName(layer), () => _session.MoveSelectionToLayer(layer), !layer.Locked));
            items.Add(move);
        }
        items.Add(Entry(DesignerStrings.Designer_Command_Rotate, () => _session.RotateSelection(), movable, Primary("R")));
        if (_session.SingleItem is { } single)
        {
            items.Add(new Separator());
            items.Add(Entry(DesignerStrings.Designer_Command_Rename, StartRename));
            if (DesignerSession.CanEditInline(single)) items.Add(Entry(CanvasStrings.Canvas_Command_EditText, StartInlineEdit, !_session.IsLocked(single), "F2"));
            items.Add(Entry(CanvasStrings.Canvas_Command_CopyFormat, () => _session.PickFormat(), true, Primary("Shift+C")));
        }
        if (_state.View.Format is not null)
            items.Add(Entry(CanvasStrings.Canvas_Command_ApplyFormat, () => _session.ApplyFormat(), movable, Primary("Shift+V")));
    }

    /// <summary>Kontextmenü einer Ebene (UI-617 … UI-630); ohne Ebene nur die Befehle für alle.</summary>
    private void FillLayerMenu(ItemCollection items, Layer? layer)
    {
        if (layer is not null)
        {
            items.Add(Entry(ArrangeStrings.Arrange_Command_NewLayer, () => _session.AddLayer()));
            items.Add(Entry(CanvasStrings.Canvas_Command_Copy, () => Ui.Run(_state, () => CopyLayerAsync(layer), CanvasStrings.Canvas_Command_Copy)));
            items.Add(Entry(CanvasStrings.Canvas_Command_Paste, () => Ui.Run(_state, () => PasteAsync(null), CanvasStrings.Canvas_Command_Paste)));
            items.Add(Entry(ArrangeStrings.Arrange_Command_DuplicateLayer, () => _session.DuplicateLayer(layer)));
            items.Add(Entry(DesignerStrings.Designer_Command_Rename, StartRename, true, "F2"));
            items.Add(new Separator());
            items.Add(Entry(ArrangeStrings.Arrange_Command_HideOthers, () => _session.HideOtherLayers(layer)));
        }
        items.Add(Entry(ArrangeStrings.Arrange_Command_ShowAll, () => _session.ShowAllLayers()));
        if (layer is not null) items.Add(Entry(ArrangeStrings.Arrange_Command_LockOthers, () => _session.LockOtherLayers(layer)));
        items.Add(Entry(ArrangeStrings.Arrange_Command_UnlockAll, () => _session.UnlockAllLayers()));
        if (layer is not null)
        {
            int index = _session.Layers.IndexOf(layer);
            items.Add(new Separator());
            items.Add(Entry(ArrangeStrings.Arrange_Command_LayerUp, () => _session.MoveLayer(layer, up: true), index < _session.Layers.Count - 1));
            items.Add(Entry(ArrangeStrings.Arrange_Command_LayerDown, () => _session.MoveLayer(layer, up: false), index > 0));
            items.Add(Entry(ArrangeStrings.Arrange_Command_MergeDown, () => _session.MergeDown(layer), index > 0));
        }
        items.Add(Entry(ArrangeStrings.Arrange_Command_MergeVisible, () => _session.MergeVisibleUnlocked(),
            _session.Layers.Count(l => l.VisibleInDesigner && !l.Locked) > 1));
        if (layer is not null)
        {
            items.Add(Entry(ArrangeStrings.Arrange_Command_DeleteLayer, () => _session.DeleteLayer(layer), _session.Layers.Count > 1));
            items.Add(new Separator());
            items.Add(Entry(CanvasStrings.Canvas_Command_Properties, () => ShowProperties()));
        }
    }

    private void Group_Click(object? sender, RoutedEventArgs e) => _session.GroupSelection();
    private void Ungroup_Click(object? sender, RoutedEventArgs e) => _session.UngroupSelection();
    private void Forward_Click(object? sender, RoutedEventArgs e) => _session.MoveInOrder(forward: true);
    private void Backward_Click(object? sender, RoutedEventArgs e) => _session.MoveInOrder(forward: false);
    private void AddLayer_Click(object? sender, RoutedEventArgs e) => _session.AddLayer();
}
