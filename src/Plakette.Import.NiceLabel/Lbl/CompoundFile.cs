// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Text;

namespace Plakette.Import.NiceLabel.Lbl;

/// <summary>
/// Schlanker, nur lesender Leser für OLE Compound Files (Structured Storage) nach der öffentlichen
/// Spezifikation [MS-CFB]. Eigene Umsetzung statt OpenMcdf (MPL-2.0, keine freizügige Lizenz).
/// Gelesen werden nur Streams im Root-Storage. Alle Ketten und Verweise werden auf
/// Grenzen und Zyklen geprüft.
/// </summary>
internal sealed class CompoundFile
{
    private const uint FreeSect = 0xFFFFFFFF, EndOfChain = 0xFFFFFFFE;
    private static readonly byte[] Magic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    private readonly byte[] _d;
    private readonly int _sectorSize;
    private readonly int _miniSectorSize;
    private readonly uint _miniCutoff;
    private readonly uint[] _fat;
    private readonly uint[] _miniFat;
    private readonly byte[] _miniStream;
    private readonly long _maxStream;
    private readonly CancellationToken _ct;

    /// <summary>Ein Stream des Root-Storage.</summary>
    internal sealed record Entry(string Name, uint StartSector, long Size);

    /// <summary>Streams im Root-Storage.</summary>
    internal IReadOnlyList<Entry> RootStreams { get; }

    /// <summary>True, wenn die Daten mit der Compound-File-Signatur beginnen.</summary>
    internal static bool IsCompoundFile(ReadOnlySpan<byte> d) => d.Length >= 512 && d[..8].SequenceEqual(Magic);

    internal CompoundFile(byte[] data, int maxEntries, long maxStreamBytes, CancellationToken ct)
    {
        _d = data;
        _ct = ct;
        _maxStream = maxStreamBytes;
        if (!IsCompoundFile(data)) throw Bad("keine Compound-File-Signatur");
        if (U16(28) != 0xFFFE) throw Bad("falsche Bytereihenfolge");
        var major = U16(26);
        var shift = U16(30);
        if (!(major == 3 && shift == 9) && !(major == 4 && shift == 12)) throw Bad("unbekannte Version/Sektorgröße");
        _sectorSize = 1 << shift;
        var miniShift = U16(32);
        if (miniShift != 6) throw Bad("unbekannte Mini-Sektorgröße");
        _miniSectorSize = 1 << miniShift;
        _miniCutoff = U32(56);
        if (_miniCutoff != 4096) throw Bad("unbekannte Mini-Stream-Grenze");

        var totalSectors = (data.Length - _sectorSize) / _sectorSize + ((data.Length - _sectorSize) % _sectorSize == 0 ? 0 : 1);
        if (totalSectors <= 0) throw Bad("zu kurz");
        var numFat = U32(44);
        if (numFat == 0 || numFat > (uint)totalSectors) throw Bad("Anzahl FAT-Sektoren unplausibel");

        // DIFAT: 109 Einträge im Kopf, Rest in einer Kette.
        var fatSectors = new List<uint>();
        for (var i = 0; i < 109 && fatSectors.Count < numFat; i++)
        {
            var s = U32(76 + i * 4);
            if (s == FreeSect) break;
            fatSectors.Add(s);
        }
        var difat = U32(68);
        var difatCount = U32(72);
        var guard = 0;
        while (fatSectors.Count < numFat && difat != EndOfChain && difat != FreeSect)
        {
            if (++guard > difatCount + 1 || guard > totalSectors) throw Bad("DIFAT-Kette zyklisch oder zu lang");
            var off = SectorOffset(difat);
            var per = _sectorSize / 4 - 1;
            for (var i = 0; i < per && fatSectors.Count < numFat; i++)
            {
                var s = U32At(off + i * 4);
                if (s != FreeSect) fatSectors.Add(s);
            }
            difat = U32At(off + per * 4);
        }
        if (fatSectors.Count < numFat) throw Bad("FAT unvollständig");

        _fat = new uint[numFat * (_sectorSize / 4)];
        for (var i = 0; i < fatSectors.Count; i++)
        {
            var off = SectorOffset(fatSectors[i]);
            for (var j = 0; j < _sectorSize / 4; j++) _fat[i * (_sectorSize / 4) + j] = U32At(off + j * 4);
        }

        // Verzeichnis.
        var dir = ReadChain(U32(48), long.MaxValue, _fat, _sectorSize, data, SectorOffset, "Verzeichnis");
        var dirCount = dir.Length / 128;
        if (dirCount == 0) throw Bad("Verzeichnis leer");
        if (dirCount > Math.Max(64, maxEntries * 4)) throw Bad("Verzeichnis zu groß");
        var root = DirEntry(dir, 0);
        if (root.Type != 5) throw Bad("Root-Eintrag fehlt");

        // Mini-FAT und Mini-Stream.
        var miniFatBytes = U32(64) == 0 ? [] : ReadChain(U32(60), long.MaxValue, _fat, _sectorSize, data, SectorOffset, "Mini-FAT");
        _miniFat = new uint[miniFatBytes.Length / 4];
        for (var i = 0; i < _miniFat.Length; i++) _miniFat[i] = BinaryPrimitives.ReadUInt32LittleEndian(miniFatBytes.AsSpan(i * 4));
        _miniStream = root.Size == 0 ? [] : ReadChain(root.Start, root.Size, _fat, _sectorSize, data, SectorOffset, "Mini-Stream");

        // Kinder des Root-Storage (Rot-Schwarz-Baum über left/right, Einstieg über child).
        var streams = new List<Entry>();
        var visited = new HashSet<uint>();
        var stack = new Stack<uint>();
        if (root.Child != FreeSect) stack.Push(root.Child);
        while (stack.Count > 0)
        {
            _ct.ThrowIfCancellationRequested();
            var id = stack.Pop();
            if (id == FreeSect) continue;
            if (id >= dirCount) throw Bad("Verzeichnisverweis außerhalb");
            if (!visited.Add(id)) throw Bad("Verzeichnis zyklisch");
            var e = DirEntry(dir, (int)id);
            if (e.Type == 2) streams.Add(new Entry(e.Name, e.Start, e.Size));
            if (streams.Count > maxEntries) throw new ImportAbortException(ImportFailure.LimitExceeded, $"Compound File hat mehr als {maxEntries} Streams.");
            stack.Push(e.Left);
            stack.Push(e.Right);
        }
        RootStreams = streams.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Stream des Root-Storage oder null.</summary>
    internal byte[]? ReadStream(string name)
    {
        var e = RootStreams.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (e is null) return null;
        if (e.Size > _maxStream)
            throw new ImportAbortException(ImportFailure.LimitExceeded, $"Stream „{name}“ ist größer als {_maxStream} Byte.");
        if (e.Size == 0) return [];
        return e.Size < _miniCutoff
            ? ReadChain(e.StartSector, e.Size, _miniFat, _miniSectorSize, _miniStream, s => (long)s * _miniSectorSize, name)
            : ReadChain(e.StartSector, e.Size, _fat, _sectorSize, _d, SectorOffset, name);
    }

    private byte[] ReadChain(uint start, long size, uint[] fat, int sectorSize, byte[] source, Func<uint, long> offset, string what)
    {
        using var ms = new MemoryStream();
        var sector = start;
        var visited = new bool[fat.Length];
        while (sector != EndOfChain)
        {
            _ct.ThrowIfCancellationRequested();
            if (sector >= fat.Length || visited[sector]) throw Bad($"Kette „{what}“ ungültig oder zyklisch");
            visited[sector] = true;
            var off = offset(sector);
            if (off < 0 || off + sectorSize > source.Length)
            {
                // Letzter Sektor darf am Dateiende kürzer sein.
                if (off >= 0 && off < source.Length && fat[sector] == EndOfChain) ms.Write(source, (int)off, (int)(source.Length - off));
                else throw Bad($"Sektor von „{what}“ außerhalb der Datei");
            }
            else ms.Write(source, (int)off, sectorSize);
            if (size != long.MaxValue && ms.Length >= size) break;
            if (ms.Length > _maxStream + sectorSize)
                throw new ImportAbortException(ImportFailure.LimitExceeded, $"„{what}“ ist zu groß.");
            sector = fat[sector];
        }
        if (size != long.MaxValue)
        {
            if (ms.Length < size) throw Bad($"„{what}“ ist kürzer als angegeben");
            ms.SetLength(size);
        }
        return ms.ToArray();
    }

    private readonly record struct Dir(string Name, byte Type, uint Left, uint Right, uint Child, uint Start, long Size);

    private Dir DirEntry(byte[] dir, int i)
    {
        var o = i * 128;
        var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(dir.AsSpan(o + 64));
        if (nameLen > 64) nameLen = 64;
        var name = Encoding.Unicode.GetString(dir, o, Math.Max(0, nameLen - 2));
        var size = (long)BinaryPrimitives.ReadUInt64LittleEndian(dir.AsSpan(o + 120));
        if (_sectorSize == 512) size &= 0xFFFFFFFF;
        if (size < 0) throw Bad("Streamgröße ungültig");
        return new Dir(name, dir[o + 66],
            BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(o + 68)),
            BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(o + 72)),
            BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(o + 76)),
            BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(o + 116)),
            size);
    }

    private long SectorOffset(uint s) => ((long)s + 1) * _sectorSize;
    private int U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(_d.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(_d.AsSpan(o));

    private uint U32At(long o)
    {
        if (o < 0 || o + 4 > _d.Length) throw Bad("Sektor außerhalb der Datei");
        return BinaryPrimitives.ReadUInt32LittleEndian(_d.AsSpan((int)o));
    }

    private static ImportAbortException Bad(string why) => new(ImportFailure.Corrupt, $"Compound File beschädigt: {why}.");
}
