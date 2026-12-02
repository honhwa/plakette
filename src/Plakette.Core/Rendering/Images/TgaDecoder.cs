// SPDX-License-Identifier: MIT
using System.Buffers.Binary;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Truevision Targa (TGA, auch mit den Endungen VDA, ICB, VST): Farbtabelle, Echtfarbe (15/16/24/32 Bit) und Graustufen,
/// unkomprimiert oder lauflängenkodiert, Ursprung oben oder unten, links oder rechts. Targa hat keine Kennung am Anfang:
/// erkannt wird es an der Fußzeile der Version 2 oder an der Endung und einem plausiblen Kopf.
/// </summary>
internal static class TgaDecoder
{
    private const int HeaderSize = 18;

    /// <summary>Hat die Datei die Fußzeile „TRUEVISION-XFILE.“ der Version 2?</summary>
    public static bool HasFooter(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderSize + 26 && data[^18..].SequenceEqual("TRUEVISION-XFILE.\0"u8);

    /// <summary>Ist der Kopf ein plausibler Targa-Kopf (Bildart, Farbtiefe, Größe, Länge der Daten)?</summary>
    public static bool IsHeaderValid(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize) return false;
        int idLength = data[0], mapType = data[1], type = data[2];
        int mapLength = BinaryPrimitives.ReadUInt16LittleEndian(data[5..]), mapDepth = data[7];
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]), height = BinaryPrimitives.ReadUInt16LittleEndian(data[14..]);
        int depth = data[16];
        if (mapType > 1 || width == 0 || height == 0) return false;
        bool ok = (type & 7) switch
        {
            1 => mapType == 1 && depth is 8 or 16 && mapDepth is 15 or 16 or 24 or 32 && mapLength > 0,
            2 => depth is 15 or 16 or 24 or 32,
            3 => depth is 8 or 16,
            _ => false,
        };
        if (!ok || type is not (1 or 2 or 3 or 9 or 10 or 11)) return false;
        long mapBytes = mapType == 1 ? (long)mapLength * ((mapDepth + 7) / 8) : 0;
        return HeaderSize + idLength + mapBytes < data.Length;
    }

    public static DecodedImage Decode(byte[] data)
    {
        if (!IsHeaderValid(data)) throw ImageDecodeException.Damaged();
        var header = data.AsSpan(0, HeaderSize);
        int idLength = header[0], mapType = header[1], type = header[2];
        int mapStart = BinaryPrimitives.ReadUInt16LittleEndian(header[3..]), mapLength = BinaryPrimitives.ReadUInt16LittleEndian(header[5..]);
        int mapDepth = header[7];
        int width = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]), height = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        int depth = header[16], descriptor = header[17];
        bool rle = type >= 9, rightToLeft = (descriptor & 0x10) != 0, topToBottom = (descriptor & 0x20) != 0;
        int alphaBits = descriptor & 0x0F;
        ImageLimits.CheckPixels(width, height);

        var reader = new ByteReader(data, HeaderSize + idLength);
        var map = Array.Empty<byte>();
        int mapEntry = (mapDepth + 7) / 8;
        if (mapType == 1)
        {
            var raw = reader.Bytes(mapLength * mapEntry);
            map = new byte[mapLength * 4];
            for (int i = 0; i < mapLength; i++) Color(raw.Slice(i * mapEntry, mapEntry), mapDepth, map.AsSpan(i * 4, 4), alphaBits > 0);
        }

        int pixelBytes = (depth + 7) / 8;
        long count = (long)width * height;
        var pixels = new byte[checked(count * pixelBytes)];
        if (!rle)
        {
            reader.Bytes(pixels.Length).CopyTo(pixels);
        }
        else
        {
            long written = 0;
            while (written < pixels.Length)
            {
                int packet = reader.Byte();
                int n = (packet & 0x7F) + 1;
                if (written + (long)n * pixelBytes > pixels.Length) throw ImageDecodeException.Damaged();
                if ((packet & 0x80) != 0)
                {
                    var value = reader.Bytes(pixelBytes);
                    for (int i = 0; i < n; i++, written += pixelBytes) value.CopyTo(pixels.AsSpan((int)written));
                }
                else
                {
                    reader.Bytes(n * pixelBytes).CopyTo(pixels.AsSpan((int)written));
                    written += n * pixelBytes;
                }
            }
        }

        // 32 Bit mit Alpha, aber alle Alphawerte 0: kein Alpha (häufig bei älteren Programmen)
        bool alpha = alphaBits > 0 && (depth == 32 || depth == 16 || (type & 7) == 1 && mapDepth == 32);
        using var buffer = new PixelBuffer(width, height, alpha);
        Span<byte> color = stackalloc byte[4];
        bool anyAlpha = false;
        for (int y = 0; y < height; y++)
        {
            int targetY = topToBottom ? y : height - 1 - y;
            var row = buffer.Row(targetY);
            for (int x = 0; x < width; x++)
            {
                int targetX = rightToLeft ? width - 1 - x : x;
                var source = pixels.AsSpan((int)(((long)y * width + x) * pixelBytes), pixelBytes);
                switch (type & 7)
                {
                    case 1:
                        int index = depth == 8 ? source[0] : BinaryPrimitives.ReadUInt16LittleEndian(source);
                        index -= mapStart;
                        if (index < 0 || index >= mapLength) throw ImageDecodeException.Damaged();
                        map.AsSpan(index * 4, 4).CopyTo(color);
                        break;
                    case 2:
                        Color(source, depth, color, alphaBits > 0);
                        break;
                    default:
                        color[0] = color[1] = color[2] = source[0];
                        color[3] = depth == 16 && alphaBits > 0 ? source[1] : (byte)255;
                        break;
                }
                anyAlpha |= color[3] != 0;
                color.CopyTo(row[(targetX * 4)..]);
            }
        }
        if (alpha && !anyAlpha)
        {
            var all = buffer.Pixels;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) all[y * buffer.RowBytes + x * 4 + 3] = 255;
        }
        return buffer.ToImage(ImageFormat.Tga, null, null);
    }

    /// <summary>Ein Pixel (BGR, BGRA oder 15/16 Bit ARRRRRGGGGGBBBBB) als BGRA.</summary>
    private static void Color(ReadOnlySpan<byte> source, int depth, Span<byte> bgra, bool alpha)
    {
        switch (depth)
        {
            case 15 or 16:
                int v = BinaryPrimitives.ReadUInt16LittleEndian(source);
                bgra[0] = (byte)((v & 0x1F) * 255 / 31);
                bgra[1] = (byte)(((v >> 5) & 0x1F) * 255 / 31);
                bgra[2] = (byte)(((v >> 10) & 0x1F) * 255 / 31);
                bgra[3] = depth == 16 && alpha ? ((v & 0x8000) != 0 ? (byte)255 : (byte)0) : (byte)255;
                break;
            case 24:
                bgra[0] = source[0];
                bgra[1] = source[1];
                bgra[2] = source[2];
                bgra[3] = 255;
                break;
            case 32:
                bgra[0] = source[0];
                bgra[1] = source[1];
                bgra[2] = source[2];
                bgra[3] = alpha ? source[3] : (byte)255;
                break;
            default:
                bgra[0] = bgra[1] = bgra[2] = source[0];
                bgra[3] = 255;
                break;
        }
    }
}
