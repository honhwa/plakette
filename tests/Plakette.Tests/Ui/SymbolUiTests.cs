// SPDX-License-Identifier: MIT
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Symbols;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Spezifikation 0.3 §7 C16b im Designer: „Symbol“ öffnet die Symbolbibliothek (Werkzeugkasten, Menü Einfügen), Suche in
/// allen Sprachen, Kategorien, Größe und Darstellung, Austauschen über die Eigenschaften, Abbrechen ohne Änderung.
/// </summary>
public sealed class SymbolUiTests
{
    private static (AppState State, MainWindow Window, DesignerPage Page) Open(double width, double height)
    {
        var state = AppState.OpenDemo(strict: false);
        var window = new MainWindow(state) { Width = 1400, Height = 900 };
        window.Show();
        window.ShowPage("designer");
        Dispatcher.UIThread.RunJobs();
        state.NewDocument(new LabelSetup { WidthMm = width, HeightMm = height });
        Dispatcher.UIThread.RunJobs();
        return (state, window, (DesignerPage)window.PageFor("designer"));
    }

    private static void Run(Action<DesignerPage> test, double width = 100, double height = 60) => UiSession.Run(() =>
    {
        var (state, window, page) = Open(width, height);
        using var owner = state;
        try
        {
            test(page);
        }
        finally
        {
            window.CloseDiscarding();
        }
    });

    private static SymbolPicker Picker(DesignerPage page)
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.IsType<SymbolPicker>(page.OpenSymbolPicker);
    }

    private static void Finish(DesignerPage page)
    {
        Dispatcher.UIThread.RunJobs();
        Assert.Null(page.OpenSymbolPicker);
    }

    [Fact]
    public void Symbol_einfuegen_ueber_den_Werkzeugkasten_mit_Suche()
    {
        Run(page =>
        {
            page.ToolboxPanel.ButtonFor(ItemKind.Symbol).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var picker = Picker(page);
            Assert.Empty(page.Session.Document.Items);
            // Kategorie und Darstellung merkt sich die Bibliothek für die Sitzung: hier ausdrücklich alle und schwarz
            picker.ShowLibrary(null);
            picker.WhiteOnBlackButton.IsChecked = false;
            Assert.Equal(SymbolLibrary.All.Count, picker.Shown.Count);
            // Deutscher Name, auch wenn er nicht der Name der Kategorie ist
            picker.SearchBox.Text = "Stecker";
            Assert.Equal(["plug", "usb"], picker.Shown.Select(s => s.Id));
            Assert.Equal("plug", picker.Selected!.Id);
            Assert.Equal(15, picker.SuggestedSize);
            picker.Accept();
            Finish(page);
            var item = Assert.IsType<SymbolItem>(Assert.Single(page.Session.Document.Items));
            Assert.Equal((SymbolSet.Electrical, "plug", 15.0, 15.0), (item.Library, item.SymbolId, item.WidthMm, item.HeightMm));
            Assert.Equal([item.Id], page.Session.Selection);
            Assert.Null(page.Session.Analysis.For(item)!.Error);
            // Ein Schritt im Verlauf mit dem Namen des Symbols
            Assert.Equal(1, page.Session.History.UndoCount);
            Assert.Contains(page.Session.History.UndoDescriptions, d => d.Contains(SymbolStrings.Symbol_plug, StringComparison.Ordinal));
            page.Canvas.RenderLabel();
            Assert.Null(page.Canvas.RenderError);
        });
    }

    [Fact]
    public void Weiss_auf_schwarzer_Flaeche_mit_eigener_Groesse_auf_schmalem_Band()
    {
        Run(page =>
        {
            page.Insert(ItemKind.Symbol);
            var picker = Picker(page);
            // 12-mm-Band: drei Viertel der Höhe
            Assert.Equal(9, picker.SuggestedSize);
            Assert.Equal(9m, picker.SizeBox.Value);
            picker.ShowLibrary(SymbolSet.Safety);
            Assert.All(picker.Shown, s => Assert.Equal(SymbolSet.Safety, s.Library));
            Assert.True(picker.Select(SymbolLibrary.Find(SymbolSet.Safety, "warning-voltage")!));
            picker.WhiteOnBlackButton.IsChecked = true;
            picker.SizeBox.Value = 10;
            picker.Accept();
            Finish(page);
            var group = Assert.IsType<GroupItem>(Assert.Single(page.Session.Document.Items));
            var symbol = SymbolPlacement.SymbolOf(group)!;
            Assert.Equal("warning-voltage", symbol.SymbolId);
            Assert.True(symbol.Inverted);
            Assert.Equal(10, group.WidthMm);
            Assert.Null(page.Session.Analysis.For(group)!.Error);
            Assert.Equal(1, page.Session.History.UndoCount);
        }, 60, 12);
    }

    [Fact]
    public void Abbrechen_fuegt_nichts_ein_und_leere_Suche_meldet_es()
    {
        Run(page =>
        {
            page.Insert(ItemKind.Symbol);
            var picker = Picker(page);
            picker.ShowLibrary(SymbolSet.Tools);
            // Die Suche gilt für alle Kategorien
            picker.SearchBox.Text = "Pfeil";
            Assert.All(picker.Shown, s => Assert.Equal(SymbolLibrary.Arrows, s.Library));
            picker.SearchBox.Text = "xyzzy";
            Assert.Empty(picker.Shown);
            Assert.True(picker.EmptyText.IsVisible);
            Assert.Null(picker.Selected);
            picker.Accept();
            Assert.NotNull(page.OpenSymbolPicker);
            picker.SearchBox.Text = "";
            Assert.False(picker.EmptyText.IsVisible);
            // Esc schließt ohne Ergebnis
            var dialog = TopLevel.GetTopLevel(picker.SearchBox) as Window;
            Assert.NotNull(dialog);
            dialog!.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Finish(page);
            Assert.Null(picker.Result);
            Assert.Empty(page.Session.Document.Items);
            Assert.Equal(0, page.Session.History.UndoCount);
        });
    }

    [Fact]
    public void Eingabe_im_Suchfeld_uebernimmt_das_erste_Symbol()
    {
        Run(page =>
        {
            page.Insert(ItemKind.Symbol);
            var picker = Picker(page);
            picker.WhiteOnBlackButton.IsChecked = false;
            picker.SearchBox.Text = "Schraubendreher";
            picker.SearchBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Finish(page);
            Assert.Equal("screwdriver", Assert.IsType<SymbolItem>(Assert.Single(page.Session.Document.Items)).SymbolId);
        });
    }

    [Fact]
    public void Symbol_waehlen_in_den_Eigenschaften_tauscht_das_Symbol_aus()
    {
        Run(page =>
        {
            var item = (SymbolItem)page.Session.Insert(new SymbolItem { Library = SymbolLibrary.Ghs, SymbolId = "ghs07", WidthMm = 12, HeightMm = 12, Color = "#000000" });
            Dispatcher.UIThread.RunJobs();
            int steps = page.Session.History.UndoCount;
            var button = page.Properties.GetVisualDescendants().OfType<Button>()
                .First(b => AutomationProperties.GetName(b) == SymbolStrings.Symbol_Props_Choose);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var picker = Picker(page);
            // Das aktuelle Symbol ist gewählt, seine Kategorie gezeigt
            Assert.Equal("ghs07", picker.Selected!.Id);
            Assert.All(picker.Shown, s => Assert.Equal(SymbolLibrary.Ghs, s.Library));
            picker.SearchBox.Text = "Erdung";
            picker.Accept();
            Finish(page);
            Assert.Equal((SymbolSet.Electrical, "earth", 12.0), (item.Library, item.SymbolId, item.WidthMm));
            Assert.Equal("#000000", item.Color);
            Assert.Equal(steps + 1, page.Session.History.UndoCount);
            Assert.Contains(SymbolStrings.Symbol_History_Replace, page.Session.History.UndoDescriptions);
            page.Session.Undo();
            Assert.Equal("ghs07", ((SymbolItem)page.Session.Document.Items[0]).SymbolId);
        });
    }
}
