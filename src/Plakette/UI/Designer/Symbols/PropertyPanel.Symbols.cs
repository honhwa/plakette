// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

// Spezifikation 0.3 §7 C16b: „Symbol wählen …“ in den Eigenschaften eines Symbols öffnet die Symbolbibliothek der Seite
internal sealed partial class PropertyPanel
{
    /// <summary>Die Seite öffnet die Symbolbibliothek, um das Symbol auszutauschen (Lage, Größe und Farbe bleiben).</summary>
    public Action<SymbolItem>? PickSymbol { get; set; }

    /// <summary>Der Knopf „Symbol wählen …“ für die Karte des Symbols.</summary>
    private Button SymbolPickButton(SymbolItem symbol)
    {
        var button = new Button
        {
            Content = SymbolStrings.Symbol_Props_Choose, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = PickSymbol is not null,
        };
        ToolTip.SetTip(button, SymbolStrings.Symbol_Props_ChooseTip);
        Avalonia.Automation.AutomationProperties.SetName(button, SymbolStrings.Symbol_Props_Choose);
        button.Click += (_, _) => PickSymbol?.Invoke(symbol);
        return button;
    }
}
