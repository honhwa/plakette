// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>Oberfläche ohne Bildschirm (Avalonia.Headless): Fenster, Navigation, Etikett anlegen, speichern, öffnen, Einstellungen.</summary>
public sealed class UiTests
{
    // Tastenkürzel: unter macOS mit ⌘, sonst mit Strg (wie MainWindow)
    private static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static readonly (string Slug, string Title)[] Pages =
    [
        ("start", "Start"), ("designer", "Designer"), ("drucken", "Drucken"), ("drucker", "Drucker"),
        ("einstellungen", "Einstellungen"), ("info", "Info"),
    ];

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public void Fenster_oeffnet_mit_Startseite_Demo_Titel_und_aktivem_Drucker()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.Equal("start", window.CurrentSlug);
                Assert.Equal("Start", window.PageTitle.Text);
                Assert.Equal("Neues Etikett anlegen oder vorhandenes öffnen", window.PageSubtitle.Text);
                Assert.Equal("Plakette – Demo – Unbenannt", window.Title);
                Assert.Equal("Plakette · Demo", window.AppTitle.Text);
                Assert.Equal("Demo-Drucker (Datei)", window.StatusTitle.Text);
                Assert.Equal("Datei", window.StatusDetail.Text);
                Assert.Equal(Core.Printing.PrinterKind.File, state.ActivePrinter?.Kind);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Zahlenfelder_der_Seiten_Start_und_Einstellungen_lesen_keine_Tausendertrennzeichen()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                static void Type(NumericUpDown box, string text)
                {
                    var input = box.GetVisualDescendants().OfType<TextBox>().First();
                    input.Focus();
                    input.Text = text;
                    input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                    Dispatcher.UIThread.RunJobs();
                }
                var start = (StartPage)window.PageFor("start");
                // C15: die Felder stehen hinter „Überspringen“
                start.Chooser.Show(Plakette.UI.PrinterUx.ChooserStep.Classic);
                Dispatcher.UIThread.RunJobs();
                start.WidthBox.Value = 57;
                // Deutsch: „1.5“ ist nicht still 15 mm, „12,5“ gilt
                Type(start.WidthBox, "1.5");
                Assert.Equal(57m, start.WidthBox.Value);
                Type(start.WidthBox, "12,5");
                Assert.Equal(12.5m, start.WidthBox.Value);

                window.ShowPage("einstellungen");
                Dispatcher.UIThread.RunJobs();
                var settings = (SettingsPage)window.PageFor("einstellungen");
                var grid = settings.GridBox.Value;
                Type(settings.GridBox, "1.5");
                Assert.Equal(grid, settings.GridBox.Value);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Jede_Seite_oeffnet_ohne_Ausnahme()
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                foreach (var (slug, title) in Pages)
                {
                    window.ShowPage(slug);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(slug, window.CurrentSlug);
                    Assert.Equal(title, window.PageTitle.Text);
                    Assert.False(string.IsNullOrEmpty(window.PageSubtitle.Text));
                    Assert.Same(window.PageFor(slug), window.PageHost.Content);
                    await window.PrepareScreenshotAsync(slug);
                }
                // Über die Navigation und über die Statuskarte
                window.NavSettings.IsChecked = true;
                Assert.Equal("einstellungen", window.CurrentSlug);
                Click(window.StatusCard);
                Assert.Equal("drucker", window.CurrentSlug);
                window.ShowPage("gibt-es-nicht");
                Assert.Equal("start", window.CurrentSlug);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Ohne_Drucker_zeigt_die_Statuskarte_den_Weg_zur_Einrichtung()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [], DefaultPrinterId = null });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.Equal("Kein Drucker", window.StatusTitle.Text);
                Assert.Equal("Drucker einrichten", window.StatusDetail.Text);
                state.UpdateSettings(s => s with { Printers = [new Core.Printing.PrinterDefinition("n", "Lager", Core.Printing.PrinterKind.Network, "10.0.0.9")] });
                Assert.Equal("Lager", window.StatusTitle.Text);
                Assert.Equal("Netzwerk", window.StatusDetail.Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Neu_Speichern_Oeffnen_ueber_AppState_ohne_Dialog()
    {
        using var temp = new TempFolder();
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                state.NewDocument(new LabelSetup { WidthMm = 57, HeightMm = 32, Dpi = 300 });
                Assert.Empty(state.Document.Items);
                Assert.Null(state.DocumentPath);
                Assert.False(state.IsDirty);
                Assert.Equal("Plakette – Demo – Unbenannt", window.Title);

                state.Document.Items.Add(new TextItem { Content = "Hallo {{Welt}}" });
                state.MarkEdited();
                Assert.True(state.IsDirty);
                Assert.Equal("Plakette – Demo – Unbenannt*", window.Title);

                // Ohne Endung: .plakette kommt dazu
                var path = temp.File("muster");
                Assert.True(state.SaveTo(path));
                var saved = path + ".plakette";
                Assert.True(File.Exists(saved));
                Assert.Equal(saved, state.DocumentPath);
                Assert.False(state.IsDirty);
                Assert.Equal("Plakette – Demo – muster.plakette", window.Title);
                Assert.Equal(saved, state.Settings.RecentFiles[0]);
                Assert.Equal(temp.Path, state.Settings.LastFolder);
                Assert.True(window.InfoBar.IsVisible);
                Assert.Equal("Gespeichert: muster.plakette", window.InfoText.Text);

                state.NewDocument();
                Assert.Empty(state.Document.Items);
                Assert.Equal(100, state.Document.Setup.WidthMm);

                Assert.True(state.OpenFile(saved));
                var text = Assert.IsType<TextItem>(Assert.Single(state.Document.Items));
                Assert.Equal("Hallo {{Welt}}", text.Content);
                Assert.Equal((57.0, 32.0, 300), (state.Document.Setup.WidthMm, state.Document.Setup.HeightMm, state.Document.Setup.Dpi));
                Assert.Equal(saved, state.DocumentPath);

                // Der Designer hört erst im Baum auf den Zustand und holt das geöffnete Etikett beim Zeigen nach
                window.ShowPage("designer");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var designer = (DesignerPage)window.PageFor("designer");
                Assert.Equal("57 × 32 mm · 300 dpi · Objekte: 1 · Variablen: 0", designer.Summary);
                var start = (StartPage)window.PageFor("start");
                start.OnShown();
                Assert.Single(start.RecentPanel.Children);
                Assert.False(start.NoRecentText.IsVisible);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Fehler_beim_Oeffnen_erscheinen_als_Meldung()
    {
        using var temp = new TempFolder();
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var broken = temp.File("kaputt.plakette");
                File.WriteAllText(broken, "{ \"formatVersion\": 99 }");
                var before = state.Document;

                Assert.False(state.OpenFile(broken));
                Assert.Same(before, state.Document);
                Assert.True(window.InfoBar.IsVisible);
                Assert.Contains("neueren Plakette", window.InfoText.Text);

                // Zuletzt verwendete Datei, die es nicht mehr gibt: aus der Liste
                var gone = temp.File("weg.plakette");
                state.UpdateSettings(s => s with { RecentFiles = [gone] });
                Assert.False(state.OpenFile(gone));
                Assert.Empty(state.Settings.RecentFiles);
                Assert.Contains("weg.plakette", window.InfoText.Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Startseite_legt_ein_neues_Etikett_an_und_wechselt_zum_Designer()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var start = (StartPage)window.PageFor("start");
                start.WidthBox.Value = 57;
                start.HeightBox.Value = 32;
                start.DpiBox.SelectedIndex = 2;
                Click(start.CreateButton);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("designer", window.CurrentSlug);
                Assert.Equal((57.0, 32.0, 600), (state.Document.Setup.WidthMm, state.Document.Setup.HeightMm, state.Document.Setup.Dpi));
                Assert.Empty(state.Document.Items);

                // In Zoll: 4 × 6 Zoll ergibt 101,6 × 152,4 mm
                state.UpdateSettings(s => s with { Unit = MeasureUnit.Inch });
                Assert.Equal("Zoll", start.WidthUnit.Text);
                start.WidthBox.Value = 4;
                start.HeightBox.Value = 6;
                var setup = start.NewSetup();
                Assert.Equal((101.6, 152.4), (setup.WidthMm, setup.HeightMm));

                // Zu groß wird begrenzt
                state.UpdateSettings(s => s with { Unit = MeasureUnit.Millimeter });
                start.WidthBox.Value = start.WidthBox.Maximum;
                Assert.Equal(LabelSetup.MaxWidthMm, start.NewSetup().WidthMm);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Tastenkuerzel_Neu_und_Drucken()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.NotEmpty(state.Document.Items); // Demo-Etikett
                window.KeyPressQwerty(PhysicalKey.N, Command);
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(state.Document.Items);
                Assert.Equal("designer", window.CurrentSlug);

                window.KeyPressQwerty(PhysicalKey.P, Command);
                Assert.Equal("drucken", window.CurrentSlug);

                int undo = 0, redo = 0;
                state.UndoRequested += () => undo++;
                state.RedoRequested += () => redo++;
                window.KeyPressQwerty(PhysicalKey.Z, Command);
                window.KeyPressQwerty(PhysicalKey.Y, Command);
                window.KeyPressQwerty(PhysicalKey.Z, Command | RawInputModifiers.Shift);
                Assert.Equal((1, 2), (undo, redo));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Schliessen_mit_Aenderungen_fragt_nach()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            var answer = UnsavedChoice.Cancel;
            int asked = 0;
            state.AskUnsaved = () =>
            {
                asked++;
                return Task.FromResult(answer);
            };
            state.MarkEdited();

            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, asked);
            Assert.True(window.IsVisible, "Abbrechen lässt das Fenster offen.");

            answer = UnsavedChoice.Discard;
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, asked);
            Assert.False(window.IsVisible, "Verwerfen schließt das Fenster.");
        });
    }

    [Fact]
    public void Neu_mit_Aenderungen_fragt_nach_und_Abbrechen_behaelt_das_Etikett()
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var before = state.Document;
            state.AskUnsaved = () => Task.FromResult(UnsavedChoice.Cancel);
            state.MarkEdited();

            Assert.False(await state.NewAsync());
            Assert.Same(before, state.Document);

            state.AskUnsaved = () => Task.FromResult(UnsavedChoice.Discard);
            Assert.True(await state.NewAsync());
            Assert.NotSame(before, state.Document);
            Assert.False(state.IsDirty);
        });
    }

    [Fact]
    public void Einstellungen_wirken_sofort()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("einstellungen");
                var page = (SettingsPage)window.PageFor("einstellungen");
                Assert.True(page.ShowGridToggle.IsChecked);

                page.ShowGridToggle.IsChecked = false;
                page.ShowGridToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(state.Settings.ShowGrid);

                page.SnapToggle.IsChecked = false;
                page.SnapToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(state.Settings.SnapToGrid);

                page.OpenLastToggle.IsChecked = true;
                page.OpenLastToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(state.Settings.OpenLastOnStart);

                page.GridBox.Value = 2.5m;
                Assert.Equal(2.5, state.Settings.GridMm);

                page.UnitBox.SelectedIndex = 1;
                Assert.Equal(MeasureUnit.Inch, state.Settings.Unit);

                page.LanguageBox.SelectedItem = page.LanguageBox.Items.OfType<LanguageChoice>().Single(c => c.Code == "fr");
                Assert.Equal("fr", state.Settings.Language);

                Assert.Equal("Demo: Änderungen gelten nur bis zum Beenden und werden nicht gespeichert.", page.StoreText.Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Meldung_erscheint_unten_und_laesst_sich_schliessen()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.False(window.InfoBar.IsVisible);
                state.Report(NoticeKind.Warning, "Achtung, Test.");
                Assert.True(window.InfoBar.IsVisible);
                Assert.Equal("Achtung, Test.", window.InfoText.Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Info_zeigt_Version_und_Lizenztexte_sind_eingebettet()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var page = new InfoPage(state);
            Assert.StartsWith("Version " + AppInfo.Version, page.VersionText.Text);
        });
        Assert.Contains("THIRD-PARTY NOTICES", Plakette.Services.ThirdPartyNotices.Text());
        Assert.Contains("MIT License", Plakette.Services.ThirdPartyNotices.Text(Plakette.Services.ThirdPartyNotices.LicenseFileName));
        Assert.Contains("ICT Baden GmbH", Plakette.Services.ThirdPartyNotices.Text(Plakette.Services.ThirdPartyNotices.LicenseFileName));
    }

    [Fact]
    public void Demo_Etikett_ist_gueltig_und_im_Rundlauf_stabil()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var json = LabelFile.Serialize(state.Document);
            Assert.Equal(json, LabelFile.Serialize(LabelFile.Deserialize(json)));
            Assert.Equal(10, state.Document.Items.Count);
            Assert.Equal(3, state.Document.Variables.Count);
            var printer = Assert.Single(state.Settings.Printers);
            Assert.Equal(Core.Printing.PrinterKind.File, printer.Kind);
            Assert.True(Directory.Exists(Path.GetDirectoryName(printer.Address)));
        });
    }
}
