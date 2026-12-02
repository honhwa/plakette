// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Plakette.Core.Devices.Discovery;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Pages;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>
/// Spezifikation 0.3 §7 C6 Abnahme 4 ohne Bildschirm: gefundener Drucker → Vorschlag mit Begründung → „Hinzufügen“ setzt
/// Sprache und Profil; ein bestehender Drucker bleibt unverändert. Nur Simulatoren auf 127.0.0.1.
/// </summary>
public sealed class DiscoveryUiTests
{
    private static void WithPage(Func<AppState, PrintersPage, Task> test, IReadOnlyList<PrinterDefinition> printers, bool snmp,
        PrintersUiTests.FakePlatform? platform = null)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var fake = platform ?? new PrintersUiTests.FakePlatform();
            state.Platform = () => fake;
            state.UpdateSettings(s => s with { Printers = printers.ToArray(), DefaultPrinterId = null, DiscoverySnmp = snmp, DiscoveryMdns = false });
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                await page.LoadQueuesAsync();
                Dispatcher.UIThread.RunJobs();
                await test(state, page);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    private static string? RowText(Grid row, string tag) =>
        ((StackPanel)row.Children[0]).Children.OfType<TextBlock>().FirstOrDefault(t => Equals(t.Tag, tag))?.Text;

    /// <summary>Klickt „Hinzufügen“ in einer Ergebniszeile (die Verdrahtung der Zeile wird mitgeprüft).</summary>
    private static void ClickAdd(Grid row) => row.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static SnmpSimulator CabAgent() => new(new Dictionary<string, string>
    {
        [SnmpQuery.SysDescr] = "cab Beispiel 4/300",
        [SnmpQuery.SysName] = "HALLE-1",
        [SnmpQuery.SysObjectId] = "oid:1.3.6.1.4.1.15865.1",
    });

    [Fact]
    public void Gefundener_Drucker_mit_Vorschlag_wird_mit_Sprache_und_Profil_hinzugefuegt()
    {
        using var raw = new RawPortSimulator();
        using var snmp = CabAgent();
        WithPage(async (state, page) =>
        {
            page.DiscoveryAddresses = [IPAddress.Loopback];
            page.DiscoveryPort = raw.Port;
            page.DiscoverySnmpPort = snmp.Port;
            page.DiscoverySnmpTimeout = DiscoveryIdentityTests.SnmpWait;
            await page.DiscoverAsync();
            var found = Assert.Single(page.Discovered);
            var row = Assert.Single(page.DiscoveryRows);
            var suggestion = found.Suggestion;
            var expected = string.Format(CultureInfo.CurrentCulture, DiscoveryStrings.Discovery_Ui_Suggestion,
                LanguageSuggestion.DisplayName(suggestion),
                string.Format(CultureInfo.CurrentCulture, DiscoveryStrings.Discovery_Reason_Manufacturer, "cab", DiscoveryStrings.Discovery_Source_Snmp));
            Assert.Equal(expected, RowText(row, PrintersPage.SuggestionTag));
            // Ein Beleg lag vor, ~HI ging trotzdem nicht hinaus (cab ist JScript); der Hinweis fehlt, weil es einen Beleg gibt
            Assert.Null(RowText(row, PrintersPage.NotQueriedTag));
            Assert.Equal("", raw.Received);

            ClickAdd(row);
            var added = Assert.Single(state.Settings.Printers);
            Assert.Equal((PrinterKind.Network, $"127.0.0.1:{raw.Port}", "HALLE-1"), (added.Kind, added.Address, added.Name));
            Assert.Equal((PrinterLanguage.Jscript, "jscript-4in"), (added.Language, added.ProfileId));
        }, [], snmp: true);
    }

    [Fact]
    public void Ohne_Beleg_Hinweis_Kennung_nicht_abgefragt()
    {
        using var raw = new RawPortSimulator();
        WithPage(async (state, page) =>
        {
            page.DiscoveryAddresses = [IPAddress.Loopback];
            page.DiscoveryPort = raw.Port;
            await page.DiscoverAsync();
            var row = Assert.Single(page.DiscoveryRows);
            Assert.Equal(DiscoveryStrings.Discovery_Ui_NotQueried, RowText(row, PrintersPage.NotQueriedTag));
            Assert.Contains(DiscoveryStrings.Discovery_Reason_None, RowText(row, PrintersPage.SuggestionTag), StringComparison.Ordinal);
            Assert.Equal("", raw.Received);
            ClickAdd(row);
            var added = Assert.Single(state.Settings.Printers);
            Assert.Equal((PrinterLanguage.Zpl, (string?)null), (added.Language, added.ProfileId));
        }, [], snmp: false);
    }

    [Fact]
    public void Bestehender_Drucker_bleibt_unveraendert()
    {
        using var raw = new RawPortSimulator();
        using var snmp = CabAgent();
        var existing = new PrinterDefinition("lager", "Lager alt", PrinterKind.Network, $"127.0.0.1:{(raw.Port)}") { Language = PrinterLanguage.Zpl, ProfileId = "zpl-4in" };
        WithPage(async (state, page) =>
        {
            page.DiscoveryAddresses = [IPAddress.Loopback];
            page.DiscoveryPort = raw.Port;
            page.DiscoverySnmpPort = snmp.Port;
            page.DiscoverySnmpTimeout = DiscoveryIdentityTests.SnmpWait;
            var before = state.Settings.Printers.ToArray();
            await page.DiscoverAsync();
            var row = Assert.Single(page.DiscoveryRows);
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, DiscoveryStrings.Discovery_Ui_AlreadySetUp, "Lager alt"), RowText(row, PrintersPage.AlreadySetUpTag));
            ClickAdd(row);
            Assert.False(page.AddDiscovered(Assert.Single(page.Discovered)));
            Assert.Equal(before, state.Settings.Printers);
            Assert.Equal((PrinterLanguage.Zpl, "zpl-4in"), (state.Settings.Printers[0].Language, state.Settings.Printers[0].ProfileId));
        }, [existing], snmp: true);
    }

    [Fact]
    public void Ohne_Beleg_nennt_der_Hinweis_nur_den_ausgeschalteten_Weg()
    {
        // SNMP an, mDNS aus: der Agent kennt keinen Wert (Fehlerantwort), also kein Beleg → nur „mDNS einschalten“
        using var raw = new RawPortSimulator();
        using var snmp = new SnmpSimulator(new Dictionary<string, string>());
        WithPage(async (state, page) =>
        {
            page.DiscoveryAddresses = [IPAddress.Loopback];
            page.DiscoveryPort = raw.Port;
            page.DiscoverySnmpPort = snmp.Port;
            page.DiscoverySnmpTimeout = DiscoveryIdentityTests.SnmpWait;
            await page.DiscoverAsync();
            var row = Assert.Single(page.DiscoveryRows);
            Assert.Equal(DiscoveryStrings.Discovery_Ui_NotQueriedMdns, RowText(row, PrintersPage.NotQueriedTag));
            Assert.Equal("", raw.Received);
        }, [], snmp: true);
    }

    [Theory]
    [InlineData(false, false, "Discovery_Ui_NotQueried")]
    [InlineData(false, true, "Discovery_Ui_NotQueriedMdns")]
    [InlineData(true, false, "Discovery_Ui_NotQueriedSnmp")]
    [InlineData(true, true, null)]
    public void Hinweis_Kennung_nicht_abgefragt_je_Schalter(bool mdns, bool snmp, string? key)
    {
        var expected = key is null ? null : DiscoveryStrings.ResourceManager.GetString(key, DiscoveryStrings.Culture);
        Assert.Equal(expected, PrintersPage.NotQueriedHint(mdns, snmp));
    }

    /// <summary>
    /// Spezifikation 0.3 §7 C6 Nr. 7: Eine neue Systemwarteschlange bekommt Sprache und Profil über <see cref="LanguageSuggestion"/>
    /// aus ihrem Treiber (Treibernamen erfunden; die Test-Plattform liefert ihn als Beschreibung der Warteschlange).
    /// </summary>
    [Theory]
    // Hersteller cab → cab JScript mit seinem Profil statt ZPL
    [InlineData("cab Muster 4/300", PrinterLanguage.Jscript, "jscript-4in")]
    // Zebra-Treiber → ZPL, Standardprofil
    [InlineData("ZDesigner Muster-203dpi", PrinterLanguage.Zpl, null)]
    // Sprachname im Treiber
    [InlineData("Muster Etikett (EPL)", PrinterLanguage.Epl2, null)]
    // Kein Beleg → ZPL wie bisher, kein Profil
    [InlineData("Etikettentreiber", PrinterLanguage.Zpl, null)]
    [InlineData(null, PrinterLanguage.Zpl, null)]
    public void Systemwarteschlange_bekommt_Sprache_und_Profil_aus_dem_Treiber(string? driver, PrinterLanguage language, string? profile)
    {
        var platform = new PrintersUiTests.FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Etiketten Muster", false, driver)];
        WithPage((state, page) =>
        {
            AddOnlyQueue(page);
            var added = Assert.Single(state.Settings.Printers);
            Assert.Equal((PrinterKind.System, "Etiketten Muster"), (added.Kind, added.Address));
            Assert.Equal((language, profile), (added.Language, added.ProfileId));
            return Task.CompletedTask;
        }, [], snmp: false, platform);
    }

    /// <summary>Ein Treiberwort aus dem Sprachkatalog (§4.2, cab JScript ab C2) gilt auch für Systemwarteschlangen.</summary>
    [LanguageImplementedFact("jscript")]
    public void Systemwarteschlange_mit_Treiberwort_des_Katalogs()
    {
        var platform = new PrintersUiTests.FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Etiketten SQUIX", false, "SQUIX Muster 4/300")];
        WithPage((state, page) =>
        {
            AddOnlyQueue(page);
            Assert.Equal(PrinterLanguage.Jscript, Assert.Single(state.Settings.Printers).Language);
            return Task.CompletedTask;
        }, [], snmp: false, platform);
    }

    /// <summary>Wählt die einzige Warteschlange und klickt „Hinzufügen“.</summary>
    private static void AddOnlyQueue(PrintersPage page)
    {
        page.QueueBox.SelectedItem = page.QueueBox.Items.OfType<ComboBoxItem>().Single();
        page.AddSystemButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
