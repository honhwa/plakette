// SPDX-License-Identifier: MIT
using System.IO.Compression;
using System.Text;

namespace Plakette.Core.Printing.Jobs;

/// <summary>
/// Kompression der Grafikdaten von <c>^GF</c> (Kapitel 14 DR-132, IC-347): die ASCII-Kompression der ZPL (ACS) und Z64
/// (zlib, Base64, CRC-16). Beide sind verlustfrei; <see cref="DecodeAcs"/> und <see cref="DecodeZ64"/> kehren sie um
/// (Prüfung ohne Drucker).
/// </summary>
public static class GraphicCodecs
{
    /// <summary>
    /// ACS: je Zeile die Hex-Zeichen mit Wiederholzeichen (<c>G</c>–<c>Y</c> = 1–19, <c>g</c>–<c>z</c> = 20–400), Rest
    /// der Zeile aus 0 als <c>,</c>, aus F als <c>!</c>, eine Zeile gleich der vorigen als <c>:</c>.
    /// </summary>
    public static string EncodeAcs(ReadOnlySpan<byte> bits, int bytesPerRow)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytesPerRow);
        string hex = Convert.ToHexString(bits);
        int rowChars = bytesPerRow * 2;
        var sb = new StringBuilder(hex.Length / 2);
        string? previous = null;
        for (int start = 0; start < hex.Length; start += rowChars)
        {
            string row = hex.Substring(start, Math.Min(rowChars, hex.Length - start));
            if (row == previous)
            {
                sb.Append(':');
                continue;
            }
            previous = row;
            int end = row.Length;
            char fill = ' ';
            // Rest der Zeile aus 0 bzw. F
            int trailing = end;
            while (trailing > 0 && row[trailing - 1] == '0') trailing--;
            if (trailing < end && end - trailing >= 2) { fill = ','; end = trailing; }
            else
            {
                trailing = end;
                while (trailing > 0 && row[trailing - 1] == 'F') trailing--;
                if (trailing < end && end - trailing >= 2) { fill = '!'; end = trailing; }
            }
            int i = 0;
            while (i < end)
            {
                char c = row[i];
                int run = 1;
                while (i + run < end && row[i + run] == c) run++;
                if (run > 1) AppendCount(sb, run);
                sb.Append(c);
                i += run;
            }
            if (fill != ' ') sb.Append(fill);
        }
        return sb.ToString();
    }

    private static void AppendCount(StringBuilder sb, int count)
    {
        while (count > 0)
        {
            if (count >= 20)
            {
                int twenties = Math.Min(count / 20, 20);
                sb.Append((char)('f' + twenties));
                count -= twenties * 20;
            }
            else
            {
                sb.Append((char)('F' + count));
                count = 0;
            }
        }
    }

    /// <summary>Kehrt <see cref="EncodeAcs"/> um.</summary>
    /// <exception cref="FormatException">Ungültige Daten.</exception>
    public static byte[] DecodeAcs(string data, int bytesPerRow, int totalBytes)
    {
        ArgumentNullException.ThrowIfNull(data);
        int rowChars = bytesPerRow * 2;
        var result = new StringBuilder(totalBytes * 2);
        var row = new StringBuilder(rowChars);
        string previous = new('0', rowChars);
        int count = 0;
        void EndRow(char fill)
        {
            while (row.Length < rowChars) row.Append(fill);
            previous = row.ToString();
            result.Append(previous);
            row.Clear();
        }
        foreach (char c in data)
        {
            if (c is >= 'G' and <= 'Y') count += c - 'F';
            else if (c is >= 'g' and <= 'z') count += (c - 'f') * 20;
            else if (c == ':') { if (row.Length > 0) throw new FormatException(); result.Append(previous); }
            else if (c == ',') EndRow('0');
            else if (c == '!') EndRow('F');
            else if (Uri.IsHexDigit(c))
            {
                row.Append(char.ToUpperInvariant(c), Math.Max(1, count));
                count = 0;
                if (row.Length > rowChars) throw new FormatException();
                if (row.Length == rowChars) EndRow('0');
            }
            else throw new FormatException();
        }
        if (row.Length > 0) EndRow('0');
        if (result.Length != totalBytes * 2) throw new FormatException();
        return Convert.FromHexString(result.ToString());
    }

    /// <summary>Z64: <c>:Z64:</c> + Base64 der zlib-Daten + <c>:</c> + CRC-16-CCITT (Polynom 1021, Start 0) der Base64-Zeichen als 4 Hex-Zeichen.</summary>
    public static string EncodeZ64(ReadOnlySpan<byte> bits)
    {
        using var buffer = new MemoryStream();
        using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(bits);
        string base64 = Convert.ToBase64String(buffer.ToArray());
        return ":Z64:" + base64 + ":" + Crc16(Encoding.ASCII.GetBytes(base64)).ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Kehrt <see cref="EncodeZ64"/> um und prüft die Prüfsumme.</summary>
    /// <exception cref="FormatException">Ungültige Daten oder falsche Prüfsumme.</exception>
    public static byte[] DecodeZ64(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!data.StartsWith(":Z64:", StringComparison.Ordinal)) throw new FormatException();
        int colon = data.LastIndexOf(':');
        string base64 = data[5..colon];
        string crc = data[(colon + 1)..];
        if (!string.Equals(crc, Crc16(Encoding.ASCII.GetBytes(base64)).ToString("X4", System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase))
            throw new FormatException();
        using var input = new MemoryStream(Convert.FromBase64String(base64));
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>CRC-16-CCITT (Polynom 0x1021, Startwert 0, ohne Spiegelung).</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }
}
