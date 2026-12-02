// SPDX-License-Identifier: MIT
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.Printers;

namespace Plakette.Tests.Ui;

/// <summary>
/// Spezifikation 0.3 §4.2, §4.4, §4.6 auf der Seite Drucken und der Druckerkarte (ohne Bildschirm): Druck in Datei schreibt mit
/// dem Profil des gewählten Druckers dieselben Bytes wie der Druck und zeigt seine Warnungen; die Druckprüfung nennt sie vor
/// dem Senden; die Vorschau rechnet im Punktraster der Sprache; eine bekannte, noch nicht gedruckte Sprache steht mit Hinweis
/// auf der Karte; ein Datei-Drucker bekommt Sprache und Endung passend zueinander.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class PrintPageProfileTests
{
    private const string ProfileId = "zpl-emu-c1-seite";
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(1));

    private static PrinterProfile Emulation() =>
        new(ProfileId, PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, ["setup.speedIps"]));

    private static LabelDocument Label()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 30, HeightMm = 15, SpeedIps = 4 } };
        doc.Items.Add(new LineItem { Id = "l1", X = 2, Y = 2, LengthMm = 20, ThicknessMm = 0.5 });
        doc.Items.Add(new TextItem { Id = "t1", X = 2, Y = 5, Content = "AB", FontHeightMm = 3 });
        return doc;
    }

    /// <summary>
    /// Brother QL gilt im laufenden Ablauf als bekannt, aber noch nicht gedruckt (seit C2/C4 druckt Plakette jede bekannte
    /// Sprache). Auf dem UI-Thread wird der Haken innerhalb von <see cref="UiSession.Run(Action)"/> noch einmal gesetzt.
    /// </summary>
    private static IDisposable NotPrintedLanguage() => PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);

    [Fact]
    public void Druck_in_Datei_mit_dem_Profil_des_Druckers_wie_der_Druck_mit_Warnung()
    {
        using var _ = PrinterProfiles.UseForTests(Emulation());
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("emu", "Emulation", PrinterKind.File, temp.File("drucker.zpl")) { ProfileId = ProfileId };
        var path = temp.File("datei.zpl");
        var omitted = string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Profile_Omitted, "setup.speedIps");
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = "emu" });
            state.ReplaceDocument(Label(), edited: false);
            var notices = new List<string>();
            state.Notice += (_, text) => notices.Add(text);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Equal("emu", page.SelectedPrinter?.Id);

                // Druckprüfung vor dem Senden: die Warnung des Profils steht schon da
                Assert.Contains(omitted, PrintPage.ProfileNotices(state.Document, page.SelectedPrinter));

                await page.SaveZplToAsync(path);
                Assert.True(File.Exists(path), string.Join(" | ", notices));
                Assert.Contains(notices, n => n.Contains(omitted, StringComparison.Ordinal));

                // Dieselben Bytes wie der Druck auf diesen Drucker
                var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new Core.Settings.PlaketteSettings() };
                var document = Core.Format.LabelFile.Deserialize(Core.Format.LabelFile.Serialize(state.Document));
                var result = await service.PrintAsync(new PrintJob(document, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), printer, CancellationToken.None);
                Assert.True(result.Success, result.Message);
                Assert.Equal(File.ReadAllBytes(printer.Address!), File.ReadAllBytes(path));
                Assert.Contains(result.Warnings, w => w.Message == omitted);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Druckpruefung_ohne_Profilhinweise_bleibt_leer()
    {
        var printer = new PrinterDefinition("z", "Zebra", PrinterKind.File, "x.zpl");
        Assert.Empty(PrintPage.ProfileNotices(Label(), printer));
        Assert.Empty(PrintPage.ProfileNotices(Label(), null));
    }

    [Fact]
    public void Vorschau_im_Punktraster_der_Sprache()
    {
        var jscript = new LabelDocument { Setup = { Dpi = 300, WidthMm = 100, HeightMm = 10 } };
        jscript.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Jscript };
        using var exact = LabelRenderer.Render(jscript, ResolvedLabel.Empty, PrintPage.PreviewOptions(jscript, null, 1));
        Assert.Equal(1181, exact.Width);

        var zpl = new LabelDocument { Setup = { Dpi = 300, WidthMm = 100, HeightMm = 10 } };
        using var zebra = LabelRenderer.Render(zpl, ResolvedLabel.Empty, PrintPage.PreviewOptions(zpl, null, 1));
        Assert.Equal(1200, zebra.Width);
    }

    [Fact]
    public void Noch_nicht_gedruckte_Sprache_mit_Namen_und_Hinweis_auf_der_Karte()
    {
        UiSession.Run(() =>
        {
            using var notPrinted = NotPrintedLanguage();
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [new PrinterDefinition("j", "QL", PrinterKind.Network, "127.0.0.1:9") { Language = PrinterLanguage.BrotherQl }], DefaultPrinterId = null });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                Dispatcher.UIThread.RunJobs();
                var card = Assert.Single(page.Cards);
                string name = PrinterLanguages.DisplayName(PrinterLanguage.BrotherQl);
                Assert.Equal(name, card.LanguageBox.PlaceholderText);
                Assert.True(card.NotesText.IsVisible);
                Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_NotPrintedYet, name), card.NotesText.Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Spezifikation 0.3 §5.3: Ein Drucker, der nie druckt (Sprache unbekannt – mit neuerer Plakette eingerichtet – bzw. noch nicht
    /// gedruckt), zeigt auf der Karte keine Fähigkeiten eines Ersatzprofils und kein Testetikett; auf der Seite Drucken steht
    /// der Grund als Hinweis, „Drucken“ ist gesperrt und „Druck in Datei“ schreibt die Sprache des Etiketts.
    /// </summary>
    [Theory]
    [InlineData(99)]
    [InlineData((int)PrinterLanguage.BrotherQl)]
    public void Drucker_der_nie_druckt_ohne_Faehigkeiten_Testetikett_und_Druck(int language)
    {
        using var notPrinted = NotPrintedLanguage();
        var printer = new PrinterDefinition("n", "Neu", PrinterKind.Network, "127.0.0.1:9") { Language = (PrinterLanguage)language };
        string refusal = PrinterLanguages.SendRefusal(printer)!;
        Assert.NotNull(refusal);
        UiSession.Run(() =>
        {
            using var notPrintedOnUiThread = NotPrintedLanguage();
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = "n" });
            state.ReplaceDocument(Label(), edited: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var printers = (PrintersPage)window.PageFor("drucker");
                Dispatcher.UIThread.RunJobs();
                var card = Assert.Single(printers.Cards);
                Assert.False(card.CapabilitiesText.IsVisible);
                Assert.Equal("", card.CapabilitiesText.Text);
                Assert.False(card.TestButton.IsVisible);
                Assert.True(card.NotesText.IsVisible);

                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Equal("n", page.SelectedPrinter?.Id);
                Assert.True(page.DpiNotice.IsVisible);
                Assert.Contains(refusal, page.DpiText.Text, StringComparison.Ordinal);
                Assert.False(page.PrintButton.IsEnabled);
                // Druck in Datei wie ohne Drucker: die Sprache des Etiketts (ZPL), nie die gesperrte
                Assert.True(page.SaveZplButton.IsEnabled);
                Assert.Equal(PrinterLanguage.Zpl, page.FileLanguage);
                Assert.Null(page.FilePrinter);
                Assert.Equal(PrintPage.SaveButtonText(PrinterLanguage.Zpl), page.SaveZplText.Text);
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Datei_Drucker_Sprache_und_Endung_passen_zueinander()
    {
        using var temp = new TempFolder();
        Assert.Equal(PrinterLanguage.Epl2, PrinterSetup.FileLanguage(temp.File("demo.epl")));
        Assert.Equal(PrinterLanguage.Raster, PrinterSetup.FileLanguage(temp.File("demo.pdf")));
        Assert.Equal(PrinterLanguage.Zpl, PrinterSetup.FileLanguage(temp.File("demo")));
        Assert.Equal(PrinterLanguage.Zpl, PrinterSetup.FileLanguage(temp.File("demo.txt")));

        // Sprachwechsel auf der Karte: die Endung der alten Sprache wird die der neuen, eine eigene Endung bleibt
        var zpl = new PrinterDefinition("f", "Datei", PrinterKind.File, temp.File("demo.zpl")) { ProfileId = "zpl-4in" };
        var epl = PrinterSetup.WithLanguage(zpl, PrinterLanguage.Epl2);
        Assert.Equal((PrinterLanguage.Epl2, temp.File("demo.epl"), (string?)null), (epl.Language, epl.Address, epl.ProfileId));
        Assert.Equal(temp.File("demo.zpl"), PrinterSetup.WithLanguage(epl, PrinterLanguage.Zpl).Address);
        var own = zpl with { Address = temp.File("demo.prn") };
        Assert.Equal(temp.File("demo.prn"), PrinterSetup.WithLanguage(own, PrinterLanguage.Tspl).Address);
        // Noch nicht gedruckte Sprache (Test-Haken des Katalogs): die Datei bleibt; Netzwerkdrucker behalten ihre Adresse
        using (NotPrintedLanguage())
            Assert.Equal(temp.File("demo.zpl"), PrinterSetup.WithLanguage(zpl, PrinterLanguage.BrotherQl).Address);
        // C2/C4: cab JScript und Brother QL werden gedruckt, die Datei bekommt ihre Endung
        Assert.Equal(temp.File("demo.jscript"), PrinterSetup.WithLanguage(zpl, PrinterLanguage.Jscript).Address);
        Assert.Equal(temp.File("demo.bin"), PrinterSetup.WithLanguage(zpl, PrinterLanguage.BrotherQl).Address);
        var network = new PrinterDefinition("n", "Netz", PrinterKind.Network, "127.0.0.1:9100");
        Assert.Equal("127.0.0.1:9100", PrinterSetup.WithLanguage(network, PrinterLanguage.Epl2).Address);
    }

    [Fact]
    public void Knopf_Status_fragt_nie_einen_Drucker_ohne_Abfrage()
    {
        using var notPrinted = NotPrintedLanguage();
        const string id = "zpl-ohne-abfrage-c1-knopf";
        using var _ = PrinterProfiles.UseForTests(new PrinterProfile(id, PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, [], Query: false)));
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            string address = "127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            PrinterDefinition[] printers =
            [
                new("epl", "EPL-Netz", PrinterKind.Network, address) { Language = PrinterLanguage.Epl2 },
                new("emu", "Emulation", PrinterKind.Network, address) { ProfileId = id },
                new("neu", "Neu", PrinterKind.Network, address) { Language = PrinterLanguage.BrotherQl },
                new("zpl", "Zebra", PrinterKind.Network, address),
            ];
            UiSession.Run(async () =>
            {
                using var notPrintedOnUiThread = NotPrintedLanguage();
                using var state = AppState.OpenDemo(strict: false);
                state.UpdateSettings(s => s with { Printers = printers, DefaultPrinterId = "epl" });
                state.ReplaceDocument(Label(), edited: false);
                var window = new MainWindow(state);
                window.Show();
                try
                {
                    var page = (PrintPage)window.PageFor("drucken");
                    page.Clock = new FixedClock(Now);
                    window.ShowPage("drucken");
                    Dispatcher.UIThread.RunJobs();
                    for (int i = 0; i < 3; i++)
                    {
                        page.PrinterBox.SelectedIndex = i;
                        page.RefreshNow();
                        Dispatcher.UIThread.RunJobs();
                        var printer = page.SelectedPrinter!;
                        Assert.Equal(printers[i].Id, printer.Id);
                        string refusal = Core.Devices.PrinterQuery.StatusRefusal(printer)!;
                        Assert.NotNull(refusal);
                        // Gesperrt, mit dem Grund im Tooltip (als Hinweis vor jedem Versuch); auch ein Aufruf sendet nichts
                        // und nennt den Grund
                        Assert.False(page.StatusButton.IsEnabled);
                        Assert.Equal(Core.Devices.PrinterQuery.StatusUnavailableHint(printer), Avalonia.Controls.ToolTip.GetTip(page.StatusButton));
                        await page.QueryStatusAsync();
                        Assert.Equal(refusal, page.JobControls.Status.Text);
                        Assert.False(listener.Pending());
                    }
                    Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Query_NotForLanguage, "EPL-Netz", "EPL2"),
                        Core.Devices.PrinterQuery.StatusRefusal(printers[0]));
                    // Der Tooltip sagt nicht „es wurde nichts gesendet“, bevor etwas versucht wurde
                    Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Query_NotAvailable, "EPL-Netz", "EPL2"),
                        Core.Devices.PrinterQuery.StatusUnavailableHint(printers[0]));
                    Assert.NotEqual(Core.Devices.PrinterQuery.StatusRefusal(printers[0]), Core.Devices.PrinterQuery.StatusUnavailableHint(printers[0]));
                    // Bekannte, noch nicht gedruckte Sprache: Grund und Tooltip nennen den Drucker, nicht das Etikett
                    string ql = PrinterLanguages.DisplayName(PrinterLanguage.BrotherQl);
                    Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Query_LanguageNotPrintedYet, "Neu", ql),
                        Core.Devices.PrinterQuery.StatusRefusal(printers[2]));
                    Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_Language_NotPrintedYet, ql),
                        Core.Devices.PrinterQuery.StatusUnavailableHint(printers[2]));

                    // Ein ZPL-Drucker mit Abfrage: der Knopf ist frei
                    page.PrinterBox.SelectedIndex = 3;
                    page.RefreshNow();
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(page.StatusButton.IsEnabled);
                    Assert.Null(Avalonia.Controls.ToolTip.GetTip(page.StatusButton));
                }
                finally
                {
                    window.CloseDiscarding();
                }
            });
        }
        finally
        {
            listener.Stop();
        }
    }
}
