// SPDX-License-Identifier: MIT
using System.Buffers.Binary;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>Ein gelesenes 1-Bit-Bild (BMP) in der Lage, wie es gedruckt wird (oben links = erster Punkt).</summary>
/// <param name="Width">Breite in Pixeln.</param>
/// <param name="Height">Höhe in Pixeln.</param>
/// <param name="PixelsPerMeterX">Waagerechte Auflösung aus dem Kopf (Pixel je Meter).</param>
/// <param name="PixelsPerMeterY">Senkrechte Auflösung aus dem Kopf (Pixel je Meter).</param>
/// <param name="TopDown">Zeilen von oben nach unten gespeichert (negative Höhe im Kopf)?</param>
/// <param name="Pixels">Die Pixel, <c>true</c> = schwarz laut Farbtabelle.</param>
internal sealed record IndependentBmpImage(int Width, int Height, int PixelsPerMeterX, int PixelsPerMeterY, bool TopDown, IndependentCanvas Pixels);

/// <summary>
/// Eigener BMP-Leser der Prüf-Leser (Spezifikation 0.3 §4.7 Nr. 1, §7 C3): liest nur, was Plakette für cab JScript senden
/// darf – ein unkomprimiertes 1-Bit-Bild mit Farbtabelle. Grundlage ist allein die öffentliche Beschreibung des Formats
/// (Microsoft Learn, Win32: <c>BITMAPFILEHEADER</c>, <c>BITMAPINFOHEADER</c>, <c>RGBQUAD</c> und „Bitmap Storage“: Zeilen
/// auf 4 Byte aufgefüllt, positive Höhe = Zeilen von unten nach oben, je Byte das höchstwertige Bit links, jedes Bit ein
/// Index in die Farbtabelle). Jede Abweichung davon und jeder Zweifelsfall landet in den Problemen, nichts wird geraten.
/// </summary>
internal static class IndependentBmp
{
    /// <summary>Länge von <c>BITMAPFILEHEADER</c>.</summary>
    private const int FileHeaderSize = 14;

    /// <summary>Länge von <c>BITMAPINFOHEADER</c>.</summary>
    private const int InfoHeaderSize = 40;

    /// <summary>
    /// Liest das Bild aus <paramref name="data"/>; Probleme kommen nach <paramref name="problems"/>. null = nicht lesbar
    /// (dann steht der Grund in den Problemen).
    /// </summary>
    public static IndependentBmpImage? Read(ReadOnlySpan<byte> data, List<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        if (data.Length < FileHeaderSize + InfoHeaderSize)
        {
            problems.Add($"BMP: nur {data.Length} Byte, kürzer als die beiden Köpfe");
            return null;
        }
        // BITMAPFILEHEADER: bfType „BM“, bfSize, bfReserved1/2, bfOffBits (alle Little-Endian)
        if (data[0] != (byte)'B' || data[1] != (byte)'M')
        {
            problems.Add("BMP: Kennung „BM“ fehlt");
            return null;
        }
        uint fileSize = BinaryPrimitives.ReadUInt32LittleEndian(data[2..]);
        if (fileSize != data.Length) problems.Add($"BMP: Dateigröße im Kopf {fileSize}, gesendet {data.Length} Byte");
        if (BinaryPrimitives.ReadUInt16LittleEndian(data[6..]) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(data[8..]) != 0)
            problems.Add("BMP: reservierte Felder des Dateikopfs nicht 0");
        uint offBits = BinaryPrimitives.ReadUInt32LittleEndian(data[10..]);

        // BITMAPINFOHEADER
        uint infoSize = BinaryPrimitives.ReadUInt32LittleEndian(data[14..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(data[18..]);
        int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(data[22..]);
        ushort planes = BinaryPrimitives.ReadUInt16LittleEndian(data[26..]);
        ushort bitCount = BinaryPrimitives.ReadUInt16LittleEndian(data[28..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(data[30..]);
        uint sizeImage = BinaryPrimitives.ReadUInt32LittleEndian(data[34..]);
        int ppmX = BinaryPrimitives.ReadInt32LittleEndian(data[38..]);
        int ppmY = BinaryPrimitives.ReadInt32LittleEndian(data[42..]);
        uint clrUsed = BinaryPrimitives.ReadUInt32LittleEndian(data[46..]);
        uint clrImportant = BinaryPrimitives.ReadUInt32LittleEndian(data[50..]);

        if (infoSize != InfoHeaderSize)
        {
            problems.Add($"BMP: Infokopf mit {infoSize} Byte statt BITMAPINFOHEADER (40)");
            return null;
        }
        if (planes != 1) problems.Add($"BMP: biPlanes {planes} statt 1");
        if (bitCount != 1)
        {
            problems.Add($"BMP: {bitCount} Bit je Pixel, nachgebildet ist nur 1 Bit");
            return null;
        }
        if (compression != 0)
        {
            problems.Add($"BMP: Kompression {compression}, nachgebildet ist nur BI_RGB (0)");
            return null;
        }
        if (width <= 0 || rawHeight == 0 || rawHeight == int.MinValue)
        {
            problems.Add($"BMP: ungültige Größe {width} × {rawHeight}");
            return null;
        }
        bool topDown = rawHeight < 0;
        int height = Math.Abs(rawHeight);
        // Zweifelsfall: Ob der Drucker Bilder mit Zeilen von oben nach unten annimmt, sagt das Handbuch nicht
        if (topDown) problems.Add("BMP: Zeilen von oben nach unten (negative Höhe) – ob der Drucker das liest, ist offen");
        if (clrUsed is not (0 or 2)) problems.Add($"BMP: biClrUsed {clrUsed}, ein 1-Bit-Bild hat 2 Farben");
        if (clrImportant > 2) problems.Add($"BMP: biClrImportant {clrImportant} größer als die Farbtabelle");

        // Farbtabelle: zwei RGBQUAD (Blau, Grün, Rot, reserviert) direkt nach dem Infokopf
        int paletteStart = FileHeaderSize + InfoHeaderSize;
        if (offBits != paletteStart + 2 * 4)
            problems.Add($"BMP: Bilddaten ab Byte {offBits}, erwartet direkt nach der Farbtabelle ({paletteStart + 8})");
        if (data.Length < paletteStart + 8)
        {
            problems.Add("BMP: Farbtabelle fehlt");
            return null;
        }
        var black = new bool[2];
        for (int i = 0; i < 2; i++)
        {
            var quad = data.Slice(paletteStart + 4 * i, 4);
            if (quad[3] != 0) problems.Add($"BMP: reserviertes Byte der Farbe {i} nicht 0");
            // Helligkeit nach ITU-R BT.601 (ganzzahlig); dunkel = schwarz gedruckt
            int luminance = (299 * quad[2] + 587 * quad[1] + 114 * quad[0]) / 1000;
            black[i] = luminance < 128;
            bool pure = quad[0] == quad[1] && quad[1] == quad[2] && quad[0] is 0 or 255;
            if (!pure) problems.Add($"BMP: Farbe {i} ist weder reines Schwarz noch reines Weiß (Zweifelsfall)");
        }
        if (black[0] == black[1]) problems.Add("BMP: Farbtabelle ohne ein Paar aus Schwarz und Weiß");

        // Zeilen auf ganze 32-Bit-Wörter aufgefüllt
        long stride = ((long)width + 31) / 32 * 4;
        long pixelBytes = stride * height;
        if (sizeImage != 0 && sizeImage != pixelBytes)
            problems.Add($"BMP: biSizeImage {sizeImage}, aus Größe und Auffüllung folgen {pixelBytes}");
        if (offBits > data.Length || data.Length - offBits < pixelBytes)
        {
            problems.Add($"BMP: Bilddaten zu kurz ({Math.Max(0, data.Length - offBits)} statt {pixelBytes} Byte)");
            return null;
        }
        if (data.Length - offBits > pixelBytes)
            problems.Add($"BMP: {data.Length - offBits - pixelBytes} Byte nach den Bilddaten");

        var pixels = new IndependentCanvas(width, height);
        for (int row = 0; row < height; row++)
        {
            int y = topDown ? row : height - 1 - row;
            var line = data.Slice((int)(offBits + row * stride), (int)stride);
            for (int x = 0; x < width; x++)
            {
                int index = (line[x >> 3] >> (7 - (x & 7))) & 1;
                pixels[x, y] = black[index];
            }
        }
        return new IndependentBmpImage(width, height, ppmX, ppmY, topDown, pixels);
    }
}
