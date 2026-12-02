// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Liest dBASE-Dateien (.dbf, dBASE III/IV, FoxPro, Visual FoxPro) mit eigenem Leser nach dem öffentlichen Aufbau: Kopf
/// mit Zahl und Länge der Datensätze, Feldbeschreibungen, Datensätze fester Länge (gelöschte übersprungen). Feldarten C,
/// N, F, D, L, I, B, Y, T; Memo-Felder (M, G, P) kommen aus der .dbt/.fpt-Datei nicht mit und bleiben leer.
/// </summary>
public static class DbaseReader
{
    static DbaseReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Spalten und Datensätze der Datei.</summary>
    /// <exception cref="DatabaseException">Datei fehlt, zu groß oder kein gültiges dBASE.</exception>
    public static RecordSet Read(string path, DatabaseContext context, int? limit, CancellationToken ct)
    {
        var data = TextFileReader.ReadBytes(path, context);
        try
        {
            return Parse(data, context, limit, ct);
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException)
        {
            throw new DatabaseException(DatabaseErrorKind.InvalidFormat, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_InvalidFormat, path), ex);
        }
    }

    /// <summary>Wie <see cref="Read"/>, aus Bytes.</summary>
    internal static RecordSet Parse(byte[] data, DatabaseContext context, int? limit, CancellationToken ct)
    {
        if (data.Length < 33) throw new InvalidDataException();
        var span = data.AsSpan();
        long recordCount = BinaryPrimitives.ReadUInt32LittleEndian(span[4..]);
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(span[8..]);
        int recordLength = BinaryPrimitives.ReadUInt16LittleEndian(span[10..]);
        if (headerLength < 33 || headerLength > data.Length || recordLength < 1) throw new InvalidDataException();
        var encoding = EncodingFor(data[29]);

        var fields = new List<(string Name, char Type, int Offset, int Length, int Decimals)>();
        int offset = 1; // Löschkennzeichen
        for (int at = 32; at + 32 <= headerLength && data[at] != 0x0D; at += 32)
        {
            var nameBytes = span.Slice(at, 11);
            int end = nameBytes.IndexOf((byte)0);
            var name = Encoding.ASCII.GetString(end < 0 ? nameBytes : nameBytes[..end]).Trim();
            char type = (char)data[at + 11];
            int length = data[at + 16];
            int decimals = data[at + 17];
            // Zeichenfelder über 255 Zeichen (FoxPro): Länge aus beiden Bytes
            if (type == 'C') length = data[at + 16] | data[at + 17] << 8;
            fields.Add((name, type, offset, length, decimals));
            offset += length;
        }
        if (offset > recordLength + 1 || fields.Count == 0) throw new InvalidDataException();

        var columns = TextFileReader.HeaderNames(fields.Select(f => f.Name).ToList());
        var rows = new List<string?[]>();
        bool truncated = false;
        long available = (data.Length - headerLength) / recordLength;
        long count = Math.Min(recordCount, available);
        for (long r = 0; r < count; r++)
        {
            ct.ThrowIfCancellationRequested();
            int start = headerLength + (int)(r * recordLength);
            if (data[start] == 0x1A) break; // Dateiende
            if (data[start] == '*') continue; // gelöscht
            if (limit is { } max && rows.Count >= max) { truncated = true; break; }
            if (rows.Count >= context.MaxRecords)
                throw new DatabaseException(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_TooManyRecords, context.MaxRecords));
            var row = new string?[fields.Count];
            for (int f = 0; f < fields.Count; f++)
            {
                var field = fields[f];
                if (field.Offset + field.Length > recordLength) continue;
                row[f] = Value(span.Slice(start + field.Offset, field.Length), field.Type, field.Decimals, encoding, context.Culture);
            }
            rows.Add(row);
        }
        return new RecordSet(columns, rows, truncated);
    }

    private static string? Value(ReadOnlySpan<byte> raw, char type, int decimals, Encoding encoding, CultureInfo culture)
    {
        switch (type)
        {
            case 'C':
                return encoding.GetString(raw).TrimEnd(' ', '\0');
            case 'N' or 'F':
            {
                var text = Encoding.ASCII.GetString(raw).Trim();
                if (text.Length == 0) return null;
                return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number.ToString(culture) : text;
            }
            case 'D':
            {
                var text = Encoding.ASCII.GetString(raw).Trim();
                return DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? date.ToString("d", culture) : null;
            }
            case 'L':
                return raw.Length == 0 ? null : (char)raw[0] switch
                {
                    'T' or 't' or 'Y' or 'y' => "TRUE",
                    'F' or 'f' or 'N' or 'n' => "FALSE",
                    _ => null,
                };
            case 'I' when raw.Length >= 4:
                return BinaryPrimitives.ReadInt32LittleEndian(raw).ToString(culture);
            case 'B' when raw.Length >= 8:
                return BinaryPrimitives.ReadDoubleLittleEndian(raw).ToString(culture);
            case 'Y' when raw.Length >= 8:
                return (BinaryPrimitives.ReadInt64LittleEndian(raw) / 10000m).ToString(culture);
            case 'T' when raw.Length >= 8:
            {
                int julian = BinaryPrimitives.ReadInt32LittleEndian(raw);
                int millis = BinaryPrimitives.ReadInt32LittleEndian(raw[4..]);
                if (julian == 0) return null;
                // Julianischer Tag 2440588 = 1.1.1970
                var date = DateTime.UnixEpoch.AddDays(julian - 2440588).AddMilliseconds(millis);
                return date.ToString("g", culture);
            }
            default:
                // Memo (M, G, P) und unbekannte Arten: Inhalt liegt in einer Nebendatei
                return null;
        }
    }

    /// <summary>Codepage aus dem Sprachtreiber-Byte (häufige Werte), sonst Windows-1252.</summary>
    internal static Encoding EncodingFor(byte languageDriver)
    {
        int codePage = languageDriver switch
        {
            0x01 => 437,
            0x02 => 850,
            0x03 => 1252,
            0x04 => 10000,
            0x64 => 852,
            0x65 => 866,
            0x66 => 865,
            0x67 => 861,
            0x6A => 737,
            0x6B => 857,
            0x78 => 950,
            0x79 => 949,
            0x7A => 936,
            0x7B => 932,
            0x7C => 874,
            0x7D => 1255,
            0x7E => 1256,
            0xC8 => 1250,
            0xC9 => 1251,
            0xCA => 1254,
            0xCB => 1253,
            0xCC => 1257,
            _ => 1252,
        };
        try { return Encoding.GetEncoding(codePage); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.GetEncoding(1252); }
    }
}
