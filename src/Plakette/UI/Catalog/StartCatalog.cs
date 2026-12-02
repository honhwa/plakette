// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Plakette.Core.Resources;

namespace Plakette.UI.Catalog;

/// <summary>Seite Start (B11): „Neues Etikett mit Assistent …“ unter den gängigen Größen (UI-027, IC-678).</summary>
internal static class StartCatalog
{
    /// <summary>Fügt den Knopf unter <paramref name="templates"/> ein.</summary>
    public static Button Attach(Control page, AppState state, Panel templates)
    {
        var button = CatalogUi.Button(CatalogStrings.Catalog_Command_NewWizard, "", tip: CatalogStrings.Catalog_Command_NewWizardTip);
        button.Margin = new Thickness(0, 10, 0, 0);
        button.Click += (_, _) => Ui.Run(state, async () =>
        {
            if (await state.NewWithWizardAsync(page)) state.RequestPage("designer");
        }, Strings.App_Command_New);
        if (templates.Parent is Panel parent) parent.Children.Insert(parent.Children.IndexOf(templates) + 1, button);
        return button;
    }
}
