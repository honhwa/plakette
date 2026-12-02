// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;

namespace Plakette.Tests.Rendering;

/// <summary>Anordnung eines Etiketts 0.2: Ebenen, Gruppen, Sichtbarkeit, Bedingungen, Anker, relative Position, „noch nicht dargestellt“.</summary>
public sealed class LabelArrangementTests
{
    private const int Dpi = 203;

    private static int Dots(double mm) => Units.ToDots(mm, Dpi);

    private static RectangleItem Box(string id, double x = 0, double y = 0, double w = 10, double h = 5) =>
        new() { Id = id, X = x, Y = y, WidthMm = w, HeightMm = h, Filled = true };

    private static LabelDocument Document(params LabelItem[] items) => new() { Items = [.. items] };

    private static List<PlacedItem> Arrange(LabelDocument document, RenderTarget target = RenderTarget.Print, ResolvedLabel? data = null)
    {
        using var arrangement = LabelArrangement.Arrange(document, data ?? ResolvedLabel.Empty, target);
        return [.. arrangement.Items];
    }

    [Fact]
    public void Ebenen_bestimmen_die_Reihenfolge_und_den_Druck()
    {
        var document = Document(Box("a", 1).OnLayer("oben"), Box("b", 2), Box("c", 3).OnLayer("entwurf"), Box("d", 4).OnLayer("versteckt"));
        document.PrimaryLabel.MainPage.Layers =
        [
            new Layer { Id = "unten" },
            new Layer { Id = "entwurf", DesignOnly = true },
            new Layer { Id = "oben" },
            new Layer { Id = "versteckt", VisibleInDesigner = false },
        ];

        Assert.Equal(["b", "a", "d"], Arrange(document).Select(p => p.Item.Id));
        var designer = Arrange(document, RenderTarget.Designer);
        Assert.Equal(["b", "c", "a"], designer.Select(p => p.Item.Id));
        Assert.False(designer.Single(p => p.Item.Id == "c").Printed);
    }

    [Fact]
    public void Unbekannte_Ebene_ist_ein_Fehler_am_Objekt()
    {
        var document = Document(Box("a").OnLayer("fehlt"));
        var placed = Assert.Single(Arrange(document));
        Assert.Equal("Die Ebene „fehlt“ gibt es auf dieser Seite nicht.", placed.Error);
    }

    [Fact]
    public void Druckbedingung_der_Ebene()
    {
        var document = Document(Box("a").OnLayer("l"));
        document.PrimaryLabel.MainPage.Layers = [new Layer { Id = "l", PrintCondition = new LabelCondition { Left = "{Land}", Right = "DE" } }];
        document.Variables = [new PromptVariable { Name = "Land" }];

        Assert.Single(Arrange(document, data: new ResolvedLabel(new Dictionary<string, string> { ["Land"] = "DE" })));
        Assert.Empty(Arrange(document, data: new ResolvedLabel(new Dictionary<string, string> { ["Land"] = "AT" })));
        // Im Designer gilt die Druckbedingung nicht
        Assert.Single(Arrange(document, RenderTarget.Designer, new ResolvedLabel(new Dictionary<string, string> { ["Land"] = "AT" })));
    }

    [Fact]
    public void Sichtbar_druckbar_und_Bedingung_am_Objekt()
    {
        var hidden = Box("h");
        hidden.Visible = false;
        var noPrint = Box("n");
        noPrint.Printable = false;
        var conditional = Box("c");
        conditional.Condition = new LabelCondition { Left = "{V}", Operator = ConditionOperator.NotEmpty };
        var document = Document(hidden, noPrint, conditional);

        var empty = new ResolvedLabel(new Dictionary<string, string> { ["V"] = "" });
        Assert.Empty(Arrange(document, data: empty));
        Assert.Equal(["n"], Arrange(document, RenderTarget.Designer, empty).Select(p => p.Item.Id));
        Assert.Equal(["c"], Arrange(document, data: new ResolvedLabel(new Dictionary<string, string> { ["V"] = "x" })).Select(p => p.Item.Id));
    }

    [Fact]
    public void Bedingung_mit_Formel_wird_ausgewertet()
    {
        var shown = Box("a");
        shown.Condition = new LabelCondition { Formula = "1 = 1" };
        var hidden = Box("b");
        hidden.Condition = new LabelCondition { Formula = "UND(WAHR; 2 > 3)" };
        var broken = Box("c");
        broken.Condition = new LabelCondition { Formula = "1 +" };
        var placed = Arrange(Document(shown, hidden, broken));
        Assert.Equal(["a", "c"], placed.Select(p => p.Item.Id));
        Assert.Null(placed[0].Error);
        Assert.Equal("Die Formel endet zu früh (eine Klammer oder ein Argument fehlt).", placed[1].Error);
    }

    [Theory]
    [InlineData(AnchorPoint.TopLeft, 0, 0)]
    [InlineData(AnchorPoint.Center, 1, 1)]
    [InlineData(AnchorPoint.BottomRight, 2, 2)]
    [InlineData(AnchorPoint.TopCenter, 1, 0)]
    public void Ankerpunkt_liegt_bei_X_und_Y(AnchorPoint anchor, int fx, int fy)
    {
        var box = Box("a", 30, 20, 10, 6);
        box.Anchor = anchor;
        var bounds = Assert.Single(Arrange(Document(box))).Bounds;
        Assert.Equal(Dots(30) - fx * Dots(10) / 2, bounds.X);
        Assert.Equal(Dots(20) - fy * Dots(6) / 2, bounds.Y);
        Assert.Equal(bounds, LabelLayout.Measure(box, "", Dpi).Bounds);
    }

    [Fact]
    public void Relative_Position_am_Etikettrand_und_an_Objekten()
    {
        var first = Box("a", 5, 5, 10, 5);
        var right = Box("b", 0, 0, 4, 4);
        right.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "a", Edge = HorizontalEdge.Right, OffsetMm = 2 };
        right.RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "A", Edge = VerticalEdge.Top };
        var corner = Box("c", 0, 0, 6, 6);
        corner.Anchor = AnchorPoint.BottomRight;
        corner.RelativeX = new HorizontalPlacement { Edge = HorizontalEdge.Right, OffsetMm = -1 };
        corner.RelativeY = new VerticalPlacement { Edge = VerticalEdge.Bottom, OffsetMm = -1 };
        // Das Bezugsobjekt steht später in der Liste – die Reihenfolge spielt keine Rolle
        var document = Document(right, first, corner);

        var placed = Arrange(document).ToDictionary(p => p.Item.Id);
        Assert.Equal(placed["a"].Bounds.Right + Dots(2), placed["b"].Bounds.X);
        Assert.Equal(placed["a"].Bounds.Y, placed["b"].Bounds.Y);
        Assert.Equal(Dots(100) - Dots(1), placed["c"].Bounds.Right);
        Assert.Equal(Dots(50) - Dots(1), placed["c"].Bounds.Bottom);
        Assert.All(placed.Values, p => Assert.Null(p.Error));
    }

    [Fact]
    public void Wachsender_Text_bleibt_zentriert()
    {
        var text = new TextItem { Id = "t", X = 50, Y = 10, Anchor = AnchorPoint.TopCenter, Content = "{T}" };
        var document = Document(text);
        document.Variables = [new PromptVariable { Name = "T" }];

        int Center(string value)
        {
            var bounds = Assert.Single(Arrange(document, data: new ResolvedLabel(new Dictionary<string, string> { ["T"] = value }))).Bounds;
            return bounds.X + bounds.Width / 2;
        }

        Assert.InRange(Math.Abs(Center("AB") - Center("ABCDEFGHIJ")), 0, 1);
        Assert.InRange(Math.Abs(Center("AB") - Dots(50)), 0, 1);
    }

    [Fact]
    public void Unsichtbares_Bezugsobjekt_faellt_aus_der_Kette()
    {
        var anchorBox = Box("a", 10, 10, 10, 5);
        var hidden = Box("h", 0, 0, 3, 3);
        hidden.Visible = false;
        hidden.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "a", Edge = HorizontalEdge.Right, OffsetMm = 1 };
        var follower = Box("f", 0, 0, 3, 3);
        follower.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "h", Edge = HorizontalEdge.Right, OffsetMm = 5 };

        var placed = Arrange(Document(anchorBox, hidden, follower)).ToDictionary(p => p.Item.Id);

        Assert.False(placed.ContainsKey("h"));
        // „f“ tritt an die Stelle von „h“: rechts von „a“ mit dem Abstand von „h“
        Assert.Equal(placed["a"].Bounds.Right + Dots(1), placed["f"].Bounds.X);
    }

    [Fact]
    public void Nicht_druckbares_Bezugsobjekt_bleibt_Bezug()
    {
        var reference = Box("a", 10, 10, 10, 5);
        reference.Printable = false;
        var follower = Box("f");
        follower.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "a", Edge = HorizontalEdge.Right };

        var placed = Assert.Single(Arrange(Document(reference, follower)));
        Assert.Equal(Dots(10) + Dots(10), placed.Bounds.X);
    }

    [Fact]
    public void Kreise_und_fehlende_Bezuege_sind_Fehler_am_Objekt()
    {
        var a = Box("a", 1);
        a.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "b" };
        var b = Box("b", 2);
        b.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "a" };
        var self = Box("s", 3);
        self.RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "s" };
        var lost = Box("l", 4);
        lost.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "gibtsnicht" };

        var placed = Arrange(Document(a, b, self, lost)).ToDictionary(p => p.Item.Id);

        Assert.StartsWith("Die relative Position bildet einen Kreis", placed["a"].Error);
        Assert.StartsWith("Die relative Position bildet einen Kreis", placed["b"].Error);
        Assert.StartsWith("Die relative Position bildet einen Kreis", placed["s"].Error);
        Assert.Equal("Das Bezugsobjekt „gibtsnicht“ der relativen Position gibt es auf dieser Seite bzw. in dieser Gruppe nicht.", placed["l"].Error);
    }

    [Fact]
    public void Gruppen_werden_aufgeloest_und_verschachtelt_verschoben()
    {
        var inner = new GroupItem { Id = "g2", X = 5, Y = 5, Items = [Box("c", 1, 1, 2, 2)] };
        var group = new GroupItem { Id = "g1", X = 20, Y = 10, Items = [Box("a", 0, 0, 4, 4), inner] };
        var placed = Arrange(Document(group)).ToDictionary(p => p.Item.Id);

        Assert.Equal(["a", "c"], placed.Keys.Order());
        Assert.Equal((Dots(20), Dots(10)), (placed["a"].Bounds.X, placed["a"].Bounds.Y));
        Assert.Equal((Dots(20) + Dots(5) + Dots(1), Dots(10) + Dots(5) + Dots(1)), (placed["c"].Bounds.X, placed["c"].Bounds.Y));
        Assert.Equal([0, 0], new[] { placed["a"].Depth - 1, placed["c"].Depth - 2 });

        // Die Gruppe für sich gemessen (Designer): Rechteck der Kinder
        var bounds = LabelLayout.Measure(group, "", Dpi).Bounds;
        Assert.Equal((Dots(20), Dots(10)), (bounds.X, bounds.Y));
        Assert.Equal(placed["c"].Bounds.Right, bounds.Right);
    }

    [Fact]
    public void Gruppe_selbst_ist_relativ_positioniert()
    {
        // Kapitel 14 OB-036: Die Gruppe hängt mit ihrem Ankerpunkt (oben rechts am Rahmen) 2 mm vor dem rechten Etikettrand
        // und 3 mm unter einem anderen Objekt; ihre Kinder wandern mit
        var above = Box("o", 10, 4, 20, 6);
        var group = new GroupItem
        {
            Id = "g", WidthMm = 20, HeightMm = 8, Anchor = AnchorPoint.TopRight,
            RelativeX = new HorizontalPlacement { Edge = HorizontalEdge.Right, OffsetMm = -2 },
            RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = "o", Edge = VerticalEdge.Bottom, OffsetMm = 3 },
            Items = [Box("a", 0, 0, 20, 8)],
        };
        var placed = Arrange(Document(above, group)).ToDictionary(p => p.Item.Id);

        Assert.InRange(placed["a"].Bounds.Right - (Dots(100) - Dots(2)), -1, 1);
        Assert.InRange(placed["a"].Bounds.Y - (placed["o"].Bounds.Bottom + Dots(3)), -1, 1);
        Assert.All(placed.Values, p => Assert.Null(p.Error));
    }

    [Fact]
    public void Gruppe_vererbt_Sichtbarkeit_und_Druckbarkeit()
    {
        var hidden = new GroupItem { Id = "g", Visible = false, Items = [Box("a")] };
        var noPrint = new GroupItem { Id = "n", Printable = false, Items = [Box("b")] };
        Assert.Empty(Arrange(Document(hidden, noPrint)));
        var designer = Assert.Single(Arrange(Document(hidden, noPrint), RenderTarget.Designer));
        Assert.Equal(("b", false), (designer.Item.Id, designer.Printed));
    }

    public static TheoryData<LabelItem, string> NotYetShown() => new()
    {
        { new TextItem { PrinterFont = "P" }, "Die Druckerschrift „P“ wird in dieser Version noch nicht dargestellt." },
        { new ArcTextItem { PrinterFont = "D" }, "Die Eigenschaft „printerFont“ wird in dieser Version noch nicht dargestellt." },
        // B6: ohne öffentliche Kodierung bzw. ohne Erzeugung in der Bibliothek
        { new BarcodeItem { Symbology = Symbology.CodablockF, Content = "123" }, "Der Barcode-Typ „Codablock F“ wird in dieser Version noch nicht dargestellt." },
        { new BarcodeItem { Symbology = Symbology.Gs1DataBar, DataBarType = DataBarType.Ean13Composite, Content = "590123412345" }, "Die Eigenschaft „dataBarType“ wird in dieser Version noch nicht dargestellt." },
        { new BarcodeItem { Composite = CompositeComponent.CcA }, "Die Eigenschaft „composite“ wird in dieser Version noch nicht dargestellt." },
        { new BarcodeItem { Symbology = Symbology.MicroPdf417, MicroPdfEmulation = true }, "Die Eigenschaft „microPdfEmulation“ wird in dieser Version noch nicht dargestellt." },
        { new BarcodeItem { AztecMenu = true }, "Die Eigenschaft „aztecMenu“ wird in dieser Version noch nicht dargestellt." },
    };

    [Theory]
    [MemberData(nameof(NotYetShown))]
    public void Was_noch_nicht_dargestellt_wird_ist_ein_Fehler_am_Objekt(LabelItem item, string expected)
    {
        var placed = Assert.Single(Arrange(Document(item)));
        Assert.Equal(expected, placed.Error);
        Assert.Equal(expected, LabelLayout.Measure(item, "", Dpi).Error);
    }

    [Fact]
    public void Vorlagenbild_wird_nie_gedruckt()
    {
        var document = Document(new TracingImageItem { Id = "v" });
        Assert.Empty(Arrange(document));
        var designer = Assert.Single(Arrange(document, RenderTarget.Designer));
        Assert.False(designer.Printed);
    }

    [Fact]
    public void Renderer_zeichnet_nur_Druckbares_und_markiert_Fehler()
    {
        var hidden = Box("h", 0, 0, 10, 10);
        hidden.Printable = false;
        var document = Document(hidden);
        using var print = LabelRenderer.Render(document, ResolvedLabel.Empty, new RenderOptions());
        Assert.Equal(SkiaSharp.SKColors.White, print.GetPixel(Dots(5), Dots(5)));
        using var design = LabelRenderer.Render(document, ResolvedLabel.Empty, new RenderOptions { Target = RenderTarget.Designer });
        Assert.Equal(SkiaSharp.SKColors.Black, design.GetPixel(Dots(5), Dots(5)));
    }
}

/// <summary>Kurzschreibweise „Objekt auf Ebene“ für die Tests.</summary>
internal static class LayerTestExtensions
{
    public static T OnLayer<T>(this T item, string layerId) where T : LabelItem
    {
        item.LayerId = layerId;
        return item;
    }
}
