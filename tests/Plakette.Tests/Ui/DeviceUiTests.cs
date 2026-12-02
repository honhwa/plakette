// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;
using Plakette.UI.Printers;

namespace Plakette.Tests.Ui;

/// <summary>B17 ohne Bildschirm: Druckweg je Drucker, Suche, serielle Drucker, Gruppen, Designer-Karten, serielle Eingabe beim Druck.</summary>
public sealed class DeviceUiTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void WithPrinters(Func<AppState, PrintersPage, Task> test, IReadOnlyList<PrinterDefinition>? printers = null)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = printers ?? [], DefaultPrinterId = null });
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

    [Fact]
    public void Sprache_und_Familie_je_Drucker()
    {
        WithPrinters((state, page) =>
        {
            var card = Assert.Single(page.Cards);
            Assert.Contains("203", card.CapabilitiesText.Text, StringComparison.Ordinal);
            card.LanguageBox.SelectedItem = card.LanguageBox.Items.OfType<ComboBoxItem>().Single(i => (PrinterLanguage)i.Tag! == PrinterLanguage.Tspl);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(PrinterLanguage.Tspl, state.Settings.Printers[0].Language);
            card = Assert.Single(page.Cards);
            Assert.Equal("tspl", (string)((ComboBoxItem)card.ProfileBox.SelectedItem!).Tag!);
            return Task.CompletedTask;
        }, [new PrinterDefinition("n", "Lager", PrinterKind.Network, "127.0.0.1:9")]);
    }

    [Fact]
    public void Abfrage_merkt_sich_die_Schriften_des_Druckers()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[256];
                int n = await stream.ReadAsync(buffer);
                string request = Encoding.ASCII.GetString(buffer, 0, n);
                string answer = request == "~HI" ? "\u0002TEST,V1,8,1024KB\u0003"
                    : request == "~HS" ? "\u0002030,0,0,0400,000,0,0,0,000,0,0,0\u0003\u0002001,0,0,0,0,2,6,0,00000000,1,000\u0003\u00021234,0\u0003"
                    : "* E:ARIAL.TTF 100\r\n-1 bytes free R:\r\n-1 bytes free E:\r\n-1 bytes free B:\r\n-1 bytes free A:\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
            }
        });
        WithPrinters(async (state, page) =>
        {
            var card = Assert.Single(page.Cards);
            await page.QueryAsync(card);
            Assert.Contains("TEST", card.ReportText.Text, StringComparison.Ordinal);
            Assert.Equal(["E:ARIAL.TTF"], state.Settings.Printers[0].Fonts);
        }, [new PrinterDefinition("n", "Netz", PrinterKind.Network, $"127.0.0.1:{port}")]);
    }

    [Fact]
    public void Suche_findet_einen_Drucker_und_fuegt_ihn_hinzu()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true) (await listener.AcceptTcpClientAsync(stop.Token)).Dispose();
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }
        });
        WithPrinters(async (state, page) =>
        {
            page.DiscoveryAddresses = [IPAddress.Loopback];
            page.DiscoveryPort = port;
            await page.DiscoverAsync();
            var found = Assert.Single(page.Discovered);
            Assert.True(page.AddPrinter(PrinterKind.Network, found.Address, found.Name));
            Assert.Equal($"127.0.0.1:{port}", Assert.Single(state.Settings.Printers).Address);
        });
        stop.Cancel();
    }

    [Fact]
    public void Serieller_Drucker_und_Gruppe_anlegen()
    {
        WithPrinters((state, page) =>
        {
            Assert.True(page.AddSerial() || page.SerialPorts.Names().Count == 0);
            page.GroupNameBox.Text = "Halle";
            Assert.False(page.AddGroup());
            foreach (var box in page.GroupMemberBoxes) box.IsChecked = true;
            Assert.True(page.AddGroup());
            var group = state.Settings.Printers.Single(p => p.Kind == PrinterKind.Group);
            Assert.Equal("Halle", group.Name);
            Assert.Contains("a", group.Members);
            return Task.CompletedTask;
        }, [new PrinterDefinition("a", "A", PrinterKind.File, Path.Combine(Path.GetTempPath(), "a.zpl"))]);
    }

    [Fact]
    public void Designer_Karte_Druckweg_und_Bogen()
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
                language.ComboBox.SelectedIndex = PrinterLanguages_Index(PrinterLanguage.Raster);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(PrinterLanguage.Raster, state.Document.Setup.Printer!.Language);
                var kind = page.Properties.Field<ChoiceField<PaperKind>>(DeviceStrings.Device_Ui_PaperKind)!;
                kind.ComboBox.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                page.Properties.Rebuild();
                Assert.Equal(PaperKind.Sheet, state.Document.Setup.Paper.Kind);
                Assert.NotNull(page.Properties.Field<ChoiceField<string?>>(DeviceStrings.Device_Ui_PaperFormat));
                var graphic = page.Properties.Field<CheckField>(DeviceStrings.Device_Ui_WholeLabelAsGraphic)!;
                graphic.CheckBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(state.Document.Setup.Printer.WholeLabelAsGraphic);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    private static int PrinterLanguages_Index(PrinterLanguage language) => Core.Printing.Languages.PrinterLanguages.All.ToList().IndexOf(language);

    [Fact]
    public void Mehrkopf_Grenzen()
    {
        var printer = new PrinterDefinition("p", "P", PrinterKind.Network, "h") { Heads = 3, HeadWidthMm = 50 };
        Assert.Equal([50.0, 100.0], LabelCanvas.HeadBoundaries(printer, 140));
        Assert.Empty(LabelCanvas.HeadBoundaries(printer with { Heads = 1 }, 140));
    }

    [Fact]
    public void Statuszeile_zeigt_Grafikmodus()
    {
        var doc = new LabelDocument();
        doc.Setup.Printer = new PrinterBinding { WholeLabelAsGraphic = true };
        var text = UI.Devices.DeviceUi.StatusDetail("Netzwerk", new PrinterDefinition("p", "P", PrinterKind.Network, "h") { Language = PrinterLanguage.Epl2 }, doc);
        Assert.Contains(DeviceStrings.Device_Ui_GraphicMode, text, StringComparison.Ordinal);
        Assert.Contains("EPL2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Serielle_Eingabe_beim_Druck()
    {
        var previous = UI.Devices.SerialInputUi.Ports;
        UI.Devices.SerialInputUi.Ports = new SerialSimulator(sent => sent.Length == 0 ? "12.5 kg\r\n" : null);
        try
        {
            UiSession.Run(async () =>
            {
                var state = AppState.OpenDemo(strict: false);
                var doc = new LabelDocument();
                doc.Variables.Add(new PromptVariable
                {
                    Name = "Gewicht",
                    SerialInput = new SerialInputSettings { Port = new SerialPortSettings { PortName = "SIM1" }, EndText = "<CR><LF>", StopText = "kg" },
                });
                doc.Items.Add(new TextItem { Id = "t", Content = "{Gewicht}" });
                state.ReplaceDocument(doc, edited: false);
                var window = new MainWindow(state);
                window.Show();
                try
                {
                    window.ShowPage("drucken");
                    Dispatcher.UIThread.RunJobs();
                    var page = (PrintPage)window.PageFor("drucken");
                    var card = Assert.Single(page.Cards);
                    var button = card.Card.GetLogicalDescendants().OfType<Button>().Single(b => (string?)b.Content == DeviceStrings.Device_Ui_SerialRead);
                    Assert.True(await UI.Devices.SerialInputUi.ReadAtPrintAsync(page.Cards, state));
                    Assert.Equal("12.5", card.TextBox!.Text);
                    Assert.NotNull(button);
                }
                finally
                {
                    window.CloseDiscarding();
                }
            });
        }
        finally
        {
            UI.Devices.SerialInputUi.Ports = previous;
        }
    }
}
