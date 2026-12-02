// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using SkiaSharp;

namespace Plakette.Tests.R1;

/// <summary>
/// Gedrehte Gruppen und Tabellen, Beschnitt (<c>clip</c>) jedes Objekts und formatierter Text von rechts nach links:
/// Vorschau und Druck aus derselben Zeichnung (im ZPL als Grafik).
/// </summary>
public sealed class CompositeTests
{
    private const int Dpi = 203;

    private static int D(double mm) => Units.ToDots(mm, Dpi);

    private static LabelDocument Doc(params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = Dpi, WidthMm = 60, HeightMm = 40 } };
        doc.Items.AddRange(items);
        return doc;
    }

    private static SKBitmap Render(LabelDocument doc) => LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { MonochromeThreshold = 128 });

    private static bool Black(SKBitmap bitmap, double xMm, double yMm) => bitmap.GetPixel(D(xMm), D(yMm)).Red < 128;

    private static GroupItem Group(double angle) => new()
    {
        Id = "g", X = 10, Y = 10, WidthMm = 20, HeightMm = 10, Angle = angle,
        Items = [new RectangleItem { Id = "r", X = 0, Y = 0, WidthMm = 10, HeightMm = 10, FillStyle = FillStyle.Solid }],
    };

    [Fact]
    public void Gedrehte_Gruppe_dreht_Rahmen_und_Kinder_um_ihre_Mitte()
    {
        var doc = Doc(Group(90));
        using var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
        var placed = Assert.Single(arrangement.Items);
        Assert.Null(placed.Error);
        Assert.Equal("g", placed.Item.Id);
        // Rahmen 20 × 10 mm um die Mitte (20, 15) gedreht: 10 × 20 mm von (15, 5)
        Assert.Equal(new DotRect(D(15), D(5), D(10), D(20)), placed.Bounds);
        using var bitmap = Render(doc);
        // Die linke Hälfte (das Rechteck) liegt nach 90° im Uhrzeigersinn oben
        Assert.True(Black(bitmap, 20, 8));
        Assert.False(Black(bitmap, 20, 22));
    }

    [Fact]
    public void Gedrehte_Gruppe_ohne_Drehung_liegt_wie_bisher()
    {
        using var rotated = Render(Doc(Group(0)));
        var plain = Group(0);
        plain.Clip = null;
        using var flat = LabelArrangement.Arrange(Doc(plain), ResolvedLabel.Empty, RenderTarget.Print);
        Assert.Equal("r", Assert.Single(flat.Items).Item.Id);
        Assert.True(Black(rotated, 15, 15));
        Assert.False(Black(rotated, 25, 15));
    }

    [Fact]
    public void Gruppe_mit_freiem_Winkel_wird_gezeichnet_und_als_Grafik_gedruckt()
    {
        var doc = Doc(Group(30));
        using var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
        Assert.Null(Assert.Single(arrangement.Items).Error);
        string zpl = ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
        Assert.Contains("^GFA", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^GB", zpl, StringComparison.Ordinal);
        AssertGraphicMatchesPreview(doc, zpl);
    }

    [Fact]
    public void Kinder_einer_gedrehten_Gruppe_haben_im_Designer_ihr_gedrehtes_Rechteck()
    {
        using var arrangement = LabelArrangement.Arrange(Doc(Group(90)), ResolvedLabel.Empty, RenderTarget.Designer);
        var child = arrangement.Nodes.Single(n => n.Item.Id == "r");
        Assert.Equal(new DotRect(D(15), D(5), D(10), D(10)), child.Bounds);
        Assert.Equal("g", child.Parent!.Id);
    }

    [Fact]
    public void Gedrehte_Tabelle_mit_Zellen_wird_als_Grafik_gedruckt()
    {
        var table = new TableItem
        {
            Id = "tab", X = 5, Y = 5, Angle = 90,
            Columns = [new TableColumn { WidthMm = 20 }, new TableColumn { WidthMm = 15 }],
            Rows = [new TableRow { HeightMm = 8, Cells = [new TableCell { Item = new TextItem { Id = "c1", Content = "A1" } }, new TableCell()] }],
        };
        var doc = Doc(table);
        using var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
        var placed = Assert.Single(arrangement.Items);
        Assert.Null(placed.Error);
        Assert.Equal((D(8), D(35)), (placed.Bounds.Width, placed.Bounds.Height));
        string zpl = ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
        Assert.Contains("^GFA", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^FDA1", zpl, StringComparison.Ordinal);
        AssertGraphicMatchesPreview(doc, zpl);
    }

    [Fact]
    public void Beschnitt_zeichnet_nur_im_Polygon()
    {
        var rect = new RectangleItem
        {
            Id = "c", X = 10, Y = 10, WidthMm = 20, HeightMm = 20, FillStyle = FillStyle.Solid,
            Clip = [new(0, 0), new(20, 0), new(0, 20)],
        };
        var doc = Doc(rect);
        Assert.Null(RenderSupport.Check(rect));
        using var bitmap = Render(doc);
        Assert.True(Black(bitmap, 12, 12));
        Assert.False(Black(bitmap, 28, 28));
        string zpl = ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
        Assert.Contains("^GFA", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^GB", zpl, StringComparison.Ordinal);
        AssertGraphicMatchesPreview(doc, zpl);
        rect.PrintMode = PrintElementMode.AlwaysElement;
        Assert.Throws<ZplException>(() => ZplWriter.Write(doc, ResolvedLabel.Empty, 1));
    }

    [Fact]
    public void Beschnitt_einer_Gruppe_gilt_in_ihren_Koordinaten()
    {
        var group = Group(0);
        group.Items.Add(new RectangleItem { Id = "r2", X = 10, Y = 0, WidthMm = 10, HeightMm = 10, FillStyle = FillStyle.Solid });
        group.Clip = [new(0, 0), new(15, 0), new(15, 10), new(0, 10)];
        var doc = Doc(group);
        using var bitmap = Render(doc);
        Assert.True(Black(bitmap, 12, 15));
        Assert.True(Black(bitmap, 23, 15));
        Assert.False(Black(bitmap, 28, 15));
    }

    [Fact]
    public void Beschnittener_Text_und_Barcode_gehen_als_Grafik()
    {
        var text = new TextItem { Id = "t", X = 5, Y = 5, Content = "HHHHHH", FontHeightMm = 6, FontWidthMm = 6, Clip = [new(0, 0), new(5, 0), new(5, 6), new(0, 6)] };
        var barcode = new BarcodeItem { Id = "b", X = 5, Y = 20, Content = "R1", HeightMm = 8, Clip = [new(0, 0), new(5, 0), new(5, 8), new(0, 8)] };
        var doc = Doc(text, barcode);
        string zpl = ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
        Assert.DoesNotContain("^A0", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^BC", zpl, StringComparison.Ordinal);
        Assert.Equal(2, zpl.Split("^GFA").Length - 1);
    }

    [Fact]
    public void Formatierter_Text_von_rechts_nach_links_wird_geformt_gesetzt()
    {
        RichTextItem Rich(bool rtl) => new()
        {
            Id = "rt", X = 2, Y = 2, WidthMm = 50, HeightMm = 10, RightToLeft = rtl,
            Paragraphs = [new RichTextParagraph { Runs = [new RichTextRun { Text = "abc ", FontHeightMm = 4 }, new RichTextRun { Text = "אבג", FontHeightMm = 4, Bold = true }] }],
        };
        Assert.Null(RenderSupport.Check(Rich(true)));
        using var rtl = Render(Doc(Rich(true)));
        using var ltr = Render(Doc(Rich(false)));
        // Gleiche Zeile, andere Reihenfolge: von rechts nach links steht „abc“ hinter dem hebräischen Wort
        Assert.True(FirstInkX(rtl) >= 0);
        Assert.NotEqual(InkLeftHalf(ltr), InkLeftHalf(rtl));
        string zpl = ZplWriter.Write(Doc(Rich(true)), ResolvedLabel.Empty, 1);
        Assert.Contains("^GFA", zpl, StringComparison.Ordinal);
    }

    private static int FirstInkX(SKBitmap bitmap)
    {
        for (int x = 0; x < bitmap.Width; x++)
            for (int y = 0; y < bitmap.Height; y++)
                if (bitmap.GetPixel(x, y).Red < 128) return x;
        return -1;
    }

    /// <summary>Schwarze Punkte links von der Mitte der Tinte.</summary>
    private static int InkLeftHalf(SKBitmap bitmap)
    {
        int first = FirstInkX(bitmap), last = first;
        for (int x = bitmap.Width - 1; x >= 0 && last == first; x--)
            for (int y = 0; y < bitmap.Height; y++)
                if (bitmap.GetPixel(x, y).Red < 128) { last = x; break; }
        int count = 0;
        for (int x = first; x < (first + last) / 2; x++)
            for (int y = 0; y < bitmap.Height; y++)
                if (bitmap.GetPixel(x, y).Red < 128) count++;
        return count;
    }

    /// <summary>Malt alle <c>^GFA</c>-Felder auf ein weißes Etikett und vergleicht mit der 1-Bit-Vorschau.</summary>
    private static void AssertGraphicMatchesPreview(LabelDocument doc, string zpl)
    {
        using var preview = Render(doc);
        using var printed = new SKBitmap(preview.Width, preview.Height);
        printed.Erase(SKColors.White);
        int at = 0;
        while ((at = zpl.IndexOf("^GFA", at, StringComparison.Ordinal)) >= 0)
        {
            string head = zpl[..at];
            var origin = head[(head.LastIndexOf("^FO", StringComparison.Ordinal) + 3)..].Split('\n')[0].Split(',');
            int ox = int.Parse(origin[0], System.Globalization.CultureInfo.InvariantCulture), oy = int.Parse(origin[1], System.Globalization.CultureInfo.InvariantCulture);
            var parts = zpl[(at + 5)..zpl.IndexOf("^FS", at, StringComparison.Ordinal)].Split(',');
            int widthBytes = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
            var bytes = Convert.FromHexString(parts[3]);
            for (int i = 0; i < bytes.Length * 8; i++)
            {
                if ((bytes[i / 8] & (0x80 >> (i % 8))) == 0) continue;
                int x = ox + i % (widthBytes * 8), y = oy + i / (widthBytes * 8);
                if (x < printed.Width && y < printed.Height) printed.SetPixel(x, y, SKColors.Black);
            }
            at += 4;
        }
        for (int y = 0; y < preview.Height; y++)
            for (int x = 0; x < preview.Width; x++)
                Assert.True(preview.GetPixel(x, y).Red < 128 == printed.GetPixel(x, y).Red < 128, $"Punkt {x},{y}");
    }
}
