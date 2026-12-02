// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Text;
using BitMiracle.LibTiff.Classic;
using SkiaSharp;

namespace Plakette.Tests.Rendering.Images;

/// <summary>
/// Kleine Testbilder in jedem Format, alle mit demselben Muster (<see cref="Black"/>): links schwarz, rechts weiß – so
/// zeigt jeder Test auch, dass das Bild nicht gespiegelt oder gedreht gelesen wird.
/// </summary>
internal static class ImageFixtures
{
    /// <summary>Breite und Höhe der Testbilder.</summary>
    public const int Size = 8;

    /// <summary>Das Muster: Pixel in der linken Hälfte schwarz.</summary>
    public static bool Black(int x, int y) => x < Size / 2;

    private static SKBitmap Pattern()
    {
        var bitmap = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Bgra8888, SKAlphaType.Opaque));
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++) bitmap.SetPixel(x, y, Black(x, y) ? SKColors.Black : SKColors.White);
        return bitmap;
    }

    private static byte[] Encode(SKEncodedImageFormat format)
    {
        using var bitmap = Pattern();
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 100);
        return data.ToArray();
    }

    public static byte[] Png() => Encode(SKEncodedImageFormat.Png);
    public static byte[] Jpeg() => Encode(SKEncodedImageFormat.Jpeg);
    public static byte[] WebP() => Encode(SKEncodedImageFormat.Webp);

    /// <summary>PNG mit pHYs (Auflösung in dpi).</summary>
    public static byte[] PngWithDpi(double dpi) => Plakette.Core.Rendering.Images.ImageEditing.WithResolution(Png(), dpi);

    /// <summary>Unkomprimiertes BMP, 24 Bit, von unten nach oben.</summary>
    public static byte[] Bmp()
    {
        int rowBytes = (Size * 3 + 3) & ~3;
        int size = 54 + rowBytes * Size;
        var bmp = new byte[size];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), size);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), 54);
        WriteInfoHeader(bmp.AsSpan(14), 24, 0, rowBytes * Size, 0);
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = 54 + (Size - 1 - y) * rowBytes + x * 3;
                byte v = Black(x, y) ? (byte)0 : (byte)255;
                bmp[i] = bmp[i + 1] = bmp[i + 2] = v;
            }
        return bmp;
    }

    private static void WriteInfoHeader(Span<byte> header, short bits, int compression, int imageSize, int colors)
    {
        BinaryPrimitives.WriteInt32LittleEndian(header, 40);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], Size);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], Size);
        BinaryPrimitives.WriteInt16LittleEndian(header[12..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[14..], bits);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], compression);
        BinaryPrimitives.WriteInt32LittleEndian(header[20..], imageSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], 11811);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], 11811);
        BinaryPrimitives.WriteInt32LittleEndian(header[32..], colors);
    }

    /// <summary>DIB ohne Dateikopf (wie aus der Zwischenablage).</summary>
    public static byte[] Dib() => Bmp()[14..];

    /// <summary>BMP mit Lauflängenkodierung (RLE8, zwei Farben).</summary>
    public static byte[] Rle8()
    {
        using var body = new MemoryStream();
        for (int y = Size - 1; y >= 0; y--)
        {
            body.Write([(byte)(Size / 2), 0, (byte)(Size / 2), 1]);
            body.Write([0, 0]);
        }
        body.Write([0, 1]);
        var pixels = body.ToArray();
        int offset = 14 + 40 + 8;
        var bmp = new byte[offset + pixels.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), offset);
        WriteInfoHeader(bmp.AsSpan(14), 8, 1, pixels.Length, 2);
        // Palette: 0 = schwarz, 1 = weiß (BGRA)
        bmp[54 + 4] = bmp[54 + 5] = bmp[54 + 6] = 255;
        pixels.CopyTo(bmp, offset);
        return bmp;
    }

    /// <summary>GIF mit zwei Bildern 1 × 1: das erste schwarz, das zweite weiß (gelesen wird das erste).</summary>
    public static byte[] AnimatedGif() =>
    [
        .. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 255, 255, 255,
        0x21, 0xF9, 4, 0, 10, 0, 0, 0,
        0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0,
        0x21, 0xF9, 4, 0, 10, 0, 0, 0,
        0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x4C, 0x01, 0,
        0x3B,
    ];

    /// <summary>Symbol (ICO) bzw. Mauszeiger (CUR) mit einem PNG darin.</summary>
    public static byte[] Ico(bool cursor = false)
    {
        var png = Png();
        var ico = new byte[6 + 16 + png.Length];
        ico[2] = (byte)(cursor ? 2 : 1);
        ico[4] = 1;
        ico[6] = Size;
        ico[7] = Size;
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(10), cursor ? (ushort)3 : (ushort)1);
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(12), cursor ? (ushort)4 : (ushort)32);
        BinaryPrimitives.WriteInt32LittleEndian(ico.AsSpan(14), png.Length);
        BinaryPrimitives.WriteInt32LittleEndian(ico.AsSpan(18), 22);
        png.CopyTo(ico, 22);
        return ico;
    }

    /// <summary>TIFF mit <paramref name="pages"/> Seiten: Seite 1 das Muster, weitere ganz weiß bzw. ganz schwarz im Wechsel.</summary>
    public static byte[] Tiff(int pages = 1, Compression compression = Compression.LZW)
    {
        using var output = new MemoryStream();
        using (var tiff = BitMiracle.LibTiff.Classic.Tiff.ClientOpen("test", "w", output, new TiffStream()))
        {
            for (int page = 0; page < pages; page++)
            {
                tiff.SetField(TiffTag.IMAGEWIDTH, Size);
                tiff.SetField(TiffTag.IMAGELENGTH, Size);
                tiff.SetField(TiffTag.SAMPLESPERPIXEL, 3);
                tiff.SetField(TiffTag.BITSPERSAMPLE, 8);
                tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.RGB);
                tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
                tiff.SetField(TiffTag.COMPRESSION, compression);
                tiff.SetField(TiffTag.ROWSPERSTRIP, Size);
                tiff.SetField(TiffTag.XRESOLUTION, 300f);
                tiff.SetField(TiffTag.YRESOLUTION, 300f);
                tiff.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.INCH);
                if (pages > 1)
                {
                    tiff.SetField(TiffTag.SUBFILETYPE, FileType.PAGE);
                    tiff.SetField(TiffTag.PAGENUMBER, page, pages);
                }
                for (int y = 0; y < Size; y++)
                {
                    var row = new byte[Size * 3];
                    for (int x = 0; x < Size; x++)
                    {
                        bool black = page == 0 ? Black(x, y) : page % 2 == 0;
                        row[x * 3] = row[x * 3 + 1] = row[x * 3 + 2] = black ? (byte)0 : (byte)255;
                    }
                    tiff.WriteScanline(row, y);
                }
                tiff.WriteDirectory();
            }
        }
        return output.ToArray();
    }

    /// <summary>
    /// Faxdaten Gruppe 3 (1D) ohne TIFF-Hülle: 1728 × 40 Punkte, links (die ersten 864 Punkte) schwarz. Mit LibTiff
    /// kodiert und als rohe Daten aus dem Streifen gelesen.
    /// </summary>
    public static byte[] Fax()
    {
        const int width = 1728, height = 40;
        using var output = new MemoryStream();
        using (var tiff = BitMiracle.LibTiff.Classic.Tiff.ClientOpen("fax", "w", output, new TiffStream()))
        {
            tiff.SetField(TiffTag.IMAGEWIDTH, width);
            tiff.SetField(TiffTag.IMAGELENGTH, height);
            tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
            tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
            tiff.SetField(TiffTag.COMPRESSION, Compression.CCITTFAX3);
            tiff.SetField(TiffTag.GROUP3OPTIONS, 0);
            tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);
            tiff.SetField(TiffTag.FILLORDER, FillOrder.MSB2LSB);
            tiff.SetField(TiffTag.ROWSPERSTRIP, height);
            var row = new byte[width / 8];
            for (int i = 0; i < width / 16; i++) row[i] = 0xFF;
            for (int y = 0; y < height; y++) tiff.WriteScanline((byte[])row.Clone(), y);
            tiff.WriteDirectory();
        }
        // LibTiff schließt den Strom beim Freigeben: die Bytes noch einmal öffnen
        using var again = new MemoryStream(output.ToArray());
        using var read = BitMiracle.LibTiff.Classic.Tiff.ClientOpen("fax", "r", again, new TiffStream());
        int size = (int)read.RawStripSize(0);
        var raw = new byte[size];
        read.ReadRawStrip(0, raw, 0, size);
        return raw;
    }

    /// <summary>PCX: 8 Bit mit Palette (256 Farben am Ende) bzw. 24 Bit (drei Ebenen), lauflängenkodiert.</summary>
    public static byte[] Pcx(bool trueColor = false)
    {
        int planes = trueColor ? 3 : 1;
        var header = new byte[128];
        header[0] = 0x0A;
        header[1] = 5;
        header[2] = 1;
        header[3] = 8;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), Size - 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), Size - 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), 150);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), 150);
        header[65] = (byte)planes;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(66), Size);
        using var output = new MemoryStream();
        output.Write(header);
        for (int y = 0; y < Size; y++)
            for (int p = 0; p < planes; p++)
            {
                var line = Enumerable.Range(0, Size).Select(x => trueColor ? (Black(x, y) ? (byte)0 : (byte)255) : (Black(x, y) ? (byte)0 : (byte)1)).ToArray();
                for (int x = 0; x < Size;)
                {
                    int run = 1;
                    while (x + run < Size && line[x + run] == line[x] && run < 63) run++;
                    if (run > 1 || line[x] >= 0xC0) output.Write([(byte)(0xC0 | run), line[x]]);
                    else output.WriteByte(line[x]);
                    x += run;
                }
            }
        if (!trueColor)
        {
            output.WriteByte(0x0C);
            var palette = new byte[768];
            palette[3] = palette[4] = palette[5] = 255;
            output.Write(palette);
        }
        return output.ToArray();
    }

    /// <summary>Photoshop-Datei RGB (8 Bit, unkomprimiert oder PackBits) mit Auflösung 200 dpi.</summary>
    public static byte[] Psd(bool rle = false, int mode = 3)
    {
        int channels = mode switch { 3 => 3, 4 => 4, _ => 1 };
        using var output = new MemoryStream();
        void U16(int v) => output.Write([(byte)(v >> 8), (byte)v]);
        void U32(int v) => output.Write([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
        output.Write("8BPS"u8);
        U16(1);
        output.Write(new byte[6]);
        U16(channels);
        U32(Size);
        U32(Size);
        U16(8);
        U16(mode);
        U32(0);
        // Bildressourcen: 0x03ED Auflösung 200 dpi
        U32(4 + 2 + 2 + 4 + 16);
        output.Write("8BIM"u8);
        U16(0x03ED);
        U16(0);
        U32(16);
        U32(200 << 16);
        U16(1);
        U16(1);
        U32(200 << 16);
        U16(1);
        U16(1);
        U32(0);
        U16(rle ? 1 : 0);
        byte Sample(int c, int x, int y)
        {
            bool black = Black(x, y);
            // CMYK invertiert gespeichert: 255 = keine Farbe; schwarz über K
            if (mode == 4) return c == 3 ? (black ? (byte)0 : (byte)255) : (byte)255;
            return black ? (byte)0 : (byte)255;
        }
        if (rle)
        {
            for (int c = 0; c < channels; c++)
                for (int y = 0; y < Size; y++) U16(Size + 1);
            for (int c = 0; c < channels; c++)
                for (int y = 0; y < Size; y++)
                {
                    output.WriteByte(Size - 1);
                    for (int x = 0; x < Size; x++) output.WriteByte(Sample(c, x, y));
                }
        }
        else
        {
            for (int c = 0; c < channels; c++)
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++) output.WriteByte(Sample(c, x, y));
        }
        return output.ToArray();
    }

    /// <summary>Targa: 24 Bit unkomprimiert von unten nach oben bzw. 32 Bit lauflängenkodiert von oben mit Fußzeile.</summary>
    public static byte[] Tga(bool rle = false)
    {
        using var output = new MemoryStream();
        var header = new byte[18];
        header[2] = (byte)(rle ? 10 : 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), Size);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), Size);
        header[16] = (byte)(rle ? 32 : 24);
        header[17] = (byte)(rle ? 0x28 : 0);
        output.Write(header);
        for (int row = 0; row < Size; row++)
        {
            int y = rle ? row : Size - 1 - row;
            if (rle)
            {
                // zwei Läufe je Zeile: schwarz, dann weiß
                output.Write([(byte)(0x80 | (Size / 2 - 1)), 0, 0, 0, 255]);
                output.Write([(byte)(0x80 | (Size / 2 - 1)), 255, 255, 255, 255]);
            }
            else
            {
                for (int x = 0; x < Size; x++)
                {
                    byte v = Black(x, y) ? (byte)0 : (byte)255;
                    output.Write([v, v, v]);
                }
            }
        }
        if (rle)
        {
            output.Write(new byte[8]);
            output.Write("TRUEVISION-XFILE.\0"u8);
        }
        return output.ToArray();
    }

    /// <summary>Portable Anymap in der Art <paramref name="kind"/> (1 … 7).</summary>
    public static byte[] Pnm(char kind)
    {
        var text = new StringBuilder();
        var binary = new MemoryStream();
        switch (kind)
        {
            case '1':
                text.Append("P1\n# Kommentar\n8 8\n");
                for (int y = 0; y < Size; y++) text.Append(string.Concat(Enumerable.Range(0, Size).Select(x => Black(x, y) ? "1 " : "0 "))).Append('\n');
                break;
            case '2':
            case '3':
                text.Append(kind == '2' ? "P2\n8 8\n255\n" : "P3\n8 8\n65535\n");
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        string v = Black(x, y) ? "0" : kind == '2' ? "255" : "65535";
                        text.Append(kind == '2' ? v + " " : $"{v} {v} {v} ");
                    }
                break;
            case '4':
                text.Append("P4\n8 8\n");
                for (int y = 0; y < Size; y++) binary.WriteByte(0xF0);
                break;
            case '5':
            case '6':
                text.Append(kind == '5' ? "P5\n8 8\n255\n" : "P6\n8 8\n255\n");
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                        for (int c = 0; c < (kind == '5' ? 1 : 3); c++) binary.WriteByte(Black(x, y) ? (byte)0 : (byte)255);
                break;
            default:
                text.Append("P7\nWIDTH 8\nHEIGHT 8\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n");
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        byte v = Black(x, y) ? (byte)0 : (byte)255;
                        binary.Write([v, v, v, 255]);
                    }
                break;
        }
        return [.. Encoding.ASCII.GetBytes(text.ToString()), .. binary.ToArray()];
    }

    /// <summary>JPEG 2000 (JP2) mit CoreJ2K aus einer PPM kodiert.</summary>
    public static byte[] Jpeg2000()
    {
        using var ppm = new MemoryStream(Pnm('6'));
        var source = CoreJ2K.J2kImage.CreateEncodableSource(ppm);
        return CoreJ2K.J2kImage.ToBytes(source!, new CoreJ2K.Configuration.J2KEncoderConfiguration().WithLossless());
    }

    /// <summary>SVG 8 × 8 mm: linke Hälfte ein schwarzes Rechteck.</summary>
    public static byte[] Svg(string extra = "") => Encoding.UTF8.GetBytes(
        $"<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"8mm\" height=\"8mm\" viewBox=\"0 0 8 8\">" +
        $"<rect x=\"0\" y=\"0\" width=\"4\" height=\"8\" fill=\"#000\"/>{extra}</svg>");

    /// <summary>
    /// Kleinste PDF mit <paramref name="pages"/> Seiten 72 × 72 pt (1 Zoll): linke Hälfte schwarz gefüllt; Querverweise
    /// mit richtigen Abständen.
    /// </summary>
    public static byte[] Pdf(int pages = 1)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{3 + 2 * i} 0 R")) + $"] /Count {pages} >>",
        };
        const string content = "0 g 0 0 36 72 re f";
        for (int i = 0; i < pages; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 72 72] /Contents {4 + 2 * i} 0 R /Resources << >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
