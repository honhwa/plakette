// SPDX-License-Identifier: MIT
using System.IO.Compression;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;
using Plakette.Tests.TestSupport;
using SkiaSharp;
using static Plakette.Tests.Rendering.RenderTestSupport;

namespace Plakette.Tests.Rendering.Images;

/// <summary>Jedes Bildformat (Kapitel 14 OB-614 ff., DF-020 ff.): erkannt, gelesen, richtig herum gedruckt; Fehler am Objekt.</summary>
public sealed class ImageFormatTests
{
    /// <summary>Bild 20 × 20 mm bei 203 dpi mit fester Schwelle: links muss es schwarz, rechts weiß sein.</summary>
    internal static void AssertPattern(byte[] data, string name, int page = 1, bool uniform = false)
    {
        var item = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Convert.ToBase64String(data), DitherMode = DitherMode.Threshold, Page = page };
        var layout = LabelLayout.Measure(item, "", 203);
        Assert.True(layout.Error is null, $"{name}: {layout.Error}");
        using var bitmap = Render(203, item);
        var b = layout.Bounds;
        Assert.True(IsDark(bitmap, b.X + b.Width / 4, b.Y + b.Height / 2), $"{name}: links nicht schwarz");
        if (!uniform) Assert.False(IsDark(bitmap, b.X + 3 * b.Width / 4, b.Y + b.Height / 2), $"{name}: rechts nicht weiß");
    }

    public static TheoryData<string, ImageFormat, string?> Formats => new()
    {
        { "png", ImageFormat.Png, null },
        { "jpeg", ImageFormat.Jpeg, null },
        { "webp", ImageFormat.WebP, null },
        { "bmp", ImageFormat.Bmp, null },
        { "dib", ImageFormat.Bmp, "bild.dib" },
        { "rle", ImageFormat.Bmp, "bild.rle" },
        { "ico", ImageFormat.Ico, null },
        { "cur", ImageFormat.Ico, null },
        { "tiff", ImageFormat.Tiff, null },
        { "tiff-deflate", ImageFormat.Tiff, null },
        { "pcx8", ImageFormat.Pcx, null },
        { "pcx24", ImageFormat.Pcx, null },
        { "psd", ImageFormat.Psd, null },
        { "psd-rle", ImageFormat.Psd, null },
        { "psd-cmyk", ImageFormat.Psd, null },
        { "psd-gray", ImageFormat.Psd, null },
        { "tga", ImageFormat.Tga, "bild.tga" },
        { "tga-rle", ImageFormat.Tga, null },
        { "vda", ImageFormat.Tga, "bild.vda" },
        { "pix", ImageFormat.Tga, "bild.pix" },
        { "p1", ImageFormat.Pnm, null },
        { "p2", ImageFormat.Pnm, null },
        { "p3", ImageFormat.Pnm, null },
        { "p4", ImageFormat.Pnm, null },
        { "p5", ImageFormat.Pnm, null },
        { "p6", ImageFormat.Pnm, null },
        { "p7", ImageFormat.Pnm, null },
        { "jp2", ImageFormat.Jpeg2000, null },
        { "svg", ImageFormat.Svg, null },
        { "pdf", ImageFormat.Pdf, null },
    };

    internal static byte[] Data(string name) => name switch
    {
        "png" => ImageFixtures.Png(),
        "jpeg" => ImageFixtures.Jpeg(),
        "webp" => ImageFixtures.WebP(),
        "bmp" => ImageFixtures.Bmp(),
        "dib" => ImageFixtures.Dib(),
        "rle" => ImageFixtures.Rle8(),
        "ico" => ImageFixtures.Ico(),
        "cur" => ImageFixtures.Ico(cursor: true),
        "tiff" => ImageFixtures.Tiff(),
        "tiff-deflate" => ImageFixtures.Tiff(compression: BitMiracle.LibTiff.Classic.Compression.DEFLATE),
        "pcx8" => ImageFixtures.Pcx(),
        "pcx24" => ImageFixtures.Pcx(trueColor: true),
        "psd" => ImageFixtures.Psd(),
        "psd-rle" => ImageFixtures.Psd(rle: true),
        "psd-cmyk" => ImageFixtures.Psd(mode: 4),
        "psd-gray" => ImageFixtures.Psd(mode: 1),
        "tga" or "vda" or "pix" => ImageFixtures.Tga(),
        "tga-rle" => ImageFixtures.Tga(rle: true),
        "jp2" => ImageFixtures.Jpeg2000(),
        "svg" => ImageFixtures.Svg(),
        "pdf" => ImageFixtures.Pdf(),
        _ when name.StartsWith('p') && name.Length == 2 => ImageFixtures.Pnm(name[1]),
        _ => throw new ArgumentException(name),
    };

    [Theory]
    [MemberData(nameof(Formats))]
    public void Format_wird_erkannt_gelesen_und_richtig_herum_gedruckt(string name, ImageFormat format, string? fileName)
    {
        var data = Data(name);
        Assert.Equal(format, ImageFormats.Detect(data, fileName));
        var info = LabelImages.Read(data, fileName);
        Assert.Equal(format, info.Format);
        Assert.True(info.WidthMm > 0 && info.HeightMm > 0);
        if (fileName is null) AssertPattern(data, name);
        else
        {
            // Mit Endung (Formate ohne Kennung): als verknüpfte Datei, die Endung kommt aus dem Pfad
            using var folder = new TempFolder();
            File.WriteAllBytes(folder.File(fileName), data);
            var item = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, Path = folder.File(fileName), DitherMode = DitherMode.Threshold };
            var layout = LabelLayout.Measure(item, "", 203);
            Assert.True(layout.Error is null, $"{name}: {layout.Error}");
            using var bitmap = Render(203, item);
            Assert.True(IsDark(bitmap, layout.Bounds.X + layout.Bounds.Width / 4, layout.Bounds.Y + layout.Bounds.Height / 2), name);
            Assert.False(IsDark(bitmap, layout.Bounds.X + 3 * layout.Bounds.Width / 4, layout.Bounds.Y + layout.Bounds.Height / 2), name);
        }
    }

    [Fact]
    public void Gif_zeigt_das_erste_Bild()
    {
        var data = ImageFixtures.AnimatedGif();
        Assert.Equal(ImageFormat.Gif, ImageFormats.Detect(data));
        AssertPattern(data, "gif", uniform: true);
    }

    [Fact]
    public void Tiff_Seite_ist_waehlbar_und_eine_fehlende_Seite_ist_ein_Fehler()
    {
        var data = ImageFixtures.Tiff(pages: 3);
        Assert.Equal(3, LabelImages.Read(data, null).PageCount);
        AssertPattern(data, "Seite 1");
        // Seite 2 ganz weiß, Seite 3 ganz schwarz
        var white = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Convert.ToBase64String(data), Page = 2, DitherMode = DitherMode.Threshold };
        using (var bitmap = Render(203, white)) Assert.Equal(0, DarkCount(bitmap));
        var black = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Convert.ToBase64String(data), Page = 3, DitherMode = DitherMode.Threshold };
        using (var bitmap = Render(203, black)) Assert.Equal(Units.ToDots(20, 203) * Units.ToDots(20, 203), DarkCount(bitmap));
        var missing = new ImageItem { ImageBase64 = Convert.ToBase64String(data), Page = 4 };
        Assert.Equal("Die Datei hat 3 Seite(n); Seite 4 gibt es nicht.", LabelLayout.Measure(missing, "", 203).Error);
        // Auflösung aus der Datei: 8 Pixel bei 300 dpi
        Assert.Equal(8 * 25.4 / 300, LabelImages.Read(data, null).WidthMm, 3);
    }

    [Fact]
    public void Pdf_Seite_wird_in_Druckaufloesung_gerendert()
    {
        var data = ImageFixtures.Pdf(pages: 2);
        var info = LabelImages.Read(data, null);
        Assert.Equal((ImageFormat.Pdf, 2, true), (info.Format, info.PageCount, info.IsVector));
        Assert.Equal(25.4, info.WidthMm, 3);
        AssertPattern(data, "pdf");
        AssertPattern(data, "pdf Seite 2", page: 2);
        var missing = new ImageItem { ImageBase64 = Convert.ToBase64String(data), Page = 3 };
        Assert.Equal("Die Datei hat 2 Seite(n); Seite 3 gibt es nicht.", LabelLayout.Measure(missing, "", 203).Error);
        // Scharf: bei 600 dpi (24 Punkte je mm, 25,4 mm = 610 Punkte) ist genau die linke Hälfte schwarz (kein hochskaliertes Raster)
        var sharp = new ImageItem { X = 0, Y = 0, WidthMm = 25.4, HeightMm = 25.4, ImageBase64 = Convert.ToBase64String(data), DitherMode = DitherMode.Threshold };
        using var bitmap = Render(600, sharp);
        Assert.Equal(new DotRect(0, 0, 305, 610), DarkBounds(bitmap));
    }

    [Fact]
    public void Svg_ist_ein_Vektor_mit_Einheiten_und_wird_scharf_gedruckt()
    {
        var info = LabelImages.Read(ImageFixtures.Svg(), null);
        Assert.True(info.IsVector);
        // Svg.Skia rundet die Größe auf ganze CSS-Pixel (8 mm ≈ 30 px)
        Assert.Equal(8, info.WidthMm, 0);
        Assert.Equal(8, info.HeightMm, 0);
        var item = new ImageItem { X = 0, Y = 0, WidthMm = 25.4, HeightMm = 25.4, ImageBase64 = Convert.ToBase64String(ImageFixtures.Svg()), DitherMode = DitherMode.Threshold };
        using var bitmap = Render(600, item);
        Assert.Equal(new DotRect(0, 0, 305, 610), DarkBounds(bitmap));
        // SVGZ (gzip) wird entpackt
        using var zipped = new MemoryStream();
        using (var gzip = new GZipStream(zipped, CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(ImageFixtures.Svg());
        Assert.Equal(ImageFormat.Svg, LabelImages.Read(zipped.ToArray(), "bild.svgz").Format);
    }

    [Fact]
    public void Svg_ohne_Verweise_nach_aussen_ohne_Skripte_und_ohne_Entitaeten()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(folder.File("schwarz.png"), ImageFixtures.Png());
        // Externe Bilder (Datei, Netz) und Skripte fallen weg: nur das Rechteck bleibt
        string external = $"<image x=\"4\" y=\"0\" width=\"4\" height=\"8\" xlink:href=\"file:///{folder.File("schwarz.png").Replace('\\', '/')}\"/>"
            + "<image x=\"4\" y=\"0\" width=\"4\" height=\"8\" href=\"http://example.invalid/x.png\"/><script>alert(1)</script>"
            + "<rect x=\"4\" width=\"4\" height=\"8\" style=\"fill:url(http://example.invalid/a.svg#p)\"/>";
        var sanitized = SvgDecoder.Sanitize(ImageFixtures.Svg(external));
        Assert.DoesNotContain("schwarz.png", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("example.invalid", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("script", sanitized, StringComparison.Ordinal);
        AssertPattern(ImageFixtures.Svg(external), "svg extern");

        // Entitäten (Milliarden-Lacher) und <use>-Ketten, die sich vervielfachen, sind ein Fehler
        const string unsafeMessage = "Die SVG-Datei lässt sich nicht verwenden: Sie ist zu komplex oder enthält Entitäten.";
        var entities = Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><!DOCTYPE svg [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;\">]><svg xmlns=\"http://www.w3.org/2000/svg\"><text>&b;</text></svg>");
        Assert.Equal(unsafeMessage, Assert.Throws<ImageDecodeException>(() => LabelImages.Read(entities, null)).Message);
        var chain = new StringBuilder("<defs><rect id=\"r0\" width=\"1\" height=\"1\"/>");
        for (int i = 1; i <= 8; i++)
        {
            chain.Append($"<g id=\"r{i}\">");
            for (int k = 0; k < 10; k++) chain.Append($"<use xlink:href=\"#r{i - 1}\"/>");
            chain.Append("</g>");
        }
        chain.Append("</defs><use xlink:href=\"#r8\"/>");
        Assert.Equal(unsafeMessage, Assert.Throws<ImageDecodeException>(() => LabelImages.Read(ImageFixtures.Svg(chain.ToString()), null)).Message);
        var loop = "<defs><g id=\"a\"><use xlink:href=\"#b\"/></g><g id=\"b\"><use xlink:href=\"#a\"/></g></defs><use xlink:href=\"#a\"/>";
        Assert.Equal(unsafeMessage, Assert.Throws<ImageDecodeException>(() => LabelImages.Read(ImageFixtures.Svg(loop), null)).Message);
        string deep = string.Concat(Enumerable.Repeat("<g>", 300)) + string.Concat(Enumerable.Repeat("</g>", 300));
        Assert.Equal(unsafeMessage, Assert.Throws<ImageDecodeException>(() => LabelImages.Read(ImageFixtures.Svg(deep), null)).Message);
    }

    [Fact]
    public void Faxdaten_ohne_Huelle_werden_gelesen()
    {
        var fax = ImageFixtures.Fax();
        Assert.Equal(ImageFormat.Fax, ImageFormats.Detect(fax, "seite.g3n"));
        Assert.Equal(ImageFormat.Unknown, ImageFormats.Detect(fax));
        var info = LabelImages.Read(fax, "seite.g3n");
        Assert.Equal((1728, 40), (info.PixelWidth, info.PixelHeight));
        // G3N: 204 × 98 dpi
        Assert.Equal(1728 * 25.4 / 204, info.WidthMm, 2);
        Assert.Equal(40 * 25.4 / 98, info.HeightMm, 2);
        using var folder = new TempFolder();
        File.WriteAllBytes(folder.File("seite.fax"), fax);
        var item = new ImageItem { X = 0, Y = 0, WidthMm = 40, HeightMm = 10, Path = folder.File("seite.fax"), DitherMode = DitherMode.Threshold };
        using var bitmap = Render(203, item);
        var b = LabelLayout.Measure(item, "", 203).Bounds;
        Assert.True(IsDark(bitmap, b.Width / 4, b.Height / 2));
        Assert.False(IsDark(bitmap, 3 * b.Width / 4, b.Height / 2));
    }

    [Fact]
    public void Aufloesung_der_Datei_bestimmt_die_Originalgroesse()
    {
        // PNG mit pHYs 200 dpi; ohne Angabe 96 dpi; PCX und PSD aus dem Kopf bzw. den Ressourcen
        Assert.Equal(8 * 25.4 / 200, LabelImages.Read(ImageFixtures.PngWithDpi(200), null).WidthMm, 3);
        Assert.Equal(8 * 25.4 / 96, LabelImages.Read(ImageFixtures.Png(), null).WidthMm, 3);
        Assert.Equal(8 * 25.4 / 150, LabelImages.Read(ImageFixtures.Pcx(), null).WidthMm, 3);
        Assert.Equal(8 * 25.4 / 200, LabelImages.Read(ImageFixtures.Psd(), null).WidthMm, 3);
        Assert.Equal(8 * 25.4 / 300, LabelImages.Read(ImageFixtures.Bmp(), null).WidthMm, 2);
    }

    public static TheoryData<string, byte[]> Damaged => new()
    {
        { "PCX abgeschnitten", ImageFixtures.Pcx()[..140] },
        { "PSD abgeschnitten", ImageFixtures.Psd()[..60] },
        { "PSD-RLE abgeschnitten", ImageFixtures.Psd(rle: true)[..^20] },
        { "TGA abgeschnitten", ImageFixtures.Tga()[..40] },
        { "PNM abgeschnitten", ImageFixtures.Pnm('6')[..30] },
        { "TIFF abgeschnitten", ImageFixtures.Tiff()[..60] },
        { "JP2 abgeschnitten", ImageFixtures.Jpeg2000()[..80] },
        { "PDF kaputt", Encoding.ASCII.GetBytes("%PDF-1.4\nkein PDF") },
        { "SVG kaputt", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect") },
    };

    [Theory]
    [MemberData(nameof(Damaged))]
    public void Beschaedigte_Dateien_sind_ein_Fehler_am_Objekt(string name, byte[] data)
    {
        var item = new ImageItem { X = 5, Y = 5, WidthMm = 20, HeightMm = 20, ImageBase64 = Convert.ToBase64String(data) };
        var layout = LabelLayout.Measure(item, "", 203);
        Assert.True(layout.Error is not null, name);
        using var print = Render(203, item);
        Assert.Equal(0, DarkCount(print));
    }

    [Fact]
    public void Riesige_Groessen_im_Kopf_werden_vor_dem_Anlegen_abgelehnt()
    {
        // Wenige Bytes, die 65535 × 65535 bzw. 100 000 × 100 000 Pixel behaupten
        var tga = ImageFixtures.Tga();
        tga[12] = tga[13] = tga[14] = tga[15] = 0xFF;
        var psd = ImageFixtures.Psd();
        psd[14] = psd[18] = 0x01;
        var pnm = Encoding.ASCII.GetBytes("P5\n100000 100000\n255\n\0\0\0");
        var pcx = ImageFixtures.Pcx();
        pcx[8] = pcx[9] = pcx[10] = pcx[11] = 0xFF;
        pcx[66] = pcx[67] = 0xFF;
        foreach (var data in new[] { tga, psd, pnm, pcx })
        {
            var ex = Assert.Throws<ImageDecodeException>(() => LabelImages.Read(data, "bild.tga"));
            Assert.Contains("zu viele Pixel", ex.Message, StringComparison.Ordinal);
        }
        // SVGZ, das sich auf mehr als 64 MiB entpackt
        using var bomb = new MemoryStream();
        using (var gzip = new GZipStream(bomb, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(ImageFixtures.Svg()[..^6]);
            var spaces = new byte[1024 * 1024];
            Array.Fill(spaces, (byte)' ');
            for (int i = 0; i < 70; i++) gzip.Write(spaces);
        }
        Assert.Throws<ImageDecodeException>(() => LabelImages.Read(bomb.ToArray(), "bombe.svgz"));
        // Daten über 64 MiB
        Assert.Contains("größer als 64 MB", Assert.Throws<ImageDecodeException>(() => LabelImages.Read(new byte[ImageLimits.MaxFileBytes + 1], null)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Emf_und_Wmf_ohne_Windows_sind_eine_klare_Meldung()
    {
        // Ohne Rasterer (wie unter Linux und macOS)
        MetafileSupport.Use(new NoRasterizer());
        try
        {
            var emf = new byte[88];
            emf[0] = 1;
            Encoding.ASCII.GetBytes(" EMF").CopyTo(emf, 40);
            Assert.Equal(ImageFormat.Emf, ImageFormats.Detect(emf));
            // NoRasterizer kann nichts lesen: das ist ein kaputtes Bild – die Meldung „nur Windows“ kommt ohne Rasterer
            Assert.Throws<ImageDecodeException>(() => LabelImages.Read(emf, null));
        }
        finally
        {
            MetafileSupport.Use(null);
        }
        if (OperatingSystem.IsWindows()) return;
        var wmf = new byte[40];
        BitConverter.GetBytes(0x9AC6CDD7u).CopyTo(wmf, 0);
        Assert.Equal("EMF- und WMF-Bilder lassen sich nur unter Windows darstellen.",
            Assert.Throws<ImageDecodeException>(() => LabelImages.Read(wmf, null)).Message);
    }

    private sealed class NoRasterizer : IMetafileRasterizer
    {
        public (double WidthMm, double HeightMm)? Measure(byte[] data) => null;
        public byte[]? Rasterize(byte[] data, int width, int height) => null;
    }

    [WindowsFact]
    public void Emf_und_Wmf_werden_unter_Windows_scharf_gezeichnet()
    {
        if (MetafileSupport.Current is null)
        {
            // Das Ziel net10.0 hat die Windows-Anbindung nicht (wie Linux und macOS): klare Meldung
            Assert.Equal("EMF- und WMF-Bilder lassen sich nur unter Windows darstellen.",
                Assert.Throws<ImageDecodeException>(() => LabelImages.Read(WindowsMetafileFixtures.PlaceableWmf(), null)).Message);
            return;
        }
        var emf = WindowsMetafileFixtures.Emf();
        Assert.Equal(ImageFormat.Emf, ImageFormats.Detect(emf));
        var info = LabelImages.Read(emf, null);
        Assert.True(info.IsVector);
        Assert.Equal(20, info.WidthMm, 0);
        AssertPattern(emf, "emf");
        var wmf = WindowsMetafileFixtures.PlaceableWmf();
        Assert.Equal(ImageFormat.Wmf, ImageFormats.Detect(wmf));
        Assert.Equal(25.4, LabelImages.Read(wmf, null).WidthMm, 1);
        AssertPattern(wmf, "wmf");
    }
}
