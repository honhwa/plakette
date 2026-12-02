// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Plakette.Core.Printing.Languages;
using SkiaSharp;

namespace Plakette.Core.Import.PrinterCode;

/// <summary>Ergebnis des Entpackens eines Bildes aus Druckdaten.</summary>
internal enum ImageDecode
{
    /// <summary>Entpackt.</summary>
    Ok,
    /// <summary>Größer als erlaubt (Maße oder Budget).</summary>
    TooLarge,
    /// <summary>Format wird nicht gelesen.</summary>
    Unsupported,
    /// <summary>Daten kaputt.</summary>
    Invalid,
}

/// <summary>
/// Bilder in Druckdaten: Windows-BMP (öffentliches Format: BITMAPFILEHEADER, BITMAPINFOHEADER), PNG/GIF/JPEG über SkiaSharp,
/// 1-Bit-PCX (öffentliches ZSoft-PCX-Format, RLE) und das 1-Bit-PNG, das Plakette als Bild ins Etikett legt. Maße werden vor
/// dem Entpacken geprüft (SEC-017).
/// </summary>
internal static class PrinterCodeImages
{
    /// <summary>Größte Breite bzw. Höhe eines Bildes in Punkten.</summary>
    public const int MaxSide = 32_000;

    /// <summary>Größte Zahl der Punkte eines Bildes.</summary>
    public const long MaxPixels = 64L * 1024 * 1024;

    /// <summary>
    /// Länge eines BMP am Anfang von <paramref name="data"/> laut Dateikopf (Feld bfSize); null, wenn dort kein BMP mit
    /// glaubhafter Länge beginnt.
    /// </summary>
    public static int? BmpLength(ReadOnlySpan<byte> data)
    {
        if (data.Length < 26 || data[0] != (byte)'B' || data[1] != (byte)'M') return null;
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(data[2..]);
        return size is >= 26 and <= int.MaxValue ? (int)size : null;
    }

    /// <summary>
    /// Entpackt ein Bild (BMP, PNG, GIF, JPEG …) mit fester Schwelle 128 in 1 Bit; Transparenz gilt als weiß.
    /// <paramref name="budget"/> ist der noch erlaubte Speicher in Bytes; <paramref name="used"/> der verbrauchte.
    /// </summary>
    public static ImageDecode Decode(byte[] data, long budget, out MonoBitmap? bitmap, out long used, out int width, out int height)
    {
        bitmap = null;
        used = 0;
        width = height = 0;
        if (data.Length >= 4 && data[0] == 0x0A && data[2] == 1) return DecodePcx(data, budget, out bitmap, out used, out width, out height);
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var codec = SKCodec.Create(stream);
            if (codec is null) return ImageDecode.Invalid;
            var info = codec.Info;
            width = info.Width;
            height = info.Height;
            if (width <= 0 || height <= 0) return ImageDecode.Invalid;
            if (width > MaxSide || height > MaxSide || (long)width * height > MaxPixels) return ImageDecode.TooLarge;
            long unpacked = (long)width * height * 4 + (width + 7L) / 8 * height;
            if (unpacked > budget) return ImageDecode.TooLarge;
            using var decoded = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            if (codec.GetPixels(decoded.Info, decoded.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                return ImageDecode.Invalid;
            var result = new MonoBitmap(width, height);
            var pixels = decoded.Pixels;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var c = pixels[y * width + x];
                    double luminance = c.Alpha < 128 ? 255 : 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
                    if (luminance < 128) result.Set(x, y);
                }
            }
            used = unpacked;
            bitmap = result;
            return ImageDecode.Ok;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return ImageDecode.Invalid;
        }
    }

    /// <summary>
    /// PCX mit einer Ebene und 1 Bit je Punkt (Kopf 128 Bytes: Version, Kodierung 1 = RLE, Bits je Punkt, Fenster
    /// Xmin/Ymin/Xmax/Ymax, Ebenen, Bytes je Zeile; Daten RLE: Byte ≥ C0h = Wiederholung der unteren 6 Bit für das nächste
    /// Byte). Bit 1 = weiß (Farbe 1 der Standardpalette), 0 = schwarz. Andere PCX-Arten: nicht gelesen.
    /// </summary>
    private static ImageDecode DecodePcx(byte[] data, long budget, out MonoBitmap? bitmap, out long used, out int width, out int height)
    {
        bitmap = null;
        used = 0;
        width = height = 0;
        if (data.Length < 128) return ImageDecode.Invalid;
        int bits = data[3], planes = data[65];
        int xmin = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4)), ymin = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
        int xmax = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8)), ymax = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(10));
        int bytesPerLine = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(66));
        if (bits != 1 || planes != 1) return ImageDecode.Unsupported;
        width = xmax - xmin + 1;
        height = ymax - ymin + 1;
        if (width <= 0 || height <= 0 || bytesPerLine * 8 < width) return ImageDecode.Invalid;
        if (width > MaxSide || height > MaxSide || (long)width * height > MaxPixels) return ImageDecode.TooLarge;
        long unpacked = (long)bytesPerLine * height;
        if (unpacked > budget) return ImageDecode.TooLarge;
        var result = new MonoBitmap(width, height);
        var line = new byte[bytesPerLine];
        int at = 128;
        for (int y = 0; y < height; y++)
        {
            int filled = 0;
            while (filled < bytesPerLine)
            {
                if (at >= data.Length) return ImageDecode.Invalid;
                byte b = data[at++];
                int count = 1;
                if ((b & 0xC0) == 0xC0)
                {
                    count = b & 0x3F;
                    if (at >= data.Length) return ImageDecode.Invalid;
                    b = data[at++];
                }
                for (int k = 0; k < count && filled < bytesPerLine; k++) line[filled++] = b;
            }
            for (int x = 0; x < width; x++)
                if ((line[x >> 3] & (0x80 >> (x & 7))) == 0) result.Set(x, y);
        }
        used = unpacked;
        bitmap = result;
        return ImageDecode.Ok;
    }

    /// <summary>Das Bild auf dem Kopf (Zeilen vertauscht).</summary>
    public static MonoBitmap FlipVertical(MonoBitmap bitmap)
    {
        var result = new MonoBitmap(bitmap.Width, bitmap.Height);
        for (int y = 0; y < bitmap.Height; y++)
            bitmap.Bits.AsSpan(y * bitmap.RowBytes, bitmap.RowBytes).CopyTo(result.Bits.AsSpan((bitmap.Height - 1 - y) * bitmap.RowBytes));
        return result;
    }

    /// <summary>Ein 1-Bit-Bild aus Zeilen zu <paramref name="rowBytes"/> Bytes (Bit 1 = schwarz, höchstwertiges Bit links).</summary>
    public static MonoBitmap FromRows(ReadOnlySpan<byte> bits, int rowBytes, int rows)
    {
        var result = new MonoBitmap(rowBytes * 8, rows);
        bits[..Math.Min(bits.Length, rowBytes * rows)].CopyTo(result.Bits);
        return result;
    }

    /// <summary>Das Bild als PNG (Graustufen, schwarz/weiß), genau Punkt für Punkt.</summary>
    public static byte[] Png(MonoBitmap bitmap)
    {
        int width = Math.Max(1, bitmap.Width), height = Math.Max(1, bitmap.Height);
        using var sk = new SKBitmap(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque));
        var row = new byte[sk.RowBytes];
        nint pixels = sk.GetPixels();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++) row[x] = y < bitmap.Height && x < bitmap.Width && bitmap.Get(x, y) ? (byte)0 : (byte)255;
            Marshal.Copy(row, 0, pixels + y * sk.RowBytes, sk.RowBytes);
        }
        using var image = SKImage.FromBitmap(sk);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
