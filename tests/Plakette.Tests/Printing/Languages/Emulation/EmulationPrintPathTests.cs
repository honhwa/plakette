// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Production;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Pages;
using static Plakette.Tests.Printing.Languages.Emulation.EmulationTestSupport;

namespace Plakette.Tests.Printing.Languages.Emulation;

/// <summary>
/// Spezifikation 0.3 §7 C5 Abnahme 1 bis 3 auf den Druckwegen: <c>brother-td-zpl</c> mit Geschwindigkeit – kein <c>^PR</c>, Warnung
/// auf der Seite Drucken, in <c>drucken --json</c> und im Druckprotokoll; jedes Profil steht mit Hinweis auf der Druckerkarte;
/// Profile ohne Abfrage senden vor und nach dem Druck kein <c>~HS</c> (Simulator auf 127.0.0.1 zählt).
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class EmulationPrintPathTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    private static string Omitted => string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Profile_Omitted, "setup.speedIps");

    /// <summary>Etikett mit Geschwindigkeit 4 als Datei.</summary>
    private string LabelFileWithSpeed()
    {
        var doc = Label();
        doc.Setup.SpeedIps = 4;
        var path = _temp.File("etikett.plakette");
        LabelFile.Save(doc, path);
        return path;
    }

    private (int Code, string Out, string Err) Cli(PrinterDefinition printer, params string[] args)
    {
        var settings = _temp.File("einstellungen.json");
        SettingsStore.Save(new PlaketteSettings { Printers = [printer], DefaultPrinterId = printer.Id }, settings);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = settings,
            Clock = new FixedClock(Now),
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
            Platform = () => new UnsupportedPlatform(),
        };
        int code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Drucken_json_und_Druckprotokoll_mit_der_Warnung_ohne_PR()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll") }, new FixedClock(Now), "anna", "PC1");
        ProductionMonitor.Use(monitor);
        var target = _temp.File("brother.zpl");
        var printer = new PrinterDefinition("td", "Brother TD", PrinterKind.File, target) { ProfileId = "brother-td-zpl" };

        var (code, output, error) = Cli(printer, "drucken", LabelFileWithSpeed(), "--drucker", "Brother TD", "--ohne-status", "--json");

        Assert.True(code == CommandLine.ExitOk, output + error);
        var warnings = JsonNode.Parse(output)!["result"]!["warnings"]!.AsArray();
        var omitted = Assert.Single(warnings)!;
        Assert.Equal((ProfileWarnings.OmittedCode, "setup.speedIps", Omitted),
            ((string?)omitted["code"], (string?)omitted["path"], (string?)omitted["message"]));
        Assert.DoesNotContain("^PR", File.ReadAllText(target), StringComparison.Ordinal);
        Assert.Contains("^XA", File.ReadAllText(target), StringComparison.Ordinal);

        // Druckprotokoll (ProductionEvent.Warnings); die Hash-Kette bleibt gültig
        var entry = Assert.Single(monitor.Log.Read());
        Assert.Equal([ProfileWarnings.OmittedCode + ": " + Omitted], entry.Warnings);
        Assert.True(monitor.Log.Verify().Valid);
    }

    [Fact]
    public async Task Seite_Drucken_zeigt_die_Warnung_vor_und_nach_dem_Druck()
    {
        ProductionMonitor.Use(null);
        var printer = new PrinterDefinition("td", "Brother TD", PrinterKind.File, _temp.File("seite.zpl")) { ProfileId = "brother-td-zpl" };
        var doc = Label();
        doc.Setup.SpeedIps = 4;
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = "td" });
            state.ReplaceDocument(doc, edited: false);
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
                Assert.Equal("td", page.SelectedPrinter?.Id);
                // Druckprüfung vor dem Senden
                Assert.Contains(Omitted, PrintPage.ProfileNotices(state.Document, page.SelectedPrinter));
                // Druck in Datei mit dem Profil des Druckers: kein ^PR, Warnung gemeldet
                var path = _temp.File("datei.zpl");
                await page.SaveZplToAsync(path);
                Assert.DoesNotContain("^PR", File.ReadAllText(path), StringComparison.Ordinal);
                Assert.Contains(notices, n => n.Contains(Omitted, StringComparison.Ordinal));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });

        // Der Druckdienst (Seite Drucken) meldet sie im Ergebnis
        var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };
        var result = await service.PrintAsync(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Contains(result.Warnings, w => w.Message == Omitted);
        Assert.DoesNotContain("^PR", File.ReadAllText(printer.Address!), StringComparison.Ordinal);
    }

    [Fact]
    public void Jedes_Profil_in_der_Auswahl_mit_Hinweis_auf_der_Druckerkarte()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var printers = ProfileIds.Select(id => new PrinterDefinition(id, id, PrinterKind.Network, "127.0.0.1:9")
            {
                Language = Profile(id).Language,
                ProfileId = id,
            }).ToArray();
            state.UpdateSettings(s => s with { Printers = printers, DefaultPrinterId = null });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(ProfileIds.Length, page.Cards.Count);
                foreach (var card in page.Cards)
                {
                    var profile = Profile(ProfileIds[page.Cards.ToList().IndexOf(card)]);
                    var item = Assert.IsType<Avalonia.Controls.ComboBoxItem>(card.ProfileBox.SelectedItem);
                    Assert.Equal(profile.Id, item.Tag);
                    Assert.Equal(profile.DisplayName, item.Content);
                    Assert.True(card.ProfileBox.IsEnabled);
                    Assert.True(card.NotesText.IsVisible);
                    Assert.Contains(profile.Notes!.Hint!(), card.NotesText.Text, StringComparison.Ordinal);
                    // Spezifikation 0.3 §7 C16c: kein Hinweis „nicht an echten Druckern geprüft“ in der App (nur in der Doku)
                    Assert.DoesNotContain("echten Druckern", card.NotesText.Text, StringComparison.Ordinal);
                    // „Abfragen“ nur, wo die Befehlsliste ~HS nennt
                    Assert.Equal(profile.Query, card.QueryButton.IsVisible);
                }
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }

    /// <summary>§7 C5 Abnahme 3: Profile mit <c>Query = false</c> fragen vor und nach dem Druck nicht ab (Simulator zählt).</summary>
    [Theory]
    [InlineData("honeywell-zsim")]
    [InlineData("bixolon-bplz")]
    [InlineData("godex-gzpl")]
    [InlineData("citizen-zpl")]
    [InlineData("toshiba-ba400-zpl")]
    [InlineData("sato-szpl")]
    [InlineData("printronix-zgl")]
    [InlineData("honeywell-dsim")]
    public async Task Profil_ohne_Abfrage_sendet_kein_HS(string id)
    {
        Assert.False(Profile(id).Query);
        var received = await PrintToSimulator(id);
        // Genau eine Verbindung mit den Druckdaten, keine Statusabfrage
        var data = Assert.Single(received);
        Assert.True(data.Length > 0);
        Assert.DoesNotContain("~HS", Encoding.Latin1.GetString(data), StringComparison.Ordinal);
    }

    /// <summary>
    /// Gegenprobe zu <see cref="Profil_ohne_Abfrage_sendet_kein_HS"/>: Profile mit <c>Query = true</c> fragen mit demselben
    /// Aufbau tatsächlich ab – der Simulator sieht eine Verbindung mit <c>~HS</c> neben den Druckdaten. Ohne sie bewiese die
    /// Prüfung oben nichts, falls Simulator oder Statusweg nie abfragten.
    /// </summary>
    [Theory]
    [InlineData("zpl-4in")]
    [InlineData("cab-zpl")]
    [InlineData("brother-td-zpl")]
    public async Task Profil_mit_Abfrage_sendet_HS_Gegenprobe(string id)
    {
        Assert.True(Profile(id).Query);
        var received = await PrintToSimulator(id);
        var texts = received.Select(Encoding.Latin1.GetString).ToList();
        Assert.True(texts.Count >= 2, string.Join(" | ", texts));
        Assert.Contains(texts, t => t.Contains("~HS", StringComparison.Ordinal));
        // Die Druckdaten kommen in einer eigenen Verbindung ohne Statusabfrage
        Assert.Contains(texts, t => t.Contains("^XA", StringComparison.Ordinal) && !t.Contains("~HS", StringComparison.Ordinal));
    }

    /// <summary>Druckt das Testetikett mit Statusprüfung an einen Simulator auf 127.0.0.1 mit Profil <paramref name="id"/>; Ergebnis: Bytes je Verbindung.</summary>
    private static async Task<IReadOnlyList<byte[]>> PrintToSimulator(string id)
    {
        var simulator = new Simulator();
        try
        {
            var printer = new PrinterDefinition("n", "Emulation", PrinterKind.Network, simulator.Address) { Language = Profile(id).Language, ProfileId = id };
            var doc = Label();
            if (printer.Language != PrinterLanguage.Zpl) doc.Setup.Printer = new PrinterBinding { Language = printer.Language };
            var service = new PrintService(new FixedClock(Now), () => new UnsupportedPlatform()) { CheckStatus = true, Settings = new PlaketteSettings() };

            var result = await service.PrintAsync(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), printer, CancellationToken.None);

            Assert.True(result.Success, result.Message);
            return await simulator.StopAsync();
        }
        finally
        {
            await simulator.StopAsync();
        }
    }

    /// <summary>Ein Empfänger auf 127.0.0.1, der jede Verbindung bis zum Schließen liest und die Bytes je Verbindung merkt.</summary>
    private sealed class Simulator
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<Task<byte[]>> _connections = [];
        private readonly Task _accept;
        private readonly CancellationTokenSource _stop = new();
        private bool _stopped;

        public Simulator()
        {
            _listener.Start();
            Address = "127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
            _accept = Task.Run(async () =>
            {
                try
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                        lock (_connections) _connections.Add(Read(client));
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    // Ende des Simulators
                }
            });
        }

        public string Address { get; }

        private static async Task<byte[]> Read(TcpClient client)
        {
            using (client)
            {
                using var memory = new MemoryStream();
                var stream = client.GetStream();
                stream.ReadTimeout = 10_000;
                await stream.CopyToAsync(memory);
                return memory.ToArray();
            }
        }

        public async Task<IReadOnlyList<byte[]>> StopAsync()
        {
            if (!_stopped)
            {
                _stopped = true;
                // Kurz warten, damit eine Abfrage nach dem Druck noch ankäme
                await Task.Delay(300);
                _stop.Cancel();
                _listener.Stop();
                await _accept;
            }
            Task<byte[]>[] connections;
            lock (_connections) connections = [.. _connections];
            return await Task.WhenAll(connections);
        }
    }
}
