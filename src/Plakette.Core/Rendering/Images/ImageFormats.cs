// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Text;

namespace Plakette.Core.Rendering.Images;

/// <summary>Die Bildformate, die Plakette liest (Kapitel 13 §2.9).</summary>
public enum ImageFormat
{
    /// <summary>Unbekannt oder kein Bild.</summary>
    Unknown,
    /// <summary>PNG (mit Alphakanal).</summary>
    Png,
    /// <summary>JPEG (JPG, JPE, JFIF), auch CMYK.</summary>
    Jpeg,
    /// <summary>Windows-Bitmap (BMP, DIB, RLE).</summary>
    Bmp,
    /// <summary>GIF (erstes Bild).</summary>
    Gif,
    /// <summary>WebP.</summary>
    WebP,
    /// <summary>Symbol oder Mauszeiger (ICO, CUR); das größte enthaltene Bild.</summary>
    Ico,
    /// <summary>TIFF (wählbare Seite).</summary>
    Tiff,
    /// <summary>PCX (ZSoft Paintbrush).</summary>
    Pcx,
    /// <summary>Photoshop (PSD, PSB): das zusammengesetzte Bild.</summary>
    Psd,
    /// <summary>Truevision Targa (TGA, TARGA, VDA, ICB, VST).</summary>
    Tga,
    /// <summary>Portable Anymap (PBM, PGM, PPM, PNM, PAM, PXM).</summary>
    Pnm,
    /// <summary>JPEG 2000 (JP2, J2K, JPC).</summary>
    Jpeg2000,
    /// <summary>Faxdaten CCITT Gruppe 3 ohne TIFF-Hülle (FAX, G3N, G3F).</summary>
    Fax,
    /// <summary>Alias/Wavefront PIX.</summary>
    AliasPix,
    /// <summary>SVG (Vektor, auch SVGZ).</summary>
    Svg,
    /// <summary>PDF (eine Seite, gerastert in Druckauflösung).</summary>
    Pdf,
    /// <summary>Enhanced Metafile (EMF, nur Windows).</summary>
    Emf,
    /// <summary>Windows-Metafile (WMF, auch Placeable-WMF, nur Windows).</summary>
    Wmf,
}

/// <summary>
/// Erkennen von Bildformaten am Inhalt (Kennung der Datei), für Formate ohne Kennung (Targa, Faxdaten, Alias PIX) an der
/// Endung; dazu die Endungen und MIME-Typen für Dateidialoge und eingebettete Dateien.
/// </summary>
public static class ImageFormats
{
    /// <summary>Alle Endungen, die Plakette als Bild öffnet (Kleinbuchstaben, ohne Punkt), in der Reihenfolge des Dialogs.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
    [
        "png", "jpg", "jpeg", "jpe", "jfif", "bmp", "dib", "rle", "gif", "tif", "tiff", "webp", "ico", "cur", "pcx", "psd", "psb",
        "tga", "targa", "vda", "icb", "vst", "pix", "pbm", "pgm", "ppm", "pnm", "pam", "pxm", "jp2", "j2k", "j2c", "jpc", "jpf",
        "fax", "g3", "g3n", "g3f", "svg", "svgz", "pdf", "emf", "wmf",
    ];

    /// <summary>Die Endungen eines Formats (Kleinbuchstaben, ohne Punkt).</summary>
    public static IReadOnlyList<string> ExtensionsOf(ImageFormat format) => format switch
    {
        ImageFormat.Png => ["png"],
        ImageFormat.Jpeg => ["jpg", "jpeg", "jpe", "jfif"],
        ImageFormat.Bmp => ["bmp", "dib", "rle"],
        ImageFormat.Gif => ["gif"],
        ImageFormat.WebP => ["webp"],
        ImageFormat.Ico => ["ico", "cur"],
        ImageFormat.Tiff => ["tif", "tiff"],
        ImageFormat.Pcx => ["pcx"],
        ImageFormat.Psd => ["psd", "psb"],
        ImageFormat.Tga => ["tga", "targa", "vda", "icb", "vst"],
        ImageFormat.Pnm => ["pbm", "pgm", "ppm", "pnm", "pam", "pxm"],
        ImageFormat.Jpeg2000 => ["jp2", "j2k", "j2c", "jpc", "jpf"],
        ImageFormat.Fax => ["fax", "g3", "g3n", "g3f"],
        ImageFormat.AliasPix => ["pix"],
        ImageFormat.Svg => ["svg", "svgz"],
        ImageFormat.Pdf => ["pdf"],
        ImageFormat.Emf => ["emf"],
        ImageFormat.Wmf => ["wmf"],
        _ => [],
    };

    /// <summary>MIME-Typ eines Formats (für eingebettete Dateien); leer bei <see cref="ImageFormat.Unknown"/>.</summary>
    public static string MediaType(ImageFormat format) => format switch
    {
        ImageFormat.Png => "image/png",
        ImageFormat.Jpeg => "image/jpeg",
        ImageFormat.Bmp => "image/bmp",
        ImageFormat.Gif => "image/gif",
        ImageFormat.WebP => "image/webp",
        ImageFormat.Ico => "image/x-icon",
        ImageFormat.Tiff => "image/tiff",
        ImageFormat.Pcx => "image/x-pcx",
        ImageFormat.Psd => "image/vnd.adobe.photoshop",
        ImageFormat.Tga => "image/x-tga",
        ImageFormat.Pnm => "image/x-portable-anymap",
        ImageFormat.Jpeg2000 => "image/jp2",
        ImageFormat.Fax => "image/g3fax",
        ImageFormat.AliasPix => "image/x-alias-pix",
        ImageFormat.Svg => "image/svg+xml",
        ImageFormat.Pdf => "application/pdf",
        ImageFormat.Emf => "image/emf",
        ImageFormat.Wmf => "image/wmf",
        _ => "",
    };

    /// <summary>Format zu einer Dateiendung (mit oder ohne Punkt, ohne Groß-/Kleinschreibung); Unknown, wenn unbekannt.</summary>
    public static ImageFormat FromExtension(string? extensionOrPath)
    {
        if (string.IsNullOrEmpty(extensionOrPath)) return ImageFormat.Unknown;
        string ext = extensionOrPath.Contains('.', StringComparison.Ordinal) ? Path.GetExtension(extensionOrPath) : extensionOrPath;
        ext = ext.TrimStart('.').ToLowerInvariant();
        foreach (var format in Enum.GetValues<ImageFormat>())
            if (ExtensionsOf(format).Contains(ext)) return format;
        return ImageFormat.Unknown;
    }

    /// <summary>Endung für „als Datei speichern“ (mit Punkt): aus dem Format, sonst „.bin“.</summary>
    public static string DefaultExtension(ImageFormat format) => ExtensionsOf(format) is [var first, ..] ? "." + first : ".bin";

    /// <summary>
    /// Erkennt das Format am Inhalt; <paramref name="fileName"/> (Endung) hilft nur bei Formaten ohne Kennung (Targa,
    /// Faxdaten, Alias PIX) und bei SVG ohne XML-Kopf.
    /// </summary>
    public static ImageFormat Detect(ReadOnlySpan<byte> data, string? fileName = null)
    {
        var hint = FromExtension(fileName);
        if (data.Length < 4) return ImageFormat.Unknown;
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return ImageFormat.Png;
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return ImageFormat.Jpeg;
        if (data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8)) return ImageFormat.Gif;
        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8)) return ImageFormat.WebP;
        if (data.StartsWith("II*\0"u8) || data.StartsWith("MM\0*"u8) || data.StartsWith("II+\0"u8) || data.StartsWith("MM\0+"u8)) return ImageFormat.Tiff;
        if (data.StartsWith("8BPS"u8)) return ImageFormat.Psd;
        if (data.StartsWith("BM"u8) && data.Length >= 18) return ImageFormat.Bmp;
        if (IsDibHeader(data)) return ImageFormat.Bmp;
        if (data.Length >= 6 && data[0] == 0 && data[1] == 0 && data[2] is 1 or 2 && data[3] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) > 0)
            return ImageFormat.Ico;
        if (data.Length >= 12 && data.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A])) return ImageFormat.Jpeg2000;
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x4F, 0xFF, 0x51])) return ImageFormat.Jpeg2000;
        if (IsPdf(data)) return ImageFormat.Pdf;
        if (data.Length >= 44 && BinaryPrimitives.ReadUInt32LittleEndian(data) == 1 && data.Slice(40, 4).SequenceEqual(" EMF"u8)) return ImageFormat.Emf;
        if (BinaryPrimitives.ReadUInt32LittleEndian(data) == 0x9AC6CDD7) return ImageFormat.Wmf;
        if (data.Length >= 18 && BinaryPrimitives.ReadUInt16LittleEndian(data) is 1 or 2 && BinaryPrimitives.ReadUInt16LittleEndian(data[2..]) == 9
            && BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) is 0x0100 or 0x0300) return ImageFormat.Wmf;
        if (data.Length >= 3 && data[0] == 'P' && data[1] is >= (byte)'1' and <= (byte)'7' && data[2] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            return ImageFormat.Pnm;
        if (data[0] == 0x0A && data[1] is 0 or 2 or 3 or 4 or 5 && data[2] is 0 or 1 && data[3] is 1 or 2 or 4 or 8 && data.Length >= 128) return ImageFormat.Pcx;
        if (IsSvg(data, hint == ImageFormat.Svg)) return ImageFormat.Svg;
        if (data.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B]) && hint == ImageFormat.Svg) return ImageFormat.Svg;
        // Ohne Kennung: Targa (Kopf prüfen oder Fußzeile der Version 2), Faxdaten, Alias PIX nach Endung
        if (TgaDecoder.HasFooter(data) && TgaDecoder.IsHeaderValid(data)) return ImageFormat.Tga;
        return hint switch
        {
            ImageFormat.Tga when TgaDecoder.IsHeaderValid(data) => ImageFormat.Tga,
            ImageFormat.AliasPix when TgaDecoder.IsHeaderValid(data) => ImageFormat.Tga,
            ImageFormat.AliasPix when AliasPixDecoder.IsHeaderValid(data) => ImageFormat.AliasPix,
            ImageFormat.Fax => ImageFormat.Fax,
            _ => ImageFormat.Unknown,
        };
    }

    /// <summary>Kopf einer DIB ohne Dateikopf (BITMAPINFOHEADER und Nachfolger, z. B. aus der Zwischenablage).</summary>
    private static bool IsDibHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 40) return false;
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (size is not (40 or 52 or 56 or 108 or 124)) return false;
        int width = BinaryPrimitives.ReadInt32LittleEndian(data[4..]), height = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        ushort planes = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]), bits = BinaryPrimitives.ReadUInt16LittleEndian(data[14..]);
        return width > 0 && height != 0 && planes == 1 && bits is 1 or 4 or 8 or 16 or 24 or 32;
    }

    private static bool IsPdf(ReadOnlySpan<byte> data)
    {
        // Manche Erzeuger setzen Müll vor den Kopf; PDF-Leser suchen ihn in den ersten 1024 Bytes
        var head = data[..Math.Min(data.Length, 1024)];
        return head.IndexOf("%PDF-"u8) >= 0;
    }

    /// <summary>XML mit einem &lt;svg-Element am Anfang (BOM, Leerraum, XML-Kopf, Kommentare und DOCTYPE davor erlaubt).</summary>
    private static bool IsSvg(ReadOnlySpan<byte> data, bool hinted)
    {
        var head = data[..Math.Min(data.Length, 4096)];
        if (head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) head = head[3..];
        int start = 0;
        while (start < head.Length && head[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') start++;
        if (start >= head.Length || head[start] != '<') return false;
        string text = Encoding.UTF8.GetString(head[start..]);
        return text.Contains("<svg", StringComparison.Ordinal) && (hinted || text.StartsWith("<?xml", StringComparison.Ordinal)
            || text.StartsWith("<svg", StringComparison.Ordinal) || text.StartsWith("<!--", StringComparison.Ordinal)
            || text.StartsWith("<!DOCTYPE svg", StringComparison.OrdinalIgnoreCase));
    }
}
