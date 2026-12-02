// SPDX-License-Identifier: MIT
using System.Buffers.Binary;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// PCX (ZSoft Paintbrush, Versionen 0–5): 1 Bit, 2/4 Bit gepackt, 1 Bit × 2–4 Ebenen (EGA), 8 Bit mit Palette (VGA,
/// 256 Farben am Dateiende), 8 Bit × 3/4 Ebenen (RGB, RGBA); unkomprimiert oder lauflängenkodiert. Auflösung aus dem Kopf.
/// </summary>
internal static class PcxDecoder
{
    private const int HeaderSize = 128;

    /// <summary>Die 16 Farben der Standard-EGA-Palette (wenn die Datei keine nennt).</summary>
    private static readonly byte[] s_ega =
    [
        0, 0, 0, 0, 0, 170, 0, 170, 0, 0, 170, 170, 170, 0, 0, 170, 0, 170, 170, 85, 0, 170, 170, 170,
        85, 85, 85, 85, 85, 255, 85, 255, 85, 85, 255, 255, 255, 85, 85, 255, 85, 255, 255, 255, 85, 255, 255, 255,
    ];

    public static DecodedImage Decode(byte[] data)
    {
        if (data.Length < HeaderSize || data[0] != 0x0A) throw ImageDecodeException.Damaged();
        var header = data.AsSpan(0, HeaderSize);
        bool rle = header[2] == 1;
        int bits = header[3];
        int xMin = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]), yMin = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
        int xMax = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]), yMax = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
        int dpiX = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]), dpiY = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        int planes = header[65];
        int bytesPerLine = BinaryPrimitives.ReadUInt16LittleEndian(header[66..]);
        int width = xMax - xMin + 1, height = yMax - yMin + 1;
        if (width <= 0 || height <= 0 || planes is < 1 or > 4 || bits is not (1 or 2 or 4 or 8)) throw ImageDecodeException.Damaged();
        ImageLimits.CheckPixels(width, height);
        if ((long)bytesPerLine * 8 < (long)width * bits) throw ImageDecodeException.Damaged();

        // Palette: 256 Farben am Ende (8 Bit, eine Ebene), sonst 16 aus dem Kopf (alle 0 = Standard-EGA)
        ReadOnlySpan<byte> palette = header.Slice(16, 48);
        if (bits == 8 && planes == 1)
        {
            palette = data.Length >= HeaderSize + 769 && data[^769] == 0x0C ? data.AsSpan(data.Length - 768, 768) : default;
        }
        else if (!palette.ContainsAnyExcept((byte)0))
        {
            palette = s_ega;
        }

        int lineBytes = planes * bytesPerLine;
        var line = new byte[lineBytes];
        int position = HeaderSize;
        int pendingCount = 0;
        byte pendingValue = 0;
        bool alpha = bits == 8 && planes == 4;
        using var buffer = new PixelBuffer(width, height, alpha);
        for (int y = 0; y < height; y++)
        {
            // Läufe dürfen in der Praxis über Zeilengrenzen gehen: der Lauf wird in der nächsten Zeile fortgesetzt
            for (int i = 0; i < lineBytes; i++)
            {
                if (pendingCount > 0)
                {
                    line[i] = pendingValue;
                    pendingCount--;
                    continue;
                }
                if (position >= data.Length) throw ImageDecodeException.Damaged();
                byte value = data[position++];
                if (rle && (value & 0xC0) == 0xC0)
                {
                    int count = value & 0x3F;
                    if (position >= data.Length) throw ImageDecodeException.Damaged();
                    pendingValue = data[position++];
                    if (count == 0)
                    {
                        i--;
                        continue;
                    }
                    line[i] = pendingValue;
                    pendingCount = count - 1;
                }
                else
                {
                    line[i] = value;
                }
            }
            var row = buffer.Row(y);
            for (int x = 0; x < width; x++)
            {
                byte r, g, b, a = 255;
                if (bits == 8 && planes >= 3)
                {
                    r = line[x];
                    g = line[bytesPerLine + x];
                    b = line[2 * bytesPerLine + x];
                    if (planes == 4) a = line[3 * bytesPerLine + x];
                }
                else
                {
                    int index = 0;
                    for (int p = 0; p < planes; p++)
                    {
                        int bitPos = x * bits;
                        int v = (line[p * bytesPerLine + (bitPos >> 3)] >> (8 - bits - (bitPos & 7))) & ((1 << bits) - 1);
                        index |= v << (p * bits);
                    }
                    if (bits == 1 && planes == 1)
                    {
                        r = g = b = index == 0 ? (byte)0 : (byte)255;
                    }
                    else if (palette.IsEmpty)
                    {
                        // 8 Bit ohne Palette: Graustufen
                        r = g = b = (byte)index;
                    }
                    else
                    {
                        int p3 = index * 3;
                        if (p3 + 2 >= palette.Length) throw ImageDecodeException.Damaged();
                        r = palette[p3];
                        g = palette[p3 + 1];
                        b = palette[p3 + 2];
                    }
                }
                int o = x * 4;
                row[o] = b;
                row[o + 1] = g;
                row[o + 2] = r;
                row[o + 3] = a;
            }
        }
        return buffer.ToImage(ImageFormat.Pcx, ImageDecoder.Valid(dpiX), ImageDecoder.Valid(dpiY));
    }
}
