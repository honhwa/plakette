// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using SkiaSharp;

namespace Plakette.Tests.Objects;

/// <summary>Kurzschreibweisen für die Tests der Objekte (B4): Dokument, Anordnung, Bild, ZPL, Pixel.</summary>
internal static class ObjectTestSupport
{
    public const int Dpi = 203;

    public static int Dots(double mm) => Units.ToDots(mm, Dpi);

    public static LabelDocument Doc(params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = Dpi, WidthMm = 100, HeightMm = 60 } };
        doc.Items.AddRange(items);
        return doc;
    }

    public static List<PlacedItem> Arrange(LabelDocument document, RenderTarget target = RenderTarget.Print, ResolvedLabel? data = null)
    {
        using var arrangement = LabelArrangement.Arrange(document, data ?? ResolvedLabel.Empty, target);
        return [.. arrangement.Items];
    }

    /// <summary>Das Etikett als Bild (1 Pixel je Punkt).</summary>
    public static SKBitmap Render(LabelDocument document, ResolvedLabel? data = null) =>
        LabelRenderer.Render(document, data ?? ResolvedLabel.Empty, new RenderOptions());

    public static string ToZpl(LabelDocument document, ResolvedLabel? data = null) => ZplWriter.Write(document, data ?? ResolvedLabel.Empty, 1);

    public static bool Black(SKBitmap bitmap, int x, int y) => bitmap.GetPixel(x, y).Red < 128;

    /// <summary>Anteil schwarzer Pixel im Rechteck (Punkte).</summary>
    public static double Coverage(SKBitmap bitmap, int x, int y, int width, int height)
    {
        int black = 0;
        for (int j = y; j < y + height; j++)
            for (int i = x; i < x + width; i++)
                if (Black(bitmap, i, j)) black++;
        return (double)black / (width * height);
    }

    /// <summary>Die ^GFA-Daten eines Felds müssen genau das Bild des Renderers für dieses Objekt sein (Vorschau = Druck).</summary>
    public static void AssertGraphicIsRendererImage(string zpl, LabelItem item, string content)
    {
        using var drawing = LabelLayout.Prepare(item, content, Dpi);
        var bounds = LabelLayout.BoundsOf(item, drawing, Dpi);
        using var bitmap = LabelRenderer.RenderItem(item, drawing, Dpi);
        var bits = MonochromeImage.FromBitmap(bitmap, 128, false);
        int total = bits.Bytes.Length;
        var lines = zpl.Split('\n');
        int index = Array.IndexOf(lines, $"^FO{bounds.X},{bounds.Y}");
        Assert.True(index >= 0, zpl);
        if (lines[index + 1] == "^FR") index++;
        Assert.Equal($"^GFA,{total},{total},{bits.WidthBytes},{Convert.ToHexString(bits.Bytes)}^FS", lines[index + 1]);
    }
}
