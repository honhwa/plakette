// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.IO.Compression;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Photoshop (PSD, große Dokumente PSB): das zusammengesetzte Bild aus dem letzten Abschnitt der Datei (Ebenen werden
/// nicht einzeln gelesen). Farbmodi Bitmap, Graustufen, Duplex, indiziert, RGB, CMYK, Lab und Mehrkanal (erster Kanal);
/// 1, 8, 16 und 32 Bit; unkomprimiert, PackBits oder ZIP. Transparenz des zusammengesetzten Bildes, wenn die Datei sie
/// ausweist; Auflösung aus den Bildressourcen.
/// </summary>
internal static class PsdDecoder
{
    private const ushort ResolutionResource = 0x03ED;

    public static DecodedImage Decode(byte[] data)
    {
        var reader = new ByteReader(data);
        if (!reader.Bytes(4).SequenceEqual("8BPS"u8)) throw ImageDecodeException.Damaged();
        int version = reader.UInt16BigEndian();
        if (version is not (1 or 2)) throw ImageDecodeException.Damaged();
        bool large = version == 2;
        reader.Skip(6);
        int channels = reader.UInt16BigEndian();
        uint height = reader.UInt32BigEndian(), width = reader.UInt32BigEndian();
        int depth = reader.UInt16BigEndian();
        int mode = reader.UInt16BigEndian();
        if (channels is < 1 or > 56 || depth is not (1 or 8 or 16 or 32) || width == 0 || height == 0) throw ImageDecodeException.Damaged();
        ImageLimits.CheckPixels(width, height);

        // Farbtabelle (indiziert: 256 × R, dann G, dann B)
        uint colorLength = reader.UInt32BigEndian();
        var colorData = reader.Bytes(checked((int)colorLength));
        // Bildressourcen: Auflösung
        uint resourceLength = reader.UInt32BigEndian();
        var (dpiX, dpiY) = Resolution(reader.Bytes(checked((int)resourceLength)));
        // Ebenen und Masken überspringen; eine negative Ebenenzahl sagt: der erste Zusatzkanal ist die Transparenz
        long layerLength = large ? ((long)reader.UInt32BigEndian() << 32) | reader.UInt32BigEndian() : reader.UInt32BigEndian();
        bool mergedAlpha = false;
        if (layerLength >= (large ? 10 : 6))
        {
            var layers = new ByteReader(data, reader.Position);
            long infoLength = large ? ((long)layers.UInt32BigEndian() << 32) | layers.UInt32BigEndian() : layers.UInt32BigEndian();
            if (infoLength >= 2) mergedAlpha = (short)layers.UInt16BigEndian() < 0;
        }
        reader.Skip(layerLength);

        int colorChannels = mode switch
        {
            3 => 3,
            4 => 4,
            9 => 3,
            _ => 1,
        };
        if (channels < colorChannels) throw ImageDecodeException.Damaged();
        bool alpha = mergedAlpha && channels > colorChannels;
        int used = colorChannels + (alpha ? 1 : 0);
        int w = (int)width, h = (int)height;
        int rowBytes = (w * depth + 7) / 8;
        var planes = ReadPlanes(data, ref reader, channels, used, h, rowBytes, depth, large);

        using var buffer = new PixelBuffer(w, h, alpha);
        for (int y = 0; y < h; y++)
        {
            var row = buffer.Row(y);
            for (int x = 0; x < w; x++)
            {
                byte Sample(int channel) => Value(planes[channel], y * rowBytes, x, depth);
                byte r, g, b, a = alpha ? Sample(colorChannels) : (byte)255;
                switch (mode)
                {
                    case 0:
                        // Bitmap: 1 = schwarz
                        r = g = b = (byte)(Sample(0) == 0 ? 255 : 0);
                        break;
                    case 2:
                        int index = Sample(0);
                        if (colorData.Length < 768) throw ImageDecodeException.Damaged();
                        r = colorData[index];
                        g = colorData[256 + index];
                        b = colorData[512 + index];
                        break;
                    case 3:
                        r = Sample(0);
                        g = Sample(1);
                        b = Sample(2);
                        break;
                    case 4:
                        // CMYK wird invertiert gespeichert (255 = keine Farbe)
                        int k = Sample(3);
                        r = (byte)(Sample(0) * k / 255);
                        g = (byte)(Sample(1) * k / 255);
                        b = (byte)(Sample(2) * k / 255);
                        break;
                    case 9:
                        (r, g, b) = LabToRgb(Sample(0), Sample(1), Sample(2));
                        break;
                    default:
                        // Graustufen, Duplex, Mehrkanal: der erste Kanal
                        r = g = b = Sample(0);
                        break;
                }
                int o = x * 4;
                row[o] = b;
                row[o + 1] = g;
                row[o + 2] = r;
                row[o + 3] = a;
            }
        }
        return buffer.ToImage(ImageFormat.Psd, dpiX, dpiY);
    }

    /// <summary>Größte Datenmenge aller gelesenen Kanäle zusammen (SEC-023: 256 MiB statt 768 MiB).</summary>
    internal const long MaxPlaneBytes = 256L * 1024 * 1024;

    /// <summary>Ein Wert eines Kanals auf 0 … 255 (16 Bit: oberes Byte, 32 Bit: Gleitkomma 0 … 1, 1 Bit: 0 oder 1).</summary>
    private static byte Value(byte[] plane, int rowStart, int x, int depth) => depth switch
    {
        8 => plane[rowStart + x],
        16 => plane[rowStart + 2 * x],
        32 => (byte)Math.Clamp(BinaryPrimitives.ReadSingleBigEndian(plane.AsSpan(rowStart + 4 * x)) * 255 + 0.5f, 0, 255),
        _ => (byte)((plane[rowStart + (x >> 3)] >> (7 - (x & 7))) & 1),
    };

    /// <summary>Liest die ersten <paramref name="used"/> Kanäle des zusammengesetzten Bildes.</summary>
    private static byte[][] ReadPlanes(byte[] data, ref ByteReader reader, int channels, int used, int height, int rowBytes, int depth, bool large)
    {
        int compression = reader.UInt16BigEndian();
        long planeBytes = (long)rowBytes * height;
        // SEC-023: Alle Kanäle zusammen höchstens MaxPlaneBytes (z. B. 64 Mio. Pixel mit 8 Bit und Alpha), und nur so viel,
        // wie die gepackten Daten überhaupt ergeben können – geprüft, bevor etwas angelegt wird
        long total = planeBytes * used;
        if (total > MaxPlaneBytes) throw new ImageDecodeException(ImageLimits.TooManyPixels(rowBytes * 8L / depth, height));
        long remaining = data.Length - reader.Position;
        var planes = new byte[used][];
        switch (compression)
        {
            case 0:
                if (remaining < total) throw ImageDecodeException.Damaged();
                for (int c = 0; c < used; c++) planes[c] = reader.Bytes(checked((int)planeBytes)).ToArray();
                break;
            case 1:
            {
                int countSize = large ? 4 : 2;
                var counts = reader.Bytes(checked(channels * height * countSize));
                int position = reader.Position;
                // PackBits macht aus 2 Bytes höchstens 128: weniger gepackte Daten können die Kanäle nicht füllen
                long packed = 0;
                for (int index = 0; index < Math.Min(channels, used) * height; index++)
                    packed += large ? BinaryPrimitives.ReadUInt32BigEndian(counts[(index * 4)..]) : BinaryPrimitives.ReadUInt16BigEndian(counts[(index * 2)..]);
                if (position + packed > data.Length || packed * 64 < total) throw ImageDecodeException.Damaged();
                for (int c = 0; c < channels && c < used; c++)
                {
                    var plane = new byte[planeBytes];
                    for (int y = 0; y < height; y++)
                    {
                        int index = c * height + y;
                        long length = large ? BinaryPrimitives.ReadUInt32BigEndian(counts[(index * 4)..]) : BinaryPrimitives.ReadUInt16BigEndian(counts[(index * 2)..]);
                        if (position + length > data.Length) throw ImageDecodeException.Damaged();
                        PackBits(data.AsSpan(position, (int)length), plane.AsSpan(y * rowBytes, rowBytes));
                        position += (int)length;
                    }
                    planes[c] = plane;
                }
                break;
            }
            case 2 or 3:
            {
                // ZIP über alle Kanäle; 3 = mit Vorhersage (Differenzen je Zeile). Deflate packt höchstens etwa 1032:1
                if (remaining * 1032 < total) throw ImageDecodeException.Damaged();
                using var input = new MemoryStream(data, reader.Position, data.Length - reader.Position, writable: false);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                for (int c = 0; c < used; c++)
                {
                    var plane = new byte[planeBytes];
                    zlib.ReadExactly(plane);
                    if (compression == 3) Unpredict(plane, rowBytes, height, depth);
                    planes[c] = plane;
                }
                break;
            }
            default:
                throw ImageDecodeException.Damaged();
        }
        return planes;
    }

    /// <summary>PackBits (Apple): n ≥ 0 → n + 1 Bytes wörtlich, n &lt; 0 → nächstes Byte 1 − n Mal.</summary>
    internal static void PackBits(ReadOnlySpan<byte> source, Span<byte> target)
    {
        int s = 0, t = 0;
        while (t < target.Length)
        {
            if (s >= source.Length) throw ImageDecodeException.Damaged();
            int n = (sbyte)source[s++];
            if (n >= 0)
            {
                int count = n + 1;
                if (s + count > source.Length || t + count > target.Length) throw ImageDecodeException.Damaged();
                source.Slice(s, count).CopyTo(target[t..]);
                s += count;
                t += count;
            }
            else if (n != -128)
            {
                int count = 1 - n;
                if (s >= source.Length || t + count > target.Length) throw ImageDecodeException.Damaged();
                target.Slice(t, count).Fill(source[s++]);
                t += count;
            }
        }
    }

    private static void Unpredict(byte[] plane, int rowBytes, int height, int depth)
    {
        for (int y = 0; y < height; y++)
        {
            var row = plane.AsSpan(y * rowBytes, rowBytes);
            if (depth == 16)
            {
                for (int i = 2; i + 1 < row.Length; i += 2)
                {
                    ushort value = (ushort)(BinaryPrimitives.ReadUInt16BigEndian(row[(i - 2)..]) + BinaryPrimitives.ReadUInt16BigEndian(row[i..]));
                    BinaryPrimitives.WriteUInt16BigEndian(row[i..], value);
                }
            }
            else
            {
                for (int i = 1; i < row.Length; i++) row[i] = (byte)(row[i] + row[i - 1]);
            }
        }
    }

    /// <summary>Auflösung aus der Ressource 0x03ED (16.16-Festkomma, Einheit Pixel je Zoll oder je cm).</summary>
    private static (double? X, double? Y) Resolution(ReadOnlySpan<byte> resources)
    {
        var reader = new ByteReader(resources);
        while (reader.Remaining >= 12)
        {
            if (!reader.Bytes(4).SequenceEqual("8BIM"u8)) break;
            ushort id = reader.UInt16BigEndian();
            int nameLength = reader.Byte();
            reader.Skip(nameLength + ((nameLength + 1) % 2));
            int size = (int)reader.UInt32BigEndian();
            if (size < 0 || size > reader.Remaining) break;
            var block = reader.Bytes(size);
            if (size % 2 == 1 && reader.Remaining > 0) reader.Skip(1);
            if (id != ResolutionResource || block.Length < 16) continue;
            double x = BinaryPrimitives.ReadInt32BigEndian(block) / 65536.0;
            double y = BinaryPrimitives.ReadInt32BigEndian(block[8..]) / 65536.0;
            if (BinaryPrimitives.ReadUInt16BigEndian(block[4..]) == 2) x *= 2.54;
            if (BinaryPrimitives.ReadUInt16BigEndian(block[12..]) == 2) y *= 2.54;
            return (ImageDecoder.Valid(x), ImageDecoder.Valid(y));
        }
        return (null, null);
    }

    /// <summary>CIE-Lab (8 Bit wie in PSD: L 0 … 255, a/b mit 128 = 0) nach sRGB (Weißpunkt D50, vereinfacht).</summary>
    internal static (byte R, byte G, byte B) LabToRgb(byte l8, byte a8, byte b8)
    {
        double l = l8 * 100.0 / 255, a = a8 - 128.0, bb = b8 - 128.0;
        double fy = (l + 16) / 116, fx = fy + a / 500, fz = fy - bb / 200;
        static double F(double t) => t > 6.0 / 29 ? t * t * t : 3 * (6.0 / 29) * (6.0 / 29) * (t - 4.0 / 29);
        double x = 0.9642 * F(fx), y = F(fy), z = 0.8249 * F(fz);
        // Bradford D50 → D65 und XYZ → linear sRGB in einem Schritt
        double rl = 3.1338561 * x - 1.6168667 * y - 0.4906146 * z;
        double gl = -0.9787684 * x + 1.9161415 * y + 0.0334540 * z;
        double bl = 0.0719453 * x - 0.2289914 * y + 1.4052427 * z;
        static byte G(double v)
        {
            v = Math.Clamp(v, 0, 1);
            v = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            return (byte)Math.Round(v * 255);
        }
        return (G(rl), G(gl), G(bl));
    }
}
