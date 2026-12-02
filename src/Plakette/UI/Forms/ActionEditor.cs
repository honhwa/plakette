// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>
/// Der Aktions-Editor (Kapitel 14 UI-934, UI-935, FO-211 … FO-225): Befehlsleiste (Hinzufügen nach Bereich, Löschen, nach
/// oben/unten, einrücken/ausrücken, Kopieren/Ausschneiden/Einfügen im eigenen Format, aktivieren), Baum der Aktionen mit
/// Inhaltsansicht und die Einstellungen der gewählten Aktion (Name, Beschreibung, Bedingung, Fehlerbehandlung, Parameter).
/// Feste Zweige („Versuchen“) lassen sich weder löschen noch verschieben; druckbezogene Aktionen gibt es nur in „Etikett öffnen“.
/// </summary>
internal sealed class ActionEditor : UserControl
{
    private readonly TreeView _tree = new() { MinHeight = 160 };
    private readonly FormPropertyEditor _parameters = new();
    private readonly StackPanel _common = new() { Spacing = 6 };
    private readonly Button _add = FormUi.Tool("", FormStrings.Form_Ui_AddAction);
    private readonly Func<List<FormAction>> _root;
    private readonly bool _inForm;
    private readonly Func<FormEditorContext> _context;
    private readonly Action<string> _edited;
    private readonly Func<IEnumerable<string>> _takenIds;
    private readonly Func<IClipboardText?> _clipboard;

    /// <summary>Ein Editor für eine Aktionsliste.</summary>
    /// <param name="root">Die Liste (Ereignis eines Formulars bzw. „Variable geändert“).</param>
    /// <param name="inForm">Im Formular (Formularaktionen erlaubt, FO-225).</param>
    /// <param name="context">Auswahl der Editoren.</param>
    /// <param name="edited">Nach jeder Änderung (vorher: Text für Rückgängig).</param>
    /// <param name="takenIds">Vergebene Kennungen von Aktionen.</param>
    /// <param name="clipboard">Die Zwischenablage (Text).</param>
    public ActionEditor(Func<List<FormAction>> root, bool inForm, Func<FormEditorContext> context, Action<string> edited, Func<IEnumerable<string>> takenIds,
        Func<IClipboardText?> clipboard)
    {
        _root = root;
        _inForm = inForm;
        _context = context;
        _edited = edited;
        _takenIds = takenIds;
        _clipboard = clipboard;
        AutomationProperties.SetName(_tree, FormStrings.Form_Ui_Actions);
        _tree.SelectionChanged += (_, _) => ShowSelected();
        _tree.KeyDown += (_, e) =>
        {
            var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (e.Key == Key.Delete) { Delete(); e.Handled = true; }
            else if (e.KeyModifiers == primary && e.Key == Key.C) { _ = CopyAsync(cut: false); e.Handled = true; }
            else if (e.KeyModifiers == primary && e.Key == Key.X) { _ = CopyAsync(cut: true); e.Handled = true; }
            else if (e.KeyModifiers == primary && e.Key == Key.V) { _ = PasteAsync(); e.Handled = true; }
        };
        var bar = new WrapPanel();
        bar.Children.Add(_add);
        foreach (var (glyph, name, action) in new (string, string, Action)[]
        {
            ("", FormStrings.Form_Ui_DeleteAction, Delete),
            ("", FormStrings.Form_Ui_MoveUp, () => Move(-1)),
            ("", FormStrings.Form_Ui_MoveDown, () => Move(1)),
            ("", FormStrings.Form_Ui_Indent, Indent),
            ("", FormStrings.Form_Ui_Outdent, Outdent),
            ("", FormStrings.Form_Ui_Copy, () => _ = CopyAsync(cut: false)),
            ("", FormStrings.Form_Ui_Cut, () => _ = CopyAsync(cut: true)),
            ("", FormStrings.Form_Ui_Paste, () => _ = PasteAsync()),
            ("", FormStrings.Form_Ui_ToggleEnabled, ToggleEnabled),
        })
        {
            var button = FormUi.Tool(glyph, name);
            button.Click += (_, _) => action();
            bar.Children.Add(button);
        }
        BuildAddMenu();
        var details = new StackPanel { Spacing = 8 };
        details.Children.Add(_common);
        details.Children.Add(_parameters);
        var layout = new StackPanel { Spacing = 8 };
        layout.Children.Add(bar);
        layout.Children.Add(_tree);
        layout.Children.Add(details);
        Content = layout;
        Rebuild();
    }

    /// <summary>Text der Zwischenablage (über die TopLevel-Zwischenablage oder einen Speicher in Tests).</summary>
    internal interface IClipboardText
    {
        /// <summary>Liest den Text.</summary>
        Task<string?> GetAsync();

        /// <summary>Setzt den Text.</summary>
        Task SetAsync(string text);
    }

    /// <summary>Nach jeder Änderung (Fläche, Marker und Prüfung neu).</summary>
    public event Action? Changed;

    /// <summary>Die gewählte Aktion.</summary>
    internal FormAction? Selected => (_tree.SelectedItem as TreeViewItem)?.Tag as FormAction;

    /// <summary>Der Editor der Parameter (Tests).</summary>
    internal FormPropertyEditor Parameters => _parameters;

    /// <summary>Wählt eine Aktion aus.</summary>
    internal void Select(FormAction action)
    {
        foreach (var item in Items(_tree.Items.OfType<TreeViewItem>()))
            if (ReferenceEquals(item.Tag, action)) _tree.SelectedItem = item;
    }

    private static IEnumerable<TreeViewItem> Items(IEnumerable<TreeViewItem> items) =>
        items.SelectMany(i => Items(i.Items.OfType<TreeViewItem>()).Prepend(i));

    private void BuildAddMenu()
    {
        var menu = new MenuFlyout();
        foreach (var group in FormCatalog.Offered(_inForm).GroupBy(a => a.Category))
        {
            var category = new MenuItem { Header = FormCatalog.CategoryName(group.Key) };
            foreach (var descriptor in group.OrderBy(d => d.DisplayName, StringComparer.CurrentCulture))
            {
                var item = new MenuItem { Header = descriptor.DisplayName, Tag = descriptor };
                item.Click += (_, _) => Add(descriptor.Type);
                category.Items.Add(item);
            }
            menu.Items.Add(category);
        }
        // Druckbezogene Aktionen nur innerhalb von „Etikett öffnen“ (FO-221)
        menu.Opening += (_, _) =>
        {
            bool inLabel = InsertionInsideOpenLabel();
            foreach (var item in menu.Items.OfType<MenuItem>().SelectMany(c => c.Items.OfType<MenuItem>()))
                if (item.Tag is FormActionDescriptor d) item.IsEnabled = inLabel || !d.Flags.HasFlag(FormActionFlags.RequiresOpenLabel);
        };
        _add.Flyout = menu;
    }

    /// <summary>Liste und Stelle, an der eine neue Aktion eingefügt wird: in einen gewählten Behälter hinein, sonst hinter die Auswahl.</summary>
    private (List<FormAction> List, int Index, List<FormAction> Parents) InsertionPoint()
    {
        var root = _root();
        if (Selected is not { } selected || FindParent(root, selected, []) is not var (list, parents)) return (root, root.Count, []);
        var descriptor = FormCatalog.Action(selected.Type);
        if (descriptor?.IsContainer == true && selected.Type != FormActionTypes.Try) return (selected.Actions, selected.Actions.Count, [.. parents, selected]);
        return (list, list.IndexOf(selected) + 1, parents);
    }

    private bool InsertionInsideOpenLabel() => InsertionPoint().Parents.Any(p => p.Type == FormActionTypes.OpenLabel);

    /// <summary>Die Liste, in der <paramref name="target"/> steht, und die Vorfahren; null, wenn es dort nicht steht.</summary>
    private static (List<FormAction> List, List<FormAction> Parents)? FindParent(List<FormAction> list, FormAction target, List<FormAction> parents)
    {
        if (list.Contains(target)) return (list, parents);
        foreach (var action in list)
            if (FindParent(action.Actions, target, [.. parents, action]) is { } found) return found;
        return null;
    }

    /// <summary>Fügt eine neue Aktion ein und wählt sie.</summary>
    internal FormAction Add(string type)
    {
        var (list, index, _) = InsertionPoint();
        var action = FormAccess.NewAction(type, _takenIds());
        Edit(() => list.Insert(Math.Clamp(index, 0, list.Count), action));
        Select(action);
        return action;
    }

    private void Edit(Action change)
    {
        _edited(FormStrings.Form_Ui_UndoAction);
        change();
        Rebuild();
        Changed?.Invoke();
    }

    private static bool Fixed(FormAction action) => FormCatalog.Action(action.Type)?.Flags.HasFlag(FormActionFlags.Internal) == true;

    /// <summary>Löscht die gewählte Aktion (feste Zweige nicht, FO-220).</summary>
    internal void Delete()
    {
        if (Selected is not { } selected || Fixed(selected) || FindParent(_root(), selected, []) is not var (list, _)) return;
        Edit(() => list.Remove(selected));
    }

    /// <summary>Verschiebt die gewählte Aktion in ihrer Liste.</summary>
    internal void Move(int delta)
    {
        if (Selected is not { } selected || Fixed(selected) || FindParent(_root(), selected, []) is not var (list, _)) return;
        int index = list.IndexOf(selected), target = index + delta;
        if (target < 0 || target >= list.Count) return;
        Edit(() => { list.RemoveAt(index); list.Insert(target, selected); });
        Select(selected);
    }

    /// <summary>Rückt die Aktion in den Behälter davor ein (Unteraktion).</summary>
    internal void Indent()
    {
        if (Selected is not { } selected || Fixed(selected) || FindParent(_root(), selected, []) is not var (list, _)) return;
        int index = list.IndexOf(selected);
        if (index <= 0 || FormCatalog.Action(list[index - 1].Type) is not { IsContainer: true } || list[index - 1].Type == FormActionTypes.Try) return;
        var container = list[index - 1];
        Edit(() => { list.RemoveAt(index); container.Actions.Add(selected); });
        Select(selected);
    }

    /// <summary>Rückt die Aktion aus ihrem Behälter aus (hinter den Behälter).</summary>
    internal void Outdent()
    {
        if (Selected is not { } selected || Fixed(selected) || FindParent(_root(), selected, []) is not var (list, parents) || parents.Count == 0) return;
        var container = parents[^1];
        if (Fixed(container) && parents.Count >= 2) container = parents[^2];
        if (FindParent(_root(), container, []) is not var (outer, _)) return;
        Edit(() =>
        {
            list.Remove(selected);
            outer.Insert(outer.IndexOf(container) + 1, selected);
        });
        Select(selected);
    }

    private void ToggleEnabled()
    {
        if (Selected is not { } selected) return;
        Edit(() => selected.Enabled = !selected.Enabled);
        Select(selected);
    }

    private async Task CopyAsync(bool cut)
    {
        if (Selected is not { } selected || Fixed(selected) || _clipboard() is not { } clipboard) return;
        await clipboard.SetAsync(FormClipboard.CopyActions([selected]));
        if (cut) Delete();
    }

    /// <summary>Fügt Aktionen aus der Zwischenablage ein (neue Kennungen).</summary>
    internal async Task PasteAsync()
    {
        if (_clipboard() is not { } clipboard) return;
        var actions = FormClipboard.PasteActions(await clipboard.GetAsync(), null);
        if (actions is not { Count: > 0 }) return;
        var taken = _takenIds().ToList();
        foreach (var (action, _) in FormAccess.AllActions(actions))
        {
            action.Id = FormAccess.NewId("action", taken);
            taken.Add(action.Id);
        }
        var (list, index, _) = InsertionPoint();
        Edit(() => list.InsertRange(Math.Clamp(index, 0, list.Count), actions));
        Select(actions[0]);
    }

    /// <summary>Baut den Baum neu (Zustand „zugeklappt“ aus der Aktion, FO-219).</summary>
    internal void Rebuild()
    {
        var selected = Selected;
        _tree.ItemsSource = null;
        var items = _root().Select(Node).ToList();
        _tree.ItemsSource = items;
        if (selected is not null) Select(selected);
        else ShowSelected();
    }

    private TreeViewItem Node(FormAction action)
    {
        var item = new TreeViewItem { Header = FormUi.Summary(action), Tag = action, IsExpanded = !action.Collapsed };
        AutomationProperties.SetName(item, FormUi.Summary(action));
        foreach (var child in action.Actions) item.Items.Add(Node(child));
        item.PropertyChanged += (_, e) =>
        {
            if (e.Property == TreeViewItem.IsExpandedProperty) action.Collapsed = !item.IsExpanded;
        };
        return item;
    }

    private void ShowSelected()
    {
        _common.Children.Clear();
        _parameters.Children.Clear();
        if (Selected is not { } action) return;
        var descriptor = FormCatalog.Action(action.Type);
        _common.Children.Add(FormUi.Text(descriptor?.DisplayName ?? action.Type, "bodyStrong"));
        if (descriptor?.Flags.HasFlag(FormActionFlags.Internal) == true) return;
        TextBox Field(string label, string value, Action<string> set, bool multiline = false)
        {
            var box = new TextBox { Text = value, AcceptsReturn = multiline, MinHeight = multiline ? 48 : 0, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            AutomationProperties.SetName(box, label);
            box.LostFocus += (_, _) =>
            {
                if ((box.Text ?? "") == value) return;
                value = box.Text ?? "";
                _edited(FormStrings.Form_Ui_UndoAction);
                set(value);
                RefreshHeader(action);
                Changed?.Invoke();
            };
            _common.Children.Add(FormUi.Text(label, "caption"));
            _common.Children.Add(box);
            return box;
        }
        CheckBox Check(string label, bool value, Action<bool> set)
        {
            var box = new CheckBox { Content = label, IsChecked = value };
            box.IsCheckedChanged += (_, _) =>
            {
                _edited(FormStrings.Form_Ui_UndoAction);
                set(box.IsChecked == true);
                RefreshHeader(action);
                Changed?.Invoke();
            };
            _common.Children.Add(box);
            return box;
        }
        Field(FormStrings.Form_Ui_ActionName, action.Name, v => action.Name = v);
        Field(FormStrings.Form_Ui_ActionDescription, action.Description, v => action.Description = v);
        _common.Children.Add(FormUi.Text(string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Ui_ActionId, action.Id), "caption"));
        Check(FormStrings.Form_Ui_ActionEnabled, action.Enabled, v => action.Enabled = v);
        var condition = Field(FormStrings.Form_Ui_ActionCondition, action.Condition ?? "", v => action.Condition = string.IsNullOrWhiteSpace(v) ? null : v);
        ToolTip.SetTip(condition, FormStrings.Form_Ui_FormulaHint);
        Check(FormStrings.Form_Ui_ActionIgnoreErrors, action.IgnoreErrors, v => action.IgnoreErrors = v);
        Field(FormStrings.Form_Ui_ActionErrorVariable, action.ErrorVariable ?? "", v => action.ErrorVariable = string.IsNullOrWhiteSpace(v) ? null : v.Trim());
        Check(FormStrings.Form_Ui_ActionBackground, action.Background, v => action.Background = v);
        if (descriptor is null) return;
        _parameters.Show([(FormStrings.Form_Ui_Parameters, descriptor.Parameters)], key => action.Get(key), (key, value) =>
        {
            _edited(FormStrings.Form_Ui_UndoAction);
            action.Set(key, value);
            RefreshHeader(action);
            Changed?.Invoke();
        }, _context());
    }

    private void RefreshHeader(FormAction action)
    {
        foreach (var item in Items(_tree.Items.OfType<TreeViewItem>()))
            if (ReferenceEquals(item.Tag, action)) item.Header = FormUi.Summary(action);
    }
}

/// <summary>Eigenes Fenster für die Aktionen „Variable geändert“ einer Variablen (DA-074, FO-317, UI-1037).</summary>
internal static class VariableActionsDialog
{
    /// <summary>Zeigt den Editor für <see cref="Variable.OnChange"/>; <paramref name="edited"/> nach jeder Änderung.</summary>
    public static async Task ShowAsync(Visual owner, LabelDocument document, Variable variable, Action edited, bool inForm = false)
    {
        var dialog = Databases.DatabaseUi.NewWindow(string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Ui_VariableActionsTitle, variable.Name), 640, 640);
        var clipboard = new TopLevelClipboard(dialog);
        var editor = new ActionEditor(() => variable.OnChange, inForm, () => FormEditorContext.For(document, null, []), _ => { },
            () => FormAccess.AllActions(variable.OnChange).Select(a => a.Action.Id), () => clipboard);
        editor.Changed += edited;
        var close = FormUi.Button(FormStrings.Form_Ui_Close, accent: true);
        close.Click += (_, _) => dialog.Close();
        var dock = new DockPanel { Margin = new Thickness(16) };
        var hint = FormUi.Text(FormStrings.Form_Ui_VariableActionsHint, "caption");
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        dock.Children.Add(hint);
        dock.Children.Add(close);
        dock.Children.Add(new ScrollViewer { Content = editor });
        dialog.Content = dock;
        await Databases.DatabaseUi.ShowAsync(dialog, owner);
    }
}

/// <summary>Zwischenablage eines Fensters als Text (eigenes Format der Formulare als JSON-Text, UI-542/543).</summary>
internal sealed class TopLevelClipboard(Visual owner) : ActionEditor.IClipboardText
{
    /// <inheritdoc/>
    public async Task<string?> GetAsync()
    {
        if (TopLevel.GetTopLevel(owner)?.Clipboard is not { } clipboard) return null;
        using var data = await clipboard.TryGetDataAsync();
        return data is not null && data.Contains(DataFormat.Text) ? await data.TryGetTextAsync() : null;
    }

    /// <inheritdoc/>
    public async Task SetAsync(string text)
    {
        if (TopLevel.GetTopLevel(owner)?.Clipboard is not { } clipboard) return;
        var item = new DataTransferItem();
        item.SetText(text);
        var transfer = new DataTransfer();
        transfer.Add(item);
        await clipboard.SetDataAsync(transfer);
    }
}

/// <summary>Zwischenablage im Speicher (Tests).</summary>
internal sealed class MemoryClipboardText : ActionEditor.IClipboardText
{
    /// <summary>Der Inhalt.</summary>
    public string? Text { get; set; }

    /// <inheritdoc/>
    public Task<string?> GetAsync() => Task.FromResult(Text);

    /// <inheritdoc/>
    public Task SetAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}
