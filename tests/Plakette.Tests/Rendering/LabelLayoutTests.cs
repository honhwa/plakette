// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using static Plakette.Tests.Rendering.RenderTestSupport;

namespace Plakette.Tests.Rendering;

/// <summary>
/// Layout (Spezifikation §3, §6.2): umschließendes Rechteck nach der Drehung in Punkten, beginnend bei ToDots(X),
/// ToDots(Y); der Renderer zeichnet genau dort.
/// </summary>
public sealed class LabelLayoutTests
{
    public static TheoryData<Rotation, int> RotationsAndDpi()
    {
        var data = new TheoryData<Rotation, int>();
        foreach (var rotation in Enum.GetValues<Rotation>())
            foreach (var dpi in new[] { 203, 300, 600 })
                data.Add(rotation, dpi);
        return data;
    }

    private static DotRect Expected(double xMm, double yMm, double wMm, double hMm, Rotation rotation, int dpi)
    {
        int x = Units.ToDots(xMm, dpi), y = Units.ToDots(yMm, dpi), w = Units.ToDots(wMm, dpi), h = Units.ToDots(hMm, dpi);
        return rotation is Rotation.R90 or Rotation.R270 ? new DotRect(x, y, h, w) : new DotRect(x, y, w, h);
    }

    [Theory]
    [MemberData(nameof(RotationsAndDpi))]
    public void Linie_liegt_bei_allen_Drehungen_im_Rechteck(Rotation rotation, int dpi)
    {
        var line = new LineItem { X = 10.3, Y = 5.2, LengthMm = 30, ThicknessMm = 0.5, Rotation = rotation };
        var layout = LabelLayout.Measure(line, "", dpi);
        Assert.Null(layout.Error);
        Assert.Equal(Expected(10.3, 5.2, 30, 0.5, rotation, dpi), layout.Bounds);
        using var bitmap = Render(dpi, line);
        Assert.Equal(layout.Bounds, DarkBounds(bitmap));
    }

    [Theory]
    [MemberData(nameof(RotationsAndDpi))]
    public void Rechteck_liegt_bei_allen_Drehungen_im_Rechteck(Rotation rotation, int dpi)
    {
        var rect = new RectangleItem { X = 4, Y = 3, WidthMm = 30, HeightMm = 12, ThicknessMm = 1, Rotation = rotation };
        var layout = LabelLayout.Measure(rect, "", dpi);
        Assert.Equal(Expected(4, 3, 30, 12, rotation, dpi), layout.Bounds);
        using var bitmap = Render(dpi, rect);
        Assert.Equal(layout.Bounds, DarkBounds(bitmap));
        // Rahmen: innen weiß
        int cx = layout.Bounds.X + layout.Bounds.Width / 2, cy = layout.Bounds.Y + layout.Bounds.Height / 2;
        Assert.False(IsDark(bitmap, cx, cy));
        Assert.True(IsDark(bitmap, layout.Bounds.X, cy));
    }

    [Theory]
    [MemberData(nameof(RotationsAndDpi))]
    public void Ellipse_und_Bild_liegen_bei_allen_Drehungen_im_Rechteck(Rotation rotation, int dpi)
    {
        var ellipse = new EllipseItem { X = 2, Y = 2, WidthMm = 20, HeightMm = 10, Filled = true, Rotation = rotation };
        var layout = LabelLayout.Measure(ellipse, "", dpi);
        Assert.Equal(Expected(2, 2, 20, 10, rotation, dpi), layout.Bounds);
        using (var bitmap = Render(dpi, ellipse))
        {
            var dark = DarkBounds(bitmap);
            Assert.InRange(dark.X - layout.Bounds.X, 0, 1);
            Assert.InRange(dark.Y - layout.Bounds.Y, 0, 1);
            Assert.InRange(layout.Bounds.Right - dark.Right, 0, 1);
            Assert.InRange(layout.Bounds.Bottom - dark.Bottom, 0, 1);
        }

        var image = new ImageItem { X = 50, Y = 10, WidthMm = 20, HeightMm = 10, ImageBase64 = HalfBlackPng(), Rotation = rotation };
        var imageLayout = LabelLayout.Measure(image, "", dpi);
        Assert.Null(imageLayout.Error);
        Assert.Equal(Expected(50, 10, 20, 10, rotation, dpi), imageLayout.Bounds);
        using var imageBitmap = Render(dpi, image);
        var imageDark = DarkBounds(imageBitmap);
        Assert.True(imageDark.X >= imageLayout.Bounds.X && imageDark.Right <= imageLayout.Bounds.Right);
        Assert.True(imageDark.Y >= imageLayout.Bounds.Y && imageDark.Bottom <= imageLayout.Bounds.Bottom);
    }

    [Theory]
    [MemberData(nameof(RotationsAndDpi))]
    public void Text_liegt_bei_allen_Drehungen_im_Rechteck(Rotation rotation, int dpi)
    {
        foreach (var font in Enum.GetValues<TextFont>())
        {
            var text = new TextItem { X = 10, Y = 10, Content = "Plakette Hg", FontHeightMm = 5, Font = font, Rotation = rotation };
            var layout = LabelLayout.Measure(text, text.Content, dpi);
            Assert.Null(layout.Error);
            var unrotated = LabelLayout.Measure(new TextItem { Content = text.Content, FontHeightMm = 5, Font = font }, text.Content, dpi).Bounds;
            Assert.Equal(Expected(10, 10, Units.ToMm(unrotated.Width, dpi), Units.ToMm(unrotated.Height, dpi), rotation, dpi), layout.Bounds);
            Assert.Equal((unrotated.Width, unrotated.Height), LabelLayout.UnrotatedSize(layout, rotation));

            using var bitmap = Render(dpi, text);
            var dark = DarkBounds(bitmap);
            Assert.False(dark.IsEmpty);
            Assert.True(dark.X >= layout.Bounds.X && dark.Right <= layout.Bounds.Right, $"{font} {rotation}: {dark} in {layout.Bounds}");
            Assert.True(dark.Y >= layout.Bounds.Y && dark.Bottom <= layout.Bounds.Bottom, $"{font} {rotation}: {dark} in {layout.Bounds}");
        }
    }

    public static TheoryData<TextFont, int, bool> FontsDpiAndItalic()
    {
        var data = new TheoryData<TextFont, int, bool>();
        foreach (var font in Enum.GetValues<TextFont>())
            foreach (var dpi in new[] { 203, 300, 600 })
            {
                data.Add(font, dpi, false);
                if (font == TextFont.Graphic) data.Add(font, dpi, true);
            }
        return data;
    }

    [Theory]
    [MemberData(nameof(FontsDpiAndItalic))]
    public void Akzente_Unterlaengen_und_Schraegschrift_bleiben_im_Rechteck(TextFont font, int dpi, bool italic)
    {
        // Akzente über Großbuchstaben, Unterlängen, „j“ am Anfang und „fl“ (Überhang bei Schrägschrift) am Ende
        foreach (var content in new[] { "ÄÖÜÅ É", "jÅngström gpq fl", "Ģ|ÿ", "fl" })
        {
            var item = new TextItem { X = 10, Y = 10, Content = content, Font = font, FontHeightMm = 8, Italic = italic };
            using (var block = TextBlock.Create(item, content, dpi))
            {
                var ink = block.InkBounds;
                Assert.False(ink.IsEmpty);
                Assert.True(ink.Left >= 0 && ink.Top >= 0 && ink.Right <= block.Width && ink.Bottom <= block.Height,
                    $"{font} {dpi} „{content}“: Tinte {ink} in {block.Width} × {block.Height}");
            }

            var layout = LabelLayout.Measure(item, content, dpi);
            using var bitmap = Render(dpi, item);
            var dark = DarkBounds(bitmap);
            Assert.True(dark.X >= layout.Bounds.X && dark.Right <= layout.Bounds.Right && dark.Y >= layout.Bounds.Y && dark.Bottom <= layout.Bounds.Bottom,
                $"{font} {dpi} „{content}“: {dark} in {layout.Bounds}");
        }
    }

    [Fact]
    public void Schraegschrift_in_der_Box_bleibt_in_der_Box()
    {
        foreach (var align in Enum.GetValues<TextAlign>())
        {
            var item = new TextItem { Content = "Waldfl Waldfl Waldfl Waldfl Waldfl Waldfl", Font = TextFont.Graphic, FontHeightMm = 6, Italic = true, BoxWidthMm = 40, MaxLines = 4, Alignment = align };
            using var block = TextBlock.Create(item, item.Content, 300);
            Assert.True(block.Lines.Count > 1);
            var ink = block.InkBounds;
            Assert.True(ink.Left >= 0 && ink.Right <= block.Width && ink.Top >= 0 && ink.Bottom <= block.Height, $"{align}: {ink} in {block.Width} × {block.Height}");
        }
    }

    [Fact]
    public void Druckerschrift_Zeilenhoehe_bleibt_die_Hoehe()
    {
        // auch mit Akzenten: Zeilenhöhe = Höhe (wie ^A0 am Drucker), Text kleiner statt Rahmen höher
        foreach (var content in new[] { "Hallo", "ÄÖÜÅ" })
        {
            var layout = LabelLayout.Measure(new TextItem { Content = content, FontHeightMm = 8 }, content, 203);
            Assert.Equal(Units.ToDots(8, 203), layout.Bounds.Height);
        }
    }

    [Theory]
    [InlineData(203)]
    [InlineData(300)]
    public void Druckerschrift_mittlere_Zeichenbreite_ist_0_6_mal_Breite(int dpi)
    {
        var ascii = new string(Enumerable.Range(0x20, 0x7F - 0x20).Select(i => (char)i).ToArray());
        foreach (double widthMm in new[] { 2.0, 4.0, 6.0 })
        {
            var text = new TextItem { Content = ascii, FontHeightMm = 4, FontWidthMm = widthMm };
            var layout = LabelLayout.Measure(text, ascii, dpi);
            double expected = 0.6 * Units.ToDots(widthMm, dpi) * ascii.Length;
            // aufgerundet auf ganze Punkte, dazu Rundung der Gleitkommasumme
            Assert.True(layout.Bounds.Width >= expected - 0.5 && layout.Bounds.Width <= expected + 1.5, $"{widthMm} mm: {layout.Bounds.Width} statt {expected}");
            Assert.Equal(Units.ToDots(4, dpi), layout.Bounds.Height);
        }
    }

    [Fact]
    public void Druckerschrift_ohne_Breite_nimmt_die_Hoehe()
    {
        var a = LabelLayout.Measure(new TextItem { Content = "ABC", FontHeightMm = 5 }, "ABC", 203);
        var b = LabelLayout.Measure(new TextItem { Content = "ABC", FontHeightMm = 5, FontWidthMm = 5 }, "ABC", 203);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Textbox_hat_Boxbreite_und_MaxLines_Zeilen()
    {
        var text = new TextItem { Content = "Ein langer Text, der in der Box umbrechen muss, weil er nicht passt.", FontHeightMm = 3, BoxWidthMm = 25, MaxLines = 3 };
        var layout = LabelLayout.Measure(text, text.Content, 203);
        Assert.Equal(Units.ToDots(25, 203), layout.Bounds.Width);
        Assert.Equal(3 * Units.ToDots(3, 203), layout.Bounds.Height);

        using var block = TextBlock.Create(text, text.Content, 203);
        Assert.Equal(3, block.Lines.Count);

        using var bitmap = Render(203, text);
        var dark = DarkBounds(bitmap);
        Assert.True(dark.Right <= layout.Bounds.Right + 1);
        // Zweite und dritte Zeile sind beschrieben
        Assert.True(dark.Bottom > layout.Bounds.Y + 2 * Units.ToDots(3, 203));
    }

    [Fact]
    public void Zeilenumbruch_in_der_Box_und_einzeilig_ohne_Box()
    {
        using var boxed = TextBlock.Create(new TextItem { BoxWidthMm = 80, MaxLines = 5 }, "eins\nzwei\r\ndrei", 203);
        Assert.Equal(["eins", "zwei", "drei"], boxed.Lines);
        using var single = TextBlock.Create(new TextItem(), "eins\nzwei", 203);
        Assert.Equal(["eins zwei"], single.Lines);
        using var longWord = TextBlock.Create(new TextItem { BoxWidthMm = 10, MaxLines = 9 }, "Donaudampfschifffahrtsgesellschaft", 203);
        Assert.True(longWord.Lines.Count > 1);
        Assert.Equal("Donaudampfschifffahrtsgesellschaft", string.Concat(longWord.Lines));
    }

    [Theory]
    [InlineData(TextAlign.Left)]
    [InlineData(TextAlign.Center)]
    [InlineData(TextAlign.Right)]
    [InlineData(TextAlign.Justify)]
    public void Ausrichtung_in_der_Box(TextAlign align)
    {
        var text = new TextItem { Content = "Kurz und\nkurz", FontHeightMm = 4, BoxWidthMm = 60, MaxLines = 2, Alignment = align };
        var layout = LabelLayout.Measure(text, text.Content, 203);
        using var bitmap = Render(203, text);
        var dark = DarkBounds(bitmap);
        int left = dark.X - layout.Bounds.X, right = layout.Bounds.Right - dark.Right;
        switch (align)
        {
            case TextAlign.Left:
            case TextAlign.Justify: // letzte Zeile eines Absatzes bleibt linksbündig
                Assert.True(left < 5 && right > 100, $"{left}/{right}");
                break;
            case TextAlign.Center:
                Assert.InRange(left - right, -6, 6);
                break;
            case TextAlign.Right:
                Assert.True(right < 5 && left > 100, $"{left}/{right}");
                break;
        }
    }

    [Fact]
    public void Blocksatz_fuellt_die_Zeile()
    {
        var text = new TextItem { Content = "aa bb cc dd ee ff gg hh ii jj kk ll mm nn", FontHeightMm = 4, BoxWidthMm = 30, MaxLines = 2, Alignment = TextAlign.Justify };
        var layout = LabelLayout.Measure(text, text.Content, 203);
        using var bitmap = Render(203, text);
        // erste Zeile (nicht die letzte des Absatzes) reicht bis an den rechten Rand
        int lineBottom = layout.Bounds.Y + Units.ToDots(4, 203);
        int maxX = 0;
        for (int y = layout.Bounds.Y; y < lineBottom; y++)
            for (int x = layout.Bounds.X; x < bitmap.Width; x++)
                if (IsDark(bitmap, x, y)) maxX = Math.Max(maxX, x);
        Assert.True(layout.Bounds.Right - maxX <= 3, $"{maxX} vs {layout.Bounds.Right}");
    }

    [Theory]
    [InlineData(HumanReadablePosition.Below)]
    [InlineData(HumanReadablePosition.Above)]
    [InlineData(HumanReadablePosition.None)]
    public void Strichcode_Groesse_aus_Modulen_Balkenhoehe_und_Klarschrift(HumanReadablePosition position)
    {
        var item = new BarcodeItem { Symbology = Symbology.Code128, Content = "12345678", ModuleWidthDots = 3, HeightMm = 10, HumanReadable = position };
        var encoded = BarcodeEncoder.Encode(item.Symbology, item.Content, BarcodeOptions.FromItem(item));
        var layout = LabelLayout.Measure(item, item.Content, 203);
        Assert.Equal(encoded.Columns * 3, layout.Bounds.Width);
        int text = position == HumanReadablePosition.None ? 0 : 27; // max(3 × 9, 18)
        Assert.Equal(Units.ToDots(10, 203) + text, layout.Bounds.Height);

        using var bitmap = Render(203, item);
        // Balken oben (Klarschrift unten/keine) bzw. unten (Klarschrift oben)
        int barRow = position == HumanReadablePosition.Above ? layout.Bounds.Bottom - 1 : layout.Bounds.Y;
        Assert.True(IsDark(bitmap, layout.Bounds.X, barRow));
        Assert.Equal(layout.Bounds.X, DarkBounds(bitmap).X);
    }

    [Fact]
    public void Klarschrift_ist_mindestens_18_Punkte_hoch()
    {
        var item = new BarcodeItem { Symbology = Symbology.Code128, Content = "1", ModuleWidthDots = 1, HeightMm = 5 };
        Assert.Equal(Units.ToDots(5, 203) + 18, LabelLayout.Measure(item, "1", 203).Bounds.Height);
    }

    [Theory]
    [InlineData(Rotation.R0)]
    [InlineData(Rotation.R90)]
    [InlineData(Rotation.R180)]
    [InlineData(Rotation.R270)]
    public void Zweidimensionaler_Code_hat_quadratische_Module(Rotation rotation)
    {
        var item = new BarcodeItem { Symbology = Symbology.QrCode, Content = "Hallo", ModuleWidthDots = 4, X = 3, Y = 4, Rotation = rotation };
        var encoded = BarcodeEncoder.Encode(Symbology.QrCode, "Hallo", BarcodeOptions.FromItem(item));
        var layout = LabelLayout.Measure(item, "Hallo", 203);
        Assert.Equal(new DotRect(Units.ToDots(3, 203), Units.ToDots(4, 203), encoded.Columns * 4, encoded.Rows * 4), layout.Bounds);
        using var bitmap = Render(203, item);
        Assert.Equal(layout.Bounds, DarkBounds(bitmap));
    }

    [Fact]
    public void Ungueltiger_Barcode_hat_Fehler_und_Platzhalterflaeche()
    {
        var item = new BarcodeItem { Symbology = Symbology.Ean13, Content = "123" };
        var layout = LabelLayout.Measure(item, item.Content, 203);
        Assert.NotNull(layout.Error);
        Assert.StartsWith("EAN-13 braucht 12 Ziffern", layout.Error, StringComparison.Ordinal);
        Assert.False(layout.Bounds.IsEmpty);
    }

    [Fact]
    public void Rechteck_gefuellt_und_Strichstaerke_groesser_als_Kante()
    {
        var filled = LabelLayout.Measure(new RectangleItem { WidthMm = 10, HeightMm = 5, Filled = true }, "", 203);
        Assert.Equal(new DotRect(0, 0, Units.ToDots(10, 203), Units.ToDots(5, 203)), filled.Bounds);
        // ^GB: Breite/Höhe mindestens die Strichstärke
        var thick = LabelLayout.Measure(new RectangleItem { WidthMm = 1, HeightMm = 10, ThicknessMm = 3 }, "", 203);
        Assert.Equal(Units.ToDots(3, 203), thick.Bounds.Width);
    }

    [Fact]
    public void Bild_ohne_oder_mit_kaputten_Daten_ist_ein_Fehler()
    {
        var missing = LabelLayout.Measure(new ImageItem(), "", 203);
        Assert.Equal("Das Bild hat keine Daten.", missing.Error);
        var broken = LabelLayout.Measure(new ImageItem { ImageBase64 = "kein base64!" }, "", 203);
        Assert.Equal("Die Bilddaten sind beschädigt oder unvollständig.", broken.Error);
        var notAnImage = LabelLayout.Measure(new ImageItem { ImageBase64 = Convert.ToBase64String("Hallo"u8.ToArray()) }, "", 203);
        Assert.NotNull(notAnImage.Error);
        Assert.Equal(new DotRect(0, 0, Units.ToDots(30, 203), Units.ToDots(30, 203)), missing.Bounds);
    }

    /// <summary>Anteil dunkler Pixel im Rechteck (x, y, Breite, Höhe) des Bildes.</summary>
    private static double DarkShare(SkiaSharp.SKBitmap bitmap, int x, int y, int width, int height)
    {
        int dark = 0;
        for (int py = y; py < y + height; py++)
            for (int px = x; px < x + width; px++)
                if (IsDark(bitmap, px, py)) dark++;
        return dark / (double)(width * height);
    }

    [Theory]
    [InlineData(Rotation.R0, "links")]
    [InlineData(Rotation.R90, "oben")]
    [InlineData(Rotation.R180, "rechts")]
    [InlineData(Rotation.R270, "unten")]
    public void Drehung_geht_im_Uhrzeigersinn(Rotation rotation, string blackSide)
    {
        // Bild links schwarz, rechts weiß: im Uhrzeigersinn gedreht wandert die schwarze Hälfte nach oben, rechts, unten
        var image = new ImageItem { X = 10, Y = 5, WidthMm = 30, HeightMm = 16, ImageBase64 = HalfBlackPng(), Dither = false, Rotation = rotation };
        var b = LabelLayout.Measure(image, "", 203).Bounds;
        using var label = Render(203, image);
        using var item = LabelRenderer.RenderItem(image, "", 203);
        foreach (var (bitmap, x, y) in new[] { (label, b.X, b.Y), (item, 0, 0) })
        {
            int w = b.Width, h = b.Height;
            var halves = new Dictionary<string, double>
            {
                ["links"] = DarkShare(bitmap, x, y, w / 2, h),
                ["rechts"] = DarkShare(bitmap, x + w - w / 2, y, w / 2, h),
                ["oben"] = DarkShare(bitmap, x, y, w, h / 2),
                ["unten"] = DarkShare(bitmap, x, y + h - h / 2, w, h / 2),
            };
            Assert.True(halves[blackSide] > 0.99, $"{rotation}: {blackSide} {halves[blackSide]}");
            string opposite = blackSide switch { "links" => "rechts", "rechts" => "links", "oben" => "unten", _ => "oben" };
            Assert.True(halves[opposite] < 0.01, $"{rotation}: {opposite} {halves[opposite]}");
        }

        // Strichcode mit Klarschrift unten: Striche oben → R90 rechts, R180 unten, R270 links
        var code = new BarcodeItem { Symbology = Symbology.Code128, Content = "12345678", ModuleWidthDots = 3, HeightMm = 10, X = 50, Y = 3, Rotation = rotation };
        var cb = LabelLayout.Measure(code, "12345678", 203).Bounds;
        using var codeLabel = Render(203, code);
        using var codeItem = LabelRenderer.RenderItem(code, "12345678", 203);
        foreach (var (bitmap, x, y) in new[] { (codeLabel, cb.X, cb.Y), (codeItem, 0, 0) })
        {
            int w = cb.Width, h = cb.Height, edge = Units.ToDots(3, 203);
            bool vertical = rotation is Rotation.R90 or Rotation.R270;
            double start = vertical ? DarkShare(bitmap, x, y, edge, h) : DarkShare(bitmap, x, y, w, edge);
            double end = vertical ? DarkShare(bitmap, x + w - edge, y, edge, h) : DarkShare(bitmap, x, y + h - edge, w, edge);
            // Die Striche liegen dort, wohin die Oberkante des ungedrehten Codes gedreht wird
            bool barsAtStart = rotation is Rotation.R0 or Rotation.R270;
            double bars = barsAtStart ? start : end, text = barsAtStart ? end : start;
            Assert.True(bars > 0.35 && bars > 2 * text, $"{rotation}: Striche {bars:F2}, Klarschrift {text:F2}");
        }
    }

    [Fact]
    public void Ungueltige_Argumente()
    {
        Assert.Throws<ArgumentNullException>(() => LabelLayout.Measure(null!, "", 203));
        Assert.Throws<ArgumentOutOfRangeException>(() => LabelLayout.Measure(new LineItem(), "", 0));
    }
}
