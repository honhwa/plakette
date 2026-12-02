// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Resources;

namespace Plakette.UI.Databases;

/// <summary>Seiten Daten (Vorschau, Filter, Sortierung, SQL, Suche und Verknüpfung), Kopien je Datensatz, Objekte, Verwendung.</summary>
internal sealed partial class DatabaseWizard
{
    private RecordGrid _dataPreview = new() { Height = 300 };
    private TextBlock _dataStatus = DatabaseUi.Text("", "caption");
    private TextBox _sql = NewSqlBox();
    private StackPanel _filterHost = new();
    private StackPanel _sortRows = new() { Spacing = 4 };

    private static TextBox NewSqlBox() => new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace") };
    private TabControl? _tabs;

    /// <summary>Die Datenvorschau (Tests).</summary>
    internal RecordGrid DataPreview => _dataPreview;

    /// <summary>Der SQL-Text des Registers „SQL“ (Tests).</summary>
    internal string SqlText => _sql.Text ?? "";

    /// <summary>Die Register der Seite Daten (Tests).</summary>
    internal TabControl? DataTabs => _tabs;

    private List<string> FieldNames() => SqlQueryBuilder.AllFields(Source).Where(f => f.Include).Select(f => f.Name).ToList();

    // ================= Daten =================

    private Control DataPage()
    {
        // Je Seite neue Steuerelemente: ein Element kann nur in einem Baum hängen
        _dataPreview = new RecordGrid { Height = 300, VerticalAlignment = VerticalAlignment.Top };
        _dataStatus = DatabaseUi.Text("", "caption");
        _sql = NewSqlBox();
        _filterHost = new StackPanel();
        _sortRows = new StackPanel { Spacing = 4 };
        _tabs = new TabControl();
        var search = new TextBox { PlaceholderText = DatabaseStrings.Database_Browser_Search, Margin = new Thickness(0, 0, 0, 8) };
        DatabaseUi.OnEdited(search, _ => _dataPreview.Search(search.Text));
        var data = new DockPanel();
        DockPanel.SetDock(search, Dock.Top);
        DockPanel.SetDock(_dataStatus, Dock.Top);
        data.Children.Add(search);
        data.Children.Add(_dataStatus);
        var frame = new Border { Child = _dataPreview, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        frame.SetResource(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        data.Children.Add(frame);

        _tabs.Items.Add(new TabItem { Header = DatabaseStrings.Database_Tab_Data, Content = data });
        _tabs.Items.Add(new TabItem { Header = DatabaseStrings.Database_Tab_Filter, Content = FilterTab() });
        _tabs.Items.Add(new TabItem { Header = DatabaseStrings.Database_Tab_Sort, Content = SortTab() });
        _tabs.Items.Add(new TabItem { Header = DatabaseStrings.Database_Tab_Sql, Content = SqlTab() });
        _tabs.Items.Add(new TabItem { Header = DatabaseStrings.Database_Tab_Search, Content = SearchTab() });
        _tabs.SelectionChanged += (_, _) => RefreshData();
        RefreshData();
        return _tabs;
    }

    /// <summary>Datenvorschau und SQL neu (nach jeder Änderung an Filter, Sortierung, Begrenzung).</summary>
    internal void RefreshData()
    {
        try
        {
            var query = DatabaseReader.Query(Source, Values(), Source.PreviewLimit, CultureInfo.CurrentCulture);
            _sql.Text = query is null
                ? DatabaseStrings.Database_Sql_File
                : query.Text + (query.Parameters.Count == 0 ? "" : Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine,
                    query.Parameters.Select(p => string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Sql_Parameter, p.Name, p.Value ?? "NULL"))));
        }
        catch (DatabaseException ex)
        {
            _sql.Text = ex.Message;
        }
        if (FilterProblem(Source.Filter) is { } problem)
        {
            _dataStatus.Text = problem;
            return;
        }
        _dataStatus.Text = DatabaseStrings.Database_Browser_Loading;
        var source = Clone(Source);
        var context = Context();
        var values = Values();
        Run(ct => DatabaseReader.Read(source, context, values, Math.Max(1, source.PreviewLimit), ct), records =>
        {
            _dataPreview.Show(records);
            _dataStatus.Text = records.Truncated
                ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Data_Limited, records.Count)
                : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Browser_Count, records.Count);
        }, message =>
        {
            _dataPreview.Show(RecordSet.Empty);
            _dataStatus.Text = message;
        });
    }

    // ================= Filter =================

    private Control FilterTab()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var enabled = new CheckBox { Content = DatabaseStrings.Database_Filter_Enable, IsChecked = Source.Filter is not null };
        enabled.IsCheckedChanged += (_, _) =>
        {
            Source.Filter = enabled.IsChecked == true ? Source.Filter ?? new FilterGroup() : null;
            BuildFilter();
            RefreshData();
        };
        panel.Children.Add(enabled);
        panel.Children.Add(Hint(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Filter_Hint, ExampleVariable)));
        panel.Children.Add(_filterHost);
        BuildFilter();
        return panel;
    }

    private void BuildFilter()
    {
        _filterHost.Children.Clear();
        if (Source.Filter is { } root) _filterHost.Children.Add(GroupEditor(root, null, 0));
    }

    private static readonly FilterOperator[] Operators = Enum.GetValues<FilterOperator>();
    private static readonly FilterLogic[] Logics = Enum.GetValues<FilterLogic>();

    private static string OperatorName(FilterOperator op) => op switch
    {
        FilterOperator.Equal => "=",
        FilterOperator.NotEqual => "<>",
        FilterOperator.Greater => ">",
        FilterOperator.GreaterOrEqual => ">=",
        FilterOperator.Less => "<",
        FilterOperator.LessOrEqual => "<=",
        FilterOperator.Like => DatabaseStrings.Database_Filter_Like,
        FilterOperator.IsEmpty => DatabaseStrings.Database_Filter_IsEmpty,
        _ => DatabaseStrings.Database_Filter_IsNotEmpty,
    };

    private static string LogicName(FilterLogic logic) => logic switch
    {
        FilterLogic.Or => DatabaseStrings.Database_Filter_Or,
        FilterLogic.Xor => DatabaseStrings.Database_Filter_Xor,
        _ => DatabaseStrings.Database_Filter_And,
    };

    /// <summary>Eine Filtergruppe: Verknüpfung, NICHT, Bedingungen, Untergruppen (verschachtelt, eingerückt).</summary>
    private Control GroupEditor(FilterGroup group, FilterGroup? parent, int depth)
    {
        var box = new Border { BorderThickness = new Thickness(depth == 0 ? 0 : 1, 0, 0, 0), Padding = new Thickness(depth == 0 ? 0 : 12, 4, 0, 4), Margin = new Thickness(0, 4, 0, 4) };
        box.SetResource(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        var panel = new StackPanel { Spacing = 4 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var logic = new ComboBox { ItemsSource = Logics.Select(LogicName).ToList(), SelectedIndex = Array.IndexOf(Logics, group.Logic), MinWidth = 260 };
        Avalonia.Automation.AutomationProperties.SetName(logic, DatabaseStrings.Database_Filter_Logic);
        logic.SelectionChanged += (_, _) => { group.Logic = Logics[Math.Max(0, logic.SelectedIndex)]; RefreshData(); };
        var negate = new CheckBox { Content = DatabaseStrings.Database_Filter_Negate, IsChecked = group.Negate };
        negate.IsCheckedChanged += (_, _) => { group.Negate = negate.IsChecked == true; RefreshData(); };
        head.Children.Add(logic);
        head.Children.Add(negate);
        if (parent is not null)
        {
            var remove = DatabaseUi.Tool("", DatabaseStrings.Database_Filter_RemoveGroup);
            remove.Click += (_, _) => { parent.Groups.Remove(group); BuildFilter(); RefreshData(); };
            head.Children.Add(remove);
        }
        panel.Children.Add(head);
        foreach (var condition in group.Conditions.ToList()) panel.Children.Add(ConditionEditor(group, condition));
        foreach (var child in group.Groups.ToList()) panel.Children.Add(GroupEditor(child, group, depth + 1));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var addCondition = DatabaseUi.Button(DatabaseStrings.Database_Filter_AddCondition, "");
        addCondition.Click += (_, _) => { group.Conditions.Add(new FilterCondition { Field = FieldNames().FirstOrDefault() ?? "" }); BuildFilter(); RefreshData(); };
        var addGroup = DatabaseUi.Button(DatabaseStrings.Database_Filter_AddGroup, "");
        addGroup.IsEnabled = depth < 31;
        addGroup.Click += (_, _) => { group.Groups.Add(new FilterGroup { Logic = FilterLogic.Or }); BuildFilter(); };
        buttons.Children.Add(addCondition);
        buttons.Children.Add(addGroup);
        panel.Children.Add(buttons);
        box.Child = panel;
        return box;
    }

    private Control ConditionEditor(FilterGroup group, FilterCondition condition)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("180,150,*,Auto") };
        var names = FieldNames();
        var field = new ComboBox { ItemsSource = names, SelectedItem = names.FirstOrDefault(n => string.Equals(n, condition.Field, StringComparison.OrdinalIgnoreCase)), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 6, 0), PlaceholderText = DatabaseStrings.Database_Filter_ChooseField };
        Avalonia.Automation.AutomationProperties.SetName(field, DatabaseStrings.Database_Filter_Field);
        field.SelectionChanged += (_, _) => { condition.Field = field.SelectedItem as string ?? ""; RefreshData(); };
        var op = new ComboBox { ItemsSource = Operators.Select(OperatorName).ToList(), SelectedIndex = Array.IndexOf(Operators, condition.Operator), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 6, 0) };
        Avalonia.Automation.AutomationProperties.SetName(op, DatabaseStrings.Database_Filter_Operator);
        var value = new TextBox { Text = condition.Value, PlaceholderText = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Filter_ValueHint, ExampleVariable) };
        Avalonia.Automation.AutomationProperties.SetName(value, DatabaseStrings.Database_Filter_Value);
        op.SelectionChanged += (_, _) =>
        {
            condition.Operator = Operators[Math.Max(0, op.SelectedIndex)];
            value.IsEnabled = condition.Operator is not (FilterOperator.IsEmpty or FilterOperator.IsNotEmpty);
            RefreshData();
        };
        value.IsEnabled = condition.Operator is not (FilterOperator.IsEmpty or FilterOperator.IsNotEmpty);
        value.LostFocus += (_, _) => RefreshData();
        DatabaseUi.OnEdited(value, _ => condition.Value = value.Text ?? "");
        var remove = DatabaseUi.Tool("", DatabaseStrings.Database_Filter_RemoveCondition);
        remove.Click += (_, _) => { group.Conditions.Remove(condition); BuildFilter(); RefreshData(); };
        Control[] cells = [field, op, value, remove];
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            row.Children.Add(cells[i]);
        }
        return row;
    }

    // ================= Sortierung =================

    private Control SortTab()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(Hint(DatabaseStrings.Database_Sort_Hint));
        panel.Children.Add(_sortRows);
        var add = DatabaseUi.Button(DatabaseStrings.Database_Sort_Add, "");
        add.Margin = new Thickness(0, 8, 0, 0);
        add.Click += (_, _) => { Source.Sort.Add(new SortField { Field = FieldNames().FirstOrDefault() ?? "" }); BuildSort(); RefreshData(); };
        panel.Children.Add(add);
        BuildSort();
        return panel;
    }

    private void BuildSort()
    {
        _sortRows.Children.Clear();
        var names = FieldNames();
        foreach (var sort in Source.Sort.ToList())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var field = new ComboBox { ItemsSource = names, SelectedItem = names.FirstOrDefault(n => string.Equals(n, sort.Field, StringComparison.OrdinalIgnoreCase)), MinWidth = 200 };
            Avalonia.Automation.AutomationProperties.SetName(field, DatabaseStrings.Database_Filter_Field);
            field.SelectionChanged += (_, _) => { sort.Field = field.SelectedItem as string ?? ""; RefreshData(); };
            var descending = new CheckBox { Content = DatabaseStrings.Database_Sort_Descending, IsChecked = sort.Descending };
            descending.IsCheckedChanged += (_, _) => { sort.Descending = descending.IsChecked == true; RefreshData(); };
            var remove = DatabaseUi.Tool("", DatabaseStrings.Database_Sort_Remove);
            remove.Click += (_, _) => { Source.Sort.Remove(sort); BuildSort(); RefreshData(); };
            row.Children.Add(field);
            row.Children.Add(descending);
            row.Children.Add(remove);
            _sortRows.Children.Add(row);
        }
    }

    // ================= SQL, Suche, Verknüpfung =================

    private Control SqlTab()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(Hint(DatabaseStrings.Database_Sql_Hint));
        panel.Children.Add(_sql);
        Avalonia.Automation.AutomationProperties.SetName(_sql, DatabaseStrings.Database_Tab_Sql);
        return panel;
    }

    private Control SearchTab()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var names = FieldNames();
        var none = DatabaseStrings.Database_Search_None;
        var search = new ComboBox { ItemsSource = names.Prepend(none).ToList(), MinWidth = 220 };
        search.SelectedItem = names.FirstOrDefault(n => string.Equals(n, Source.SearchField, StringComparison.OrdinalIgnoreCase)) ?? none;
        search.SelectionChanged += (_, _) => Source.SearchField = search.SelectedItem is string s && s != none ? s : null;
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Search_Field, search, DatabaseStrings.Database_Search_Hint));

        var limit = new NumericUpDown { Minimum = 1, Maximum = 1_000_000, Value = Source.PreviewLimit, FormatString = "0", Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        limit.ValueChanged += (_, _) => Source.PreviewLimit = (int)(limit.Value ?? 1000);
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Search_PreviewLimit, limit, DatabaseStrings.Database_Search_PreviewLimitHint));

        // Verknüpfung als Detail einer anderen Datenbank (Schlüsselfelder)
        panel.Children.Add(Separator());
        panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Link_Title, "bodyStrong"));
        panel.Children.Add(Hint(DatabaseStrings.Database_Link_Hint));
        var others = (_session.CurrentLabel.Databases ?? []).Where(d => d is not null && !string.Equals(d.Name, _originalName, StringComparison.OrdinalIgnoreCase)).ToList();
        var master = new ComboBox { ItemsSource = others.Select(o => o.Name).Prepend(none).ToList(), MinWidth = 220, SelectedItem = others.FirstOrDefault(o => string.Equals(o.Name, _link?.Master, StringComparison.OrdinalIgnoreCase))?.Name ?? none };
        var masterField = new ComboBox { MinWidth = 220 };
        var detailField = new ComboBox { MinWidth = 220, ItemsSource = names, SelectedItem = names.FirstOrDefault(n => string.Equals(n, _link?.DetailField, StringComparison.OrdinalIgnoreCase)) };
        void SyncMaster()
        {
            var chosen = others.FirstOrDefault(o => string.Equals(o.Name, master.SelectedItem as string, StringComparison.OrdinalIgnoreCase));
            var fields = chosen is null ? [] : SqlQueryBuilder.AllFields(chosen).Where(f => f.Include).Select(f => f.Name).ToList();
            masterField.ItemsSource = fields;
            masterField.SelectedItem = fields.FirstOrDefault(f => string.Equals(f, _link?.MasterField, StringComparison.OrdinalIgnoreCase));
            masterField.IsEnabled = detailField.IsEnabled = chosen is not null;
            if (chosen is null) _link = null;
            else
            {
                _link ??= new DatabaseLink();
                _link.Master = chosen.Name;
            }
        }
        master.SelectionChanged += (_, _) => SyncMaster();
        masterField.SelectionChanged += (_, _) => { if (_link is not null) _link.MasterField = masterField.SelectedItem as string ?? ""; };
        detailField.SelectionChanged += (_, _) => { if (_link is not null) _link.DetailField = detailField.SelectedItem as string ?? ""; };
        SyncMaster();
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Link_Master, master));
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Link_MasterField, masterField));
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Link_DetailField, detailField));
        return panel;
    }

    /// <summary>Verknüpfung als Detail (Tests).</summary>
    internal void SetLink(string master, string masterField, string detailField) =>
        _link = new DatabaseLink { Master = master, MasterField = masterField, DetailField = detailField };

    // ================= Kopien je Datensatz, Auswahl =================

    private Control CopiesPage()
    {
        var r = Source.Records ??= new RecordSelection();
        var panel = new StackPanel();
        var names = FieldNames();
        var copiesTemplate = Template.Parse(r.CopiesPerRecord);
        string? fromField = copiesTemplate.Parts.Count == 1 && copiesTemplate.Parts[0].IsPlaceholder && copiesTemplate.Parts[0].Text.StartsWith(Source.Name + ".", StringComparison.OrdinalIgnoreCase)
            ? copiesTemplate.Parts[0].Text[(Source.Name.Length + 1)..] : null;
        bool isNumber = int.TryParse(r.CopiesPerRecord, NumberStyles.None, CultureInfo.InvariantCulture, out var fixedCopies);

        var fixedRadio = new RadioButton { Content = DatabaseStrings.Database_Copies_Fixed, GroupName = "copies", IsChecked = isNumber };
        var number = new NumericUpDown { Minimum = 0, Maximum = Core.Zpl.ZplWriter.MaxQuantity, Value = isNumber ? fixedCopies : 1, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(28, 0, 0, 8) };
        var fieldRadio = new RadioButton { Content = DatabaseStrings.Database_Copies_FromField, GroupName = "copies", IsChecked = fromField is not null };
        var field = new ComboBox { ItemsSource = names, SelectedItem = names.FirstOrDefault(n => string.Equals(n, fromField, StringComparison.OrdinalIgnoreCase)), MinWidth = 220, Margin = new Thickness(28, 0, 0, 8) };
        var templateRadio = new RadioButton { Content = DatabaseStrings.Database_Copies_FromSource, GroupName = "copies", IsChecked = !isNumber && fromField is null };
        var template = new TextBox { Text = !isNumber && fromField is null ? r.CopiesPerRecord : "", PlaceholderText = "{Menge}", Margin = new Thickness(28, 0, 0, 8) };
        Avalonia.Automation.AutomationProperties.SetName(number, DatabaseStrings.Database_Copies_Fixed);
        Avalonia.Automation.AutomationProperties.SetName(field, DatabaseStrings.Database_Copies_FromField);
        Avalonia.Automation.AutomationProperties.SetName(template, DatabaseStrings.Database_Copies_FromSource);
        void Sync()
        {
            number.IsEnabled = fixedRadio.IsChecked == true;
            field.IsEnabled = fieldRadio.IsChecked == true;
            template.IsEnabled = templateRadio.IsChecked == true;
            if (fixedRadio.IsChecked == true) r.CopiesPerRecord = ((int)(number.Value ?? 1)).ToString(CultureInfo.InvariantCulture);
            else if (fieldRadio.IsChecked == true && field.SelectedItem is string name) r.CopiesPerRecord = Template.Placeholder(PendingName() + "." + name);
            else if (templateRadio.IsChecked == true && !string.IsNullOrWhiteSpace(template.Text)) r.CopiesPerRecord = template.Text.Trim();
        }
        foreach (var radio in new[] { fixedRadio, fieldRadio, templateRadio }) radio.IsCheckedChanged += (_, _) => Sync();
        number.ValueChanged += (_, _) => Sync();
        field.SelectionChanged += (_, _) => Sync();
        DatabaseUi.OnEdited(template, _ => Sync());
        panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Copies_Title, "bodyStrong"));
        panel.Children.Add(Hint(DatabaseStrings.Database_Copies_Hint));
        panel.Children.Add(fixedRadio);
        panel.Children.Add(number);
        panel.Children.Add(fieldRadio);
        panel.Children.Add(field);
        panel.Children.Add(templateRadio);
        panel.Children.Add(template);
        var changeable = new CheckBox { Content = DatabaseStrings.Database_Copies_Changeable, IsChecked = r.CopiesChangeableAtPrint };
        changeable.IsCheckedChanged += (_, _) => r.CopiesChangeableAtPrint = changeable.IsChecked == true;
        var same = new CheckBox { Content = DatabaseStrings.Database_Copies_SameRecord, IsChecked = r.SameRecordForJob };
        same.IsCheckedChanged += (_, _) => r.SameRecordForJob = same.IsChecked == true;
        panel.Children.Add(changeable);
        panel.Children.Add(same);
        panel.Children.Add(Separator());

        var modes = Enum.GetValues<RecordSelectionMode>();
        var mode = new ComboBox { ItemsSource = modes.Select(ModeName).ToList(), SelectedIndex = Array.IndexOf(modes, r.Mode), MinWidth = 260 };
        mode.SelectionChanged += (_, _) => r.Mode = modes[Math.Max(0, mode.SelectedIndex)];
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Records_Mode, mode));
        var show = new CheckBox { Content = DatabaseStrings.Database_Records_ShowAtPrint, IsChecked = r.ShowAtPrint };
        show.IsCheckedChanged += (_, _) => r.ShowAtPrint = show.IsChecked == true;
        panel.Children.Add(show);
        var skip = new NumericUpDown { Minimum = 0, Maximum = 10_000_000, Value = r.Skip, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        skip.ValueChanged += (_, _) => r.Skip = (int)(skip.Value ?? 0);
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Records_Skip, skip));
        panel.Children.Add(Separator());

        var collect = new CheckBox { Content = DatabaseStrings.Database_Collect_Enable, IsChecked = r.Collect is not null };
        var collectPanel = new StackPanel { Margin = new Thickness(28, 4, 0, 0), IsEnabled = r.Collect is not null };
        var limit = new NumericUpDown { Minimum = 0, Maximum = 100_000, Value = r.Collect?.Limit ?? 0, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        var delimiter = new TextBox { Text = r.Collect?.Delimiter ?? ", ", Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        var span = new CheckBox { Content = DatabaseStrings.Database_Collect_Span, IsChecked = r.Collect?.SpanLabels ?? false };
        void SyncCollect()
        {
            collectPanel.IsEnabled = collect.IsChecked == true;
            r.Collect = collect.IsChecked == true
                ? new CollectRecords { Limit = limit.Value is > 0 ? (int)limit.Value : null, Delimiter = delimiter.Text ?? "", SpanLabels = span.IsChecked == true }
                : null;
        }
        collect.IsCheckedChanged += (_, _) => SyncCollect();
        limit.ValueChanged += (_, _) => SyncCollect();
        DatabaseUi.OnEdited(delimiter, _ => SyncCollect());
        span.IsCheckedChanged += (_, _) => SyncCollect();
        collectPanel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Collect_Limit, limit, DatabaseStrings.Database_Collect_LimitHint));
        collectPanel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Collect_Delimiter, delimiter));
        collectPanel.Children.Add(span);
        panel.Children.Add(collect);
        panel.Children.Add(collectPanel);
        return panel;
    }

    /// <summary>Der Name, den die Datenbank bekommen wird (für Platzhalter wie „{Artikel.Menge}“).</summary>
    private string PendingName()
    {
        if (!string.IsNullOrWhiteSpace(Source.Name)) return Source.Name;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in _session.Variables) if (v is not null) taken.Add(v.Name);
        foreach (var d in _session.CurrentLabel.Databases ?? []) if (d is not null) taken.Add(d.Name);
        Source.Name = DatabaseSchema.DatabaseNameFor(Source.Tables.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Name))?.Name ?? Source.Connection.FilePath ?? Source.Connection.Dsn ?? Source.Connection.Database, taken);
        return Source.Name;
    }

    internal static string ModeName(RecordSelectionMode mode) => mode switch
    {
        RecordSelectionMode.First => DatabaseStrings.Database_Mode_First,
        RecordSelectionMode.Last => DatabaseStrings.Database_Mode_Last,
        RecordSelectionMode.Selected => DatabaseStrings.Database_Mode_Selected,
        RecordSelectionMode.SingleSelected => DatabaseStrings.Database_Mode_SingleSelected,
        _ => DatabaseStrings.Database_Mode_All,
    };

    // ================= Objekte, Verwendung =================

    private Control ObjectsPage()
    {
        var panel = new StackPanel { Spacing = 8 };
        var name = new TextBox { Text = string.IsNullOrWhiteSpace(Source.Name) ? PendingName() : Source.Name };
        DatabaseUi.OnEdited(name, _ => Source.Name = (name.Text ?? "").Trim());
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Objects_Name, name, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Objects_NameHint, Template.Placeholder(DatabaseStrings.Database_Field_Name + "." + DatabaseStrings.Database_Filter_Field))));
        var create = new RadioButton { Content = DatabaseStrings.Database_Objects_Create, GroupName = "objects", IsChecked = _createObjects };
        var none = new RadioButton { Content = DatabaseStrings.Database_Objects_None, GroupName = "objects", IsChecked = !_createObjects };
        create.IsCheckedChanged += (_, _) => _createObjects = create.IsChecked == true;
        panel.Children.Add(create);
        panel.Children.Add(none);
        panel.Children.Add(Hint(DatabaseStrings.Database_Objects_Hint));
        return panel;
    }

    /// <summary>Je Feld ein Textobjekt anlegen (Tests)?</summary>
    internal bool CreateObjects
    {
        get => _createObjects;
        set => _createObjects = value;
    }

    private Control UsagePage()
    {
        var panel = new StackPanel { Spacing = 6 };
        var name = new TextBox { Text = Source.Name };
        DatabaseUi.OnEdited(name, _ => Source.Name = (name.Text ?? "").Trim());
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Objects_Name, name, DatabaseStrings.Database_Usage_RenameHint));
        var usages = Usages(_session.View)
            .Where(u => u.Reference.IndexOf('.', StringComparison.Ordinal) is var dot and > 0 && string.Equals(u.Reference[..dot], _originalName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Usage_Title, "bodyStrong"));
        if (usages.Count == 0) panel.Children.Add(Hint(DatabaseStrings.Database_Usage_None));
        foreach (var (reference, where) in usages.Distinct())
            panel.Children.Add(DatabaseUi.Text(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Usage_Item, Template.Placeholder(reference), where)));
        foreach (var link in (_session.CurrentLabel.DatabaseLinks ?? []).Where(l => l is not null && (string.Equals(l.Master, _originalName, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Detail, _originalName, StringComparison.OrdinalIgnoreCase))))
            panel.Children.Add(DatabaseUi.Text(string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Usage_Link, link.Master, link.MasterField, link.Detail, link.DetailField)));
        return panel;
    }
}
