// SPDX-License-Identifier: MIT
using System.Buffers.Binary;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Alias/Wavefront PIX: Kopf mit Breite, Höhe, Versatz und Farbtiefe (8, 24 oder 32 Bit, big-endian), danach Läufe
/// (Anzahl, Pixel BGR bzw. BGRA bzw. Grau) von oben nach unten. Eine Datei mit der Endung .pix, die ein gültiger
/// Targa-Kopf ist, wird als Targa gelesen.
/// </summary>
internal static class AliasPixDecoder
{
    private const int HeaderSize = 10;

    public static bool IsHeaderValid(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize + 2) return false;
        int width = BinaryPrimitives.ReadUInt16BigEndian(data), height = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
        int depth = BinaryPrimitives.ReadUInt16BigEndian(data[8..]);
        return width > 0 && height > 0 && depth is 8 or 24 or 32;
    }

    public static DecodedImage Decode(byte[] data)
    {
        if (!IsHeaderValid(data)) throw ImageDecodeException.Damaged();
        int width = BinaryPrimitives.ReadUInt16BigEndian(data), height = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2));
        int depth = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(8));
        int bytes = depth / 8;
        ImageLimits.CheckPixels(width, height);
        using var buffer = new PixelBuffer(width, height, depth == 32);
        var reader = new ByteReader(data, HeaderSize);
        long total = (long)width * height, done = 0;
        var pixels = buffer.Pixels;
        while (done < total)
        {
            int count = reader.Byte();
            var value = reader.Bytes(bytes);
            if (count == 0 || done + count > total) throw ImageDecodeException.Damaged();
            for (int i = 0; i < count; i++, done++)
            {
                int y = (int)(done / width), x = (int)(done % width);
                int o = y * buffer.RowBytes + x * 4;
                if (bytes == 1)
                {
                    pixels[o] = pixels[o + 1] = pixels[o + 2] = value[0];
                    pixels[o + 3] = 255;
                }
                else
                {
                    pixels[o] = value[0];
                    pixels[o + 1] = value[1];
                    pixels[o + 2] = value[2];
                    pixels[o + 3] = bytes == 4 ? value[3] : (byte)255;
                }
            }
        }
        return buffer.ToImage(ImageFormat.AliasPix, null, null);
    }
}
