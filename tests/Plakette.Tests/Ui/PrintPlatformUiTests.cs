// SPDX-License-Identifier: MIT
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Seite Drucken nach der Gesamtprüfung: System-Warteschlangen über den Einhängepunkt
/// <see cref="AppState.Platform"/> (nie ein echter Drucker), Fehler eines Laufs nur zum selben Etikett, Schließen des
/// Fensters während eines Auftrags.
/// </summary>
public sealed class PrintPlatformUiTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 10, 15, 0, TimeSpan.FromHours(1));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Einfaches Etikett mit einem festen Text.</summary>
    private static LabelDocument TextLabel()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        doc.Items.Add(new TextItem { Name = "Zeile", Content = "Hallo Warteschlange", X = 2, Y = 2 });
        return doc;
    }

    /// <summary>Etikett 1 ist ein gültiger EAN-8-Inhalt (7 Ziffern), bei Etikett 2 stimmt die Prüfziffer nicht.</summary>
    private static LabelDocument SecondLabelFails()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 60, HeightMm = 30 } };
        doc.Variables.Add(new CounterVariable { Name = "Nr", Start = 1234567, Step = 9000000 });
        doc.Items.Add(new BarcodeItem { Name = "Code", Symbology = Symbology.Ean8, Content = "{Nr}", X = 2, Y = 2 });
        return doc;
    }

    /// <summary>
    /// Hauptfenster mit <paramref name="document"/>, einem Drucker <paramref name="printer"/> als Standard und der
    /// Test-Plattform <paramref name="platform"/>; zeigt die Seite Drucken. Meldungen werden gesammelt.
    /// </summary>
    private static void WithPrintPage(LabelDocument document, PrinterDefinition printer, PrintersUiTests.FakePlatform platform,
        Func<AppState, MainWindow, PrintPage, List<(NoticeKind Kind, string Text)>, Task> test)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.Platform = () => platform;
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = printer.Id });
            state.ReplaceDocument(document, edited: false);
            var notices = new List<(NoticeKind, string)>();
            state.Notice += (kind, text) => notices.Add((kind, text));
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                await test(state, window, page, notices);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    /// <summary>Lässt den UI-Thread laufen, bis <paramref name="done"/> gilt (höchstens etwa 5 s).</summary>
    private static async Task WaitUntil(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Assert.True(done(), "Bedingung nicht erreicht");
    }

    // ---------- System-Warteschlange über AppState.Platform ----------

    [Fact]
    public void Drucken_an_einen_System_Drucker_geht_ueber_die_Plattform_des_Zustands()
    {
        var platform = new PrintersUiTests.FakePlatform();
        var doc = TextLabel();
        var printer = new PrinterDefinition("sys", "Etiketten", PrinterKind.System, "Test-Warteschlange", 203);
        WithPrintPage(doc, printer, platform, async (state, window, page, notices) =>
        {
            Assert.Equal("Etiketten", page.SelectedPrinter?.Name);
            Assert.True(page.PrintButton.IsEnabled);

            Click(page.PrintButton);
            await page.Running;

            Assert.Equal("Test-Warteschlange", platform.Provider.Queue);
            var expected = ZplWriter.WriteJob(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now));
            Assert.Equal(expected, Encoding.UTF8.GetString(platform.Provider.Data!));
            Assert.Contains(notices, n => n.Kind == NoticeKind.Success);
        });
    }

    [Fact]
    public void Im_strikten_Demo_Modus_druckt_die_Seite_an_eine_Warteschlange_der_Demo_Plattform()
    {
        UiSession.Run(async () =>
        {
            // Ohne eigene Plattform: der strikte Demo-Modus (Screenshots) nimmt die Demo-Warteschlangen, nie das System
            using var state = AppState.OpenDemo(strict: true);
            Assert.Same(Demo.DemoData.ScreenshotPlatform, state.Platform());
            var queue = PrinterStrings.Printers_Demo_QueueShipping;
            Assert.Contains(Demo.DemoData.ScreenshotPlatform.Printers.List(), p => p.Name == queue);
            var printer = new PrinterDefinition("demo-queue", queue, PrinterKind.System, queue, 203);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = printer.Id });
            // Eigener Inhalt: so ist sicher dieser Auftrag gemeint
            var doc = TextLabel();
            ((TextItem)doc.Items[0]).Content = "Demo " + Guid.NewGuid().ToString("N");
            state.ReplaceDocument(doc, edited: false);
            var notices = new List<(NoticeKind Kind, string Text)>();
            state.Notice += (kind, text) => notices.Add((kind, text));
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Equal(printer.Id, page.SelectedPrinter?.Id);
                Assert.True(page.PrintButton.IsEnabled);

                // Über den Standard-Druckdienst der Seite (kein Ersatz in diesem Test)
                Click(page.PrintButton);
                await page.Running;

                var job = Demo.DemoData.LastScreenshotJob;
                Assert.NotNull(job);
                Assert.Equal(queue, job.Queue);
                var expected = ZplWriter.WriteJob(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now));
                Assert.Equal(expected, Encoding.UTF8.GetString(job.Data));
                // Hinter der Demo-Warteschlange steht kein Drucker: die Seite meldet das, statt Erfolg vorzutäuschen
                Assert.Contains(notices, n => n.Kind == NoticeKind.Error && n.Text.Contains(PrinterStrings.Printers_Demo_NoSend, StringComparison.Ordinal));
                Assert.DoesNotContain(notices, n => n.Kind == NoticeKind.Success);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    // ---------- Fehler eines Laufs nur zum selben Etikett ----------

    /// <summary>Druckt über den echten Druckdienst (Datei-Plattform egal) und ändert danach das Etikett – wie ein Benutzer während des Laufs.</summary>
    private sealed class ChangingService(IPrintService inner, Action change) : IPrintService
    {
        public async Task<PrintResult> PrintAsync(PrintJob job, PrinterDefinition printer, CancellationToken ct)
        {
            var result = await inner.PrintAsync(job, printer, ct);
            change();
            return result;
        }
    }

    [Fact]
    public void Fehler_eines_alten_Etiketts_erscheinen_nicht_nach_Neu_waehrend_des_Drucks()
    {
        using var temp = new TempFolder();
        var output = temp.File("drucker.zpl");
        var printer = new PrinterDefinition("datei", "Ablage", PrinterKind.File, output, 203);
        WithPrintPage(SecondLabelFails(), printer, new PrintersUiTests.FakePlatform(), async (state, window, page, notices) =>
        {
            page.QuantityBox.Value = 2;
            Dispatcher.UIThread.RunJobs();
            page.RefreshNow();
            Assert.False(page.HasErrors);
            page.CreatePrintService = clock => new ChangingService(new PrintService(clock), () => state.NewDocument());

            Click(page.PrintButton);
            await page.Running;

            Assert.False(File.Exists(output));
            Assert.Contains(notices, n => n.Kind == NoticeKind.Error && n.Text.StartsWith("Es wurde nichts gedruckt:", StringComparison.Ordinal));
            // Das neue, leere Etikett hat keinen Fehler: keine Liste, Drucken bleibt möglich
            Assert.Empty(page.GeneralErrors);
            Assert.False(page.ErrorCard.IsVisible);
            Assert.False(page.HasErrors);
            Assert.True(page.PrintButton.IsEnabled);
        });
    }

    [Fact]
    public void Fehler_erscheinen_nicht_wenn_dasselbe_Etikett_waehrend_des_Drucks_geaendert_wurde()
    {
        using var temp = new TempFolder();
        var output = temp.File("drucker.zpl");
        var printer = new PrinterDefinition("datei", "Ablage", PrinterKind.File, output, 203);
        WithPrintPage(SecondLabelFails(), printer, new PrintersUiTests.FakePlatform(), async (state, window, page, notices) =>
        {
            page.QuantityBox.Value = 2;
            Dispatcher.UIThread.RunJobs();
            page.RefreshNow();
            var document = state.Document;
            // Dasselbe Dokumentobjekt, aber der Barcode hat jetzt einen festen, gültigen Inhalt
            page.CreatePrintService = clock => new ChangingService(new PrintService(clock), () =>
            {
                ((BarcodeItem)document.Items[0]).Content = "1234567";
                state.MarkEdited();
            });

            Click(page.PrintButton);
            await page.Running;

            Assert.Same(document, state.Document);
            Assert.False(File.Exists(output));
            Assert.Empty(page.GeneralErrors);
            Assert.False(page.HasErrors);
            Assert.True(page.PrintButton.IsEnabled);
        });
    }

    [Fact]
    public void Fehler_desselben_unveraenderten_Etiketts_stehen_weiter_in_der_Liste()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("datei", "Ablage", PrinterKind.File, temp.File("drucker.zpl"), 203);
        WithPrintPage(SecondLabelFails(), printer, new PrintersUiTests.FakePlatform(), async (state, window, page, notices) =>
        {
            page.QuantityBox.Value = 2;
            Dispatcher.UIThread.RunJobs();
            page.RefreshNow();
            // Nur gespeichert (gleicher Inhalt): die Fehler gehören weiter zum Etikett
            page.CreatePrintService = clock => new ChangingService(new PrintService(clock), () => state.MarkEdited());

            Click(page.PrintButton);
            await page.Running;

            var error = Assert.Single(page.GeneralErrors);
            Assert.Contains("Code", error);
            Assert.False(page.PrintButton.IsEnabled);
        });
    }

    // ---------- Schließen während eines Auftrags ----------

    /// <summary>Ein Druck, der erst mit dem Abbruch endet.</summary>
    private sealed class EndlessService : IPrintService
    {
        public bool Cancelled { get; private set; }

        public async Task<PrintResult> PrintAsync(PrintJob job, PrinterDefinition printer, CancellationToken ct)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }
            throw new InvalidOperationException("nicht erreichbar");
        }
    }

    [Fact]
    public void Schliessen_waehrend_des_Drucks_fragt_bricht_ab_und_schliesst_danach()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("datei", "Ablage", PrinterKind.File, temp.File("drucker.zpl"), 203);
        WithPrintPage(TextLabel(), printer, new PrintersUiTests.FakePlatform(), async (state, window, page, notices) =>
        {
            var service = new EndlessService();
            page.CreatePrintService = _ => service;
            int asked = 0;
            window.ConfirmStopWork = () =>
            {
                asked++;
                return Task.FromResult(true);
            };
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            Click(page.PrintButton);
            Assert.True(page.IsBusy);
            Assert.True(state.IsWorking);

            window.Close();
            Assert.False(closed); // erst fragen
            await WaitUntil(() => closed);

            Assert.Equal(1, asked);
            Assert.True(service.Cancelled);
            Assert.False(page.IsBusy);
            Assert.Contains(notices, n => n.Text == PrintStrings.Print_Page_PrintCancelled);
        });
    }

    [Fact]
    public void Schliessen_waehrend_des_Drucks_mit_Nein_laesst_den_Druck_weiterlaufen()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("datei", "Ablage", PrinterKind.File, temp.File("drucker.zpl"), 203);
        WithPrintPage(TextLabel(), printer, new PrintersUiTests.FakePlatform(), async (state, window, page, notices) =>
        {
            var service = new EndlessService();
            page.CreatePrintService = _ => service;
            int asked = 0;
            window.ConfirmStopWork = () =>
            {
                asked++;
                return Task.FromResult(false);
            };
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            Click(page.PrintButton);
            window.Close();
            await WaitUntil(() => asked == 1);
            Dispatcher.UIThread.RunJobs();

            Assert.False(closed);
            Assert.True(page.IsBusy);
            Assert.False(service.Cancelled);

            // Der Benutzer bricht selbst ab; danach schließt das Fenster ohne Rückfrage
            Click(page.CancelButton);
            await page.Running;
            Assert.False(page.IsBusy);
            window.Close();
            Assert.True(closed);
            Assert.Equal(1, asked);
        });
    }

    [Fact]
    public void Schliessen_waehrend_des_Drucks_fragt_danach_nach_ungespeicherten_Aenderungen()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("datei", "Ablage", PrinterKind.File, temp.File("drucker.zpl"), 203);
        WithPrintPage(TextLabel(), printer, new PrintersUiTests.FakePlatform(), async (state, window, page, notices) =>
        {
            page.CreatePrintService = _ => new EndlessService();
            window.ConfirmStopWork = () => Task.FromResult(true);
            int unsavedAsked = 0;
            state.MarkEdited();
            state.AskUnsaved = () =>
            {
                unsavedAsked++;
                return Task.FromResult(UnsavedChoice.Cancel);
            };
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            Click(page.PrintButton);
            window.Close();
            await WaitUntil(() => unsavedAsked == 1);
            Dispatcher.UIThread.RunJobs();

            // Abgebrochen wurde der Druck, das Schließen aber nicht: das Etikett bleibt offen
            Assert.False(closed);
            Assert.False(page.IsBusy);
            Assert.True(state.IsDirty);
        });
    }
}
