// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

// Farben von Text und Barcode (Schwelle 50 % wie die Formen von B4): dunkel = schwarz wie bisher, hell = weiße Tinte
public static partial class ZplWriter
{
    private sealed partial class BlockWriter
    {
        /// <summary>
        /// Text, Textfeld oder Barcode in heller Farbe: Er zeichnet weiß (<see cref="ShapeStyles.IsLight"/>), also nur dort
        /// sichtbar, wo vorher Schwarz lag.
        /// </summary>
        private static bool IsWhiteInk(LabelItem item) => item is TextItem or TextBoxItem or BarcodeItem && ShapeStyles.IsLight(item.Color);

        /// <summary>Gedrehte bzw. beschnittene Gruppe oder Tabelle: ein Bild aus Teilen, deren Werte sich je Etikett ändern können.</summary>
        private static bool IsComposite(PlacedItem placed) => placed.Drawing is CompositeDrawing or ClipDrawing { Inner: CompositeDrawing };

        /// <summary>
        /// Weiße Schrift bzw. weiße Striche: Kein Druckerbefehl zeichnet weiß, also geht die Maske „Schrift und darunter
        /// schwarz“ als <c>^GFA</c> mit <c>^FR</c> – genau diese Punkte werden weiß, wie in der Vorschau. Darunter heißt:
        /// Hintergrundbild und alle Objekte vor diesem in der Zeichenreihenfolge, so gezeichnet wie die Vorschau. Liegt
        /// nichts Schwarzes darunter, entfällt das Feld. Ein invertiertes helles Objekt ändert nichts (weiß unter
        /// <c>^FR</c>, wie bei den Formen).
        /// </summary>
        private string WhiteInkField(PlacedItem placed, LabelArrangement arrangement, int index)
        {
            var item = placed.Item;
            var drawing = placed.Drawing ?? throw ItemError(item, string.Format(System.Globalization.CultureInfo.CurrentCulture,
                DesignerStrings.Render_TypeNotYetSupported, ItemKinds.DisplayName(item)));
            if (item.PrintMode == PrintElementMode.AlwaysElement) throw ItemError(item, PrintStrings.Print_Zpl_ElementImpossible);
            if (item.Inverted) return "";
            var bounds = placed.Bounds;
            (byte[] Bytes, int WidthBytes, int Height) bits;
            bool any = false;
            try
            {
                // Vorher und nachher genau wie die Vorschau: weiß wird, was vorher schwarz war und danach hell ist
                var area = new DotRect(bounds.X, bounds.Y, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height));
                using var before = LabelRenderer.RenderBeneath(_document, arrangement.Items, index, area);
                using var after = LabelRenderer.RenderBeneath(_document, arrangement.Items, index + 1, area);
                var beforePixels = before.GetPixelSpan();
                var afterPixels = after.GetPixelSpan();
                for (int y = 0; y < after.Height; y++)
                {
                    for (int x = 0; x < after.Width; x++)
                    {
                        int i = y * after.RowBytes + x * 4;
                        bool white = Dark(beforePixels, i) && !Dark(afterPixels, i);
                        any |= white;
                        byte v = white ? (byte)0 : (byte)255;
                        afterPixels[i] = afterPixels[i + 1] = afterPixels[i + 2] = v;
                        afterPixels[i + 3] = 255;
                    }
                }
                bits = MonochromeImage.FromBitmap(after, GraphicThreshold, false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InsufficientMemoryException)
            {
                throw ItemError(item, ex.Message);
            }
            if (!any) return "";
            CheckOrigin(item, bounds.X, bounds.Y);
            int total = bits.Bytes.Length;
            var sb = new StringBuilder(total * 2 + 48);
            sb.Append(Invariant($"^FO{bounds.X},{bounds.Y}\n^FR\n"));
            sb.Append(Invariant($"^GFA,{total},{total},{bits.WidthBytes},"));
            sb.Append(Convert.ToHexString(bits.Bytes));
            sb.Append("^FS\n");
            return sb.ToString();
        }

        private static bool Dark(Span<byte> pixels, int i) =>
            MonochromeImage.Luminance(pixels[i + 2], pixels[i + 1], pixels[i]) < GraphicThreshold;
    }
}
