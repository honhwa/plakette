// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Symbols;
using Plakette.UI.Pages;

namespace Plakette.UI.Designer;

/// <summary>
/// Die Bilder der Symbolbibliothek für <c>--screenshots</c> (Spezifikation 0.3 §7 C16b): der Designer mit einem Etikett voller
/// Symbole (schwarz und weiß auf schwarzer Fläche), die Bibliothek mit einer Kategorie und mit einer Suche. Gespeichert wird
/// nichts; das Etikett des Demo-Zustands kommt danach zurück.
/// </summary>
internal static class SymbolScreenshots
{
    /// <summary>Die Namen der Bilder (ohne Theme und Endung), in der Reihenfolge der Aufnahme.</summary>
    internal static readonly string[] Names = ["designer-symbole", "symbole", "symbole-suche"];

    /// <summary>Nimmt die Bilder auf; Rückgabe = Zahl der geschriebenen Dateien.</summary>
    /// <param name="window">Das Hauptfenster im Screenshot-Modus.</param>
    /// <param name="state">Der Demo-Zustand.</param>
    /// <param name="save">Speichert ein Fenster unter einem Namen (ohne Theme und Endung) und gibt 1 zurück.</param>
    /// <param name="open">Öffnet ein weiteres Fenster in fester Größe (Breite, Höhe).</param>
    public static async Task<int> RunAsync(MainWindow window, AppState state, Func<Window, string, int> save, Func<Window, double, double, Window> open)
    {
        int written = 0;
        var document = state.Document;
        try
        {
            state.ReplaceDocumentForScreenshot(DemoDocument());
            window.ShowPage("designer");
            var designer = (DesignerPage)window.PageFor("designer");
            await designer.PrepareScreenshotAsync();
            // Ein Symbol gewählt: die Karte zeigt „Symbol wählen …“, Bibliothek, Größe und Farbe
            var server = designer.Session.Items.OfType<SymbolItem>().First(s => s.SymbolId == "server");
            designer.Session.Select([server.Id]);
            written += await SaveAsync(window, "designer-symbole", save, null);

            written += await PickerAsync("symbole", save, open, picker =>
            {
                picker.ShowLibrary(SymbolSet.Electrical);
                picker.Select(SymbolLibrary.Find(SymbolSet.Electrical, "network-port")!);
            });
            written += await PickerAsync("symbole-suche", save, open, picker =>
            {
                picker.SearchBox.Text = SymbolStrings.Symbol_lightning.Split(' ')[0];
                picker.WhiteOnBlackButton.IsChecked = true;
            });
        }
        finally
        {
            window.ShowPage("start");
            state.ReplaceDocumentForScreenshot(document);
        }
        return written;
    }

    private static async Task<int> PickerAsync(string name, Func<Window, string, int> save, Func<Window, double, double, Window> open, Action<SymbolPicker> prepare)
    {
        // Etikett 60 × 12 mm wie ein P-touch-Band: die vorgeschlagene Größe passt dazu
        var picker = new SymbolPicker(60, 12);
        var dialog = picker.CreateWindow();
        open(dialog, 900, 640);
        try
        {
            prepare(picker);
            return await SaveAsync(dialog, name, save, null);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static async Task<int> SaveAsync(Window window, string name, Func<Window, string, int> save, Action? prepare)
    {
        window.UpdateLayout();
        await Ui.IdleAsync();
        prepare?.Invoke();
        // Fluent-Übergänge zu Ende laufen lassen
        await Task.Delay(300);
        await Ui.IdleAsync();
        return save(window, name);
    }

    /// <summary>Ein Etikett 80 × 40 mm für einen Serverraum: Text und Symbole, eines weiß auf schwarzer Fläche.</summary>
    internal static LabelDocument DemoDocument()
    {
        var document = new LabelDocument { Setup = { WidthMm = 80, HeightMm = 40, Dpi = 203 } };
        document.Items.Add(new TextItem
        {
            X = 4, Y = 4, Content = Template.Escape(SymbolStrings.Symbol_Demo_Text), Font = TextFont.Graphic, Bold = true, FontHeightMm = 4.5,
        });
        LabelItem Place(string library, string id, double x, double y, double size, SymbolLook look)
        {
            var item = SymbolPlacement.Create(SymbolLibrary.Find(library, id)!, size, look);
            item.X = x;
            item.Y = y;
            return item;
        }
        document.Items.Add(Place(SymbolSet.Safety, "warning-voltage", 4, 13, 16, SymbolLook.WhiteOnBlack));
        document.Items.Add(Place(SymbolSet.Electrical, "server", 24, 14, 14, SymbolLook.Black));
        document.Items.Add(Place(SymbolSet.Electrical, "network-port", 41, 14, 14, SymbolLook.Black));
        document.Items.Add(Place(SymbolSet.Electrical, "plug", 58, 14, 14, SymbolLook.Black));
        document.Items.Add(Place(SymbolSet.Safety, "no-touching", 4, 31, 7, SymbolLook.Black));
        document.Items.Add(Place(SymbolSet.Marks, "info", 13, 31, 7, SymbolLook.Black));
        document.Items.Add(Place(SymbolSet.Communication, "phone", 22, 31, 7, SymbolLook.Black));
        return LabelValidator.Normalize(document);
    }
}
