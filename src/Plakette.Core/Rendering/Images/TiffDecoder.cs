// SPDX-License-Identifier: MIT
using System.Globalization;
using BitMiracle.LibTiff.Classic;
using Plakette.Core.Resources;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// TIFF mit LibTiff.Net (alle Kompressionen von LibTiff: LZW, Deflate, PackBits, JPEG, CCITT Gruppe 3/4 …; CMYK und
/// Farbtabellen werden nach RGB umgerechnet). Die Seite ist wählbar (ab 1). Faxdaten ohne TIFF-Hülle (Gruppe 3, 1728
/// Punkte breit; G3N normale, G3F/FAX feine Auflösung) bekommen eine TIFF-Hülle im Speicher.
/// </summary>
internal static class TiffDecoder
{
    /// <summary>Breite einer Faxzeile (ITU-T T.4, A4).</summary>
    private const int FaxWidth = 1728;

    /// <summary>Zählt Fehler von LibTiff je Thread (Warnungen werden nicht gezählt).</summary>
    [ThreadStatic]
    private static int t_errors;

    private static readonly Lazy<bool> s_handler = new(() =>
    {
        // LibTiff schreibt sonst Meldungen auf die Konsole (auch in der Befehlszeile)
        Tiff.SetErrorHandler(new QuietHandler());
        return true;
    });

    public static DecodedImage Decode(byte[] data, int page)
    {
        _ = s_handler.Value;
        using var stream = new MemoryStream(data, writable: false);
        t_errors = 0;
        using var tiff = Tiff.ClientOpen("plakette", "r", stream, new TiffStream()) ?? throw ImageDecodeException.Damaged();
        int pages = tiff.NumberOfDirectories();
        if (pages < 1) throw ImageDecodeException.Damaged();
        if (page > pages)
            throw new ImageDecodeException(string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_PageMissing, pages, page));
        if (page > 1 && !tiff.SetDirectory((short)(page - 1))) throw ImageDecodeException.Damaged();
        return Read(tiff, ImageFormat.Tiff, pages);
    }

    private static RasterImage Read(Tiff tiff, ImageFormat format, int pages)
    {
        int width = tiff.GetField(TiffTag.IMAGEWIDTH)?[0].ToInt() ?? 0;
        int height = tiff.GetField(TiffTag.IMAGELENGTH)?[0].ToInt() ?? 0;
        ImageLimits.CheckPixels(width, height);
        var raster = new int[checked(width * height)];
        if (!tiff.ReadRGBAImageOriented(width, height, raster, Orientation.TOPLEFT, true) || t_errors > 0) throw ImageDecodeException.Damaged();
        var (dpiX, dpiY) = Resolution(tiff);
        using var buffer = new PixelBuffer(width, height, alpha: true);
        var pixels = buffer.Pixels;
        for (int y = 0; y < height; y++)
        {
            int o = y * buffer.RowBytes;
            for (int x = 0; x < width; x++, o += 4)
            {
                int v = raster[y * width + x];
                pixels[o] = (byte)Tiff.GetB(v);
                pixels[o + 1] = (byte)Tiff.GetG(v);
                pixels[o + 2] = (byte)Tiff.GetR(v);
                pixels[o + 3] = (byte)Tiff.GetA(v);
            }
        }
        return buffer.ToImage(format, dpiX, dpiY, pages);
    }

    private static (double? X, double? Y) Resolution(Tiff tiff)
    {
        var x = tiff.GetField(TiffTag.XRESOLUTION);
        var y = tiff.GetField(TiffTag.YRESOLUTION);
        var unit = tiff.GetFieldDefaulted(TiffTag.RESOLUTIONUNIT);
        if (x is null) return (null, null);
        double factor = unit?[0].ToInt() switch
        {
            (int)ResUnit.CENTIMETER => 2.54,
            (int)ResUnit.NONE => double.NaN,
            _ => 1,
        };
        double dx = x[0].ToDouble() * factor, dy = (y?[0].ToDouble() ?? x[0].ToDouble()) * factor;
        return (ImageDecoder.Valid(dx), ImageDecoder.Valid(dy));
    }

    /// <summary>
    /// Faxdaten Gruppe 3 ohne Hülle: Zeilen über die Zeilenenden (EOL) gezählt, dann als TIFF gelesen – erst 1D, dann 2D,
    /// je mit beiden Bitreihenfolgen. Die Endung bestimmt die senkrechte Auflösung (G3N 98 dpi, sonst 196 dpi).
    /// </summary>
    public static DecodedImage DecodeFax(byte[] data, string? fileName)
    {
        _ = s_handler.Value;
        bool normal = string.Equals(Path.GetExtension(fileName ?? ""), ".g3n", StringComparison.OrdinalIgnoreCase);
        foreach (bool twoD in new[] { false, true })
        {
            foreach (var order in new[] { FillOrder.MSB2LSB, FillOrder.LSB2MSB })
            {
                int rows = CountLines(data, order == FillOrder.LSB2MSB);
                if (rows < 1) continue;
                try
                {
                    var wrapped = Wrap(data, rows, twoD, order, normal ? 98f : 196f);
                    using var stream = new MemoryStream(wrapped, writable: false);
                    t_errors = 0;
                    using var tiff = Tiff.ClientOpen("plakette-fax", "r", stream, new TiffStream());
                    if (tiff is null) continue;
                    return Read(tiff, ImageFormat.Fax, 1);
                }
                catch (ImageDecodeException)
                {
                    // nächste Variante
                }
            }
        }
        throw ImageDecodeException.Damaged();
    }

    /// <summary>
    /// Zählt Zeilenenden (mindestens 11 Nullbits und eine 1). Zeilenenden am Schluss ohne Daten dazwischen (das
    /// Seitenende RTC, sechs Zeilenenden) zählen nicht als Zeilen.
    /// </summary>
    internal static int CountLines(byte[] data, bool lsbFirst)
    {
        int zeros = 0, eols = 0, trailing = 0;
        foreach (byte value in data)
        {
            for (int i = 0; i < 8; i++)
            {
                int bit = lsbFirst ? (value >> i) & 1 : (value >> (7 - i)) & 1;
                if (bit == 0)
                {
                    zeros++;
                    continue;
                }
                if (zeros >= 11)
                {
                    eols++;
                    trailing++;
                }
                else trailing = 0;
                zeros = 0;
            }
        }
        return trailing >= 2 ? eols - trailing : eols;
    }

    private static byte[] Wrap(byte[] data, int rows, bool twoD, FillOrder order, float yResolution)
    {
        ImageLimits.CheckPixels(FaxWidth, rows);
        using var output = new MemoryStream();
        using (var tiff = Tiff.ClientOpen("plakette-fax", "w", output, new TiffStream()) ?? throw ImageDecodeException.Damaged())
        {
            tiff.SetField(TiffTag.IMAGEWIDTH, FaxWidth);
            tiff.SetField(TiffTag.IMAGELENGTH, rows);
            tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
            tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
            tiff.SetField(TiffTag.COMPRESSION, Compression.CCITTFAX3);
            tiff.SetField(TiffTag.GROUP3OPTIONS, twoD ? (int)Group3Opt.ENCODING2D : 0);
            tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);
            tiff.SetField(TiffTag.FILLORDER, order);
            tiff.SetField(TiffTag.ROWSPERSTRIP, rows);
            tiff.SetField(TiffTag.XRESOLUTION, 204f);
            tiff.SetField(TiffTag.YRESOLUTION, yResolution);
            tiff.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.INCH);
            if (tiff.WriteRawStrip(0, data, data.Length) < 0) throw ImageDecodeException.Damaged();
            tiff.WriteDirectory();
        }
        return output.ToArray();
    }

    /// <summary>Fehler zählen (Ergebnis wäre unvollständig), Warnungen verschweigen.</summary>
    private sealed class QuietHandler : TiffErrorHandler
    {
        public override void ErrorHandler(Tiff tif, string method, string format, params object[] args) => t_errors++;
        public override void ErrorHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) => t_errors++;
        public override void WarningHandler(Tiff tif, string method, string format, params object[] args)
        {
        }

        public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args)
        {
        }
    }
}
