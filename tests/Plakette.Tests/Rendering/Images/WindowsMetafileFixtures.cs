// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Plakette.Tests.Rendering.Images;

/// <summary>Metadateien für die Windows-Tests: EMF über GDI aufgezeichnet, Placeable-WMF von Hand gebaut.</summary>
internal static class WindowsMetafileFixtures
{
    private const int MM_HIMETRIC = 3;
    private const int BLACK_BRUSH = 4;
    private const int NULL_PEN = 8;

    /// <summary>EMF 20 × 20 mm, linke Hälfte schwarz (aufgezeichnet in 1/100 mm).</summary>
    public static byte[] Emf()
    {
        var frame = new Rect { Right = 2000, Bottom = 2000 };
        var dc = CreateEnhMetaFileW(0, null, ref frame, null);
        Assert.NotEqual(0, dc);
        SetMapMode(dc, MM_HIMETRIC);
        SelectObject(dc, GetStockObject(BLACK_BRUSH));
        SelectObject(dc, GetStockObject(NULL_PEN));
        // MM_HIMETRIC: y nach oben
        Rectangle(dc, 0, 0, 1000, -2000);
        var handle = CloseEnhMetaFile(dc);
        try
        {
            uint size = GetEnhMetaFileBits(handle, 0, null);
            var data = new byte[size];
            GetEnhMetaFileBits(handle, size, data);
            return data;
        }
        finally
        {
            DeleteEnhMetaFile(handle);
        }
    }

    /// <summary>Placeable-WMF 1 × 1 Zoll (1440 Einheiten je Zoll), linke Hälfte schwarz.</summary>
    public static byte[] PlaceableWmf()
    {
        var records = new List<ushort[]>
        {
            Record(0x020B, 0, 0),
            Record(0x020C, 1440, 1440),
            Record(0x02FC, 0, 0, 0, 0),
            Record(0x012D, 0),
            Record(0x041B, 1440, 720, 0, 0),
            Record(0x0000),
        };
        static ushort[] Record(ushort function, params ushort[] parameters)
        {
            uint size = (uint)(3 + parameters.Length);
            return [(ushort)size, (ushort)(size >> 16), function, .. parameters];
        }
        int words = 9 + records.Sum(r => r.Length);
        var output = new List<byte>();
        void Word(int value) => output.AddRange(BitConverter.GetBytes((ushort)value));
        // Placeable-Kopf
        var placeable = new byte[22];
        BinaryPrimitives.WriteUInt32LittleEndian(placeable, 0x9AC6CDD7);
        BinaryPrimitives.WriteInt16LittleEndian(placeable.AsSpan(10), 1440);
        BinaryPrimitives.WriteInt16LittleEndian(placeable.AsSpan(12), 1440);
        BinaryPrimitives.WriteUInt16LittleEndian(placeable.AsSpan(14), 1440);
        ushort checksum = 0;
        for (int i = 0; i < 20; i += 2) checksum ^= BinaryPrimitives.ReadUInt16LittleEndian(placeable.AsSpan(i));
        BinaryPrimitives.WriteUInt16LittleEndian(placeable.AsSpan(20), checksum);
        output.AddRange(placeable);
        // WMF-Kopf: Typ, Kopfgröße, Version, Größe (Wörter), Objekte, größter Satz, keine Parameter
        Word(1);
        Word(9);
        Word(0x0300);
        Word(words);
        Word(words >> 16);
        Word(1);
        Word(7);
        Word(0);
        Word(0);
        foreach (var record in records)
            foreach (var word in record) Word(word);
        return [.. output];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateEnhMetaFileW(nint reference, string? fileName, ref Rect frame, string? description);

    [DllImport("gdi32.dll")]
    private static extern int SetMapMode(nint dc, int mode);

    [DllImport("gdi32.dll")]
    private static extern nint GetStockObject(int index);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint value);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Rectangle(nint dc, int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern nint CloseEnhMetaFile(nint dc);

    [DllImport("gdi32.dll")]
    private static extern uint GetEnhMetaFileBits(nint handle, uint size, byte[]? data);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteEnhMetaFile(nint handle);
}
