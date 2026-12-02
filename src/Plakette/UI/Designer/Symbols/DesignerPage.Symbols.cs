// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Symbols;
using Plakette.UI.Designer;

namespace Plakette.UI.Pages;

// Spezifikation 0.3 §7 C16b auf der Seite Designer: „Symbol“ (Werkzeugkasten, Menü Einfügen, Befehlspalette, Kontextmenü)
// öffnet die Symbolbibliothek; „Symbol wählen …“ in den Eigenschaften tauscht das Symbol aus
public partial class DesignerPage
{
    /// <summary>Die gerade offene Symbolbibliothek; null = keine (Tests).</summary>
    internal SymbolPicker? OpenSymbolPicker { get; private set; }

    /// <summary>Verbindet „Symbol wählen …“ der Eigenschaften mit der Bibliothek.</summary>
    private void AttachSymbols() =>
        _panel.PickSymbol = symbol => Ui.Run(_state, () => ReplaceSymbolAsync(symbol.Id), SymbolStrings.Symbol_Props_Choose);

    /// <summary>Einfügen eines Symbols über die Bibliothek; false = andere Objektart.</summary>
    private bool InsertSymbol(ItemKind kind)
    {
        if (kind != ItemKind.Symbol) return false;
        // Richtlinie (B18): abgeschaltete Objektart meldet NewItem
        if (NewItem(kind) is null) return true;
        Ui.Run(_state, InsertSymbolAsync, ObjectStrings.Object_Insert_Symbol);
        return true;
    }

    private async Task InsertSymbolAsync()
    {
        var (width, height) = _session.PageSizeMm;
        var choice = await ChooseSymbolAsync(new SymbolPicker(width, height));
        if (choice is null) return;
        var item = SymbolPlacement.Create(choice.Symbol, choice.SizeMm, choice.Look);
        string description = string.Format(CultureInfo.CurrentCulture, SymbolStrings.Symbol_History_Insert, choice.Symbol.DisplayName);
        // Mitten auf die Seite wie jedes neue Objekt (am Raster, auf der aktiven Ebene); ein Schritt im Verlauf
        (width, height) = _session.PageSizeMm;
        _session.InsertAt(item, (width - choice.SizeMm) / 2, (height - choice.SizeMm) / 2, description);
        Canvas.Focus();
    }

    private async Task ReplaceSymbolAsync(string id)
    {
        if (FindSymbol(id) is not { } symbol) return;
        var current = SymbolLibrary.Find(symbol.Library, symbol.SymbolId);
        var (width, height) = _session.PageSizeMm;
        var choice = await ChooseSymbolAsync(new SymbolPicker(width, height, current, replace: true));
        // Während der Auswahl kann das Etikett ersetzt worden sein (Rückgängig, Neu, Öffnen)
        if (choice is null || FindSymbol(id) is not { } now) return;
        _session.Edit(_ =>
        {
            now.Library = choice.Symbol.Library;
            now.SymbolId = choice.Symbol.Id;
        }, description: SymbolStrings.Symbol_History_Replace);
    }

    private SymbolItem? FindSymbol(string id)
    {
        var symbol = ItemTree.All(_session.Document).Select(l => l.Item).OfType<SymbolItem>()
            .FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
        if (symbol is null) _state.Report(NoticeKind.Warning, SymbolStrings.Symbol_Error_ItemGone);
        return symbol;
    }

    private async Task<SymbolChoice?> ChooseSymbolAsync(SymbolPicker picker)
    {
        OpenSymbolPicker = picker;
        try
        {
            return await picker.ShowAsync(TopLevel.GetTopLevel(this) as Window);
        }
        finally
        {
            OpenSymbolPicker = null;
        }
    }
}
