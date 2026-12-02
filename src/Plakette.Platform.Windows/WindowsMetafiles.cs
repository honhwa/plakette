// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Plakette.Core.Rendering.Images;
using Plakette.Platform.Windows;

[assembly: PlaketteMetafileRasterizer(typeof(WindowsMetafiles))]

namespace Plakette.Platform.Windows;

/// <summary>
/// EMF und WMF (auch Placeable-WMF) unter Windows mit GDI: die Metadatei wird in eine 32-Bit-DIB in der Zielgröße
/// abgespielt (PlayEnhMetaFile), also in jeder Auflösung scharf. WMF wird vorher in EMF umgewandelt
/// (SetWinMetaFileBits). EMF+-Inhalte ohne GDI-Ersatz zeichnet GDI nicht.
/// </summary>
public sealed partial class WindowsMetafiles : IMetafileRasterizer
{
    private const int MM_ANISOTROPIC = 8;
    private const uint WHITENESS = 0x00FF0062;
    private const int PlaceableHeader = 22;

    /// <inheritdoc/>
    public (double WidthMm, double HeightMm)? Measure(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (MetafileSupport.PlaceableSize(data) is { } placeable) return placeable;
        var handle = Open(data);
        if (handle == 0) return null;
        try
        {
            return Frame(handle);
        }
        finally
        {
            DeleteEnhMetaFile(handle);
        }
    }

    /// <inheritdoc/>
    public byte[]? Rasterize(byte[] data, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (width <= 0 || height <= 0) return null;
        var handle = Open(data);
        if (handle == 0) return null;
        nint dc = 0, bitmap = 0, old = 0;
        try
        {
            dc = CreateCompatibleDC(0);
            if (dc == 0) return null;
            var info = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                // negativ = von oben nach unten
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
            };
            bitmap = CreateDIBSection(dc, ref info, 0, out nint bits, 0, 0);
            if (bitmap == 0 || bits == 0) return null;
            old = SelectObject(dc, bitmap);
            PatBlt(dc, 0, 0, width, height, WHITENESS);
            var rect = new RECT { right = width, bottom = height };
            if (!PlayEnhMetaFile(dc, handle, ref rect)) return null;
            GdiFlush();
            var pixels = new byte[checked(width * height * 4)];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            // GDI lässt Alpha bei 0: deckend machen
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return pixels;
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            if (dc != 0) DeleteDC(dc);
            DeleteEnhMetaFile(handle);
        }
    }

    /// <summary>EMF direkt; WMF (mit oder ohne Placeable-Kopf) umgewandelt in EMF. 0 bei unlesbaren Daten.</summary>
    private static nint Open(byte[] data)
    {
        if (data.Length >= 44 && BinaryPrimitives.ReadUInt32LittleEndian(data) == 1) return SetEnhMetaFileBits((uint)data.Length, data);
        if (MetafileSupport.PlaceableSize(data) is { } size && data.Length > PlaceableHeader)
        {
            var picture = new METAFILEPICT
            {
                mm = MM_ANISOTROPIC,
                xExt = (int)Math.Round(size.WidthMm * 100),
                yExt = (int)Math.Round(size.HeightMm * 100),
            };
            var body = data.AsSpan(PlaceableHeader).ToArray();
            return SetWinMetaFileBits((uint)body.Length, body, 0, ref picture);
        }
        return SetWinMetaFileBits((uint)data.Length, data, 0, 0);
    }

    /// <summary>Rahmen aus dem EMF-Kopf (rclFrame, 1/100 mm).</summary>
    private static (double, double)? Frame(nint handle)
    {
        var header = new byte[108];
        if (GetEnhMetaFileHeader(handle, (uint)header.Length, header) == 0) return null;
        int left = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24)), top = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(28));
        int right = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(32)), bottom = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(36));
        double width = Math.Abs(right - left) / 100.0, height = Math.Abs(bottom - top) / 100.0;
        return width > 0 && height > 0 ? (width, height) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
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

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct METAFILEPICT
    {
        public int mm;
        public int xExt;
        public int yExt;
        public nint hMF;
    }

    [LibraryImport("gdi32.dll")]
    private static partial nint SetEnhMetaFileBits(uint size, byte[] data);

    [LibraryImport("gdi32.dll")]
    private static partial nint SetWinMetaFileBits(uint size, byte[] data, nint referenceDc, ref METAFILEPICT picture);

    [LibraryImport("gdi32.dll", EntryPoint = "SetWinMetaFileBits")]
    private static partial nint SetWinMetaFileBits(uint size, byte[] data, nint referenceDc, nint picture);

    [LibraryImport("gdi32.dll")]
    private static partial uint GetEnhMetaFileHeader(nint handle, uint size, byte[] header);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteEnhMetaFile(nint handle);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint value);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PatBlt(nint dc, int x, int y, int width, int height, uint rop);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlayEnhMetaFile(nint dc, nint handle, ref RECT rect);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GdiFlush();

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint value);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);
}
