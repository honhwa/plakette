// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Plakette.Core.Model;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Doppelklick bearbeitet den Inhalt, nicht den Namen (wie in Text- und Grafikprogrammen): auf der Fläche Text direkt mit
/// dem Cursor an der Klickstelle, Barcode in den Eigenschaften mit dem Inhaltsfeld; in der Objektliste ebenso.
/// Umbenennen bleibt bei F2 (Objektliste) und im Kontextmenü.
/// </summary>
public sealed class DoubleClickUiTests
{
    private static (AppState State, MainWindow Window, DesignerPage Page) Open()
    {
        var state = AppState.OpenDemo(strict: false);
        var window = new MainWindow(state) { Width = 1500, Height = 950 };
        window.Show();
        window.ShowPage("designer");
        var page = (DesignerPage)window.PageFor("designer");
        state.NewDocument(new LabelSetup { WidthMm = 100, HeightMm = 50 });
        Dispatcher.UIThread.RunJobs();
        page.SetZoom(2, null);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return (state, window, page);
    }

    private static void Run(Action<AppState, MainWindow, DesignerPage> test) => UiSession.Run(() =>
    {
        var (state, window, page) = Open();
        using var owner = state;
        try { test(state, window, page); }
        finally { window.CloseDiscarding(); }
    });

    /// <summary>
    /// Doppelklick. Das Objekt vorher wählen (<see cref="Prepare"/>): Sonst baut der erste Klick Liste und Eigenschaften
    /// neu auf, und unter Last liegen die Klicks weiter auseinander als die Doppelklickzeit.
    /// </summary>
    private static void DoubleClick(MainWindow window, Point at)
    {
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Prepare(DesignerPage page, LabelItem item)
    {
        page.Session.Select([item.Id]);
        Dispatcher.UIThread.RunJobs();
        page.UpdateLayout();
    }

    /// <summary>Punkt im Fenster an der relativen Stelle (0 … 1) des Objekts.</summary>
    private static Point On(MainWindow window, DesignerPage page, LabelItem item, double fx, double fy)
    {
        var rect = page.Canvas.ToScreen(page.Session.Analysis.For(item)!.BoundsMm);
        return page.Canvas.TranslatePoint(new Point(rect.X + rect.Width * fx, rect.Y + rect.Height * fy), window)!.Value;
    }

    private static TextItem Text(DesignerPage page, string content)
    {
        var text = (TextItem)page.Session.Insert(DesignerSession.Create(ItemKind.Text));
        page.Session.Edit(_ =>
        {
            text.Content = content;
            text.X = 10;
            text.Y = 10;
            text.FontHeightMm = 8;
        });
        Dispatcher.UIThread.RunJobs();
        return text;
    }

    [Fact]
    public void Doppelklick_auf_Text_bearbeitet_den_Inhalt_mit_Cursor_an_der_Klickstelle() => Run((state, window, page) =>
    {
        var text = Text(page, "ABCDEFGHIJ");
        Prepare(page, text);
        DoubleClick(window, On(window, page, text, 0.1, 0.5));
        var editor = Assert.IsType<TextBox>(page.InlineEditor);
        Assert.Equal("ABCDEFGHIJ", editor.Text);
        // Nichts gewählt, der Cursor steht vorn (nicht der ganze Text markiert wie bei F2)
        Assert.Equal(editor.SelectionStart, editor.SelectionEnd);
        int left = editor.CaretIndex;
        Assert.True(left <= 3, $"Cursor vorn erwartet, steht bei {left}");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(page.InlineEditor);

        Prepare(page, text);
        DoubleClick(window, On(window, page, text, 0.9, 0.5));
        editor = Assert.IsType<TextBox>(page.InlineEditor);
        Assert.True(editor.CaretIndex >= 7, $"Cursor hinten erwartet, steht bei {editor.CaretIndex}");
        Assert.True(editor.CaretIndex > left);
        // Tippen fügt an der Stelle ein, Eingabe übernimmt als ein Schritt
        editor.Text = "ABCDEFGHIJ!";
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("ABCDEFGHIJ!", text.Content);
        // Der Name bleibt
        Assert.Null(page.RenameBox);
    });

    [Fact]
    public void Doppelklick_auf_Barcode_fokussiert_das_Inhaltsfeld_nicht_den_Namen() => Run((state, window, page) =>
    {
        var barcode = (BarcodeItem)page.Session.Insert(DesignerSession.Create(ItemKind.Barcode));
        page.Session.Edit(_ => { barcode.X = 10; barcode.Y = 10; });
        Prepare(page, barcode);
        DoubleClick(window, On(window, page, barcode, 0.5, 0.4));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(page.InlineEditor);
        Assert.Equal([barcode.Id], page.Session.Selection);
        var content = Assert.IsAssignableFrom<TextBoxField>(page.Properties.ContentField);
        Assert.True(content.TextBox.IsFocused, "Inhaltsfeld hat nicht den Fokus");
        Assert.Equal(barcode.Content, content.TextBox.Text);
        Assert.Null(page.RenameBox);
    });

    [Fact]
    public void Doppelklick_in_der_Objektliste_bearbeitet_den_Inhalt_F2_benennt_um() => Run((state, window, page) =>
    {
        var text = Text(page, "Lot");
        var barcode = (BarcodeItem)page.Session.Insert(DesignerSession.Create(ItemKind.Barcode));
        page.Session.Edit(_ => { barcode.X = 50; barcode.Y = 20; });
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        // Text: Bearbeitung auf der Fläche, Cursor am Ende
        Prepare(page, text);
        var row = page.Tree.ContainerOf(text.Id)!;
        DoubleClick(window, row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window)!.Value);
        var editor = Assert.IsType<TextBox>(page.InlineEditor);
        Assert.Null(page.RenameBox);
        Assert.Equal(3, editor.CaretIndex);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        // Barcode: Eigenschaften mit dem Inhaltsfeld
        Prepare(page, barcode);
        row = page.Tree.ContainerOf(barcode.Id)!;
        DoubleClick(window, row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window)!.Value);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(page.RenameBox);
        Assert.Equal([barcode.Id], page.Session.Selection);
        Assert.True(page.Properties.ContentField!.TextBox.IsFocused, "Inhaltsfeld hat nicht den Fokus");

        // Umbenennen: F2 in der Liste
        page.Tree.ContainerOf(barcode.Id)!.Focus();
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(page.RenameBox);
    });

    [Fact]
    public void Kontextmenue_der_Objektliste_bietet_Umbenennen() => Run((state, window, page) =>
    {
        var text = Text(page, "Lot");
        page.Session.Select([text.Id]);
        var menu = new ContextMenu();
        page.FillTreeMenu(menu.Items);
        Assert.Contains(menu.Items.OfType<MenuItem>(), m => Equals(m.Header, Plakette.Core.Resources.DesignerStrings.Designer_Command_Rename));
    });

    [Fact]
    public void Doppelklick_auf_eine_Gruppe_betritt_sie_weiterhin() => Run((state, window, page) =>
    {
        var a = (RectangleItem)page.Session.Insert(new RectangleItem { WidthMm = 20, HeightMm = 10, Filled = true });
        var b = (RectangleItem)page.Session.Insert(new RectangleItem { WidthMm = 20, HeightMm = 10, Filled = true });
        page.Session.Edit(_ => { a.X = 10; a.Y = 10; b.X = 40; b.Y = 10; });
        page.Session.Select([a.Id, b.Id]);
        var group = page.Session.GroupSelection()!;
        Prepare(page, group);
        DoubleClick(window, On(window, page, a, 0.5, 0.5));
        Assert.Same(group, page.Session.EnteredGroup);
        Assert.Equal([a.Id], page.Session.Selection);
        Assert.Null(page.InlineEditor);
    });
}
