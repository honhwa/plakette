// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Catalog;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

// B11: Karte „Etikett“ mit Etikettenvorlage, Anzeigeeinheit, Seitenlayout und dem Weg zu den Etiketteigenschaften
internal sealed partial class PropertyPanel
{
    /// <summary>Öffnet die Etiketteigenschaften (Dialog der Seite), optional auf einem Reiter.</summary>
    public Action<string?>? ShowLabelProperties { get; set; }

    /// <summary>Der Katalog für Name und Abweichung der Etikettenvorlage.</summary>
    public Func<StockCatalog>? Catalog { get; set; }

    /// <summary>Die Karte „Etikettenvorlage und Layout“ ohne Auswahl (UI-114, OB-055, Nachtrag B11).</summary>
    private void BuildCatalogCard()
    {
        var label = _session.CurrentLabel;
        var setup = _session.Setup;
        var rows = new List<Control>();
        var stock = label.StockId is null ? null : Catalog?.Invoke().Find(label.StockId);
        var name = stock?.DisplayName ?? label.StockName;
        rows.Add(Add(new InfoField(() => name is null ? CatalogStrings.Catalog_Stock_NoneChosen
            : string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Stock_Current, name))).View);
        if (stock is not null && !StockLayout.Matches(setup, stock))
            rows.Add(Add(new InfoField(() => CatalogStrings.Catalog_Stock_Mismatch, error: true)).View);
        else if (stock is null && label.StockId is not null)
            rows.Add(Add(new InfoField(() => string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Stock_Missing, name ?? label.StockId))).View);

        // Anzeigeeinheit des Etiketts (UI-785, Nachtrag B11: auch Pixel, Punkt, mil)
        var units = new List<(string, DisplayUnit?)> { (string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Unit_Program, DisplayUnits.DisplayName(DisplayUnits.FromSetting(_session.State.Settings.Unit))), null) };
        units.AddRange(DisplayUnits.All.Select(u => (DisplayUnits.DisplayName(u), (DisplayUnit?)u)));
        rows.Add(Add(new ChoiceField<DisplayUnit?>(_context, CatalogStrings.Catalog_Field_Unit, units, () => setup.DisplayUnit, v => setup.DisplayUnit = v, rebuild: true)).View);

        var layout = setup.Layout ?? new PageLayoutSettings();
        if (layout.Columns > 1 || layout.Rows > 1 || setup.Paper?.Kind == PaperKind.Sheet)
        {
            var text = string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Summary_Across, Math.Max(1, layout.Columns), Math.Max(1, layout.Rows));
            if (StockLayout.PaperSize(setup) is { } paper)
                text += " · " + string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Summary_Sheet, setup.Paper?.FormatName ?? CatalogStrings.Catalog_Paper_Custom,
                    DesignerUnits.Format(paper.Width, Unit, CultureInfo.CurrentCulture) + " × " + DesignerUnits.Format(paper.Height, Unit, CultureInfo.CurrentCulture) + " " + DesignerUnits.Symbol(Unit));
            rows.Add(FieldLayout.Caption(text));
        }
        var open = new Button { Content = CatalogStrings.Catalog_Command_Properties, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(open, CatalogStrings.Catalog_Command_Properties);
        open.Click += (_, _) => ShowLabelProperties?.Invoke(null);
        var catalog = new Button { Content = CatalogStrings.Catalog_Command_ChooseStock, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(catalog, CatalogStrings.Catalog_Command_ChooseStock);
        catalog.Click += (_, _) => ShowLabelProperties?.Invoke("stock");
        var buttons = new WrapPanel();
        open.Margin = new Thickness(0, 0, 8, 10);
        buttons.Children.Add(open);
        buttons.Children.Add(catalog);
        rows.Add(buttons);
        AddCard(CatalogStrings.Catalog_Card_Title, rows.ToArray());
    }

    private Core.Settings.MeasureUnit Unit => _session.Unit;
}
