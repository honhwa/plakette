// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Export;
using Plakette.UI.Pages;
using SkiaSharp;

namespace Plakette.Tests.Ui;

/// <summary>Export und Austausch in der Oberfläche ohne Bildschirm (B13).</summary>
public sealed partial class ExportUiTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(1));

    private static LabelDocument Label()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 40, HeightMm = 20 } };
        doc.Variables.Add(new PromptVariable { Name = "Kunde", DefaultValue = "Muster" });
        doc.Variables.Add(new CounterVariable { Name = "Nr", PromptForStart = true, Digits = 3 });
        doc.Items.Add(new TextItem { Id = "t", Name = "Zeile", Content = "{Kunde} {Nr}", X = 2, Y = 2 });
        return doc;
    }

    private static int Pages(string path) => PageRegex().Matches(Encoding.Latin1.GetString(File.ReadAllBytes(path))).Count;

    [GeneratedRegex(@"/Type\s*/Page[^s]")]
    private static partial Regex PageRegex();

    private static void WithDesigner(LabelDocument document, Func<AppState, MainWindow, DesignerPage, Task> test)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.ReplaceDocument(document, edited: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                await test(state, window, (DesignerPage)window.PageFor("designer"));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Menue_Exportieren_mit_Formaten_Dialog_und_Bild_kopieren()
    {
        WithDesigner(Label(), (state, window, page) =>
        {
            var button = page.FindControl<DropDownButton>("ExportButton")!;
            Assert.Equal(ExportStrings.Export_Ui_Menu, button.Content);
            var headers = ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().Select(m => (string?)m.Header).ToList();
            Assert.Contains("Als PDF-Dokument …", headers);
            Assert.Contains("Als PNG-Bild (Druckraster) …", headers);
            Assert.Contains("Als SVG-Grafik …", headers);
            Assert.Contains(ExportStrings.Export_Ui_Dialog + " …", headers);
            Assert.Contains(ExportStrings.Export_Ui_CopyImage, headers);
            Assert.Contains(page.PaletteCommands(), c => c.Name == ExportStrings.Export_Ui_Dialog && c.Gesture.EndsWith("E", StringComparison.Ordinal));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Designer_exportiert_PDF_PNG_SVG_und_alle_Etiketten_der_Datei()
    {
        using var temp = new TempFolder();
        var doc = Label();
        var second = new LabelDefinition { Id = "label-2", Setup = { WidthMm = 10, HeightMm = 10 } };
        second.MainPage.Items.Add(new RectangleItem { Id = "q", WidthMm = 10, HeightMm = 10, Filled = true });
        doc.Labels.Add(second);
        WithDesigner(doc, async (state, window, page) =>
        {
            var pdf = temp.File("etikett.pdf");
            var result = await page.ExportToAsync(pdf, new ExportRequest(new PdfExporter(), null, new Dictionary<string, string>()));
            Assert.NotNull(result);
            Assert.Equal(1, Pages(pdf));
            Assert.Equal(string.Format(ExportStrings.Export_Ui_Done, pdf), window.InfoText.Text);

            var all = temp.File("alle.pdf");
            await page.ExportToAsync(all, new ExportRequest(new PdfExporter(), null, new Dictionary<string, string>(), AllLabels: true));
            Assert.Equal(2, Pages(all));

            var png = temp.File("bild.png");
            await page.ExportToAsync(png, new ExportRequest(new PngExporter(), 300, new Dictionary<string, string>()));
            using (var bitmap = SKBitmap.Decode(png)) Assert.Equal(480, bitmap.Width);

            var svg = temp.File("grafik.svg");
            await page.ExportToAsync(svg, new ExportRequest(new SvgExporter(), null, new Dictionary<string, string>()));
            Assert.Contains("viewBox=\"0 0 320 160\"", File.ReadAllText(svg), StringComparison.Ordinal);

            // Mehrere Etiketten als PNG: je Etikett eine Datei
            await page.ExportToAsync(temp.File("je.png"), new ExportRequest(new PngExporter(), null, new Dictionary<string, string>(), AllLabels: true));
            Assert.True(File.Exists(temp.File("je-0001.png")) && File.Exists(temp.File("je-0002.png")));

            // Nie in ein Etikett
            var label = temp.File("x.plakette");
            Assert.Null(await page.ExportToAsync(label, new ExportRequest(new PdfExporter(), null, new Dictionary<string, string>())));
            Assert.False(File.Exists(label));
        });
    }

    [Fact]
    public void Fehler_am_Objekt_wird_gemeldet_und_nichts_geschrieben()
    {
        using var temp = new TempFolder();
        var doc = Label();
        doc.Items.Add(new BarcodeItem { Id = "e", Name = "EAN", Symbology = Symbology.Ean13, Content = "ABC" });
        WithDesigner(doc, async (state, window, page) =>
        {
            var pdf = temp.File("x.pdf");
            Assert.Null(await page.ExportToAsync(pdf, new ExportRequest(new PdfExporter(), null, new Dictionary<string, string>())));
            Assert.False(File.Exists(pdf));
            Assert.Contains("EAN", window.InfoText.Text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Als_Bild_kopieren_legt_das_Druckraster_als_PNG_ab()
    {
        WithDesigner(Label(), async (state, window, page) =>
        {
            var clipboard = new MemoryClipboard();
            page.Clipboard = clipboard;
            await page.CopyLabelImageAsync();
            Assert.NotNull(clipboard.Content.Image);
            using var bitmap = SKBitmap.Decode(clipboard.Content.Image);
            Assert.Equal(320, bitmap.Width);
            Assert.Equal(160, bitmap.Height);
            Assert.Equal(ExportStrings.Export_Ui_Copied, window.InfoText.Text);
        });
    }

    [Fact]
    public void Dialog_liest_alle_Optionen_und_meldet_ungueltige()
    {
        UiSession.Run(() =>
        {
            ExportDialog.Forget();
            var dialog = new ExportDialog(LabelExport.Available(null), "pdf", canAllLabels: true);
            Assert.IsType<PdfExporter>(dialog.SelectedExporter);
            Assert.True(dialog.AllLabels.IsVisible);
            dialog.Mode.SelectedIndex = 1;
            dialog.Dpi.SelectedIndex = 2;
            dialog.Colors.IsChecked = true;
            dialog.Foreground.Text = "#000080";
            dialog.Background.Text = "#FFFFC8";
            dialog.Sheet.SelectedIndex = 2; // A4
            dialog.Landscape.IsChecked = true;
            dialog.Columns.Text = "3";
            dialog.MarginLeft.Text = "4,5";
            dialog.Outline.IsChecked = true;
            dialog.Proof.IsChecked = true;
            dialog.PdfA.IsChecked = true;
            dialog.AllLabels.IsChecked = true;
            var request = dialog.Read()!;
            Assert.Equal(300, request.Dpi);
            Assert.True(request.AllLabels);
            Assert.Equal("printed", request.Settings[ExportKeys.Mode]);
            Assert.Equal("#000080", request.Settings[ExportKeys.Foreground]);
            Assert.Equal("a4", request.Settings[ExportKeys.Sheet]);
            Assert.Equal("landscape", request.Settings[ExportKeys.Orientation]);
            Assert.Equal("3", request.Settings[ExportKeys.Columns]);
            Assert.Equal("4.5", request.Settings[ExportKeys.MarginLeft]);
            Assert.Equal("true", request.Settings[ExportKeys.Outline]);
            Assert.True(request.Settings.ContainsKey(ExportKeys.ProofDate));
            Assert.Equal("true", request.Settings[ExportKeys.PdfA]);

            // Die Wahl bleibt für den nächsten Dialog
            var again = new ExportDialog(LabelExport.Available(null), null, canAllLabels: false);
            Assert.IsType<PdfExporter>(again.SelectedExporter);
            Assert.Equal(1, again.Mode.SelectedIndex);
            Assert.Equal("3", again.Columns.Text);
            Assert.False(again.AllLabels.IsVisible);

            // PNG: Bogen und Darstellung gesperrt; ungültige Farbe mit Meldung
            again.Format.SelectedIndex = 1;
            Assert.False(again.Sheet.IsEnabled);
            Assert.False(again.Mode.IsEnabled);
            again.Foreground.Text = "rot";
            Assert.Null(again.Read());
            Assert.True(again.Error.IsVisible);
            Assert.Contains("rot", again.Error.Text, StringComparison.Ordinal);
            ExportDialog.Forget();
        });
    }

    [Fact]
    public void Datenquellen_ohne_Verweise_exportieren_CSV_und_mit_Ersetzen_importieren()
    {
        using var temp = new TempFolder();
        var doc = Label();
        doc.Variables.Add(new ConstantVariable { Name = "Kopie", Value = "{Kunde}" });
        WithDesigner(doc, async (state, window, page) =>
        {
            var file = temp.File("daten.plakette-data");
            var export = await page.ExportDataModelToAsync(file, independentOnly: true);
            Assert.Equal(2, export.ExportedCount);
            Assert.Contains("Kopie (Kunde)", window.InfoText.Text, StringComparison.Ordinal);

            var csv = temp.File("variablen.csv");
            await page.ExportVariablesCsvToAsync(csv);
            Assert.Equal(4, File.ReadAllLines(csv).Length);

            // Import ersetzt „Kunde“ (gleiche Art) und lässt sich rückgängig machen
            var incoming = temp.File("neu.plakette-data");
            File.WriteAllText(incoming, DataSourceTransfer.Export([new PromptVariable { Name = "Kunde", DefaultValue = "Neu" }], []));
            var merged = await page.ImportDataModelFromAsync(incoming, DataMergeMode.Replace);
            Assert.Equal(["Kunde"], merged!.Replaced);
            Assert.Equal("Neu", ((PromptVariable)state.Document.Variables[0]).DefaultValue);
            page.Session.Undo();
            Assert.Equal("Muster", ((PromptVariable)state.Document.Variables[0]).DefaultValue);

            // Ungültige Struktur: Meldung, nichts geändert
            File.WriteAllText(incoming, "{ \"plaketteDataSources\": 1, \"variables\": [ { \"name\": \"X\" } ] }");
            Assert.Null(await page.ImportDataModelFromAsync(incoming, DataMergeMode.Replace));
            Assert.Contains("type", window.InfoText.Text, StringComparison.Ordinal);
            Assert.Equal(3, state.Document.Variables.Count);
        });
    }

    // ================= Seite Drucken =================

    private static void WithPrintPage(LabelDocument document, Func<AppState, MainWindow, PrintPage, Task> test)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [], DefaultPrinterId = null });
            state.ReplaceDocument(document, edited: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new Core.Data.FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                await test(state, window, page);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Druckseite_speichert_den_Auftrag_als_PDF_auch_ohne_Drucker()
    {
        using var temp = new TempFolder();
        WithPrintPage(Label(), async (state, window, page) =>
        {
            page.QuantityBox.Value = 3;
            page.CopiesBox.Value = 2;
            Dispatcher.UIThread.RunJobs();
            page.RefreshNow();
            var button = page.FindControl<Button>("SavePdfButton")!;
            Assert.True(button.IsEnabled);
            Assert.False(page.PrintButton.IsEnabled);
            var pdf = temp.File("auftrag.pdf");
            await page.SavePdfToAsync(pdf);
            Assert.Equal(6, Pages(pdf));
            Assert.Equal(string.Format(ExportStrings.Export_Ui_Done, pdf), window.InfoText.Text);

            // Mit Bogen: 6 Etiketten auf einer Seite A4
            var sheet = temp.File("bogen.pdf");
            await page.SavePdfToAsync(sheet, new ExportRequest(new PdfExporter(), null, new Dictionary<string, string> { [ExportKeys.Sheet] = "a4" }));
            Assert.Equal(1, Pages(sheet));
        });
    }

    [Fact]
    public void Druckwerte_laden_und_speichern()
    {
        using var temp = new TempFolder();
        WithPrintPage(Label(), async (state, window, page) =>
        {
            var values = temp.File("druck.values");
            File.WriteAllText(values, "Kunde=Aus Datei\nNr=42\nFremd=1\n");
            Assert.Equal(2, await page.LoadValuesFromAsync(values));
            var kunde = page.Cards.Single(c => c.Name == "Kunde");
            var nr = page.Cards.Single(c => c.Name == "Nr");
            Assert.Equal("Aus Datei", kunde.TextBox!.Text);
            Assert.Equal(42, nr.Start);
            Assert.Contains("Fremd", window.InfoText.Text, StringComparison.Ordinal);

            var xml = temp.File("druck.defaults");
            File.WriteAllText(xml, "<variables><variable name=\"Kunde\">XML</variable></variables>");
            await page.LoadValuesFromAsync(xml);
            Assert.Equal("XML", kunde.TextBox.Text);

            var saved = temp.File("gespeichert.plakette-values");
            await page.SaveValuesToAsync(saved);
            var set = PrintValues.Load(saved);
            Assert.Contains(new KeyValuePair<string, string>("Kunde", "XML"), set.Values);
            Assert.Contains(new KeyValuePair<string, string>("Nr", "42"), set.Values);

            File.WriteAllText(values, "kaputt");
            Assert.Equal(0, await page.LoadValuesFromAsync(values));
            Assert.Equal("XML", kunde.TextBox.Text);
        });
    }

    [Fact]
    public void Strg_E_oeffnet_den_Dialog()
    {
        WithDesigner(Label(), async (state, window, page) =>
        {
            window.ExportDocument();
            Dispatcher.UIThread.RunJobs();
            var dialog = ExportDialog.Current;
            Assert.NotNull(dialog);
            // Abbrechen über Esc
            var host = (Window)TopLevel.GetTopLevel(dialog!.Content)!;
            host.Close();
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
            Assert.Null(ExportDialog.Current);
        });
    }
}
