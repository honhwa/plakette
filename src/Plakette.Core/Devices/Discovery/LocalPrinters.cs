// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Devices.Usb;
using Plakette.Core.Platform;
using Plakette.Core.Printing.Languages;

namespace Plakette.Core.Devices.Discovery;

/// <summary>Ein Drucker an diesem Rechner: eine Warteschlange des Systems und bzw. oder ein Gerät am USB.</summary>
/// <param name="QueueName">Name der Warteschlange; null = ein USB-Drucker ohne Warteschlange (lässt sich nicht einrichten).</param>
/// <param name="Port">Anschluss der Warteschlange bzw. des Geräts (z. B. „USB001“); null = unbekannt.</param>
/// <param name="Device">Das Gerät am USB-Anschluss der Warteschlange (nur mit direktem USB-Zugang, Windows); null = keins.</param>
/// <param name="DriverName">Treiber der Warteschlange bzw. ihre Beschreibung; null = unbekannt.</param>
/// <param name="Model">Modell laut Treiber; null = unbekannt.</param>
/// <param name="IsDefault">Standarddrucker des Systems.</param>
public sealed record LocalPrinter(string? QueueName, string? Port, UsbPrinterDevice? Device, string? DriverName, string? Model, bool IsDefault)
{
    /// <summary>Hängt der Drucker am USB (Gerät gefunden oder Warteschlange an einem USB-Anschluss)?</summary>
    public bool IsUsb => Device is not null || BrotherPtUsb.UsbPort(Port) is not null;

    /// <summary>Hersteller-Kennung Brother am USB (Brother-Handbuch Anhang A „USB Specifications“).</summary>
    private const int BrotherVendorId = BrotherPtUsb.VendorId;

    /// <summary>Belege für den Sprachvorschlag: Treibername, Modell, Bezeichnung des Geräts und Hersteller nach der USB-Kennung.</summary>
    public PrinterEvidence Evidence
    {
        get
        {
            var descriptions = new List<EvidenceText>();
            if (!string.IsNullOrWhiteSpace(Model)) descriptions.Add(new EvidenceText(Model.Trim(), EvidenceSource.Driver));
            if (!string.IsNullOrWhiteSpace(Device?.Description)) descriptions.Add(new EvidenceText(Device.Description.Trim(), EvidenceSource.Driver));
            var manufacturers = Device?.VendorId == BrotherVendorId ? [new EvidenceText("Brother", EvidenceSource.Driver)] : new List<EvidenceText>();
            return new PrinterEvidence { DriverName = string.IsNullOrWhiteSpace(DriverName) ? null : DriverName.Trim(), Descriptions = descriptions, Manufacturers = manufacturers };
        }
    }

    /// <summary>Vorgeschlagene Sprache und Profil (<see cref="LanguageSuggestion"/>).</summary>
    public Suggestion Suggestion => LanguageSuggestion.Suggest(Evidence);

    /// <summary>Hersteller laut Herstellertabelle; null = unbekannt.</summary>
    public string? Manufacturer => LanguageSuggestion.FindManufacturer(Evidence)?.Entry.Name;
}

/// <summary>
/// Einrichtung durch die KI: die Drucker an diesem Rechner – die Warteschlangen des Systems (Windows-Druckdienst, CUPS) und,
/// wo die Plattform den direkten USB-Weg kennt (Windows, <see cref="IUsbPrinterAccess"/>), die Geräte am USB. Ein Gerät,
/// das zu einer Warteschlange gehört, steht bei ihr; eines ohne Warteschlange kommt einzeln (es lässt sich erst einrichten,
/// wenn das System eine Warteschlange hat). Es wird nur aufgezählt, kein Gerät geöffnet; wirft nie.
/// </summary>
public static class LocalPrinters
{
    /// <summary>Alle Drucker an diesem Rechner (bei einem Problem die übrigen bzw. eine leere Liste).</summary>
    public static IReadOnlyList<LocalPrinter> List(IPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        var provider = platform.Printers;
        var usb = provider as IUsbPrinterAccess;
        IReadOnlyList<SystemPrinter> queues = [];
        IReadOnlyList<UsbPrinterDevice> devices = [];
        try
        {
            if (provider.IsSupported) queues = provider.List();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            Trace.TraceWarning($"Plakette: Warteschlangen nicht lesbar: {ex.Message}");
        }
        if (usb is not null) devices = usb.ListUsbPrinters();
        var used = new HashSet<UsbPrinterDevice>();
        var result = new List<LocalPrinter>();
        foreach (var queue in queues)
        {
            string? port = null, driver = queue.Description, model = null;
            try
            {
                port = usb?.QueuePort(queue.Name);
                if (provider is IPrinterDriverSettings settings && settings.DriverInfo(queue.Name) is { } info)
                {
                    driver = info.DriverName ?? driver;
                    model = info.Model;
                    port ??= info.Port;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                Trace.TraceWarning($"Plakette: Angaben zur Warteschlange „{queue.Name}“ nicht lesbar: {ex.Message}");
            }
            var usbPort = BrotherPtUsb.UsbPort(port);
            var device = usbPort is null ? null : devices.FirstOrDefault(d => !used.Contains(d) && BrotherPtUsb.UsbPort(d.Port) == usbPort);
            if (device is not null) used.Add(device);
            result.Add(new LocalPrinter(queue.Name, port, device, driver, model, queue.IsDefault));
        }
        foreach (var device in devices.Where(d => !used.Contains(d)))
            result.Add(new LocalPrinter(null, device.Port, device, null, null, false));
        return result;
    }
}
