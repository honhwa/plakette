// SPDX-License-Identifier: MIT
using Plakette.Core.Platform;
using Plakette.Platform.Linux;
using Plakette.Platform.MacOS;

[assembly: PlakettePlatform(typeof(MacOSPlatform))]

namespace Plakette.Platform.MacOS;

/// <summary>Plakette unter macOS.</summary>
public sealed class MacOSPlatform : IPlatform
{
    /// <inheritdoc/>
    public string Name => "macOS";

    /// <inheritdoc/>
    public IPrinterProvider Printers { get; } = new MacOSPrinters();
}

/// <summary>
/// Warteschlangen unter macOS: wie Linux über CUPS (lpstat -e, lpstat -d, lp -d … -o raw; Spezifikation §8). Die Logik
/// steht einmal für Linux und macOS in <see cref="CupsPrinters"/>
/// (Plakette.Platform.Linux).
/// </summary>
public sealed class MacOSPrinters : IPrinterProvider, Plakette.Core.Printing.Languages.Raster.IRasterPrinterProvider, Plakette.Core.Devices.IPrinterDriverSettings
{
    private readonly CupsPrinters _cups;

    /// <summary>Mit den Befehlen lp und lpstat des Systems.</summary>
    public MacOSPrinters() : this(new ProcessCommandRunner()) { }

    /// <summary>Mit einem eigenen Befehlsstarter (Tests).</summary>
    internal MacOSPrinters(ICommandRunner runner) => _cups = new CupsPrinters("macOS", runner);

    /// <inheritdoc/>
    public bool IsSupported => _cups.IsSupported;

    /// <inheritdoc/>
    public string? UnsupportedReason => _cups.UnsupportedReason;

    /// <inheritdoc/>
    public IReadOnlyList<SystemPrinter> List() => _cups.List();

    /// <inheritdoc/>
    public string? DefaultPrinterName => _cups.DefaultPrinterName;

    /// <inheritdoc/>
    public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct) =>
        _cups.SendRawAsync(queueName, data, jobName, ct);

    /// <inheritdoc/>
    public Task PrintRasterAsync(string queueName, Plakette.Core.Printing.Languages.Raster.RasterDocument document, CancellationToken ct) =>
        _cups.PrintRasterAsync(queueName, document, ct);

    /// <inheritdoc/>
    public string DriverDataFormat => _cups.DriverDataFormat;

    /// <inheritdoc/>
    public bool HasDialog => _cups.HasDialog;

    /// <inheritdoc/>
    public Plakette.Core.Devices.PrinterDriverInfo? DriverInfo(string queueName) => _cups.DriverInfo(queueName);

    /// <inheritdoc/>
    public byte[]? ShowDialog(string queueName, byte[]? current, nint owner) => _cups.ShowDialog(queueName, current, owner);

    /// <inheritdoc/>
    public bool ShowPrinterProperties(string queueName, nint owner) => _cups.ShowPrinterProperties(queueName, owner);

    /// <inheritdoc/>
    public IReadOnlyList<Plakette.Core.Devices.DriverOption> Options(string queueName) => _cups.Options(queueName);
}
