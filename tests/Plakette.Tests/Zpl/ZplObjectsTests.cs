// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Zpl;

namespace Plakette.Tests.Zpl;

/// <summary>ZPL der Objekte von B4 (Golden Files <c>b4_*.zpl</c>): Formen nativ und als Grafik, Tabelle.</summary>
public sealed class ZplObjectsTests
{
    private static string Write(params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 100, HeightMm = 60 } };
        for (int i = 0; i < items.Length; i++) items[i].Id = "b4" + i.ToString("x6", System.Globalization.CultureInfo.InvariantCulture);
        doc.Items.AddRange(items);
        return ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
    }

    [Fact]
    public void Golden_Formen_nativ()
    {
        string zpl = Write(
            new LineItem { X = 5, Y = 5, LengthMm = 30, ThicknessMm = 1 },
            new LineItem { X = 5, Y = 8, LengthMm = 30, ThicknessMm = 1, Style = LineStyle.Erase },
            new LineItem { X = 40, Y = 5, LengthMm = 20, ThicknessMm = 0.5, Angle = 45 },
            new LineItem { X = 65, Y = 5, LengthMm = 20, ThicknessMm = 0.5, Angle = 120, Color = "#FFFFFF" },
            new RectangleItem { X = 5, Y = 20, WidthMm = 20, HeightMm = 10, FillStyle = FillStyle.Erase },
            new RectangleItem { X = 30, Y = 20, WidthMm = 20, HeightMm = 10, ThicknessMm = 1, OutlineStyle = LineStyle.Erase, FillStyle = FillStyle.Solid, Rounding = 4 },
            new RectangleItem { X = 55, Y = 20, WidthMm = 20, HeightMm = 10, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid, FillColor = "#EEEEEE" },
            new EllipseItem { X = 5, Y = 35, WidthMm = 20, HeightMm = 10, FillStyle = FillStyle.Erase },
            new EllipseItem { X = 30, Y = 35, WidthMm = 10, HeightMm = 10, ThicknessMm = 1, FillStyle = FillStyle.Solid, OutlineStyle = LineStyle.Erase },
            new InverseItem { X = 50, Y = 35, WidthMm = 30, HeightMm = 10 },
            new RectangleItem { X = 80, Y = 45, WidthMm = 10, HeightMm = 10, Angle = 90, FillStyle = FillStyle.Solid, Inverted = true });
        GoldenFiles.AssertMatches("b4_shapes", zpl);
    }

    [Fact]
    public void Golden_Formen_als_Grafik()
    {
        string zpl = Write(
            new LineItem { X = 5, Y = 5, LengthMm = 20, ThicknessMm = 1, Style = LineStyle.DashDot },
            new RectangleItem { X = 5, Y = 10, WidthMm = 15, HeightMm = 10, FillStyle = FillStyle.HatchCross },
            new RectangleItem { X = 25, Y = 10, WidthMm = 15, HeightMm = 10, FillStyle = FillStyle.Gray50, OutlineStyle = LineStyle.None },
            new EllipseItem { X = 45, Y = 10, WidthMm = 15, HeightMm = 10, OutlineStyle = LineStyle.Dashed, ThicknessMm = 0.5 },
            new TableItem
            {
                X = 5, Y = 30, BorderStyle = LineStyle.DashDotDot, BorderThicknessMm = 0.5,
                Columns = [new TableColumn { WidthMm = 10 }, new TableColumn { WidthMm = 10 }],
                Rows = [new TableRow { HeightMm = 6, Cells = [new TableCell(), new TableCell()] }],
            });
        GoldenFiles.AssertMatches("b4_shapes_graphic", zpl);
    }

    [Fact]
    public void Golden_Tabelle_nativ()
    {
        var table = new TableItem
        {
            X = 65, Y = 20, CellPaddingMm = 1,
            Columns = [new TableColumn { WidthMm = 15 }, new TableColumn { WidthMm = 15 }],
            Rows =
            [
                new TableRow { HeightMm = 8, Cells = [new TableCell { ColumnSpan = 2, Item = new TextItem { Id = "kopf", Content = "Kopf", FontHeightMm = 3 } }] },
                new TableRow { HeightMm = 8, Cells = [new TableCell { Item = new TextItem { Id = "a1", Content = "A", FontHeightMm = 3 } }, new TableCell()] },
            ],
        };
        GoldenFiles.AssertMatches("b4_table", Write(table));
    }
}
