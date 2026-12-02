// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Export;

/// <summary>
/// Schreibt ein 1-Bit-Bild als PNG mit Bittiefe 1 (je Druckerpunkt ein Bit, verlustfrei) und der Auflösung im
/// <c>pHYs</c>-Block, damit Programme die echte Größe kennen. Ohne Farben Graustufen (0 = schwarz), mit Farben eine
/// Palette aus Hintergrund und Druckfarbe.
/// </summary>
internal static class MonochromePng
{
    private static readonly uint[] s_crcTable = CreateCrcTable();

    /// <summary>Schreibt <paramref name="bitmap"/> (schwarz/weiß, BGRA); Pixel dunkler als die Mitte gelten als schwarz.</summary>
    public static void Write(Stream output, SKBitmap bitmap, int dpi, SKColor? foreground, SKColor? background, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(bitmap);
        int width = bitmap.Width, height = bitmap.Height;
        bool palette = foreground is not null || background is not null;
        int rowBytes = (width + 7) / 8;

        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 1; // Bittiefe
        header[9] = (byte)(palette ? 3 : 0); // Palette bzw. Graustufen
        header[10] = 0;
        header[11] = 0;
        header[12] = 0;
        Chunk(output, "IHDR", header);
        if (palette)
        {
            var bg = background ?? SKColors.White;
            var fg = foreground ?? SKColors.Black;
            // Index 0 = Hintergrund, 1 = Druck
            Chunk(output, "PLTE", [bg.Red, bg.Green, bg.Blue, fg.Red, fg.Green, fg.Blue]);
        }
        Span<byte> phys = stackalloc byte[9];
        uint perMeter = (uint)Math.Round(Units.DotsPerMm(dpi) * 1000);
        BinaryPrimitives.WriteUInt32BigEndian(phys, perMeter);
        BinaryPrimitives.WriteUInt32BigEndian(phys[4..], perMeter);
        phys[8] = 1; // Meter
        Chunk(output, "pHYs", phys);
        Chunk(output, "tEXt", Encoding.Latin1.GetBytes("Software\0Plakette"));
        // Titel als UTF-8 (iTXt: Schlüssel, ohne Kompression, ohne Sprache und übersetzten Schlüssel)
        if (!string.IsNullOrEmpty(title)) Chunk(output, "iTXt", [.. Encoding.ASCII.GetBytes("Title\0\0\0\0\0"), .. Encoding.UTF8.GetBytes(title)]);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var pixels = bitmap.GetPixelSpan();
            int stride = bitmap.RowBytes;
            var row = new byte[rowBytes + 1];
            for (int y = 0; y < height; y++)
            {
                Array.Clear(row);
                // Filter 0 (keiner)
                for (int x = 0; x < width; x++)
                {
                    int i = y * stride + x * 4;
                    bool black = pixels[i] + pixels[i + 1] + pixels[i + 2] < 3 * 128;
                    // Graustufen: 1 = weiß; Palette: 1 = Druckfarbe
                    if (black == palette) row[1 + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
                zlib.Write(row);
            }
        }
        Chunk(output, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        Chunk(output, "IEND", []);
    }

    private static void Chunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        Span<byte> name = stackalloc byte[4];
        Encoding.ASCII.GetBytes(type, name);
        output.Write(name);
        output.Write(data);
        uint crc = Crc(0xFFFFFFFF, name);
        crc = Crc(crc, data) ^ 0xFFFFFFFF;
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
        output.Write(tail);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data) crc = s_crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
