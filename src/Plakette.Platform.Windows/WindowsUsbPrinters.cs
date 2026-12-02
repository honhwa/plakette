// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Plakette.Core.Devices.Usb;

namespace Plakette.Platform.Windows;

/// <summary>
/// Spezifikation 0.3 §7 C17: USB-Drucker unter Windows ohne Spooler. Aufzählen über die SetupAPI mit der Geräteschnittstelle
/// <c>GUID_DEVINTERFACE_USBPRINT</c> ({28d78fad-5a12-11d1-ae5b-0000f803a8c2}, Microsoft-Doku „GUID_DEVINTERFACE_USBPRINT“,
/// registriert von usbprint.sys), Öffnen mit <c>CreateFileW</c> auf den Pfad der Schnittstelle, Lesen und Schreiben mit
/// <c>ReadFile</c>/<c>WriteFile</c> (überlappend, abbrechbar). Kein Treiber, kein Druckdienst, keine Fremdsoftware.
/// </summary>
/// <remarks>
/// Den Anschluss („USB001“) einer Schnittstelle lesen wir aus ihrem Registrierungsschlüssel (Werte „Base Name“ und „Port
/// Number“), den der USB-Anschlussmonitor des Systems für die Namen seiner Anschlüsse nutzt. Diese Lesart ist an Hardware zu
/// prüfen (Hardware-Prüfplan §16); passt sie nicht, findet Plakette das Gerät nicht und meldet es – es wird nie ein anderes
/// Gerät geöffnet.
/// </remarks>
internal static unsafe partial class WindowsUsbPrinters
{
    /// <summary>GUID_DEVINTERFACE_USBPRINT.</summary>
    internal static readonly Guid UsbPrintInterface = new("28d78fad-5a12-11d1-ae5b-0000f803a8c2");

    /// <summary>
    /// Nur Tests: Öffnen echter Geräte gesperrt (die Testbibliothek setzt das beim Laden, damit kein Test je an den echten
    /// Drucker am USB schreibt). Aufzählen bleibt erlaubt.
    /// </summary>
    internal static volatile bool OpenBlocked;

    /// <summary>Alle vorhandenen Schnittstellen der Klasse USB-Drucker; bei einem Problem leer.</summary>
    public static IReadOnlyList<UsbPrinterDevice> List()
    {
        var result = new List<UsbPrinterDevice>();
        var guid = UsbPrintInterface;
        nint set = SetupDiGetClassDevs(&guid, null, 0, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == -1)
        {
            Trace.TraceWarning($"Plakette: SetupDiGetClassDevsW fehlgeschlagen, Fehler {Marshal.GetLastPInvokeError()}");
            return result;
        }
        try
        {
            for (uint index = 0; ; index++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)sizeof(SP_DEVICE_INTERFACE_DATA) };
                if (!SetupDiEnumDeviceInterfaces(set, null, &guid, index, &data)) break;
                var info = new SP_DEVINFO_DATA { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
                if (DevicePath(set, &data, &info) is not { } path) continue;
                var (vendor, product) = Ids(path);
                result.Add(new UsbPrinterDevice(path, vendor, product, PortName(set, &data), Description(set, &info)));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return result;
    }

    /// <summary>Öffnet das Gerät (lesen und schreiben, überlappend).</summary>
    /// <exception cref="IOException">Nicht vorhanden oder belegt (Text des Systems mit Fehlercode).</exception>
    public static IUsbPrinterConnection Open(UsbPrinterDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (OpenBlocked) throw new InvalidOperationException("Plakette: Öffnen echter USB-Geräte ist in den Tests gesperrt.");
        var handle = CreateFile(device.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, 0);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new IOException(string.Format(CultureInfo.CurrentCulture, "{0} ({1})", Marshal.GetPInvokeErrorMessage(error), error));
        }
        try
        {
            return new Connection(new FileStream(handle, FileAccess.ReadWrite, 0, isAsync: true));
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Anschluss einer Warteschlange aus der Registrierung (ohne Druckdienst lesbar); null = unbekannt.</summary>
    public static string? QueuePortFromRegistry(string queueName)
    {
        // Verbindungen („\\server\drucker“) und leere Namen haben hier keinen Schlüssel
        if (string.IsNullOrWhiteSpace(queueName) || queueName.Contains('\\', StringComparison.Ordinal)) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers\" + queueName);
            return key?.GetValue("Port") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Trace.TraceWarning($"Plakette: Anschluss von „{queueName}“ nicht in der Registrierung lesbar: {ex.Message}");
            return null;
        }
    }

    /// <summary>Hersteller- und Produkt-Kennung aus dem Pfad („…usb#vid_04f9&amp;pid_20af#…“); 0, wenn nicht enthalten.</summary>
    internal static (int Vendor, int Product) Ids(string path)
    {
        var match = IdPattern().Match(path ?? "");
        if (!match.Success) return (0, 0);
        return (int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    /// <summary>Anschlussname aus „Base Name“ und „Port Number“ (z. B. „USB“ und 1 → „USB001“); null, wenn etwas fehlt.</summary>
    internal static string? Port(string? baseName, object? number) =>
        string.IsNullOrWhiteSpace(baseName) || number is not int n || n < 0 ? null
        : baseName.Trim().ToUpperInvariant() + n.ToString("000", CultureInfo.InvariantCulture);

    [GeneratedRegex("vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    private static string? DevicePath(nint set, SP_DEVICE_INTERFACE_DATA* data, SP_DEVINFO_DATA* info)
    {
        SetupDiGetDeviceInterfaceDetail(set, data, null, 0, out uint needed, null);
        if (needed < 8 || needed > 64 * 1024) return null;
        var buffer = (byte*)NativeMemory.AllocZeroed(needed);
        try
        {
            // cbSize der festen Struktur: 8 unter 64 Bit, 6 unter 32 Bit (DWORD plus ein WCHAR, ausgerichtet)
            *(uint*)buffer = IntPtr.Size == 8 ? 8u : 6u;
            if (!SetupDiGetDeviceInterfaceDetail(set, data, buffer, needed, out _, info)) return null;
            return new string((char*)(buffer + 4));
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }

    private static string? PortName(nint set, SP_DEVICE_INTERFACE_DATA* data)
    {
        nint key = SetupDiOpenDeviceInterfaceRegKey(set, data, 0, KEY_READ);
        if (key == -1 || key == 0) return null;
        try
        {
            using var registry = RegistryKey.FromHandle(new SafeRegistryHandle(key, ownsHandle: true));
            return Port(registry.GetValue("Base Name") as string, registry.GetValue("Port Number"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trace.TraceWarning($"Plakette: Anschluss einer USB-Druckerschnittstelle nicht lesbar: {ex.Message}");
            return null;
        }
    }

    /// <summary>Die Bezeichnung, die das Gerät selbst meldet (DEVPKEY_Device_BusReportedDeviceDesc); null = keine.</summary>
    private static string? Description(nint set, SP_DEVINFO_DATA* info)
    {
        var key = new DEVPROPKEY { fmtid = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), pid = 4 };
        var buffer = stackalloc byte[512];
        if (!SetupDiGetDeviceProperty(set, info, &key, out uint type, buffer, 512, out uint size, 0) || type != DEVPROP_TYPE_STRING || size < 2) return null;
        var text = new string((char*)buffer, 0, (int)(size / 2)).TrimEnd('\0').Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Verbindung über einen FileStream auf dem Gerät (überlappende Ein-/Ausgabe, Abbruch über CancelIoEx).</summary>
    private sealed class Connection(FileStream stream) : IUsbPrinterConnection
    {
        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct) => stream.WriteAsync(data, ct).AsTask();

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) => stream.ReadAsync(buffer, ct).AsTask();

        public void Dispose() => stream.Dispose();
    }

    // ---------- Win32 ----------
    private const uint DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
    private const uint KEY_READ = 0x20019;
    private const uint DEVPROP_TYPE_STRING = 0x12;
    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x1, FILE_SHARE_WRITE = 0x2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public nuint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public nuint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    private static partial nint SetupDiGetClassDevs(Guid* classGuid, char* enumerator, nint parent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInterfaces(nint set, SP_DEVINFO_DATA* info, Guid* interfaceGuid, uint index, SP_DEVICE_INTERFACE_DATA* data);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceInterfaceDetail(nint set, SP_DEVICE_INTERFACE_DATA* data, byte* detail, uint size, out uint required, SP_DEVINFO_DATA* info);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    private static partial nint SetupDiOpenDeviceInterfaceRegKey(nint set, SP_DEVICE_INTERFACE_DATA* data, uint reserved, uint samDesired);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceProperty(nint set, SP_DEVINFO_DATA* info, DEVPROPKEY* key, out uint type, byte* buffer, uint size, out uint required, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint set);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
}

/// <summary>Spezifikation 0.3 §7 C17: Die Warteschlangen unter Windows bieten den direkten Weg zu USB-Druckern an.</summary>
public sealed partial class WindowsPrinters : IUsbPrinterAccess
{
    /// <inheritdoc/>
    public IReadOnlyList<UsbPrinterDevice> ListUsbPrinters() => WindowsUsbPrinters.List();

    /// <inheritdoc/>
    /// <remarks>Erst aus der Registrierung (geht auch, wenn der Druckdienst steht), sonst über den Druckdienst.</remarks>
    public string? QueuePort(string queueName) =>
        WindowsUsbPrinters.QueuePortFromRegistry(queueName) ?? DriverInfo(queueName)?.Port;

    /// <inheritdoc/>
    public IUsbPrinterConnection OpenUsbPrinter(UsbPrinterDevice device) => WindowsUsbPrinters.Open(device);
}
