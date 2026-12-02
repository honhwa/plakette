// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Symbols;
using TextBlock = Avalonia.Controls.TextBlock;

namespace Plakette.UI.Designer;

/// <summary>Wahl in der Symbolbibliothek: Symbol, Kantenlänge in mm und Darstellung.</summary>
/// <param name="Symbol">Das gewählte Symbol.</param>
/// <param name="SizeMm">Kantenlänge des Quadrats in mm (beim Austauschen ohne Bedeutung).</param>
/// <param name="Look">Schwarz oder weiß auf schwarzer Fläche (beim Austauschen ohne Bedeutung).</param>
internal sealed record SymbolChoice(SymbolDefinition Symbol, double SizeMm, SymbolLook Look);

/// <summary>
/// Die Symbolbibliothek im Designer (Spezifikation 0.3 §7 C16b): Suchfeld (Namen in allen fünf Sprachen), Kategorien links,
/// die Symbole als Kacheln mit Vorschau und Namen, darunter das gewählte Symbol groß mit Größe und Darstellung (schwarz
/// oder weiß auf schwarzer Fläche) und der Hinweis, dass es keine normgerechten Zeichen sind. Bedienbar mit der Tastatur:
/// Pfeil nach unten im Suchfeld springt in die Symbole, Eingabe übernimmt, Esc bricht ab; Doppelklick übernimmt.
/// Beim Austauschen eines Symbols (Eigenschaften) entfallen Größe und Darstellung.
/// </summary>
internal sealed class SymbolPicker
{
    /// <summary>Kantenlänge der Vorschau in den Kacheln (Pixel bei 100 %).</summary>
    private const int TileImage = 52;

    /// <summary>Kantenlänge der großen Vorschau des gewählten Symbols.</summary>
    private const int LargeImage = 96;

    // Letzte Kategorie und Darstellung bleiben für die Sitzung der App
    private static string? s_lastLibrary;
    private static SymbolLook s_lastLook = SymbolLook.Black;

    private readonly bool _replace;
    private readonly double _labelWidth, _labelHeight, _suggested;
    private readonly TextBox _search = new();
    private readonly ListBox _categories = new() { SelectionMode = SelectionMode.Single };
    private readonly ListBox _symbols = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBlock _empty = new() { Text = SymbolStrings.Symbol_Picker_None, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16), IsVisible = false };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly Image _large = new() { Width = LargeImage, Height = LargeImage, Stretch = Stretch.Uniform };
    private readonly TextBlock _name = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _library = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly NumericUpDown _size = new()
    {
        Minimum = (decimal)SymbolPlacement.MinSizeMm, Maximum = (decimal)SymbolPlacement.MaxSizeMm, Increment = 0.5m, FormatString = "0.##", Width = 140,
    };
    private readonly RadioButton _black = new() { Content = SymbolStrings.Symbol_Picker_Black, GroupName = "symbolLook" };
    private readonly RadioButton _white = new() { Content = SymbolStrings.Symbol_Picker_WhiteOnBlack, GroupName = "symbolLook" };
    private readonly Button _accept = new() { MinWidth = 110, IsDefault = true };
    private readonly Dictionary<SymbolDefinition, ListBoxItem> _tiles = new(ReferenceEqualityComparer.Instance);
    private readonly List<(string? Library, ListBoxItem Item)> _categoryItems = [];
    private Window? _window;
    private bool _syncing;

    /// <summary>
    /// Bibliothek für ein Etikett <paramref name="labelWidthMm"/> × <paramref name="labelHeightMm"/>; mit
    /// <paramref name="current"/> zum Austauschen eines vorhandenen Symbols (ohne Größe und Darstellung).
    /// </summary>
    public SymbolPicker(double labelWidthMm, double labelHeightMm, SymbolDefinition? current = null, bool replace = false)
    {
        _replace = replace;
        _labelWidth = labelWidthMm;
        _labelHeight = labelHeightMm;
        _suggested = SymbolPlacement.SuggestedSize(labelWidthMm, labelHeightMm);
        _size.Value = (decimal)_suggested;
        _black.IsChecked = s_lastLook == SymbolLook.Black;
        _white.IsChecked = s_lastLook == SymbolLook.WhiteOnBlack;
        _black.IsCheckedChanged += (_, _) => UpdateDetail();
        _white.IsCheckedChanged += (_, _) => UpdateDetail();
        ToolTip.SetTip(_white, SymbolStrings.Symbol_Picker_WhiteOnBlackTip);
        _accept.Content = replace ? SymbolStrings.Symbol_Picker_Apply : SymbolStrings.Symbol_Picker_Insert;
        _accept.Classes.Add("accent");
        _accept.Click += (_, _) => Accept();
        _search.PlaceholderText = SymbolStrings.Symbol_Picker_Search;
        AutomationProperties.SetName(_search, SymbolStrings.Symbol_Picker_SearchName);
        AutomationProperties.SetName(_categories, SymbolStrings.Symbol_Picker_Categories);
        AutomationProperties.SetName(_size, SymbolStrings.Symbol_Picker_Size);
        // Auch gesetzter Text (ohne Tippen, z. B. vor dem ersten Anzeigen) filtert
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Filter();
        };
        _search.KeyDown += OnSearchKey;
        _symbols.KeyDown += OnSymbolsKey;
        _symbols.DoubleTapped += (_, _) => Accept();
        _symbols.SelectionChanged += (_, _) => UpdateDetail();
        _categories.SelectionChanged += (_, _) =>
        {
            if (_syncing) return;
            Filter();
        };
        _empty.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _count.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _library.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _symbols.ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { Orientation = Orientation.Horizontal });
        ScrollViewer.SetHorizontalScrollBarVisibility(_symbols, ScrollBarVisibility.Disabled);
        BuildCategories(replace ? current?.Library : s_lastLibrary);
        Filter();
        if (current is not null && _tiles.TryGetValue(current, out var tile) && _symbols.Items.Contains(tile)) _symbols.SelectedItem = tile;
    }

    /// <summary>Das Ergebnis nach dem Schließen; null = abgebrochen.</summary>
    public SymbolChoice? Result { get; private set; }

    /// <summary>Das markierte Symbol; null = keins.</summary>
    public SymbolDefinition? Selected => _symbols.SelectedItem is ListBoxItem { Tag: SymbolDefinition symbol } ? symbol : null;

    /// <summary>Die angezeigten Symbole in ihrer Reihenfolge (Tests).</summary>
    internal IReadOnlyList<SymbolDefinition> Shown => _symbols.Items.OfType<ListBoxItem>().Select(i => (SymbolDefinition)i.Tag!).ToList();

    /// <summary>Das Suchfeld (Tests).</summary>
    internal TextBox SearchBox => _search;

    /// <summary>Das Feld der Größe (Tests).</summary>
    internal NumericUpDown SizeBox => _size;

    /// <summary>Die Wahl „weiß auf schwarzer Fläche“ (Tests).</summary>
    internal RadioButton WhiteOnBlackButton => _white;

    /// <summary>Der Hinweis „kein Symbol gefunden“ (Tests).</summary>
    internal TextBlock EmptyText => _empty;

    /// <summary>Die vorgeschlagene Größe in mm.</summary>
    internal double SuggestedSize => _suggested;

    /// <summary>Wählt eine Kategorie (null = alle Symbole; Tests und Screenshots).</summary>
    internal void ShowLibrary(string? library)
    {
        var entry = _categoryItems.FirstOrDefault(c => c.Library == library);
        if (entry.Item is not null) _categories.SelectedItem = entry.Item;
    }

    /// <summary>Markiert ein Symbol (Tests und Screenshots); false, wenn es gerade nicht angezeigt wird.</summary>
    internal bool Select(SymbolDefinition symbol)
    {
        if (!_tiles.TryGetValue(symbol, out var tile) || !_symbols.Items.Contains(tile)) return false;
        _symbols.SelectedItem = tile;
        return true;
    }

    /// <summary>Übernimmt das markierte Symbol und schließt (ohne markiertes Symbol nichts).</summary>
    public void Accept()
    {
        if (Selected is not { } symbol) return;
        double size = _size.Value is { } value ? (double)value : _suggested;
        var look = _white.IsChecked == true ? SymbolLook.WhiteOnBlack : SymbolLook.Black;
        Result = new SymbolChoice(symbol, Math.Clamp(size, SymbolPlacement.MinSizeMm, SymbolPlacement.MaxSizeMm), look);
        if (!_replace)
        {
            s_lastLook = look;
            s_lastLibrary = CurrentLibrary;
        }
        _window?.Close();
    }

    /// <summary>Zeigt die Bibliothek als Dialog über <paramref name="owner"/>; die Wahl oder null.</summary>
    public async Task<SymbolChoice?> ShowAsync(Window? owner)
    {
        var window = CreateWindow();
        if (owner is { IsVisible: true }) await window.ShowDialog(owner);
        else
        {
            var done = new TaskCompletionSource();
            window.Closed += (_, _) => done.TrySetResult();
            window.Show();
            await done.Task;
        }
        return Result;
    }

    /// <summary>Baut das Fenster der Bibliothek.</summary>
    internal Window CreateWindow()
    {
        var window = new Window
        {
            Title = _replace ? SymbolStrings.Symbol_Picker_ReplaceTitle : SymbolStrings.Symbol_Picker_Title,
            Width = 900,
            Height = 640,
            MinWidth = 640,
            MinHeight = 480,
            CanMinimize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        window.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");
        window.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            window.Close();
            e.Handled = true;
        };
        window.Opened += (_, _) => _search.Focus();
        window.Content = BuildContent();
        _window = window;
        return window;
    }

    /// <summary>Der Inhalt des Fensters (auch für die Bilder von <c>--screenshots</c>).</summary>
    internal Control BuildContent()
    {
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        top.Children.Add(_search);
        Grid.SetColumn(_count, 1);
        top.Children.Add(_count);

        _categories.Width = 220;
        _categories.Margin = new Thickness(0, 0, 12, 0);
        var symbolHost = new Grid();
        symbolHost.Children.Add(_symbols);
        symbolHost.Children.Add(_empty);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        body.Children.Add(_categories);
        Grid.SetColumn(symbolHost, 1);
        body.Children.Add(symbolHost);

        var largeFrame = new Border { Child = _large, Background = Brushes.White, CornerRadius = new CornerRadius(6), Padding = new Thickness(6) };
        largeFrame.SetResource(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        largeFrame.BorderThickness = new Thickness(1);
        var names = new StackPanel { Spacing = 2, Width = 220, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 16, 0) };
        names.Children.Add(_name);
        names.Children.Add(_library);
        var detail = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        detail.Children.Add(largeFrame);
        detail.Children.Add(names);
        if (!_replace)
        {
            var size = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
            size.Children.Add(new TextBlock { Text = SymbolStrings.Symbol_Picker_Size });
            size.Children.Add(_size);
            var hint = new TextBlock
            {
                Text = string.Format(CultureInfo.CurrentCulture, SymbolStrings.Symbol_Picker_SizeHint,
                    Mm(_labelWidth), Mm(_labelHeight), Mm(_suggested)),
                TextWrapping = TextWrapping.Wrap, FontSize = 11, MaxWidth = 170,
            };
            hint.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            size.Children.Add(hint);
            detail.Children.Add(size);
            var look = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            look.Children.Add(new TextBlock { Text = SymbolStrings.Symbol_Picker_Look, Margin = new Thickness(0, 0, 0, 2) });
            look.Children.Add(_black);
            look.Children.Add(_white);
            detail.Children.Add(look);
        }

        var note = new TextBlock { Text = SymbolStrings.Symbol_Picker_Note, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 12, 0, 0) };
        note.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var cancel = new Button { Content = Strings.App_Unsaved_Cancel, MinWidth = 110, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => _window?.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(_accept);
        buttons.Children.Add(cancel);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto"), Margin = new Thickness(20, 16, 20, 16) };
        root.Children.Add(top);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Grid.SetRow(detail, 2);
        root.Children.Add(detail);
        Grid.SetRow(note, 3);
        root.Children.Add(note);
        Grid.SetRow(buttons, 4);
        root.Children.Add(buttons);
        UpdateDetail();
        return root;
    }

    private static string Mm(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    private string? CurrentLibrary => _categories.SelectedItem is ListBoxItem item ? _categoryItems.FirstOrDefault(c => c.Item == item).Library : null;

    private void BuildCategories(string? select)
    {
        _syncing = true;
        try
        {
            foreach (var library in new string?[] { null }.Concat(SymbolLibrary.Libraries))
            {
                string name = library is null ? SymbolStrings.Symbol_Picker_All : SymbolLibrary.LibraryName(library);
                int count = library is null ? SymbolLibrary.All.Count : SymbolLibrary.In(library).Count;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var number = new TextBlock { Text = count.ToString(CultureInfo.CurrentCulture), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
                number.SetResource(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                Grid.SetColumn(number, 1);
                row.Children.Add(number);
                var item = new ListBoxItem { Content = row, Padding = new Thickness(10, 6) };
                AutomationProperties.SetName(item, name);
                ToolTip.SetTip(item, name);
                _categoryItems.Add((library, item));
                _categories.Items.Add(item);
            }
            var chosen = _categoryItems.FirstOrDefault(c => c.Library is not null && c.Library == select).Item ?? _categoryItems[0].Item;
            _categories.SelectedItem = chosen;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Zeigt die Symbole der Kategorie, die zum Suchtext passen; mit Suchtext in allen Kategorien.</summary>
    private void Filter()
    {
        var previous = Selected;
        string query = _search.Text ?? "";
        // Wer sucht, sucht in allen Kategorien (sonst fände „Stecker“ in „Pfeile“ nichts); die Liste zeigt das an
        if (!string.IsNullOrWhiteSpace(query) && CurrentLibrary is not null)
        {
            _syncing = true;
            try { _categories.SelectedItem = _categoryItems[0].Item; }
            finally { _syncing = false; }
        }
        var found = SymbolNames.Search(query, string.IsNullOrWhiteSpace(query) ? CurrentLibrary : null);
        _symbols.Items.Clear();
        foreach (var symbol in found) _symbols.Items.Add(Tile(symbol));
        _empty.IsVisible = found.Count == 0;
        _count.Text = found.Count == 1 ? SymbolStrings.Symbol_Picker_ResultOne
            : string.Format(CultureInfo.CurrentCulture, SymbolStrings.Symbol_Picker_Results, found.Count);
        if (previous is not null && found.Contains(previous)) _symbols.SelectedItem = _tiles[previous];
        else if (found.Count > 0) _symbols.SelectedIndex = 0;
        UpdateDetail();
    }

    private ListBoxItem Tile(SymbolDefinition symbol)
    {
        if (_tiles.TryGetValue(symbol, out var existing)) return existing;
        string name = symbol.DisplayName;
        var image = new Image { Source = SymbolImages.For(symbol, TileImage * 2), Width = TileImage, Height = TileImage, Stretch = Stretch.Uniform };
        var frame = new Border
        {
            Child = image, Background = Brushes.White, CornerRadius = new CornerRadius(6), Padding = new Thickness(5), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        frame.SetResource(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var label = new TextBlock
        {
            Text = name, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 92, Margin = new Thickness(0, 4, 0, 0),
        };
        var content = new StackPanel { Width = 96, Height = 108 };
        content.Children.Add(frame);
        content.Children.Add(label);
        var tile = new ListBoxItem { Content = content, Tag = symbol, Padding = new Thickness(4), Margin = new Thickness(2) };
        string tip = name + " · " + SymbolLibrary.LibraryName(symbol.Library);
        ToolTip.SetTip(tile, tip);
        AutomationProperties.SetName(tile, name);
        _tiles[symbol] = tile;
        return tile;
    }

    private void UpdateDetail()
    {
        var symbol = Selected;
        _accept.IsEnabled = symbol is not null;
        if (symbol is null)
        {
            _large.Source = null;
            _name.Text = "";
            _library.Text = "";
            return;
        }
        var look = !_replace && _white.IsChecked == true ? SymbolLook.WhiteOnBlack : SymbolLook.Black;
        _large.Source = SymbolImages.For(symbol, LargeImage * 2, look);
        _name.Text = symbol.DisplayName;
        _library.Text = SymbolLibrary.LibraryName(symbol.Library);
    }

    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when _symbols.Items.Count > 0:
                if (_symbols.SelectedIndex < 0) _symbols.SelectedIndex = 0;
                (_symbols.ContainerFromIndex(_symbols.SelectedIndex) as Control ?? _symbols).Focus(NavigationMethod.Directional);
                e.Handled = true;
                break;
            case Key.Enter:
                Accept();
                e.Handled = true;
                break;
        }
    }

    private void OnSymbolsKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Accept();
        e.Handled = true;
    }
}
