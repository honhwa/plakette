// SPDX-License-Identifier: MIT
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Tests.Rendering;

/// <summary>1-Bit-Bilder für ZPL ^GFA: 1 = schwarz, höchstwertiges Bit links, Zeilen auf Bytes aufgefüllt.</summary>
public sealed class MonochromeImageTests
{
    private static SKBitmap Filled(int width, int height, SKColor color)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(color);
        return bitmap;
    }

    [Fact]
    public void Bitreihenfolge_und_Zeilenauffuellung()
    {
        using var bitmap = Filled(10, 2, SKColors.White);
        bitmap.SetPixel(0, 0, SKColors.Black);
        bitmap.SetPixel(7, 0, SKColors.Black);
        bitmap.SetPixel(8, 0, SKColors.Black);
        bitmap.SetPixel(9, 1, SKColors.Black);
        var (bytes, widthBytes, height) = MonochromeImage.FromBitmap(bitmap, 128, false);
        Assert.Equal(2, widthBytes);
        Assert.Equal(2, height);
        Assert.Equal(new byte[] { 0x81, 0x80, 0x00, 0x40 }, bytes);
    }

    [Fact]
    public void Ganz_schwarz_laesst_die_Auffuellbits_frei()
    {
        using var bitmap = Filled(12, 3, SKColors.Black);
        var (bytes, widthBytes, _) = MonochromeImage.FromBitmap(bitmap, 128, false);
        Assert.Equal(2, widthBytes);
        Assert.Equal(new byte[] { 0xFF, 0xF0, 0xFF, 0xF0, 0xFF, 0xF0 }, bytes);
        var (dithered, _, _) = MonochromeImage.FromBitmap(bitmap, 128, true);
        Assert.Equal(bytes, dithered);
    }

    [Theory]
    [InlineData(100, 100, false)]  // gleich der Schwelle → weiß
    [InlineData(101, 100, false)]  // heller als die Schwelle → weiß
    [InlineData(99, 100, true)]    // dunkler als die Schwelle → schwarz
    [InlineData(255, 254, false)]
    [InlineData(255, 255, false)]  // reines Weiß bleibt auch bei 255 weiß
    [InlineData(254, 255, true)]
    [InlineData(0, 0, false)]      // Schwelle 0: alles weiß
    [InlineData(0, 1, true)]
    public void Schwelle(byte gray, int threshold, bool black)
    {
        using var bitmap = Filled(1, 1, new SKColor(gray, gray, gray));
        var (bytes, _, _) = MonochromeImage.FromBitmap(bitmap, threshold, false);
        Assert.Equal(black ? 0x80 : 0x00, bytes[0]);
    }

    [Fact]
    public void Weiss_bleibt_bei_Schwelle_255_weiss_auch_gerastert()
    {
        using var bitmap = Filled(16, 16, SKColors.White);
        Assert.All(MonochromeImage.FromBitmap(bitmap, 255, false).Bytes, x => Assert.Equal(0, x));
        Assert.All(MonochromeImage.FromBitmap(bitmap, 255, true).Bytes, x => Assert.Equal(0, x));
        using var black = Filled(16, 16, SKColors.Black);
        Assert.All(MonochromeImage.FromBitmap(black, 0, false).Bytes, x => Assert.Equal(0, x));
    }

    [Fact]
    public void Gerastert_Schwelle_0_ist_alles_weiss()
    {
        using var gray = Filled(64, 64, new SKColor(100, 100, 100));
        Assert.All(MonochromeImage.FromBitmap(gray, 0, true).Bytes, x => Assert.Equal(0, x));
        using var black = Filled(16, 16, SKColors.Black);
        Assert.All(MonochromeImage.FromBitmap(black, 0, true).Bytes, x => Assert.Equal(0, x));
        // Schwelle 1: reines Schwarz wird schwarz, auch gerastert
        Assert.All(MonochromeImage.FromBitmap(black, 1, true).Bytes, x => Assert.Equal(0xFF, x));
    }

    [Fact]
    public void Gerastert_bleibt_reines_Weiss_neben_Grau_weiss()
    {
        // Links Grau, rechts reines Weiß: Der Fehler des Graus wandert nicht ins Weiß, auch nicht bei Schwelle 255
        using var bitmap = Filled(32, 32, SKColors.White);
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 16; x++)
                bitmap.SetPixel(x, y, new SKColor(200, 200, 200));
        foreach (int threshold in new[] { 128, 255 })
        {
            var (bytes, widthBytes, _) = MonochromeImage.FromBitmap(bitmap, threshold, true);
            int grayBlack = 0;
            for (int y = 0; y < 32; y++)
            {
                Assert.Equal(0, bytes[y * widthBytes + 2]);
                Assert.Equal(0, bytes[y * widthBytes + 3]);
                grayBlack += System.Numerics.BitOperations.PopCount(bytes[y * widthBytes]) + System.Numerics.BitOperations.PopCount(bytes[y * widthBytes + 1]);
            }
            // Das Grau (200/255) wird weiter gerastert: etwa 22 % schwarz, die Schwelle verschiebt das nur wenig
            Assert.InRange(grayBlack, 16 * 32 * 15 / 100, 16 * 32 * 30 / 100);
        }
    }

    [Fact]
    public void Transparent_ist_weiss()
    {
        using var bitmap = Filled(8, 1, SKColors.Transparent);
        Assert.Equal(new byte[] { 0 }, MonochromeImage.FromBitmap(bitmap, 128, false).Bytes);
        Assert.Equal(new byte[] { 0 }, MonochromeImage.FromBitmap(bitmap, 128, true).Bytes);
    }

    [Fact]
    public void Rastern_ist_deterministisch_und_trifft_den_Grauwert()
    {
        using var bitmap = Filled(64, 64, new SKColor(192, 192, 192));
        var a = MonochromeImage.FromBitmap(bitmap, 128, true);
        var b = MonochromeImage.FromBitmap(bitmap, 128, true);
        Assert.Equal(a.Bytes, b.Bytes);
        int black = a.Bytes.Sum(x => System.Numerics.BitOperations.PopCount(x));
        // 192/255 hell → etwa 25 % schwarz
        Assert.InRange(black, 64 * 64 * 20 / 100, 64 * 64 * 30 / 100);
        // ohne Rastern ist alles weiß
        Assert.All(MonochromeImage.FromBitmap(bitmap, 128, false).Bytes, x => Assert.Equal(0, x));
    }

    [Fact]
    public void Rastern_ergibt_bekanntes_Muster()
    {
        // 50 % Grau (Helligkeit 128 bei Schwelle 127): erste Zeile weiß-schwarz im Wechsel
        using var bitmap = Filled(8, 2, new SKColor(128, 128, 128));
        var (bytes, _, _) = MonochromeImage.FromBitmap(bitmap, 127, true);
        Assert.Equal(0x55, bytes[0]);
        Assert.InRange(System.Numerics.BitOperations.PopCount(bytes[1]), 3, 5);
    }

    [Fact]
    public void Leeres_Bild()
    {
        using var bitmap = new SKBitmap(0, 0);
        var (bytes, widthBytes, height) = MonochromeImage.FromBitmap(bitmap, 128, true);
        Assert.Empty(bytes);
        Assert.Equal(0, widthBytes);
        Assert.Equal(0, height);
        Assert.Throws<ArgumentNullException>(() => MonochromeImage.FromBitmap(null!, 128, false));
    }
}
