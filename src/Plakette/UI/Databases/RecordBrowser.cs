// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Databases;

/// <summary>
/// Datensatz-Browser: die Datensätze einer Datenbank (gefiltert und sortiert wie beim Druck) in einem Raster, mit Suche,
/// Blättern (erster, vorheriger, nächster, letzter), Zahl der Datensätze und Aktualisieren. Im Designer zeigt er höchstens
/// die Vorschau-Zahl der Datenbank und setzt den Datensatz der Vorschau; beim Druck wählt man mit Haken, Bereich oder
/// Suche die Datensätze aus.
/// </summary>
internal sealed class RecordBrowser
{
    private readonly AppState _state;
    private readonly LabelDocument _document;
    private readonly IClock _clock;
    private readonly bool _selecting;
    private readonly ComboBox _databaseBox = new() { MinWidth = 180 };
    private readonly TextBox _search = new() { PlaceholderText = DatabaseStrings.Database_Browser_Search, MinWidth = 200 };
    private readonly TextBlock _count = DatabaseUi.Text("", "caption", wrap: false);
    private readonly TextBlock _position = DatabaseUi.Text("", "caption", wrap: false);
    private readonly (Grid Box, TextBlock Text) _error = DatabaseUi.ErrorLine();
    private readonly Button _resolve = DatabaseUi.Button("");
    private readonly NumericUpDown _from = new() { Minimum = 1, Value = 1, FormatString = "0", Width = 110 };
    private readonly NumericUpDown _to = new() { Minimum = 1, Value = 1, FormatString = "0", Width = 110 };
    private readonly Dictionary<string, HashSet<int>> _chosen = new(StringComparer.OrdinalIgnoreCase);
    private LoadedDatabase? _loaded;

    private RecordBrowser(AppState state, LabelDocument document, IClock clock, bool selecting, string? database, IReadOnlyDictionary<string, IReadOnlyList<int>>? chosen)
    {
        _state = state;
        _document = document;
        _clock = clock;
        _selecting = selecting;
        Records = new RecordGrid { Selectable = selecting };
        foreach (var (name, rows) in chosen ?? new Dictionary<string, IReadOnlyList<int>>()) _chosen[name] = [.. rows];

        var sources = selecting ? DatabaseUi.Roots(document) : (document.PrimaryLabel.Databases ?? []).Where(d => d is not null).ToList();
        _databaseBox.ItemsSource = sources.Select(s => s.Name).ToList();
        _databaseBox.SelectedItem = sources.FirstOrDefault(s => string.Equals(s.Name, database, StringComparison.OrdinalIgnoreCase))?.Name ?? sources.FirstOrDefault()?.Name;
        Avalonia.Automation.AutomationProperties.SetName(_databaseBox, DatabaseStrings.Database_Browser_Database);
        _databaseBox.SelectionChanged += (_, _) => Load();
        DatabaseUi.OnEdited(_search, _ =>
        {
            Records.Search(_search.Text);
            UpdatePosition();
        });
        _search.KeyDown += OnSearchKey;
        Records.CurrentChanged += UpdatePosition;
        Records.CheckedChanged += () => UpdatePosition();

        Window = DatabaseUi.NewWindow(selecting ? DatabaseStrings.Database_Browser_SelectTitle : DatabaseStrings.Database_Browser_Title, 900, 600);
        Window.Content = Build();
        void OnChanged() => Load();
        Window.Opened += (_, _) => _state.Databases.Changed += OnChanged;
        Window.Closed += (_, _) => _state.Databases.Changed -= OnChanged;
        Load();
    }

    /// <summary>Das Fenster.</summary>
    public Window Window { get; }

    /// <summary>Das Raster (Tests).</summary>
    internal RecordGrid Records { get; }

    /// <summary>Die Suchzeile (Tests).</summary>
    internal TextBox SearchBox => _search;

    /// <summary>Wurde die Auswahl mit „Übernehmen“ bestätigt?</summary>
    public bool Accepted { get; private set; }

    /// <summary>Die gewählten Datensätze je Datenbank (nur beim Auswählen).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>> Chosen
    {
        get
        {
            Remember();
            return _chosen.Where(p => p.Value.Count > 0).ToDictionary(p => p.Key, p => (IReadOnlyList<int>)p.Value.Order().ToList(), StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Für den Designer: Datensätze ansehen, einen als Vorschau setzen.</summary>
    public static RecordBrowser ForDesigner(AppState state, LabelDocument document, IClock clock, string? database) =>
        new(state, document, clock, selecting: false, database, null);

    /// <summary>Für die Seite Drucken: Datensätze auswählen.</summary>
    public static RecordBrowser ForSelection(AppState state, LabelDocument document, IClock clock, IReadOnlyDictionary<string, IReadOnlyList<int>>? chosen) =>
        new(state, document, clock, selecting: true, null, chosen);

    /// <summary>Zeigt das Fenster modal und wartet.</summary>
    public Task ShowAsync(Visual owner) => DatabaseUi.ShowAsync(Window, owner);

    /// <summary>Übernimmt die Auswahl und schließt (Tests und Knopf).</summary>
    internal void Accept()
    {
        Remember();
        Accepted = true;
        Window.Close();
    }

    private Control Build()
    {
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(_databaseBox);
        Grid.SetColumn(_search, 1);
        _search.Margin = new Thickness(10, 0);
        top.Children.Add(_search);
        Grid.SetColumn(_count, 2);
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.Margin = new Thickness(0, 0, 10, 0);
        top.Children.Add(_count);
        var refresh = DatabaseUi.Tool("", DatabaseStrings.Database_Browser_Refresh, 14);
        refresh.Click += (_, _) => _state.Databases.Reload();
        Grid.SetColumn(refresh, 3);
        top.Children.Add(refresh);

        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (text, step, tip) in new[] { ("«", -2, DatabaseStrings.Database_Browser_First), ("‹", -1, DatabaseStrings.Database_Browser_Previous), ("›", 1, DatabaseStrings.Database_Browser_Next), ("»", 2, DatabaseStrings.Database_Browser_Last) })
        {
            var button = new Button { Content = text, FontSize = 16, Padding = new Thickness(10, 0, 10, 2) };
            button.Classes.Add("ghost");
            ToolTip.SetTip(button, tip);
            Avalonia.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => Records.Navigate(step);
            navigation.Children.Add(button);
            if (step == -1) navigation.Children.Add(_position);
        }
        _position.VerticalAlignment = VerticalAlignment.Center;
        _position.Margin = new Thickness(6, 0);

        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 10, 0, 0) };
        bottom.Children.Add(navigation);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (_selecting)
        {
            var range = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            range.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Browser_From, "caption", wrap: false));
            range.Children.Add(_from);
            range.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Browser_To, "caption", wrap: false));
            range.Children.Add(_to);
            Avalonia.Automation.AutomationProperties.SetName(_from, DatabaseStrings.Database_Browser_From);
            Avalonia.Automation.AutomationProperties.SetName(_to, DatabaseStrings.Database_Browser_To);
            var add = DatabaseUi.Button(DatabaseStrings.Database_Browser_AddRange);
            add.Click += (_, _) => Records.CheckRange((int)(_from.Value ?? 1), (int)(_to.Value ?? 1));
            range.Children.Add(add);
            var all = DatabaseUi.Button(DatabaseStrings.Database_Browser_All);
            all.Click += (_, _) => Records.CheckAll(true);
            var none = DatabaseUi.Button(DatabaseStrings.Database_Browser_None);
            none.Click += (_, _) => Records.CheckAll(false);
            range.Children.Add(all);
            range.Children.Add(none);
            Grid.SetColumn(range, 1);
            range.Margin = new Thickness(16, 0);
            bottom.Children.Add(range);
            var ok = DatabaseUi.Button(DatabaseStrings.Database_Browser_Apply, "", accent: true);
            ok.IsDefault = true;
            ok.Click += (_, _) => Accept();
            var cancel = DatabaseUi.Button(DatabaseStrings.Database_Wizard_Cancel);
            cancel.Click += (_, _) => Window.Close();
            actions.Children.Add(ok);
            actions.Children.Add(cancel);
        }
        else
        {
            var preview = DatabaseUi.Button(DatabaseStrings.Database_Browser_UseForPreview, "");
            preview.Click += (_, _) =>
            {
                if (Records.Current is { } row && _databaseBox.SelectedItem is string name) _state.Databases.SetPreviewRecord(name, row.Index);
            };
            var close = DatabaseUi.Button(DatabaseStrings.Database_Browser_Close, accent: true);
            close.IsDefault = true;
            close.Click += (_, _) => Window.Close();
            actions.Children.Add(preview);
            actions.Children.Add(close);
        }
        Grid.SetColumn(actions, 2);
        bottom.Children.Add(actions);

        _resolve.IsVisible = false;
        _resolve.Click += async (_, _) =>
        {
            if (_loaded is { } loaded) await DatabaseUi.ResolveAsync(_state, Window, loaded);
        };
        var problem = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };
        problem.Children.Add(_error.Box);
        problem.Children.Add(_resolve);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(problem, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(problem);
        root.Children.Add(bottom);
        var frame = new Border { Child = Records, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        frame.SetResource(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        root.Children.Add(frame);
        return root;
    }

    /// <summary>Lädt die gewählte Datenbank aus dem Zwischenspeicher (oder zeigt „wird geladen“).</summary>
    private void Load()
    {
        Remember();
        var name = _databaseBox.SelectedItem as string;
        var data = _state.Databases.Data(_document, DatabaseUi.DefaultValues(_document, _clock));
        _loaded = name is not null && data?.Databases.TryGetValue(name, out var loaded) == true ? loaded : null;
        if (data is null)
        {
            _error.Show(null);
            _resolve.IsVisible = false;
            _count.Text = DatabaseStrings.Database_Browser_Loading;
            Records.Show(RecordSet.Empty);
            return;
        }
        if (_loaded is null || _loaded.Records is not { } records)
        {
            _error.Show(_loaded?.Error ?? (name is null ? DatabaseStrings.Database_Browser_NoDatabase : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_NotOpened, name)));
            var label = _loaded is null ? null : DatabaseUi.ResolveLabel(_loaded);
            _resolve.Content = label;
            _resolve.IsVisible = label is not null;
            _count.Text = "";
            Records.Show(RecordSet.Empty);
            UpdatePosition();
            return;
        }
        _error.Show(null);
        _resolve.IsVisible = false;
        int limit = _selecting ? int.MaxValue : Math.Max(1, _loaded.Source.PreviewLimit);
        var shown = records.Count > limit ? new RecordSet(records.Columns, records.Rows.Take(limit).ToList(), truncated: true) : records;
        Records.Show(shown, _chosen.GetValueOrDefault(_loaded.Source.Name));
        Records.Search(_search.Text);
        _count.Text = shown.Truncated
            ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Browser_CountLimited, shown.Count, records.Count)
            : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Browser_Count, records.Count);
        _from.Maximum = _to.Maximum = Math.Max(1, records.Count);
        _to.Value = Math.Max(1, records.Count);
        if (!_selecting && _state.Databases.PreviewRecords.TryGetValue(_loaded.Source.Name, out var preview)) Records.SelectIndex(preview);
        UpdatePosition();
    }

    /// <summary>Merkt die Haken der gezeigten Datenbank.</summary>
    private void Remember()
    {
        if (!_selecting || _loaded?.Records is null) return;
        _chosen[_loaded.Source.Name] = Records.Rows.Where(r => r.Checked).Select(r => r.Index).ToHashSet();
    }

    private void UpdatePosition()
    {
        int count = Records.Visible.Count;
        int at = Records.Current is { } row ? Records.Visible.ToList().IndexOf(row) + 1 : 0;
        _position.Text = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Browser_Position, at, count);
        if (_selecting)
        {
            int chosen = Records.Rows.Count(r => r.Checked);
            _position.Text += " · " + string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Browser_Checked, chosen);
        }
    }

    /// <summary>Enter in der Suche: genau ein Treffer wird markiert (beim Auswählen angehakt) – Nachschlagen per Scan.</summary>
    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var visible = Records.Visible;
        if (visible.Count == 0) return;
        Records.SelectIndex(visible[0].Index);
        if (_selecting && visible.Count == 1) visible[0].Checked = true;
    }
}
