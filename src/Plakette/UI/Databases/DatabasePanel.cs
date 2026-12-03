// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.UI.Designer;
using Placeholder = Plakette.Core.Data.Template;

namespace Plakette.UI.Databases;

/// <summary>
/// Datenbanken im Designer (Datenquellen-Ansicht): Liste der Datenbanken mit Zustand (Datensätze, Fehler, „Verbindung neu
/// wählen“) und ihren Feldern. Felder zieht man aufs Etikett (oder Doppelklick: Textobjekt in der Mitte). Befehle: neue
/// Datenbank je Art oder mit Auswahl der Art (Assistent), bearbeiten, löschen, Datensätze ansehen, Laufzeitschalter
/// „Datenbanken öffnen“.
/// </summary>
internal sealed class DatabasePanel : UserControl
{
    /// <summary>Format beim Ziehen eines Felds: der Platzhalter „{Datenbank.Feld}“.</summary>
    internal static readonly DataFormat<string> FieldFormat = DataFormat.CreateInProcessFormat<string>("plakette-database-field");

    private readonly ListBox _list = new();
    private readonly StackPanel _empty = new() { Spacing = 6 };
    private readonly Button _edit = DatabaseUi.Tool("", DatabaseStrings.Database_Panel_Edit);
    private readonly Button _delete = DatabaseUi.Tool("", DatabaseStrings.Database_Panel_Delete);
    private readonly Button _browse = DatabaseUi.Tool("", DatabaseStrings.Database_Panel_Records);
    private readonly CheckBox _open = new() { Content = DatabaseStrings.Database_Panel_Open, FontSize = 12 };
    private DesignerSession? _session;
    private Control? _canvas;
    private Func<Point, (double X, double Y)>? _toMm;
    private string _signature = "";
    private Point _pressPoint;
    private string? _pressField;

    public DatabasePanel()
    {
        _list.Classes.Add("table");
        _list.SelectionMode = SelectionMode.Single;
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        Avalonia.Automation.AutomationProperties.SetName(_list, DatabaseStrings.Database_Panel_Title);
        _list.SelectionChanged += (_, _) => UpdateCommands();
        _list.DoubleTapped += (_, _) => Activate();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Activate(); e.Handled = true; }
            else if (e.Key == Key.Delete && SelectedDatabase is not null) { _ = DeleteAsync(); e.Handled = true; }
        };
        _list.AddHandler(PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _list.AddHandler(PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        var add = DatabaseUi.Tool("", DatabaseStrings.Database_Panel_Add);
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var kind in DatabaseUi.Kinds)
        {
            var item = new MenuItem { Header = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_AddKind, DatabaseUi.KindName(kind)) };
            item.Click += (_, _) => _ = NewAsync(kind);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var all = new MenuItem { Header = DatabaseStrings.Database_Panel_AddAll };
        all.Click += (_, _) => _ = NewAsync(null);
        menu.Items.Add(all);
        // Gespeicherte Datenquellen (Seite Datenquellen): als Datenbank mit Verweis ins Etikett
        menu.Items.Add(new Separator());
        var saved = new MenuItem { Header = DatabaseStrings.Database_Panel_AddSaved };
        menu.Items.Add(saved);
        var manage = new MenuItem { Header = DatabaseStrings.Database_Panel_ManageSaved };
        manage.Click += (_, _) => _session?.State.RequestPage("datenquellen");
        menu.Items.Add(manage);
        menu.Opening += (_, _) => FillSavedMenu(saved);
        add.Flyout = menu;
        _addButton = add;
        _edit.Click += (_, _) => _ = EditAsync();
        _delete.Click += (_, _) => _ = DeleteAsync();
        _browse.Click += (_, _) => _ = BrowseAsync();
        _open.IsChecked = true;
        _open.IsCheckedChanged += (_, _) =>
        {
            if (_session is null) return;
            _session.State.Databases.OpenInDesigner = _open.IsChecked == true;
            _session.RefreshData();
        };
        ToolTip.SetTip(_open, DatabaseStrings.Database_Panel_OpenTip);

        // Kopf: Titel und „Hinzufügen“; Befehle zur gewählten Datenbank unten (die Spalte ist schmal)
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 4, 4, 2) };
        var title = DatabaseUi.Text(DatabaseStrings.Database_Panel_Title, "bodyStrong", wrap: false);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);
        Grid.SetColumn(add, 1);
        header.Children.Add(add);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 4, 0) };
        commands.Children.Add(_edit);
        commands.Children.Add(_browse);
        commands.Children.Add(_delete);
        _empty.Margin = new Thickness(12, 0, 12, 8);
        // Auffindbar: ohne Datenbank ein deutlicher Hinweis auf „+“ und die gespeicherten Datenquellen
        _empty.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Panel_EmptySaved, "caption"));
        var link = new Button { Content = DatabaseStrings.Database_Panel_ManageSaved, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left };
        link.Classes.Add("link");
        link.Click += (_, _) => _session?.State.RequestPage("datenquellen");
        Avalonia.Automation.AutomationProperties.SetName(link, DatabaseStrings.Database_Panel_ManageSaved);
        _empty.Children.Add(link);
        _open.Margin = new Thickness(12, 0, 12, 6);
        var footer = new StackPanel();
        footer.Children.Add(commands);
        footer.Children.Add(_open);
        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_empty, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(header);
        dock.Children.Add(_empty);
        dock.Children.Add(footer);
        dock.Children.Add(_list);

        // Kontextmenü der Liste: dieselben Befehle
        var context = new ContextMenu();
        foreach (var (text, action) in new (string, Action)[]
        {
            (DatabaseStrings.Database_Panel_Edit, () => _ = EditAsync()),
            (DatabaseStrings.Database_Panel_Records, () => _ = BrowseAsync()),
            (DatabaseStrings.Database_Panel_Delete, () => _ = DeleteAsync()),
        })
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            context.Items.Add(item);
        }
        context.Items.Add(new Separator());
        var saveAs = new MenuItem { Header = DatabaseStrings.Database_Panel_SaveAsSource };
        saveAs.Click += (_, _) => SaveAsSource();
        context.Items.Add(saveAs);
        var unlink = new MenuItem { Header = DatabaseStrings.Database_Panel_Unlink };
        unlink.Click += (_, _) => Unlink();
        context.Items.Add(unlink);
        context.Opening += (_, _) =>
        {
            saveAs.IsEnabled = SelectedDatabase is { SavedSource: null };
            unlink.IsEnabled = SelectedDatabase is { SavedSource: not null };
        };
        _list.ContextMenu = context;
        var card = new Border { Child = dock, Padding = new Thickness(0) };
        card.Classes.Add("card");
        Content = card;
        UpdateCommands();
    }

    private Button? _addButton;

    /// <summary>Die Liste (Tests).</summary>
    internal ListBox List => _list;

    /// <summary>Der Hinweis bei leerer Liste (Tests).</summary>
    internal Control EmptyHint => _empty;

    /// <summary>Der Knopf „Hinzufügen“ mit dem Menü (Tests).</summary>
    internal Button? AddButton => _addButton;

    /// <summary>Der Laufzeitschalter „Datenbanken öffnen“ (Tests).</summary>
    internal CheckBox OpenSwitch => _open;

    /// <summary>Der zuletzt geöffnete Assistent (Tests).</summary>
    internal DatabaseWizard? LastWizard { get; private set; }

    /// <summary>Der zuletzt geöffnete Datensatz-Browser (Tests).</summary>
    internal RecordBrowser? LastBrowser { get; private set; }

    /// <summary>Die gewählte Datenbank (auch wenn ein Feld von ihr gewählt ist).</summary>
    internal DatabaseSource? SelectedDatabase => (_list.SelectedItem as ListBoxItem)?.Tag switch
    {
        DatabaseSource source => source,
        FieldTag tag => tag.Database,
        _ => null,
    };

    /// <summary>Verbindet die Liste mit dem Arbeitsstand und der Fläche (Ziehen von Feldern).</summary>
    public void Attach(DesignerSession session, Control canvas, Func<Point, (double X, double Y)> toMm)
    {
        _session = session;
        _canvas = canvas;
        _toMm = toMm;
        DragDrop.SetAllowDrop(canvas, true);
        canvas.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        canvas.AddHandler(DragDrop.DropEvent, OnDrop);
        void OnData()
        {
            _session.RefreshData();
            Refresh(force: true);
        }
        this.WhileAttached(() => session.State.Databases.Changed += OnData, () => session.State.Databases.Changed -= OnData);
        _open.IsChecked = session.State.Databases.OpenInDesigner;
        Refresh(force: true);
    }

    /// <summary>Liste neu, wenn sich Datenbanken, Felder oder ihr Zustand geändert haben.</summary>
    public void Refresh(bool force = false)
    {
        if (_session is null) return;
        // Das bearbeitete Etikett (B3: Sicht, deren erstes Etikett es ist)
        var document = _session.View;
        var data = _session.State.Databases.OpenInDesigner ? _session.State.Databases.Data(document, DatabaseUi.DefaultValues(document, _session.Clock)) : null;
        var databases = (document.PrimaryLabel.Databases ?? []).Where(d => d is not null).ToList();
        var signature = string.Join("\n", databases.Select(d => d.Name + "\t" + d.Kind + "\t" + d.NeedsReconnect + "\t" + d.SavedSource?.Name + "\t" + string.Join(",", SqlQueryBuilder.AllFields(d).Select(f => f.Name + f.Include))))
            + "\n" + (data is null ? "-" : string.Join(",", data.Databases.Values.Select(l => l.Source.Name + ":" + (l.Records?.Count.ToString(CultureInfo.InvariantCulture) ?? l.Error))));
        if (!force && signature == _signature) return;
        _signature = signature;
        var selected = (_list.SelectedItem as ListBoxItem)?.Tag;
        string? selectedKey = selected switch { DatabaseSource s => s.Name, FieldTag f => f.Database.Name + "." + f.Field.Name, _ => null };

        var items = new List<ListBoxItem>();
        foreach (var database in databases)
        {
            LoadedDatabase? loaded = null;
            data?.Databases.TryGetValue(database.Name, out loaded);
            items.Add(DatabaseRow(database, loaded, data is null && _session.State.Databases.OpenInDesigner));
            foreach (var field in SqlQueryBuilder.AllFields(database).Where(f => f.Include)) items.Add(FieldRow(database, field));
        }
        _list.ItemsSource = items;
        _list.SelectedItem = items.FirstOrDefault(i => i.Tag switch
        {
            DatabaseSource s => s.Name == selectedKey,
            FieldTag f => f.Database.Name + "." + f.Field.Name == selectedKey,
            _ => false,
        });
        _empty.IsVisible = databases.Count == 0;
        UpdateCommands();
    }

    private ListBoxItem DatabaseRow(DatabaseSource database, LoadedDatabase? loaded, bool loading)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 2) };
        panel.Children.Add(DatabaseUi.Text(database.Name, "bodyStrong", wrap: false));
        string state;
        string? brush = null;
        if (database.NeedsReconnect)
        {
            state = DatabaseStrings.Database_Panel_Reconnect;
            brush = "SystemFillColorCautionBrush";
        }
        else if (loading) state = DatabaseStrings.Database_Browser_Loading;
        else if (loaded?.Error is { } error)
        {
            state = error;
            brush = "SystemFillColorCriticalBrush";
        }
        else if (loaded?.Records is { } records) state = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_State, DatabaseUi.KindName(database.Kind), records.Count);
        else state = DatabaseUi.KindName(database.Kind);
        var line = DatabaseUi.Text(state, "listCaption", wrap: false);
        line.FontSize = 11;
        if (brush is not null) line.SetResource(TextBlock.ForegroundProperty, brush);
        else line.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        ToolTip.SetTip(line, state);
        panel.Children.Add(line);
        // Verweis auf eine gespeicherte Datenquelle (fehlt sie hier, gilt die Kopie im Etikett)
        if (database.SavedSource is { } reference && _session is not null)
        {
            var entry = _session.State.DataSources.Find(reference);
            var linked = DatabaseUi.Text(entry is null
                ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_LinkedMissing, reference.Name)
                : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_Linked, entry.Source.Name), "listCaption", wrap: false);
            linked.FontSize = 11;
            linked.SetResource(TextBlock.ForegroundProperty, entry is null ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush");
            ToolTip.SetTip(linked, linked.Text);
            panel.Children.Add(linked);
        }
        return new ListBoxItem { Content = panel, Tag = database };
    }

    private static ListBoxItem FieldRow(DatabaseSource database, DatabaseField field)
    {
        var text = DatabaseUi.Text(field.Name, "body", wrap: false);
        text.Margin = new Thickness(14, 0, 0, 0);
        ToolTip.SetTip(text, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_FieldTip, Placeholder.Placeholder(database.Name + "." + field.Name), SqlQueryBuilder.TypeName(field.Type)));
        var item = new ListBoxItem { Content = text, Tag = new FieldTag(database, field) };
        Avalonia.Automation.AutomationProperties.SetName(item, database.Name + "." + field.Name);
        return item;
    }

    private void UpdateCommands()
    {
        bool any = SelectedDatabase is not null;
        _edit.IsEnabled = any;
        _delete.IsEnabled = any;
        _browse.IsEnabled = _session?.CurrentLabel.Databases.Count > 0;
    }

    /// <summary>Doppelklick/Enter: ein Feld als Textobjekt in die Mitte, eine Datenbank bearbeiten.</summary>
    private void Activate()
    {
        switch ((_list.SelectedItem as ListBoxItem)?.Tag)
        {
            case FieldTag field:
                InsertField(field.Database.Name + "." + field.Field.Name, null);
                break;
            case DatabaseSource:
                _ = EditAsync();
                break;
        }
    }

    /// <summary>Legt ein Textobjekt mit dem Platzhalter des Felds an (an der Stelle in mm oder mitten aufs Etikett).</summary>
    internal TextItem? InsertField(string reference, (double X, double Y)? at)
    {
        if (_session is null) return null;
        var item = new TextItem { Content = Placeholder.Placeholder(reference), Name = reference[(reference.IndexOf('.', StringComparison.Ordinal) + 1)..] };
        _session.Insert(item);
        if (at is { } point)
        {
            _session.Edit(_ =>
            {
                item.X = Math.Max(0, Math.Round(point.X, 1));
                item.Y = Math.Max(0, Math.Round(point.Y, 1));
            });
        }
        return item;
    }

    // ================= Ziehen aufs Etikett =================

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressField = null;
        if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed) return;
        if ((e.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { Tag: FieldTag field })
        {
            _pressField = field.Database.Name + "." + field.Field.Name;
            _pressPoint = e.GetPosition(_list);
            _lastPress = e;
        }
    }

    private PointerPressedEventArgs? _lastPress;

    private async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressField is null || _lastPress is null) return;
        var delta = e.GetPosition(_list) - _pressPoint;
        if (Math.Abs(delta.X) < 6 && Math.Abs(delta.Y) < 6) return;
        var reference = _pressField;
        var press = _lastPress;
        _pressField = null;
        _lastPress = null;
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(FieldFormat, reference);
        item.SetText(Placeholder.Placeholder(reference));
        transfer.Add(item);
        await DragDrop.DoDragDropAsync(press, transfer, DragDropEffects.Copy);
    }

    private static void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.Contains(FieldFormat) ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (_canvas is null || _toMm is null || e.DataTransfer.TryGetValue(FieldFormat) is not { } reference) return;
        e.Handled = true;
        DropField(reference, _toMm(e.GetPosition(_canvas)));
    }

    /// <summary>Ein Feld wurde auf die Fläche gezogen: Textobjekt an dieser Stelle (mm).</summary>
    internal TextItem? DropField(string reference, (double X, double Y) at) => InsertField(reference, at);

    // ================= Befehle =================

    /// <summary>Neue Datenbank (mit Art: Assistent ohne Auswahl der Art).</summary>
    internal async Task NewAsync(DatabaseKind? kind)
    {
        if (_session is null) return;
        var wizard = DatabaseWizard.New(_session.State, _session, _session.Clock, kind);
        LastWizard = wizard;
        await wizard.ShowAsync(this);
        Refresh(force: true);
    }

    /// <summary>Gewählte Datenbank bearbeiten (auch „Verbindung neu wählen“).</summary>
    internal async Task EditAsync()
    {
        if (_session is null || SelectedDatabase is not { } database) return;
        var wizard = DatabaseWizard.Edit(_session.State, _session, _session.Clock, database);
        LastWizard = wizard;
        if (database.NeedsReconnect) wizard.GoTo(WizardStep.Connection);
        await wizard.ShowAsync(this);
        Refresh(force: true);
    }

    /// <summary>Gewählte Datenbank löschen – nicht, solange das Etikett ihre Felder verwendet.</summary>
    internal async Task DeleteAsync()
    {
        if (_session is null || SelectedDatabase is not { } database) return;
        var used = DatabaseWizard.Usages(_session.View)
            .Where(u => u.Reference.IndexOf('.', StringComparison.Ordinal) is var dot and > 0 && string.Equals(u.Reference[..dot], database.Name, StringComparison.OrdinalIgnoreCase))
            .Select(u => u.Where).Where(w => !string.Equals(w, database.Name, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        if (used.Count > 0)
        {
            _session.State.Report(NoticeKind.Warning, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_DeleteUsed, database.Name, string.Join(", ", used)));
            return;
        }
        if (!await Dialogs.ConfirmAsync(this, DatabaseStrings.Database_Panel_Delete, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_DeleteConfirm, database.Name))) return;
        _session.Edit(document =>
        {
            var label = document.PrimaryLabel;
            label.Databases.RemoveAll(d => d is not null && string.Equals(d.Name, database.Name, StringComparison.OrdinalIgnoreCase));
            label.DatabaseLinks.RemoveAll(l => l is not null && (string.Equals(l.Master, database.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Detail, database.Name, StringComparison.OrdinalIgnoreCase)));
        });
        Refresh(force: true);
    }

    /// <summary>Datensätze ansehen (Datensatz-Browser), auch einen als Vorschau im Designer setzen.</summary>
    internal async Task BrowseAsync()
    {
        if (_session is null) return;
        var browser = RecordBrowser.ForDesigner(_session.State, _session.View, _session.Clock, SelectedDatabase?.Name);
        LastBrowser = browser;
        await browser.ShowAsync(this);
    }

    // ================= Gespeicherte Datenquellen =================

    private void FillSavedMenu(MenuItem parent)
    {
        parent.Items.Clear();
        var entries = _session?.State.DataSources.Entries ?? [];
        if (entries.Count == 0)
        {
            parent.Items.Add(new MenuItem { Header = DatabaseStrings.Database_Panel_NoSaved, IsEnabled = false });
            return;
        }
        foreach (var entry in entries)
        {
            var item = new MenuItem { Header = entry.Source.Name };
            ToolTip.SetTip(item, DataSources.DataSourcesPage.Target(entry.Source.Definition));
            item.Click += (_, _) => AddSaved(entry);
            parent.Items.Add(item);
        }
    }

    /// <summary>
    /// Nimmt eine gespeicherte Datenquelle als Datenbank mit Verweis ins Etikett (ein Schritt für Rückgängig): Kopie der
    /// Definition unter einem freien Namen; Art, Verbindung und Textdatei kommen beim Öffnen aus der Datenquelle.
    /// </summary>
    internal DatabaseSource? AddSaved(SavedDataSourceEntry entry)
    {
        if (_session is null) return null;
        var label = _session.CurrentLabel;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in _session.Variables) if (v is not null) taken.Add(v.Name);
        foreach (var f in label.Functions ?? []) if (f is not null) taken.Add(f.Name);
        foreach (var d in label.Databases ?? []) if (d is not null) taken.Add(d.Name);
        var database = SavedDataSources.ForLabel(entry, taken);
        // Eigene Datenquellen und Firmenvorgaben: Ziel und Abfrage hat der Benutzer bzw. Administrator festgelegt
        var context = _session.State.Databases.Context();
        if (entry.Trusted && context.Effective(database).Context is { } trusted)
            foreach (var target in trusted.ConfirmedTargets.Where(t => !_session.State.Databases.IsConfirmed(t)).ToList()) _session.State.Databases.Confirm(target);
        _session.Edit(document => (document.PrimaryLabel.Databases ??= []).Add(database));
        Refresh(force: true);
        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is DatabaseSource s && s.Name == database.Name);
        _session.State.Report(NoticeKind.Success, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_SavedAdded, entry.Source.Name, database.Name));
        return database;
    }

    /// <summary>
    /// Gewählte Datenbank als gespeicherte Datenquelle ablegen (Pfade voll) und im Etikett darauf verweisen – so nutzen
    /// andere Etiketten dieselbe Verbindung.
    /// </summary>
    internal SavedDataSourceEntry? SaveAsSource()
    {
        if (_session is null || SelectedDatabase is not { SavedSource: null } database) return null;
        var state = _session.State;
        var definition = SavedDataSources.Clone(database);
        if (definition.Connection?.FilePath is { Length: > 0 } path) definition.Connection.FilePath = state.Databases.Context().ResolvePath(path);
        definition.SavedSource = null;
        var names = new HashSet<string>(state.DataSources.Entries.Select(e => e.Source.Name), StringComparer.OrdinalIgnoreCase);
        string name = database.Name;
        for (int i = 2; names.Contains(name); i++) name = database.Name + " " + i.ToString(CultureInfo.CurrentCulture);
        SavedDataSourceEntry saved;
        try
        {
            saved = state.DataSources.Save(new SavedDataSource { Id = SavedDataSources.NewId(), Name = name, Description = database.Description, Definition = definition });
        }
        catch (SavedDataSourceException ex)
        {
            state.Report(NoticeKind.Error, ex.Message);
            return null;
        }
        var databaseName = database.Name;
        _session.Edit(document =>
        {
            if (document.PrimaryLabel.Databases.FirstOrDefault(d => d is not null && string.Equals(d.Name, databaseName, StringComparison.OrdinalIgnoreCase)) is { } target)
                target.SavedSource = new DataSourceReference { Id = saved.Source.Id, Name = saved.Source.Name };
        });
        Refresh(force: true);
        state.Report(NoticeKind.Success, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Panel_SavedAsSource, saved.Source.Name));
        return saved;
    }

    /// <summary>Verweis lösen: die Datenbank behält die Kopie (aktueller Stand der Datenquelle) und gilt nur noch für dieses Etikett.</summary>
    internal void Unlink()
    {
        if (_session is null || SelectedDatabase is not { SavedSource: not null } database) return;
        var databaseName = database.Name;
        var state = _session.State;
        _session.Edit(document =>
        {
            state.DataSources.RefreshEmbedded(document);
            if (document.PrimaryLabel.Databases.FirstOrDefault(d => d is not null && string.Equals(d.Name, databaseName, StringComparison.OrdinalIgnoreCase)) is { } target)
                target.SavedSource = null;
        });
        Refresh(force: true);
    }

    /// <summary>Ein Feld in der Liste.</summary>
    private sealed record FieldTag(DatabaseSource Database, DatabaseField Field);
}
