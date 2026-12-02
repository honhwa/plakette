// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

namespace Plakette.Platform.Windows;

/// <summary>Win32-Aufrufe des Druck-Spoolers (winspool.drv): Warteschlangen auflisten, Standard, Rohdaten senden.</summary>
internal static unsafe partial class Native
{
    private const string Winspool = "winspool.drv";

    // ---------- Fehlercodes ----------
    public const int ERROR_SUCCESS = 0;
    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_WRITE_FAULT = 29;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const int ERROR_INVALID_PRINTER_NAME = 1801;

    // ---------- Auflisten ----------
    public const uint PRINTER_ENUM_LOCAL = 0x00000002;
    public const uint PRINTER_ENUM_CONNECTIONS = 0x00000004;

    /// <summary>PRINTER_INFO_2W: Ebene 2 von EnumPrintersW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PRINTER_INFO_2W
    {
        public char* pServerName;
        public char* pPrinterName;
        public char* pShareName;
        public char* pPortName;
        public char* pDriverName;
        public char* pComment;
        public char* pLocation;
        public nint pDevMode;
        public char* pSepFile;
        public char* pPrintProcessor;
        public char* pDatatype;
        public char* pParameters;
        public nint pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    [LibraryImport(Winspool, EntryPoint = "EnumPrintersW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumPrinters(uint flags, string? name, uint level, byte* printerEnum, uint bufferSize, out uint needed, out uint returned);

    /// <summary>Name des Standarddruckers; <paramref name="size"/> in Zeichen inklusive Nullzeichen.</summary>
    [LibraryImport(Winspool, EntryPoint = "GetDefaultPrinterW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetDefaultPrinter(char* buffer, ref uint size);

    // ---------- Rohdruck ----------

    /// <summary>DOC_INFO_1W für StartDocPrinterW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DOC_INFO_1W
    {
        public char* pDocName;
        public char* pOutputFile;
        public char* pDatatype;
    }

    /// <summary>Öffnet eine Warteschlange; ohne Vorgaben (<paramref name="defaults"/> = 0) mit dem Recht PRINTER_ACCESS_USE.</summary>
    [LibraryImport(Winspool, EntryPoint = "OpenPrinterW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenPrinter(string printerName, out nint printer, nint defaults);

    /// <summary>Beginnt einen Auftrag; liefert die Auftragsnummer, 0 bei einem Fehler.</summary>
    [LibraryImport(Winspool, EntryPoint = "StartDocPrinterW", SetLastError = true)]
    public static partial uint StartDocPrinter(nint printer, uint level, DOC_INFO_1W* docInfo);

    [LibraryImport(Winspool, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool StartPagePrinter(nint printer);

    [LibraryImport(Winspool, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WritePrinter(nint printer, byte* buffer, uint count, out uint written);

    [LibraryImport(Winspool, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EndPagePrinter(nint printer);

    [LibraryImport(Winspool, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EndDocPrinter(nint printer);

    /// <summary>Verwirft den begonnenen Auftrag (Spooldatei löschen) – nach einem Fehler oder Abbruch.</summary>
    [LibraryImport(Winspool, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AbortPrinter(nint printer);

    [LibraryImport(Winspool, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ClosePrinter(nint printer);
}
