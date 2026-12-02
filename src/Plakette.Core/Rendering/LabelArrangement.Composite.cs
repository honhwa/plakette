// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

// Gedrehte und beschnittene Gruppen und Tabellen (R1-Rest zu B2/B4): die Teile als ein Bild (CompositeDrawing)
public sealed partial class LabelArrangement
{
    private sealed partial class Node
    {
        /// <summary>Bild einer gedrehten bzw. beschnittenen Gruppe oder Tabelle; null = Kinder bzw. Zellen einzeln.</summary>
        public CompositeDrawing? Composite { get; set; }

        /// <summary>Gruppe: das ungedrehte Rechteck des Bildes in ihren Koordinaten (Rahmen und Kinder).</summary>
        public DotRect CompositeRect { get; set; }
    }

    /// <summary>Anfang eines Rechtecks der Länge <paramref name="extent"/> mit derselben Mitte wie <paramref name="start"/> … + <paramref name="length"/>.</summary>
    private static int CenteredStart(int start, int length, int extent) =>
        (int)Math.Round(start + length / 2.0 - extent / 2.0, MidpointRounding.AwayFromZero);

    /// <summary>Wird eine Gruppe bzw. Tabelle als ein Bild gezeichnet (Drehwinkel nicht 0 oder Beschnitt)?</summary>
    internal static bool IsComposite(LabelItem item) =>
        item is GroupItem or TableItem && (ItemGeometry.NormalizeAngle(item.Angle) != 0 || ClipDrawing.Applies(item));

    private sealed partial class Context
    {
        /// <summary>
        /// Macht aus einer gedrehten bzw. beschnittenen Gruppe oder Tabelle ein Bild: Gruppe = Rahmen und Kinder (ungedreht
        /// in ihren Koordinaten), Tabelle = Linien und Zellen. Größe nach der Drehung wie bei jedem Objekt.
        /// </summary>
        private void MakeComposite(Node node)
        {
            var item = node.Item;
            if (node.Error is not null || !IsComposite(item)) return;
            CompositeDrawing composite;
            int offsetX = 0, offsetY = 0;
            if (item is GroupItem)
            {
                var rect = node.ChildUnion;
                if (node.FrameWidth > 0 && node.FrameHeight > 0) rect = rect.IsEmpty ? new DotRect(0, 0, node.FrameWidth, node.FrameHeight) : rect.Union(new DotRect(0, 0, node.FrameWidth, node.FrameHeight));
                if (rect.IsEmpty) rect = new DotRect(0, 0, 1, 1);
                node.CompositeRect = rect;
                composite = new CompositeDrawing(rect.Width, rect.Height);
                // Der Beschnitt gilt in den Koordinaten der Gruppe (Ursprung des Rahmens)
                (offsetX, offsetY) = (-rect.X, -rect.Y);
            }
            else
            {
                if (node.Drawing is not { } table) return;
                composite = new CompositeDrawing(table.Width, table.Height, table);
            }
            node.Composite = composite;
            ItemDrawing drawing = ClipDrawing.Applies(item) ? new ClipDrawing(composite, item.Clip!, dpi, offsetX, offsetY) : composite;
            Drawings.Add(drawing);
            node.Drawing = drawing;
            (node.Width, node.Height) = LabelLayout.RotatedSize(item.Angle, composite.Width, composite.Height);
        }

        /// <summary>
        /// Legt die Teile eines Bildes (Kinder bzw. Zellen in seinen Koordinaten) und hängt das Objekt als eines an die
        /// Liste. Die Teile bekommen im Designer ihr gedrehtes umschließendes Rechteck auf dem Etikett. false = kein Bild.
        /// </summary>
        private bool FlattenComposite(Node node, DotRect bounds, int depth, bool printed, string? error, RenderTarget target, List<PlacedItem> placed)
        {
            if (node.Composite is not { } composite || error is not null) return false;
            var parts = new List<PlacedItem>();
            int firstArranged = Arranged.Count;
            if (node.Children is { } children)
            {
                foreach (var child in children)
                    Flatten(child, -node.CompositeRect.X, -node.CompositeRect.Y, depth + 1, printed, null, target, parts, node.Item);
            }
            else
            {
                FlattenCells(node, new DotRect(0, 0, composite.Width, composite.Height), depth, printed, null, target, parts);
            }
            composite.SetParts(parts);
            // Rechtecke der Teile für Auswahl und Objektbaum: wie die Zeichnung gedreht und auf das Etikett gesetzt
            for (int i = firstArranged; i < Arranged.Count; i++)
            {
                var a = Arranged[i];
                Arranged[i] = new ArrangedNode(a.Item, a.Parent, a.Depth, Transform(a.Bounds, composite, node.Item.Angle, bounds), a.AnchorX, a.AnchorY,
                    a.Printed, a.Error, a.Width, a.Height);
            }
            placed.Add(new PlacedItem(node.Item, bounds, node.Content, null, printed, depth, node.Drawing));
            return true;
        }

        /// <summary>Rechteck im Bild → umschließendes Rechteck auf dem Etikett (Drehung um die Mitte wie im Renderer).</summary>
        private static DotRect Transform(DotRect rect, CompositeDrawing composite, double angle, DotRect bounds)
        {
            double radians = ItemGeometry.NormalizeAngle(angle) * Math.PI / 180;
            double cos = Math.Cos(radians), sin = Math.Sin(radians);
            double cx = bounds.X + bounds.Width / 2.0, cy = bounds.Y + bounds.Height / 2.0;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var (px, py) in new[] { (rect.X, rect.Y), (rect.Right, rect.Y), (rect.X, rect.Bottom), (rect.Right, rect.Bottom) })
            {
                double dx = px - composite.Width / 2.0, dy = py - composite.Height / 2.0;
                double x = cx + dx * cos - dy * sin, y = cy + dx * sin + dy * cos;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
            int left = (int)Math.Floor(minX + 1e-9), top = (int)Math.Floor(minY + 1e-9);
            return new DotRect(left, top, Math.Max(0, (int)Math.Ceiling(maxX - 1e-9) - left), Math.Max(0, (int)Math.Ceiling(maxY - 1e-9) - top));
        }
    }
}
