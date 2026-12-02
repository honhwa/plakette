// SPDX-License-Identifier: MIT
namespace Plakette.Core.Devices.Usb;

/// <summary>
/// Ein Drucker am USB, wie das System ihn als Geräteschnittstelle der Klasse USB-Drucker meldet (Spezifikation 0.3 §7 C17;
/// Windows: <c>GUID_DEVINTERFACE_USBPRINT</c> von usbprint.sys).
/// </summary>
/// <param name="Path">Pfad der Geräteschnittstelle (zum Öffnen); nur für die Plattform, nie in Meldungen.</param>
/// <param name="VendorId">Hersteller-Kennung des USB-Geräts (Brother: <c>04F9h</c>); 0 = unbekannt.</param>
/// <param name="ProductId">Produkt-Kennung des USB-Geräts; 0 = unbekannt.</param>
/// <param name="Port">Anschluss, an dem die Warteschlangen des Systems das Gerät führen (z. B. „USB001“); null = unbekannt.</param>
/// <param name="Description">Bezeichnung, die das Gerät selbst meldet (z. B. „PT-P710BT“); null = keine.</param>
public sealed record UsbPrinterDevice(string Path, int VendorId, int ProductId, string? Port, string? Description);

/// <summary>
/// Eine offene Verbindung zu einem USB-Drucker (Spezifikation 0.3 §7 C17): Daten schreiben, Antworten des Druckers lesen.
/// Beide Aufrufe beachten den Abbruch über das Token; Zeitlimits setzt der Aufrufer darüber.
/// </summary>
public interface IUsbPrinterConnection : IDisposable
{
    /// <summary>Schreibt alle Bytes an den Drucker.</summary>
    /// <exception cref="IOException">Schreiben gescheitert (Gerät getrennt, Fehler des Treibers).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> wurde abgebrochen.</exception>
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);

    /// <summary>Liest, was der Drucker gesendet hat; 0 = gerade nichts da (der Aufrufer fragt später noch einmal).</summary>
    /// <exception cref="IOException">Lesen gescheitert.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> wurde abgebrochen.</exception>
    Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);
}

/// <summary>
/// Direkter Zugang zu Druckern am USB, am Druckdienst des Systems vorbei (Spezifikation 0.3 §7 C17). Eine Plattform bietet
/// ihn an, indem ihr <see cref="Platform.IPrinterProvider"/> diese Schnittstelle zusätzlich umsetzt (Windows); sonst gibt
/// es den direkten Weg nicht.
/// </summary>
public interface IUsbPrinterAccess
{
    /// <summary>Die angeschlossenen USB-Drucker (nur aufzählen, kein Gerät wird geöffnet). Wirft nie; bei einem Problem leer.</summary>
    IReadOnlyList<UsbPrinterDevice> ListUsbPrinters();

    /// <summary>Der Anschluss einer Warteschlange des Systems (z. B. „USB001“); null = unbekannt bzw. keine solche Warteschlange.</summary>
    string? QueuePort(string queueName);

    /// <summary>Öffnet das Gerät zum Lesen und Schreiben.</summary>
    /// <exception cref="IOException">Gerät nicht vorhanden oder belegt (Meldung des Systems).</exception>
    IUsbPrinterConnection OpenUsbPrinter(UsbPrinterDevice device);
}
