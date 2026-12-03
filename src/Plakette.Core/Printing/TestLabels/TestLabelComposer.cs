// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using SkiaSharp;
using Zx = ZXingCpp;

namespace Plakette.Core.Printing.TestLabels;

/// <summary>Ein Rechteck in mm (Druckbereich bzw. Fläche für den Inhalt).</summary>
/// <param name="X">Linke Kante.</param>
/// <param name="Y">Obere Kante.</param>
/// <param name="Width">Breite.</param>
/// <param name="Height">Höhe.</param>
public readonly record struct TestLabelArea(double X, double Y, double Width, double Height)
{
    /// <summary>Rechte Kante.</summary>
    public double Right => X + Width;

    /// <summary>Untere Kante.</summary>
    public double Bottom => Y + Height;

    /// <summary>Ringsum um <paramref name="mm"/> verkleinert.</summary>
    public TestLabelArea Inset(double mm) => new(X + mm, Y + mm, Math.Max(0, Width - 2 * mm), Math.Max(0, Height - 2 * mm));
}

/// <summary>
/// Ein Baustein einer senkrechten Folge: Objekte, gesetzt ab der Höhe 0, mit ihrer Höhe und einem Rang (1 = am wichtigsten).
/// Reicht der Platz nicht, entfallen die Bausteine mit dem höchsten Rang zuerst.
/// </summary>
internal sealed class TestLabelBlock(int priority, double height, IReadOnlyList<LabelItem> items)
{
    public int Priority { get; } = priority;

    public double Height { get; } = height;

    public IReadOnlyList<LabelItem> Items { get; } = items;

    /// <summary>Ein kleinerer Ersatz, wenn dieser Baustein nicht mehr passt; null = keiner.</summary>
    public TestLabelBlock? Fallback { get; init; }

    /// <summary>Verschiebt die Objekte um <paramref name="dy"/> nach unten.</summary>
    public void Place(double dy)
    {
        foreach (var item in Items) item.Y = Math.Round(item.Y + dy, 2);
    }
}

/// <summary>
/// Werkzeug zum Setzen der Testetiketten (<see cref="TestLabelDesigner"/>): Texte, die sich bis zu einer kleinsten Höhe
/// verkleinern, bis sie ganz passen; QR-Code und Code 128 in ganzen Punkten des Druckrasters; senkrechte Folgen mit Rang.
/// Gemessen wird immer im Raster, in dem gedruckt wird (<see cref="Pitch"/>).
/// </summary>
internal sealed class TestLabelComposer(DotPitch pitch)
{
    /// <summary>Kleinste Modulbreite des QR-Codes in mm, die jede Handykamera noch liest.</summary>
    public const double MinQrModuleMm = 0.25;

    /// <summary>Ruhezone des QR-Codes in Modulen (ISO/IEC 18004: 4 Module).</summary>
    public const int QrQuietModules = 4;

    /// <summary>Ruhezone des Code 128 in Modulen (ISO/IEC 15417: 10 Module).</summary>
    public const int CodeQuietModules = 10;

    public DotPitch Pitch { get; } = pitch;

    public double DotsPerMm => Pitch.DotsPerMm;

    /// <summary>Breite und Höhe eines Objekts in mm (umschließendes Rechteck, gemessen im Druckraster).</summary>
    public (double Width, double Height, double Bottom) Measure(LabelItem item, string content)
    {
        var bounds = LabelLayout.Measure(item, content, Pitch).Bounds;
        return (bounds.Width / DotsPerMm, bounds.Height / DotsPerMm, bounds.Bottom / DotsPerMm);
    }

    /// <summary>
    /// Ein Text in der Box <paramref name="width"/>, höchstens <paramref name="maxLines"/> Zeilen, in der Schrifthöhe
    /// <paramref name="height"/> oder – wenn er so nicht ganz passt – kleiner bis <paramref name="minHeight"/>; null, wenn er
    /// auch dann nicht passt (kein Wort wird getrennt, keine Zeile entfällt).
    /// </summary>
    public TextItem? Text(string text, double x, double y, double width, double height, double minHeight, bool bold,
        TextAlign align = TextAlign.Left, int maxLines = 1)
    {
        if (width <= 0 || height <= 0) return null;
        // Kleinere Schrift verliert im 1-Bit-Druck dünne Striche (i-Punkte, Haarlinien)
        minHeight = Math.Max(minHeight, MinTextMm);
        height = Math.Max(height, minHeight);
        double step = Math.Max(0.05, height * 0.04);
        for (double h = height; h >= minHeight - 1e-9; h -= step)
        {
            // Kleine Schrift fett: im Thermodruck bleibt sie so lesbar
            bool heavy = bold || h < BoldBelowMm;
            // Geprüft wird mit etwas schmalerer Box, damit Rundungen im Raster eines anderen Ausgabewegs (Vorschau, ZPL,
            // Sprache mit eigenem Punktraster) keine Zeile umbrechen oder abschneiden
            var probe = Item(text, x, y, width * 0.95 - 2 / DotsPerMm, h, heavy, align, maxLines);
            var block = TextBlock.Create(probe, text, Pitch);
            if (block.Overflowed || block.BrokeWord) continue;
            return Item(text, x, y, width, h, heavy, align, maxLines);
        }
        return null;
    }

    /// <summary>Kleinste Schrifthöhe in mm: 1,6 mm, mindestens 13 Punkte des Druckrasters.</summary>
    public double MinTextMm => Math.Max(1.6, 13 / DotsPerMm);

    /// <summary>Schrift unter dieser Höhe in mm wird fett gesetzt.</summary>
    public const double BoldBelowMm = 2.1;

    private static TextItem Item(string text, double x, double y, double width, double height, bool bold, TextAlign align, int maxLines) => new()
    {
        X = Math.Round(x, 2),
        Y = Math.Round(y, 2),
        Content = Template.Escape(text),
        Font = TextFont.Graphic,
        Bold = bold,
        FontHeightMm = Math.Round(height, 2),
        BoxWidthMm = Math.Round(width, 2),
        MaxLines = maxLines,
        Alignment = align,
    };

    /// <summary>Ein Text als Baustein (siehe <see cref="Text"/>); null, wenn er nicht passt.</summary>
    public TestLabelBlock? TextBlockAt(int priority, string text, double x, double width, double height, double minHeight, bool bold,
        TextAlign align = TextAlign.Left, int maxLines = 1)
    {
        // Möglichst wenige Zeilen in fast voller Größe (eine Box mit mehr Zeilen ist so hoch wie alle ihre Zeilen), sonst kleiner
        TextItem? item = null;
        for (int lines = 1; lines <= maxLines && item is null; lines++)
            item = Text(text, x, 0, width, height, Math.Max(minHeight, height * 0.85), bold, align, lines);
        for (int lines = 1; lines <= maxLines && item is null; lines++)
            item = Text(text, x, 0, width, height, minHeight, bold, align, lines);
        return item is null ? null : new TestLabelBlock(priority, Measure(item, text).Bottom, [item]);
    }

    /// <summary>Das Logo als Baustein in der Breite <paramref name="width"/>, waagrecht mittig in der Spalte ab <paramref name="x"/> (Breite <paramref name="columnWidth"/>).</summary>
    public static TestLabelBlock LogoBlock(int priority, double x, double columnWidth, double width) =>
        new(priority, width / TestLabelBrand.LogoAspect, [TestLabelBrand.Logo(x + (columnWidth - width) / 2, 0, width)]);

    /// <summary>Eine waagrechte Linie über die Spalte als Baustein.</summary>
    public static TestLabelBlock RuleBlock(int priority, double x, double width, double thickness) =>
        new(priority, thickness, [new LineItem { X = Math.Round(x, 2), Y = 0, LengthMm = Math.Round(width, 2), ThicknessMm = Math.Round(thickness, 2) }]);

    // ================= QR-Code =================

    /// <summary>Kleinste Modulbreite des QR-Codes in Punkten des Druckrasters.</summary>
    public int MinQrModuleDots => Math.Max(1, (int)Math.Ceiling(MinQrModuleMm * DotsPerMm - 0.02));

    /// <summary>
    /// Der QR-Code auf <see cref="TestLabelBrand.Url"/> mit dem größten Modul (in ganzen Punkten), bei dem er samt Ruhezone in
    /// ein Quadrat mit der Kante <paramref name="maxSideWithQuiet"/> passt; Fehlerkorrektur M, wenn das kein kleineres Modul
    /// kostet, sonst L. null = passt nicht mit der kleinsten Modulbreite.
    /// </summary>
    public (BarcodeItem Item, double Side, double Quiet)? Qr(double maxSideWithQuiet, int maxModuleDots = BarcodeItem.MaxModuleDots)
    {
        (BarcodeItem Item, double Side, double Quiet)? best = null;
        int bestModule = 0;
        foreach (var level in new[] { QrErrorCorrection.M, QrErrorCorrection.L })
        {
            for (int module = Math.Min(maxModuleDots, BarcodeItem.MaxModuleDots); module >= MinQrModuleDots; module--)
            {
                var item = new BarcodeItem
                {
                    Name = "QR",
                    Symbology = Symbology.QrCode,
                    Content = Template.Escape(TestLabelBrand.Url),
                    ModuleWidthDots = module,
                    QrErrorCorrection = level,
                    HumanReadable = HumanReadablePosition.None,
                };
                var (width, height, _) = Measure(item, TestLabelBrand.Url);
                double quiet = QrQuietModules * module / DotsPerMm;
                if (Math.Max(width, height) + 2 * quiet > maxSideWithQuiet + 1e-6) continue;
                if (module > bestModule) (best, bestModule) = ((item, Math.Max(width, height), quiet), module);
                break;
            }
        }
        return best;
    }

    /// <summary>
    /// Liest den QR-Code so, wie er gedruckt wird (gerendert im Druckraster, mit Ruhezone), mit dem Leser von zxing-cpp:
    /// true, wenn er genau den Link ergibt.
    /// </summary>
    public bool QrReadable(BarcodeItem item)
    {
        using var symbol = LabelRenderer.RenderItem(item, TestLabelBrand.Url, Pitch);
        int border = QrQuietModules * item.ModuleWidthDots * 2;
        using var padded = new SKBitmap(new SKImageInfo(symbol.Width + 2 * border, symbol.Height + 2 * border, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(padded))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(symbol, border, border);
            canvas.Flush();
        }
        using var options = new Zx.ReaderOptions { Formats = Zx.BarcodeFormat.QRCode, TryHarder = true, TryRotate = false, TryInvert = false };
        var view = new Zx.ImageView(padded.GetPixels(), padded.Width, padded.Height, Zx.ImageFormat.BGRA, padded.RowBytes, 0);
        var found = Zx.BarcodeReader.Read(view, options);
        bool ok = false;
        foreach (var barcode in found)
            using (barcode)
                ok |= barcode.Text == TestLabelBrand.Url;
        GC.KeepAlive(padded);
        return ok;
    }

    // ================= Code 128 =================

    /// <summary>Kleinste Modulbreite des Code 128 in mm: die Grenze der Etikett-Prüfung, die Scanner zuverlässig lesen.</summary>
    public const double MinCodeModuleMm = LabelCheck.MinModuleMm;

    /// <summary>Kleinste Modulbreite des Code 128 in Punkten des Druckrasters (mindestens <see cref="MinCodeModuleMm"/>).</summary>
    public int MinCodeModuleDots => Math.Max(BarcodeItem.MinModuleDots, (int)Math.Ceiling(MinCodeModuleMm * DotsPerMm - 1e-6));

    /// <summary>
    /// Ein Code 128 mit <paramref name="content"/>, Balkenhöhe <paramref name="barHeight"/>, Modul etwa 0,25 mm (nie unter
    /// <see cref="MinCodeModuleMm"/>), so dass er samt Ruhezone von 10 Modulen in <paramref name="maxWidth"/> passt; mit
    /// Klarschrift darunter, wenn <paramref name="humanReadable"/>. null = zu breit (dann lieber kein Code als ein Code, den
    /// viele Scanner nicht lesen).
    /// </summary>
    public (BarcodeItem Item, double Width, double Height)? Code128(string content, double maxWidth, double barHeight, bool humanReadable)
    {
        int min = MinCodeModuleDots;
        if (min > BarcodeItem.MaxModuleDots) return null;
        int preferred = Math.Clamp((int)Math.Round(DotsPerMm * 0.25, MidpointRounding.AwayFromZero), min, BarcodeItem.MaxModuleDots);
        for (int module = preferred; module >= min; module--)
        {
            var item = new BarcodeItem
            {
                Name = "Code 128",
                Symbology = Symbology.Code128,
                Content = Template.Escape(content),
                ModuleWidthDots = module,
                HeightMm = Math.Round(barHeight, 2),
                HumanReadable = humanReadable ? HumanReadablePosition.Below : HumanReadablePosition.None,
            };
            var (width, height, _) = Measure(item, content);
            if (width + 2 * CodeQuietModules * module / DotsPerMm <= maxWidth + 1e-6) return (item, width, height);
        }
        return null;
    }

    /// <summary>Der Code 128 als Baustein, waagrecht mittig (oder links mit Ruhezone) in der Spalte; null = zu breit.</summary>
    public TestLabelBlock? CodeBlock(int priority, string content, double x, double columnWidth, double barHeight, bool humanReadable, bool center = true)
    {
        var code = Code128(content, columnWidth, barHeight, humanReadable);
        if (code is not { } c) return null;
        double quiet = CodeQuietModules * c.Item.ModuleWidthDots / DotsPerMm;
        c.Item.X = Math.Round(center ? x + (columnWidth - c.Width) / 2 : x + quiet, 2);
        return new TestLabelBlock(priority, c.Height, [c.Item]);
    }

    // ================= Folgen =================

    /// <summary>
    /// Fasst Bausteine mit festem Abstand <paramref name="gap"/> zu einem Baustein zusammen (sie bleiben beisammen); fehlende
    /// (null) entfallen; null, wenn keiner da ist.
    /// </summary>
    public static TestLabelBlock? Group(int priority, double gap, params TestLabelBlock?[] parts)
    {
        var present = parts.OfType<TestLabelBlock>().ToList();
        if (present.Count == 0) return null;
        double y = 0;
        var items = new List<LabelItem>();
        foreach (var part in present)
        {
            part.Place(y);
            items.AddRange(part.Items);
            y += part.Height + gap;
        }
        return new TestLabelBlock(priority, y - gap, items);
    }

    /// <summary>
    /// Setzt Bausteine untereinander in die Höhe <paramref name="height"/> ab <paramref name="top"/>: so viele wie passen, nach
    /// Rang; die gewählten in ihrer Reihenfolge, mit mindestens <paramref name="gap"/> Abstand, Überschuss als größerer
    /// Abstand (bis <paramref name="maxGap"/>) und der Rest mittig.
    /// </summary>
    public static List<LabelItem> Stack(IEnumerable<TestLabelBlock?> blocks, double top, double height, double gap, double maxGap)
    {
        var list = blocks.OfType<TestLabelBlock>().ToList();
        var chosen = new HashSet<TestLabelBlock>(ReferenceEqualityComparer.Instance);
        double used = 0;
        var take = new Dictionary<TestLabelBlock, TestLabelBlock>(ReferenceEqualityComparer.Instance);
        foreach (var block in list.OrderBy(b => b.Priority))
        {
            // Passt der Baustein nicht, vielleicht sein kleinerer Ersatz
            for (var candidate = block; candidate is not null; candidate = candidate.Fallback)
            {
                double add = candidate.Height + (chosen.Count > 0 ? gap : 0);
                if (used + add > height + 1e-6) continue;
                chosen.Add(block);
                take[block] = candidate;
                used += add;
                break;
            }
        }
        var order = list.Where(chosen.Contains).Select(b => take[b]).ToList();
        double spare = Math.Max(0, height - used);
        double step = gap + (order.Count > 1 ? Math.Min(spare / (order.Count - 1), Math.Max(0, maxGap - gap)) : 0);
        double total = order.Sum(b => b.Height) + step * Math.Max(0, order.Count - 1);
        double y = top + (height - total) / 2;
        var items = new List<LabelItem>();
        foreach (var block in order)
        {
            block.Place(y);
            items.AddRange(block.Items);
            y += block.Height + step;
        }
        return items;
    }

    /// <summary>Text für Meldungen und Namen (Zahl ohne Nachkommastellen, wenn ganz).</summary>
    public static string Mm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);
}
