// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.UI.Designer;

namespace Plakette.UI.Pages;

// Datenquellen auf die Fläche ziehen (B8, UI-261, UI-731): auf ein Text- oder Barcode-Objekt = es verknüpfen, sonst ein
// neues Textobjekt mit der Datenquelle an der Stelle
public partial class DesignerPage
{
    /// <summary>Format der gezogenen Datenquelle (ihr Name).</summary>
    private static readonly DataFormat<string> s_sourceFormat = DataFormat.CreateInProcessFormat<string>("plakette-datasource");

    private string? _pressSource;
    private Point _pressSourcePoint;
    private PointerPressedEventArgs? _pressSourceEvent;

    /// <summary>Ziehen aus der Liste der Datenquellen auf die Fläche einrichten.</summary>
    private void SetUpDataDrag()
    {
        VariableList.AddHandler(PointerPressedEvent, OnSourcePressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        VariableList.AddHandler(PointerMovedEvent, OnSourceMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        VariableList.AddHandler(PointerReleasedEvent, (_, _) => _pressSource = null, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        DragDrop.SetAllowDrop(Canvas, true);
        Canvas.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (e.DataTransfer.Contains(s_sourceFormat)) e.DragEffects = DragDropEffects.Link | DragDropEffects.Copy;
        });
        Canvas.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(s_sourceFormat) is not { } name) return;
            e.Handled = true;
            DropSource(name, e.GetPosition(Canvas));
        });
    }

    private void OnSourcePressed(object? sender, PointerPressedEventArgs e)
    {
        _pressSource = null;
        if (!e.GetCurrentPoint(VariableList).Properties.IsLeftButtonPressed) return;
        var row = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        _pressSource = row?.Tag switch
        {
            Variable variable => variable.Name,
            DataFunction function => function.Name,
            _ => null,
        };
        _pressSourcePoint = e.GetPosition(VariableList);
        _pressSourceEvent = e;
    }

    private async void OnSourceMoved(object? sender, PointerEventArgs e)
    {
        if (_pressSource is not { } name || _pressSourceEvent is not { } press) return;
        var delta = e.GetPosition(VariableList) - _pressSourcePoint;
        if (Math.Abs(delta.X) < 6 && Math.Abs(delta.Y) < 6) return;
        _pressSource = null;
        _pressSourceEvent = null;
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(s_sourceFormat, name);
        item.SetText(Core.Data.Template.Placeholder(name));
        transfer.Add(item);
        await DragDrop.DoDragDropAsync(press, transfer, DragDropEffects.Link | DragDropEffects.Copy);
    }

    /// <summary>
    /// Eine Datenquelle wurde auf die Fläche gezogen: Liegt dort ein Text, Textfeld, Text auf Bogen oder Barcode (nicht
    /// gesperrt), wird sein Inhalt die Datenquelle („Datenquelle setzen“); sonst entsteht an der Stelle ein Textobjekt mit
    /// ihr als Inhalt (mit den Vorgaben neuer Texte). Ergebnis: das verknüpfte bzw. neue Objekt.
    /// </summary>
    internal LabelItem? DropSource(string name, Point canvasPoint)
    {
        string placeholder = Core.Data.Template.Placeholder(name);
        if (Canvas.LeafAt(canvasPoint) is { } target && !_session.IsLocked(target) && target is TextItemBase or BarcodeItem)
        {
            _session.Edit(_ =>
            {
                if (target is TextItemBase text) text.Content = placeholder;
                else ((BarcodeItem)target).Content = placeholder;
            }, description: _session.Describe(DataStrings.Data_Ui_SetSource, target));
            _session.Select([target.Id]);
            return target;
        }
        if ((_toolbox.Create(ItemKind.Text) ?? DesignerSession.Create(ItemKind.Text)) is not TextItem created) return null;
        created.Content = placeholder;
        var (x, y) = Canvas.ToMm(canvasPoint);
        return _session.InsertAt(created, x, y);
    }
}
