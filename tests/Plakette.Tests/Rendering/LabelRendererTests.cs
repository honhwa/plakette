// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using SkiaSharp;
using static Plakette.Tests.Rendering.RenderTestSupport;

namespace Plakette.Tests.Rendering;

/// <summary>Renderer (Spezifikation §6.4): Größe, Reihenfolge, Invertieren, 1-Bit, Fehler, Bilder, Schriften.</summary>
public sealed class LabelRendererTests
{
    [Theory]
    [InlineData(203)]
    [InlineData(300)]
    [InlineData(600)]
    public void Leeres_Etikett_ist_weiss_und_ein_Pixel_je_Punkt(int dpi)
    {
        using var bitmap = Render(dpi);
        Assert.Equal(Units.ToDots(100, dpi), bitmap.Width);
        Assert.Equal(Units.ToDots(50, dpi), bitmap.Height);
        Assert.Equal(0, DarkCount(bitmap));
        Assert.Equal(SKColors.White, bitmap.GetPixel(0, 0));
    }

    [Fact]
    public void Massstab_vergroessert_das_Bild()
    {
        var line = new LineItem { X = 10, Y = 10, LengthMm = 10, ThicknessMm = 1 };
        using var bitmap = RenderWith(203, new RenderOptions { Scale = 2 }, line);
        Assert.Equal(2 * Units.ToDots(100, 203), bitmap.Width);
        var dark = DarkBounds(bitmap);
        Assert.Equal(new DotRect(2 * Units.ToDots(10, 203), 2 * Units.ToDots(10, 203), 2 * Units.ToDots(10, 203), 2 * Units.ToDots(1, 203)), dark);
        Assert.Throws<ArgumentOutOfRangeException>(() => RenderWith(203, new RenderOptions { Scale = 0 }));
    }

    [Fact]
    public void Invertiert_vertauscht_schwarz_und_weiss_im_Objektbereich()
    {
        var black = new RectangleItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 10, Filled = true };
        var inverted = new RectangleItem { X = 20, Y = 10, WidthMm = 20, HeightMm = 10, Filled = true, Inverted = true };
        using var bitmap = Render(203, black, inverted);
        int y = Units.ToDots(15, 203);
        Assert.True(IsDark(bitmap, Units.ToDots(15, 203), y));    // nur schwarz
        Assert.False(IsDark(bitmap, Units.ToDots(25, 203), y));   // überlappt: weiß
        Assert.True(IsDark(bitmap, Units.ToDots(35, 203), y));    // nur invertiert über weiß: schwarz
        Assert.False(IsDark(bitmap, Units.ToDots(45, 203), y));   // außerhalb
    }

    [Fact]
    public void Invertierter_Text_auf_schwarzer_Flaeche_ist_weiss()
    {
        var area = new RectangleItem { X = 5, Y = 5, WidthMm = 60, HeightMm = 15, Filled = true };
        var text = new TextItem { X = 8, Y = 8, Content = "WEISS", FontHeightMm = 8, Inverted = true };
        using var withText = Render(203, area, text);
        using var without = Render(203, area);
        Assert.True(DarkCount(withText) < DarkCount(without) - 200);
        var bounds = LabelLayout.Measure(text, text.Content, 203).Bounds;
        Assert.True(IsDark(withText, bounds.X - 2, bounds.Y - 2));
    }

    [Fact]
    public void Viele_invertierte_Objekte_auf_grossem_Etikett_bleiben_schnell()
    {
        // Je invertiertem Objekt eine Ebene nur in Objektgröße: 200 Objekte auf 200 × 300 mm bei 300 dpi (8,4 Mio.
        // Punkte). Mit Ebenen über die ganze Fläche dauerte das mehrere Sekunden.
        var doc = new LabelDocument { Setup = { Dpi = 300, WidthMm = 200, HeightMm = 300 } };
        for (int i = 0; i < 200; i++)
            doc.Items.Add(new RectangleItem { X = 5 + i % 10 * 19, Y = 5 + i / 10 * 14, WidthMm = 10, HeightMm = 10, Filled = true, Inverted = true });
        doc.Items.Add(new RectangleItem { X = 0, Y = 0, WidthMm = 200, HeightMm = 3, Filled = true });

        var best = TimeSpan.MaxValue;
        for (int run = 0; run < 2; run++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var bitmap = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions());
            watch.Stop();
            if (watch.Elapsed < best) best = watch.Elapsed;

            // Ergebnis stimmt weiter: invertiert über weiß → schwarz, daneben weiß
            Assert.True(IsDark(bitmap, Units.ToDots(10, 300), Units.ToDots(10, 300)));
            Assert.False(IsDark(bitmap, Units.ToDots(20, 300), Units.ToDots(10, 300)));
            Assert.True(IsDark(bitmap, Units.ToDots(181, 300), Units.ToDots(276, 300)));
        }
        Assert.True(best < TimeSpan.FromSeconds(2.5), $"{best.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void Invertierte_Ebene_wirkt_nur_im_Objektbereich()
    {
        // Gedreht und über schwarzer Fläche: Außerhalb des umschließenden Rechtecks bleibt alles, wie es war
        var area = new RectangleItem { X = 0, Y = 0, WidthMm = 100, HeightMm = 50, Filled = true };
        foreach (var rotation in Enum.GetValues<Rotation>())
        {
            var text = new TextItem { X = 20, Y = 10, Content = "Invers", FontHeightMm = 8, Inverted = true, Rotation = rotation };
            var bounds = LabelLayout.Measure(text, text.Content, 203).Bounds;
            using var bitmap = Render(203, area, text);
            for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                    if (x < bounds.X || x >= bounds.Right || y < bounds.Y || y >= bounds.Bottom)
                        Assert.True(IsDark(bitmap, x, y), $"{rotation}: ({x}, {y})");
            Assert.True(DarkCount(bitmap) < bitmap.Width * bitmap.Height - 100, rotation.ToString());
        }
    }

    [Fact]
    public void Objekte_in_Listenreihenfolge()
    {
        var white = new RectangleItem { X = 10, Y = 10, WidthMm = 10, HeightMm = 10, Filled = true, Inverted = true };
        var black = new RectangleItem { X = 10, Y = 10, WidthMm = 10, HeightMm = 10, Filled = true };
        using var invertedFirst = Render(203, white, black);
        using var invertedLast = Render(203, black, white);
        int p = Units.ToDots(15, 203);
        Assert.True(IsDark(invertedFirst, p, p));
        Assert.False(IsDark(invertedLast, p, p));
    }

    [Fact]
    public void Einbit_Ausgabe_kennt_nur_schwarz_und_weiss()
    {
        var text = new TextItem { X = 5, Y = 5, Content = "Kantenglättung", Font = TextFont.Graphic, FontHeightMm = 6 };
        var circle = new EllipseItem { X = 50, Y = 5, WidthMm = 20, HeightMm = 20 };
        using var bitmap = RenderWith(203, new RenderOptions { MonochromeThreshold = 128 }, text, circle);
        var pixels = bitmap.GetPixelSpan();
        for (int i = 0; i < pixels.Length; i += 4)
            Assert.True(pixels[i] is 0 or 255 && pixels[i] == pixels[i + 1] && pixels[i] == pixels[i + 2] && pixels[i + 3] == 255);
        Assert.True(DarkCount(bitmap) > 100);
    }

    [Fact]
    public void Fehler_rot_nur_mit_ShowErrors()
    {
        var bad = new BarcodeItem { X = 5, Y = 5, Symbology = Symbology.Ean13, Content = "nicht gültig" };
        using (var shown = RenderWith(203, new RenderOptions { ShowErrors = true }, bad))
        {
            var layout = LabelLayout.Measure(bad, bad.Content, 203);
            Assert.True(IsReddish(shown.GetPixel(layout.Bounds.X + 1, layout.Bounds.Y + 1)));
            Assert.True(IsReddish(shown.GetPixel(layout.Bounds.X + layout.Bounds.Width / 2, layout.Bounds.Y + layout.Bounds.Height / 2)));
        }
        using var print = Render(203, bad);
        Assert.Equal(0, DarkCount(print));
        Assert.DoesNotContain(Enumerable.Range(0, print.Width), x => IsReddish(print.GetPixel(x, Units.ToDots(6, 203))));
    }

    [Fact]
    public void Platzhalter_mit_unbekanntem_Wert_ist_ein_Fehler()
    {
        var text = new TextItem { X = 5, Y = 5, Content = "Nr. {Fehlt}", FontHeightMm = 5 };
        using var shown = RenderWith(203, new RenderOptions { ShowErrors = true }, text);
        var layout = LabelLayout.Measure(text, text.Content, 203);
        Assert.True(IsReddish(shown.GetPixel(layout.Bounds.X + 1, layout.Bounds.Y + 1)));
        using var print = Render(203, text);
        Assert.Equal(0, DarkCount(print));

        var content = LabelRenderer.ResolveContent(text, new ResolvedLabel(new Dictionary<string, string> { ["fehlt"] = "7" }), out var error);
        Assert.Null(error);
        Assert.Equal("Nr. 7", content);
        LabelRenderer.ResolveContent(text, ResolvedLabel.Empty, out error);
        Assert.False(string.IsNullOrEmpty(error));
        Assert.Equal("", LabelRenderer.ResolveContent(new LineItem(), ResolvedLabel.Empty, out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bild_aus_PNG_wird_skaliert_und_einbittig(bool dither)
    {
        var image = new ImageItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 10, ImageBase64 = HalfBlackPng(), Dither = dither };
        var layout = LabelLayout.Measure(image, "", 203);
        using var bitmap = Render(203, image);
        var b = layout.Bounds;
        // links schwarz, rechts weiß (auch der transparente Teil)
        Assert.True(IsDark(bitmap, b.X + b.Width / 4, b.Y + b.Height / 2));
        Assert.False(IsDark(bitmap, b.X + 3 * b.Width / 4, b.Y + b.Height / 4));
        Assert.False(IsDark(bitmap, b.X + 3 * b.Width / 4, b.Y + 3 * b.Height / 4));
        Assert.Equal(b.X, DarkBounds(bitmap).X);
        // reine Schwarz-Weiß-Pixel (1-Bit wie gedruckt)
        for (int x = b.X; x < b.Right; x++)
        {
            var c = bitmap.GetPixel(x, b.Y + b.Height / 2);
            Assert.True(c.Red is 0 or 255);
        }
    }

    [Fact]
    public void Graues_Bild_wird_gerastert_oder_geschwellt()
    {
        string gray;
        using (var source = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul)))
        {
            source.Erase(new SKColor(100, 100, 100));
            using var png = SKImage.FromBitmap(source).Encode(SKEncodedImageFormat.Png, 100);
            gray = Convert.ToBase64String(png.ToArray());
        }
        var dithered = new ImageItem { WidthMm = 20, HeightMm = 20, ImageBase64 = gray, Dither = true };
        var threshold = new ImageItem { WidthMm = 20, HeightMm = 20, ImageBase64 = gray, Dither = false, Threshold = 128 };
        var light = new ImageItem { WidthMm = 20, HeightMm = 20, ImageBase64 = gray, Dither = false, Threshold = 99 };
        int area = Units.ToDots(20, 203) * Units.ToDots(20, 203);
        using (var a = Render(203, dithered))
            Assert.InRange(DarkCount(a), area * 50 / 100, area * 70 / 100); // 100/255 hell → etwa 61 % schwarz
        using (var b = Render(203, threshold))
            Assert.Equal(area, DarkCount(b));
        using (var c = Render(203, light))
            Assert.Equal(0, DarkCount(c));
    }

    [Fact]
    public void Einzelnes_Objekt_als_Bild_fuer_ZPL()
    {
        var line = new LineItem { X = 10, Y = 20, LengthMm = 15, ThicknessMm = 1, Rotation = Rotation.R90, Inverted = true };
        var layout = LabelLayout.Measure(line, "", 203);
        using var bitmap = LabelRenderer.RenderItem(line, "", 203);
        Assert.Equal(layout.Bounds.Width, bitmap.Width);
        Assert.Equal(layout.Bounds.Height, bitmap.Height);
        Assert.Equal(bitmap.Width * bitmap.Height, DarkCount(bitmap)); // schwarz, nicht invertiert

        var text = new TextItem { X = 3, Y = 3, Content = "Grafik", Font = TextFont.Graphic, Rotation = Rotation.R270 };
        using var textBitmap = LabelRenderer.RenderItem(text, "Grafik", 300);
        var textLayout = LabelLayout.Measure(text, "Grafik", 300);
        Assert.Equal((textLayout.Bounds.Width, textLayout.Bounds.Height), (textBitmap.Width, textBitmap.Height));
        Assert.True(DarkCount(textBitmap) > 50);

        var ex = Assert.Throws<InvalidOperationException>(() => LabelRenderer.RenderItem(new ImageItem(), "", 203));
        Assert.Equal("Das Bild hat keine Daten.", ex.Message);
    }

    [Fact]
    public void Grafikschrift_braucht_keine_Systemschrift()
    {
        // Inter ist eingebettet; eine unbekannte Familie fällt auf Inter zurück
        var inter = new TextItem { X = 5, Y = 5, Content = "Inter Grafik", Font = TextFont.Graphic, FontHeightMm = 6 };
        var unknown = new TextItem { X = 5, Y = 5, Content = "Inter Grafik", Font = TextFont.Graphic, FontHeightMm = 6, FontFamily = "Gibt Es Nicht 4711" };
        using var a = Render(203, inter);
        using var b = Render(203, unknown);
        Assert.True(DarkCount(a) > 200);
        Assert.Equal(a.Bytes, b.Bytes);

        var bold = new TextItem { X = 5, Y = 5, Content = "Inter Grafik", Font = TextFont.Graphic, FontHeightMm = 6, Bold = true };
        using var c = Render(203, bold);
        Assert.True(DarkCount(c) > DarkCount(a));
        var italic = new TextItem { X = 5, Y = 5, Content = "Inter Grafik", Font = TextFont.Graphic, FontHeightMm = 6, Italic = true };
        using var d = Render(203, italic);
        Assert.NotEqual(a.Bytes, d.Bytes);
    }

    [Fact]
    public void Rendern_ist_deterministisch()
    {
        LabelItem[] items =
        [
            new TextItem { X = 2, Y = 2, Content = "Druckerschrift 123" },
            new TextItem { X = 2, Y = 10, Content = "Grafikschrift", Font = TextFont.Graphic, Rotation = Rotation.R180 },
            new BarcodeItem { X = 2, Y = 20, Content = "ABC-123", Symbology = Symbology.Code39 },
            new EllipseItem { X = 60, Y = 2, Rotation = Rotation.R90, WidthMm = 30, HeightMm = 10 },
            new RectangleItem { X = 60, Y = 30, Rounding = 4, WidthMm = 30, HeightMm = 15, ThicknessMm = 2 },
        ];
        using var a = Render(300, items);
        using var b = Render(300, items);
        Assert.Equal(a.Bytes, b.Bytes);
    }

    [Fact]
    public void Groesstes_zulaessiges_Etikett_passt_in_die_Grenze()
    {
        // §4.1: bis 400 × 1000 mm bei 600 dpi – bei Maßstab 1 nie abgelehnt
        long largest = (long)Units.ToDots(400, 600) * Units.ToDots(1000, 600);
        Assert.True(largest <= LabelRenderer.MaxPixels, $"{largest} > {LabelRenderer.MaxPixels}");
    }

    [Fact]
    public void Zu_grosses_Bild_wird_abgelehnt()
    {
        // Maßstab 2 auf dem größten Etikett: abgelehnt, bevor Speicher angelegt wird
        var doc = new LabelDocument { Setup = { WidthMm = 400, HeightMm = 1000, Dpi = 600 } };
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { Scale = 2 }));
        Assert.Contains("zu groß", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Riesiges_Bildobjekt_ist_ein_Fehler_statt_einer_Ausnahme()
    {
        // 1000 × 1000 mm bei 600 dpi = 23622² Punkte – mehr als MaxPixels
        var image = new ImageItem { WidthMm = 1000, HeightMm = 1000, ImageBase64 = HalfBlackPng() };
        var layout = LabelLayout.Measure(image, "", 600);
        Assert.NotNull(layout.Error);
        Assert.Contains("zu groß", layout.Error, StringComparison.Ordinal);
        using var bitmap = RenderWith(600, new RenderOptions { ShowErrors = true }, image);
        Assert.Contains(Enumerable.Range(0, 50), i => IsReddish(bitmap.GetPixel(i * 10, i * 10)));
        Assert.Throws<InvalidOperationException>(() => LabelRenderer.RenderItem(image, "", 600));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Grosses_Bild_rastert_nur_den_sichtbaren_Teil(bool dither)
    {
        // 1000 × 1000 mm bei 203 dpi (64 Mio. Punkte) auf einem Etikett 100 × 50 mm: schnell und ohne großen Speicher
        var image = new ImageItem { WidthMm = 1000, HeightMm = 1000, ImageBase64 = GradientPng(), Dither = dither, Threshold = 250 };
        Assert.Null(LabelLayout.Measure(image, "", 203).Error);
        long before = GC.GetAllocatedBytesForCurrentThread();
        using var bitmap = Render(203, image);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 32L * 1024 * 1024, $"{allocated} Bytes");
        Assert.True(DarkCount(bitmap) > 0);
    }

    public static TheoryData<Rotation, bool> RotationsAndDither()
    {
        var data = new TheoryData<Rotation, bool>();
        foreach (var rotation in Enum.GetValues<Rotation>())
        {
            data.Add(rotation, true);
            data.Add(rotation, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(RotationsAndDither))]
    public void Teilweise_sichtbares_Bild_gleicht_dem_ganzen_Objekt(Rotation rotation, bool dither)
    {
        // Ragt das Bild über den Rand, muss der sichtbare Teil genau dem ganzen Objekt (RenderItem, ^GFA) gleichen –
        // auch beim Rastern, dessen Fehler über das ganze Bild wandert
        foreach (var (x, y) in new[] { (-20.0, -10.0), (70.0, 30.0), (-5.0, 25.0) })
        {
            var image = new ImageItem { X = x, Y = y, WidthMm = 60, HeightMm = 40, ImageBase64 = GradientPng(), Dither = dither, Rotation = rotation };
            var bounds = LabelLayout.Measure(image, "", 203).Bounds;
            using var label = Render(203, image);
            using var whole = LabelRenderer.RenderItem(image, "", 203);
            int compared = 0;
            for (int py = Math.Max(0, bounds.Y); py < Math.Min(label.Height, bounds.Bottom); py++)
                for (int px = Math.Max(0, bounds.X); px < Math.Min(label.Width, bounds.Right); px++)
                {
                    Assert.True(IsDark(label, px, py) == IsDark(whole, px - bounds.X, py - bounds.Y), $"{rotation} ({x}, {y}): Punkt {px}, {py}");
                    compared++;
                }
            Assert.True(compared > 1000);
        }
    }

    [Fact]
    public void Gerundetes_Rechteck_hat_freie_Ecken()
    {
        var rect = new RectangleItem { X = 10, Y = 10, WidthMm = 20, HeightMm = 20, Filled = true, Rounding = 8 };
        var b = LabelLayout.Measure(rect, "", 203).Bounds;
        using var bitmap = Render(203, rect);
        Assert.False(IsDark(bitmap, b.X, b.Y));
        Assert.True(IsDark(bitmap, b.X + b.Width / 2, b.Y + 1));
        Assert.True(IsDark(bitmap, b.X + b.Width / 2, b.Y + b.Height / 2));
    }
}
