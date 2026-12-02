// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;

namespace Plakette.Tests.Rendering;

/// <summary>Anordnung für den Designer (B2): beliebige Seiten, Knoten samt Gruppen, berechnete Lage des Ankerpunkts.</summary>
public sealed class LabelArrangementNodesTests
{
    private const int Dpi = 203;

    private static int Dots(double mm) => Units.ToDots(mm, Dpi);

    private static RectangleItem Box(string id, double x = 0, double y = 0, double w = 10, double h = 5) =>
        new() { Id = id, X = x, Y = y, WidthMm = w, HeightMm = h, Filled = true };

    [Fact]
    public void Knoten_enthalten_Gruppen_vor_ihren_Kindern_mit_absoluter_Lage()
    {
        var group = new GroupItem { Id = "g", X = 20, Y = 10, WidthMm = 30, HeightMm = 20, Items = [Box("a", 0, 0), Box("b", 15, 10)] };
        var document = new LabelDocument { Items = [Box("x", 1, 1), group] };
        using var arrangement = LabelArrangement.Arrange(document, ResolvedLabel.Empty, RenderTarget.Designer);
        Assert.Equal(["x", "g", "a", "b"], arrangement.Nodes.Select(n => n.Item.Id));
        Assert.Equal(["x", "a", "b"], arrangement.Items.Select(p => p.Item.Id)); // gezeichnet werden nur die Blätter
        var g = arrangement.Nodes[1];
        Assert.Null(g.Parent);
        Assert.Equal(0, g.Depth);
        Assert.Equal(Dots(20), g.Bounds.X);
        Assert.Equal((Dots(30), Dots(20)), (g.Width, g.Height)); // Rahmen der Gruppe
        var b = arrangement.Nodes[3];
        Assert.Same(group, b.Parent);
        Assert.Equal(1, b.Depth);
        Assert.Equal(Dots(20) + Dots(15), b.Bounds.X);
        Assert.Equal((Dots(15), Dots(10)), (b.AnchorX, b.AnchorY)); // Ankerpunkt im Behälter
    }

    [Fact]
    public void Berechnete_Lage_der_relativen_Position_steht_im_Knoten()
    {
        var a = Box("a", 10, 5, 20, 5);
        var b = Box("b", 99, 99, 5, 5);
        b.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "a", Edge = HorizontalEdge.Right, OffsetMm = 2 };
        b.RelativeY = new VerticalPlacement { Reference = PositionReference.Label, Edge = VerticalEdge.Bottom, OffsetMm = -10 };
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 100, HeightMm = 50 }, Items = [a, b] };
        using var arrangement = LabelArrangement.Arrange(document, ResolvedLabel.Empty, RenderTarget.Designer);
        var node = arrangement.Nodes.Single(n => n.Item.Id == "b");
        Assert.Equal(Dots(10) + Dots(20) + Dots(2), node.AnchorX);
        Assert.Equal(Dots(50) - Dots(10), node.AnchorY);
        Assert.Equal(node.AnchorX, node.Bounds.X);
    }

    [Fact]
    public void Andere_Seiten_und_Etiketten_werden_angeordnet_mit_eigener_Hoehe()
    {
        var label = new LabelDefinition { Setup = new LabelSetup { WidthMm = 80, HeightMm = 40 } };
        var back = new LabelPage { Id = "back", Side = PageSide.Back, Items = [Box("r", 0, 0)] };
        var footer = new LabelPage { Id = "fuss", Role = PageRole.Footer, HeightMm = 10, Items = [Box("f", 0, 0)] };
        footer.Items[0].RelativeY = new VerticalPlacement { Reference = PositionReference.Label, Edge = VerticalEdge.Bottom, OffsetMm = -5 };
        label.Pages.Add(back);
        label.Pages.Add(footer);
        using (var arrangement = LabelArrangement.Arrange(label, back, ResolvedLabel.Empty, RenderTarget.Print))
            Assert.Equal("r", Assert.Single(arrangement.Items).Item.Id);
        using (var arrangement = LabelArrangement.Arrange(label, footer, ResolvedLabel.Empty, RenderTarget.Print))
            Assert.Equal(Dots(10) - Dots(5), Assert.Single(arrangement.Items).Bounds.Y); // Rand = Höhe der Seite
        // Die alte Form ordnet weiter die Hauptseite des ersten Etiketts an
        using var main = LabelArrangement.Arrange(new LabelDocument { Labels = [label] }, ResolvedLabel.Empty, RenderTarget.Print);
        Assert.Empty(main.Items);
    }

    [Fact]
    public void Reihenfolge_im_Baum_ist_Reihenfolge_im_ZPL_und_Entwurfsebenen_fehlen()
    {
        // Ebenen von unten nach oben; die Liste der Seite ist gemischt
        var document = new LabelDocument { Setup = new LabelSetup { WidthMm = 60, HeightMm = 30 } };
        var page = document.PrimaryLabel.MainPage;
        page.Layers = [new Layer { Id = "unten" }, new Layer { Id = "entwurf", DesignOnly = true }, new Layer { Id = "oben" }];
        page.Items = [Box("o1", 1).OnLayer("oben"), Box("u1", 2).OnLayer("unten"), Box("e1", 3).OnLayer("entwurf"), Box("u2", 4).OnLayer("unten"), Box("o2", 5).OnLayer("oben")];
        using var print = LabelArrangement.Arrange(document, ResolvedLabel.Empty, RenderTarget.Print);
        Assert.Equal(["u1", "u2", "o1", "o2"], print.Items.Select(p => p.Item.Id));
        var zpl = Core.Zpl.ZplWriter.Write(document, ResolvedLabel.Empty, 1);
        int Position(double xMm) => zpl.IndexOf("^FO" + Dots(xMm) + ",", StringComparison.Ordinal);
        Assert.True(Position(2) < Position(4) && Position(4) < Position(1) && Position(1) < Position(5));
        Assert.Equal(-1, Position(3)); // nur Entwurf: nie im ZPL
        using var designer = LabelArrangement.Arrange(document, ResolvedLabel.Empty, RenderTarget.Designer);
        Assert.Equal(["u1", "u2", "e1", "o1", "o2"], designer.Items.Select(p => p.Item.Id));
        Assert.False(designer.Items.Single(p => p.Item.Id == "e1").Printed);
    }
}
