// SPDX-License-Identifier: MIT
using Plakette.Core.Resources;

namespace Plakette.Core.Platform;

/// <summary>
/// Plattform ohne Systemfunktionen: keine Warteschlangen. Gilt, wenn keine Plattform-Assembly gefunden wurde.
/// Gestalten, Speichern und Drucken über Netzwerk oder in eine Datei gehen trotzdem.
/// </summary>
public class UnsupportedPlatform : IPlatform
{
    /// <summary>Für ein unbekanntes System.</summary>
    public UnsupportedPlatform() : this(Strings.Core_Platform_UnknownSystem) { }

    /// <param name="name">Systemname für die Meldungen („Linux“, „macOS“ …).</param>
    public UnsupportedPlatform(string name)
    {
        Name = name;
        Printers = new UnsupportedPrinters(string.Format(System.Globalization.CultureInfo.CurrentCulture, PrinterStrings.Printers_Platform_Unsupported, name));
    }

    /// <inheritdoc/>
    public string Name { get; protected init; }

    /// <inheritdoc/>
    public IPrinterProvider Printers { get; protected init; }
}

/// <summary>Keine Warteschlangen: leere Liste, Senden scheitert mit dem Grund.</summary>
public sealed class UnsupportedPrinters(string reason) : IPrinterProvider
{
    /// <inheritdoc/>
    public bool IsSupported => false;

    /// <inheritdoc/>
    public string? UnsupportedReason => reason;

    /// <inheritdoc/>
    public IReadOnlyList<SystemPrinter> List() => [];

    /// <inheritdoc/>
    public string? DefaultPrinterName => null;

    /// <inheritdoc/>
    public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct) =>
        Task.FromException(new NotSupportedException(reason));
}
