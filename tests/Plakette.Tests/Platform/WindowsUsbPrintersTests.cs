// SPDX-License-Identifier: MIT
#if PLAKETTE_WINDOWS
using Plakette.Core.Devices.Usb;
using Plakette.Core.Printing.Languages;
using Plakette.Platform.Windows;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Platform;

/// <summary>
/// Spezifikation 0.3 §7 C17 Nr. 1: die Windows-Anbindung des direkten USB-Wegs. Geprüft werden nur das Lesen von Pfad und
/// Anschluss, das Aufzählen (nur lesend, SetupAPI) und dass das Öffnen echter Geräte in den Tests gesperrt ist – kein Test
/// öffnet je ein Gerät oder schreibt an einen Drucker.
/// </summary>
public sealed class WindowsUsbPrintersTests
{
    [Theory]
    [InlineData(@"\\?\usb#vid_04f9&pid_20af#000f1a234567#{28d78fad-5a12-11d1-ae5b-0000f803a8c2}", 0x04F9, 0x20AF)]
    [InlineData(@"\\?\USB#VID_04F9&PID_2062#1#{28d78fad-5a12-11d1-ae5b-0000f803a8c2}", 0x04F9, 0x2062)]
    [InlineData(@"\\?\usbprint#brother#x", 0, 0)]
    public void Kennungen_aus_dem_Pfad_der_Schnittstelle(string path, int vendor, int product) =>
        Assert.Equal((vendor, product), WindowsUsbPrinters.Ids(path));

    [Theory]
    [InlineData("USB", 1, "USB001")]
    [InlineData("usb", 12, "USB012")]
    [InlineData("DOT4", 3, "DOT4003")]
    [InlineData(null, 1, null)]
    [InlineData("USB", null, null)]
    [InlineData("USB", -1, null)]
    public void Anschluss_aus_Basisname_und_Nummer(string? baseName, int? number, string? expected) =>
        Assert.Equal(expected, WindowsUsbPrinters.Port(baseName, number));

    [Fact]
    public void Schnittstelle_ist_die_der_USB_Drucker() =>
        // GUID_DEVINTERFACE_USBPRINT (Microsoft-Doku)
        Assert.Equal(new Guid("28d78fad-5a12-11d1-ae5b-0000f803a8c2"), WindowsUsbPrinters.UsbPrintInterface);

    [WindowsFact]
    public void Aufzaehlen_wirft_nie_und_liefert_nur_Schnittstellen_der_Klasse()
    {
        // Nur lesend (SetupAPI): kein Gerät wird geöffnet
        var devices = new WindowsPrinters(() => SpoolerState.Running).ListUsbPrinters();
        Assert.All(devices, d => Assert.Contains("28d78fad-5a12-11d1-ae5b-0000f803a8c2", d.Path, StringComparison.OrdinalIgnoreCase));
    }

    [WindowsFact]
    public void Unbekannte_Warteschlange_hat_keinen_Anschluss() =>
        Assert.Null(WindowsUsbPrinters.QueuePortFromRegistry("Plakette-gibt-es-nicht-" + Guid.NewGuid().ToString("N")));

    [WindowsFact]
    public void Oeffnen_echter_Geraete_ist_in_den_Tests_gesperrt()
    {
        Assert.True(WindowsUsbPrinters.OpenBlocked);
        var device = new UsbPrinterDevice(@"\\?\usb#vid_04f9&pid_20af#plakette-test#{28d78fad-5a12-11d1-ae5b-0000f803a8c2}", BrotherPtUsb.VendorId,
            BrotherPtUsb.ProductIdP710bt, "USB999", "PT-P710BT");
        Assert.Throws<InvalidOperationException>(() => new WindowsPrinters(() => SpoolerState.Running).OpenUsbPrinter(device));
    }
}
#endif
