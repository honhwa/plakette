// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

namespace Plakette.Platform.Windows;

/// <summary>B17: Win32-Aufrufe für den Rasterdruck (GDI) und die Treiberdialoge (winspool.drv, gdi32.dll).</summary>
internal static unsafe partial class NativeGdi
{
    private const string Winspool = "winspool.drv";
    private const string Gdi32 = "gdi32.dll";

    // ---------- DocumentProperties ----------
    public const int DM_OUT_BUFFER = 2;
    public const int DM_IN_PROMPT = 4;
    public const int DM_IN_BUFFER = 8;
    public const int IDOK = 1;

    // ---------- DEVMODEW: Lage der Felder (Bytes ab Anfang; dmDeviceName hat 32 WCHAR) ----------
    public const int OffsetSize = 68;
    public const int OffsetDriverExtra = 70;
    public const int OffsetFields = 72;
    public const int OffsetOrientation = 76;
    public const int OffsetPaperSize = 78;
    public const int OffsetPaperLength = 80;
    public const int OffsetPaperWidth = 82;
    public const int OffsetCopies = 86;
    public const int OffsetColor = 92;
    public const int OffsetDuplex = 94;
    public const int OffsetMediaType = 196;

    public const uint DM_ORIENTATION = 0x00000001;
    public const uint DM_PAPERSIZE = 0x00000002;
    public const uint DM_PAPERLENGTH = 0x00000004;
    public const uint DM_PAPERWIDTH = 0x00000008;
    public const uint DM_COPIES = 0x00000100;
    public const uint DM_COLOR = 0x00000800;
    public const uint DM_DUPLEX = 0x00001000;

    public const short DMORIENT_PORTRAIT = 1;
    public const short DMPAPER_LETTER = 1;
    public const short DMPAPER_LEGAL = 5;
    public const short DMPAPER_A3 = 8;
    public const short DMPAPER_A4 = 9;
    public const short DMPAPER_A5 = 11;
    public const short DMPAPER_A6 = 70;
    public const short DMPAPER_USER = 256;
    public const short DMDUP_SIMPLEX = 1;
    public const short DMDUP_VERTICAL = 2;
    public const short DMCOLOR_COLOR = 2;

    [LibraryImport(Winspool, EntryPoint = "DocumentPropertiesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int DocumentProperties(nint hwnd, nint printer, string deviceName, byte* output, byte* input, int mode);

    /// <summary>SEC-015: Prüft einen DEVMODE (Größen, Zeichenketten mit Ende) vor der Übergabe an den Treiber.</summary>
    [LibraryImport(Winspool, EntryPoint = "IsValidDevmodeW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsValidDevmode(byte* devMode, nuint size);

    /// <summary>Offset von dmDriverVersion.</summary>
    public const int OffsetDriverVersion = 66;

    [LibraryImport(Winspool, EntryPoint = "PrinterProperties", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PrinterProperties(nint hwnd, nint printer);

    [LibraryImport(Winspool, EntryPoint = "GetPrinterW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetPrinter(nint printer, uint level, byte* buffer, uint size, out uint needed);

    [LibraryImport(Winspool, EntryPoint = "GetPrinterDriverW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetPrinterDriver(nint printer, char* environment, uint level, byte* buffer, uint size, out uint needed);

    /// <summary>DRIVER_INFO_2W: Ebene 2 von GetPrinterDriverW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DRIVER_INFO_2W
    {
        public uint cVersion;
        public char* pName;
        public char* pEnvironment;
        public char* pDriverPath;
        public char* pDataFile;
        public char* pConfigFile;
    }

    // ---------- GDI ----------
    public const int LOGPIXELSX = 88;
    public const int LOGPIXELSY = 90;
    public const int PHYSICALOFFSETX = 112;
    public const int PHYSICALOFFSETY = 113;
    public const uint DIB_RGB_COLORS = 0;
    public const uint SRCCOPY = 0x00CC0020;

    /// <summary>DOCINFOW für StartDocW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DOCINFOW
    {
        public int cbSize;
        public char* lpszDocName;
        public char* lpszOutput;
        public char* lpszDatatype;
        public uint fwType;
    }

    /// <summary>BITMAPINFOHEADER (32 Bit, ohne Farbtabelle).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [LibraryImport(Gdi32, EntryPoint = "CreateDCW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateDC(string driver, string device, string? output, byte* devMode);

    [LibraryImport(Gdi32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteDC(nint hdc);

    [LibraryImport(Gdi32, EntryPoint = "StartDocW", SetLastError = true)]
    public static partial int StartDoc(nint hdc, DOCINFOW* info);

    [LibraryImport(Gdi32, SetLastError = true)]
    public static partial int StartPage(nint hdc);

    [LibraryImport(Gdi32, SetLastError = true)]
    public static partial int EndPage(nint hdc);

    [LibraryImport(Gdi32, SetLastError = true)]
    public static partial int EndDoc(nint hdc);

    [LibraryImport(Gdi32, SetLastError = true)]
    public static partial int AbortDoc(nint hdc);

    [LibraryImport(Gdi32)]
    public static partial int GetDeviceCaps(nint hdc, int index);

    [LibraryImport(Gdi32, SetLastError = true)]
    public static partial int StretchDIBits(nint hdc, int xDest, int yDest, int destWidth, int destHeight, int xSrc, int ySrc,
        int srcWidth, int srcHeight, void* bits, BITMAPINFOHEADER* info, uint usage, uint rop);
}
