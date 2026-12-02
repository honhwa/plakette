// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using SkiaSharp;
using static Plakette.Tests.Rendering.RenderTestSupport;

namespace Plakette.Tests.Rendering;

/// <summary>Bildquellen (riesige Bilder, EXIF-Ausrichtung, verkleinertes Dekodieren) und die Schwelle 0 … 255.</summary>
public sealed class ImageSourceTests
{
    [Fact]
    public void Schwelle_255_laesst_Weiss_weiss()
    {
        // Weißes Etikett mit einem Bild (weiß, schwarz, transparent) bei der höchsten Schwelle: nur Schwarz wird schwarz
        var image = new ImageItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 10, ImageBase64 = HalfBlackPng(), Dither = false, Threshold = 255 };
        var b = LabelLayout.Measure(image, "", 203).Bounds;
        using (var bitmap = RenderWith(203, new RenderOptions { MonochromeThreshold = 255 }, image))
        {
            Assert.Equal(SKColors.White, bitmap.GetPixel(0, 0));
            Assert.True(IsDark(bitmap, b.X + b.Width / 4, b.Y + b.Height / 2));
            Assert.False(IsDark(bitmap, b.X + 3 * b.Width / 4, b.Y + b.Height / 4));
            Assert.False(IsDark(bitmap, b.X + 3 * b.Width / 4, b.Y + 3 * b.Height / 4));
        }
        using (var dithered = Render(203, new ImageItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 10, ImageBase64 = HalfBlackPng(), Dither = true, Threshold = 255 }))
        {
            Assert.False(IsDark(dithered, b.X + 3 * b.Width / 4, b.Y + b.Height / 4));
            Assert.False(IsDark(dithered, b.Right - 1, b.Bottom - 1));
        }
        // Schwelle 0: alles weiß
        using var none = Render(203, new ImageItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 10, ImageBase64 = HalfBlackPng(), Dither = false, Threshold = 0 });
        Assert.Equal(0, DarkCount(none));
    }

    /// <summary>
    /// PNG mit beliebiger Größe im Kopf (8 Bit Grau, alles schwarz); IDAT nur für die ersten <paramref name="rows"/>
    /// Zeilen (ohne Angabe alle).
    /// </summary>
    private static string HugePng(int width, int height, int? rows = null)
    {
        using var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // 8 Bit Grau
        WriteChunk(stream, "IHDR", header);
        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
            {
                var row = new byte[width + 1];
                for (int i = 0; i < (rows ?? height); i++) zlib.Write(row);
            }
            WriteChunk(stream, "IDAT", compressed.ToArray());
        }
        WriteChunk(stream, "IEND", []);
        return Convert.ToBase64String(stream.ToArray());
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        byte[] typeAndData = [.. Encoding.ASCII.GetBytes(type), .. data];
        output.Write(typeAndData);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typeAndData));
        output.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    [Fact]
    public void Riesige_Bildquelle_ist_ein_Fehler_statt_einer_Ausnahme()
    {
        // 100 000 × 100 000 Pixel im Kopf, kleines Ziel: Fehler schon beim Messen, keine Ausnahme beim Rendern
        var image = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = HugePng(100_000, 100_000, 4) };
        var layout = LabelLayout.Measure(image, "", 203);
        Assert.Equal("Die Bilddatei hat zu viele Pixel (100000 × 100000); höchstens 64 Millionen sind möglich.", layout.Error);
        using (var shown = RenderWith(203, new RenderOptions { ShowErrors = true }, image))
            Assert.True(IsReddish(shown.GetPixel(layout.Bounds.X + 1, layout.Bounds.Y + 1)));
        using (var print = Render(203, image))
            Assert.Equal(0, DarkCount(print));
        var ex = Assert.Throws<InvalidOperationException>(() => LabelRenderer.RenderItem(image, "", 203));
        Assert.Equal(layout.Error, ex.Message);

        // Unter der Grenze geht es: ganz schwarz
        var allowed = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = HugePng(4000, 4000), Dither = false };
        Assert.Null(LabelLayout.Measure(allowed, "", 203).Error);
        using var ok = Render(203, allowed);
        Assert.Equal(Units.ToDots(20, 203) * Units.ToDots(20, 203), DarkCount(ok));
    }

    /// <summary>Prüft, dass die Bilddaten ein Objektfehler sind: Measure, Render (mit und ohne Fehleranzeige), RenderItem.</summary>
    private static void AssertImageError(string base64, string because, string expected = "Die Bilddaten sind beschädigt oder unvollständig.")
    {
        var image = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = base64, Dither = false };
        var layout = LabelLayout.Measure(image, "", 203);
        Assert.True(layout.Error == expected, $"{because}: {layout.Error}");
        using (var shown = RenderWith(203, new RenderOptions { ShowErrors = true }, image))
            Assert.True(IsReddish(shown.GetPixel(layout.Bounds.X + 1, layout.Bounds.Y + 1)), because);
        using (var print = Render(203, image))
            Assert.Equal(0, DarkCount(print));
        var ex = Assert.Throws<InvalidOperationException>(() => LabelRenderer.RenderItem(image, "", 203));
        Assert.Equal(layout.Error, ex.Message);
    }

    [Fact]
    public void Abgeschnittene_oder_beschaedigte_Bilddaten_sind_ein_Fehler()
    {
        // Schwarzes PNG 200 × 200: ganz in Ordnung, dann abgeschnitten (halb, nur Kopf) und mit fehlenden Zeilen
        using var black = new SKBitmap(new SKImageInfo(200, 200, SKColorType.Bgra8888, SKAlphaType.Opaque));
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 200; x++)
                black.SetPixel(x, y, (x * 7 + y * 13) % 5 == 0 ? SKColors.White : SKColors.Black);
        using var blackImage = SKImage.FromBitmap(black);
        byte[] png;
        using (var encoded = blackImage.Encode(SKEncodedImageFormat.Png, 100)) png = encoded.ToArray();
        var whole = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Convert.ToBase64String(png), Dither = false };
        Assert.Null(LabelLayout.Measure(whole, "", 203).Error);
        using (var item = LabelRenderer.RenderItem(whole, "", 203)) Assert.True(DarkCount(item) > 0);

        AssertImageError(Convert.ToBase64String(png[..(png.Length / 2)]), "halbes PNG");
        AssertImageError(Convert.ToBase64String(png[..60]), "PNG nur mit Kopf");
        AssertImageError(HugePng(400, 400, 10), "PNG mit fehlenden Zeilen");

        // Beschädigt: ein Byte mitten in den Bilddaten verändert (CRC stimmt dann nicht mehr)
        byte[] damaged = [.. png];
        damaged[png.Length / 2] ^= 0x5A;
        AssertImageError(Convert.ToBase64String(damaged), "beschädigtes PNG");

        // JPEG: ganz in Ordnung, dann abgeschnitten
        byte[] jpeg;
        using (var encoded = blackImage.Encode(SKEncodedImageFormat.Jpeg, 90)) jpeg = encoded.ToArray();
        var wholeJpeg = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Convert.ToBase64String(jpeg), Dither = false };
        Assert.Null(LabelLayout.Measure(wholeJpeg, "", 203).Error);
        AssertImageError(Convert.ToBase64String(jpeg[..(jpeg.Length / 2)]), "halbes JPEG");
        AssertImageError(Convert.ToBase64String(jpeg[..400]), "JPEG nur mit Kopf");
    }

    [Fact]
    public void WebP_GIF_und_BMP_werden_gelesen_unbekannte_Daten_sind_ein_Fehler()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(16, 16, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.Black);
        using var image = SKImage.FromBitmap(bitmap);
        using var webp = image.Encode(SKEncodedImageFormat.Webp, 100);
        // GIF 1 x 1 (fast schwarz, ohne Transparenz)
        foreach (var (base64, name) in new[] { (Convert.ToBase64String(webp.ToArray()), "WebP"), ("R0lGODlhAQABAIAAAAUEBAAAACwAAAAAAQABAAACAkQBADs=", "GIF"), (Convert.ToBase64String(Bmp24(4, 4)), "BMP") })
        {
            var item = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = base64, Dither = false };
            Assert.True(LabelLayout.Measure(item, "", 203).Error is null, name);
            using var print = Render(203, item);
            Assert.Equal(Units.ToDots(20, 203) * Units.ToDots(20, 203), DarkCount(print));
        }
        AssertImageError(Convert.ToBase64String("Hallo, das ist kein Bild."u8.ToArray()), "Text",
            "Das Bildformat wird nicht unterstützt (möglich sind PNG, JPEG, BMP, GIF, TIFF, WebP, ICO, PCX, PSD, TGA, PNM, JPEG 2000, Fax, SVG, PDF, EMF/WMF).");
    }

    /// <summary>Unkomprimiertes BMP mit 24 Bit je Pixel, ganz schwarz.</summary>
    private static byte[] Bmp24(int width, int height)
    {
        int rowBytes = (width * 3 + 3) & ~3;
        int size = 54 + rowBytes * height;
        var bmp = new byte[size];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), size);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), height);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(34), rowBytes * height);
        return bmp;
    }

    /// <summary>JPEG als Base64 mit EXIF-Ausrichtung (APP1 direkt nach SOI).</summary>
    private static string JpegWithOrientation(SKBitmap source, ushort orientation)
    {
        using var image = SKImage.FromBitmap(source);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var bytes = jpeg.ToArray();
        byte[] exif =
        [
            0x45, 0x78, 0x69, 0x66, 0, 0,                                // "Exif\0\0"
            0x4D, 0x4D, 0, 0x2A, 0, 0, 0, 8,                             // TIFF-Kopf (Motorola), erstes IFD bei 8
            0, 1,                                                        // ein Eintrag
            0x01, 0x12, 0, 3, 0, 0, 0, 1, (byte)(orientation >> 8), (byte)orientation, 0, 0, // Orientation, SHORT, 1 Wert
            0, 0, 0, 0,                                                  // kein weiteres IFD
        ];
        int length = exif.Length + 2;
        byte[] app1 = [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. exif];
        return Convert.ToBase64String([.. bytes.Take(2), .. app1, .. bytes.Skip(2)]);
    }

    [Theory]
    [InlineData(1, false, true)]  // ohne Drehung: links schwarz
    [InlineData(6, true, true)]   // 90° im Uhrzeigersinn anzeigen: oben schwarz
    [InlineData(8, true, false)]  // 90° gegen den Uhrzeigersinn anzeigen: unten schwarz
    [InlineData(3, false, false)] // 180°: rechts schwarz
    [InlineData(2, false, false)] // gespiegelt: rechts schwarz
    public void Jpeg_folgt_der_EXIF_Ausrichtung(ushort orientation, bool vertical, bool blackFirst)
    {
        // Quelle 64 × 32: linke Hälfte schwarz, rechte weiß
        using var source = new SKBitmap(new SKImageInfo(64, 32, SKColorType.Bgra8888, SKAlphaType.Opaque));
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 64; x++)
                source.SetPixel(x, y, x < 32 ? SKColors.Black : SKColors.White);
        var image = new ImageItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 20, ImageBase64 = JpegWithOrientation(source, orientation), Dither = false };
        var layout = LabelLayout.Measure(image, "", 203);
        Assert.Null(layout.Error);
        using var bitmap = Render(203, image);
        var b = layout.Bounds;
        (int X, int Y) first = vertical ? (b.X + b.Width / 2, b.Y + b.Height / 4) : (b.X + b.Width / 4, b.Y + b.Height / 2);
        (int X, int Y) second = vertical ? (b.X + b.Width / 2, b.Y + 3 * b.Height / 4) : (b.X + 3 * b.Width / 4, b.Y + b.Height / 2);
        Assert.Equal(blackFirst, IsDark(bitmap, first.X, first.Y));
        Assert.Equal(!blackFirst, IsDark(bitmap, second.X, second.Y));
    }

    [Fact]
    public void Ausrichtungsmatrizen_bilden_die_Quelle_richtig_ab()
    {
        // Quelle 4 × 2: wohin der Punkt (0, 0) (erste Zeile, erste Spalte) fällt, und die Größe des ausgerichteten Bildes
        var expected = new Dictionary<SKEncodedOrigin, (SKPoint Origin, float Width, float Height)>
        {
            [SKEncodedOrigin.TopLeft] = (new SKPoint(0, 0), 4, 2),
            [SKEncodedOrigin.TopRight] = (new SKPoint(4, 0), 4, 2),
            [SKEncodedOrigin.BottomRight] = (new SKPoint(4, 2), 4, 2),
            [SKEncodedOrigin.BottomLeft] = (new SKPoint(0, 2), 4, 2),
            [SKEncodedOrigin.LeftTop] = (new SKPoint(0, 0), 2, 4),
            [SKEncodedOrigin.RightTop] = (new SKPoint(2, 0), 2, 4),
            [SKEncodedOrigin.RightBottom] = (new SKPoint(2, 4), 2, 4),
            [SKEncodedOrigin.LeftBottom] = (new SKPoint(0, 4), 2, 4),
        };
        foreach (var (origin, (point, width, height)) in expected)
        {
            var m = Plakette.Core.Rendering.Images.ImageDecoder.Orientation(origin, 4, 2);
            Assert.Equal(point, m.MapPoint(0, 0));
            Assert.Equal(new SKRect(0, 0, width, height), m.MapRect(new SKRect(0, 0, 4, 2)));
        }
    }

    [Fact]
    public void Grosses_Jpeg_wird_gelesen_und_gedruckt()
    {
        using var source = new SKBitmap(new SKImageInfo(2400, 1600, SKColorType.Bgra8888, SKAlphaType.Opaque));
        source.Erase(SKColors.Black);
        string jpeg = JpegWithOrientation(source, 1);
        int target = Units.ToDots(20, 203);
        var info = Plakette.Core.Rendering.Images.LabelImages.Read(Convert.FromBase64String(jpeg), null);
        Assert.Equal((2400, 1600), (info.PixelWidth, info.PixelHeight));
        var image = new ImageItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 20, ImageBase64 = jpeg, Dither = false };
        using var bitmap = Render(203, image);
        Assert.Equal(target * target, DarkCount(bitmap));
    }

    [Fact]
    public void Grafikschrift_nimmt_fehlende_Zeichen_aus_einer_Systemschrift()
    {
        // Lateinisch: nur Inter, ein Stück
        using (var latin = new TextFonts(new SKFont(EmbeddedFonts.InterRegular, 40), false, false, EmbeddedFonts.Fallback))
            Assert.Single(latin.Segments("Grüße, Ærø"));
        // Ohne Ersatzschrift oder ohne passende bleibt alles bei Inter (Ersatzzeichen)
        using (var none = new TextFonts(new SKFont(EmbeddedFonts.InterRegular, 40), false, false, null))
            Assert.Single(none.Segments("Ab你好c"));
        using (var noMatch = new TextFonts(new SKFont(EmbeddedFonts.InterRegular, 40), false, false, (_, _, _) => EmbeddedFonts.InterBold))
            Assert.Single(noMatch.Segments("Ab你好c"));

        // Hat das System eine Schrift mit chinesischen Zeichen, kommen sie daraus; sonst bleibt es bei den Ersatzzeichen
        if (EmbeddedFonts.Fallback('你', false, false) is null) return;
        using var fonts = new TextFonts(new SKFont(EmbeddedFonts.InterRegular, 40), false, false, EmbeddedFonts.Fallback);
        var segments = fonts.Segments("Ab你好c");
        Assert.Equal(["Ab", "你好", "c"], segments.Select(s => s.Text));
        Assert.Same(fonts.Primary, segments[0].Font);
        Assert.NotSame(fonts.Primary, segments[1].Font);
        Assert.Same(fonts.Primary, segments[2].Font);
        using var boxes = new TextFonts(new SKFont(EmbeddedFonts.InterRegular, 40), false, false, null);
        using var withFallback = fonts.GetTextPath("你好", 0, 0);
        using var withoutFallback = boxes.GetTextPath("你好", 0, 0);
        Assert.NotEqual(withoutFallback.TightBounds, withFallback.TightBounds);

        // Gerendert: ganz im Rechteck des Layouts
        var chinese = new TextItem { X = 5, Y = 5, Content = "你好 Plakette", Font = TextFont.Graphic, FontHeightMm = 8 };
        var layout = LabelLayout.Measure(chinese, chinese.Content, 203);
        using var bitmap = Render(203, chinese);
        var dark = DarkBounds(bitmap);
        Assert.False(dark.IsEmpty);
        Assert.True(dark.X >= layout.Bounds.X && dark.Right <= layout.Bounds.Right && dark.Y >= layout.Bounds.Y && dark.Bottom <= layout.Bounds.Bottom, $"{dark} in {layout.Bounds}");
    }
}
