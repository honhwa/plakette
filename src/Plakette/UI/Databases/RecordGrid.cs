// SPDX-License-Identifier: MIT
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Data.Databases;

namespace Plakette.UI.Databases;

/// <summary>Ein Datensatz in der Tabelle: Index in den gefilterten Datensätzen, Werte, angehakt.</summary>
internal sealed class RecordRow : INotifyPropertyChanged
{
    private bool _checked;

    public RecordRow(int index, string?[] values)
    {
        Index = index;
        Values = values;
    }

    /// <summary>Index in den Datensätzen (0-basiert).</summary>
    public int Index { get; }

    /// <summary>Nummer zur Anzeige (1-basiert).</summary>
    public string Number => (Index + 1).ToString(CultureInfo.CurrentCulture);

    /// <summary>Die Werte je Spalte.</summary>
    public string?[] Values { get; }

    /// <summary>Zum Druck ausgewählt.</summary>
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Checked)));
        }
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Datensatz-Raster: Kopfzeile mit den Feldern, darunter die Datensätze virtualisiert (auch große Tabellen bleiben
/// flüssig), optional mit Haken zum Auswählen, Suche über alle Spalten und Blättern (erster, vorheriger, nächster,
/// letzter).
/// </summary>
internal sealed class RecordGrid : UserControl
{
    private const double NumberWidth = 52;
    private const double CheckWidth = 34;
    private readonly Grid _header = new();
    private readonly ListBox _list = new();
    private readonly ScrollViewer _scroller;
    private List<RecordRow> _rows = [];
    private double[] _widths = [];
    private string _search = "";

    public RecordGrid()
    {
        _list.Classes.Add("table");
        _list.SelectionMode = SelectionMode.Single;
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _list.SelectionChanged += (_, _) => CurrentChanged?.Invoke();
        var panel = new DockPanel();
        var headerBorder = new Border { Child = _header, Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 0, 0, 1) };
        headerBorder.SetResource(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        DockPanel.SetDock(headerBorder, Dock.Top);
        panel.Children.Add(headerBorder);
        panel.Children.Add(_list);
        _scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel,
        };
        Content = _scroller;
    }

    /// <summary>Mit Haken zum Auswählen.</summary>
    public bool Selectable { get; set; }

    /// <summary>Haken oder aktueller Datensatz geändert.</summary>
    public event Action? CurrentChanged;

    /// <summary>Ein Haken wurde gesetzt oder entfernt.</summary>
    public event Action? CheckedChanged;

    /// <summary>Die Datensätze (alle, auch die von der Suche ausgeblendeten).</summary>
    public IReadOnlyList<RecordRow> Rows => _rows;

    /// <summary>Die sichtbaren Datensätze (nach der Suche).</summary>
    public IReadOnlyList<RecordRow> Visible => (_list.ItemsSource as IReadOnlyList<RecordRow>) ?? [];

    /// <summary>Der aktuelle Datensatz (Zeile markiert); null = keiner.</summary>
    public RecordRow? Current => _list.SelectedItem as RecordRow;

    /// <summary>Die Liste (Tests).</summary>
    internal ListBox List => _list;

    /// <summary>Zeigt die Datensätze; <paramref name="checkedRows"/> sind angehakt.</summary>
    public void Show(RecordSet records, IEnumerable<int>? checkedRows = null)
    {
        var chosen = checkedRows?.ToHashSet() ?? [];
        foreach (var old in _rows) old.PropertyChanged -= OnRowChanged;
        _rows = records.Rows.Select((values, i) => new RecordRow(i, values) { Checked = chosen.Contains(i) }).ToList();
        foreach (var row in _rows) row.PropertyChanged += OnRowChanged;
        _widths = records.Columns.Select((c, i) => ColumnWidth(c, records, i)).ToArray();
        BuildHeader(records.Columns);
        _list.ItemTemplate = new FuncDataTemplate<RecordRow>((row, _) => Row(row), supportsRecycling: false);
        ApplySearch();
    }

    /// <summary>Zeigt nur Datensätze, in denen ein Wert den Text enthält (ohne Groß-/Kleinschreibung); leer = alle.</summary>
    public void Search(string? text)
    {
        _search = (text ?? "").Trim();
        ApplySearch();
    }

    /// <summary>Blättert: −2 = erster, −1 = vorheriger, +1 = nächster, +2 = letzter.</summary>
    public void Navigate(int step)
    {
        int count = Visible.Count;
        if (count == 0) return;
        int at = _list.SelectedIndex;
        at = step switch
        {
            -2 => 0,
            2 => count - 1,
            _ => Math.Clamp((at < 0 ? (step > 0 ? -1 : count) : at) + step, 0, count - 1),
        };
        _list.SelectedIndex = at;
        _list.ScrollIntoView(at);
    }

    /// <summary>Markiert den Datensatz mit diesem Index (und blättert dorthin).</summary>
    public void SelectIndex(int index)
    {
        var row = Visible.FirstOrDefault(r => r.Index == index);
        _list.SelectedItem = row;
        if (row is not null) _list.ScrollIntoView(row);
    }

    /// <summary>Hakt alle sichtbaren Datensätze an bzw. ab.</summary>
    public void CheckAll(bool value)
    {
        foreach (var row in Visible) row.Checked = value;
    }

    /// <summary>Hakt die Datensätze <paramref name="from"/> … <paramref name="to"/> an (1-basiert, wie angezeigt).</summary>
    public void CheckRange(int from, int to)
    {
        foreach (var row in _rows) if (row.Index + 1 >= from && row.Index + 1 <= to) row.Checked = true;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e) => CheckedChanged?.Invoke();

    private void ApplySearch()
    {
        var current = Current;
        IReadOnlyList<RecordRow> visible = _search.Length == 0 ? _rows
            : _rows.Where(r => r.Values.Any(v => v is not null && v.Contains(_search, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _list.ItemsSource = visible;
        if (current is not null && visible.Contains(current)) _list.SelectedItem = current;
    }

    private static double ColumnWidth(string column, RecordSet records, int index)
    {
        int longest = column.Length;
        foreach (var row in records.Rows.Take(200))
            if (index < row.Length && row[index] is { } value) longest = Math.Max(longest, Math.Min(value.Length, 40));
        return Math.Clamp(longest * 7.5 + 20, 64, 320);
    }

    private ColumnDefinitions Definitions()
    {
        var definitions = new ColumnDefinitions();
        if (Selectable) definitions.Add(new ColumnDefinition(CheckWidth, GridUnitType.Pixel));
        definitions.Add(new ColumnDefinition(NumberWidth, GridUnitType.Pixel));
        foreach (var width in _widths) definitions.Add(new ColumnDefinition(width, GridUnitType.Pixel));
        return definitions;
    }

    private void BuildHeader(IReadOnlyList<string> columns)
    {
        _header.ColumnDefinitions = Definitions();
        _header.Children.Clear();
        int offset = Selectable ? 1 : 0;
        Add(_header, Cell("#", strong: true), offset);
        for (int i = 0; i < columns.Count; i++) Add(_header, Cell(columns[i], strong: true), offset + 1 + i);
    }

    private Control Row(RecordRow? row)
    {
        if (row is null) return new Grid();
        var grid = new Grid { ColumnDefinitions = Definitions(), Margin = new Thickness(0, 1) };
        int offset = 0;
        if (Selectable)
        {
            var check = new CheckBox { MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            check.Bind(ToggleButton.IsCheckedProperty, new Binding(nameof(RecordRow.Checked)) { Source = row, Mode = BindingMode.TwoWay });
            AutomationProperties.SetName(check, row.Number);
            Add(grid, check, 0);
            offset = 1;
        }
        var number = Cell(row.Number, strong: false);
        number.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Add(grid, number, offset);
        for (int i = 0; i < _widths.Length; i++) Add(grid, Cell(i < row.Values.Length ? row.Values[i] ?? "" : "", strong: false), offset + 1 + i);
        return grid;
    }

    private static TextBlock Cell(string text, bool strong)
    {
        var cell = new TextBlock
        {
            Text = text.ReplaceLineEndings(" "),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
        };
        ToolTip.SetTip(cell, text.Length > 20 ? text : null);
        return cell;
    }

    private static void Add(Grid grid, Control control, int column)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }
}
