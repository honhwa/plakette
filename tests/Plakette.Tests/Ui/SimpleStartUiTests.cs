// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Devices;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Demo;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.PrinterUx;

namespace Plakette.Tests.Ui;

/// <summary>
/// Die Seite Start der einfachen Ansicht ohne Bildschirm (Avalonia.Headless): wenige große Schritte statt der Druckerarten
/// („Drucker einrichten“ ohne echten Drucker, „Neues Etikett“ mit einem Klick in der geladenen Rolle bzw. mit kleiner
/// Formatauswahl, Öffnen, höchstens fünf zuletzt verwendete Dateien), der Weg zur vollständigen Auswahl, das Umschalten zur
/// Laufzeit und die unveränderte Seite der vollständigen Ansicht. Nie ein echter Drucker: nur Dateidrucker und Einträge.
/// </summary>
public sealed class SimpleStartUiTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Click(ToggleButton button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void SetMode(AppState state, ViewMode mode)
    {
        state.UpdateSettings(s => s with { ViewMode = mode });
        Dispatcher.UIThread.RunJobs();
    }

    private static void WithStart(Action<AppState, MainWindow, StartPage> test, double width = 1400, double height = 900)
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state) { Width = width, Height = height };
            window.Show();
            try
            {
                window.ShowPage("start");
                Dispatcher.UIThread.RunJobs();
                test(state, window, (StartPage)window.PageFor("start"));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    private static Button OpenButton(StartPage page) =>
        page.GetLogicalDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == PageStrings.Page_Start_Open);

    private static string[] RecentPaths(int count) => [.. Enumerable.Range(1, count).Select(i => Path.Combine(Path.GetTempPath(), $"zuletzt-{i}.plakette"))];

    [Fact]
    public void Einfache_Startseite_zeigt_wenige_Schritte_ohne_Druckerarten()
    {
        WithStart((state, window, page) =>
        {
            state.UpdateSettings(s => s with { RecentFiles = RecentPaths(7) });
            SetMode(state, ViewMode.Simple);

            // Keine Galerie „Für welchen Drucker?“, keine Vorlagen, kein Assistent, kein Import, keine Bibliothek, keine Beispiele
            Assert.False(page.FullNewPanel.IsEffectivelyVisible);
            Assert.All(page.Chooser.TypeTiles.Values, tile => Assert.False(tile.IsEffectivelyVisible));
            Assert.False(page.WizardButton.IsEffectivelyVisible);
            Assert.False(page.TemplatePanel.IsEffectivelyVisible);
            Assert.False(page.ImportHost.IsVisible);
            Assert.False(page.LibraryHost.IsVisible);
            Assert.False(page.ExtrasHost.IsVisible);

            // Der Demo-Drucker schreibt in eine Datei: „Drucker einrichten“ steht oben und führt zur Seite Drucker
            var simple = page.Simple;
            Assert.True(simple.SetupCard.IsEffectivelyVisible);
            Assert.Equal(DemoData.PrinterId, simple.Printer?.Id);
            Assert.True(simple.CreateButton.IsEffectivelyVisible);
            Assert.True(simple.OtherLink.IsEffectivelyVisible);
            Assert.True(OpenButton(page).IsEffectivelyVisible);
            // PDF oder Bild importieren (w13-pdf-import) direkt unter „Öffnen“
            Assert.True(page.PictureImportCard.IsEffectivelyVisible);
            // Zuletzt verwendet: höchstens fünf
            Assert.Equal(StartPage.SimpleRecentCount, page.RecentPanel.Children.Count);
            Assert.True(page.RecentPanel.IsEffectivelyVisible);

            Click(simple.SetupButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("drucker", window.CurrentSlug);
        });
    }

    [Fact]
    public void Volle_Startseite_bleibt_und_Umschalten_wirkt_sofort()
    {
        WithStart((state, _, page) =>
        {
            state.UpdateSettings(s => s with { RecentFiles = RecentPaths(7) });
            Dispatcher.UIThread.RunJobs();

            void AssertFull()
            {
                Assert.True(page.FullNewPanel.IsEffectivelyVisible);
                Assert.Equal(ChooserStep.Printer, page.Chooser.Step);
                Assert.All(page.Chooser.TypeTiles.Values, tile => Assert.True(tile.IsEffectivelyVisible));
                Assert.True(page.ImportHost.IsVisible && page.LibraryHost.IsVisible && page.ExtrasHost.IsVisible);
                foreach (var host in new Control[] { page.SimpleSetupHost, page.SimpleNewHost, page.SimpleBackHost })
                    Assert.False(host.IsVisible);
                Assert.Equal(7, page.RecentPanel.Children.Count);
                Assert.True(OpenButton(page).IsEffectivelyVisible);
            }

            AssertFull();
            SetMode(state, ViewMode.Simple);
            Assert.False(page.FullNewPanel.IsEffectivelyVisible);
            Assert.True(page.Simple.NewCard.IsEffectivelyVisible);
            Assert.Equal(StartPage.SimpleRecentCount, page.RecentPanel.Children.Count);
            SetMode(state, ViewMode.Full);
            AssertFull();
        });
    }

    [Fact]
    public void Geladene_Rolle_legt_das_Etikett_mit_einem_Klick_an()
    {
        WithStart((state, window, page) =>
        {
            // Netzwerkdrucker mit gemerkter Rolle 100 × 50 mm (nur ein Eintrag, es wird nichts gesendet)
            state.UpdateSettings(s => DemoData.ScreenshotPrinters(s) with { NewLabelPrinterId = "demo-net" });
            SetMode(state, ViewMode.Simple);
            var simple = page.Simple;

            Assert.False(simple.SetupCard.IsVisible);
            Assert.Equal("demo-net", simple.Printer?.Id);
            Assert.True(simple.FromLoadedMedia);
            Assert.Empty(simple.FormatChips);
            Assert.Equal(100, simple.Format!.WidthMm, 2);
            Assert.Equal(50, simple.Format.HeightMm, 2);
            Assert.Contains("100 × 50", simple.FormatText, StringComparison.Ordinal);

            Click(simple.CreateButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("designer", window.CurrentSlug);
            var setup = state.Document.Setup;
            Assert.Equal(100, setup.WidthMm, 2);
            Assert.Equal(50, setup.HeightMm, 2);
            Assert.Equal(300, setup.Dpi);
            Assert.Equal("demo-net", setup.Printer?.PrinterId);
        });
    }

    [Fact]
    public void Ohne_Rolle_kleine_Formatauswahl_nur_fuer_diesen_Drucker()
    {
        WithStart((state, window, page) =>
        {
            var tape = new PrinterDefinition("pt", "P-touch", PrinterKind.File, Path.Combine(Path.GetTempPath(), "pt.bin"), 180) { Language = PrinterLanguage.BrotherPt };
            state.UpdateSettings(s => s with { Printers = [.. s.Printers, tape], NewLabelPrinterId = "pt" });
            SetMode(state, ViewMode.Simple);
            var simple = page.Simple;

            Assert.Equal("brother-pt", simple.Family?.Id);
            Assert.False(simple.FromLoadedMedia);
            Assert.InRange(simple.FormatChips.Count, 1, SimpleStart.MaxFormatChips);
            Assert.All(simple.FormatChips.Keys, key => Assert.StartsWith("tape-", key, StringComparison.Ordinal));
            Assert.True(simple.FormatChips["tape-12"].IsChecked);
            Click(simple.FormatChips["tape-24"]);
            Assert.True(simple.FormatChips["tape-24"].IsChecked);
            Assert.False(simple.FormatChips["tape-12"].IsChecked);

            Click(simple.CreateButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("designer", window.CurrentSlug);
            Assert.Equal(24, state.Document.Setup.HeightMm, 2);
            // Gebunden an den Drucker (dessen Sprache gilt beim Drucken), wie in der vollständigen Auswahl
            Assert.Equal("pt", state.Document.Setup.Printer?.PrinterId);

            // Mit gemerktem 18-mm-Band ist das Band vorgewählt, ohne Auswahl
            state.UpdateSettings(s => s with { Printers = [.. s.Printers.Select(p => p.Id == "pt" ? p with { LoadedMedia = new LoadedMedia { WidthMm = 18 } } : p)] });
            window.ShowPage("start");
            Dispatcher.UIThread.RunJobs();
            Assert.True(simple.FromLoadedMedia);
            Assert.Equal("tape-18", simple.Format?.Key);
            Assert.Empty(simple.FormatChips);
        });
    }

    [Fact]
    public void Anderer_Drucker_oder_Format_zeigt_die_volle_Auswahl_und_zurueck()
    {
        WithStart((state, _, page) =>
        {
            SetMode(state, ViewMode.Simple);
            Click(page.Simple.OtherLink);
            Dispatcher.UIThread.RunJobs();

            Assert.True(page.FullNewPanel.IsEffectivelyVisible);
            Assert.False(page.SimpleNewHost.IsVisible);
            Assert.True(page.SimpleBackLink.IsEffectivelyVisible);
            Assert.Equal(ChooserStep.Format, page.Chooser.Step);
            Assert.Equal(DemoData.PrinterId, page.Chooser.Printer?.Id);
            Click(page.Chooser.BackButton);
            Assert.Equal(ChooserStep.Printer, page.Chooser.Step);
            Assert.True(page.Chooser.TypeTiles[DeviceType.TapeLabeler].IsEffectivelyVisible);

            Click(page.SimpleBackLink);
            Dispatcher.UIThread.RunJobs();
            Assert.False(page.FullNewPanel.IsEffectivelyVisible);
            Assert.True(page.Simple.NewCard.IsEffectivelyVisible);
            Assert.False(page.SimpleBackHost.IsVisible);

            // Aufgeklappt umgeschaltet: die volle Ansicht ist die gewohnte, zurück wieder die einfache Auswahl
            Click(page.Simple.OtherLink);
            SetMode(state, ViewMode.Full);
            Assert.True(page.FullNewPanel.IsEffectivelyVisible);
            Assert.Equal(ChooserStep.Printer, page.Chooser.Step);
            Assert.False(page.SimpleBackHost.IsVisible);
            SetMode(state, ViewMode.Simple);
            Assert.False(page.FullNewPanel.IsEffectivelyVisible);
            Assert.True(page.Simple.NewCard.IsEffectivelyVisible);
        });
    }

    [Fact]
    public void Ohne_Drucker_ein_allgemeines_Etikett_in_der_zuletzt_angelegten_Groesse()
    {
        WithStart((state, window, page) =>
        {
            state.UpdateSettings(s => s with { Printers = [], DefaultPrinterId = null, NewLabelWidthMm = 57, NewLabelHeightMm = 32 });
            SetMode(state, ViewMode.Simple);
            var simple = page.Simple;
            Assert.True(simple.SetupCard.IsEffectivelyVisible);
            Assert.Null(simple.Printer);
            Assert.Empty(simple.FormatChips);
            Assert.Contains("57 × 32", simple.FormatText, StringComparison.Ordinal);

            Click(simple.CreateButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("designer", window.CurrentSlug);
            Assert.Equal(57, state.Document.Setup.WidthMm, 2);
            Assert.Equal(32, state.Document.Setup.HeightMm, 2);
        });
    }

    [Fact]
    public void Schmales_Fenster_zeigt_die_einfache_Startseite_ganz()
    {
        WithStart((state, window, page) =>
        {
            SetMode(state, ViewMode.Simple);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            foreach (var control in new Control[] { page.Simple.SetupButton, page.Simple.CreateButton, page.Simple.OtherLink, OpenButton(page) })
            {
                Assert.True(control.IsEffectivelyVisible);
                var at = control.TranslatePoint(default, window);
                Assert.NotNull(at);
                Assert.True(at.Value.X >= 0 && at.Value.X + control.Bounds.Width <= window.Bounds.Width + 0.5,
                    $"{AutomationProperties.GetName(control)} ragt aus dem Fenster ({at.Value.X} + {control.Bounds.Width} > {window.Bounds.Width})");
            }
        }, width: 640, height: 480);
    }

    [Fact]
    public void Begruessung_ist_in_der_einfachen_Ansicht_kurz()
    {
        WithStart((state, _, page) =>
        {
            state.UpdateSettings(s => s with { FirstRunDone = false });
            Dispatcher.UIThread.RunJobs();
            TextBlock Body() => page.WelcomeHost.GetLogicalDescendants().OfType<TextBlock>()
                .Single(t => t.Text == OptionsStrings.Options_Start_WelcomeText || t.Text == OptionsStrings.Options_Start_WelcomeTextSimple);

            Assert.Equal(OptionsStrings.Options_Start_WelcomeText, Body().Text);
            SetMode(state, ViewMode.Simple);
            Assert.True(page.WelcomeHost.IsEffectivelyVisible);
            Assert.Equal(OptionsStrings.Options_Start_WelcomeTextSimple, Body().Text);
            SetMode(state, ViewMode.Full);
            Assert.Equal(OptionsStrings.Options_Start_WelcomeText, Body().Text);
        });
    }

    // ================= Format der geladenen Rolle =================

    [Fact]
    public void Einfache_und_volle_Auswahl_waehlen_dasselbe_Format_der_geladenen_Rolle()
    {
        WithStart((state, window, page) =>
        {
            // Eigene Maße ohne Katalogeintrag (Schwarzmarke 73 × 41 mm) und Brother QL mit 62-mm-Endlosband; nur Dateidrucker
            var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, Path.Combine(Path.GetTempPath(), "zpl.zpl"), 203)
            {
                Language = PrinterLanguage.Zpl,
                LoadedMedia = new LoadedMedia { WidthMm = 73, LengthMm = 41, Media = MediaType.BlackMark },
            };
            var ql = new PrinterDefinition("ql", "QL", PrinterKind.File, Path.Combine(Path.GetTempPath(), "ql.bin"), 300)
            {
                Language = PrinterLanguage.BrotherQl,
                LoadedMedia = new LoadedMedia { WidthMm = 62, Media = MediaType.Continuous },
            };
            state.UpdateSettings(s => s with { Printers = [.. s.Printers, zpl, ql] });
            SetMode(state, ViewMode.Simple);

            foreach (var (id, key) in new[] { ("zpl", LoadedFormats.LoadedKey), ("ql", "ql-62") })
            {
                state.UpdateSettings(s => s with { NewLabelPrinterId = id });
                Dispatcher.UIThread.RunJobs();
                var simple = page.Simple;
                var printer = state.Settings.Printers.Single(p => p.Id == id);
                Assert.Equal(id, simple.Printer?.Id);
                Assert.True(simple.FromLoadedMedia);
                // Eine Logik: die einfache Ansicht nimmt die Vorwahl je Drucker (AppState.LoadedFormat)
                Assert.Equal(key, simple.Format?.Key);
                Assert.Equal(state.LoadedFormat(printer), simple.Format);

                // „Anderer Drucker oder anderes Format“: die volle Auswahl hat dasselbe Format oben als „Eingelegt“ gewählt
                Click(simple.OtherLink);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(key, page.Chooser.LoadedFormat?.Key);
                Assert.Equal(key, page.Chooser.Format?.Key);
                var full = page.Chooser.BuildProperties().Setup;
                Click(page.SimpleBackLink);
                Dispatcher.UIThread.RunJobs();

                // Ein Klick legt dasselbe Etikett an wie „Etikett anlegen“ der vollen Auswahl
                Click(simple.CreateButton);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("designer", window.CurrentSlug);
                var setup = state.Document.Setup;
                Assert.Equal((full.WidthMm, full.HeightMm, full.Dpi, full.Media), (setup.WidthMm, setup.HeightMm, setup.Dpi, setup.Media));
                Assert.Equal(id, setup.Printer?.PrinterId);
                window.ShowPage("start");
                Dispatcher.UIThread.RunJobs();
            }
        });
    }
}
