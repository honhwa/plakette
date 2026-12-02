<sub><a href="../README.md">Plakette</a> › <a href="../README.md#documentation">Documentation</a> › <a href="development.md">Development</a> › Platform architecture</sub>

# Platform architecture

Plakette runs on Windows, Linux and macOS with one Avalonia UI. Almost everything – model, file format, label data, barcodes, rendering, ZPL, the print service with its network and file transports, settings and languages – lives in the platform-neutral core. Only two things depend on the operating system: **listing the print queues** and **sending raw data to a queue**. This note describes that split.

## Project layout

| Project | Target framework | Contents |
| --- | --- | --- |
| `src/Plakette.Core` | `net10.0` | Model, label data, file format, barcodes (ZXingCpp), layout and renderer (SkiaSharp, embedded Inter fonts), ZPL writer, print service with network and file transport, settings, languages and all language files, and the **platform interfaces** (`Plakette.Core.Platform`). No P/Invoke, no process starts. |
| `src/Plakette.Platform.Windows` | `net10.0-windows10.0.19041.0` | `WindowsPlatform`: queues through the print spooler (`EnumPrintersW` level 2 for local and connected printers, `GetDefaultPrinterW`) and RAW jobs (`OpenPrinterW`, `StartDocPrinterW` with data type `RAW`, `WritePrinter`, `AbortPrinter` on failure), P/Invoke with `LibraryImport`. Before every job it asks the service manager whether the *Print Spooler* service runs (read only) and reports a stopped or crashed service – also the RPC errors 1722/1726/1727/1753 – with one clear message instead of the raw error. It also offers the direct way to USB printers without the spooler (`IUsbPrinterAccess`, `WindowsUsbPrinters`): the device interfaces `GUID_DEVINTERFACE_USBPRINT` are listed with the SetupAPI (read only), the port of a queue is read from the registry, and a device is opened with `CreateFileW` and written and read with overlapped I/O; the core uses it for Brother P-touch (`BrotherPtUsb`). |
| `src/Plakette.Platform.Linux` | `net10.0` | `LinuxPlatform` and the shared CUPS code: `CupsPrinters` (lists with `lpstat`, sends with `lp`), `CupsOutput` (pure parsing and argument logic), `ICommandRunner`/`ProcessCommandRunner`. Also brings `SkiaSharp.NativeAssets.Linux`. See [CUPS on Linux and macOS](platform-linux.md). |
| `src/Plakette.Platform.MacOS` | `net10.0` | `MacOSPlatform`: the same CUPS code, referenced from the Linux project. |
| `src/Plakette` | `net10.0;net10.0-windows10.0.19041.0` | The Avalonia 12 app and the command line. The Windows target references `Plakette.Platform.Windows`, the `net10.0` target the Linux and macOS projects; `Program.CreatePlatform()` picks one with `OperatingSystem.IsXxx()` and calls `PlakettePlatform.Use(...)`. A runtime identifier selects the target (`-r win-x64` → Windows, anything else → `net10.0`). |
| `tests/Plakette.Tests` | `net10.0-windows10.0.19041.0;net10.0` | Windows TFM: all tests. `net10.0`: everything that does not need Windows, including the headless UI tests; runs on every OS. |

`Plakette.Core` grants `InternalsVisibleTo` to the app, the tests and the three platform assemblies.

## Selecting the platform

```csharp
// App start (no reflection):
PlakettePlatform.Use(new WindowsPlatform());   // or LinuxPlatform / MacOSPlatform

// Anywhere else:
IPlatform p = PlakettePlatform.Current;
```

If nothing was set, `PlakettePlatform.Current` loads `Plakette.Platform.Windows|Linux|MacOS` (by `OperatingSystem.IsXxx()`) and instantiates the type named by its `[assembly: PlakettePlatform(typeof(...))]` attribute. If that fails, it falls back to `UnsupportedPlatform`: no system queues – network printers, files, the designer and the command line still work.

The app also has a hook of its own, `AppState.Platform`, which the pages *Print* and *Printers* use to reach the queues. In `--screenshots` it returns a demo platform with two invented queues that never send; tests plug in fakes there, so no test can reach a real queue.

## Interfaces (`Plakette.Core.Platform`)

```csharp
public interface IPlatform { string Name { get; } IPrinterProvider Printers { get; } }

public interface IPrinterProvider
{
    bool IsSupported { get; }
    string? UnsupportedReason { get; }
    IReadOnlyList<SystemPrinter> List();
    string? DefaultPrinterName { get; }
    Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct);
}

public sealed record SystemPrinter(string Name, bool IsDefault, string? Description);
```

| Member | Contract |
| --- | --- |
| `IsSupported` | Windows: always true. CUPS: true once `lp` and `lpstat` are found. |
| `UnsupportedReason` | Without support the reason (e.g. *System queues on Linux need CUPS …*); with support the problem of the last `List()` call (spooler error with code, `lpstat` error, timeout, CUPS service not running), otherwise null. |
| `List()` | Never throws: problems give an empty list and a reason. Windows: without duplicates, sorted, `Description` = driver name (otherwise the comment). CUPS: `Description` is null. |
| `SendRawAsync` | Sends the bytes unchanged. Errors as `IOException` with a message in the UI language; without support a failed task with `NotSupportedException(reason)`; cancellation as `OperationCanceledException` with the caller's token. |

All human-readable text returned by a backend comes from the language files (`PrinterStrings`) and is therefore in the UI language. Network printing (`NetworkTransport`, `TcpClient`) and file output (`FileTransport`, atomic) are not platform-specific and live in the core.

### Raster printing and printer drivers

A backend's printer provider can also implement two optional interfaces; the core checks for them with `is` and reports a translated message otherwise.

| Interface | Windows | Linux, macOS (CUPS) |
| --- | --- | --- |
| `IRasterPrinterProvider.PrintRasterAsync(queue, RasterDocument, ct)` | GDI: `CreateDCW` with the queue's DEVMODE (paper size or custom size in 0.1 mm, duplex; stored driver settings of the same driver), `StretchDIBits` per page from the paper edge | PDF with the exact page size (SkiaSharp) on stdin of `lp -d … -o media=… -o sides=… -o print-scaling=none`, plus stored CUPS options |
| `IPrinterDriverSettings` | `DriverInfo` (driver, driver file, port), `ShowDialog` (`DocumentPropertiesW` with prompt → DEVMODE), `ShowPrinterProperties` (`PrinterProperties`) | `DriverInfo` from `lpoptions -p` (make and model, device URI), `Options` from `lpoptions -p … -l`; no dialog |

Printer languages (`Printing/Languages`), TLS printing, serial ports (System.IO.Ports), the ZPL query and the printer search (TCP, mDNS, SNMP) are not platform-specific and live in the core (`Devices/`).

## Paths

`Plakette.Core.Settings.AppPaths` decides where per-user files live; `SettingsStore.DefaultPath` uses it.

| OS | Settings (`einstellungen.json`) |
| --- | --- |
| Windows | `%LocalAppData%\Plakette` |
| Linux | `$XDG_CONFIG_HOME/plakette` (default `~/.config/plakette`) |
| macOS | `~/Library/Application Support/Plakette` |

## Adding to a backend

- Changes to the interfaces in `src/Plakette.Core/Platform` affect all three backends and `UnsupportedPlatform`; keep them additive.
- Do not add operating-system calls to the core – it must stay testable on every OS.
- Logic that can be tested without the system (parsing `lpstat` output, building `lp` arguments) belongs in pure functions (`CupsOutput`); tests that need a real system skip themselves elsewhere (`TestSupport/*FactAttribute`).

---

<p align="center"><sub>
<a href="development.md">Development</a> · <b>Platform architecture</b> · <a href="platform-linux.md">CUPS on Linux and macOS</a><br>
<a href="../README.md">← Back to Plakette</a>
</sub></p>
