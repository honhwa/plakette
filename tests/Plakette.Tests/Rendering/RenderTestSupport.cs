// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Tests.Rendering;

/// <summary>Hilfen für Rendering-Tests: Etikett mit Objekten rendern, schwarze Pixel finden.</summary>
internal static class RenderTestSupport
{
    /// <summary>Etikett 100 × 50 mm mit den Objekten rendern.</summary>
    public static SKBitmap Render(int dpi, params LabelItem[] items) => RenderWith(dpi, new RenderOptions(), items);

    /// <summary>Etikett 100 × 50 mm mit den Objekten und Einstellungen rendern.</summary>
    public static SKBitmap RenderWith(int dpi, RenderOptions options, params LabelItem[] items) => RenderWith(dpi, options, ResolvedLabel.Empty, items);

    /// <summary>Etikett 100 × 50 mm mit den Objekten, Einstellungen und Werten rendern.</summary>
    public static SKBitmap RenderWith(int dpi, RenderOptions options, ResolvedLabel data, params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = 100, HeightMm = 50 } };
        doc.Items.AddRange(items);
        return LabelRenderer.Render(doc, data, options);
    }

    /// <summary>Dunkles Pixel (Helligkeit unter 128)?</summary>
    public static bool IsDark(SKBitmap bitmap, int x, int y)
    {
        var c = bitmap.GetPixel(x, y);
        return (77 * c.Red + 150 * c.Green + 29 * c.Blue) >> 8 < 128;
    }

    /// <summary>Rotes Pixel (Fehlermarkierung)?</summary>
    public static bool IsReddish(SKColor c) => c.Red > c.Green + 40 && c.Red > c.Blue + 40;

    /// <summary>Umschließendes Rechteck aller dunklen Pixel; leer, wenn es keine gibt.</summary>
    public static DotRect DarkBounds(SKBitmap bitmap)
    {
        Assert.Equal(SKColorType.Bgra8888, bitmap.ColorType);
        var pixels = bitmap.GetPixelSpan();
        int rowBytes = bitmap.RowBytes;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
            {
                int i = y * rowBytes + x * 4;
                if ((77 * pixels[i + 2] + 150 * pixels[i + 1] + 29 * pixels[i]) >> 8 >= 128) continue;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        return maxX < 0 ? default : new DotRect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    /// <summary>Anzahl dunkler Pixel.</summary>
    public static int DarkCount(SKBitmap bitmap)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                if (IsDark(bitmap, x, y)) count++;
        return count;
    }

    /// <summary>Ein PNG als Base64 mit Grauverlauf (waagerecht hell → dunkel, senkrecht leicht wellig).</summary>
    public static string GradientPng(int width = 160, int height = 120)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                byte v = (byte)Math.Clamp(255 - x * 255 / width + (int)(30 * Math.Sin(y / 7.0)), 0, 255);
                bitmap.SetPixel(x, y, new SKColor(v, v, v));
            }
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(png.ToArray());
    }

    /// <summary>Ein PNG als Base64: links schwarz, rechts weiß, unten rechts ein transparentes Viertel.</summary>
    public static string HalfBlackPng(int width = 40, int height = 20)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var color = x < width / 2 ? SKColors.Black : (y >= height / 2 ? SKColors.Transparent : SKColors.White);
                bitmap.SetPixel(x, y, color);
            }
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(png.ToArray());
    }
}
