// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Plakette.Core.Devices;
using Plakette.Core.Resources;
using Plakette.UI;
using Plakette.UI.Printers;

namespace Plakette.Tests.Ui;

/// <summary>
/// „Systemeinstellungen des Druckers“ unter macOS und Linux: nie die CUPS-Fehlerseite „Web Interface is Disabled“,
/// stattdessen die Angaben der Warteschlange und der Weg zu Drucker &amp; Scanner; die Weboberfläche nur, wenn sie läuft.
/// Alles mit Fakes – kein Netz, kein echter Drucker, kein <c>cupsctl</c>.
/// </summary>
public sealed class SystemPrinterSettingsUiTests
{
    private sealed class FakeDriver : IPrinterDriverSettings
    {
        public string DriverDataFormat => "cups-options";
        public bool HasDialog => false;
        public PrinterDriverInfo? DriverInfo(string queueName) =>
            new(queueName, "Xprinter XP-DT426B", null, "usb://Xprinter/XP-DT426B", "Xprinter XP-DT426B");
        public byte[]? ShowDialog(string queueName, byte[]? current, nint owner) => null;
        public bool ShowPrinterProperties(string queueName, nint owner) => false;
        public IReadOnlyList<DriverOption> Options(string queueName) =>
            [new DriverOption("PageSize", "Media Size", [new DriverChoice("w288h432", "4 x 6 in"), new DriverChoice("w288h288", "4 x 4 in")], "w288h432")];
    }

    private static Button? ButtonNamed(Window window, string name) =>
        window.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Name == name);

    /// <summary>Ersetzt die Wege nach außen für einen Test und stellt sie danach wieder her.</summary>
    private static async Task WithFakes(CupsWebState web, Func<List<string>, Task> test)
    {
        var probe = SystemPrinterSettings.Probe;
        var openWeb = SystemPrinterSettings.OpenWeb;
        var openMac = SystemPrinterSettings.OpenMacSettings;
        var show = SystemPrinterSettings.ShowWindow;
        var calls = new List<string>();
        SystemPrinterSettings.Probe = (_, _) => Task.FromResult(web);
        SystemPrinterSettings.OpenWeb = link => { calls.Add("web " + link.AbsoluteUri); return null; };
        SystemPrinterSettings.OpenMacSettings = () => { calls.Add("mac"); return null; };
        SystemPrinterSettings.ShowWindow = (_, _) => { calls.Add("window"); return Task.CompletedTask; };
        try { await test(calls); }
        finally
        {
            SystemPrinterSettings.Probe = probe;
            SystemPrinterSettings.OpenWeb = openWeb;
            SystemPrinterSettings.OpenMacSettings = openMac;
            SystemPrinterSettings.ShowWindow = show;
        }
    }

    [Theory]
    [InlineData(200, "<html><title>Web Interface is Disabled - CUPS</title></html>", "Disabled")]
    [InlineData(200, "<html><title>XP-DT426B - CUPS 2.4</title></html>", "Reachable")]
    [InlineData(404, "<html>Not Found</html>", "Unreachable")]
    [InlineData(403, null, "Unreachable")]
    public void Antwort_der_CUPS_Seite_wird_richtig_gedeutet(int status, string? body, string expected) =>
        Assert.Equal(Enum.Parse<CupsWebState>(expected), SystemPrinterSettings.Classify(status, body));

    [Theory]
    [InlineData(false, "Reachable", true)]
    [InlineData(false, "Disabled", false)]
    [InlineData(false, "Unreachable", false)]
    [InlineData(true, "Reachable", false)]
    [InlineData(true, "Disabled", false)]
    public void Weboberflaeche_nur_unter_Linux_und_nur_wenn_sie_laeuft(bool mac, string web, bool direct) =>
        Assert.Equal(direct, SystemPrinterSettings.OpensWebDirectly(mac, Enum.Parse<CupsWebState>(web)));

    [Fact]
    public void Knopf_heisst_ohne_Treiberdialog_Systemeinstellungen_des_Druckers()
    {
        Assert.Equal(DeviceStrings.Device_Ui_SystemSettings, SystemPrinterSettings.ButtonText(false).Text);
        Assert.Equal(DeviceStrings.Device_Ui_DriverProperties, SystemPrinterSettings.ButtonText(true).Text);
    }

    [Fact]
    public void Mac_mit_ausgeschalteter_Weboberflaeche_zeigt_Angaben_und_Drucker_und_Scanner() => UiSession.Run(() =>
        WithFakes(CupsWebState.Disabled, async calls =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var host = new Window();
            var window = await SystemPrinterSettings.ShowAsync(host, state, new FakeDriver(), "Versand", "XP_DT426B", mac: true);
            Assert.NotNull(window);
            Assert.Equal(["window"], calls);
            var texts = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains("XP_DT426B", texts);
            Assert.Contains("usb://Xprinter/XP-DT426B", texts);
            Assert.Contains("4 x 6 in", texts);
            Assert.Contains(DeviceStrings.Device_Sys_WebOff, texts);
            // Kein Link auf die Fehlerseite, dafür Drucker & Scanner
            Assert.Null(ButtonNamed(window, "OpenWeb"));
            ButtonNamed(window, "OpenMacSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(["window", "mac"], calls);
            Assert.Equal("x-apple.systempreferences:com.apple.Print-Scanner-Settings.extension", SystemPrinterSettings.MacPrinterSettings);
        }));

    [Fact]
    public void Linux_mit_laufender_Weboberflaeche_oeffnet_die_Seite_des_Druckers() => UiSession.Run(() =>
        WithFakes(CupsWebState.Reachable, async calls =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = await SystemPrinterSettings.ShowAsync(new Window(), state, new FakeDriver(), "Versand", "XP DT426B", mac: false);
            Assert.Null(window);
            Assert.Equal(["web http://localhost:631/printers/XP%20DT426B"], calls);
        }));

    [Fact]
    public void Linux_ohne_Weboberflaeche_erklaert_statt_zu_verlinken() => UiSession.Run(() =>
        WithFakes(CupsWebState.Unreachable, async calls =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = await SystemPrinterSettings.ShowAsync(new Window(), state, new FakeDriver(), "Versand", "XP_DT426B", mac: false);
            Assert.NotNull(window);
            Assert.Equal(["window"], calls);
            Assert.Null(ButtonNamed(window, "OpenWeb"));
            Assert.Null(ButtonNamed(window, "OpenMacSettings"));
            Assert.Contains(DeviceStrings.Device_Sys_WebUnreachable, window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        }));

    [Fact]
    public void Mac_mit_eingeschalteter_Weboberflaeche_bietet_beide_Wege() => UiSession.Run(() =>
    {
        var window = SystemPrinterSettings.Build(null, "Versand", "XP_DT426B", null, [], CupsWebState.Reachable, mac: true);
        Assert.NotNull(ButtonNamed(window, "OpenMacSettings"));
        Assert.NotNull(ButtonNamed(window, "OpenWeb"));
        Assert.Contains(DeviceStrings.Device_Sys_NoOptions, window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.Contains(DeviceStrings.Device_Sys_Unknown, window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
    });
}
