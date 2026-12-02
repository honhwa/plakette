// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using SkiaSharp;

namespace Plakette.Tests.R1;

/// <summary>
/// Farben von Text, Textfeld und Barcode nach der Schwelle 50 % der Formen (B4): dunkel druckt schwarz wie bisher, hell
/// zeichnet weiß – in der Vorschau über das Darunterliegende, im ZPL als Maske mit <c>^FR</c>.
/// </summary>
public sealed class TextColorTests
{
    private const int Dpi = 203;

    private static LabelDocument Doc(params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = Dpi, WidthMm = 60, HeightMm = 30 } };
        doc.Items.AddRange(items);
        return doc;
    }

    private static RectangleItem BlackBar() => new() { Id = "bar", X = 0, Y = 0, WidthMm = 60, HeightMm = 15, FillStyle = FillStyle.Solid };

    private static TextItem Text(string color) => new()
    {
        Id = "t", X = 2, Y = 2, Content = "HHHH", Font = TextFont.Printer, PrinterFont = "0", FontHeightMm = 8, FontWidthMm = 8, Color = color,
    };

    private static int Dots(double mm) => Units.ToDots(mm, Dpi);

    [Theory]
    [InlineData("#FFFFFF")]
    [InlineData("#FFFF00")]
    [InlineData("#800000")]
    [InlineData("#80202020")]
    public void Farben_von_Text_und_Barcode_sind_dargestellt(string color)
    {
        Assert.Null(RenderSupport.Check(Text(color)));
        Assert.Null(RenderSupport.Check(new TextBoxItem { Color = color }));
        Assert.Null(RenderSupport.Check(new BarcodeItem { Color = color, Content = "123" }));
    }

    [Fact]
    public void Dunkle_Farbe_druckt_wie_Schwarz()
    {
        string black = ZplWriter.Write(Doc(Text("#000000")), ResolvedLabel.Empty, 1);
        string red = ZplWriter.Write(Doc(Text("#800000")), ResolvedLabel.Empty, 1);
        Assert.Equal(black, red);
        Assert.Contains("^A0N", red, StringComparison.Ordinal);
    }

    [Fact]
    public void Helle_Schrift_auf_schwarzem_Balken_ist_in_Vorschau_und_Druck_weiss()
    {
        var doc = Doc(BlackBar(), Text("#FFFFFF"));
        using var preview = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions());
        // Im Balken gibt es weiße Punkte der Schrift, außerhalb des Balkens zeichnet die weiße Schrift nichts
        bool white = false;
        for (int x = Dots(2); x < Dots(30) && !white; x++)
            for (int y = Dots(2); y < Dots(10) && !white; y++)
                white = preview.GetPixel(x, y).Red > 128;
        Assert.True(white);

        string zpl = ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
        Assert.DoesNotContain("^A0", zpl, StringComparison.Ordinal);
        Assert.Contains("^FR\n^GFA", zpl, StringComparison.Ordinal);
        // Der Druck ergibt dieselben Punkte wie die Vorschau: Maske = Schrift ∧ Balken
        AssertPrintMatchesPreview(doc, zpl);
    }

    [Fact]
    public void Helle_Schrift_auf_weissem_Papier_und_invertiert_entfaellt()
    {
        string zpl = ZplWriter.Write(Doc(Text("#FFFFFF")), ResolvedLabel.Empty, 1);
        Assert.DoesNotContain("^FD", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^GFA", zpl, StringComparison.Ordinal);
        var inverted = Text("#FFFFFF");
        inverted.Inverted = true;
        Assert.DoesNotContain("^GFA", ZplWriter.Write(Doc(BlackBar(), inverted), ResolvedLabel.Empty, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Heller_Barcode_auf_schwarzem_Grund_ist_eine_Maske()
    {
        var barcode = new BarcodeItem { Id = "b", X = 2, Y = 2, Symbology = Symbology.Code128, Content = "R1", HeightMm = 8, ModuleWidthDots = 2, Color = "#FFFFFF", HumanReadable = HumanReadablePosition.None };
        var doc = Doc(BlackBar(), barcode);
        string zpl = ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
        Assert.DoesNotContain("^BC", zpl, StringComparison.Ordinal);
        Assert.Contains("^FR\n^GFA", zpl, StringComparison.Ordinal);
        AssertPrintMatchesPreview(doc, zpl);
    }

    [Fact]
    public void Helle_Schrift_mit_immer_Druckerelement_ist_ein_Fehler()
    {
        var text = Text("#FFFFFF");
        text.PrintMode = PrintElementMode.AlwaysElement;
        Assert.Throws<ZplException>(() => ZplWriter.Write(Doc(BlackBar(), text), ResolvedLabel.Empty, 1));
    }

    /// <summary>Wendet die Felder mit ^FR (Maske) auf die Vorschau ohne das helle Objekt an und vergleicht mit der Vorschau.</summary>
    private static void AssertPrintMatchesPreview(LabelDocument doc, string zpl)
    {
        using var preview = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { MonochromeThreshold = 128 });
        var without = Doc(BlackBar());
        using var printed = LabelRenderer.Render(without, ResolvedLabel.Empty, new RenderOptions { MonochromeThreshold = 128 });
        int fo = zpl.IndexOf("^FR\n^GFA", StringComparison.Ordinal);
        string head = zpl[..fo];
        var origin = head[(head.LastIndexOf("^FO", StringComparison.Ordinal) + 3)..].Trim().Split(',');
        int ox = int.Parse(origin[0], System.Globalization.CultureInfo.InvariantCulture), oy = int.Parse(origin[1], System.Globalization.CultureInfo.InvariantCulture);
        var parts = zpl[(fo + 9)..zpl.IndexOf("^FS", fo, StringComparison.Ordinal)].Split(',');
        int widthBytes = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
        var bytes = Convert.FromHexString(parts[3]);
        for (int i = 0; i < bytes.Length * 8; i++)
        {
            if ((bytes[i / 8] & (0x80 >> (i % 8))) == 0) continue;
            int x = ox + i % (widthBytes * 8), y = oy + i / (widthBytes * 8);
            var c = printed.GetPixel(x, y);
            printed.SetPixel(x, y, c.Red < 128 ? SKColors.White : SKColors.Black);
        }
        for (int y = 0; y < preview.Height; y++)
            for (int x = 0; x < preview.Width; x++)
                Assert.True(preview.GetPixel(x, y).Red < 128 == printed.GetPixel(x, y).Red < 128, $"Punkt {x},{y}");
    }
}
