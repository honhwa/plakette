// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.TestLabels;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.Printers;

namespace Plakette.Tests.Ui;

/// <summary>
/// Seite Drucker ohne Bildschirm: Hinzufügen, Bearbeiten, Standard, Entfernen und Testetikett. System-Warteschlangen nur
/// über eine Test-Plattform, Netzwerk nur gegen einen eigenen <see cref="TcpListener"/> auf 127.0.0.1, sonst Dateien im
/// Temp-Ordner – nie ein echter Drucker.
/// </summary>
public sealed class PrintersUiTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 9, 30, 0, TimeSpan.FromHours(1));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Hauptfenster mit der Seite Drucker; ohne Drucker, mit Test-Plattform, Meldungen werden gesammelt.</summary>
    private static void WithPage(Func<AppState, MainWindow, PrintersPage, List<(NoticeKind Kind, string Text)>, Task> test, FakePlatform? platform = null,
        IReadOnlyList<PrinterDefinition>? printers = null)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var fake = platform ?? new FakePlatform();
            state.Platform = () => fake;
            state.UpdateSettings(s => s with { Printers = printers ?? [], DefaultPrinterId = null });
            var notices = new List<(NoticeKind, string)>();
            state.Notice += (kind, text) => notices.Add((kind, text));
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                page.ConfirmRemove = _ => Task.FromResult(true);
                page.Clock = new FixedClock(Now);
                await page.LoadQueuesAsync();
                Dispatcher.UIThread.RunJobs();
                await test(state, window, page, notices);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Ohne_Drucker_zeigt_die_Seite_den_Hinweis_und_Hinzufuegen_macht_den_ersten_zum_Standard()
    {
        WithPage((state, window, page, notices) =>
        {
            Assert.True(page.EmptyCard.IsVisible);
            Assert.Empty(page.Cards);
            Assert.Equal("Kein Drucker", window.StatusTitle.Text);

            page.HostBox.Text = "127.0.0.1";
            page.PortBox.Text = "9101";
            Click(page.AddNetworkButton);

            var printer = Assert.Single(state.Settings.Printers);
            Assert.Equal(PrinterKind.Network, printer.Kind);
            Assert.Equal("127.0.0.1:9101", printer.Address);
            Assert.Equal("127.0.0.1", printer.Name);
            Assert.Equal(203, printer.Dpi);
            Assert.Equal(printer.Id, state.Settings.DefaultPrinterId);
            Assert.False(page.EmptyCard.IsVisible);
            var card = Assert.Single(page.Cards);
            Assert.True(card.DefaultBadge.IsVisible);
            Assert.False(card.DefaultButton.IsVisible);
            Assert.Equal("Netzwerk · 127.0.0.1:9101", card.TargetText.Text);
            Assert.Equal("", page.HostBox.Text);
            Assert.Equal((NoticeKind.Success, "„127.0.0.1“ wurde hinzugefügt."), notices[^1]);
            // Die Statuskarte zeigt den neuen Drucker sofort
            Assert.Equal("127.0.0.1", window.StatusTitle.Text);
            Assert.Equal("Netzwerk", window.StatusDetail.Text);

            // Dasselbe Ziel ein zweites Mal: Warnung, kein zweiter Eintrag
            page.HostBox.Text = "127.0.0.1:9101";
            Click(page.AddNetworkButton);
            Assert.Single(state.Settings.Printers);
            Assert.Equal((NoticeKind.Warning, "„127.0.0.1:9101“ ist schon als „127.0.0.1“ eingerichtet."), notices[^1]);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Ungueltige_Netzwerkadresse_steht_an_der_Karte_und_legt_nichts_an()
    {
        WithPage((state, window, page, notices) =>
        {
            page.HostBox.Text = "192.168.1";
            Click(page.AddNetworkButton);
            Assert.Empty(state.Settings.Printers);
            Assert.True(page.NetworkError.IsVisible);
            Assert.StartsWith("„192.168.1“ ist keine gültige Netzwerkadresse", page.NetworkError.Text, StringComparison.Ordinal);

            // Tippen blendet die Meldung aus
            page.HostBox.Text = "drucker.local";
            Assert.False(page.NetworkError.IsVisible);
            page.PortBox.Text = "70000";
            Click(page.AddNetworkButton);
            Assert.Empty(state.Settings.Printers);
            Assert.StartsWith("„drucker.local:70000“ ist keine gültige Netzwerkadresse", page.NetworkError.Text, StringComparison.Ordinal);

            page.HostBox.Text = "";
            page.PortBox.Text = "";
            Click(page.AddNetworkButton);
            Assert.Equal("Bitte Host-Namen oder IP-Adresse des Druckers eingeben.", page.NetworkError.Text);
            Assert.Empty(state.Settings.Printers);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void System_Warteschlangen_kommen_aus_der_Plattform()
    {
        var platform = new FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Etiketten A", false, "Etikettentreiber"), new SystemPrinter("Etiketten B", true, null)];
        WithPage((state, window, page, notices) =>
        {
            Assert.True(platform.Provider.ListCalls >= 1);
            var items = page.QueueBox.Items.OfType<ComboBoxItem>().ToArray();
            Assert.Equal(["Etiketten A", "Etiketten B (Standard des Systems)"], items.Select(i => (string)i.Content!));
            // Vorgewählt ist der Standard des Systems
            Assert.Same(items[1], page.QueueBox.SelectedItem);
            Assert.True(page.AddSystemButton.IsEnabled);
            Assert.False(page.QueueHint.IsVisible);

            page.QueueBox.SelectedItem = items[0];
            Click(page.AddSystemButton);
            var printer = Assert.Single(state.Settings.Printers);
            Assert.Equal(new PrinterDefinition(printer.Id, "Etiketten A", PrinterKind.System, "Etiketten A"), printer);
            Assert.Equal("System-Warteschlange · Etiketten A", Assert.Single(page.Cards).TargetText.Text);
            // Kein Druck beim Hinzufügen
            Assert.Null(platform.Provider.Data);
            return Task.CompletedTask;
        }, platform);
    }

    [Fact]
    public void Vorgewaehlt_ist_eine_noch_nicht_eingerichtete_Warteschlange()
    {
        var platform = new FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Etiketten A", false, null), new SystemPrinter("Etiketten B", true, null), new SystemPrinter("Etiketten C", false, null)];
        // Der Standard des Systems ist schon eingerichtet: dann nicht ihn vorwählen, sondern die erste andere
        WithPage(async (state, window, page, notices) =>
        {
            var items = page.QueueBox.Items.OfType<ComboBoxItem>().ToArray();
            Assert.Same(items[0], page.QueueBox.SelectedItem);
            Click(page.AddSystemButton);
            Assert.Equal(["Etiketten B", "Etiketten A"], state.Settings.Printers.Select(p => p.Address));
            Assert.Equal(NoticeKind.Success, notices[^1].Kind);
            // Nach dem Hinzufügen die nächste noch nicht eingerichtete
            Assert.Same(items[2], page.QueueBox.SelectedItem);
            Click(page.AddSystemButton);
            Assert.Equal(3, state.Settings.Printers.Count);

            // Alle eingerichtet: wieder der Standard des Systems (Hinzufügen meldet dann „schon eingerichtet“)
            await page.LoadQueuesAsync();
            Assert.Equal("Etiketten B", ((SystemPrinter)((ComboBoxItem)page.QueueBox.SelectedItem!).Tag!).Name);
            Click(page.AddSystemButton);
            Assert.Equal(NoticeKind.Warning, notices[^1].Kind);
            Assert.Equal(3, state.Settings.Printers.Count);
        }, platform, [new PrinterDefinition("b", "Versand", PrinterKind.System, "Etiketten B")]);
    }

    [Fact]
    public void Ohne_Standard_des_Systems_ist_die_erste_Warteschlange_gewaehlt()
    {
        // z. B. CUPS ohne „lpstat -d“ oder Windows ohne Standarddrucker
        var platform = new FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Etiketten A", false, null), new SystemPrinter("Etiketten B", false, null)];
        WithPage((state, window, page, notices) =>
        {
            var items = page.QueueBox.Items.OfType<ComboBoxItem>().ToArray();
            Assert.Same(items[0], page.QueueBox.SelectedItem);
            Assert.True(page.AddSystemButton.IsEnabled);
            Click(page.AddSystemButton);
            Assert.Equal("Etiketten A", Assert.Single(state.Settings.Printers).Address);
            return Task.CompletedTask;
        }, platform);
    }

    [Fact]
    public void Fehler_beim_Lesen_der_Warteschlangen_beim_Anzeigen_kommt_als_Meldung()
    {
        WithPage((state, window, page, notices) =>
        {
            state.Platform = () => throw new InvalidOperationException("Plattform kaputt.");
            page.OnShown();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(NoticeKind.Error, notices[^1].Kind);
            Assert.Contains("Plattform kaputt.", notices[^1].Text, StringComparison.Ordinal);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Umbenennen_mit_Fokus_zeigt_den_gespeicherten_Namen_ohne_Leerraum()
    {
        var printers = new[] { new PrinterDefinition("a1", "Lager", PrinterKind.Network, "127.0.0.1:9") };
        WithPage((state, window, page, notices) =>
        {
            var card = Assert.Single(page.Cards);
            Assert.True(card.NameBox.Focus());
            Dispatcher.UIThread.RunJobs();
            Assert.True(card.NameBox.IsKeyboardFocusWithin);

            card.NameBox.Text = "  Lager Halle 2  ";
            card.CommitName();
            Assert.Equal("Lager Halle 2", state.Settings.Printers[0].Name);
            Assert.Equal("Lager Halle 2", card.NameBox.Text);

            // Nur Leerraum dazu: nichts zu speichern, das Feld zeigt trotzdem den Namen ohne Leerraum
            card.NameBox.Text = " Lager Halle 2 ";
            card.CommitName();
            Assert.Equal("Lager Halle 2", card.NameBox.Text);
            return Task.CompletedTask;
        }, printers: printers);
    }

    [Fact]
    public void Ohne_Warteschlangen_oder_ohne_Unterstuetzung_gibt_es_einen_Hinweis()
    {
        var empty = new FakePlatform();
        WithPage((state, window, page, notices) =>
        {
            Assert.Empty(page.QueueBox.Items);
            Assert.False(page.AddSystemButton.IsEnabled);
            Assert.True(page.QueueHint.IsVisible);
            Assert.Equal("Auf diesem Computer wurden keine System-Warteschlangen gefunden.", page.QueueHintText.Text);
            return Task.CompletedTask;
        }, empty);

        var unsupported = new FakePlatform();
        unsupported.Provider.Supported = false;
        unsupported.Provider.Reason = "CUPS fehlt.";
        WithPage(async (state, window, page, notices) =>
        {
            Assert.False(page.QueueBox.IsEnabled);
            Assert.False(page.AddSystemButton.IsEnabled);
            Assert.Equal("CUPS fehlt.", page.QueueHintText.Text);
            Assert.Equal(0, unsupported.Provider.ListCalls);

            // Neu lesen, nachdem CUPS da ist
            unsupported.Provider.Supported = true;
            unsupported.Provider.Reason = null;
            unsupported.Provider.Queues = [new SystemPrinter("Neu", false, null)];
            await page.LoadQueuesAsync();
            Assert.True(page.AddSystemButton.IsEnabled);
            Assert.False(page.QueueHint.IsVisible);
        }, unsupported);
    }

    [Fact]
    public void Name_dpi_und_Standard_bearbeiten_wirkt_sofort_auch_in_der_Statuskarte()
    {
        var printers = new[]
        {
            new PrinterDefinition("a1", "Lager", PrinterKind.Network, "127.0.0.1:9"),
            new PrinterDefinition("b2", "Versand", PrinterKind.File, Path.Combine(Path.GetTempPath(), "versand.zpl"), 300),
        };
        WithPage((state, window, page, notices) =>
        {
            Assert.Equal(203, state.Document.Setup.Dpi);
            var cards = page.Cards;
            Assert.Equal(2, cards.Count);
            // Ohne ausdrücklichen Standard gilt der erste
            Assert.True(cards[0].DefaultBadge.IsVisible);
            Assert.False(cards[1].DefaultBadge.IsVisible);
            Assert.False(cards[0].DpiHint.IsVisible);
            Assert.True(cards[1].DpiHint.IsVisible);
            Assert.Equal("Etikett ist für 203 dpi angelegt, Drucker hat 300 dpi", cards[1].DpiHintText.Text);

            cards[0].NameBox.Text = "  Lager Halle 2 ";
            cards[0].CommitName();
            Assert.Equal("Lager Halle 2", state.Settings.Printers[0].Name);
            Assert.Equal("Lager Halle 2", window.StatusTitle.Text);

            // Leerer Name: Warnung, alter Name bleibt
            cards[0].NameBox.Text = " ";
            cards[0].CommitName();
            Assert.Equal("Lager Halle 2", state.Settings.Printers[0].Name);
            Assert.Equal("Lager Halle 2", cards[0].NameBox.Text);
            Assert.Equal((NoticeKind.Warning, "Ein Drucker braucht einen Namen – der bisherige Name bleibt."), notices[^1]);

            cards[0].DpiBox.SelectedItem = cards[0].DpiBox.Items.OfType<ComboBoxItem>().Single(i => (int)i.Tag! == 600);
            Assert.Equal(600, state.Settings.Printers[0].Dpi);
            Assert.True(cards[0].DpiHint.IsVisible);
            Assert.Equal("Etikett ist für 203 dpi angelegt, Drucker hat 600 dpi", cards[0].DpiHintText.Text);

            Click(cards[1].DefaultButton);
            Assert.Equal("b2", state.Settings.DefaultPrinterId);
            Assert.Equal("Versand", window.StatusTitle.Text);
            Assert.Equal("Datei", window.StatusDetail.Text);
            Assert.True(cards[1].DefaultBadge.IsVisible);
            Assert.False(cards[0].DefaultBadge.IsVisible);
            Assert.Equal((NoticeKind.Success, "„Versand“ ist jetzt der Standarddrucker."), notices[^1]);
            // Die Karten bleiben dieselben (Eingaben gehen beim Speichern nicht verloren)
            Assert.Same(cards[0], page.Cards[0]);

            // Etikett mit 300 dpi: der Hinweis wandert zum anderen Drucker
            state.ReplaceDocument(new Core.Model.LabelDocument { Setup = { Dpi = 300 } });
            Assert.False(cards[1].DpiHint.IsVisible);
            Assert.Equal("Etikett ist für 300 dpi angelegt, Drucker hat 600 dpi", cards[0].DpiHintText.Text);
            return Task.CompletedTask;
        }, printers: printers);
    }

    [Fact]
    public void Entfernen_fragt_nach_und_setzt_den_Standard_zurueck()
    {
        var printers = new[]
        {
            new PrinterDefinition("a1", "Lager", PrinterKind.Network, "127.0.0.1:9"),
            new PrinterDefinition("b2", "Versand", PrinterKind.Network, "127.0.0.1:10"),
        };
        WithPage(async (state, window, page, notices) =>
        {
            state.UpdateSettings(s => s with { DefaultPrinterId = "b2" });
            Assert.Equal("Versand", window.StatusTitle.Text);

            PrinterDefinition? asked = null;
            page.ConfirmRemove = p =>
            {
                asked = p;
                return Task.FromResult(false);
            };
            await page.RemoveAsync("b2");
            Assert.Equal("Versand", asked?.Name);
            Assert.Equal(2, state.Settings.Printers.Count);

            page.ConfirmRemove = _ => Task.FromResult(true);
            await page.RemoveAsync("b2");
            Assert.Equal(["a1"], state.Settings.Printers.Select(p => p.Id));
            Assert.Null(state.Settings.DefaultPrinterId);
            Assert.Equal("Lager", state.ActivePrinter?.Name);
            Assert.Equal("Lager", window.StatusTitle.Text);
            Assert.True(Assert.Single(page.Cards).DefaultBadge.IsVisible);
            Assert.Equal((NoticeKind.Success, "„Versand“ wurde entfernt."), notices[^1]);

            await page.RemoveAsync("a1");
            Assert.Empty(state.Settings.Printers);
            Assert.True(page.EmptyCard.IsVisible);
            Assert.Equal("Kein Drucker", window.StatusTitle.Text);
        }, printers: printers);
    }

    [Fact]
    public void Datei_Drucker_hinzufuegen_und_Testetikett_im_dpi_des_Druckers_drucken()
    {
        using var temp = new TempFolder();
        WithPage(async (state, window, page, notices) =>
        {
            page.PathBox.Text = temp.File("fehlt", "x.zpl");
            Click(page.AddFileButton);
            Assert.Empty(state.Settings.Printers);
            Assert.True(page.FileError.IsVisible);

            page.PathBox.Text = temp.File("test");
            Click(page.AddFileButton);
            var printer = Assert.Single(state.Settings.Printers);
            Assert.Equal(temp.File("test.zpl"), printer.Address);
            Assert.Equal("test.zpl", printer.Name);
            Assert.False(File.Exists(printer.Address));

            page.Cards[0].DpiBox.SelectedItem = page.Cards[0].DpiBox.Items.OfType<ComboBoxItem>().Single(i => (int)i.Tag! == 300);
            await page.PrintTestAsync(printer.Id);

            var zpl = File.ReadAllText(temp.File("test.zpl"), Encoding.UTF8);
            Assert.Contains("^PW600\n^LL300\n", zpl, StringComparison.Ordinal);
            Assert.Contains("^BY3,", zpl, StringComparison.Ordinal);
            Assert.Contains("^FD>:TEST-", zpl, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(zpl, "^XA"));
            Assert.Equal(NoticeKind.Success, notices[^1].Kind);
            Assert.Equal($"Testetikett: 1 Etikett(en) als ZPL in „{temp.File("test.zpl")}“ gespeichert.", notices[^1].Text);
            Assert.False(page.Cards[0].Busy);
            // Das Etikett im Designer bleibt unverändert
            Assert.Equal(203, state.Document.Setup.Dpi);
        });
    }

    [Fact]
    public void Format_des_Testetiketts_waehlen_und_dafuer_gestaltet_drucken()
    {
        using var temp = new TempFolder();
        var printers = new[] { new PrinterDefinition("f1", "Versand", PrinterKind.File, temp.File("versand.zpl"), 203) };
        WithPage(async (state, window, page, notices) =>
        {
            var card = page.Cards[0];
            // Vorgabe 50 × 25 mm; zur Wahl stehen die gängigen Größen bis zur Druckbreite des Profils
            Assert.True(card.TestFormatRow.IsVisible);
            Assert.Equal("50x25", card.TestFormatKey);
            Assert.Contains(card.TestFormatBox.Items.OfType<ComboBoxItem>(), i => (string)i.Tag! == "100x150");
            Assert.Contains("50 × 25 mm", ToolTip.GetTip(card.TestButton) as string, StringComparison.Ordinal);

            card.TestFormatBox.SelectedItem = card.TestFormatBox.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == "100x150");
            Assert.Contains("100 × 150 mm", ToolTip.GetTip(card.TestButton) as string, StringComparison.Ordinal);
            await page.PrintTestAsync("f1");
            var zpl = File.ReadAllText(temp.File("versand.zpl"), Encoding.UTF8);
            Assert.Contains("^PW800" + (char)10 + "^LL1200" + (char)10, zpl, StringComparison.Ordinal);
            Assert.Contains("^BQN,", zpl, StringComparison.Ordinal);
            Assert.Equal(NoticeKind.Success, notices[^1].Kind);
            // Die Wahl bleibt beim erneuten Anzeigen der Karte
            state.UpdateSettings(s => s with { Printers = [s.Printers[0] with { Name = "Versand 2" }] });
            Assert.Equal("100x150", page.Cards[0].TestFormatKey);
        }, printers: printers);
    }

    [Fact]
    public void Gemerkte_Rolle_ist_auf_der_Karte_vorgewaehlt_wie_beim_KI_Assistenten()
    {
        using var temp = new TempFolder();
        var printers = new[]
        {
            new PrinterDefinition("f1", "Versand", PrinterKind.File, temp.File("versand.zpl"), 203)
            {
                LoadedMedia = new LoadedMedia { WidthMm = 100, LengthMm = 150, Media = MediaType.BlackMark },
            },
        };
        WithPage(async (state, window, page, notices) =>
        {
            var card = page.Cards[0];
            // Die gemerkte Rolle steht als erstes Format zur Wahl und ist vorgewählt
            Assert.Equal(TestLabelFormats.LoadedKey, card.TestFormatKey);
            Assert.Equal(TestLabelFormats.LoadedKey, (string)((ComboBoxItem)card.TestFormatBox.Items[0]!).Tag!);
            Assert.Contains("100 × 150 mm", ToolTip.GetTip(card.TestButton) as string, StringComparison.Ordinal);
            await page.PrintTestAsync("f1");
            var zpl = File.ReadAllText(temp.File("versand.zpl"), Encoding.UTF8);
            Assert.Contains("^PW800" + (char)10 + "^LL1200" + (char)10, zpl, StringComparison.Ordinal);
            Assert.Contains("^MNM", zpl, StringComparison.Ordinal);

            // Eine andere Wahl bleibt, solange die Rolle gleich bleibt; eine neue Rolle wird wieder vorgewählt
            card.TestFormatBox.SelectedItem = card.TestFormatBox.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == "50x25");
            state.UpdateSettings(s => s with { Printers = [s.Printers[0] with { Name = "Versand 2" }] });
            Assert.Equal("50x25", page.Cards[0].TestFormatKey);
            state.UpdateSettings(s => s with { Printers = [s.Printers[0] with { LoadedMedia = new LoadedMedia { WidthMm = 76, LengthMm = 51 } }] });
            Assert.Equal(TestLabelFormats.LoadedKey, page.Cards[0].TestFormatKey);
            Assert.Contains("76 × 51 mm", ToolTip.GetTip(page.Cards[0].TestButton) as string, StringComparison.Ordinal);
            // Ohne Rolle: die Vorgabe
            state.UpdateSettings(s => s with { Printers = [s.Printers[0] with { LoadedMedia = null }] });
            Assert.Equal("50x25", page.Cards[0].TestFormatKey);
            Assert.DoesNotContain(page.Cards[0].TestFormatBox.Items.OfType<ComboBoxItem>(), i => (string)i.Tag! == TestLabelFormats.LoadedKey);

            // Werbung abgeschaltet (Einstellung bzw. Richtlinie testLabel.branding): neutrales Testetikett ohne QR-Code
            state.UpdateSettings(s => s with { TestLabelBranding = false });
            await page.PrintTestAsync("f1");
            zpl = File.ReadAllText(temp.File("versand.zpl"), Encoding.UTF8);
            Assert.DoesNotContain("^BQN,", zpl, StringComparison.Ordinal);
            Assert.Contains("^BC", zpl, StringComparison.Ordinal);
        }, printers: printers);
    }

    [Fact]
    public void Testetikett_an_eigenen_TcpListener()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var printers = new[] { new PrinterDefinition("n1", "Netz 600", PrinterKind.Network, $"127.0.0.1:{port}", 600) };
            WithPage(async (state, window, page, notices) =>
            {
                // Der eigene Listener beantwortet keine Statusabfrage (~HS): ohne sie, damit er genau das Testetikett bekommt
                state.UpdateSettings(s => s with { CheckPrinterStatus = false });
                var received = Task.Run(async () =>
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    using var buffer = new MemoryStream();
                    await client.GetStream().CopyToAsync(buffer);
                    return Encoding.UTF8.GetString(buffer.ToArray());
                });
                await page.PrintTestAsync("n1");
                var zpl = await received.WaitAsync(TimeSpan.FromSeconds(30));

                Assert.StartsWith("^XA\n", zpl, StringComparison.Ordinal);
                Assert.Contains("^PW1200\n^LL600\n", zpl, StringComparison.Ordinal);
                Assert.Contains("^BY6,", zpl, StringComparison.Ordinal);
                Assert.Contains("^FD>:TEST-", zpl, StringComparison.Ordinal);
                Assert.EndsWith("^XZ\n", zpl, StringComparison.Ordinal);
                Assert.Equal((NoticeKind.Success, "Testetikett: 1 Etikett(en) an „Netz 600“ gesendet."), notices[^1]);
            }, printers: printers);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void Testetikett_an_System_Warteschlange_geht_nur_an_die_Test_Plattform_und_Fehler_kommen_als_Meldung()
    {
        var platform = new FakePlatform();
        var printers = new[] { new PrinterDefinition("s1", "Queue", PrinterKind.System, "Test-Warteschlange", 300) };
        WithPage(async (state, window, page, notices) =>
        {
            await page.PrintTestAsync("s1");
            Assert.Equal("Test-Warteschlange", platform.Provider.Queue);
            var zpl = Encoding.UTF8.GetString(platform.Provider.Data!);
            Assert.Contains("^PW600\n", zpl, StringComparison.Ordinal);
            Assert.Equal(NoticeKind.Success, notices[^1].Kind);

            platform.Provider.Failure = new IOException("Warteschlange gestoppt.");
            await page.PrintTestAsync("s1");
            Assert.Equal(NoticeKind.Error, notices[^1].Kind);
            Assert.StartsWith("Testetikett: ", notices[^1].Text, StringComparison.Ordinal);
            Assert.Contains("Warteschlange gestoppt.", notices[^1].Text, StringComparison.Ordinal);
        }, platform, printers);
    }

    [Fact]
    public void Screenshot_zeigt_Demo_Drucker_und_Demo_Warteschlangen()
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: true);
            // In Screenshots nie die echten Warteschlangen des Rechners
            Assert.Same(Demo.DemoData.ScreenshotPlatform, state.Platform());
            var before = state.Settings;
            var window = new MainWindow(state, screenshotMode: true);
            window.Show();
            try
            {
                await window.PrepareScreenshotAsync("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                var cards = page.Cards;
                Assert.Equal(3, cards.Count);
                // Der Demo-Drucker bleibt Standard, aber mit neutralem Pfad (kein Temp-Ordner, kein Benutzername)
                Assert.Equal(Demo.DemoData.PrinterId, state.Settings.DefaultPrinterId);
                Assert.True(cards[0].DefaultBadge.IsVisible);
                var tempFolder = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
                Assert.All(cards, c => Assert.DoesNotContain(tempFolder, c.TargetText.Text, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(Environment.UserName, string.Join(" ", cards.Select(c => c.TargetText.Text)), StringComparison.OrdinalIgnoreCase);
                // Der 300-dpi-Netzwerkdrucker zeigt den Hinweis auf abweichende dpi
                Assert.False(cards[0].DpiHint.IsVisible);
                Assert.True(cards[1].DpiHint.IsVisible);
                Assert.Equal("Etikett ist für 203 dpi angelegt, Drucker hat 300 dpi", cards[1].DpiHintText.Text);
                Assert.Equal("Netzwerk · 192.168.1.50:9100", cards[1].TargetText.Text);
                Assert.Equal(PrinterKind.System, state.Settings.Printers[2].Kind);
                Assert.Equal(2, page.QueueBox.Items.Count);
                // Die Versand-Warteschlange ist schon eingerichtet: vorgewählt ist die andere
                Assert.Equal(PrinterStrings.Printers_Demo_QueueStock, ((SystemPrinter)((ComboBoxItem)page.QueueBox.SelectedItem!).Tag!).Name);

                // Die Demo-Drucker gelten nur für das Bild dieser Seite: danach (andere Seiten, anderes Design) der vorige Stand
                await window.PrepareScreenshotAsync("einstellungen");
                Assert.Equal(before.Printers, state.Settings.Printers);
                Assert.Equal(before.DefaultPrinterId, state.Settings.DefaultPrinterId);
                Assert.Single(state.Settings.Printers);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
        using var normal = AppState.OpenDemo(strict: false);
        Assert.NotSame(Demo.DemoData.ScreenshotPlatform, normal.Platform());
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    /// <summary>Eine Test-Plattform, deren Senden hängt, bis es abgebrochen wird (wie ein Drucker, der nicht antwortet).</summary>
    private sealed class HangingPlatform : IPlatform, IPrinterProvider
    {
        public string Name => "Test";

        public IPrinterProvider Printers => this;

        public bool IsSupported => true;

        public string? UnsupportedReason => null;

        public string? DefaultPrinterName => "Hängt";

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Cancelled { get; private set; }

        public IReadOnlyList<SystemPrinter> List() => [new("Hängt", true, null)];

        public async Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
        {
            Started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Schliessen_waehrend_des_Testetiketts_fragt_wie_beim_Drucken_und_bricht_ab(bool stop)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var platform = new HangingPlatform();
            state.Platform = () => platform;
            var printer = new PrinterDefinition("s1", "Hängt", PrinterKind.System, "Hängt", 203);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = printer.Id });
            var notices = new List<(NoticeKind Kind, string Text)>();
            state.Notice += (kind, text) => notices.Add((kind, text));
            var window = new MainWindow(state);
            window.Show();
            int asked = 0;
            window.ConfirmStopWork = () =>
            {
                asked++;
                return Task.FromResult(stop);
            };
            bool closed = false;
            window.Closed += (_, _) => closed = true;
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                page.Clock = new FixedClock(Now);
                Dispatcher.UIThread.RunJobs();
                var test = page.PrintTestAsync("s1");
                await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(state.IsWorking);
                Assert.False(Assert.Single(page.Cards).TestButton.IsEnabled);

                // Drucken auf der Seite Drucken und das Testetikett laufen nebeneinander: beide angemeldet, keines verdrängt
                using (var other = state.BeginWork(() => Task.CompletedTask))
                {
                    Assert.True(state.IsWorking);
                }
                Assert.True(state.IsWorking);

                window.Close();
                Assert.False(closed); // erst fragen
                for (int i = 0; i < 500 && asked == 0; i++)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(10);
                }
                Assert.Equal(1, asked);
                if (stop)
                {
                    for (int i = 0; i < 500 && !closed; i++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        await Task.Delay(10);
                    }
                    Assert.True(closed);
                    Assert.True(platform.Cancelled);
                    Assert.True(test.IsCompleted);
                    Assert.False(state.IsWorking);
                    Assert.Contains(notices, n => n.Kind == NoticeKind.Warning && n.Text == PrinterStrings.Printers_TestCancelled);
                }
                else
                {
                    // Nein: das Fenster bleibt offen, das Testetikett läuft weiter
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(closed);
                    Assert.False(platform.Cancelled);
                    Assert.True(state.IsWorking);
                    await state.StopWorkAsync();
                    await test;
                    Assert.True(platform.Cancelled);
                    Assert.False(state.IsWorking);
                }
            }
            finally
            {
                if (!closed) window.CloseDiscarding();
            }
        });
    }

    /// <summary>Plattform nur für Tests: Liste nach Vorgabe, Senden landet im Speicher.</summary>
    internal sealed class FakePlatform : IPlatform
    {
        public string Name => "Test";

        public FakePrinters Provider { get; } = new();

        IPrinterProvider IPlatform.Printers => Provider;
    }

    internal sealed class FakePrinters : IPrinterProvider
    {
        public IReadOnlyList<SystemPrinter> Queues { get; set; } = [];

        public bool Supported { get; set; } = true;

        public string? Reason { get; set; }

        public int ListCalls { get; private set; }

        public Exception? Failure { get; set; }

        public string? Queue { get; private set; }

        public byte[]? Data { get; private set; }

        public bool IsSupported => Supported;

        public string? UnsupportedReason => Reason;

        public string? DefaultPrinterName => Queues.FirstOrDefault(q => q.IsDefault)?.Name;

        public IReadOnlyList<SystemPrinter> List()
        {
            ListCalls++;
            return Queues;
        }

        public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
        {
            if (Failure is not null) return Task.FromException(Failure);
            Queue = queueName;
            Data = data;
            return Task.CompletedTask;
        }
    }
}
