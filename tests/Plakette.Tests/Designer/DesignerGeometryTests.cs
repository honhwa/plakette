// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.UI.Designer;

namespace Plakette.Tests.Designer;

/// <summary>Rechenregeln des Designers: Fang, Pfeiltasten, Ausrichten, Treffer (auch gedreht), Rahmenauswahl, Reihenfolge, Griffe.</summary>
public sealed class DesignerGeometryTests
{
    [Theory]
    [InlineData(12.3, 1.0, 12.0)]
    [InlineData(12.5, 1.0, 13.0)]
    [InlineData(-0.5, 1.0, -1.0)]
    [InlineData(7.26, 0.5, 7.5)]
    [InlineData(7.24, 0.5, 7.0)]
    [InlineData(0.37, 0.1, 0.4)]
    [InlineData(3.3, 2.5, 2.5)]
    [InlineData(4.0, 2.5, 5.0)]
    [InlineData(4.123456, 0, 4.1235)]
    public void Fang_rundet_auf_das_naechste_Rasterfeld(double value, double grid, double expected)
    {
        Assert.Equal(expected, DesignerGeometry.Snap(value, grid));
    }

    [Fact]
    public void Fang_hinterlaesst_keine_Gleitkommareste()
    {
        // 0,1 × 123 = 12.3000000001 ohne Aufräumen
        Assert.Equal(12.3, DesignerGeometry.Snap(12.31, 0.1));
        Assert.Equal(0.3, DesignerGeometry.Clean(0.1 + 0.2));
    }

    [Theory]
    [InlineData(1.0, false, 1.0)]
    [InlineData(2.5, false, 2.5)]
    [InlineData(2.5, true, 0.1)]
    [InlineData(0.0, false, 0.1)]
    public void Pfeiltaste_ein_Rasterschritt_mit_Umschalt_ein_Zehntel_Millimeter(double grid, bool fine, double expected)
    {
        Assert.Equal(expected, DesignerGeometry.NudgeStep(grid, fine));
    }

    [Fact]
    public void Pfeiltasten_addieren_sich_ohne_Rundungsfehler()
    {
        double x = 0;
        for (int i = 0; i < 7; i++) x = DesignerGeometry.Clean(x + DesignerGeometry.NudgeStep(1, fine: true));
        Assert.Equal(0.7, x);
        for (int i = 0; i < 3; i++) x = DesignerGeometry.Clean(x - DesignerGeometry.NudgeStep(2.5, fine: false));
        Assert.Equal(-6.8, x);
    }

    [Fact]
    public void Ausrichten_an_einem_Bezugsrechteck()
    {
        var rects = new List<RectMm> { new(10, 5, 20, 10), new(40, 20, 10, 30) };
        var reference = RectMm.Union(rects);
        Assert.Equal(new RectMm(10, 5, 40, 45), reference);

        Assert.Equal([(0.0, 0.0), (-30.0, 0.0)], DesignerGeometry.Align(rects, reference, AlignMode.Left));
        Assert.Equal([(20.0, 0.0), (0.0, 0.0)], DesignerGeometry.Align(rects, reference, AlignMode.Right));
        Assert.Equal([(10.0, 0.0), (-15.0, 0.0)], DesignerGeometry.Align(rects, reference, AlignMode.CenterHorizontal));
        Assert.Equal([(0.0, 0.0), (0.0, -15.0)], DesignerGeometry.Align(rects, reference, AlignMode.Top));
        Assert.Equal([(0.0, 35.0), (0.0, 0.0)], DesignerGeometry.Align(rects, reference, AlignMode.Bottom));
        Assert.Equal([(0.0, 17.5), (0.0, -7.5)], DesignerGeometry.Align(rects, reference, AlignMode.CenterVertical));
    }

    [Fact]
    public void Treffer_trifft_das_oberste_Objekt()
    {
        var rects = new List<RectMm> { new(0, 0, 50, 50), new(10, 10, 10, 10) };
        Assert.Equal(1, DesignerGeometry.HitTest(rects, 15, 15, 0));
        Assert.Equal(0, DesignerGeometry.HitTest(rects, 30, 30, 0));
        Assert.Equal(-1, DesignerGeometry.HitTest(rects, 60, 60, 0));
        // Mit Toleranz trifft man auch knapp daneben (dünne Linien)
        Assert.Equal(-1, DesignerGeometry.HitTest([new RectMm(0, 10, 30, 0.2)], 5, 10.8, 0));
        Assert.Equal(0, DesignerGeometry.HitTest([new RectMm(0, 10, 30, 0.2)], 5, 10.8, 1));
    }

    [Fact]
    public void Ungefuellte_Rechtecke_und_Ellipsen_trifft_man_nur_am_Strich()
    {
        // Rahmen 0/0 100 × 50 (Strich 0,4), darin ein Text bei 10/10 20 × 5
        var border = new RectangleItem { WidthMm = 100, HeightMm = 50, ThicknessMm = 0.4 };
        var shapes = new List<HitShape> { HitShape.For(border, new RectMm(0, 0, 100, 50)), HitShape.For(new TextItem(), new RectMm(10, 10, 20, 5)) };
        Assert.Equal(HitKind.RectangleOutline, shapes[0].Kind);
        Assert.Equal(-1, DesignerGeometry.HitTest(shapes, 60, 40, 0.5));  // leer im Rahmen: nichts
        Assert.Equal(1, DesignerGeometry.HitTest(shapes, 15, 12, 0.5));   // der Text im Rahmen
        Assert.Equal(0, DesignerGeometry.HitTest(shapes, 50, 0.2, 0));    // auf dem Strich
        Assert.Equal(0, DesignerGeometry.HitTest(shapes, 50, 0.8, 0.5));  // knapp innen (Toleranz)
        Assert.Equal(0, DesignerGeometry.HitTest(shapes, 100.3, 25, 0.5)); // knapp außen (Toleranz)
        Assert.Equal(-1, DesignerGeometry.HitTest(shapes, 50, 1.2, 0.5));
        Assert.Equal(-1, DesignerGeometry.HitTest(shapes, 101, 25, 0.5));

        // Abgerundet: in der Ecke außerhalb der Rundung trifft man nicht
        border.Rounding = RectangleItem.MaxRounding; // Radius = halbe kleinere Kante = 25
        var round = HitShape.For(border, new RectMm(0, 0, 100, 50));
        Assert.Equal(25, round.RadiusMm, 6);
        Assert.False(round.Contains(1, 1, 0.5));
        Assert.True(round.Contains(25, 0.2, 0.5));
        double d = 25 - 25 / Math.Sqrt(2); // Punkt auf der Rundung unter 45°
        Assert.True(round.Contains(d + 0.1, d + 0.1, 0.5));

        // Gefüllt und invertiert-gefüllt: überall
        Assert.True(HitShape.For(new RectangleItem { Filled = true }, new RectMm(0, 0, 100, 50)).Contains(60, 40, 0));
        Assert.True(HitShape.For(new RectangleItem { Filled = true, Inverted = true }, new RectMm(0, 0, 100, 50)).Contains(60, 40, 0));
        // Strich so dick wie die halbe Kante: wie gefüllt
        Assert.True(HitShape.For(new RectangleItem { ThicknessMm = 5 }, new RectMm(0, 0, 10, 10)).Contains(5, 5, 0));

        // Ellipse 0/0 40 × 20 (Strich 1): Rand ja, Mitte nein, Ecke des Rechtecks nein
        var ellipse = HitShape.For(new EllipseItem { ThicknessMm = 1 }, new RectMm(0, 0, 40, 20));
        Assert.Equal(HitKind.EllipseOutline, ellipse.Kind);
        Assert.True(ellipse.Contains(20, 0.5, 0.3));
        Assert.True(ellipse.Contains(0.5, 10, 0.3));
        Assert.True(ellipse.Contains(39.8, 10, 0.3));
        Assert.False(ellipse.Contains(20, 10, 0.3));
        Assert.False(ellipse.Contains(1, 1, 0.3));
        Assert.True(HitShape.For(new EllipseItem { Filled = true }, new RectMm(0, 0, 40, 20)).Contains(20, 10, 0));
        // Linien, Text, Barcodes, Bilder: das ganze Rechteck
        Assert.Equal(HitKind.Area, HitShape.For(new LineItem(), new RectMm(0, 0, 40, 1)).Kind);
    }

    [Fact]
    public void Treffer_bei_Drehung_nutzt_das_gedrehte_Rechteck()
    {
        // Ein 40 × 5 mm großes Rechteck, um 90° gedreht: es steht senkrecht, 5 × 40 mm ab (10, 10)
        var document = new LabelDocument { Setup = new LabelSetup { Dpi = 300 } };
        var rect = new RectangleItem { X = 10, Y = 10, WidthMm = 40, HeightMm = 5, Rotation = Rotation.R90 };
        document.Items.Add(rect);
        var analysis = DesignerAnalysis.Create(document, new FixedClock(DateTimeOffset.UnixEpoch));
        var bounds = analysis.For(rect)!.BoundsMm;
        Assert.Equal(5, bounds.Width, 1);
        Assert.Equal(40, bounds.Height, 1);
        var rects = analysis.Items.Select(i => i.BoundsMm).ToList();
        Assert.Equal(0, DesignerGeometry.HitTest(rects, 12, 45, 0));  // unten im gedrehten Objekt
        Assert.Equal(-1, DesignerGeometry.HitTest(rects, 45, 12, 0)); // dort läge es ungedreht

        rect.Rotation = Rotation.R180;
        rects = DesignerAnalysis.Create(document, new FixedClock(DateTimeOffset.UnixEpoch)).Items.Select(i => i.BoundsMm).ToList();
        Assert.Equal(0, DesignerGeometry.HitTest(rects, 45, 12, 0));
        Assert.Equal(-1, DesignerGeometry.HitTest(rects, 12, 45, 0));
    }

    [Fact]
    public void Rahmenauswahl_nimmt_nur_ganz_umschlossene_Objekte()
    {
        var rects = new List<RectMm> { new(10, 10, 10, 10), new(15, 15, 30, 5), new(60, 60, 5, 5) };
        var frame = RectMm.FromCorners(50, 50, 5, 5); // von unten rechts nach oben links gezogen
        Assert.Equal(new RectMm(5, 5, 45, 45), frame);
        Assert.Equal([0, 1], DesignerGeometry.FrameSelect(rects, frame));
        Assert.Equal([0], DesignerGeometry.FrameSelect(rects, new RectMm(0, 0, 25, 25)));
        Assert.Empty(DesignerGeometry.FrameSelect(rects, new RectMm(11, 11, 100, 2)));
    }

    [Fact]
    public void Nach_vorn_und_nach_hinten_einen_Schritt()
    {
        string[] items = ["a", "b", "c", "d"];
        Assert.Equal(["a", "c", "b", "d"], DesignerGeometry.MoveInOrder(items, s => s == "b", forward: true));
        Assert.Equal(["b", "a", "c", "d"], DesignerGeometry.MoveInOrder(items, s => s == "b", forward: false));
        // Ganz vorn bzw. hinten bleibt es
        Assert.Equal(items, DesignerGeometry.MoveInOrder(items, s => s == "d", forward: true));
        Assert.Equal(items, DesignerGeometry.MoveInOrder(items, s => s == "a", forward: false));
        // Mehrere gewählte behalten ihre Reihenfolge
        Assert.Equal(["c", "a", "b", "d"], DesignerGeometry.MoveInOrder(items, s => s is "a" or "b", forward: true));
        Assert.Equal(["a", "c", "d", "b"], DesignerGeometry.MoveInOrder(items, s => s is "c" or "d", forward: false));
    }

    [Fact]
    public void Drehen_um_die_Mitte_tauscht_Breite_und_Hoehe()
    {
        var (x, y) = DesignerGeometry.RotateAboutCenter(new RectMm(10, 20, 30, 10));
        Assert.Equal((20.0, 10.0), (x, y)); // Mitte (25, 25), danach 10 × 30
    }

    [Fact]
    public void Griffe_aendern_die_Groesse_mit_Fang_und_Mindestgroesse()
    {
        var start = new RectMm(10, 10, 20, 10);
        Assert.Equal(new RectMm(10, 10, 25, 10), DesignerGeometry.Resize(start, ResizeHandle.Right, 4.6, 99, 1));
        var free = DesignerGeometry.Resize(start, ResizeHandle.Right, 4.6, 0, 0);
        Assert.Equal((10.0, 10.0, 10.0), (free.X, free.Y, free.Height));
        Assert.Equal(24.6, free.Width, 9);
        Assert.Equal(new RectMm(7, 8, 23, 12), DesignerGeometry.Resize(start, ResizeHandle.TopLeft, -3.2, -1.9, 1));
        // Über die gegenüberliegende Kante hinaus: bleibt mindestens 0,1 mm
        var tiny = DesignerGeometry.Resize(start, ResizeHandle.Bottom, 0, -50, 1);
        Assert.Equal(10, tiny.Y);
        Assert.Equal(DesignerGeometry.MinSizeMm, tiny.Height, 6);
    }
}
