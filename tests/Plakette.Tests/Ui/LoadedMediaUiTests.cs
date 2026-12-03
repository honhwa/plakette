// SPDX-License-Identifier: MIT
using Avalonia.Threading;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.UI;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Einrichtung durch die KI auf der Druckerkarte (ohne Bildschirm): „Geladene Rolle“ zeigt den gemerkten Stand, „Ändern“
/// öffnet die Eingabe vorbelegt, „Übernehmen“ speichert, ungültige Maße werden gemeldet, „Entfernen“ löscht. Nur ein
/// Datei-Drucker im Temp-Ordner, nie ein echtes Gerät.
/// </summary>
public sealed class LoadedMediaUiTests
{
    private static void WithPage(PrinterDefinition printer, Func<AppState, PrintersPage, Task> test)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = null });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                Dispatcher.UIThread.RunJobs();
                await test(state, page);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    private static PrinterDefinition FilePrinter(LoadedMedia? media = null) =>
        new("datei", "Datei", PrinterKind.File, Path.Combine(Path.GetTempPath(), "plakette-test-nie.zpl")) { LoadedMedia = media };

    [Fact]
    public void Rolle_eintragen_aendern_und_entfernen()
    {
        WithPage(FilePrinter(), (state, page) =>
        {
            var card = Assert.Single(page.Cards);
            Assert.Equal(DeviceStrings.Device_Media_None, card.LoadedMediaText.Text);
            Assert.False(card.LoadedMediaEditor.IsVisible);

            card.OpenMediaEditor(true);
            Assert.True(card.LoadedMediaEditor.IsVisible);
            var (width, length, kind, method, name) = card.LoadedMediaFields;
            width.Value = 100;
            length.Value = 50;
            kind.SelectedItem = kind.Items.OfType<Avalonia.Controls.ComboBoxItem>().Single(i => Equals(i.Tag, MediaType.Gap));
            method.SelectedItem = method.Items.OfType<Avalonia.Controls.ComboBoxItem>().Single(i => Equals(i.Tag, PrintMethod.ThermalTransfer));
            name.Text = "  Versand  ";
            card.ApplyMedia();
            Dispatcher.UIThread.RunJobs();

            var stored = state.Settings.Printers.Single().LoadedMedia!;
            Assert.Equal(100, stored.WidthMm);
            Assert.Equal(50, stored.LengthMm);
            Assert.Equal(MediaType.Gap, stored.Media);
            Assert.Equal(PrintMethod.ThermalTransfer, stored.Method);
            Assert.Equal("Versand", stored.Name);
            Assert.False(card.LoadedMediaEditor.IsVisible);
            card = Assert.Single(page.Cards);
            Assert.Equal(stored.Describe(), card.LoadedMediaText.Text);

            // Endlos: Länge gesperrt und nicht gespeichert
            card.OpenMediaEditor(true);
            Assert.Equal(100m, card.LoadedMediaFields.Width.Value);
            kind.SelectedItem = kind.Items.OfType<Avalonia.Controls.ComboBoxItem>().Single(i => Equals(i.Tag, MediaType.Continuous));
            Assert.False(card.LoadedMediaFields.Length.IsEnabled);
            card.ApplyMedia();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(state.Settings.Printers.Single().LoadedMedia!.LengthMm);

            // Leere Eingabe = entfernen
            card.OpenMediaEditor(true);
            width.Value = null;
            kind.SelectedIndex = 0;
            method.SelectedIndex = 0;
            name.Text = "";
            card.ApplyMedia();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(state.Settings.Printers.Single().LoadedMedia);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Vom_Drucker_gemeldete_Rolle_wird_so_gekennzeichnet()
    {
        var media = new LoadedMedia { WidthMm = 24, Media = MediaType.Continuous, Source = LoadedMediaSource.Printer };
        WithPage(FilePrinter(media), (state, page) =>
        {
            var card = Assert.Single(page.Cards);
            Assert.Contains(DeviceStrings.Device_Media_FromPrinter, card.LoadedMediaText.Text, StringComparison.Ordinal);
            Assert.Contains("24", card.LoadedMediaText.Text, StringComparison.Ordinal);
            return Task.CompletedTask;
        });
    }
}
