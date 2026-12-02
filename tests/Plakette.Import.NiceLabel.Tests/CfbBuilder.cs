// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>Baut Compound Files (Version 3, 512-Byte-Sektoren) für Tests; Streams &lt; 4096 Byte im Mini-Stream.</summary>
internal sealed class CfbBuilder
{
    private const uint EndOfChain = 0xFFFFFFFE, FreeSect = 0xFFFFFFFF, FatSect = 0xFFFFFFFD;
    private readonly List<(string Name, byte[] Data)> _streams = [];

    internal CfbBuilder Add(string name, byte[] data) { _streams.Add((name, data)); return this; }

    internal byte[] Build()
    {
        var sectors = new List<byte[]>();
        var fat = new List<uint>();
        uint Alloc(byte[] data)
        {
            if (data.Length == 0) return EndOfChain;
            var n = (data.Length + 511) / 512;
            var start = (uint)sectors.Count;
            for (var i = 0; i < n; i++)
            {
                var s = new byte[512];
                Array.Copy(data, i * 512, s, 0, Math.Min(512, data.Length - i * 512));
                sectors.Add(s);
                fat.Add(i < n - 1 ? start + (uint)i + 1 : EndOfChain);
            }
            return start;
        }

        var mini = new MemoryStream();
        var miniFat = new List<uint>();
        var starts = new uint[_streams.Count];
        for (var i = 0; i < _streams.Count; i++)
        {
            var d = _streams[i].Data;
            if (d.Length >= 4096) { starts[i] = Alloc(d); continue; }
            if (d.Length == 0) { starts[i] = EndOfChain; continue; }
            var n = (d.Length + 63) / 64;
            starts[i] = (uint)miniFat.Count;
            for (var j = 0; j < n; j++) miniFat.Add(j < n - 1 ? starts[i] + (uint)j + 1 : EndOfChain);
            mini.Write(d);
            mini.Write(new byte[n * 64 - d.Length]);
        }
        var miniStreamStart = Alloc(mini.ToArray());
        var miniFatBytes = new byte[miniFat.Count * 4];
        for (var i = 0; i < miniFat.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(miniFatBytes.AsSpan(i * 4), miniFat[i]);
        var miniFatStart = miniFat.Count == 0 ? EndOfChain : Alloc(miniFatBytes);

        var dir = new byte[128 * (_streams.Count + 1)];
        Entry(dir, 0, "Root Entry", 5, FreeSect, FreeSect, _streams.Count > 0 ? 1u : FreeSect, miniStreamStart, mini.Length);
        for (var i = 0; i < _streams.Count; i++)
            Entry(dir, i + 1, _streams[i].Name, 2, FreeSect, i + 2 <= _streams.Count ? (uint)(i + 2) : FreeSect, FreeSect, starts[i], _streams[i].Data.Length);
        var dirStart = Alloc(dir);

        var fatCount = 1;
        while ((sectors.Count + fatCount) > fatCount * 128) fatCount++;
        var fatStart = (uint)sectors.Count;
        for (var i = 0; i < fatCount; i++) { sectors.Add(new byte[512]); fat.Add(FatSect); }
        while (fat.Count < fatCount * 128) fat.Add(FreeSect);
        for (var i = 0; i < fatCount; i++)
            for (var j = 0; j < 128; j++)
                BinaryPrimitives.WriteUInt32LittleEndian(sectors[(int)fatStart + i].AsSpan(j * 4), fat[i * 128 + j]);

        var header = new byte[512];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(24), 0x3E);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), 0xFFFE);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(30), 9);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(32), 6);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(44), (uint)fatCount);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(48), dirStart);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(56), 4096);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(60), miniFatStart);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(64), (uint)((miniFat.Count * 4 + 511) / 512));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(68), EndOfChain);
        for (var i = 0; i < 109; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76 + i * 4), i < fatCount ? fatStart + (uint)i : FreeSect);
        var ms = new MemoryStream();
        ms.Write(header);
        foreach (var s in sectors) ms.Write(s);
        return ms.ToArray();
    }

    private static void Entry(byte[] dir, int i, string name, byte type, uint left, uint right, uint child, uint start, long size)
    {
        var o = i * 128;
        var n = Encoding.Unicode.GetBytes(name);
        n.CopyTo(dir, o);
        BinaryPrimitives.WriteUInt16LittleEndian(dir.AsSpan(o + 64), (ushort)(n.Length + 2));
        dir[o + 66] = type;
        dir[o + 67] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(dir.AsSpan(o + 68), left);
        BinaryPrimitives.WriteUInt32LittleEndian(dir.AsSpan(o + 72), right);
        BinaryPrimitives.WriteUInt32LittleEndian(dir.AsSpan(o + 76), child);
        BinaryPrimitives.WriteUInt32LittleEndian(dir.AsSpan(o + 116), start);
        BinaryPrimitives.WriteUInt64LittleEndian(dir.AsSpan(o + 120), (ulong)size);
    }

    /// <summary>String Variante (a): uint16-Länge + ANSI.</summary>
    internal static byte[] Ansi(string s, Encoding? enc = null)
    {
        var b = (enc ?? Encoding.Latin1).GetBytes(s);
        return [.. BitConverter.GetBytes((ushort)b.Length), .. b];
    }
}

/// <summary>Erzeugt ein Compound File mit der Windows-eigenen Implementierung (ole32) zum Gegenprüfen.</summary>
[SupportedOSPlatform("windows")]
internal static class Ole32Writer
{
    [ComImport, Guid("0000000b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        void CreateStream([MarshalAs(UnmanagedType.LPWStr)] string name, uint mode, uint r1, uint r2, out IStream stream);
        void OpenStream();
        void CreateStorage();
        void OpenStorage();
        void CopyTo();
        void MoveElementTo();
        void Commit(uint flags);
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int StgCreateDocfile(string name, uint mode, uint reserved, out IStorage storage);

    internal static void Write(string path, IEnumerable<(string Name, byte[] Data)> streams)
    {
        const uint create = 0x1000, readWrite = 0x2, shareExclusive = 0x10;
        Marshal.ThrowExceptionForHR(StgCreateDocfile(path, create | readWrite | shareExclusive, 0, out var stg));
        try
        {
            foreach (var (name, data) in streams)
            {
                stg.CreateStream(name, create | readWrite | shareExclusive, 0, 0, out var s);
                s.Write(data, data.Length, IntPtr.Zero);
                Marshal.ReleaseComObject(s);
            }
            stg.Commit(0);
        }
        finally { Marshal.ReleaseComObject(stg); }
    }
}
