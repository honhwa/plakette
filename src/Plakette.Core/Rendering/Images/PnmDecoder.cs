// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Portable Anymap (Netpbm): PBM, PGM, PPM als Text (P1–P3) oder binär (P4–P6) und PAM (P7: Graustufen, RGB, je mit
/// Alpha, Schwarzweiß); Höchstwert bis 65535.
/// </summary>
internal static class PnmDecoder
{
    public static DecodedImage Decode(byte[] data)
    {
        if (data.Length < 3 || data[0] != 'P') throw ImageDecodeException.Damaged();
        char kind = (char)data[1];
        int position = 2;
        int width, height, maxValue = 1, channels;
        bool alpha = false;
        if (kind == '7')
        {
            (width, height, channels, maxValue, alpha, position) = PamHeader(data, position);
        }
        else
        {
            width = Number(data, ref position);
            height = Number(data, ref position);
            if (kind is not ('1' or '4')) maxValue = Number(data, ref position);
            channels = kind is '3' or '6' ? 3 : 1;
            // Genau ein Leerraum nach dem Kopf (binär)
            if (kind is >= '4' and <= '6') position++;
        }
        if (maxValue is < 1 or > 65535 || kind is < '1' or > '7') throw ImageDecodeException.Damaged();
        ImageLimits.CheckPixels(width, height);
        // PAM „BLACKANDWHITE“: 0 = schwarz wie bei Graustufen (anders als PBM)
        bool bitmap = kind == '7' && maxValue == 1 && channels == 1;
        int sampleBytes = maxValue > 255 ? 2 : 1;

        using var buffer = new PixelBuffer(width, height, alpha);
        int bitRowBytes = (width + 7) / 8;
        Span<int> s = stackalloc int[4];
        for (int y = 0; y < height; y++)
        {
            var row = buffer.Row(y);
            for (int x = 0; x < width; x++)
            {
                byte r, g, b, a = 255;
                if (kind == '4')
                {
                    int index = position + y * bitRowBytes + (x >> 3);
                    if (index >= data.Length) throw ImageDecodeException.Damaged();
                    r = g = b = ((data[index] >> (7 - (x & 7))) & 1) == 1 ? (byte)0 : (byte)255;
                }
                else if (kind == '1')
                {
                    r = g = b = Number(data, ref position, bit: true) == 1 ? (byte)0 : (byte)255;
                }
                else
                {
                    for (int c = 0; c < channels; c++)
                        s[c] = kind is '2' or '3' ? Number(data, ref position) : Binary(data, ref position, sampleBytes);
                    int Scale(int v) => Math.Clamp(v, 0, maxValue) * 255 / maxValue;
                    if (bitmap)
                    {
                        r = g = b = s[0] == 0 ? (byte)0 : (byte)255;
                    }
                    else if (channels >= 3)
                    {
                        r = (byte)Scale(s[0]);
                        g = (byte)Scale(s[1]);
                        b = (byte)Scale(s[2]);
                        if (alpha) a = (byte)Scale(s[3]);
                    }
                    else
                    {
                        r = g = b = (byte)Scale(s[0]);
                        if (alpha) a = (byte)Scale(s[1]);
                    }
                }
                int o = x * 4;
                row[o] = b;
                row[o + 1] = g;
                row[o + 2] = r;
                row[o + 3] = a;
            }
        }
        return buffer.ToImage(ImageFormat.Pnm, null, null);
    }

    /// <summary>Kopf von PAM: WIDTH, HEIGHT, DEPTH, MAXVAL, TUPLTYPE bis ENDHDR.</summary>
    private static (int Width, int Height, int Depth, int MaxValue, bool Alpha, int Position) PamHeader(byte[] data, int position)
    {
        int width = 0, height = 0, depth = 0, max = 0;
        string tuple = "";
        while (true)
        {
            string line = Line(data, ref position).Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts[0] == "ENDHDR") break;
            if (parts.Length < 2) throw ImageDecodeException.Damaged();
            int value = int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1;
            switch (parts[0])
            {
                case "WIDTH": width = value; break;
                case "HEIGHT": height = value; break;
                case "DEPTH": depth = value; break;
                case "MAXVAL": max = value; break;
                case "TUPLTYPE": tuple = parts[1]; break;
            }
        }
        if (depth is < 1 or > 4) throw ImageDecodeException.Damaged();
        bool alpha = tuple.EndsWith("_ALPHA", StringComparison.Ordinal) || depth is 2 or 4;
        return (width, height, depth, max, alpha, position);
    }

    private static string Line(byte[] data, ref int position)
    {
        int start = position;
        while (position < data.Length && data[position] != '\n') position++;
        if (position >= data.Length) throw ImageDecodeException.Damaged();
        return Encoding.ASCII.GetString(data, start, position++ - start);
    }

    /// <summary>Nächste Zahl im Textteil (Leerraum und Kommentare „#“ bis Zeilenende überspringen); P1 erlaubt Ziffern ohne Trenner.</summary>
    private static int Number(byte[] data, ref int position, bool bit = false)
    {
        while (position < data.Length)
        {
            byte c = data[position];
            if (c == '#')
            {
                while (position < data.Length && data[position] != '\n') position++;
            }
            else if (c is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'\v' or (byte)'\f')
            {
                position++;
            }
            else break;
        }
        if (position >= data.Length || data[position] is < (byte)'0' or > (byte)'9') throw ImageDecodeException.Damaged();
        if (bit) return data[position++] - '0';
        long value = 0;
        while (position < data.Length && data[position] is >= (byte)'0' and <= (byte)'9')
        {
            value = value * 10 + data[position++] - '0';
            if (value > int.MaxValue) throw ImageDecodeException.Damaged();
        }
        return (int)value;
    }

    private static int Binary(byte[] data, ref int position, int bytes)
    {
        if (position + bytes > data.Length) throw ImageDecodeException.Damaged();
        int value = bytes == 2 ? data[position] << 8 | data[position + 1] : data[position];
        position += bytes;
        return value;
    }
}
