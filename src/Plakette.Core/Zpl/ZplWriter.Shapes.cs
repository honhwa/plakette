// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

// B4: ZPL der Formen (Linie, Rechteck, Ellipse, Invertierungsfläche, Polygon), von formatiertem Text, Text auf Bogen, von Symbol und Tabelle sowie die freie Drehung jeder Objektart
public static partial class ZplWriter
{
    /// <summary>Größte Kante von <c>^GE</c>/<c>^GC</c> laut ZPL-Referenz.</summary>
    private const int MaxEllipseDots = 4095;

    private sealed partial class BlockWriter
    {
        /// <summary>
        /// Felder eines Objekts von B4 bzw. eines frei gedrehten Objekts (beliebige Art, als Grafik); null = zuständig ist
        /// <c>Field</c>. Nativ, wo der Druckerbefehl genau die Vorschau druckt:
        /// <list type="bullet">
        /// <item>Linie durchgezogen oder „Löschen“ (weiß): <c>^GB</c> in Vierteldrehungen, schräg ab 30° Neigung
        /// <c>^GD</c>; andere Stricharten als Grafik.</item>
        /// <item>Rechteck und Ellipse mit Umriss und Füllung aus „keine“, „voll“, „Löschen“: Füllung und Umriss je ein
        /// <c>^GB</c> bzw. <c>^GE</c>/<c>^GC</c> (Farbe <c>B</c> oder <c>W</c>); Muster und unterbrochene Umrisse als
        /// Grafik.</item>
        /// <item>Invertierungsfläche: gefülltes <c>^GB</c> mit <c>^FR</c>.</item>
        /// <item>Tabelle: Rahmen und Linien je ein <c>^GB</c>; die Objekte der Zellen sind eigene Felder.</item>
        /// <item>Polygon, Pfeil, formatierter Text, Text auf Bogen, Symbol: immer Grafik (<c>^GFA</c>).</item>
        /// </list>
        /// Weiße Teile eines invertierten Objekts entfallen (sie ändern unter <c>^FR</c> nichts, wie in der Vorschau).
        /// RFID- und NFC-Tags sind ein Fehler „noch nicht gedruckt“, bis der Druck sie schreibt (B10/B17).
        /// </summary>
        private string? ObjectField(PlacedItem placed, ItemDrawing drawing)
        {
            var item = placed.Item;
            // B10: RFID als ZPL (ZplWriter.Rfid.cs); NFC kodiert erst B17
            if (item is RfidTagItem rfid) return TagField(rfid);
            if (item is NfcTagItem)
                throw ItemError(item, string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Tag_NotYetPrinted, ItemKinds.DisplayName(item)));
            if (item is TracingImageItem) return "";

            bool element = item.PrintMode == PrintElementMode.AlwaysElement;
            bool free = !drawing.Prerotated && !ItemGeometry.IsQuarterTurn(item.Angle);
            bool mine = item is LineItem or RectangleItem or EllipseItem or InverseItem or PolygonItem or RichTextItem
                or ArcTextItem or SymbolItem or TableItem;
            // Andere Objektarten in Vierteldrehungen (auch „immer als Grafik“) schreibt Field
            if (!mine && !free) return null;
            // Frei gedreht kennt kein Druckerbefehl: Grafik (mit „immer Druckerelement“ ein Fehler)
            if (free || item.PrintMode == PrintElementMode.AlwaysGraphic) return GraphicField(placed, drawing, element);

            return drawing switch
            {
                LineDrawing line => LineField(placed, line),
                DiagonalLineDrawing diagonal => DiagonalField(placed, diagonal),
                RectangleDrawing rectangle => RectangleField(placed, rectangle) ?? GraphicField(placed, drawing, element),
                EllipseDrawing ellipse => EllipseField(placed, ellipse) ?? GraphicField(placed, drawing, element),
                InverseDrawing => Assemble(item, placed.Bounds.X, placed.Bounds.Y, Box(placed.Bounds.Width, placed.Bounds.Height, Math.Min(placed.Bounds.Width, placed.Bounds.Height), false, 0)),
                TableDrawing table => TableField(placed, table) ?? GraphicField(placed, drawing, element),
                _ => GraphicField(placed, drawing, element),
            };
        }

        /// <summary>Das Objekt als Grafik aus der Zeichnung der Anordnung (dieselbe wie in der Vorschau).</summary>
        private string GraphicField(PlacedItem placed, ItemDrawing drawing, bool element)
        {
            var item = placed.Item;
            if (element) throw ItemError(item, PrintStrings.Print_Zpl_ElementImpossible);
            (byte[] Bytes, int WidthBytes, int Height) bits;
            try
            {
                using var bitmap = LabelRenderer.RenderItem(item, drawing, _dpi);
                bits = MonochromeImage.FromBitmap(bitmap, GraphicThreshold, false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InsufficientMemoryException)
            {
                throw ItemError(item, ex.Message);
            }
            int total = bits.Bytes.Length;
            var body = new StringBuilder(total * 2 + 32);
            body.Append(Invariant($"^GFA,{total},{total},{bits.WidthBytes},"));
            body.Append(Convert.ToHexString(bits.Bytes));
            body.Append("^FS\n");
            return Assemble(item, placed.Bounds.X, placed.Bounds.Y, body);
        }

        /// <summary><c>^GB</c> mit Breite, Höhe, Strich, Farbe und Rundung.</summary>
        private static StringBuilder Box(int width, int height, int thickness, bool white, int rounding) =>
            new(Invariant($"^GB{width},{height},{thickness},{(white ? 'W' : 'B')},{rounding}\n^FS\n"));

        /// <summary>Breite und Höhe nach einer Vierteldrehung (bei 90°/270° vertauscht).</summary>
        private static (int Width, int Height) Turned(LabelItem item, int width, int height) =>
            LabelLayout.IsQuarterTurn(item.Rotation) ? (height, width) : (width, height);

        private string? LineField(PlacedItem placed, LineDrawing line)
        {
            var item = (LineItem)placed.Item;
            if (line.Style == LineStyle.None) return "";
            if (ShapeStyles.IsDashed(line.Style)) return GraphicField(placed, line, item.PrintMode == PrintElementMode.AlwaysElement);
            bool white = line.Style == LineStyle.Erase || ShapeStyles.IsLight(item.Color);
            if (white && item.Inverted) return "";
            var (w, h) = Turned(item, line.Width, line.Height);
            // Linie = gefülltes Rechteck: Strich = kleinere Kante
            return Assemble(item, placed.Bounds.X, placed.Bounds.Y, Box(w, h, Math.Min(w, h), white, 0));
        }

        private static string DiagonalField(PlacedItem placed, DiagonalLineDrawing diagonal)
        {
            var item = placed.Item;
            if (diagonal.IsWhite && item.Inverted) return "";
            var body = new StringBuilder(Invariant($"^GD{diagonal.Width},{diagonal.Height},{diagonal.Thickness},{(diagonal.IsWhite ? 'W' : 'B')},{(diagonal.LeftLeaning ? 'L' : 'R')}\n^FS\n"));
            return Assemble(item, placed.Bounds.X, placed.Bounds.Y, body);
        }

        private static bool Native(LineStyle outline, FillStyle fill) =>
            outline is LineStyle.None or LineStyle.Solid or LineStyle.Erase && fill is FillStyle.None or FillStyle.Solid or FillStyle.Erase;

        private static string? RectangleField(PlacedItem placed, RectangleDrawing rectangle)
        {
            var item = (RectangleItem)placed.Item;
            if (!Native(rectangle.Outline, rectangle.FillStyle)) return null;
            var (w, h) = Turned(item, rectangle.Width, rectangle.Height);
            int rounding = Math.Clamp(item.Rounding, 0, RectangleItem.MaxRounding);
            int smaller = Math.Min(w, h);
            bool outline = rectangle.Outline != LineStyle.None && rectangle.Thickness > 0;
            var sb = new StringBuilder();
            int x = placed.Bounds.X, y = placed.Bounds.Y;
            // Die Füllung entfällt, wenn der Umriss das ganze Rechteck bedeckt
            if (rectangle.FillStyle != FillStyle.None && !(outline && 2 * rectangle.Thickness >= smaller) && !(item.Inverted && rectangle.FillWhite))
                sb.Append(Assemble(item, x, y, Box(w, h, smaller, rectangle.FillWhite, rounding)));
            if (outline && !(item.Inverted && rectangle.OutlineWhite))
                sb.Append(Assemble(item, x, y, Box(w, h, rectangle.Thickness, rectangle.OutlineWhite, rounding)));
            return sb.ToString();
        }

        private static string? EllipseField(PlacedItem placed, EllipseDrawing ellipse)
        {
            var item = (EllipseItem)placed.Item;
            if (!Native(ellipse.Outline, ellipse.FillStyle)) return null;
            int width = ellipse.Width, height = ellipse.Height;
            int smaller = Math.Min(width, height), larger = Math.Max(width, height);
            int full = (smaller + 1) / 2;
            bool outline = ellipse.Outline != LineStyle.None;
            int thickness = ellipse.SolidFilled || 2 * ellipse.Thickness >= smaller ? full : ellipse.Thickness;
            // Wertebereiche von ^GE/^GC: Kanten 3 … 4095, Strich ab 2 Punkten – sonst druckt der Drucker anders als die Vorschau
            if (smaller < 3 || larger > MaxEllipseDots || (outline && thickness < 2) || full < 2) return null;
            var (w, h) = Turned(item, width, height);
            var sb = new StringBuilder();
            int x = placed.Bounds.X, y = placed.Bounds.Y;
            if (ellipse.FillStyle != FillStyle.None && !ellipse.SolidFilled && !(outline && thickness == full) && !(item.Inverted && ellipse.FillWhite))
                sb.Append(Assemble(item, x, y, Oval(w, h, full, ellipse.FillWhite)));
            if (outline && !(item.Inverted && ellipse.OutlineWhite))
                sb.Append(Assemble(item, x, y, Oval(w, h, thickness, ellipse.OutlineWhite)));
            return sb.ToString();
        }

        private static StringBuilder Oval(int width, int height, int thickness, bool white)
        {
            char color = white ? 'W' : 'B';
            return new StringBuilder(width == height
                ? Invariant($"^GC{width},{thickness},{color}\n^FS\n")
                : Invariant($"^GE{width},{height},{thickness},{color}\n^FS\n"));
        }

        /// <summary>Tabelle: der Rahmen und jede Linie als <c>^GB</c>; unterbrochene Stricharten als Grafik (null).</summary>
        private static string? TableField(PlacedItem placed, TableDrawing table)
        {
            var item = placed.Item;
            if (table.Thickness <= 0) return "";
            if (ShapeStyles.IsDashed(table.Style)) return null;
            if (table.White && item.Inverted) return "";
            int x = placed.Bounds.X, y = placed.Bounds.Y;
            var sb = new StringBuilder();
            sb.Append(Assemble(item, x, y, Box(table.Width, table.Height, Math.Min(table.Thickness, Math.Min(table.Width, table.Height)), table.White, 0)));
            foreach (var (line, _) in table.InnerLines)
                sb.Append(Assemble(item, x + line.X, y + line.Y, Box(line.Width, line.Height, Math.Min(line.Width, line.Height), table.White, 0)));
            return sb.ToString();
        }
    }
}
