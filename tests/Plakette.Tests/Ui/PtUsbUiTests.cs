// SPDX-License-Identifier: MIT
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Spezifikation 0.3 §7 C17 auf der Druckerkarte (ohne Bildschirm): Schalter „Direkt über USB senden“ (Standard an, aus wird
/// gespeichert), „Drucker abfragen“ über USB mit Band und Farben, Band des Testetiketts aus der Antwort, Testetikett direkt
/// an das Gerät. Alles mit dem Test-Doppel <see cref="FakeUsbPrinter"/>.
/// </summary>
public sealed class PtUsbUiTests
{
    private static PrinterDefinition Queue() =>
        new("pt", "Brother PT-P710BT", PrinterKind.System, "Brother PT-P710BT") { Language = PrinterLanguage.BrotherPt, ProfileId = "brother-pt-p710bt", Dpi = 300 };

    private static void WithPage(FakeUsbPlatform platform, IReadOnlyList<PrinterDefinition> printers,
        Func<AppState, PrintersPage, List<(NoticeKind Kind, string Text)>, Task> test)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.Platform = () => platform;
            state.UpdateSettings(s => s with { Printers = printers, DefaultPrinterId = null });
            var notices = new List<(NoticeKind, string)>();
            state.Notice += (kind, text) => notices.Add((kind, text));
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                page.Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));
                Dispatcher.UIThread.RunJobs();
                await test(state, page, notices);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Abfrage_ueber_USB_belegt_das_Band_vor_und_das_Testetikett_geht_direkt()
    {
        var platform = new FakeUsbPlatform();
        platform.Printer.WidthMm = 24;
        WithPage(platform, [Queue()], async (state, page, notices) =>
        {
            var card = Assert.Single(page.Cards);
            Assert.True(card.DirectUsbBox.IsVisible);
            Assert.True(card.DirectUsbBox.IsChecked);
            Assert.True(card.QueryButton.IsVisible);
            Assert.Equal(12, card.TestTapeMm);

            await page.QueryAsync(card);
            Assert.Contains("Direkt über USB (USB001, PT-P710BT)", card.ReportText.Text, StringComparison.Ordinal);
            Assert.Contains("24-mm-Band, laminiert; Bandfarbe weiß, Schriftfarbe schwarz", card.ReportText.Text, StringComparison.Ordinal);
            Assert.Equal(24, card.TestTapeMm);
            Assert.Equal(0, platform.Printer.Pages);

            await page.PrintTestAsync("pt");
            Assert.Equal(NoticeKind.Success, notices[^1].Kind);
            Assert.Equal(1, platform.Printer.Pages);
            Assert.Equal(0, platform.RawCalls);
            Assert.Equal(2, platform.Printer.Requests);
        });
    }

    [Fact]
    public void Schalter_aus_wird_gespeichert_und_druckt_ueber_die_Warteschlange()
    {
        var platform = new FakeUsbPlatform();
        WithPage(platform, [Queue()], async (state, page, notices) =>
        {
            var card = Assert.Single(page.Cards);
            card.DirectUsbBox.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(Assert.Single(state.Settings.Printers).DirectUsb);
            card = Assert.Single(page.Cards);
            Assert.False(card.DirectUsbBox.IsChecked);
            // Ohne direkten Weg gibt es für P-touch keine Abfrage (die Warteschlange liest nichts zurück)
            Assert.False(card.QueryButton.IsVisible);

            await page.PrintTestAsync("pt");
            Assert.Equal(1, platform.RawCalls);
            Assert.Empty(platform.Opened);

            card.DirectUsbBox.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Null(Assert.Single(state.Settings.Printers).DirectUsb);
        });
    }

    [Fact]
    public void Andere_Drucker_haben_keinen_Schalter()
    {
        var platform = new FakeUsbPlatform();
        WithPage(platform, [new PrinterDefinition("z", "Zebra", PrinterKind.System, "Zebra"), new PrinterDefinition("n", "Netz", PrinterKind.Network, "127.0.0.1:9")],
            (state, page, notices) =>
            {
                Assert.All(page.Cards, c => Assert.False(c.DirectUsbBox.IsVisible));
                return Task.CompletedTask;
            });
    }

    [Fact]
    public void Fehler_der_Abfrage_steht_auf_der_Karte()
    {
        var platform = new FakeUsbPlatform();
        platform.Devices.Clear();
        WithPage(platform, [Queue()], async (state, page, notices) =>
        {
            var card = Assert.Single(page.Cards);
            await page.QueryAsync(card);
            Assert.Contains("wurde am USB-Anschluss USB001 nicht gefunden", card.ReportText.Text, StringComparison.Ordinal);
            Assert.Equal(12, card.TestTapeMm);
        });
    }
}
