// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Core.Zpl;

// Druckerzähler (^SN, ^SF) und Druckeruhr (^FC, ^SO) – B8 (Kapitel 14 DR-151/152, DR-207 ff., NL-191/192, IC-505/510)
public static partial class ZplWriter
{
    private sealed partial class BlockWriter
    {
        /// <summary>Die Werte des Blocks, der gerade geschrieben wird.</summary>
        private ResolvedLabel _data = ResolvedLabel.Empty;

        /// <summary>
        /// Wiederholung je Wert der Druckerzähler für <c>^PQ</c> (r): Kopien × Wiederholung, sonst 1 (wie bisher).
        /// </summary>
        private int Replicates(int copiesPerLabel)
        {
            if (!_data.PrinterFields.Values.Any(f => f.Kind == PrinterFieldKind.Counter)) return 1;
            long replicates = (long)Math.Max(1, copiesPerLabel) * _data.Replicates;
            return (int)Math.Min(replicates, MaxPrintQuantity);
        }

        /// <summary>Der Druckerwert, den ein Text zeigt (gleiche Regel wie die Daten-Engine); null = keiner.</summary>
        private (PrinterField Field, string Before, string After)? PrinterValue(TextItem text)
        {
            if (_data.PrinterFields.Count == 0) return null;
            if (!PrinterFieldRules.TryMatch(text, text.Content, _dpi, out var before, out var name, out var after)) return null;
            return _data.PrinterFields.TryGetValue(name, out var field) ? (field, before, after) : null;
        }

        /// <summary>
        /// Ein Text in Druckerschrift, dessen Wert der Drucker bildet. Zähler ohne Präfix, Suffix und festen Text:
        /// <c>^SN Start,Schritt,Nullen</c>; sonst <c>^FD</c> mit dem ersten Wert und <c>^SF Maske,Schritt</c> (Maske „%“ für
        /// feste Zeichen, „D“ bzw. „H“ für gezählte Stellen). Uhr: <c>^SO</c> für Versätze (zweite und dritte Uhr),
        /// <c>^FC</c> mit Kennzeichen, die im festen Text nicht vorkommen, und das Muster in <c>^FD</c>.
        /// </summary>
        private void PrinterFieldText(StringBuilder sb, TextItem text, Rendering.TextBlock block, (PrinterField Field, string Before, string After) value)
        {
            var (field, before, after) = value;
            // Schrift wie beim übrigen Text (B5): ^A0, Bitmap-Schrift oder geladene Schrift, Zeichenabstand ^FPH
            sb.Append(FontCommand(block.Spec, Orientation(text.Rotation)));
            if (block.Spec.CharacterSpacing > 0) sb.Append(Invariant($"^FPH,{block.Spec.CharacterSpacing}\n"));
            if (field.Kind == PrinterFieldKind.Counter)
            {
                string fixedBefore = before + field.Prefix, fixedAfter = field.Suffix + after;
                if (fixedBefore.Length == 0 && fixedAfter.Length == 0 && !field.Hexadecimal)
                {
                    sb.Append(Invariant($"^SN{field.Counted},{field.Step},{(field.LeadingZeros ? 'Y' : 'N')}\n^FS\n"));
                    return;
                }
                char digit = field.Hexadecimal ? 'H' : 'D';
                string mask = new string('%', fixedBefore.Length) + new string(digit, field.Counted.Length) + new string('%', fixedAfter.Length);
                // Die Schrittweite steht rechtsbündig unter der Maske (Referenz ^SF): unter den festen Zeichen am Ende
                // stehen Nullen, sonst fiele sie auf „%“-Stellen und der Zähler zählte nicht (ZPL-005)
                string step = (field.Hexadecimal ? field.Step.ToString("X", CultureInfo.InvariantCulture) : field.Step.ToString(CultureInfo.InvariantCulture))
                    + new string('0', fixedAfter.Length);
                sb.Append("^FD");
                AppendEscaped(sb, fixedBefore + field.Counted + fixedAfter);
                sb.Append(Invariant($"^SF{mask},{step}^FS\n"));
                return;
            }

            // Druckeruhr: ohne Versatz die erste Uhr, mit Versatz die zweite bzw. dritte (höchstens zwei Versätze je Etikett)
            var offsets = _data.PrinterFields.Values.Where(f => f.Kind == PrinterFieldKind.Clock && f.Offset is { IsZero: false })
                .Select(f => f.Offset!).Distinct().ToList();
            string pattern = before + field.ClockPattern + after;
            var indicators = Indicators(pattern);
            int clock = field.Offset is { IsZero: false } offset ? offsets.IndexOf(offset) + 2 : 1;
            if (clock >= 2)
            {
                var o = field.Offset!;
                sb.Append(Invariant($"^SO{clock},{o.Months},{o.Days},{o.Years},{o.Hours},{o.Minutes},{o.Seconds}\n"));
            }
            sb.Append(Invariant($"^FC{indicators[0]},{indicators[1]},{indicators[2]}\n"));
            sb.Append("^FH\\\n^FD");
            char indicator = indicators[clock - 1];
            var parts = pattern.Split('\u0001');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) sb.Append(indicator);
                AppendEscaped(sb, parts[i]);
            }
            sb.Append("^FS\n");
        }

        /// <summary>Drei Kennzeichen der Uhren, die im festen Text nicht vorkommen (Standard %, {, #).</summary>
        private static char[] Indicators(string pattern)
        {
            var literal = pattern.Replace("\u0001", "", StringComparison.Ordinal);
            return "%{#&@*!+=".Where(c => !literal.Contains(c, StringComparison.Ordinal)).Take(3).ToArray() is { Length: 3 } chosen ? chosen : ['%', '{', '#'];
        }
    }
}
