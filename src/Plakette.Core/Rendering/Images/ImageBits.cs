// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Wandelt ein Bild streifenweise (Zeilen von oben nach unten, deckendes BGRA auf Weiß) in 1 Bit je Pixel: feste Schwelle,
/// Fehlerdiffusion nach Floyd-Steinberg (wie <see cref="MonochromeImage"/>) oder geordnetes Raster (Bayer 8 × 8). Mit
/// Einfärben wird vorher jedes nicht weiße Pixel durch die Farbe ersetzt (Kapitel 14 OB-663). Für das geordnete Raster
/// zählt die Lage im ganzen Bild (<c>originX</c>, <c>originY</c>), damit Streifen und sichtbare Ausschnitte nahtlos passen.
/// </summary>
internal sealed class ImageBits
{
    /// <summary>Bayer-Matrix 8 × 8 (Werte 0 … 63).</summary>
    private static readonly byte[] s_bayer =
    [
        0, 32, 8, 40, 2, 34, 10, 42,
        48, 16, 56, 24, 50, 18, 58, 26,
        12, 44, 4, 36, 14, 46, 6, 38,
        60, 28, 52, 20, 62, 30, 54, 22,
        3, 35, 11, 43, 1, 33, 9, 41,
        51, 19, 59, 27, 49, 17, 57, 25,
        15, 47, 7, 39, 13, 45, 5, 37,
        63, 31, 55, 23, 61, 29, 53, 21,
    ];

    private readonly int _width, _height, _threshold, _widthBytes, _originX, _originY;
    private readonly DitherMode _mode;
    private readonly int? _colorLuminance;
    private readonly byte[] _bytes;
    private int[] _current, _next;
    private int _row;

    /// <param name="width">Breite des Bereichs.</param>
    /// <param name="height">Höhe des Bereichs.</param>
    /// <param name="threshold">Schwelle 0 … 255 (0 = alles weiß).</param>
    /// <param name="mode">Art der Umwandlung.</param>
    /// <param name="colorize">Farbe beim Einfärben; null = nicht einfärben.</param>
    /// <param name="originX">Linke Kante des Bereichs im ganzen Bild (geordnetes Raster).</param>
    /// <param name="originY">Obere Kante des Bereichs im ganzen Bild.</param>
    public ImageBits(int width, int height, int threshold, DitherMode mode, SKColor? colorize = null, int originX = 0, int originY = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        _width = width;
        _height = height;
        _threshold = Math.Clamp(threshold, 0, 255);
        _mode = Enum.IsDefined(mode) ? mode : DitherMode.FloydSteinberg;
        _colorLuminance = colorize is { } c ? MonochromeImage.Luminance(c.Red, c.Green, c.Blue) : null;
        _originX = originX;
        _originY = originY;
        _widthBytes = (width + 7) / 8;
        _bytes = new byte[checked(_widthBytes * height)];
        bool diffuse = _mode == DitherMode.FloydSteinberg;
        _current = diffuse ? new int[width + 2] : [];
        _next = diffuse ? new int[width + 2] : [];
    }

    /// <summary>Das Ergebnis (vollständig, wenn alle Zeilen übergeben wurden).</summary>
    public (byte[] Bytes, int WidthBytes, int Height) Result => (_bytes, _widthBytes, _height);

    /// <summary>Die nächsten <paramref name="rows"/> Zeilen aus den oberen Zeilen von <paramref name="source"/> (deckendes BGRA).</summary>
    public void AddRows(SKBitmap source, int rows)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!MonochromeConverter.IsOpaqueBgra(source) || source.Width < _width || rows < 0 || rows > source.Height || _row + rows > _height)
            throw new ArgumentOutOfRangeException(nameof(rows));
        if (_threshold == 0)
        {
            _row += rows;
            return;
        }
        var pixels = source.GetPixelSpan();
        int rowBytes = source.RowBytes;
        for (int r = 0; r < rows; r++, _row++)
        {
            var line = pixels.Slice(r * rowBytes, _width * 4);
            int offset = _row * _widthBytes;
            int by = ((_originY + _row) & 7) * 8;
            for (int x = 0; x < _width; x++)
            {
                int i = x * 4;
                int luminance = MonochromeImage.Luminance(line[i + 2], line[i + 1], line[i]);
                // Reines Weiß bleibt weiß (keine Punkte im Hintergrund); eingefärbt wird alles andere
                if (luminance == 255) continue;
                if (_colorLuminance is { } colored) luminance = colored;
                bool black;
                switch (_mode)
                {
                    case DitherMode.Threshold:
                        black = luminance < _threshold;
                        break;
                    case DitherMode.Ordered:
                        // Schwelle je Pixel aus der Matrix, um die eingestellte Schwelle verschoben (128 = Mitte)
                        int level = s_bayer[by + ((_originX + x) & 7)] * 4 + 2 + (_threshold - 128);
                        black = luminance < Math.Clamp(level, 1, 255) || luminance == 0 && _threshold > 0;
                        break;
                    default:
                        int value = luminance + _current[x + 1] / 16;
                        black = value < _threshold;
                        int error = value - (black ? 0 : 255);
                        _current[x + 2] += error * 7;
                        _next[x] += error * 3;
                        _next[x + 1] += error * 5;
                        _next[x + 2] += error;
                        break;
                }
                if (black) _bytes[offset + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
            if (_mode == DitherMode.FloydSteinberg)
            {
                (_current, _next) = (_next, _current);
                Array.Clear(_next);
            }
        }
    }
}
