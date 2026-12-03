// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Options;
using Plakette.UI.Pages;

namespace Plakette.Tests.R1;

/// <summary>
/// Oberfläche der offenen Reste der ersten Runde: Einstellungen (Systemschriften, Druckerschrift neuer Texte, Datei der
/// globalen Variablen, Druckbereich, Hilfslinien), Größe bei freiem Winkel, Barcode im Rahmen, Schnell-Datenquelle mit
/// Datum und Uhrzeit, Datenquelle auf die Fläche ziehen, Beschnittkonturen und Vorlagenbild verknüpfen.
/// </summary>
public sealed class R1UiTests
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
        page.SetZoom(1, null);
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

    private static Point At(MainWindow window, DesignerPage page, double x, double y) =>
        page.Canvas.TranslatePoint(page.Canvas.ToScreen(x, y), window)!.Value;

    private static void Drag(MainWindow window, Point from, Point to, int steps = 6)
    {
        window.MouseDown(from, MouseButton.Left);
        for (int i = 1; i <= steps; i++) window.MouseMove(from + (to - from) * i / steps);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public void Einstellungen_haben_Felder_fuer_Schriften_globale_Variablen_Druckbereich_und_Hilfslinien() => Run((state, window, _) =>
    {
        window.ShowPage("einstellungen");
        Dispatcher.UIThread.RunJobs();
        var page = (SettingsPage)window.PageFor("einstellungen");
        var boxes = page.GetLogicalDescendants().OfType<ComboBox>().ToList();
        var systemFonts = boxes.Single(b => (string?)b.Tag == nameof(PlaketteSettings.SystemFonts));
        systemFonts.SelectedItem = systemFonts.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, SystemFontsMode.AlwaysHide));
        Assert.Equal(SystemFontsMode.AlwaysHide, state.Settings.SystemFonts);
        var printerFont = boxes.Single(b => (string?)b.Tag == nameof(PlaketteSettings.DefaultPrinterFont));
        Assert.DoesNotContain(printerFont.Items.OfType<ComboBoxItem>(), i => (string?)i.Tag is "P" or "GS");
        printerFont.SelectedItem = printerFont.Items.OfType<ComboBoxItem>().Single(i => (string?)i.Tag == "D");
        Assert.Equal("D", state.Settings.DefaultPrinterFont);
        var printArea = page.GetLogicalDescendants().OfType<CheckBox>().Single(b => (string?)b.Tag == nameof(PlaketteSettings.ShowPrintArea));
        printArea.IsChecked = false;
        Assert.False(state.Settings.ShowPrintArea);
        Assert.False(state.View.ShowPrintArea);
        var headers = page.GetLogicalDescendants().OfType<SettingCard>().Select(c => c.Header)
            .Concat(page.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")).ToList();
        Assert.Contains(OptionsStrings.Options_Field_GlobalVariablesPath, headers);
        Assert.Contains(OptionsStrings.Options_Field_Guides, headers);
        Assert.Contains(TextStrings.Text_Settings_Field_SystemFonts, headers);
    });

    [Fact]
    public void Druckbereich_und_Hilfslinien_werden_gemerkt() => Run((state, window, page) =>
    {
        using var temp = new TempFolder();
        string file = temp.File("hilfslinien.plakette");
        Assert.True(state.SaveTo(file));
        page.Session.Guides.Add(new GuideLine(true, 12.5));
        page.Session.Guides.Add(new GuideLine(false, 30));
        page.Session.SaveGuides();
        var stored = ViewMemory.GuidesFor(state.Settings, file);
        Assert.NotNull(stored);
        Assert.Equal([12.5], stored.Horizontal);
        Assert.Equal([30.0], stored.Vertical);

        // Neu geöffnet: die Hilfslinien kommen wieder
        state.NewDocument();
        Dispatcher.UIThread.RunJobs();
        Assert.True(state.OpenFile(file));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(page.Session.Guides, g => g.Horizontal && g.PositionMm == 12.5);
        Assert.Contains(page.Session.Guides, g => !g.Horizontal && g.PositionMm == 30);

        // Ansicht „Druckbereich“ wird in den Einstellungen gemerkt
        state.View.ShowPrintArea = false;
        state.View.Notify();
        Assert.False(state.Settings.ShowPrintArea);
    });

    [Fact]
    public void Hilfslinien_bereinigt_und_auf_zwanzig_Dateien_begrenzt()
    {
        var settings = new PlaketteSettings();
        for (int i = 0; i < 25; i++) settings = ViewMemory.WithGuides(settings, $"C:/e/{i}.plakette", [i, double.NaN, -1], []);
        Assert.Equal(ViewMemory.MaxGuideFiles, settings.Guides.Count);
        Assert.Equal("C:/e/24.plakette", settings.Guides[0].File);
        Assert.Equal([24.0], settings.Guides[0].Horizontal);
        settings = ViewMemory.WithGuides(settings, "C:/e/24.plakette", [], []);
        Assert.Null(ViewMemory.GuidesFor(settings, "C:/e/24.plakette"));
        var named = ViewMemory.WithSecretName(new PlaketteSettings(), "database", "erp:00ff", "SQL Server · Server: db1");
        Assert.Equal("SQL Server · Server: db1", ViewMemory.SecretName(named, "database", "erp:00ff"));
    }

    [Fact]
    public void Frei_gedrehtes_Rechteck_hat_Griffe_und_aendert_die_Groesse_in_seinen_Achsen() => Run((state, window, page) =>
    {
        state.View.Snap = SnapMode.None;
        var rect = (RectangleItem)page.Session.Insert(new RectangleItem { WidthMm = 20, HeightMm = 10, Filled = true });
        page.Session.Edit(_ => { rect.X = 30; rect.Y = 15; });
        page.Session.SetAngleAboutCenter(rect, 30, page.Session.ModelBoundsOf(rect));
        page.Session.Select([rect.Id]);
        Dispatcher.UIThread.RunJobs();
        var before = page.Session.ModelBoundsOf(rect);
        // Rechte Kantenmitte des gedrehten Rahmens: Mitte + 10 mm in Richtung 30°
        double rad = 30 * Math.PI / 180;
        var right = At(window, page, before.CenterX + 10 * Math.Cos(rad), before.CenterY + 10 * Math.Sin(rad));
        // 5 mm in der Achse des Objekts weiter ziehen
        var to = At(window, page, before.CenterX + 15 * Math.Cos(rad), before.CenterY + 15 * Math.Sin(rad));
        Drag(window, right, to);
        Assert.Equal(25, rect.WidthMm, 0.2);
        Assert.Equal(10, rect.HeightMm, 0.01);
        Assert.Equal(30, rect.Angle, 1e-6);
        // Die linke Kante bleibt stehen: die Mitte wandert um 2,5 mm in Richtung 30°
        var after = page.Session.ModelBoundsOf(rect);
        Assert.Equal(before.CenterX + 2.5 * Math.Cos(rad), after.CenterX, 0.15);
        Assert.Equal(before.CenterY + 2.5 * Math.Sin(rad), after.CenterY, 0.15);
        Assert.Equal(ResizeHandle.Left | ResizeHandle.Right | ResizeHandle.Top | ResizeHandle.Bottom, RotatedResize.HandlesFor(rect));
    });

    [Fact]
    public void Barcode_im_Rahmen_nimmt_die_Hoehe_ohne_Klarschrift() => Run((state, window, page) =>
    {
        var toolbox = page.ToolboxPanel;
        Click(toolbox.ButtonFor(ItemKind.Barcode));
        Drag(window, At(window, page, 10, 10), At(window, page, 60, 35));
        var barcode = Assert.IsType<BarcodeItem>(Assert.Single(state.Document.Items));
        var bounds = page.Session.ModelBoundsOf(barcode);
        // Striche + Klarschrift = aufgezogene Höhe (25 mm), auf Punkte gerundet
        Assert.Equal(25, bounds.Height, 0.3);
        Assert.True(barcode.HeightMm < 25);
        Assert.True(barcode.HeightMm >= 1);
    });

    [Fact]
    public void Schnell_Datenquelle_legt_Datum_und_Uhrzeit_an() => Run((state, _, page) =>
    {
        var toolbox = page.ToolboxPanel;
        var dateText = Assert.IsType<TextItem>(toolbox.InsertWithNewSource(ItemKind.Text, VariableKind.DateTime, DateTimeContent.Date));
        var timeText = Assert.IsType<TextItem>(toolbox.InsertWithNewSource(ItemKind.Text, VariableKind.DateTime, DateTimeContent.Time));
        var variables = state.Document.Variables.OfType<DateTimeVariable>().ToList();
        Assert.Equal(2, variables.Count);
        Assert.Equal(DateTimeContent.Date, variables[0].Kind);
        Assert.Equal(DateTimeContent.Time, variables[1].Kind);
        Assert.Equal(DateTimeFormat.TimeFormats[0], variables[1].Format);
        Assert.Equal(Template.Placeholder(variables[0].Name), dateText.Content);
        Assert.Equal(Template.Placeholder(variables[1].Name), timeText.Content);
        var flyout = new MenuFlyout();
        toolbox.FillQuickMenu(flyout, ItemKind.Text);
        var create = (MenuItem)flyout.Items[1]!;
        Assert.Equal(4, create.Items.Count);
    });

    [Fact]
    public void Datenquelle_auf_die_Flaeche_gezogen_verknuepft_oder_legt_Text_an() => Run((state, window, page) =>
    {
        var variable = page.Session.AddVariable(VariableKind.Prompt);
        var barcode = (BarcodeItem)page.Session.Insert(new BarcodeItem { Content = "123" });
        page.Session.Edit(_ => { barcode.X = 10; barcode.Y = 10; });
        Dispatcher.UIThread.RunJobs();
        var bounds = page.Session.ModelBoundsOf(barcode);
        var onBarcode = page.Canvas.ToScreen(bounds.CenterX, bounds.CenterY);
        Assert.Same(barcode, page.DropSource(variable.Name, onBarcode));
        Assert.Equal(Template.Placeholder(variable.Name), barcode.Content);
        Assert.Equal(DataStrings.Data_Ui_SetSource.Replace("{0}", page.Session.DisplayName(barcode), StringComparison.Ordinal), page.Session.History.UndoDescriptions[0]);

        var empty = page.Canvas.ToScreen(70, 40);
        var text = Assert.IsType<TextItem>(page.DropSource(variable.Name, empty));
        Assert.Equal(Template.Placeholder(variable.Name), text.Content);
        Assert.Equal((70.0, 40.0), (text.X, text.Y));
    });

    [Fact]
    public void Beschnittkonturen_eines_Bildes_lassen_sich_bearbeiten() => Run((state, _, page) =>
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAX+XDSwAAAABJRU5ErkJggg==";
        var image = (ImageItem)page.Session.Insert(new ImageItem { ImageBase64 = png, WidthMm = 20, HeightMm = 10 });
        page.Session.Select([image.Id]);
        Dispatcher.UIThread.RunJobs();
        var panel = page.GetLogicalDescendants().OfType<PropertyPanel>().First();
        var contours = panel.ParseContours("0; 0\n10; 0\n10; 10\n\n12; 0\n20; 0\n20; 10");
        Assert.NotNull(contours);
        Assert.Equal(2, contours.Count);
        Assert.Null(panel.ParseContours("0; 0\n10; 0"));
        // Der Knopf trägt seinen Text in einem Raster (kürzt mit „…“); gefunden wird er über den Namen für die Barrierefreiheit
        var frame = page.GetLogicalDescendants().OfType<Button>().First(b =>
            Avalonia.Automation.AutomationProperties.GetName(b) == ImageStrings.Image_Props_ClipFrame || b.Content as string == ImageStrings.Image_Props_ClipFrame);
        Click(frame);
        Assert.NotNull(image.ClipContours);
        Assert.Equal(4, Assert.Single(image.ClipContours).Count);
        Assert.Null(page.Session.Analysis.For(image)!.Error);
    });

    [Fact]
    public void Vorlagenbild_hat_Laden_und_Verknuepfen() => Run((state, _, page) =>
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAX+XDSwAAAABJRU5ErkJggg==";
        var tracing = (TracingImageItem)page.Session.Insert(new TracingImageItem { ImageBase64 = png, WidthMm = 40, HeightMm = 20 });
        page.Session.Select([tracing.Id]);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(page.GetLogicalDescendants().OfType<Button>(), b => b.Content as string == ImageStrings.Image_Background_LinkFile);
        page.Canvas.RenderLabel();
        Assert.Null(page.Canvas.RenderError);
    });
}
