// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

// B4: Objekte in Tabellenzellen
public sealed partial class LabelArrangement
{
    /// <summary>Zellen einer Tabelle: Ursprung des Behälters (innerhalb des Innenabstands) und die angeordneten Objekte.</summary>
    private sealed partial class Node
    {
        public List<(int X, int Y, List<Node> Nodes)>? Cells { get; set; }
    }

    private sealed partial class Context
    {
        /// <summary>Ordnet die Objekte der Zellen einer Tabelle an – jede Zelle ist ein Behälter in der Größe ihres Innenraums.</summary>
        private void MeasureCells(Node node, ItemDrawing drawing)
        {
            if (drawing is not TableDrawing table || node.Error is not null) return;
            var cells = new List<(int, int, List<Node>)>();
            foreach (var cell in table.Cells)
            {
                if (cell.Item is not { } content) continue;
                cells.Add((cell.Inner.X, cell.Inner.Y, ArrangeContainer([content], cell.Inner.Width, cell.Inner.Height)));
            }
            node.Cells = cells;
        }

        /// <summary>Hängt die Objekte der Zellen nach der Tabelle an (sie liegen über ihren Linien).</summary>
        private void FlattenCells(Node node, DotRect bounds, int depth, bool printed, string? error, RenderTarget target, List<PlacedItem> placed)
        {
            if (node.Cells is not { } cells || error is not null) return;
            foreach (var (x, y, nodes) in cells)
                foreach (var child in nodes)
                    Flatten(child, bounds.X + x, bounds.Y + y, depth + 1, printed, null, target, placed, node.Item);
        }
    }
}
