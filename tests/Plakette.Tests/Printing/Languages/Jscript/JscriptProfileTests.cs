// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Printing.Languages.Jscript;

/// <summary>
/// Spezifikation 0.3 §7 C2 Abnahme 1 und 5: cab JScript im Katalog und in jeder Auswahl, die vier Profile mit Hinweis und
/// Quelle, Treibererkennung (ganze Wörter) und – ohne Bildschirm – Auswahl auf der Druckerkarte und im Designer.
/// </summary>
public sealed class JscriptProfileTests
{
    [Fact]
    public void Sprache_ist_gedruckt_und_in_jeder_Auswahl()
    {
        var info = PrinterLanguageCatalog.Find(PrinterLanguage.Jscript)!;
        Assert.True(info.Implemented);
        Assert.Contains(PrinterLanguage.Jscript, PrinterLanguages.All);
        Assert.Equal("cab JScript", PrinterLanguages.DisplayName(PrinterLanguage.Jscript));
        Assert.Equal(".jscript", PrinterLanguages.Extension(PrinterLanguage.Jscript));
        Assert.True(PrinterLanguages.IsRaw(PrinterLanguage.Jscript));
        Assert.Equal(3, info.MinFormatVersion);
        Assert.Equal("jscript-4in", info.DefaultProfileId);
        // §4.6: Punktraster dpi/25,4
        Assert.Equal(300 / 25.4, info.DotsPerMm(300), 10);
        // §4.3: keine unbegrenzte Menge, keine komprimierte Grafik, keine Druckerzähler, kein RFID; Statusabfrage ja
        Assert.Equal(new LanguageCapabilities(Query: true, UnlimitedPrint: false, CompressedGraphics: false, PrinterCounters: false, Rfid: false,
            Duplex: false, FullColor: false, RotationStep: 90), info.Capabilities);
        Assert.Equal(["printMode", "cutter"], info.Support.Setup);
        Assert.IsType<JscriptWriter>(PrinterLanguages.CreateWriter(LanguageCases.Get("jscript", "dpi300").Document, PrinterLanguage.Jscript));
        // Reihenfolge der Auswahl: nach SBPL, vor Raster
        var all = PrinterLanguages.All.ToList();
        Assert.Equal(all.IndexOf(PrinterLanguage.Sbpl) + 1, all.IndexOf(PrinterLanguage.Jscript));
        Assert.True(all.IndexOf(PrinterLanguage.Jscript) < all.IndexOf(PrinterLanguage.Raster));
    }

    [Fact]
    public void Vier_Profile_mit_festen_Kennungen_Hinweis_und_Quelle()
    {
        var profiles = PrinterProfiles.All.Where(p => p.Language == PrinterLanguage.Jscript).ToList();
        Assert.Equal(["jscript-4in", "jscript-2in", "jscript-6in", "jscript-8in"], profiles.Select(p => p.Id));
        foreach (var profile in profiles)
        {
            Assert.NotEqual(profile.Id, profile.DisplayName);
            Assert.Contains("JScript", profile.DisplayName, StringComparison.Ordinal);
            var notes = Assert.IsType<ProfileNotes>(profile.Notes);
            Assert.True(notes.NotCheckedOnHardware);
            // Hinweis samt der von Plakette gewählten Blockgröße (keine Angabe des Druckers, §7 C2 Menge)
            string hint = notes.Hint!();
            Assert.StartsWith(JscriptStrings.Jscript_Profile_Hint, hint, StringComparison.Ordinal);
            Assert.EndsWith(string.Format(CultureInfo.CurrentCulture, JscriptStrings.Jscript_Profile_BlockSize, 9_999.ToString("N0", CultureInfo.CurrentCulture)), hint, StringComparison.Ordinal);
            Assert.Contains("JScript Programming Manual", notes.Source, StringComparison.Ordinal);
            Assert.Empty(notes.OmittedSettings);
            Assert.True(profile.Query);
            Assert.False(profile.UnlimitedPrint);
            Assert.False(profile.CompressedGraphics);
            Assert.False(profile.Rfid);
            Assert.False(profile.PrinterCounters);
            Assert.Empty(profile.Fonts);
            Assert.All(profile.Resolutions, dpi => Assert.Contains(dpi, Units.SupportedDpi));
        }
        Assert.Equal([203, 300, 600], profiles[0].Resolutions);
        Assert.Equal([300, 600], profiles[1].Resolutions);
        Assert.Equal([203, 300], profiles[2].Resolutions);
        Assert.Equal([300], profiles[3].Resolutions);
        Assert.Equal([104.0, 54.1, 162.6, 216.0], profiles.Select(p => p.MaxPrintWidthMm!.Value));
        Assert.All(profiles, p => Assert.Equal((1000.0, 9_999L), (p.MaxLabelLengthMm, p.MaxQuantity)));
        // die Menge je Befehl ist die gewählte Blockgröße des Erzeugers, keine zweite Zahl
        Assert.All(profiles, p => Assert.Equal(JscriptWriter.MaxCopies, p.MaxQuantity));

        // Standardprofil ohne passende Kennung
        var printer = new PrinterDefinition("c", "cab", PrinterKind.Network, "127.0.0.1") { Language = PrinterLanguage.Jscript };
        Assert.Equal("jscript-4in", PrinterProfiles.For(printer).Id);
        Assert.Equal("jscript-4in", PrinterProfiles.For(printer with { ProfileId = "zpl-4in" }).Id);
        Assert.Equal("jscript-8in", PrinterProfiles.For(printer with { ProfileId = "jscript-8in" }).Id);
    }

    [Theory]
    [InlineData("cab SQUIX 4.3/300 MT")]
    [InlineData("cab SQUIX 4.3/300 …")]
    [InlineData("CAB Drucker")]
    [InlineData("SQUIX 6.3/300")]
    [InlineData("MACH 4S/300")]
    [InlineData("MACH 4.3S/300")]
    [InlineData("EOS2/300")]
    [InlineData("EOS 5")]
    [InlineData("HERMES Q4/600")]
    [InlineData("Hermes+4/300")]
    [InlineData("AXON 1")]
    public void Treibername_schlaegt_JScript_vor(string driver) => Assert.Equal(PrinterLanguage.Jscript, PrinterProfiles.SuggestLanguage(driver));

    [Theory]
    [InlineData("Scab Printer")]
    [InlineData("vocabulary printer")]
    [InlineData("Cabinet label printer")]
    [InlineData("Taxicab 3000")]
    [InlineData("Zebra ZT410 (ZPL)")]
    [InlineData("Peos 200")]
    public void Andere_Namen_sind_nicht_JScript(string driver) => Assert.NotEqual(PrinterLanguage.Jscript, PrinterProfiles.SuggestLanguage(driver));

    [Fact]
    public void Druckerkarte_bietet_cab_JScript_mit_Profil_und_Hinweis()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [new PrinterDefinition("n", "Lager", PrinterKind.Network, "127.0.0.1:9")], DefaultPrinterId = null });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                Dispatcher.UIThread.RunJobs();
                var card = Assert.Single(page.Cards);
                card.LanguageBox.SelectedItem = card.LanguageBox.Items.OfType<ComboBoxItem>().Single(i => (PrinterLanguage)i.Tag! == PrinterLanguage.Jscript);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(PrinterLanguage.Jscript, state.Settings.Printers[0].Language);
                card = Assert.Single(page.Cards);
                Assert.Equal("jscript-4in", (string)((ComboBoxItem)card.ProfileBox.SelectedItem!).Tag!);
                var profiles = card.ProfileBox.Items.OfType<ComboBoxItem>().Select(i => (string)i.Tag!).ToList();
                Assert.Equal(["jscript-4in", "jscript-2in", "jscript-6in", "jscript-8in"], profiles);
                // Spezifikation 0.3 §7 C16c: kein Hinweis „nicht an echten Druckern geprüft“ in der App (nur in der Doku)
                Assert.DoesNotContain("echten Druckern", card.NotesText.Text, StringComparison.Ordinal);
                Assert.Contains(PrinterProfiles.JscriptHint(), card.NotesText.Text, StringComparison.Ordinal);
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Profilnamen_passen_in_jeder_Sprache_ungekuerzt_in_die_Auswahl()
    {
        string[] keys = [nameof(JscriptStrings.Jscript_Profile_4in), nameof(JscriptStrings.Jscript_Profile_2in),
            nameof(JscriptStrings.Jscript_Profile_6in), nameof(JscriptStrings.Jscript_Profile_8in)];
        string[] cultures = ["en", "de", "es", "fr", "zh-Hans"];
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with
            {
                Printers = [new PrinterDefinition("n", "Lager", PrinterKind.Network, "127.0.0.1:9") { Language = PrinterLanguage.Jscript }],
                DefaultPrinterId = null,
            });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                Dispatcher.UIThread.RunJobs();
                var box = Assert.Single(page.Cards).ProfileBox;
                box.UpdateLayout();
                // Platz des gewählten Eintrags: erste Spalte der Vorlage ohne den Rand der Anzeige; Schrift wie dort
                var shown = box.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == ((ComboBoxItem)box.SelectedItem!).Content as string);
                var presenter = box.GetVisualDescendants().OfType<ContentControl>().First(c => c.Name == "ContentPresenter");
                var grid = Assert.IsType<Grid>(presenter.GetVisualParent());
                double room = grid.ColumnDefinitions[Grid.GetColumn(presenter)].ActualWidth - presenter.Margin.Left - presenter.Margin.Right;
                Assert.True(room > 100, $"Platz {room}");
                foreach (var culture in cultures)
                    foreach (var key in keys)
                    {
                        string name = JscriptStrings.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))!;
                        var probe = new TextBlock { Text = name, FontSize = shown.FontSize, FontFamily = shown.FontFamily, FontWeight = shown.FontWeight };
                        probe.Measure(Size.Infinity);
                        Assert.True(probe.DesiredSize.Width <= room, $"{culture} {key}: „{name}“ braucht {probe.DesiredSize.Width}, Platz {room}");
                    }
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Designer_bietet_cab_JScript_als_Sprache_des_Etiketts()
    {
        UiSession.Run(() =>
        {
            var state = AppState.OpenDemo(strict: false);
            state.ReplaceDocument(new LabelDocument(), edited: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var page = (DesignerPage)window.PageFor("designer");
                page.Properties.Rebuild();
                var language = page.Properties.Field<ChoiceField<PrinterLanguage>>(DeviceStrings.Device_Ui_LabelLanguage)!;
                language.ComboBox.SelectedIndex = PrinterLanguages.All.ToList().IndexOf(PrinterLanguage.Jscript);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(PrinterLanguage.Jscript, state.Document.Setup.Printer!.Language);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }
}
