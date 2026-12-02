// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>Objektarten von B4 im Designer: Einfügen, Eigenschaften, Linien-Anfasser, Editor für formatierten Text.</summary>
public sealed class ObjectUiTests
{
    private static (AppState State, MainWindow Window, DesignerPage Page) Open()
    {
        var state = AppState.OpenDemo(strict: false);
        var window = new MainWindow(state) { Width = 1400, Height = 900 };
        window.Show();
        window.ShowPage("designer");
        Dispatcher.UIThread.RunJobs();
        state.NewDocument(new LabelSetup { WidthMm = 100, HeightMm = 60 });
        Dispatcher.UIThread.RunJobs();
        return (state, window, (DesignerPage)window.PageFor("designer"));
    }

    private static void Type(TextBoxField field, string text)
    {
        field.TextBox.Focus();
        field.TextBox.Text = text;
        field.Commit();
    }

    private static void Run(Action<AppState, MainWindow, DesignerPage> test) => UiSession.Run(() =>
    {
        var (state, window, page) = Open();
        using var owner = state;
        try
        {
            test(state, window, page);
        }
        finally
        {
            window.CloseDiscarding();
        }
    });

    /// <summary>Spezifikation 0.3 §7 C16b: übernimmt in der offenen Symbolbibliothek das erste Symbol, schwarz (sonst nichts).</summary>
    private static void AcceptSymbol(DesignerPage page)
    {
        if (page.OpenSymbolPicker is not { } picker) return;
        picker.WhiteOnBlackButton.IsChecked = false;
        picker.Accept();
        Dispatcher.UIThread.RunJobs();
    }

    public static TheoryData<int> Kinds()
    {
        var data = new TheoryData<int>();
        foreach (var (_, kind) in ObjectKinds.Insertable)
            if (kind is not (ItemKind.TracingImage or ItemKind.RichTextFromClipboard)) data.Add((int)kind);
        return data;
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Jede_Objektart_laesst_sich_einfuegen_und_hat_Eigenschaften(int kind) => Run((_, _, page) =>
    {
        page.Insert((ItemKind)kind);
        Dispatcher.UIThread.RunJobs();
        // Spezifikation 0.3 §7 C16b: ein Symbol kommt aus der Symbolbibliothek
        AcceptSymbol(page);
        var item = Assert.Single(page.Session.Document.Items);
        Assert.Equal([item.Id], page.Session.Selection);
        // Das Textfeld stellt B5 dar; bis dahin „noch nicht dargestellt“
        if ((ItemKind)kind != ItemKind.TextBox) Assert.Null(page.Session.Analysis.For(item)!.Error);
        Assert.True(page.Properties.Fields.Count > 3);
        // Neu zeichnen ohne Fehler
        page.Canvas.RenderLabel();
        Assert.Null(page.Canvas.RenderError);
    });

    [Fact]
    public void Menue_Einfuegen_enthaelt_die_neuen_Objektarten() => Run((_, _, page) =>
    {
        var flyout = (MenuFlyout)page.FindControl<DropDownButton>("InsertButton")!.Flyout!;
        var headers = flyout.Items.OfType<MenuItem>().Select(m => m.Header as string).ToList();
        Assert.Contains("Textfeld", headers);
        Assert.Contains("Formatierter Text", headers);
        Assert.Contains("Pfeil", headers);
        Assert.Contains("Vorlagenbild …", headers);
        var table = flyout.Items.OfType<MenuItem>().Single(m => (string?)m.Header == "Tabelle");
        table.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.IsType<TableItem>(Assert.Single(page.Session.Document.Items));
    });

    [Fact]
    public void Rechteck_Stile_Farben_und_Eckenradius() => Run((_, _, page) =>
    {
        var rect = (RectangleItem)page.Session.Insert(new RectangleItem { WidthMm = 20, HeightMm = 10 });
        Dispatcher.UIThread.RunJobs();
        var fill = page.Properties.Field<ChoiceField<FillStyle>>("Füllstil")!;
        fill.ComboBox.SelectedIndex = 4;
        Assert.Equal(FillStyle.Gray50, rect.FillStyle);
        var outline = page.Properties.Field<ChoiceField<LineStyle>>("Umrissstil")!;
        outline.ComboBox.SelectedIndex = 2;
        Assert.Equal(LineStyle.Dashed, rect.OutlineStyle);
        var color = page.Properties.Field<TextField>("Füllfarbe")!;
        Type(color, "grün");
        Assert.NotNull(color.ErrorText);
        Type(color, "#FFFFFF");
        Assert.Equal("#FFFFFF", rect.FillColor);
        Type(color, "");
        Assert.Null(rect.FillColor);
        var radius = page.Properties.Field<NumberField>("Eckenradius")!;
        Type(radius, "5");
        Assert.Equal(RectangleItem.MaxRounding, rect.Rounding);
        Assert.Null(page.Session.Analysis.For(rect)!.Error);
    });

    [Fact]
    public void Formen_uebernehmen_die_letzte_Einstellung_als_Vorgabe() => Run((_, _, page) =>
    {
        page.Insert(ItemKind.Rectangle);
        var first = (RectangleItem)page.Session.Document.Items[0];
        page.Session.Edit(_ => { first.ThicknessMm = 1.5; first.FillStyle = FillStyle.HatchCross; first.Rounding = 2; });
        page.Insert(ItemKind.Ellipse);
        page.Insert(ItemKind.Rectangle);
        var second = (RectangleItem)page.Session.Document.Items[2];
        Assert.Equal((1.5, FillStyle.HatchCross, 2), (second.ThicknessMm, second.FillStyle, second.Rounding));
        Assert.Equal(0.5, ((EllipseItem)page.Session.Document.Items[1]).ThicknessMm);
        page.Insert(ItemKind.Arrow);
        var arrow = (PolygonItem)page.Session.Document.Items[3];
        Assert.Equal(ArrowHead.Filled, arrow.ArrowEnd);
    });

    [Fact]
    public void Linie_Endpunkte_und_Winkel_in_den_Eigenschaften() => Run((_, _, page) =>
    {
        var line = (LineItem)page.Session.Insert(new LineItem { LengthMm = 20 });
        page.Session.Edit(_ => { line.X = 10; line.Y = 10; line.ThicknessMm = 0.5; });
        page.Properties.Rebuild();
        Type(page.Properties.Field<NumberField>("Ende X")!, "30");
        Type(page.Properties.Field<NumberField>("Ende Y")!, "30,25");
        var (start, end) = ItemGeometry.LineEndpoints(line);
        Assert.Equal(30, end.X, 4);
        Assert.Equal(30.25, end.Y, 4);
        Assert.Equal(10, start.X, 4);
        Assert.Equal(45, line.Angle, 3);
        Type(page.Properties.Field<NumberField>("Winkel")!, "90");
        Assert.Equal(90, line.Angle);
        var style = page.Properties.Field<ChoiceField<LineStyle>>("Linienstil")!;
        style.ComboBox.SelectedIndex = 2;
        Assert.Equal(LineStyle.Dotted, line.Style);
    });

    [Fact]
    public void Linie_Endpunkt_und_Dreh_Anfasser_mit_der_Maus() => Run((_, window, page) =>
    {
        var line = (LineItem)page.Session.Insert(new LineItem { LengthMm = 20, ThicknessMm = 0.5 });
        page.Session.Edit(_ => { line.X = 10; line.Y = 20; });
        // Am Raster fangen (B3: der Standard fängt an Objekten)
        page.Session.State.View.Snap = SnapMode.Grid;
        page.SetZoom(2, null);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var canvas = page.Canvas;
        var handles = canvas.LineHandles();
        Assert.Equal(3, handles.Count);
        double perMm = canvas.PixelsPerMm;
        var end = canvas.TranslatePoint(handles[1].Point, window)!.Value;
        int steps = page.Session.History.UndoCount;
        // Ende 10 mm nach unten ziehen (am Raster)
        window.MouseDown(end, MouseButton.Left);
        window.MouseMove(end + new Point(0, 10 * perMm));
        window.MouseUp(end + new Point(0, 10 * perMm), MouseButton.Left);
        var (s, e) = ItemGeometry.LineEndpoints(line);
        // B3 rundet Länge und Winkel der Linie (DesignerGeometry.Clean): das Ende liegt bis auf wenige µm am Raster
        Assert.Equal(30.0, e.X, 0.01);
        Assert.Equal(30.0, e.Y, 0.01);
        // Der Anfang (Mitte der 0,5 mm starken Linie) bleibt
        Assert.Equal((10.0, 20.25), (Math.Round(s.X, 3), Math.Round(s.Y, 3)));
        Assert.Equal(steps + 1, page.Session.History.UndoCount);

        // Drehen mit Umschalt: in Schritten von 15°
        Dispatcher.UIThread.RunJobs();
        handles = canvas.LineHandles();
        var rotate = canvas.TranslatePoint(handles[2].Point, window)!.Value;
        window.MouseDown(rotate, MouseButton.Left);
        window.MouseMove(rotate + new Point(37, 3), RawInputModifiers.Shift);
        window.MouseUp(rotate + new Point(37, 3), MouseButton.Left, RawInputModifiers.Shift);
        Assert.Equal(0, line.Angle % 15, 6);
        var (s2, e2) = ItemGeometry.LineEndpoints(line);
        Assert.Equal(20, (s2.X + e2.X) / 2, 0.01);
        Assert.Equal(25.125, (s2.Y + e2.Y) / 2, 0.01);
    });

    [Fact]
    public void Textfeld_Auto_Fit_zeigt_Grenzen_und_Groessengruppe() => Run((_, _, page) =>
    {
        page.Insert(ItemKind.TextBox);
        var box = (TextBoxItem)page.Session.Document.Items[0];
        Dispatcher.UIThread.RunJobs();
        Assert.Null(page.Properties.Field<NumberField>("Kleinste Schrift"));
        page.Properties.Field<ChoiceField<TextAutoFit>>("Automatisch anpassen")!.ComboBox.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(TextAutoFit.FontSize, box.AutoFit);
        Type(page.Properties.Field<NumberField>("Kleinste Schrift")!, "2");
        Assert.Equal(2, box.AutoFitMinFontMm);
        Type(page.Properties.Field<TextField>("Größengruppe")!, " Preis ");
        Assert.Equal("Preis", box.SizeGroup);
        page.Properties.Field<ChoiceField<TextContour>>("Linke Begrenzung")!.ComboBox.SelectedIndex = 4;
        Assert.Equal(TextContour.TopCut, box.ContourLeft);
        page.Properties.Field<CheckField>("Überschüssigen Text ignorieren (abschneiden statt Fehler)")!.CheckBox.IsChecked = true;
        Assert.True(box.IgnoreOverflow);
    });

    [Fact]
    public void Tabelle_Spalten_Zeilen_Masse_und_Zellen() => Run((_, _, page) =>
    {
        page.Insert(ItemKind.Table);
        var table = (TableItem)page.Session.Document.Items[0];
        Dispatcher.UIThread.RunJobs();
        Type(page.Properties.Field<IntegerField>("Spalten")!, "3");
        Assert.Equal(3, table.Columns.Count);
        Assert.All(table.Rows, r => Assert.Equal(3, r.Cells.Count));
        Type(page.Properties.Field<TextField>("Spaltenbreiten")!, "10; 20");
        Assert.NotNull(page.Properties.Field<TextField>("Spaltenbreiten")!.ErrorText);
        Type(page.Properties.Field<TextField>("Spaltenbreiten")!, "10; 20; 15,5");
        Assert.Equal([10, 20, 15.5], table.Columns.Select(c => c.WidthMm));
        page.Properties.Field<ChoiceField<CellContent>>("Inhalt")!.ComboBox.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var text = Assert.IsType<TextItem>(table.Rows[0].Cells[0].Item);
        Type(page.Properties.Field<IntegerField>("Spalte")!, "2");
        Dispatcher.UIThread.RunJobs();
        page.Properties.Field<ChoiceField<CellContent>>("Inhalt")!.ComboBox.SelectedIndex = 2;
        Assert.IsType<BarcodeItem>(table.Rows[0].Cells[1].Item);
        Assert.NotEqual(text.Id, table.Rows[0].Cells[1].Item!.Id);
        Assert.Null(page.Session.Analysis.For(table)!.Error);
        Type(page.Properties.Field<IntegerField>("Zeilen")!, "1");
        Assert.Single(table.Rows);
    });

    [Fact]
    public void Polygon_Punkte_und_Symbol_Bibliothek() => Run((_, _, page) =>
    {
        page.Insert(ItemKind.Polygon);
        var polygon = (PolygonItem)page.Session.Document.Items[0];
        Dispatcher.UIThread.RunJobs();
        var points = page.Properties.Field<TextField>("Punkte")!;
        Type(points, "0; 0\n10; 0\n5; 8,5");
        Assert.Equal([new PointMm(0, 0), new PointMm(10, 0), new PointMm(5, 8.5)], polygon.Points);
        Type(points, "0; x");
        Assert.Equal("Mindestens zwei Punkte als „x; y“ eingeben (einer je Zeile, nicht negativ).", points.ErrorText);

        page.Insert(ItemKind.Symbol);
        Dispatcher.UIThread.RunJobs();
        AcceptSymbol(page);
        var symbol = (SymbolItem)page.Session.Document.Items[1];
        Dispatcher.UIThread.RunJobs();
        var library = page.Properties.Field<ChoiceField<string>>("Bibliothek")!;
        library.ComboBox.SelectedIndex = SymbolLibrary.Libraries.ToList().IndexOf("packaging");
        Assert.Equal(("packaging", "fragile"), (symbol.Library, symbol.SymbolId));
    });

    [Fact]
    public void Editor_fuer_formatierten_Text_formatiert_sucht_ersetzt_und_uebernimmt() => Run((state, _, page) =>
    {
        var rich = new RichTextItem { Paragraphs = [new RichTextParagraph { Runs = [new RichTextRun { Text = "Hallo Welt" }] }] };
        var editor = new RichTextEditor(rich, ResolvedLabel.Empty, 203);
        editor.Show();
        Dispatcher.UIThread.RunJobs();
        editor.TextBox.SelectionStart = 6;
        editor.TextBox.SelectionEnd = 10;
        editor.ApplyFormat(f => f with { Bold = true });
        editor.TextBox.Text = "Hallo Welt\nzwei";
        editor.SetSearch("welt", "Erde");
        Assert.Equal(1, editor.ReplaceAll());
        Assert.Equal("Hallo Erde\nzwei", editor.Model.Text);
        editor.Load([new RichTextParagraph { Alignment = TextAlign.Center, Runs = [new RichTextRun { Text = "neu", Italic = true }] }]);
        Assert.Equal("neu", editor.TextBox.Text);
        editor.Close();
        Assert.Null(editor.Result);
        Assert.Equal("[neu/]", editor.Model.ToString());
    });

    [Fact]
    public void Vorlagenbild_und_RFID_werden_auf_der_Flaeche_gezeichnet_und_nie_gedruckt() => Run((state, window, page) =>
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAX+XDSwAAAABJRU5ErkJggg==";
        var tracing = (TracingImageItem)page.Session.Insert(new TracingImageItem { ImageBase64 = png, WidthMm = 40, HeightMm = 20 });
        page.Session.Insert(new RfidTagItem { Fields = [new RfidDataField { Data = "3000" }] });
        Dispatcher.UIThread.RunJobs();
        Assert.Null(page.Session.Analysis.For(tracing)!.Error);
        page.Canvas.RenderLabel();
        Assert.Null(page.Canvas.RenderError);
        window.UpdateLayout();
        Assert.NotNull(window.CaptureRenderedFrame());
        using var arrangement = LabelArrangement.Arrange(state.Document, ResolvedLabel.Empty, RenderTarget.Print);
        Assert.DoesNotContain(arrangement.Items, p => p.Item is TracingImageItem);
    });
}
