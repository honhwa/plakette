// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;

namespace Plakette.Core.Zpl;

// Text und Textfeld (B5): Druckerschriften als Druckerelement, alles andere als Grafik aus demselben Satz wie die Vorschau
public static partial class ZplWriter
{
    private sealed partial class BlockWriter
    {
        /// <summary>
        /// Ein Text bzw. Textfeld: mit Druckerschrift, wenn der Drucker ihn wie die Vorschau druckt (<see cref="TextSpec.Native"/>),
        /// sonst als Grafik aus dem gesetzten Text. Ergebnis ist die Verschiebung des Ursprungs gegenüber dem Rechteck.
        /// </summary>
        /// <exception cref="ZplException">Grafik nötig bei <see cref="PrintElementMode.AlwaysElement"/>, fehlende Schrift bei verbotenem Ersetzen.</exception>
        private (int Dx, int Dy) Text(StringBuilder sb, LabelItem item, string content, TextDrawing drawing, bool element)
        {
            var block = drawing.Block;
            var spec = block.Spec;
            if (spec.Face == TextFace.Graphic || !spec.Native)
            {
                if (element) throw ItemError(item, PrintStrings.Print_Zpl_ElementImpossible);
                TextGraphic(sb, item, drawing);
                return (0, 0);
            }
            return PrinterText(sb, item, content, block);
        }

        /// <summary>
        /// Druckerschrift: <c>^A0</c> (skalierbar), <c>^A</c> mit Buchstabe (Bitmap) bzw. <c>^A@</c> mit Dateiname
        /// (geladen), Zeichenabstand <c>^FPH</c> ohne Box, Feldblock <c>^FB</c> mit Box oder Rahmen. In der Box gehen
        /// die Zeilen der Vorschau mit <c>\&amp;</c> getrennt hinaus, damit der Drucker an denselben Stellen umbricht
        /// (beim Blocksatz bricht der Drucker selbst um, sonst stünden alle Zeilen als Absatzende links).
        /// </summary>
        private static (int Dx, int Dy) PrinterText(StringBuilder sb, LabelItem item, string content, TextBlock block)
        {
            var spec = block.Spec;
            char o = Orientation(item.Rotation);
            int h = spec.Height, w = spec.Width ?? spec.Height;
            sb.Append(FontCommand(spec, o));
            int dx = 0, dy = 0;
            if (!spec.Wraps && spec.CharacterSpacing > 0) sb.Append(Invariant($"^FPH,{spec.CharacterSpacing}\n"));
            if (spec.Wraps)
            {
                char align = spec.Align switch
                {
                    TextAlign.Center => 'C',
                    TextAlign.Right => 'R',
                    TextAlign.Justify => 'J',
                    _ => 'L',
                };
                int lines = Math.Clamp(block.BlockLines, 1, 9999);
                int spacing = Math.Clamp(spec.LineSpacing, -9999, 9999);
                sb.Append(Invariant($"^FB{spec.BoxWidth},{lines},{spacing},{align},0\n"));
                // Der Drucker legt das umschließende Rechteck des gedrehten Feldblocks (b Zeilen) an ^FO; bei R steht die
                // erste Zeile an dessen rechtem, bei I an dessen unterem Rand (ZPL-006). Die Vorschau hat sie am rechten bzw.
                // unteren Rand des Objekts: verschoben wird nur um das, was das Objekt (Rahmen des Textfelds) höher ist
                int shift = Math.Max(0, block.Height - ((lines - 1) * block.Pitch + block.LineHeight));
                switch (o)
                {
                    case 'R':
                        dx = shift;
                        break;
                    case 'I':
                        dy = shift;
                        break;
                }
            }
            // Im Feldblock mit dem Kennzeichen „_“, damit ^FH den Zeilenumbruch \& von ^FB nicht verbraucht (ZPL-003)
            char indicator = spec.Wraps ? BoxHexIndicator : '\\';
            sb.Append("^FH").Append(indicator).Append('\n');
            sb.Append("^FD");
            if (spec.Wraps && spec.Align != TextAlign.Justify)
            {
                var lines = block.Lines;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (i > 0) sb.Append("\\&");
                    AppendEscaped(sb, lines[i], indicator);
                }
            }
            else if (spec.Wraps)
            {
                // Blocksatz: Absätze mit \&, umbrechen tut der Drucker; nur, was die Vorschau zeigt
                string kept = block.KeptContent ?? string.Join("\n", Paragraphs(block));
                var paragraphs = kept.Split('\n');
                for (int i = 0; i < paragraphs.Length; i++)
                {
                    if (i > 0) sb.Append("\\&");
                    AppendEscaped(sb, paragraphs[i], indicator);
                }
            }
            else
            {
                AppendEscaped(sb, block.Lines.Count > 0 ? block.Lines[0] : "");
            }
            sb.Append("^FS\n");
            return (dx, dy);
        }

        /// <summary>Schriftbefehl der Druckerschrift: <c>^A0</c> (skalierbar), <c>^A</c> mit Buchstabe (Bitmap) bzw. <c>^A@</c> mit Dateiname (geladen).</summary>
        private static string FontCommand(TextSpec spec, char o)
        {
            int h = spec.Height, w = spec.Width ?? spec.Height;
            return spec.Face switch
            {
                TextFace.Bitmap => Invariant($"^A{spec.PrinterFont}{o},{h},{w}\n"),
                TextFace.Loaded => Invariant($"^A@{o},{h},{w},{spec.PrinterFont}\n"),
                _ => Invariant($"^A0{o},{h},{w}\n"),
            };
        }

        /// <summary>Die Absätze der gesetzten Zeilen (Zeilen bis zum Absatzende mit Leerzeichen verbunden).</summary>
        private static IEnumerable<string> Paragraphs(TextBlock block)
        {
            var current = new StringBuilder();
            var lines = block.Lines;
            var ends = block.ParagraphEnds;
            for (int i = 0; i < lines.Count; i++)
            {
                if (current.Length > 0) current.Append(' ');
                current.Append(lines[i]);
                if (ends[i] || i == lines.Count - 1)
                {
                    yield return current.ToString();
                    current.Clear();
                }
            }
        }

        /// <summary>Text als Grafik aus dem schon gesetzten Text (gleiche Größe auch mit Größengruppe und Auto-Fit).</summary>
        private void TextGraphic(StringBuilder sb, LabelItem item, TextDrawing drawing)
        {
            var spec = drawing.Block.Spec;
            if (spec.Face == TextFace.Graphic && spec.Substituted && _document.Setup.Print.AbortOnFontSubstitution)
                throw ItemError(item, string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Error_FontSubstituted, spec.Family ?? ""));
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
            sb.Append(Invariant($"^GFA,{total},{total},{bits.WidthBytes},"));
            sb.Append(Convert.ToHexString(bits.Bytes));
            sb.Append("^FS\n");
        }
    }
}
