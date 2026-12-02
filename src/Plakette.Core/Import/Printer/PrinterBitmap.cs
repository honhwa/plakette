// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Plakette.Core.Import.Printer;

/// <summary>Ein 1-Bit-Bild aus Druckdaten (schwarz = true), mit der Ausgabe als PNG für ein Bildobjekt.</summary>
internal sealed class PrinterBitmap
{
    private readonly bool[] _black;

    /// <summary>Leeres (weißes) Bild.</summary>
    public PrinterBitmap(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        _black = new bool[(long)width * height];
    }

    /// <summary>Breite in Punkten.</summary>
    public int Width { get; }

    /// <summary>Höhe in Punkten.</summary>
    public int Height { get; }

    /// <summary>Ist der Punkt schwarz?</summary>
    public bool IsBlack(int x, int y) => _black[(long)y * Width + x];

    /// <summary>Setzt einen Punkt.</summary>
    public void Set(int x, int y, bool black) => _black[(long)y * Width + x] = black;

    /// <summary>Gibt es einen schwarzen Punkt?</summary>
    public bool AnyBlack => Array.IndexOf(_black, true) >= 0;

    /// <summary>
    /// Bild aus Zeilen zu <paramref name="rowBytes"/> Bytes, höchstwertiges Bit links. <paramref name="oneIsBlack"/>: ein
    /// gesetztes Bit ist schwarz (sonst ein gelöschtes). Fehlende Bytes am Ende bleiben weiß.
    /// </summary>
    public static PrinterBitmap FromRows(ReadOnlySpan<byte> data, int rowBytes, int height, bool oneIsBlack)
    {
        var bitmap = new PrinterBitmap(rowBytes * 8, height);
        for (int y = 0; y < height; y++)
        {
            for (int b = 0; b < rowBytes; b++)
            {
                long index = (long)y * rowBytes + b;
                if (index >= data.Length) return bitmap;
                byte value = data[(int)index];
                for (int bit = 0; bit < 8; bit++)
                {
                    bool set = (value & (0x80 >> bit)) != 0;
                    bitmap._black[(long)y * bitmap.Width + b * 8 + bit] = set == oneIsBlack;
                }
            }
        }
        return bitmap;
    }

    /// <summary>PNG (Graustufen, Schwelle statt Rastern) des Bildes.</summary>
    public byte[] Png()
    {
        using var sk = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Gray8, SKAlphaType.Opaque));
        var row = new byte[sk.RowBytes];
        nint pixels = sk.GetPixels();
        for (int y = 0; y < Height; y++)
        {
            Array.Fill(row, (byte)255);
            for (int x = 0; x < Width; x++)
                if (_black[(long)y * Width + x]) row[x] = 0;
            Marshal.Copy(row, 0, pixels + y * sk.RowBytes, sk.RowBytes);
        }
        using var image = SKImage.FromBitmap(sk);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
