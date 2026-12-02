// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Plakette.Core.Catalog;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Catalog;

/// <summary>
/// Auswahl einer Etikettenvorlage (UI-741, UI-808 … UI-814): Art des Katalogs (alle, Plakette, Firma, eigene), Suchfeld,
/// Baum nach Herkunft › Hersteller › Familie und die Angaben des gewählten Eintrags (Maße, Etiketten nebeneinander,
/// Beschreibung, Autor …). Doppelklick bzw. Eingabe übernimmt.
/// </summary>
internal sealed class StockPicker : Grid
{
    private readonly ComboBox _source;
    private readonly TextBox _search = new() { PlaceholderText = CatalogStrings.Catalog_Picker_Search };
    private readonly TreeView _tree = new() { MinHeight = 220 };
    private readonly TextBlock _info = CatalogUi.Text("", "caption");
    private readonly TextBlock _title = CatalogUi.Text("", "bodyStrong");
    private StockCatalog _catalog;
    private StockSource? _filter;
    private bool _syncing;

    /// <summary>Mit dem Katalog und der vorgewählten Kennung.</summary>
    public StockPicker(StockCatalog catalog, string? selectedId)
    {
        _catalog = catalog;
        ColumnDefinitions = new ColumnDefinitions("3*,16,2*");
        RowDefinitions = new RowDefinitions("Auto,*");
        _source = CatalogUi.Choice<StockSource?>(
        [
            (CatalogStrings.Catalog_Picker_All, null),
            (StockNames.Source(StockSource.BuiltIn), StockSource.BuiltIn),
            (StockNames.Source(StockSource.Company, catalog.CompanyName), StockSource.Company),
            (StockNames.Source(StockSource.User), StockSource.User),
        ], null, value =>
        {
            _filter = value;
            Rebuild();
        });
        AutomationProperties.SetName(_source, CatalogStrings.Catalog_Picker_Type);
        AutomationProperties.SetName(_search, CatalogStrings.Catalog_Picker_Search);
        AutomationProperties.SetName(_tree, CatalogStrings.Catalog_Picker_Tree);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,12,*"), Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(CatalogUi.Labeled(CatalogStrings.Catalog_Picker_Type, _source));
        var search = CatalogUi.Labeled(CatalogStrings.Catalog_Picker_SearchLabel, _search);
        Grid.SetColumn(search, 2);
        top.Children.Add(search);
        Grid.SetColumnSpan(top, 3);
        Children.Add(top);
        Grid.SetRow(_tree, 1);
        Children.Add(_tree);
        var details = new StackPanel { Spacing = 6 };
        details.Children.Add(CatalogUi.Text(CatalogStrings.Catalog_Picker_Info, "caption"));
        details.Children.Add(_title);
        details.Children.Add(_info);
        var detailsBorder = new Border { Child = details, Padding = new Thickness(12, 10) };
        detailsBorder.Classes.Add("card");
        Grid.SetRow(detailsBorder, 1);
        Grid.SetColumn(detailsBorder, 2);
        Children.Add(detailsBorder);

        _search.TextChanged += (_, _) => Rebuild();
        _tree.SelectionChanged += (_, _) =>
        {
            if (_syncing) return;
            ShowInfo();
            SelectionChanged?.Invoke(Selected);
        };
        _tree.DoubleTapped += (_, _) =>
        {
            if (Selected is { } stock) Chosen?.Invoke(stock);
        };
        _tree.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Selected is { } stock)
            {
                Chosen?.Invoke(stock);
                e.Handled = true;
            }
        };
        Rebuild(selectedId);
    }

    /// <summary>Der gewählte Eintrag; null = keiner (Gruppe oder nichts gewählt).</summary>
    public LabelStock? Selected => (_tree.SelectedItem as TreeViewItem)?.Tag as LabelStock;

    /// <summary>Die Auswahl hat sich geändert.</summary>
    public event Action<LabelStock?>? SelectionChanged;

    /// <summary>Ein Eintrag wurde mit Doppelklick bzw. Eingabe gewählt.</summary>
    public event Action<LabelStock>? Chosen;

    /// <summary>Das Suchfeld (Tests).</summary>
    public TextBox SearchBox => _search;

    /// <summary>Die Einträge im Baum (Tests).</summary>
    public IReadOnlyList<LabelStock> Visible => Leaves(_tree.Items.OfType<TreeViewItem>()).ToList();

    /// <summary>Der angezeigte Text der Angaben (Tests).</summary>
    public string InfoText => _title.Text + "\n" + _info.Text;

    /// <summary>Einen anderen Katalog zeigen (nach Bearbeiten in der Verwaltung).</summary>
    public void SetCatalog(StockCatalog catalog, string? selectedId)
    {
        _catalog = catalog;
        Rebuild(selectedId);
    }

    /// <summary>Wählt einen Eintrag (Tests, Vorauswahl).</summary>
    public bool Select(string id)
    {
        foreach (var item in AllItems(_tree.Items.OfType<TreeViewItem>()))
        {
            if (item.Tag is not LabelStock stock || !string.Equals(stock.Id, id, StringComparison.OrdinalIgnoreCase)) continue;
            for (var parent = item.Parent as TreeViewItem; parent is not null; parent = parent.Parent as TreeViewItem) parent.IsExpanded = true;
            _tree.SelectedItem = item;
            ShowInfo();
            return true;
        }
        return false;
    }

    private void Rebuild(string? keep = null)
    {
        keep ??= Selected?.Id;
        _syncing = true;
        try
        {
            _tree.Items.Clear();
            var entries = _catalog.Search(_search.Text, _filter);
            bool searching = !string.IsNullOrWhiteSpace(_search.Text);
            foreach (var bySource in entries.GroupBy(s => s.Source).OrderBy(g => g.Key == StockSource.User ? 0 : g.Key == StockSource.Company ? 1 : 2))
            {
                var sourceNode = Node(StockNames.Source(bySource.Key, _catalog.CompanyName), null, expanded: true);
                foreach (var byManufacturer in bySource.GroupBy(s => s.Manufacturer).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
                {
                    var parent = sourceNode;
                    if (byManufacturer.Key.Length > 0)
                    {
                        parent = Node(byManufacturer.Key, null, expanded: true);
                        sourceNode.Items.Add(parent);
                    }
                    foreach (var byFamily in byManufacturer.GroupBy(s => s.Family).OrderBy(g => FamilyOrder(g.Key)).ThenBy(g => StockNames.Family(g.Key), StringComparer.CurrentCultureIgnoreCase))
                    {
                        var family = Node(StockNames.Family(byFamily.Key), null, expanded: searching);
                        foreach (var stock in byFamily) family.Items.Add(Node(stock.DisplayName, stock, false));
                        parent.Items.Add(family);
                    }
                }
                _tree.Items.Add(sourceNode);
            }
        }
        finally
        {
            _syncing = false;
        }
        if (keep is null || !Select(keep)) ShowInfo();
    }

    private static int FamilyOrder(string family)
    {
        int index = StockNames.BuiltInFamilies.ToList().IndexOf(family);
        return index < 0 ? int.MaxValue : index;
    }

    private static TreeViewItem Node(string header, LabelStock? stock, bool expanded)
    {
        var item = new TreeViewItem { Header = header, Tag = stock, IsExpanded = expanded };
        AutomationProperties.SetName(item, header);
        return item;
    }

    private static IEnumerable<TreeViewItem> AllItems(IEnumerable<TreeViewItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in AllItems(item.Items.OfType<TreeViewItem>())) yield return child;
        }
    }

    private static IEnumerable<LabelStock> Leaves(IEnumerable<TreeViewItem> items) =>
        AllItems(items).Select(i => i.Tag).OfType<LabelStock>();

    private void ShowInfo()
    {
        if (Selected is not { } stock)
        {
            _title.Text = "";
            _info.Text = CatalogStrings.Catalog_Picker_NoSelection;
            return;
        }
        _title.Text = stock.DisplayName;
        _info.Text = Describe(stock);
    }

    /// <summary>Die Angaben eines Eintrags als Text (UI-811 … UI-814, OB-112).</summary>
    internal static string Describe(LabelStock stock)
    {
        var culture = CultureInfo.CurrentCulture;
        var sb = new StringBuilder();
        void Line(string pattern, params object[] args) => sb.AppendLine(string.Format(culture, pattern, args));
        Line(CatalogStrings.Catalog_Info_Dimensions, stock.SizeText(culture));
        Line(CatalogStrings.Catalog_Info_Across, Math.Max(1, stock.Columns), Math.Max(1, stock.Rows));
        if (stock.Columns > 1 || stock.Rows > 1)
            Line(CatalogStrings.Catalog_Info_Gaps, DisplayUnits.FormatWithUnit(stock.HorizontalGapMm, stock.Unit, 203, culture), DisplayUnits.FormatWithUnit(stock.VerticalGapMm, stock.Unit, 203, culture));
        Line(CatalogStrings.Catalog_Info_Media, Media(stock.Media));
        if (stock.Paper == PaperKind.Sheet && stock.PaperWidthMm is { } pw && stock.PaperHeightMm is { } ph)
            Line(CatalogStrings.Catalog_Info_Sheet, stock.PaperFormat ?? CatalogStrings.Catalog_Paper_Custom, CatalogUi.Size(pw, ph, stock.Unit, 203));
        else Line(CatalogStrings.Catalog_Info_Roll);
        if (stock.CornerRadiusXMm > 0 || stock.CornerRadiusYMm > 0)
            Line(CatalogStrings.Catalog_Info_Radius, DisplayUnits.FormatWithUnit(Math.Max(stock.CornerRadiusXMm, stock.CornerRadiusYMm), stock.Unit, 203, culture));
        if (stock.Dpi is { } dpi) Line(CatalogStrings.Catalog_Info_Dpi, dpi);
        Line(CatalogStrings.Catalog_Info_Family, StockNames.Family(stock.Family));
        if (stock.Manufacturer.Length > 0) Line(CatalogStrings.Catalog_Info_Manufacturer, stock.Manufacturer);
        if (stock.PartNumber.Length > 0) Line(CatalogStrings.Catalog_Info_PartNumber, stock.PartNumber);
        if (stock.Flags is { Count: > 0 } flags) Line(CatalogStrings.Catalog_Info_Flags, string.Join(", ", flags.Select(StockNames.Flag)));
        if (stock.Title.Length > 0) Line(CatalogStrings.Catalog_Info_Title, stock.Title);
        if (stock.Description.Length > 0) Line(CatalogStrings.Catalog_Info_Description, stock.Description);
        Line(CatalogStrings.Catalog_Info_Author, stock.Author.Length > 0 ? stock.Author : "–");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Name einer Materialart.</summary>
    internal static string Media(MediaType media) => media switch
    {
        MediaType.Continuous => DesignerStrings.Designer_Media_Continuous,
        MediaType.BlackMark => DesignerStrings.Designer_Media_BlackMark,
        _ => DesignerStrings.Designer_Media_Gap,
    };
}
