// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using SkiaSharp;

namespace Plakette.Tests.Rendering;

/// <summary>B5: Satz der Texte – Stile, Abstände, Spiegeln, gestapelt, Bitmap-Schriften, Auto-Fit, Textfeld, Größengruppen.</summary>
public sealed class TextLayoutB5Tests
{
    private const int Dpi = 203;

    private static TextBlock Block(TextItem item) => TextBlock.Create(item, item.Content, Dpi);

    private static string Zpl(params LabelItem[] items) => ZplWriter.Write(new LabelDocument { Items = [.. items] }, ResolvedLabel.Empty, 1);

    [Fact]
    public void Bitmap_Schrift_setzt_jedes_Zeichen_in_seine_Zelle()
    {
        // A: 9 × 5, Abstand 1; 2,25 mm = 18 Punkte → Vergrößerung 2: Zelle 12, drei Zeichen 3 × 12 − 2
        var item = new TextItem { PrinterFont = "A", FontHeightMm = 2.25, Content = "ABC" };
        using var block = Block(item);
        Assert.Equal(34, block.Width);
        Assert.Equal(18, block.Height);
        Assert.True(block.Spec.Native);
        Assert.Contains("^AAN,18,10\n", Zpl(item), StringComparison.Ordinal);
    }

    [Fact]
    public void Bitmap_Schrift_rundet_die_Hoehe_auf_die_naechste_Rasterhoehe()
    {
        // 2 mm = 16 Punkte → 18 (2 × 9); eigene Breite 1 mm = 8 Punkte → 10 (2 × 5)
        var item = new TextItem { PrinterFont = "A", FontHeightMm = 2, FontWidthMm = 1, Content = "x" };
        using var block = Block(item);
        Assert.Equal(18, block.Spec.Height);
        Assert.Equal(10, block.Spec.Width);
        // Großbuchstaben-Schrift B zeigt Kleinbuchstaben groß, Zelle 7 + 2
        using var upper = Block(new TextItem { PrinterFont = "B", FontHeightMm = 1.4, Content = "ab" });
        Assert.Equal(new[] { "ab" }, upper.Lines);
        Assert.Equal(16, upper.Width);
    }

    [Fact]
    public void Bitmap_Schrift_in_der_Box_bricht_genau_nach_Zellen_um()
    {
        // Zelle 12 Punkte (A, Vergrößerung 2): Box 40 Punkte fasst 3 Zeichen (3 × 12 − 2 = 34)
        var item = new TextItem { PrinterFont = "A", FontHeightMm = 2.25, Content = "AAA BBB", BoxWidthMm = 40 * 25.4 / Dpi, MaxLines = 2 };
        using var block = Block(item);
        Assert.Equal(["AAA", "BBB"], block.Lines);
        Assert.Contains("^FB40,2,0,L,0\n^FH_\n^FDAAA\\&BBB^FS", Zpl(item), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("P")]
    [InlineData("GS")]
    [InlineData("Z")]
    public void Unbekannte_oder_nicht_dargestellte_Druckerschrift_ist_ein_Fehler(string font)
    {
        using var block = Block(new TextItem { PrinterFont = font, Content = "x" });
        Assert.NotNull(block.Error);
        Assert.Contains(font, block.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Unterstrichen_und_durchgestrichen_zeichnen_Linien()
    {
        var plain = new TextItem { Font = TextFont.Graphic, Content = "ace", FontHeightMm = 5 };
        var underline = new TextItem { Font = TextFont.Graphic, Content = "ace", FontHeightMm = 5, Underline = true };
        var strike = new TextItem { Font = TextFont.Graphic, Content = "ace", FontHeightMm = 5, Strikeout = true };
        using var a = LabelRenderer.RenderItem(plain, plain.Content, Dpi);
        using var b = LabelRenderer.RenderItem(underline, underline.Content, Dpi);
        using var c = LabelRenderer.RenderItem(strike, strike.Content, Dpi);
        Assert.True(RenderTestSupport.DarkCount(b) > RenderTestSupport.DarkCount(a));
        Assert.True(RenderTestSupport.DarkCount(c) > RenderTestSupport.DarkCount(a));
        Assert.True(b.Height >= a.Height);
        // Mitte der Durchstreichung: eine waagerechte Reihe fast ganz schwarz
        int row = Enumerable.Range(0, c.Height).MaxBy(y => Enumerable.Range(0, c.Width).Count(x => RenderTestSupport.IsDark(c, x, y)));
        Assert.True(Enumerable.Range(0, c.Width).Count(x => RenderTestSupport.IsDark(c, x, row)) > c.Width * 0.8);
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void Druckerschrift_mit_Stil_geht_als_Grafik(bool bold, bool italic, bool underline, bool strikeout)
    {
        var item = new TextItem { Id = "t", X = 1, Y = 1, Content = "Abc", Bold = bold, Italic = italic, Underline = underline, Strikeout = strikeout };
        var zpl = Zpl(item);
        Assert.Contains("^GFA", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^A0", zpl, StringComparison.Ordinal);
        item.PrintMode = PrintElementMode.AlwaysElement;
        Assert.Throws<ZplException>(() => Zpl(item));
    }

    [Fact]
    public void Zeichenabstand_verbreitert_um_den_Abstand_zwischen_den_Zeichen()
    {
        var plain = new TextItem { Font = TextFont.Graphic, Content = "ABCD" };
        var spaced = new TextItem { Font = TextFont.Graphic, Content = "ABCD", CharacterSpacingMm = 1 };
        using var a = Block(plain);
        using var b = Block(spaced);
        Assert.InRange(b.Width - a.Width, 3 * 8 - 1, 3 * 8 + 1);
        // Druckerschrift ohne Box: ^FPH mit dem Abstand in Punkten
        var printer = new TextItem { Id = "p", X = 1, Y = 1, Content = "ABCD", CharacterSpacingMm = 1 };
        Assert.Contains("^A0N,32,32\n^FPH,8\n^FH\\\n^FDABCD^FS", Zpl(printer), StringComparison.Ordinal);
        // Negativer Abstand oder Abstand in der Box: Grafik
        printer.CharacterSpacingMm = -0.2;
        Assert.Contains("^GFA", Zpl(printer), StringComparison.Ordinal);
        printer.CharacterSpacingMm = 0.5;
        printer.BoxWidthMm = 40;
        Assert.Contains("^GFA", Zpl(printer), StringComparison.Ordinal);
    }

    [Fact]
    public void Zeilenabstand_vergroessert_die_Box_und_steht_im_FB()
    {
        var item = new TextItem { Id = "t", X = 1, Y = 1, Content = "eins\nzwei", BoxWidthMm = 40, MaxLines = 2, LineSpacingMm = 1 };
        using var block = Block(item);
        Assert.Equal(32 + 8 + 32, block.Height);
        Assert.Contains("^FB320,2,8,L,0\n", Zpl(item), StringComparison.Ordinal);
        // Gedreht (R): der Drucker legt den ganzen Block (2 Zeilen mit Abstand) an ^FO, die erste Zeile an dessen
        // rechten Rand – wie die Vorschau, also ohne Versatz (ZPL-006)
        item.Angle = 90;
        Assert.Contains("^FO8,8\n^A0R,32,32\n^FB320,2,8,L,0", Zpl(item), StringComparison.Ordinal);
    }

    [Fact]
    public void Spiegeln_zeichnet_den_Text_waagerecht_gespiegelt()
    {
        var item = new TextItem { Font = TextFont.Graphic, Content = "Lp", FontHeightMm = 6 };
        var mirrored = new TextItem { Font = TextFont.Graphic, Content = "Lp", FontHeightMm = 6, Mirror = true };
        using var a = LabelRenderer.RenderItem(item, item.Content, Dpi);
        using var b = LabelRenderer.RenderItem(mirrored, mirrored.Content, Dpi);
        Assert.Equal(a.Width, b.Width);
        int differences = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
                if (RenderTestSupport.IsDark(a, x, y) != RenderTestSupport.IsDark(b, a.Width - 1 - x, y)) differences++;
        Assert.True(differences < a.Width * a.Height / 100, $"{differences} Pixel weichen ab");
        Assert.Contains("^GFA", Zpl(new TextItem { Id = "m", Content = "Lp", Mirror = true }), StringComparison.Ordinal);
    }

    [Fact]
    public void Gestapelt_setzt_jedes_Zeichen_in_eine_Zeile()
    {
        var item = new TextItem { Content = "AB C" };
        item.Stacked = true;
        using var block = Block(item);
        Assert.Equal(["A", "B", "", "C"], block.Lines);
        Assert.Equal(4 * 32, block.Height);
        Assert.Contains("^GFA", Zpl(new TextItem { Id = "s", Content = "AB", Stacked = true }), StringComparison.Ordinal);
    }

    [Fact]
    public void Ausrichtung_und_Blocksatz_in_der_Box()
    {
        var left = new TextItem { Font = TextFont.Graphic, Content = "ab cd ef gh ij kl", BoxWidthMm = 15, MaxLines = 4 };
        var right = new TextItem { Font = TextFont.Graphic, Content = left.Content, BoxWidthMm = 15, MaxLines = 4, Alignment = TextAlign.Right };
        var justify = new TextItem { Font = TextFont.Graphic, Content = left.Content, BoxWidthMm = 15, MaxLines = 4, Alignment = TextAlign.Justify };
        using var l = Block(left);
        using var r = Block(right);
        using var j = Block(justify);
        Assert.Equal(l.Lines, r.Lines);
        Assert.Equal(l.Lines, j.Lines);
        Assert.True(r.InkBounds.Right > l.InkBounds.Right - 1);
        Assert.True(r.InkBounds.Left > l.InkBounds.Left);
        // Blocksatz: die erste Zeile reicht bis an den rechten Rand
        Assert.True(j.InkBounds.Right >= l.Width - 2);
    }

    [Fact]
    public void Auto_Fit_verkleinert_die_Schrift_bis_der_Text_in_die_Box_passt()
    {
        var item = new TextItem { Id = "t", X = 1, Y = 1, Content = "Ein langer Text, der so nicht passt", BoxWidthMm = 30, MaxLines = 1, FontHeightMm = 5, AutoFit = TextAutoFit.FontSize };
        using var block = Block(item);
        Assert.True(block.Spec.Height < 40);
        Assert.False(block.Overflowed);
        Assert.Single(block.Lines);
        // die nächste Stufe passt nicht mehr
        var bigger = new TextItem { Content = item.Content, BoxWidthMm = 30, MaxLines = 1, FontHeightMm = (block.Spec.Height + 1) * 25.4 / Dpi };
        using var check = Block(bigger);
        Assert.True(check.Overflowed || check.BrokeWord);
        // Druck mit der gefundenen Größe als ^A0
        Assert.Contains($"^A0N,{block.Spec.Height},{block.Spec.Height}\n^FB", Zpl(item), StringComparison.Ordinal);
        // Kurzer Inhalt bleibt bei der größten Größe
        using var shortText = Block(new TextItem { Content = "ok", BoxWidthMm = 30, FontHeightMm = 5, AutoFit = TextAutoFit.FontSize });
        Assert.Equal(40, shortText.Spec.Height);
    }

    [Fact]
    public void Auto_Fit_mit_Schriftbreite_staucht_nur_die_Breite()
    {
        var item = new TextItem { Content = "WWWWWWWWWWWW", BoxWidthMm = 20, FontHeightMm = 4, AutoFit = TextAutoFit.FontScale, AutoFitMinScalePercent = 20 };
        using var block = Block(item);
        Assert.Equal(32, block.Spec.Height);
        Assert.True(block.Spec.Width < 32);
        Assert.False(block.Overflowed);
    }

    [Fact]
    public void Auto_Fit_beim_Minimum_bleibt_beim_Minimum()
    {
        var item = new TextItem { Content = new string('W', 200), BoxWidthMm = 10, FontHeightMm = 4, AutoFit = TextAutoFit.FontSize, AutoFitMinFontMm = 3 };
        using var block = Block(item);
        Assert.Equal(Units.ToDots(3, Dpi), block.Spec.Height);
    }

    [Fact]
    public void Auto_Fit_ohne_Box_oder_mit_Hoehe_ist_ein_Fehler()
    {
        using var noBox = Block(new TextItem { Content = "x", AutoFit = TextAutoFit.FontSize });
        Assert.Equal(Plakette.Core.Resources.TextStrings.Text_Error_AutoFitNeedsBox, noBox.Error);
        using var height = Block(new TextItem { Content = "x", BoxWidthMm = 20, AutoFit = TextAutoFit.Height });
        Assert.Equal(Plakette.Core.Resources.TextStrings.Text_Error_AutoFitHeight, height.Error);
    }

    [Fact]
    public void Textfeld_bricht_im_Rahmen_um_und_meldet_den_Ueberlauf()
    {
        var box = new TextBoxItem { Id = "b", X = 1, Y = 1, Content = "eins zwei drei vier fünf sechs sieben acht", WidthMm = 20, HeightMm = 8, FontHeightMm = 3 };
        using var block = TextBlock.Create(box, box.Content, Dpi);
        Assert.Equal(LabelLayout.Dots(20, Dpi), block.Width);
        Assert.Equal(LabelLayout.Dots(8, Dpi), block.Height);
        Assert.NotNull(block.Error);
        box.IgnoreOverflow = true;
        using var cut = TextBlock.Create(box, box.Content, Dpi);
        Assert.Null(cut.Error);
        Assert.Equal(TextBlock.FittingLines(cut.Height, cut.LineHeight, cut.Pitch), cut.Lines.Count);
        var zpl = Zpl(box);
        Assert.Contains($"^FB{cut.Width},{cut.Lines.Count},0,L,0", zpl, StringComparison.Ordinal);
        Assert.Contains("^FD" + string.Join("\\&", cut.Lines) + "^FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Textfeld_mit_Auto_Fit_Hoehe_waechst_mit_dem_Inhalt()
    {
        var box = new TextBoxItem { Content = "eins zwei drei vier fünf sechs sieben acht", WidthMm = 20, HeightMm = 5, FontHeightMm = 3, AutoFit = TextAutoFit.Height };
        using var block = TextBlock.Create(box, box.Content, Dpi);
        Assert.Null(block.Error);
        Assert.Equal((block.Lines.Count - 1) * block.Pitch + block.LineHeight, block.Height);
        Assert.True(block.Lines.Count > 2);
    }

    [Fact]
    public void Textfeld_mit_Auto_Fit_passt_Groesse_zwischen_Minimum_und_Maximum_an()
    {
        var box = new TextBoxItem { Content = "eins zwei drei vier fünf sechs sieben acht", WidthMm = 20, HeightMm = 8, FontHeightMm = 10, AutoFit = TextAutoFit.FontSize, AutoFitMaxFontMm = 6 };
        using var block = TextBlock.Create(box, box.Content, Dpi);
        Assert.Null(block.Error);
        Assert.True(block.Spec.Height <= Units.ToDots(6, Dpi));
        Assert.False(block.Overflowed);
        var scale = new TextBoxItem { Content = "WWWWWWWW", WidthMm = 20, HeightMm = 8, FontHeightMm = 5, AutoFit = TextAutoFit.FontScale, AutoFitMinScalePercent = 10, AutoFitMaxScalePercent = 300 };
        using var scaled = TextBlock.Create(scale, scale.Content, Dpi);
        Assert.Null(scaled.Error);
        Assert.Single(scaled.Lines);
        Assert.Equal(Units.ToDots(5, Dpi), scaled.Spec.Height);
    }

    [Fact]
    public void Kontur_rueckt_die_Zeilen_ein()
    {
        var plain = new TextBoxItem { Font = TextFont.Graphic, Content = string.Join(' ', Enumerable.Repeat("wort", 20)), WidthMm = 30, HeightMm = 30, FontHeightMm = 3, IgnoreOverflow = true };
        var cut = new TextBoxItem { Font = TextFont.Graphic, Content = plain.Content, WidthMm = 30, HeightMm = 30, FontHeightMm = 3, IgnoreOverflow = true, ContourLeft = TextContour.TopCut, ContourLeftWidthMm = 15, ContourLeftHeightMm = 6 };
        using var a = TextBlock.Create(plain, plain.Content, Dpi);
        using var b = TextBlock.Create(cut, cut.Content, Dpi);
        Assert.True(b.Lines[0].Length < a.Lines[0].Length);
        Assert.True(b.Lines.Count >= a.Lines.Count);
        Assert.Contains("^GFA", Zpl(new TextBoxItem { Id = "k", Content = "x", ContourRight = TextContour.BottomBevel }), StringComparison.Ordinal);
        // Konturformen
        Assert.Equal(10, new ContourSide(TextContour.TopCut, 10, 20).Indent(0, 5, 100));
        Assert.Equal(0, new ContourSide(TextContour.TopCut, 10, 20).Indent(20, 25, 100));
        Assert.Equal(10, new ContourSide(TextContour.BottomCut, 10, 20).Indent(85, 90, 100));
        Assert.Equal(10, new ContourSide(TextContour.MiddleCut, 10, 20).Indent(45, 50, 100));
        Assert.Equal(0, new ContourSide(TextContour.MiddleCut, 10, 20).Indent(0, 5, 100));
        Assert.Equal(10, new ContourSide(TextContour.TopBevel, 10, 20).Indent(0, 5, 100));
        Assert.Equal(5, new ContourSide(TextContour.TopBevel, 10, 20).Indent(10, 15, 100));
        Assert.Equal(10, new ContourSide(TextContour.BottomBevel, 10, 20).Indent(95, 100, 100));
        Assert.Equal(0, new ContourSide(TextContour.Rectangular, 10, 20).Indent(0, 5, 100));
    }

    [Fact]
    public void Groessengruppe_gibt_allen_Textfeldern_die_kleinste_Groesse()
    {
        var a = new TextBoxItem { Id = "a", X = 1, Y = 1, Content = "kurz", WidthMm = 30, HeightMm = 10, FontHeightMm = 8, AutoFit = TextAutoFit.FontSize, SizeGroup = "G" };
        var b = new TextBoxItem { Id = "b", X = 1, Y = 20, Content = "ein viel längerer Inhalt für dasselbe Feld", WidthMm = 30, HeightMm = 10, FontHeightMm = 8, AutoFit = TextAutoFit.FontSize, SizeGroup = "g" };
        var doc = new LabelDocument { Items = [a, b] };
        using (var alone = TextBlock.Create(a, a.Content, Dpi))
            Assert.Equal(Units.ToDots(8, Dpi), alone.Spec.Height);
        var groups = TextSizeGroups.Compute(doc.Items, ResolvedLabel.Empty, Dpi);
        Assert.NotNull(groups);
        using var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
        var heights = arrangement.Items.Select(p => ((TextDrawing)p.Drawing!).Block.Spec.Height).ToList();
        Assert.Equal(heights[0], heights[1]);
        Assert.True(heights[0] < Units.ToDots(8, Dpi));
        // Im Druck dieselbe Größe für beide
        var zpl = Zpl(a, b);
        Assert.Equal(2, zpl.Split($"^A0N,{heights[0]},").Length - 1);
        // Ohne Gruppe wieder die eigene Größe
        a.SizeGroup = null;
        using var single = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
        Assert.Equal(Units.ToDots(8, Dpi), ((TextDrawing)single.Items[0].Drawing!).Block.Spec.Height);
    }

    [Fact]
    public void Druckerschrift_mit_fremden_Zeichen_geht_als_Grafik_mit_Ersatzschrift()
    {
        var item = new TextItem { Id = "t", X = 1, Y = 1, Content = "Łódź" };
        Assert.Contains("^GFA", Zpl(item), StringComparison.Ordinal);
        using var block = Block(item);
        Assert.False(block.Spec.Native);
        Assert.True(block.Spec.Fallback);
        // Codepage 850 bleibt Druckerschrift
        item.Content = "Grüße";
        Assert.Contains("^A0N,32,32\n^FH\\\n^FDGrüße^FS", Zpl(item), StringComparison.Ordinal);
    }

    [Fact]
    public void Vorschau_und_Grafik_im_ZPL_haben_dieselben_Zeilen()
    {
        // Grafikschrift in der Box: das ^GFA ist das Bild des gesetzten Texts (gleiche Größe wie das Rechteck)
        var item = new TextItem { Id = "t", X = 1, Y = 1, Font = TextFont.Graphic, Content = "Erste Zeile und zweite Zeile", BoxWidthMm = 25, MaxLines = 3 };
        var doc = new LabelDocument { Items = [item] };
        using var arrangement = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
        var placed = Assert.Single(arrangement.Items);
        using var bitmap = LabelRenderer.RenderItem(item, placed.Content, Dpi);
        var bits = MonochromeImage.FromBitmap(bitmap, 128, false);
        var zpl = Zpl(item);
        Assert.Contains($"^GFA,{bits.Bytes.Length},{bits.Bytes.Length},{bits.WidthBytes},{Convert.ToHexString(bits.Bytes)}^FS", zpl, StringComparison.Ordinal);
        Assert.Equal(placed.Bounds.Width, bitmap.Width);
    }

    [Fact]
    public void Breitenfaktor_wirkt_auf_Breite_oder_Hoehe()
    {
        var item = new TextItem { Id = "t", X = 1, Y = 1, Content = "Breit", FontScalePercent = 200 };
        Assert.Contains("^A0N,32,64\n", Zpl(item), StringComparison.Ordinal);
        item.FontWidthMm = 2;
        item.FontScalePercent = 150;
        Assert.Contains("^A0N,32,24\n", Zpl(item), StringComparison.Ordinal);
        // Bitmap-Schrift: 200 % der Breite der Vergrößerung (A: 9 × 5, 2,25 mm → Vergrößerung 2, Breite 2 × 2 × 5)
        var bitmap = new TextItem { Id = "b", X = 1, Y = 1, PrinterFont = "A", FontHeightMm = 2.25, Content = "x", FontScalePercent = 200 };
        Assert.Contains("^AAN,18,20\n", Zpl(bitmap), StringComparison.Ordinal);
        var normal = new TextItem { Font = TextFont.Graphic, Content = "Breite" };
        var wide = new TextItem { Font = TextFont.Graphic, Content = "Breite", FontScalePercent = 200 };
        using var a = Block(normal);
        using var b = Block(wide);
        Assert.InRange(b.Width, a.Width * 2 - 3, a.Width * 2 + 3);
    }
}
