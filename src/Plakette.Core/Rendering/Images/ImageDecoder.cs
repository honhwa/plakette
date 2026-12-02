// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Globalization;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// Liest Bilddaten jedes unterstützten Formats in ein <see cref="DecodedImage"/>: PNG, JPEG, BMP/DIB/RLE, GIF (erstes
/// Bild), WebP und ICO/CUR mit Skia; TIFF (wählbare Seite) und Faxdaten mit LibTiff.Net; JPEG 2000 mit CoreJ2K; PCX, PSD
/// (zusammengesetztes Bild), Targa, PNM und Alias PIX mit eigenen Lesern; SVG mit Svg.Skia (bereinigt, ohne externe
/// Verweise); PDF mit PDFium; EMF/WMF über Windows (<see cref="MetafileSupport"/>). Jede Größe wird vor dem Anlegen der
/// Pixel geprüft (<see cref="ImageLimits"/>), Daten, die sich nicht vollständig lesen lassen, sind ein Fehler.
/// </summary>
internal static class ImageDecoder
{
    /// <summary>
    /// Dekodiert <paramref name="data"/>. <paramref name="fileName"/> hilft bei Formaten ohne Kennung,
    /// <paramref name="page"/> (ab 1) wählt die Seite bei TIFF und PDF.
    /// </summary>
    /// <exception cref="ImageDecodeException">Format unbekannt, Daten beschädigt, zu groß (übersetzte Meldung).</exception>
    public static DecodedImage Decode(byte[] data, string? fileName, int page)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > ImageLimits.MaxFileBytes)
            throw new ImageDecodeException(string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileTooLarge, ImageLimits.MaxFileMegabytes));
        page = Math.Clamp(page, 1, ImageLimits.MaxPage);
        var format = ImageFormats.Detect(data, fileName);
        try
        {
            return format switch
            {
                ImageFormat.Png or ImageFormat.Jpeg or ImageFormat.Gif or ImageFormat.WebP => DecodeWithSkia(data, format),
                ImageFormat.Bmp => DecodeWithSkia(WithBitmapFileHeader(data), format),
                ImageFormat.Ico => DecodeWithSkia(AsIcon(data), format),
                ImageFormat.Tiff => TiffDecoder.Decode(data, page),
                ImageFormat.Fax => TiffDecoder.DecodeFax(data, fileName),
                ImageFormat.Pcx => PcxDecoder.Decode(data),
                ImageFormat.Psd => PsdDecoder.Decode(data),
                ImageFormat.Tga => TgaDecoder.Decode(data),
                ImageFormat.Pnm => PnmDecoder.Decode(data),
                ImageFormat.AliasPix => AliasPixDecoder.Decode(data),
                ImageFormat.Jpeg2000 => Jpeg2000Decoder.Decode(data),
                ImageFormat.Svg => SvgDecoder.Decode(data),
                ImageFormat.Pdf => PdfDecoder.Decode(data, page),
                ImageFormat.Emf or ImageFormat.Wmf => MetafileSupport.Decode(data, format),
                _ => throw new ImageDecodeException(ImageStrings.Image_Error_Format),
            };
        }
        catch (ImageDecodeException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InsufficientMemoryException or OutOfMemoryException)
        {
            throw new ImageDecodeException(ex.Message, ex);
        }
        catch (Exception ex) when (ex is not (StackOverflowException or AccessViolationException))
        {
            // Fremde Leser melden kaputte Daten mit allgemeinen Ausnahmen: wie beschädigte Daten behandeln
            throw ImageDecodeException.Damaged(ex);
        }
    }

    /// <summary>Formate von Skia: vollständig dekodiert (sonst Fehler), EXIF-Ausrichtung eingerechnet, dpi aus der Datei.</summary>
    private static DecodedImage DecodeWithSkia(byte[] data, ImageFormat format)
    {
        using var skData = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(skData) ?? throw ImageDecodeException.Damaged();
        var source = codec.Info.Size;
        if (source.Width <= 0 || source.Height <= 0) throw ImageDecodeException.Damaged();
        var size = source;
        // JPEG lässt sich in Achteln verkleinert dekodieren; alles andere muss unter die Grenze passen
        float scale = 1;
        while ((long)size.Width * size.Height > ImageLimits.MaxSourcePixels && codec.EncodedFormat == SKEncodedImageFormat.Jpeg && scale > 1f / 8)
        {
            scale /= 2;
            size = codec.GetScaledDimensions(scale);
        }
        if ((long)size.Width * size.Height > ImageLimits.MaxSourcePixels) throw new ImageDecodeException(ImageLimits.TooManyPixels(source.Width, source.Height));

        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = LabelRenderer.Allocate(info.Width, info.Height);
        try
        {
            bitmap.Erase(SKColors.Transparent);
            SKCodecResult result;
            try
            {
                result = codec.GetPixels(info, bitmap.GetPixels());
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or InsufficientMemoryException))
            {
                throw ImageDecodeException.Damaged(ex);
            }
            // Unvollständig oder mit Fehlern gelesen: nie leer oder halb drucken
            if (result != SKCodecResult.Success) throw ImageDecodeException.Damaged();
            bitmap.NotifyPixelsChanged();
            var origin = Enum.IsDefined(codec.EncodedOrigin) ? codec.EncodedOrigin : SKEncodedOrigin.TopLeft;
            var (dpiX, dpiY) = Resolution(data, format);
            if (scale < 1)
            {
                // Verkleinert dekodiert: die natürliche Größe bleibt die der Quelle
                dpiX = (dpiX ?? ImageLimits.DefaultDpi) * scale;
                dpiY = (dpiY ?? dpiX) * scale;
            }
            if (origin != SKEncodedOrigin.TopLeft)
            {
                var oriented = Orient(bitmap, origin);
                bitmap.Dispose();
                bitmap = oriented;
                if (SwapsAxes(origin)) (dpiX, dpiY) = (dpiY, dpiX);
            }
            return RasterImage.FromBitmap(bitmap, format, dpiX, dpiY);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>Ausrichtungen, bei denen die Quelle um 90° oder 270° gedreht (ggf. gespiegelt) erscheint.</summary>
    internal static bool SwapsAxes(SKEncodedOrigin origin) => origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
        or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    /// <summary>
    /// Abbildung der dekodierten Quelle (<paramref name="width"/> × <paramref name="height"/>) auf das ausgerichtete Bild
    /// nach EXIF-Ausrichtung 1 … 8: Die Zeile 0 der Quelle liegt oben, rechts, unten oder links, ggf. gespiegelt.
    /// </summary>
    internal static SKMatrix Orientation(SKEncodedOrigin origin, int width, int height)
    {
        float w = width, h = height;
        return origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
    }

    /// <summary>Das Bild nach der EXIF-Ausrichtung (neues Bitmap).</summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        bool swap = SwapsAxes(origin);
        var result = LabelRenderer.Allocate(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
        try
        {
            using var canvas = new SKCanvas(result);
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(Orientation(origin, source.Width, source.Height));
            canvas.DrawBitmap(source, 0, 0);
            canvas.Flush();
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Eine DIB ohne Dateikopf (Zwischenablage, manche .dib) bekommt den Kopf „BM“, damit Skia sie liest; eine BMP bleibt,
    /// wie sie ist.
    /// </summary>
    internal static byte[] WithBitmapFileHeader(byte[] data)
    {
        if (data.Length >= 2 && data[0] == 'B' && data[1] == 'M') return data;
        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(data);
        ushort bits = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(14));
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        uint used = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(32));
        long palette = bits <= 8 ? (used is > 0 and <= 256 ? used : 1u << bits) * 4 : used is > 0 and <= 256 ? used * 4 : 0;
        // BI_BITFIELDS (3) mit dem kurzen Kopf: drei Masken folgen dem Kopf
        long masks = headerSize == 40 && compression is 3 or 6 ? (compression == 6 ? 16 : 12) : 0;
        long offset = 14 + headerSize + masks + palette;
        if (offset > data.Length) throw ImageDecodeException.Damaged();
        var result = new byte[14 + data.Length];
        result[0] = (byte)'B';
        result[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(2), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(10), (uint)offset);
        data.CopyTo(result, 14);
        return result;
    }

    /// <summary>Ein Mauszeiger (CUR) ist aufgebaut wie ein Symbol (ICO), nur mit Hotspot statt Farbebenen: als Symbol lesen.</summary>
    private static byte[] AsIcon(byte[] data)
    {
        if (data[2] != 2) return data;
        var copy = (byte[])data.Clone();
        copy[2] = 1;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(4));
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + i * 16;
            if (entry + 16 > copy.Length) break;
            // Hotspot (Planes/BitCount im ICO) auf „unbekannt“ setzen: die Bitmap im Eintrag nennt ihre eigene Farbtiefe
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(entry + 4), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(entry + 6), 0);
        }
        return copy;
    }

    /// <summary>Auflösung aus der Datei (PNG pHYs, JPEG JFIF, BMP); null = nicht angegeben.</summary>
    internal static (double? X, double? Y) Resolution(ReadOnlySpan<byte> data, ImageFormat format)
    {
        try
        {
            switch (format)
            {
                case ImageFormat.Png:
                    for (int offset = 8; offset + 12 <= data.Length;)
                    {
                        int length = BinaryPrimitives.ReadInt32BigEndian(data[offset..]);
                        if (length < 0 || offset + 12L + length > data.Length) break;
                        var type = data.Slice(offset + 4, 4);
                        if (type.SequenceEqual("pHYs"u8) && length >= 9 && data[offset + 16] == 1)
                        {
                            double x = BinaryPrimitives.ReadUInt32BigEndian(data[(offset + 8)..]) * 0.0254;
                            double y = BinaryPrimitives.ReadUInt32BigEndian(data[(offset + 12)..]) * 0.0254;
                            return (Valid(x), Valid(y));
                        }
                        if (type.SequenceEqual("IDAT"u8)) break;
                        offset += 12 + length;
                    }
                    break;
                case ImageFormat.Jpeg:
                    // APP0 „JFIF“ direkt nach SOI: Einheit 1 = dpi, 2 = Punkte je cm
                    if (data.Length >= 18 && data[2] == 0xFF && data[3] == 0xE0 && data.Slice(6, 5).SequenceEqual("JFIF\0"u8))
                    {
                        byte unit = data[13];
                        double x = BinaryPrimitives.ReadUInt16BigEndian(data[14..]), y = BinaryPrimitives.ReadUInt16BigEndian(data[16..]);
                        if (unit == 1) return (Valid(x), Valid(y));
                        if (unit == 2) return (Valid(x * 2.54), Valid(y * 2.54));
                    }
                    break;
                case ImageFormat.Bmp:
                    int dib = data[0] == 'B' ? 14 : 0;
                    if (data.Length >= dib + 32 && BinaryPrimitives.ReadUInt32LittleEndian(data[dib..]) >= 40)
                    {
                        double x = BinaryPrimitives.ReadInt32LittleEndian(data[(dib + 24)..]) * 0.0254;
                        double y = BinaryPrimitives.ReadInt32LittleEndian(data[(dib + 28)..]) * 0.0254;
                        return (Valid(x), Valid(y));
                    }
                    break;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // Kopf zu kurz: keine Angabe
        }
        return (null, null);
    }

    /// <summary>Auflösung nur, wenn sie plausibel ist (10 … 10 000 dpi).</summary>
    internal static double? Valid(double dpi) => double.IsFinite(dpi) && dpi >= 10 && dpi <= 10_000 ? dpi : null;
}
