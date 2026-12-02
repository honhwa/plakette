// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using SkiaSharp;
using static Plakette.Tests.Objects.ObjectTestSupport;

namespace Plakette.Tests.Objects;

/// <summary>Formen (B4): Strich- und Füllarten, Farben, schräge Linie, Invertierungsfläche, Polygon und Pfeil, freie Drehung.</summary>
public sealed class ShapeTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("#000000", false)]
    [InlineData("#FFFFFF", true)]
    [InlineData("#FF0000", false)]
    [InlineData("#FFFF00", true)]
    [InlineData("#808080", true)]
    [InlineData("#7F7F7F", false)]
    [InlineData("#00000000", true)]
    [InlineData("#80000000", false)]
    [InlineData("unsinn", false)]
    public void Farben_werden_mit_der_Schwelle_50_Prozent_schwarz_oder_weiss(string? color, bool light) =>
        Assert.Equal(light, ShapeStyles.IsLight(color));

    [Theory]
    [InlineData(FillStyle.Gray25, 0.25)]
    [InlineData(FillStyle.Gray50, 0.5)]
    [InlineData(FillStyle.Gray75, 0.75)]
    public void Graufuellung_deckt_ihren_Anteil(FillStyle style, double expected)
    {
        var rect = new RectangleItem { X = 0, Y = 0, WidthMm = 20, HeightMm = 20, OutlineStyle = LineStyle.None, FillStyle = style };
        using var bitmap = Render(Doc(rect));
        Assert.Equal(expected, Coverage(bitmap, 8, 8, 128, 128), 2);
    }

    [Fact]
    public void Schraffuren_sind_Kacheln_aus_8_mal_8_Punkten()
    {
        using var horizontal = ShapeStyles.PatternTile(FillStyle.HatchHorizontal, SKColors.Black, 203);
        Assert.Equal(8, horizontal.Width);
        for (int x = 0; x < 8; x++)
        {
            Assert.Equal(SKColors.Black, horizontal.GetPixel(x, 0));
            Assert.Equal(0, horizontal.GetPixel(x, 1).Alpha);
        }
        using var cross = ShapeStyles.PatternTile(FillStyle.HatchDiagonalCross, SKColors.Black, 203);
        Assert.Equal(SKColors.Black, cross.GetPixel(3, 3));
        Assert.Equal(SKColors.Black, cross.GetPixel(3, 4));
        Assert.Equal(0, cross.GetPixel(3, 5).Alpha);
        using var large = ShapeStyles.PatternTile(FillStyle.HatchVertical, SKColors.Black, 600);
        Assert.Equal(24, large.Width);
        Assert.Equal(SKColors.Black, large.GetPixel(2, 10));
        Assert.Equal(0, large.GetPixel(3, 10).Alpha);
    }

    [Fact]
    public void Loeschen_fuellt_weiss_ueber_allem_darunter()
    {
        var black = new RectangleItem { X = 0, Y = 0, WidthMm = 20, HeightMm = 20, FillStyle = FillStyle.Solid };
        var erase = new RectangleItem { X = 5, Y = 5, WidthMm = 10, HeightMm = 10, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Erase };
        using var bitmap = Render(Doc(black, erase));
        Assert.True(Black(bitmap, Dots(2), Dots(2)));
        Assert.False(Black(bitmap, Dots(10), Dots(10)));
    }

    [Fact]
    public void Umriss_loeschen_ist_ein_weisser_Ring_ueber_der_Fuellung()
    {
        var rect = new RectangleItem { X = 0, Y = 0, WidthMm = 20, HeightMm = 20, ThicknessMm = 2, OutlineStyle = LineStyle.Erase, FillStyle = FillStyle.Solid };
        using var bitmap = Render(Doc(rect));
        Assert.False(Black(bitmap, Dots(1), Dots(10)));
        Assert.True(Black(bitmap, Dots(10), Dots(10)));
    }

    [Fact]
    public void Helle_Linienfarbe_zeichnet_weiss_dunkle_schwarz()
    {
        var below = new RectangleItem { X = 0, Y = 0, WidthMm = 40, HeightMm = 10, FillStyle = FillStyle.Solid };
        var white = new LineItem { X = 2, Y = 2, LengthMm = 30, ThicknessMm = 1, Color = "#FFFFFF" };
        var red = new LineItem { X = 2, Y = 20, LengthMm = 30, ThicknessMm = 1, Color = "#C00000" };
        using var bitmap = Render(Doc(below, white, red));
        Assert.False(Black(bitmap, Dots(10), Dots(2.5)));
        Assert.True(Black(bitmap, Dots(10), Dots(20.5)));
    }

    [Fact]
    public void Gestrichelt_hat_Luecken_im_Verhaeltnis_2_zu_1()
    {
        var line = new LineItem { X = 0, Y = 0, LengthMm = 30, ThicknessMm = 1, Style = LineStyle.Dashed };
        using var bitmap = Render(Doc(line));
        int t = Dots(1), y = t / 2;
        // Strich 2 × Stärke, Lücke 1 × Stärke
        Assert.True(Black(bitmap, 1, y));
        Assert.True(Black(bitmap, 2 * t - 2, y));
        Assert.False(Black(bitmap, 2 * t + t / 2, y));
        Assert.True(Black(bitmap, 3 * t + 1, y));
    }

    [Fact]
    public void Gepunktet_sind_runde_Punkte_im_Abstand_der_doppelten_Staerke()
    {
        var line = new LineItem { X = 0, Y = 0, LengthMm = 30, ThicknessMm = 1, Style = LineStyle.Dotted };
        using var bitmap = Render(Doc(line));
        int t = Dots(1);
        Assert.True(Black(bitmap, t / 2, t / 2));
        Assert.False(Black(bitmap, t + t / 2, t / 2));
        Assert.True(Black(bitmap, 2 * t + t / 2, t / 2));
        // rund: die Ecke des Punkts bleibt weiß
        Assert.False(Black(bitmap, 0, 0));
    }

    [Fact]
    public void Umriss_ohne_Strich_und_ohne_Fuellung_ist_ein_Pruefungsfehler()
    {
        var doc = Doc(new RectangleItem { Id = "r", OutlineStyle = LineStyle.None, FillStyle = FillStyle.None });
        Assert.Contains(Plakette.Core.Format.LabelValidator.Validate(doc), i => i.Code == "item.noStyle" && i.ItemId == "r");
    }

    [Fact]
    public void Ohne_Umriss_und_Fuellung_ist_die_Form_ein_Fehler_am_Objekt()
    {
        const string expected = "Umriss und Füllung sind beide „keine“ – das Objekt wäre unsichtbar.";
        var rect = new RectangleItem { OutlineStyle = LineStyle.None };
        var ellipse = new EllipseItem { Y = 30, OutlineStyle = LineStyle.None };
        var polygon = new PolygonItem { X = 50, Closed = false, OutlineStyle = LineStyle.None, Points = [new(0, 0), new(5, 5)] };
        var placed = Arrange(Doc(rect, ellipse, polygon));
        Assert.All(placed, p => Assert.Equal(expected, p.Error));
        Assert.Throws<ZplException>(() => ToZpl(Doc(rect)));
    }

    [Theory]
    [InlineData(45, 'L')]
    [InlineData(60, 'L')]
    [InlineData(135, 'R')]
    [InlineData(300, 'R')]
    public void Schraege_Linie_als_GD_wie_in_der_Vorschau(double angle, char orientation)
    {
        var line = new LineItem { Id = "l", X = 10, Y = 10, LengthMm = 20, ThicknessMm = 0.5, Angle = angle };
        var doc = Doc(line);
        string zpl = ToZpl(doc);
        var placed = Assert.Single(Arrange(doc));
        var drawing = Assert.IsType<DiagonalLineDrawing>(placed.Drawing);
        Assert.Contains($"^FO{placed.Bounds.X},{placed.Bounds.Y}\n^GD{drawing.Width},{drawing.Height},{drawing.Thickness},B,{orientation}\n^FS\n", zpl, StringComparison.Ordinal);
        // Die Mitte des Kastens liegt auf der Linie
        using var bitmap = Render(doc);
        Assert.True(Black(bitmap, placed.Bounds.X + placed.Bounds.Width / 2, placed.Bounds.Y + placed.Bounds.Height / 2));
        // Die Ecken oben und unten auf der anderen Seite bleiben frei
        int left = placed.Bounds.X + drawing.Thickness / 2, right = placed.Bounds.Right - 1 - drawing.Thickness / 2;
        Assert.False(Black(bitmap, orientation == 'L' ? right : left, placed.Bounds.Y + 1));
        Assert.True(Black(bitmap, orientation == 'L' ? left : right, placed.Bounds.Y + 1));
    }

    [Fact]
    public void Flache_oder_gestrichelte_schraege_Linie_geht_als_Grafik()
    {
        var flat = new LineItem { Id = "f", X = 5, Y = 10, LengthMm = 30, ThicknessMm = 0.5, Angle = 10 };
        var dashed = new LineItem { Id = "d", X = 5, Y = 30, LengthMm = 30, ThicknessMm = 0.5, Angle = 60, Style = LineStyle.Dashed };
        string zpl = ToZpl(Doc(flat, dashed));
        Assert.DoesNotContain("^GD", zpl, StringComparison.Ordinal);
        AssertGraphicIsRendererImage(zpl, flat, "");
        AssertGraphicIsRendererImage(zpl, dashed, "");
    }

    [Fact]
    public void Linie_loeschen_und_helle_Farbe_drucken_weiss()
    {
        string zpl = ToZpl(Doc(new LineItem { Id = "e", Style = LineStyle.Erase }, new LineItem { Id = "w", Y = 5, Color = "#FFFFFF" }, new LineItem { Id = "g", Y = 10, Angle = 45, Style = LineStyle.Erase }));
        Assert.Equal(2, zpl.Split(",W,0\n").Length - 1);
        Assert.Contains(",W,L\n", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Invertierungsflaeche_kehrt_um_was_darunter_liegt()
    {
        var below = new RectangleItem { X = 0, Y = 0, WidthMm = 10, HeightMm = 10, FillStyle = FillStyle.Solid };
        var inverse = new InverseItem { Id = "i", X = 5, Y = 0, WidthMm = 10, HeightMm = 10 };
        var doc = Doc(below, inverse);
        using var bitmap = Render(doc);
        Assert.True(Black(bitmap, Dots(2), Dots(5)));
        Assert.False(Black(bitmap, Dots(7), Dots(5)));
        Assert.True(Black(bitmap, Dots(12), Dots(5)));
        string zpl = ToZpl(doc);
        Assert.Contains($"^FO{Dots(5)},0\n^FR\n^GB{Dots(10)},{Dots(10)},{Dots(10)},B,0\n^FS\n", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Ueberlappende_Invertierungsflaechen_heben_sich_auf_wie_beim_Drucker()
    {
        var doc = Doc(new InverseItem { X = 0, Y = 0, WidthMm = 10, HeightMm = 10 }, new InverseItem { X = 5, Y = 0, WidthMm = 10, HeightMm = 10 });
        using var bitmap = Render(doc);
        Assert.True(Black(bitmap, Dots(2), Dots(5)));
        Assert.False(Black(bitmap, Dots(7), Dots(5)));
        Assert.True(Black(bitmap, Dots(12), Dots(5)));
    }

    [Fact]
    public void Polygon_geschlossen_mit_Fuellung_und_Pfeil_mit_Spitzen()
    {
        var triangle = new PolygonItem { Id = "p", X = 10, Y = 10, Points = [new(0, 10), new(10, 10), new(5, 0)], FillStyle = FillStyle.Solid };
        var arrow = new PolygonItem
        {
            Id = "a", X = 30, Y = 10, Closed = false, Points = [new(0, 5), new(20, 5)], ThicknessMm = 0.5, ArrowEnd = ArrowHead.Filled, ArrowStart = ArrowHead.Open, ArrowSizeMm = 4,
        };
        var doc = Doc(triangle, arrow);
        using var bitmap = Render(doc);
        Assert.True(Black(bitmap, Dots(15), Dots(17)));
        Assert.False(Black(bitmap, Dots(11), Dots(11)));
        // gefüllte Spitze am Ende: 4 mm lang, 2 mm breit an der Grundseite
        Assert.True(Black(bitmap, Dots(30 + 17), Dots(10 + 5.8)));
        // offene Spitze am Anfang: zwei Striche, dazwischen frei
        Assert.True(Black(bitmap, Dots(30 + 2), Dots(10 + 4)));
        Assert.False(Black(bitmap, Dots(30 + 2.5), Dots(10 + 5.6)));
        string zpl = ToZpl(doc);
        AssertGraphicIsRendererImage(zpl, triangle, "");
        AssertGraphicIsRendererImage(zpl, arrow, "");
    }

    [Fact]
    public void Polygon_mit_zu_wenigen_Ecken_ist_ein_Fehler_am_Objekt()
    {
        var placed = Assert.Single(Arrange(Doc(new PolygonItem { Points = [new(0, 0), new(5, 5)] })));
        Assert.Equal("Das Polygon braucht mindestens 3 Punkte.", placed.Error);
    }

    [Fact]
    public void Polygon_als_Druckerelement_ist_ein_Fehler()
    {
        var doc = Doc(new PolygonItem { Id = "p", Name = "Pfeil", Points = [new(0, 0), new(5, 5), new(0, 5)], PrintMode = PrintElementMode.AlwaysElement });
        var ex = Assert.Throws<ZplException>(() => ToZpl(doc));
        Assert.Equal("Objekt „Pfeil“: Lässt sich nicht als Druckerelement drucken (Druckoptimierung „immer Druckerelement“).", Assert.Single(ex.Errors).Message);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(200)]
    public void Freie_Drehung_jeder_Objektart_als_Grafik_wie_die_Vorschau(double angle)
    {
        var text = new TextItem { Id = "t", X = 20, Y = 20, Content = "Hallo", Angle = angle };
        var barcode = new BarcodeItem { Id = "b", X = 60, Y = 30, Content = "123", HeightMm = 5, Angle = angle };
        var rect = new RectangleItem { Id = "r", X = 5, Y = 40, WidthMm = 10, HeightMm = 5, Angle = angle };
        var doc = Doc(text, barcode, rect);
        Assert.All(Arrange(doc), p => Assert.Null(p.Error));
        string zpl = ToZpl(doc);
        Assert.DoesNotContain("^A0", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^BC", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^GB", zpl, StringComparison.Ordinal);
        AssertGraphicIsRendererImage(zpl, text, "Hallo");
        AssertGraphicIsRendererImage(zpl, barcode, "123");
        AssertGraphicIsRendererImage(zpl, rect, "");
    }

    [Fact]
    public void Freie_Drehung_vergroessert_das_umschliessende_Rechteck_um_den_Ankerpunkt()
    {
        var rect = new RectangleItem { X = 20, Y = 20, WidthMm = 20, HeightMm = 10, Angle = 45, Anchor = AnchorPoint.Center, FillStyle = FillStyle.Solid };
        var layout = LabelLayout.Measure(rect, "", Dpi);
        int w = Dots(20), h = Dots(10);
        int expected = (int)Math.Ceiling((w + h) * Math.Sqrt(0.5) - 1e-9);
        Assert.Equal(expected, layout.Bounds.Width);
        Assert.Equal(expected, layout.Bounds.Height);
        Assert.Equal(Dots(20), layout.Bounds.X + layout.Bounds.Width / 2);
        using var bitmap = Render(Doc(rect));
        Assert.True(Black(bitmap, Dots(20), layout.Bounds.Y + layout.Bounds.Height / 2));
    }

    [Fact]
    public void Frei_gedreht_als_Druckerelement_ist_ein_Fehler()
    {
        var doc = Doc(new TextItem { Id = "t", Name = "T", Angle = 15, PrintMode = PrintElementMode.AlwaysElement });
        Assert.Throws<ZplException>(() => ToZpl(doc));
    }

    [Fact]
    public void Vierteldrehungen_bleiben_wie_in_0_1()
    {
        var rect = new RectangleItem { WidthMm = 20, HeightMm = 10, Angle = 90 };
        var layout = LabelLayout.Measure(rect, "", Dpi);
        Assert.Equal((Dots(10), Dots(20)), (layout.Bounds.Width, layout.Bounds.Height));
    }
}
