// SPDX-License-Identifier: MIT
using SkiaSharp;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Ziel der eigenen Leser (PCX, PSD, Targa, PNM, Alias PIX, TIFF, JPEG 2000): ein BGRA-Bitmap (nicht vormultipliziert),
/// in das zeilenweise geschrieben wird. Die Größe wird vor dem Anlegen gegen <see cref="ImageLimits.MaxSourcePixels"/>
/// geprüft; danach wird daraus ohne Kopie ein <see cref="RasterImage"/>.
/// </summary>
internal sealed class PixelBuffer : IDisposable
{
    private SKBitmap? _bitmap;

    public PixelBuffer(int width, int height, bool alpha = true)
    {
        ImageLimits.CheckPixels(width, height);
        Width = width;
        Height = height;
        _bitmap = LabelRenderer.Allocate(width, height, alpha ? SKAlphaType.Unpremul : SKAlphaType.Opaque);
        // Durchsichtig bzw. weiß beginnen: nicht geschriebene Pixel (z. B. abgebrochene Daten) fallen nicht zufällig aus
        _bitmap.Erase(alpha ? SKColors.Transparent : SKColors.White);
        RowBytes = _bitmap.RowBytes;
    }

    public int Width { get; }
    public int Height { get; }
    public int RowBytes { get; }

    /// <summary>Alle Pixel (BGRA), Zeile für Zeile mit <see cref="RowBytes"/>.</summary>
    public Span<byte> Pixels => (_bitmap ?? throw new ObjectDisposedException(nameof(PixelBuffer))).GetPixelSpan();

    /// <summary>Eine Zeile (BGRA, <see cref="Width"/> × 4 Bytes).</summary>
    public Span<byte> Row(int y) => Pixels.Slice(y * RowBytes, Width * 4);

    /// <summary>Setzt ein Pixel.</summary>
    public void Set(int x, int y, byte r, byte g, byte b, byte a = 255)
    {
        var row = Row(y);
        int i = x * 4;
        row[i] = b;
        row[i + 1] = g;
        row[i + 2] = r;
        row[i + 3] = a;
    }

    /// <summary>Das fertige Bild; der Puffer ist danach leer.</summary>
    public RasterImage ToImage(ImageFormat format, double? dpiX, double? dpiY, int pageCount = 1)
    {
        var bitmap = _bitmap ?? throw new ObjectDisposedException(nameof(PixelBuffer));
        _bitmap = null;
        bitmap.NotifyPixelsChanged();
        return RasterImage.FromBitmap(bitmap, format, dpiX, dpiY, pageCount);
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }
}

/// <summary>Lesen aus einem Byte-Feld mit Prüfung der Grenzen (abgeschnittene Daten = beschädigt).</summary>
internal ref struct ByteReader
{
    private readonly ReadOnlySpan<byte> _data;

    public ByteReader(ReadOnlySpan<byte> data, int position = 0)
    {
        _data = data;
        Position = position;
    }

    public int Position { get; set; }
    public readonly int Remaining => _data.Length - Position;
    public readonly int Length => _data.Length;

    public byte Byte()
    {
        if (Position >= _data.Length) throw ImageDecodeException.Damaged();
        return _data[Position++];
    }

    public ReadOnlySpan<byte> Bytes(int count)
    {
        if (count < 0 || count > Remaining) throw ImageDecodeException.Damaged();
        var result = _data.Slice(Position, count);
        Position += count;
        return result;
    }

    public ushort UInt16BigEndian() => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(Bytes(2));
    public uint UInt32BigEndian() => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(Bytes(4));
    public ushort UInt16LittleEndian() => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));

    public void Skip(long count)
    {
        if (count < 0 || count > Remaining) throw ImageDecodeException.Damaged();
        Position += (int)count;
    }
}
