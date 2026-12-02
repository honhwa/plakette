// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

// Eigenschaften und Ereignisse der Auswahl: Objekt, Formular, Etikett (Druck- und Store-Formular), Variable der Solution
internal sealed partial class FormsPage
{
    private static readonly HashSet<string> LayoutKeys =
    [
        "left", "top", "width", "height", "anchor", "positionX", "positionXObject", "positionXEdge", "positionXOffset", "positionY", "positionYObject",
        "positionYEdge", "positionYOffset", "growHorizontal", "growVertical", "lockPosition", "keepAspectRatio",
    ];

    private static readonly HashSet<string> AppearanceKeys =
    [
        "backgroundColor", "fontName", "fontSize", "fontWeight", "fontColor", "fontItalic", "fontUnderline", "fontStrikeout", "rightToLeft", "tooltip",
        "tabOrder", "tabStop", "readOnly",
    ];

    private static readonly HashSet<string> ConditionKeys =
    [
        "visible", "visibleVariable", "visibleOperator", "visibleValue", "enabled", "enabledVariable", "enabledOperator", "enabledValue",
        "resetAfterPrint", "enforceDefaults", "databaseRecord",
    ];

    private FormEditorContext Context() => FormEditorContext.For(Document, Form, State.Settings.Printers.Select(p => p.Name));

    /// <summary>Zeigt Eigenschaften und Ereignisse der Auswahl auf der Fläche (keine Auswahl = das Formular).</summary>
    private void ShowSelection()
    {
        CleanEmptyBindings();
        _properties.Children.Clear();
        _events.Children.Clear();
        Actions = null;
        if (State is null) return;
        if (Form is null)
        {
            _properties.Children.Add(FormUi.Text(FormStrings.Form_Ui_NoForm, "caption"));
            return;
        }
        if (Locked) _properties.Children.Add(FormUi.Text(FormStrings.Form_Ui_LockedHint, "caption"));
        var selection = _canvas.Selection;
        if (selection.Count == 1) ShowObject(selection[0]);
        else if (selection.Count > 1) _properties.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_MultipleSelected, selection.Count), "caption"));
        else ShowFormProperties(Form);
    }

    private void CleanEmptyBindings()
    {
        if (Form is null) return;
        Form.Events.RemoveAll(b => b.Actions.Count == 0 && b.Extra is null);
        foreach (var obj in Form.AllObjects()) obj.Events.RemoveAll(b => b.Actions.Count == 0 && b.Extra is null);
    }

    private void SetObject(FormObject obj, string key, string value)
    {
        Change(FormStrings.Form_Ui_UndoProperty, () => obj.Set(key, value));
    }

    private void ShowObject(FormObject obj)
    {
        var descriptor = FormCatalog.Object(obj.Type);
        var identity = new StackPanel { Spacing = 4 };
        identity.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_ObjectHeader, descriptor?.DisplayName ?? obj.Type, obj.Id), "bodyStrong"));
        var name = new TextBox { Text = obj.Name };
        AutomationProperties.SetName(name, FormStrings.Form_Ui_ObjectName);
        name.IsEnabled = !Locked;
        name.LostFocus += (_, _) =>
        {
            if ((name.Text ?? "") == obj.Name) return;
            Change(FormStrings.Form_Ui_UndoProperty, () => obj.Name = name.Text ?? "");
        };
        identity.Children.Add(FormUi.Text(FormStrings.Form_Ui_ObjectName, "caption"));
        identity.Children.Add(name);
        _properties.Children.Add(identity);
        if (descriptor is null) return;
        var all = descriptor.AllProperties.ToList();
        var valueKeys = FormCatalog.ValueProperties.Select(p => p.Key).ToHashSet();
        var listKeys = FormCatalog.ValueSourceProperties.Select(p => p.Key).ToHashSet();
        var editor = new FormPropertyEditor { ReadOnly = Locked };
        editor.Name = "ObjectProperties";
        editor.Show(
        [
            (descriptor.DisplayName, descriptor.Properties.Where(p => !valueKeys.Contains(p.Key) && !listKeys.Contains(p.Key)).Prepend(all.First(p => p.Key == "description")).Prepend(all.First(p => p.Key == "sampleValue")).ToList()),
            (FormStrings.Form_Ui_GroupValue, descriptor.Properties.Where(p => valueKeys.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupList, descriptor.Properties.Where(p => listKeys.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupLayout, all.Where(p => LayoutKeys.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupAppearance, all.Where(p => AppearanceKeys.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupConditions, all.Where(p => ConditionKeys.Contains(p.Key)).ToList()),
        ], obj.Get, (key, value) => SetObject(obj, key, value), Context());
        _properties.Children.Add(editor);
        if (obj.Type == FormObjectTypes.DatabaseTable) _properties.Children.Add(ColumnsCard(obj));
        ShowEvents(obj.Events, descriptor.Events, obj.Name.Length > 0 ? obj.Name : obj.Id);
    }

    /// <summary>Spalten einer Datenbanktabelle (FO-183, UI-1038): Feld, Titel, Breite, Alias, sichtbar, Variable, Stil, Reihenfolge.</summary>
    private Border ColumnsCard(FormObject table)
    {
        var rows = new StackPanel { Spacing = 6 };
        void Fill()
        {
            rows.Children.Clear();
            for (int i = 0; i < table.Columns.Count; i++)
            {
                var column = table.Columns[i];
                int index = i;
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,60,Auto,Auto,Auto") };
                TextBox Box(string value, string label, Action<string> set, int col)
                {
                    var box = new TextBox { Text = value, Margin = new Thickness(0, 0, 4, 0) };
                    AutomationProperties.SetName(box, label);
                    box.LostFocus += (_, _) => { if ((box.Text ?? "") != value) Change(FormStrings.Form_Ui_UndoProperty, () => set(box.Text ?? "")); };
                    ToolTip.SetTip(box, label);
                    Grid.SetColumn(box, col);
                    grid.Children.Add(box);
                    return box;
                }
                Box(column.Field, FormStrings.Form_Ui_ColumnField, v => column.Field = v, 0);
                Box(column.Title, FormStrings.Form_Ui_ColumnTitle, v => column.Title = v, 1);
                Box(column.Width?.ToString(CultureInfo.InvariantCulture) ?? "", FormStrings.Form_Ui_ColumnWidth, v => column.Width = FormAccess.ToDouble(v) is > 0 and var w ? w : null, 2);
                var visible = new CheckBox { IsChecked = column.Visible };
                ToolTip.SetTip(visible, FormStrings.Form_Ui_ColumnVisible);
                AutomationProperties.SetName(visible, FormStrings.Form_Ui_ColumnVisible);
                visible.IsCheckedChanged += (_, _) => Change(FormStrings.Form_Ui_UndoProperty, () => column.Visible = visible.IsChecked == true);
                Grid.SetColumn(visible, 3);
                grid.Children.Add(visible);
                var up = FormUi.Tool("", FormStrings.Form_Ui_MoveUp);
                up.Click += (_, _) => { if (index > 0) { Change(FormStrings.Form_Ui_UndoProperty, () => { table.Columns.RemoveAt(index); table.Columns.Insert(index - 1, column); }); Fill(); } };
                Grid.SetColumn(up, 4);
                grid.Children.Add(up);
                var remove = FormUi.Tool("", FormStrings.Form_Ui_RemoveColumn);
                remove.Click += (_, _) => { Change(FormStrings.Form_Ui_UndoProperty, () => table.Columns.Remove(column)); Fill(); };
                Grid.SetColumn(remove, 5);
                grid.Children.Add(remove);
                rows.Children.Add(grid);
                var second = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), Margin = new Thickness(0, 0, 0, 6) };
                void Second(string value, string label, Action<string> set, int col)
                {
                    var box = new TextBox { Text = value, Margin = new Thickness(0, 0, 4, 0), PlaceholderText = label };
                    AutomationProperties.SetName(box, label);
                    box.LostFocus += (_, _) => { if ((box.Text ?? "") != value) Change(FormStrings.Form_Ui_UndoProperty, () => set(box.Text ?? "")); };
                    Grid.SetColumn(box, col);
                    second.Children.Add(box);
                }
                Second(column.Alias ?? "", FormStrings.Form_Ui_ColumnAlias, v => column.Alias = v.Length == 0 ? null : v, 0);
                Second(column.Variable ?? "", FormStrings.Form_Ui_ColumnVariable, v => column.Variable = v.Length == 0 ? null : v, 1);
                Second(column.Style ?? "", FormStrings.Form_Ui_ColumnStyle, v => column.Style = v.Length == 0 ? null : v, 2);
                rows.Children.Add(second);
            }
            var add = FormUi.Button(FormStrings.Form_Ui_AddColumn, "");
            add.Click += (_, _) => { Change(FormStrings.Form_Ui_UndoProperty, () => table.Columns.Add(new FormTableColumn { Field = "Feld" + (table.Columns.Count + 1).ToString(CultureInfo.InvariantCulture) })); Fill(); };
            rows.Children.Add(add);
        }
        Fill();
        return FormPropertyEditor.Card(FormStrings.Form_Ui_Columns, rows);
    }

    private void ShowFormProperties(FormDefinition form)
    {
        var general = new StackPanel { Spacing = 4 };
        TextBox Field(string label, string value, Action<string> set, bool multiline = false)
        {
            var box = new TextBox { Text = value, AcceptsReturn = multiline, MinHeight = multiline ? 48 : 0, TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsEnabled = !Locked };
            AutomationProperties.SetName(box, label);
            box.LostFocus += (_, _) => { if ((box.Text ?? "") != value) { value = box.Text ?? ""; Change(FormStrings.Form_Ui_UndoProperty, () => set(value), refreshTree: true); } };
            general.Children.Add(FormUi.Text(label, "caption"));
            general.Children.Add(box);
            return box;
        }
        general.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_FormHeader, form.Id), "bodyStrong"));
        Field(FormStrings.Form_Ui_FormName, form.Name, v => form.Name = v);
        Field(FormStrings.Form_Ui_FormDescription, form.Description, v => form.Description = v, multiline: true);
        var script = Field(FormStrings.Form_Ui_ScriptLanguage, form.ScriptLanguage ?? "", v => form.ScriptLanguage = v.Trim().Length == 0 ? null : v.Trim());
        ToolTip.SetTip(script, FormStrings.Form_Ui_ScriptLanguageHint);
        general.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_Versions, form.Get("programVersion"), form.Get("fileVersion")), "caption"));
        _properties.Children.Add(FormPropertyEditor.Card(FormStrings.Form_Ui_GroupGeneral, general));

        var props = FormCatalog.FormProperties.Where(p => p.Key is not ("passwordHash" or "lockPasswordHash" or "locked" or "programVersion" or "fileVersion")).ToList();
        string[] window = ["showTitleBar", "allowClose", "allowResize", "windowPosition", "windowState", "left", "top", "width", "height", "title", "scrollMinWidth", "scrollMinHeight", "textRendering"];
        string[] background = ["backgroundColor", "showBackgroundImage", "backgroundImage", "backgroundAsset", "backgroundStyle"];
        string[] timing = ["timerInterval", "inactivitySeconds"];
        string[] printing = ["distributedPrinting", "jobFolder", "jobFileNameKind", "jobFileName", "jobHost", "jobPort", "directPrint"];
        var editor = new FormPropertyEditor { ReadOnly = Locked, Name = "FormProperties" };
        editor.Show(
        [
            (FormStrings.Form_Ui_GroupWindow, props.Where(p => window.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupBackground, props.Where(p => background.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupTiming, props.Where(p => timing.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupPrinting, props.Where(p => printing.Contains(p.Key)).ToList()),
            (FormStrings.Form_Ui_GroupOther, props.Where(p => !window.Contains(p.Key) && !background.Contains(p.Key) && !timing.Contains(p.Key) && !printing.Contains(p.Key)).ToList()),
        ], form.Get, (key, value) => Change(FormStrings.Form_Ui_UndoProperty, () => form.Set(key, value)), Context());
        _properties.Children.Add(editor);
        _properties.Children.Add(ProtectionCard(form));
        _properties.Children.Add(SerialCard(form));
        _properties.Children.Add(DatabasesCard(form));
        _properties.Children.Add(VariableEventsCard());
        ShowEvents(form.Events, FormEvents.FormLevel, form.Name.Length > 0 ? form.Name : form.Id);
    }

    /// <summary>Kennwort und Sperr-Kennwort (nur als Hash gespeichert, FO-100/101) und Sperre (FO-099).</summary>
    private Border ProtectionCard(FormDefinition form)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(FormUi.Text(FormAccess.IsTrue(form.Get("locked")) ? FormStrings.Form_Ui_FormLocked : FormStrings.Form_Ui_FormUnlocked, "caption"));
        void PasswordButton(string key, string text)
        {
            var button = FormUi.Button(text);
            button.IsEnabled = !Locked;
            button.Click += async (_, _) =>
            {
                var password = await FormUi.AskTextAsync(this, text, FormStrings.Form_Ui_NewPassword, password: true);
                if (password is null) return;
                Change(text, () => form.Set(key, password.Length == 0 ? null : FormPasswords.Hash(password)));
                if (password.Length > 0) _unlocked.Add(form.Id);
                ShowSelection();
            };
            panel.Children.Add(button);
        }
        PasswordButton("passwordHash", FormStrings.Form_Ui_SetPassword);
        PasswordButton("lockPasswordHash", FormStrings.Form_Ui_SetLockPassword);
        return FormPropertyEditor.Card(FormStrings.Form_Ui_GroupProtection, panel);
    }

    /// <summary>Serielle Schnittstellen des Formulars (FO-119, UI-1034): Daten in eine Variable.</summary>
    private Border SerialCard(FormDefinition form)
    {
        var panel = new StackPanel { Spacing = 6 };
        foreach (var port in form.SerialPorts.ToList())
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,80,*,Auto") };
            TextBox Box(string value, string label, Action<string> set, int col)
            {
                var box = new TextBox { Text = value, Margin = new Thickness(0, 0, 4, 0), PlaceholderText = label, IsEnabled = !Locked };
                AutomationProperties.SetName(box, label);
                box.LostFocus += (_, _) => { if ((box.Text ?? "") != value) Change(FormStrings.Form_Ui_UndoProperty, () => set(box.Text ?? "")); };
                Grid.SetColumn(box, col);
                row.Children.Add(box);
                return box;
            }
            Box(port.Port, FormCatalog.PropertyName("port"), v => port.Port = v.Trim(), 0);
            Box(port.BaudRate.ToString(CultureInfo.InvariantCulture), FormCatalog.PropertyName("baudRate"), v => port.BaudRate = FormAccess.ToInt(v, 9600), 1);
            Box(port.Variable, FormCatalog.PropertyName("variable"), v => port.Variable = v.Trim(), 2);
            var remove = FormUi.Tool("", FormStrings.Form_Ui_RemoveSerial);
            remove.Click += (_, _) => { Change(FormStrings.Form_Ui_UndoProperty, () => form.SerialPorts.Remove(port)); ShowSelection(); };
            Grid.SetColumn(remove, 3);
            row.Children.Add(remove);
            panel.Children.Add(row);
            var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
            void Filter(string value, string label, Action<string> set, int col)
            {
                var box = new TextBox { Text = value, Margin = new Thickness(0, 0, 4, 0), PlaceholderText = label, IsEnabled = !Locked };
                AutomationProperties.SetName(box, label);
                box.LostFocus += (_, _) => { if ((box.Text ?? "") != value) Change(FormStrings.Form_Ui_UndoProperty, () => set(box.Text ?? "")); };
                Grid.SetColumn(box, col);
                filters.Children.Add(box);
            }
            Filter(port.InitData, FormCatalog.PropertyName("initData"), v => port.InitData = v, 0);
            Filter(port.FilterStart, FormCatalog.PropertyName("filterStart"), v => port.FilterStart = v, 1);
            Filter(port.FilterEnd, FormCatalog.PropertyName("filterEnd"), v => port.FilterEnd = v, 2);
            panel.Children.Add(filters);
        }
        var add = FormUi.Button(FormStrings.Form_Ui_AddSerial, "");
        add.IsEnabled = !Locked;
        add.Click += (_, _) => { Change(FormStrings.Form_Ui_AddSerial, () => form.SerialPorts.Add(new FormSerialPort { Port = OperatingSystem.IsWindows() ? "COM1" : "/dev/ttyUSB0" })); ShowSelection(); };
        panel.Children.Add(add);
        return FormPropertyEditor.Card(FormStrings.Form_Ui_GroupSerial, panel);
    }

    /// <summary>Datenbanken des Formulars (FO-118): aus einem Etikett übernehmen, entfernen.</summary>
    private Border DatabasesCard(FormDefinition form)
    {
        var panel = new StackPanel { Spacing = 6 };
        foreach (var database in form.Databases.ToList())
        {
            var row = new DockPanel();
            var remove = FormUi.Tool("", FormStrings.Form_Ui_RemoveDatabase);
            remove.Click += (_, _) => { Change(FormStrings.Form_Ui_UndoProperty, () => form.Databases.Remove(database)); ShowSelection(); };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(FormUi.Text(database.Name + " – " + Databases.DatabaseUi.KindName(database.Kind), "body", wrap: false));
            panel.Children.Add(row);
        }
        var candidates = Document.Labels.SelectMany(l => l.Databases).Where(d => !form.Databases.Any(f => string.Equals(f.Name, d.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (candidates.Count > 0)
        {
            var add = FormUi.Button(FormStrings.Form_Ui_AddDatabase, "");
            var menu = new MenuFlyout();
            foreach (var candidate in candidates)
            {
                var item = new MenuItem { Header = candidate.Name };
                item.Click += (_, _) =>
                {
                    var copy = Core.Format.LabelFile.Deserialize(Core.Format.LabelFile.Serialize(new LabelDocument { Forms = [new FormDefinition { Databases = [candidate] }] })).Forms[0].Databases[0];
                    Change(FormStrings.Form_Ui_AddDatabase, () => form.Databases.Add(copy));
                    ShowSelection();
                };
                menu.Items.Add(item);
            }
            add.Flyout = menu;
            add.IsEnabled = !Locked;
            panel.Children.Add(add);
        }
        else if (form.Databases.Count == 0) panel.Children.Add(FormUi.Text(FormStrings.Form_Ui_NoDatabases, "caption"));
        return FormPropertyEditor.Card(FormStrings.Form_Ui_GroupDatabases, panel);
    }

    /// <summary>Variablen-Ereignisse (UI-1037): je Variable der Solution die Aktionen bei Änderung.</summary>
    private Border VariableEventsCard()
    {
        var panel = new StackPanel { Spacing = 4 };
        foreach (var variable in Document.SolutionVariables)
        {
            var button = FormUi.Button(Format(FormStrings.Form_Ui_VariableEvents, variable.Name, variable.OnChange.Count));
            button.Click += async (_, _) =>
            {
                Snapshot(FormStrings.Form_Ui_UndoAction);
                await VariableActionsDialog.ShowAsync(this, Document, variable, Edited, inForm: true);
                RefreshTree();
                ShowSelection();
            };
            panel.Children.Add(button);
        }
        if (Document.SolutionVariables.Count == 0) panel.Children.Add(FormUi.Text(FormStrings.Form_Ui_NoSolutionVariables, "caption"));
        return FormPropertyEditor.Card(FormStrings.Form_Ui_GroupVariableEvents, panel);
    }

    /// <summary>Ereignisse mit Aktionen (FO-139, UI-1030, UI-1046): Liste der Ereignisse, darunter der Aktions-Editor.</summary>
    private void ShowEvents(List<FormEventBinding> bindings, IReadOnlyList<string> events, string owner)
    {
        _events.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_EventsOf, owner), "bodyStrong"));
        if (events.Count == 0)
        {
            _events.Children.Add(FormUi.Text(FormStrings.Form_Ui_NoEvents, "caption"));
            return;
        }
        var list = new ListBox { Name = "EventList" };
        list.Classes.Add("table");
        AutomationProperties.SetName(list, FormStrings.Form_Ui_TabEvents);
        var items = events.Select(e => new ListBoxItem
        {
            Tag = e,
            Content = Format(FormStrings.Form_Ui_EventCount, FormCatalog.EventName(e), FormAccess.ActionsFor(bindings, e).Count),
        }).ToList();
        list.ItemsSource = items;
        var editorHost = new ContentControl();
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string @event }) return;
            _selectedEvent = @event;
            var binding = bindings.FirstOrDefault(b => b.Event == @event);
            if (binding is null)
            {
                binding = new FormEventBinding { Event = @event };
                bindings.Add(binding);
            }
            var bound = binding;
            Actions = new ActionEditor(() => bound.Actions, inForm: true, Context, what => Snapshot(what), () => Form?.ActionIds() ?? [], () => ClipboardText)
            {
                IsEnabled = !Locked,
            };
            Actions.Changed += Edited;
            editorHost.Content = Actions;
        };
        _events.Children.Add(list);
        _events.Children.Add(editorHost);
        int index = _selectedEvent is null ? 0 : Math.Max(0, events.ToList().IndexOf(_selectedEvent));
        list.SelectedIndex = index;
    }

    // ================= Etikett und Variable =================

    /// <summary>Etikett der Solution: Druck- und Store-Formular (OB-082/083, UI-102 … UI-106), Skriptsprache.</summary>
    private void ShowLabel(LabelDefinition label)
    {
        _properties.Children.Clear();
        _events.Children.Clear();
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_LabelHeader, SolutionOps.LabelName(Document, label)), "bodyStrong"));
        var forms = Document.Forms.ToList();
        var names = forms.Select(f => f.Name.Length > 0 ? f.Name : f.Id).Prepend(FormStrings.Form_Ui_BuiltInDialog).ToList();
        ComboBox Choose(string caption, string? current, Action<string?> set)
        {
            var combo = new ComboBox { ItemsSource = names, SelectedIndex = forms.FindIndex(f => f.Id == current) + 1, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(combo, caption);
            combo.SelectionChanged += (_, _) =>
            {
                string? id = combo.SelectedIndex <= 0 ? null : forms[combo.SelectedIndex - 1].Id;
                if (id != current) Change(caption, () => set(id));
                current = id;
            };
            panel.Children.Add(FormUi.Text(caption, "caption"));
            panel.Children.Add(combo);
            return combo;
        }
        Choose(FormStrings.Form_Ui_PrintForm, label.PrintFormId, id => label.PrintFormId = id);
        Choose(FormStrings.Form_Ui_StoreForm, label.StoreFormId, id => label.StoreFormId = id);
        var script = new TextBox { Text = label.ScriptLanguage ?? "" };
        AutomationProperties.SetName(script, FormStrings.Form_Ui_ScriptLanguage);
        ToolTip.SetTip(script, FormStrings.Form_Ui_ScriptLanguageHint);
        script.LostFocus += (_, _) =>
        {
            string value = script.Text?.Trim() ?? "";
            if (value != (label.ScriptLanguage ?? "")) Change(FormStrings.Form_Ui_UndoProperty, () => label.ScriptLanguage = value.Length == 0 ? null : value);
        };
        panel.Children.Add(FormUi.Text(FormStrings.Form_Ui_ScriptLanguage, "caption"));
        panel.Children.Add(script);
        void Command(string text, Action action, string name)
        {
            var button = FormUi.Button(text);
            button.Name = name;
            button.Click += (_, _) => action();
            panel.Children.Add(button);
        }
        Command(FormStrings.Form_Ui_RecreatePrintForm, () => AddForm(d => BuiltInForms.CreatePrintForm(d, label)), "RecreatePrintForm");
        Command(FormStrings.Form_Ui_EditPrintForm, () =>
        {
            if (forms.FirstOrDefault(f => f.Id == label.PrintFormId) is { } form) SelectForm(form);
            else State.Report(NoticeKind.Info, FormStrings.Form_Ui_NoPrintForm);
        }, "EditPrintForm");
        Command(FormStrings.Form_Ui_AddPrintForm, () => AddForm(d =>
        {
            var form = SolutionOps.AddForm(d, Format(FormStrings.Form_BuiltIn_PrintFormName, label.Name.Length > 0 ? label.Name : label.Id));
            label.PrintFormId = form.Id;
            return form;
        }), "AddPrintForm");
        Command(FormStrings.Form_Ui_NewStoreForm, () => AddForm(d => BuiltInForms.CreateStoreForm(d, label)), "CreateStoreForm");
        Command(FormStrings.Form_Ui_NewDeveloperStoreForm, () => AddForm(d => BuiltInForms.CreateDeveloperStoreForm(d, label)), "CreateDeveloperStoreForm");
        _properties.Children.Add(FormPropertyEditor.Card(FormStrings.Form_Ui_GroupLabel, panel));
    }

    /// <summary>Variable der Solution: Standardwert und Aktionen bei Änderung (DA-074, FO-317).</summary>
    private void ShowVariable(Variable variable)
    {
        _properties.Children.Clear();
        _events.Children.Clear();
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_VariableHeader, variable.Name), "bodyStrong"));
        if (variable is PromptVariable prompt)
        {
            var value = new TextBox { Text = prompt.DefaultValue };
            AutomationProperties.SetName(value, FormStrings.Form_Ui_DefaultValue);
            value.LostFocus += (_, _) => { if ((value.Text ?? "") != prompt.DefaultValue) Change(FormStrings.Form_Ui_UndoProperty, () => prompt.DefaultValue = value.Text ?? ""); };
            panel.Children.Add(FormUi.Text(FormStrings.Form_Ui_DefaultValue, "caption"));
            panel.Children.Add(value);
        }
        _properties.Children.Add(FormPropertyEditor.Card(FormStrings.Form_Ui_GroupVariable, panel));
        _events.Children.Add(FormUi.Text(Format(FormStrings.Form_Ui_EventsOf, variable.Name), "bodyStrong"));
        _events.Children.Add(FormUi.Text(FormCatalog.EventName(FormEvents.Change), "caption"));
        Actions = new ActionEditor(() => variable.OnChange, inForm: true, Context, what => Snapshot(what),
            () => FormAccess.AllActions(variable.OnChange).Select(a => a.Action.Id), () => ClipboardText);
        Actions.Changed += () => { Edited(); RefreshTree(); };
        _events.Children.Add(Actions);
    }
}
