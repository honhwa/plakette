// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Plakette.Core.Catalog;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Catalog;

/// <summary>
/// Katalog verwalten (UI-926, IC-448): links die Einträge (Plakette, Firma, eigene) mit Suche, rechts die Angaben des
/// gewählten Eintrags – eigene bearbeitbar, die übrigen nur lesen (Kopieren zu eigenen geht). Neu, aus dem Etikett,
/// kopieren, löschen, importieren und exportieren (OB-156, OB-157, DF-055, DF-056).
/// </summary>
internal sealed class StockManagerDialog
{
    private readonly StockCatalog _catalog;
    private readonly LabelDefinition? _label;
    private readonly StockPicker _picker;
    private readonly ContentControl _editorHost = new();
    private readonly (Border Box, TextBlock Text) _message = CatalogUi.Notice(warning: false);
    private readonly Button _save, _delete, _duplicate;
    private LabelStock? _edit;
    private StockEditor? _editor;

    /// <summary>Wählt die Datei für den Import (Tests: fester Pfad); Standard: Dateidialog.</summary>
    internal static Func<Window, Task<string?>>? PickImport { get; set; }

    /// <summary>Wählt die Datei für den Export (Tests: fester Pfad); Standard: Dateidialog.</summary>
    internal static Func<Window, Task<string?>>? PickExport { get; set; }

    /// <summary>Mit dem Katalog; <paramref name="label"/> liefert die Maße für „Aus dem Etikett“ (null = ohne).</summary>
    public StockManagerDialog(StockCatalog catalog, LabelDefinition? label)
    {
        _catalog = catalog;
        _label = label;
        _picker = new StockPicker(catalog, label?.StockId);
        _picker.SelectionChanged += Show;
        var add = CatalogUi.Button(CatalogStrings.Catalog_Manager_New, "");
        var fromLabel = CatalogUi.Button(CatalogStrings.Catalog_Manager_FromLabel);
        _duplicate = CatalogUi.Button(CatalogStrings.Catalog_Manager_Duplicate);
        _delete = CatalogUi.Button(CatalogStrings.Catalog_Manager_Delete, "");
        var import = CatalogUi.Button(CatalogStrings.Catalog_Manager_Import);
        var export = CatalogUi.Button(CatalogStrings.Catalog_Manager_Export);
        _save = CatalogUi.Button(CatalogStrings.Catalog_Manager_Save, accent: true);
        var close = CatalogUi.Button(CatalogStrings.Catalog_Manager_Close);
        add.Click += (_, _) => New(new LabelStock { Author = Environment.UserName });
        fromLabel.IsEnabled = label is not null;
        fromLabel.Click += (_, _) => { if (_label is not null) New(StockLayout.FromLabel(_label, family: "")); };
        _duplicate.Click += (_, _) => Duplicate();
        _delete.Click += (_, _) => Delete();
        import.Click += (_, _) => _ = ImportAsync();
        export.Click += (_, _) => _ = ExportAsync();
        _save.Click += (_, _) => Save();
        close.Click += (_, _) => Window!.Close();
        import.IsEnabled = add.IsEnabled = _catalog.CanEdit;

        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var button in new[] { add, fromLabel, _duplicate, _delete, import, export })
        {
            button.Margin = new Thickness(0, 0, 8, 8);
            tools.Children.Add(button);
        }
        var left = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        left.Children.Add(tools);
        left.Children.Add(_picker);
        var editorScroll = new ScrollViewer { Content = _editorHost, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 12, 0) };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,16,2*") };
        body.Children.Add(left);
        Grid.SetColumn(editorScroll, 2);
        body.Children.Add(editorScroll);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(_save);
        row.Children.Add(close);
        DockPanel.SetDock(row, Dock.Right);
        footer.Children.Add(row);
        footer.Children.Add(_message.Box);
        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(body);
        Window = CatalogUi.NewWindow(CatalogStrings.Catalog_Manager_Title, 1100, 760);
        Window.Content = root;
        if (!_catalog.CanEdit) _message.Show(CatalogStrings.Catalog_Error_NoUserFile);
        foreach (var problem in _catalog.Problems) _message.Show(problem);
        Show(_picker.Selected);
    }

    /// <summary>Das Fenster.</summary>
    public Window Window { get; }

    /// <summary>Die Auswahl (Tests).</summary>
    public StockPicker Picker => _picker;

    /// <summary>Der bearbeitete Eintrag (Kopie); null = keiner.</summary>
    public LabelStock? Editing => _edit;

    /// <summary>Die Felder des bearbeiteten Eintrags (Tests).</summary>
    internal StockEditor? Editor => _editor;

    /// <summary>Die letzte Meldung (Tests).</summary>
    public string Message => _message.Text.Text ?? "";

    /// <summary>Wurde der Katalog geändert (eigene Einträge)?</summary>
    public bool Changed { get; private set; }

    /// <summary>Zeigt den Dialog modal.</summary>
    public Task ShowAsync(Visual owner) => CatalogUi.ShowAsync(Window, owner);

    private void Show(LabelStock? stock)
    {
        _edit = stock?.Clone();
        bool editable = stock is { Source: StockSource.User } && _catalog.CanEdit;
        _editor = _edit is null ? null : new StockEditor(_edit, editable);
        _editorHost.Content = _editor?.View ?? CatalogUi.Text(CatalogStrings.Catalog_Picker_NoSelection, "caption");
        _save.IsEnabled = editable;
        _delete.IsEnabled = editable;
        _duplicate.IsEnabled = stock is not null && _catalog.CanEdit;
    }

    /// <summary>Beginnt einen neuen eigenen Eintrag (noch nicht gespeichert).</summary>
    public void New(LabelStock stock)
    {
        if (!_catalog.CanEdit) return;
        stock.Source = StockSource.User;
        _edit = stock;
        _editor = new StockEditor(stock, editable: true);
        _editorHost.Content = _editor.View;
        _save.IsEnabled = true;
        _delete.IsEnabled = false;
        _message.Show(CatalogStrings.Catalog_Manager_NewHint);
    }

    /// <summary>Kopie des gewählten Eintrags als neuer eigener Eintrag.</summary>
    public void Duplicate()
    {
        if (_picker.Selected is not { } stock) return;
        var copy = stock.Clone();
        copy.Id = "";
        copy.Source = StockSource.User;
        if (copy.Name.Length > 0) copy.Name = string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Manager_CopyName, copy.Name);
        else copy.Name = string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Manager_CopyName, stock.DisplayName);
        New(copy);
    }

    /// <summary>Speichert den bearbeiteten eigenen Eintrag; false mit Meldung bei Fehlern.</summary>
    public bool Save()
    {
        if (_edit is null || _editor is null || !_editor.Editable) return false;
        if (_editor.Commit() is { } error)
        {
            _message.Show(error);
            return false;
        }
        try
        {
            var saved = _catalog.Save(_edit);
            Changed = true;
            _picker.SetCatalog(_catalog, saved.Id);
            Show(_picker.Selected);
            _message.Show(string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Stock_Saved, saved.DisplayName));
            return true;
        }
        catch (StockCatalogException ex)
        {
            _message.Show(ex.Message);
            return false;
        }
    }

    /// <summary>Löscht den gewählten eigenen Eintrag.</summary>
    public bool Delete()
    {
        if (_picker.Selected is not { Source: StockSource.User } stock) return false;
        try
        {
            if (!_catalog.Remove(stock.Id)) return false;
            Changed = true;
            _picker.SetCatalog(_catalog, null);
            Show(null);
            _message.Show(string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Manager_Deleted, stock.DisplayName));
            return true;
        }
        catch (StockCatalogException ex)
        {
            _message.Show(ex.Message);
            return false;
        }
    }

    /// <summary>Importiert eine Katalogdatei in die eigenen Einträge (gleiche Kennung: ersetzen).</summary>
    public async Task ImportAsync()
    {
        var path = await (PickImport ?? PickImportFileAsync)(Window);
        if (path is null) return;
        try
        {
            var result = _catalog.Import(path, replace: true);
            Changed |= result.Added + result.Replaced > 0;
            _picker.SetCatalog(_catalog, null);
            var text = string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Manager_Imported, result.Added, result.Replaced, result.Skipped);
            if (result.Problems.Count > 0) text += Environment.NewLine + string.Join(Environment.NewLine, result.Problems.Take(5));
            _message.Show(text);
        }
        catch (StockCatalogException ex)
        {
            _message.Show(ex.Message);
        }
    }

    /// <summary>Exportiert die eigenen Einträge (ohne eigene: alle sichtbaren) als Katalogdatei.</summary>
    public async Task ExportAsync()
    {
        var path = await (PickExport ?? PickExportFileAsync)(Window);
        if (path is null) return;
        var stocks = _catalog.UserEntries.Count > 0 ? _catalog.UserEntries : _picker.Visible;
        try
        {
            StockCatalog.Export(path, stocks);
            _message.Show(string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Manager_Exported, stocks.Count, path));
        }
        catch (StockCatalogException ex)
        {
            _message.Show(ex.Message);
        }
    }

    private static FilePickerFileType CatalogFileType() => new(CatalogStrings.Catalog_Manager_FileType) { Patterns = ["*.json"], MimeTypes = ["application/json"] };

    private static async Task<string?> PickImportFileAsync(Window window)
    {
        if (TopLevel.GetTopLevel(window)?.StorageProvider is not { CanOpen: true } storage) return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = CatalogStrings.Catalog_Manager_Import,
            AllowMultiple = false,
            FileTypeFilter = [CatalogFileType(), FilePickerFileTypes.All],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private static async Task<string?> PickExportFileAsync(Window window)
    {
        if (TopLevel.GetTopLevel(window)?.StorageProvider is not { CanSave: true } storage) return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = CatalogStrings.Catalog_Manager_Export,
            SuggestedFileName = Path.GetFileNameWithoutExtension(StockCatalog.UserFileName),
            DefaultExtension = "json",
            ShowOverwritePrompt = true,
            FileTypeChoices = [CatalogFileType()],
        });
        return file?.TryGetLocalPath();
    }
}

/// <summary>Die Felder eines Katalogeintrags (bearbeitbar oder nur lesen).</summary>
internal sealed class StockEditor
{
    private readonly LabelStock _stock;
    private readonly List<LengthBox> _lengths = [];
    private readonly Dictionary<string, TextBox> _texts = [];

    /// <summary>Für den Eintrag; ohne <paramref name="editable"/> sind alle Felder gesperrt.</summary>
    public StockEditor(LabelStock stock, bool editable)
    {
        _stock = stock;
        Editable = editable;
        var stack = new StackPanel { Spacing = 2, IsEnabled = editable };
        var unit = stock.Unit;
        int dpi = stock.Dpi ?? 203;
        stack.Children.Add(CatalogUi.Text(StockNames.Source(stock.Source), "caption"));
        Text(stack, CatalogStrings.Catalog_Field_Name, () => stock.Name, v => stock.Name = v);
        var families = new AutoCompleteBox { ItemsSource = StockNames.BuiltInFamilies.ToList(), Text = stock.Family, FilterMode = AutoCompleteFilterMode.StartsWith, MinimumPrefixLength = 0 };
        families.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutoCompleteBox.TextProperty) stock.Family = families.Text?.Trim() ?? "";
        };
        FamilyBox = families;
        stack.Children.Add(CatalogUi.Labeled(CatalogStrings.Catalog_Field_Family, families, StockNames.Family(stock.Family)));
        Text(stack, CatalogStrings.Catalog_Field_Manufacturer, () => stock.Manufacturer, v => stock.Manufacturer = v);
        Text(stack, CatalogStrings.Catalog_Field_PartNumber, () => stock.PartNumber, v => stock.PartNumber = v);
        Text(stack, CatalogStrings.Catalog_Field_Title, () => stock.Title, v => stock.Title = v);
        Text(stack, CatalogStrings.Catalog_Field_Description, () => stock.Description, v => stock.Description = v, multiline: true);
        Text(stack, CatalogStrings.Catalog_Field_Author, () => stock.Author, v => stock.Author = v);
        Text(stack, CatalogStrings.Catalog_Field_Flags, () => string.Join(", ", stock.Flags ?? []),
            v => stock.Flags = v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList());
        stack.Children.Add(CatalogUi.Labeled(CatalogStrings.Catalog_Field_Unit, CatalogUi.Choice(CatalogUi.UnitChoices(), stock.Unit, v => stock.Unit = v)));

        stack.Children.Add(CatalogUi.Section(CatalogStrings.Catalog_Page_Dimensions));
        stack.Children.Add(CatalogUi.Pair(Length(CatalogStrings.Catalog_Field_Width, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm, () => stock.WidthMm, v => stock.WidthMm = v, unit, dpi),
            Length(CatalogStrings.Catalog_Field_Height, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm, () => stock.HeightMm, v => stock.HeightMm = v, unit, dpi)));
        stack.Children.Add(CatalogUi.Labeled(DesignerStrings.Designer_Props_Media, CatalogUi.Choice(
        [
            (DesignerStrings.Designer_Media_Gap, MediaType.Gap),
            (DesignerStrings.Designer_Media_Continuous, MediaType.Continuous),
            (DesignerStrings.Designer_Media_BlackMark, MediaType.BlackMark),
        ], stock.Media, v => stock.Media = v)));
        var dpis = new List<(string, int?)> { (CatalogStrings.Catalog_Stock_AnyDpi, null) };
        dpis.AddRange(Units.SupportedDpi.Select(d => (string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_Props_Dpi, d), (int?)d)));
        stack.Children.Add(CatalogUi.Labeled(DesignerStrings.Designer_Props_Resolution, CatalogUi.Choice(dpis, stock.Dpi, v => stock.Dpi = v)));
        stack.Children.Add(CatalogUi.Pair(Length(CatalogStrings.Catalog_Field_MarginLeft, 0, 1000, () => stock.MarginLeftMm, v => stock.MarginLeftMm = v, unit, dpi),
            Length(CatalogStrings.Catalog_Field_MarginTop, 0, 1000, () => stock.MarginTopMm, v => stock.MarginTopMm = v, unit, dpi)));
        stack.Children.Add(CatalogUi.Pair(Length(CatalogStrings.Catalog_Field_MarginRight, 0, 1000, () => stock.MarginRightMm, v => stock.MarginRightMm = v, unit, dpi),
            Length(CatalogStrings.Catalog_Field_MarginBottom, 0, 1000, () => stock.MarginBottomMm, v => stock.MarginBottomMm = v, unit, dpi)));
        stack.Children.Add(CatalogUi.Pair(new CountBox(CatalogStrings.Catalog_Field_Columns, 1, StockCatalogFile.MaxAcross, () => stock.Columns, v => stock.Columns = v),
            new CountBox(CatalogStrings.Catalog_Field_Rows, 1, StockCatalogFile.MaxAcross, () => stock.Rows, v => stock.Rows = v)));
        stack.Children.Add(CatalogUi.Pair(Length(CatalogStrings.Catalog_Field_GapX, 0, 1000, () => stock.HorizontalGapMm, v => stock.HorizontalGapMm = v, unit, dpi),
            Length(CatalogStrings.Catalog_Field_GapY, 0, 1000, () => stock.VerticalGapMm, v => stock.VerticalGapMm = v, unit, dpi)));
        stack.Children.Add(CatalogUi.Labeled(CatalogStrings.Catalog_Field_Order, CatalogUi.Choice(DimensionsPage.Orders(), (stock.Order, stock.StartCorner),
            v => { stock.Order = v.Item1; stock.StartCorner = v.Item2; })));
        stack.Children.Add(CatalogUi.Pair(Length(CatalogStrings.Catalog_Field_RadiusX, 0, 500, () => stock.CornerRadiusXMm, v => stock.CornerRadiusXMm = v, unit, dpi),
            Length(CatalogStrings.Catalog_Field_RadiusY, 0, 500, () => stock.CornerRadiusYMm, v => stock.CornerRadiusYMm = v, unit, dpi)));

        stack.Children.Add(CatalogUi.Section(CatalogStrings.Catalog_Page_Paper));
        stack.Children.Add(CatalogUi.Labeled(CatalogStrings.Catalog_Field_PaperKind, CatalogUi.Choice(
        [
            (CatalogStrings.Catalog_PageSize_Roll, PaperKind.Roll),
            (CatalogStrings.Catalog_PageSize_Sheet, PaperKind.Sheet),
        ], stock.Paper, v =>
        {
            stock.Paper = v;
            if (v == PaperKind.Sheet && (stock.PaperWidthMm is null || stock.PaperHeightMm is null))
            {
                stock.PaperFormat = "A4";
                stock.PaperWidthMm = 210;
                stock.PaperHeightMm = 297;
            }
        })));
        Text(stack, CatalogStrings.Catalog_Field_PaperFormat, () => stock.PaperFormat ?? "", v => stock.PaperFormat = v.Length == 0 ? null : v);
        stack.Children.Add(CatalogUi.Pair(Length(CatalogStrings.Catalog_Field_PaperWidth, 0, 2000, () => stock.PaperWidthMm ?? 0, v => stock.PaperWidthMm = v > 0 ? v : null, unit, dpi),
            Length(CatalogStrings.Catalog_Field_PaperHeight, 0, 2000, () => stock.PaperHeightMm ?? 0, v => stock.PaperHeightMm = v > 0 ? v : null, unit, dpi)));
        stack.Children.Add(CatalogUi.Labeled(CatalogStrings.Catalog_Field_Orientation, CatalogUi.Choice(
        [
            (CatalogStrings.Catalog_Orientation_Portrait, PaperOrientation.Portrait),
            (CatalogStrings.Catalog_Orientation_Landscape, PaperOrientation.Landscape),
        ], stock.Orientation, v => stock.Orientation = v)));
        var rotate = new CheckBox { Content = CatalogStrings.Catalog_Field_Rotated, IsChecked = stock.Rotate180 };
        rotate.IsCheckedChanged += (_, _) => stock.Rotate180 = rotate.IsChecked == true;
        stack.Children.Add(rotate);
        stack.Children.Add(CatalogUi.Pair(Length(CatalogStrings.Catalog_Field_PrintOffsetX, 0, 50, () => stock.PrintOffsetXMm ?? 0, v => stock.PrintOffsetXMm = v > 0 ? v : null, unit, dpi),
            Length(CatalogStrings.Catalog_Field_PrintOffsetY, 0, 50, () => stock.PrintOffsetYMm ?? 0, v => stock.PrintOffsetYMm = v > 0 ? v : null, unit, dpi)));
        // Gespeicherte, nicht ausgewertete Angaben (Drucker, Hintergrund, Lager)
        if (stock.Printer is not null || stock.Background is not null || stock.Inventory is not null)
            stack.Children.Add(CatalogUi.Text(CatalogStrings.Catalog_Manager_StoredHint, "caption"));
        View = stack;
    }

    /// <summary>Sind die Felder bearbeitbar?</summary>
    public bool Editable { get; }

    /// <summary>Die Felder.</summary>
    public Control View { get; }

    /// <summary>Ein Textfeld nach Beschriftung (Tests).</summary>
    public TextBox Field(string label) => _texts[label];

    /// <summary>Das Feld der Materialfamilie (Tests).</summary>
    public AutoCompleteBox FamilyBox { get; }

    /// <summary>Ein Längenfeld nach Beschriftung (Tests).</summary>
    public LengthBox Length(string label) => _lengths.First(b => AutomationProperties.GetName(b.Box) == label);

    /// <summary>Übernimmt die Längenfelder; der erste Fehler (übersetzt) oder der Fehler des Eintrags.</summary>
    public string? Commit()
    {
        foreach (var box in _lengths)
            if (!box.Commit()) return box.ErrorText;
        StockCatalogFile.Normalize(_stock);
        var probe = _stock.Clone();
        if (probe.Id.Length == 0) probe.Id = "probe";
        return StockCatalogFile.Problem(probe);
    }

    private void Text(StackPanel stack, string label, Func<string> get, Action<string> set, bool multiline = false)
    {
        var box = new TextBox { Text = get(), AcceptsReturn = multiline, TextWrapping = multiline ? Avalonia.Media.TextWrapping.Wrap : Avalonia.Media.TextWrapping.NoWrap, MinHeight = multiline ? 60 : 0 };
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) set(box.Text ?? "");
        };
        stack.Children.Add(CatalogUi.Labeled(label, box));
        _texts[label] = box;
    }

    private LengthBox Length(string label, double min, double max, Func<double> get, Action<double> set, DisplayUnit unit, int dpi)
    {
        var box = new LengthBox(label, min, max, get, set, unit, dpi);
        _lengths.Add(box);
        return box;
    }
}
