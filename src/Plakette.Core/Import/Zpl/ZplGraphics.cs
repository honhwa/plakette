// SPDX-License-Identifier: MIT
using System.Globalization;
using System.IO.Compression;

namespace Plakette.Core.Import.Zpl;

/// <summary>Ein 1-Bit-Bild aus ZPL: <see cref="WidthBytes"/> Bytes je Zeile, das höchste Bit links, 1 = schwarz.</summary>
/// <param name="WidthBytes">Bytes je Zeile.</param>
/// <param name="Height">Zeilen.</param>
/// <param name="Bits">Die Bits, Zeile für Zeile.</param>
internal sealed record ZplBitmap(int WidthBytes, int Height, byte[] Bits)
{
    /// <summary>Breite in Punkten (ganze Bytes).</summary>
    public int Width => WidthBytes * 8;

    /// <summary>Ist der Punkt (x, y) schwarz?</summary>
    public bool IsBlack(int x, int y) => (Bits[y * WidthBytes + (x >> 3)] & (0x80 >> (x & 7))) != 0;

    /// <summary>Vergrößert um ganze Faktoren (<c>^XG</c>/<c>^IM</c> mit Vergrößerung), Punkt für Punkt.</summary>
    public ZplBitmap Magnify(int mx, int my)
    {
        if (mx == 1 && my == 1) return this;
        int width = Width * mx, widthBytes = (width + 7) / 8, height = Height * my;
        var bits = new byte[(long)widthBytes * height];
        for (int y = 0; y < height; y++)
        {
            int sy = y / my;
            for (int x = 0; x < width; x++)
            {
                if (IsBlack(x / mx, sy)) bits[y * widthBytes + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
        }
        return new ZplBitmap(widthBytes, height, bits);
    }
}

/// <summary>Ergebnis beim Lesen von Grafikdaten.</summary>
internal enum GraphicDecode
{
    /// <summary>Gelesen.</summary>
    Ok,
    /// <summary>Kaputte oder unvollständige Daten.</summary>
    Invalid,
    /// <summary>Größer als erlaubt (Schutz vor Grafik-Bomben).</summary>
    TooLarge,
    /// <summary>Format, das Plakette nicht liest (z. B. herstellereigene Kompression).</summary>
    Unsupported,
}

/// <summary>
/// Liest die Grafikdaten von <c>^GF</c>, <c>~DG</c> und <c>~DY</c> nach der öffentlichen ZPL-Referenz: Hex (auch mit der
/// ASCII-Kompression G–Y/g–z, „,“ „!“ „:“), <c>:B64:</c> und <c>:Z64:</c> (zlib) sowie Binärdaten. Jede Größe wird
/// <b>vor</b> dem Anlegen des Speichers geprüft; zlib wird nur bis zur angekündigten Größe entpackt.
/// </summary>
internal static class ZplGraphics
{
    /// <summary>Liest Grafikdaten mit angekündigter Gesamtgröße und Zeilenbreite in Bytes.</summary>
    /// <param name="data">Die Daten (ein Zeichen je Byte).</param>
    /// <param name="binary">Binärdaten (<c>^GFB</c>, <c>~DY…,B</c>) statt Hex/Base64.</param>
    /// <param name="totalBytes">Angekündigte Größe des Bildes in Bytes.</param>
    /// <param name="widthBytes">Bytes je Zeile.</param>
    /// <param name="maxWidthBytes">Größte erlaubte Zeilenbreite.</param>
    /// <param name="maxHeight">Größte erlaubte Zeilenzahl.</param>
    /// <param name="bitmap">Das Bild bei <see cref="GraphicDecode.Ok"/>.</param>
    public static GraphicDecode Decode(string data, bool binary, long totalBytes, long widthBytes, int maxWidthBytes, int maxHeight, out ZplBitmap? bitmap)
    {
        bitmap = null;
        if (totalBytes <= 0 || widthBytes <= 0) return GraphicDecode.Invalid;
        if (widthBytes > maxWidthBytes) return GraphicDecode.TooLarge;
        long height = (totalBytes + widthBytes - 1) / widthBytes;
        if (height > maxHeight) return GraphicDecode.TooLarge;
        int total = (int)(widthBytes * height);
        var bits = new byte[total];
        var result = binary ? Binary(data, bits) : Text(data, bits, (int)widthBytes);
        if (result != GraphicDecode.Ok) return result;
        bitmap = new ZplBitmap((int)widthBytes, (int)height, bits);
        return GraphicDecode.Ok;
    }

    private static GraphicDecode Binary(string data, byte[] bits)
    {
        int count = Math.Min(data.Length, bits.Length);
        for (int i = 0; i < count; i++) bits[i] = (byte)data[i];
        return GraphicDecode.Ok;
    }

    private static GraphicDecode Text(string data, byte[] bits, int widthBytes)
    {
        string trimmed = data.Trim();
        if (trimmed.StartsWith(":B64:", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith(":Z64:", StringComparison.OrdinalIgnoreCase))
            return Base64(trimmed, bits);
        return Hex(trimmed, bits, widthBytes);
    }

    /// <summary><c>:B64:</c>/<c>:Z64:</c> Daten <c>:</c> CRC; die Prüfsumme wird nicht verlangt.</summary>
    private static GraphicDecode Base64(string data, byte[] bits)
    {
        bool zlib = data[1] is 'Z' or 'z';
        string body = data[5..];
        int colon = body.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0) body = body[..colon];
        body = body.Replace(" ", "", StringComparison.Ordinal).Replace("\t", "", StringComparison.Ordinal);
        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(body);
        }
        catch (FormatException)
        {
            return GraphicDecode.Invalid;
        }
        if (!zlib)
        {
            decoded.AsSpan(0, Math.Min(decoded.Length, bits.Length)).CopyTo(bits);
            return GraphicDecode.Ok;
        }
        try
        {
            using var input = new MemoryStream(decoded, writable: false);
            using var inflate = new ZLibStream(input, CompressionMode.Decompress);
            int read = 0;
            while (read < bits.Length)
            {
                int n = inflate.Read(bits, read, bits.Length - read);
                if (n == 0) break;
                read += n;
            }
            // Mehr Daten als angekündigt: eine Bombe (oder kaputte Angaben) – nicht weiter entpacken
            Span<byte> probe = stackalloc byte[1];
            if (read == bits.Length && inflate.Read(probe) > 0) return GraphicDecode.TooLarge;
            return GraphicDecode.Ok;
        }
        catch (InvalidDataException)
        {
            return GraphicDecode.Invalid;
        }
    }

    /// <summary>Hex mit ASCII-Kompression; überzählige Daten werden ignoriert, fehlende bleiben weiß.</summary>
    private static GraphicDecode Hex(string data, byte[] bits, int widthBytes)
    {
        int rowNibbles = widthBytes * 2;
        long totalNibbles = (long)bits.Length * 2;
        long position = 0;
        int repeat = 0;
        foreach (char c in data)
        {
            if (position >= totalNibbles) break;
            int value = HexValue(c);
            if (value >= 0)
            {
                long count = Math.Max(1, repeat);
                repeat = 0;
                long end = Math.Min(totalNibbles, position + count);
                for (; position < end; position++) SetNibble(bits, position, value);
                continue;
            }
            if (c is >= 'G' and <= 'Y')
            {
                repeat += c - 'G' + 1;
                continue;
            }
            if (c is >= 'g' and <= 'z')
            {
                repeat += (c - 'g' + 1) * 20;
                continue;
            }
            switch (c)
            {
                case ',':
                {
                    // Rest der Zeile weiß
                    long rest = RowRest(position, rowNibbles);
                    position = Math.Min(totalNibbles, position + rest);
                    break;
                }
                case '!':
                {
                    // Rest der Zeile schwarz
                    long end = Math.Min(totalNibbles, position + RowRest(position, rowNibbles));
                    for (; position < end; position++) SetNibble(bits, position, 0xF);
                    break;
                }
                case ':':
                {
                    // Rest der Zeile wie die vorige Zeile
                    long end = Math.Min(totalNibbles, position + RowRest(position, rowNibbles));
                    for (; position < end; position++)
                    {
                        long above = position - rowNibbles;
                        SetNibble(bits, position, above >= 0 ? GetNibble(bits, above) : 0);
                    }
                    break;
                }
                case ' ' or '\t':
                    break;
                default:
                    return GraphicDecode.Invalid;
            }
            repeat = 0;
        }
        return GraphicDecode.Ok;
    }

    private static long RowRest(long position, int rowNibbles)
    {
        long rest = rowNibbles - position % rowNibbles;
        return rest == 0 ? rowNibbles : rest;
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => -1,
    };

    private static void SetNibble(byte[] bits, long position, int value)
    {
        long index = position >> 1;
        if ((position & 1) == 0) bits[index] = (byte)((bits[index] & 0x0F) | (value << 4));
        else bits[index] = (byte)((bits[index] & 0xF0) | value);
    }

    private static int GetNibble(byte[] bits, long position)
    {
        int b = bits[position >> 1];
        return (position & 1) == 0 ? b >> 4 : b & 0x0F;
    }

    /// <summary>Ganze Zahl eines Parameters (invariant, ohne Vorzeichen); null = leer oder ungültig.</summary>
    public static long? Number(string? text) =>
        long.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : null;
}
