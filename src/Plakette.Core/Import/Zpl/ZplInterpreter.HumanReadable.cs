// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Rendering;

namespace Plakette.Core.Import.Zpl;

// Klarschrift als eigene Textfelder (so druckt Plakette sie): wieder zur Klarschrift des Barcodes zusammenfassen
internal sealed partial class ZplInterpreter
{
    /// <summary>
    /// Ein Barcode ohne Klarschrift, dem genau die Felder folgen, die ZplWriter für seine Klarschrift schreibt
    /// (verlängerte Begrenzungsstriche als <c>^GB</c>, je Textgruppe <c>^A0</c> mit <c>^FB</c> an der Stelle der Vorschau),
    /// bekommt die Klarschrift zurück; die Felder entfallen. So ergibt ZPL aus Plakette wieder dasselbe Objekt.
    /// </summary>
    private void MergeHumanReadable(FormatBlock f)
    {
        var items = f.Items;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not BarcodeItem barcode || barcode.HumanReadable != HumanReadablePosition.None) continue;
            if (Template.Parse(barcode.Content).HasPlaceholders) continue;
            foreach (var position in (HumanReadablePosition[])[HumanReadablePosition.Below, HumanReadablePosition.Above])
            {
                int matched = 0;
                HumanReadableAlign align = HumanReadableAlign.Center;
                foreach (var candidate in (HumanReadableAlign[])[HumanReadableAlign.Center, HumanReadableAlign.Left, HumanReadableAlign.Right])
                {
                    matched = Matches(barcode, position, candidate, items, i + 1, out var origin);
                    if (matched <= 0) continue;
                    align = candidate;
                    barcode.HumanReadable = position;
                    barcode.HumanReadableAlignment = align;
                    barcode.X = Mm(origin.X);
                    barcode.Y = Mm(origin.Y);
                    break;
                }
                if (matched <= 0) continue;
                for (int k = 0; k < matched; k++)
                {
                    var removed = items[i + 1];
                    items.RemoveAt(i + 1);
                    _report.Entries.RemoveAll(e => e.ItemId == removed.Id);
                    _itemsTotal--;
                }
                Add(ImportOutcome.Taken, "barcode.humanReadable", LabelLocation(f, f.StartLine), barcode.Id, SymbologyNames.DisplayName(barcode.Symbology));
                break;
            }
        }
    }

    /// <summary>
    /// Wie viele der Objekte ab <paramref name="start"/> genau die Klarschrift mit <paramref name="position"/> und
    /// <paramref name="align"/> sind (0 = keine Übereinstimmung); <paramref name="origin"/> ist dann der neue Ursprung des
    /// Barcodes in Punkten (die Striche bleiben, wo sie sind).
    /// </summary>
    private int Matches(BarcodeItem barcode, HumanReadablePosition position, HumanReadableAlign align, List<LabelItem> items, int start, out (int X, int Y) origin)
    {
        origin = default;
        using var plain = BarcodeDrawing.Create(barcode, LabelRenderer.ResolveContent(barcode, Samples(), out _), _dpi);
        if (plain.Layout is not { } plainLayout || plain.Result.Symbol is null) return 0;
        var probe = (BarcodeItem)barcode.Clone();
        probe.HumanReadable = position;
        probe.HumanReadableAlignment = align;
        using var drawing = BarcodeDrawing.Create(probe, LabelRenderer.ResolveContent(probe, Samples(), out _), _dpi);
        if (drawing.Layout is not { } layout || layout.Texts.Count == 0) return 0;

        // Die Striche liegen bei beiden an derselben Stelle
        var bars0 = RotateBox(barcode.Rotation, plainLayout.Width, plainLayout.Height, plainLayout.BarsX, plainLayout.BarsY, plainLayout.BarsWidth, plainLayout.BarHeight);
        var bars1 = RotateBox(probe.Rotation, layout.Width, layout.Height, layout.BarsX, layout.BarsY, layout.BarsWidth, layout.BarHeight);
        if (layout.BarHeight != plainLayout.BarHeight || layout.BarsWidth != plainLayout.BarsWidth) return 0;
        int ox = Dots(barcode.X) + bars0.X - bars1.X, oy = Dots(barcode.Y) + bars0.Y - bars1.Y;

        int index = start;
        foreach (var box in layout.Extras)
        {
            var r = RotateBox(probe.Rotation, layout.Width, layout.Height, box.X, box.Y, box.Width, box.Height);
            if (r.Width <= 0 || r.Height <= 0) continue;
            if (index >= items.Count || !IsBox(items[index], ox + r.X, oy + r.Y, r.Width, r.Height, barcode.Inverted)) return 0;
            index++;
        }
        foreach (var text in layout.Texts)
        {
            var r = RotateBox(probe.Rotation, layout.Width, layout.Height, text.Area.X, text.Area.Y, text.Area.Width, text.Area.Height);
            if (index >= items.Count || !IsHumanReadable(items[index], text, ox + r.X, oy + r.Y, barcode)) return 0;
            index++;
        }
        origin = (ox, oy);
        return index - start;
    }

    /// <summary>Ein gefülltes Rechteck (Linie aus <c>^GB</c>) genau an dieser Stelle?</summary>
    private bool IsBox(LabelItem item, int x, int y, int width, int height, bool inverted)
    {
        if (item.Inverted != inverted || Dots(item.X) != x || Dots(item.Y) != y) return false;
        return item switch
        {
            LineItem line when line.Style == LineStyle.Solid => (line.Angle == 0
                ? (Dots(line.LengthMm), Dots(line.ThicknessMm))
                : (Dots(line.ThicknessMm), Dots(line.LengthMm))) == (width, height),
            RectangleItem rect => Dots(rect.WidthMm) == width && Dots(rect.HeightMm) == height && rect.Rounding == 0
                && 2 * Dots(rect.ThicknessMm) >= Math.Min(width, height),
            _ => false,
        };
    }

    /// <summary>Ein Text wie die Klarschrift von ZplWriter: <c>^A0</c> mit Höhe = Breite, <c>^FB</c> über die Fläche, eine Zeile, gleicher Text.</summary>
    private bool IsHumanReadable(LabelItem item, HriText text, int x, int y, BarcodeItem barcode)
    {
        if (item is not TextItem t || t.Font != TextFont.Printer || PrinterFonts.Normalize(t.PrinterFont) != PrinterFonts.Scalable) return false;
        if (t.Inverted != barcode.Inverted || t.Angle != barcode.Angle || t.FontWidthMm is not null || t.BoxWidthMm is not { } box || t.MaxLines != 1) return false;
        int height = Math.Max(global::Plakette.Core.Zpl.ZplWriter.MinScalableFontDots, text.Area.Height);
        if (Dots(t.FontHeightMm) != height || Dots(box) != Math.Max(1, text.Area.Width)) return false;
        var expected = text.Align switch
        {
            HumanReadableAlign.Left => TextAlign.Left,
            HumanReadableAlign.Right => TextAlign.Right,
            _ => TextAlign.Center,
        };
        if (t.Alignment != expected || Dots(t.X) != x || Dots(t.Y) != y) return false;
        return t.Content == Literal(text.Text.Replace('\n', ' ').Replace('\r', ' '));
    }
}
