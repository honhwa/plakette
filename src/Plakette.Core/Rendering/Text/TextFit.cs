// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

/// <summary>
/// Auto-Fit (Kapitel 14 OB-613, DR-168, DR-474): sucht die größte Schrifthöhe (<see cref="TextAutoFit.FontSize"/>) bzw.
/// Schriftbreite (<see cref="TextAutoFit.FontScale"/>) zwischen Minimum und Maximum, bei der der Inhalt ohne getrennte
/// Wörter in die Box bzw. den Rahmen passt – durch Halbieren über ganze Druckerpunkte (Bitmap-Schriften über ihre
/// Vergrößerungsstufen), also deterministisch und für Vorschau und Druck gleich. Passt er auch beim Minimum nicht, gilt
/// das Minimum (der Rest ist Überlauf).
/// </summary>
internal static class TextFit
{
    /// <summary>Bereich eines Textfelds: Höhe <c>autoFitMinFontMm</c> … <c>autoFitMaxFontMm</c>, Breite in % der Höhe.</summary>
    public static (int Min, int Max, int MinWidth, int MaxWidth) Range(TextBoxItem item, TextSpec spec, DotPitch dpi)
    {
        int max = Math.Max(1, Units.ToDots(Finite(item.AutoFitMaxFontMm ?? item.FontHeightMm), dpi));
        int min = Math.Max(1, Units.ToDots(Finite(item.AutoFitMinFontMm ?? TextBlock.DefaultAutoFitMinMm), dpi));
        if (min > max) (min, max) = (max, min);
        double minScale = Percent(item.AutoFitMinScalePercent, 10), maxScale = Percent(item.AutoFitMaxScalePercent, 100);
        if (minScale > maxScale) (minScale, maxScale) = (maxScale, minScale);
        int baseWidth = spec.Height;
        int minWidth = Math.Max(1, (int)Math.Ceiling(baseWidth * minScale / 100));
        int maxWidth = Math.Max(minWidth, (int)Math.Floor(baseWidth * maxScale / 100));
        return (min, max, minWidth, maxWidth);
    }

    /// <summary>Setzt den Text mit der besten Größe; <paramref name="forcedHeight"/>/<paramref name="forcedWidth"/> = Wert der Größengruppe.</summary>
    public static TextBlock Fit(TextSpec spec, string content, TextAutoFit mode, int min, int max, int minWidth, int maxWidth, int? forcedHeight, int? forcedWidth)
    {
        if (spec.Error is not null) return TextBlock.Layout(spec, content);
        if (mode == TextAutoFit.FontSize)
        {
            double ratio = spec.Width is { } w ? (double)w / spec.Height : 0;
            var candidates = Heights(spec, min, max);
            if (forcedHeight is { } fh) return TextBlock.Layout(WithHeight(spec, Snap(candidates, fh), ratio, content), content);
            return Search(candidates, h => WithHeight(spec, h, ratio, content), content);
        }
        var widths = Widths(spec, minWidth, maxWidth);
        if (forcedWidth is { } fw) return TextBlock.Layout(WithWidth(spec, Snap(widths, fw), content), content);
        return Search(widths, w => WithWidth(spec, w, content), content);
    }

    /// <summary>Halbieren: die größte Stufe, bei der der Text passt; sonst die kleinste.</summary>
    private static TextBlock Search(IReadOnlyList<int> candidates, Func<int, TextSpec> make, string content)
    {
        int lo = 0, hi = candidates.Count - 1;
        TextBlock? bestBlock = null;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            var block = TextBlock.Layout(make(candidates[mid]), content);
            if (Fits(block))
            {
                if (bestBlock is not null && !ReferenceEquals(bestBlock, block)) bestBlock.Dispose();
                bestBlock = block;
                lo = mid + 1;
            }
            else
            {
                block.Dispose();
                hi = mid - 1;
            }
        }
        return bestBlock ?? TextBlock.Layout(make(candidates[0]), content);
    }

    /// <summary>Passt der Text (keine Zeile entfällt, kein Wort getrennt)?</summary>
    internal static bool Fits(TextBlock block) => !block.Overflowed && !block.BrokeWord;

    /// <summary>Die Größe, die eine Größengruppe für ein Mitglied ergibt (ohne Gruppe gesucht).</summary>
    public static int FittedValue(TextBlock block, TextAutoFit mode) => mode == TextAutoFit.FontScale ? block.Spec.Width ?? block.Spec.Height : block.Spec.Height;

    private static IReadOnlyList<int> Heights(TextSpec spec, int min, int max)
    {
        if (spec.Face == TextFace.Bitmap && spec.Matrix is { } m)
        {
            int from = PrinterFonts.Magnification(min, m.Height), to = PrinterFonts.Magnification(max, m.Height);
            return Enumerable.Range(from, Math.Max(1, to - from + 1)).Select(i => i * m.Height).ToList();
        }
        return Enumerable.Range(min, Math.Max(1, max - min + 1)).ToList();
    }

    private static IReadOnlyList<int> Widths(TextSpec spec, int min, int max)
    {
        if (spec.Face == TextFace.Bitmap && spec.Matrix is { } m)
        {
            int from = PrinterFonts.Magnification(min, m.Width), to = PrinterFonts.Magnification(max, m.Width);
            return Enumerable.Range(from, Math.Max(1, to - from + 1)).Select(i => i * m.Width).ToList();
        }
        return Enumerable.Range(min, Math.Max(1, max - min + 1)).ToList();
    }

    private static int Snap(IReadOnlyList<int> candidates, int value)
    {
        int best = candidates[0];
        foreach (var c in candidates)
            if (c <= value) best = c;
        return best;
    }

    private static TextSpec WithHeight(TextSpec spec, int height, double ratio, string content)
    {
        var copy = spec.Copy();
        copy.Height = height;
        if (spec.Face == TextFace.Bitmap && spec.Matrix is { } m && spec.Width is { } w)
        {
            // Verhältnis der Vergrößerungen bleibt
            int magnifyH = Math.Max(1, spec.Height / m.Height), magnifyW = Math.Max(1, w / m.Width);
            int newH = Math.Max(1, height / m.Height);
            copy.Width = Math.Clamp((int)Math.Round(newH * (double)magnifyW / magnifyH, MidpointRounding.AwayFromZero), 1, PrinterFonts.MaxMagnification) * m.Width;
        }
        else if (ratio > 0) copy.Width = Math.Max(1, (int)Math.Round(height * ratio, MidpointRounding.AwayFromZero));
        copy.Native = copy.Face != TextFace.Graphic && TextSpec.CanPrintNative(copy, content);
        return copy;
    }

    private static TextSpec WithWidth(TextSpec spec, int width, string content)
    {
        var copy = spec.Copy();
        copy.Width = width;
        copy.Native = copy.Face != TextFace.Graphic && TextSpec.CanPrintNative(copy, content);
        return copy;
    }

    private static double Finite(double value) => double.IsFinite(value) ? Math.Clamp(value, TextItemBase.MinFontMm, TextItemBase.MaxFontMm) : TextItemBase.MinFontMm;

    private static double Percent(double value, double fallback) => double.IsFinite(value) ? Math.Clamp(value, 1, 100_000) : fallback;
}

/// <summary>
/// Größengruppen der Textfelder (<c>sizeGroup</c>): Alle sichtbaren Textfelder einer Seite mit demselben Gruppennamen
/// und derselben Auto-Fit-Art bekommen die kleinste Größe, die eines von ihnen für sich bräuchte – je Etikett mit den
/// eingesetzten Werten. Die Anordnung berechnet die Gruppen vor dem Messen.
/// </summary>
public sealed class TextSizeGroups
{
    private readonly Dictionary<string, int> _heights = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _widths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Schrifthöhe der Gruppe in Punkten (Auto-Fit Schriftgröße); null = keine.</summary>
    public int? Height(string group) => _heights.TryGetValue(group, out var h) ? h : null;

    /// <summary>Schriftbreite der Gruppe in Punkten (Auto-Fit Schriftbreite); null = keine.</summary>
    public int? Width(string group) => _widths.TryGetValue(group, out var w) ? w : null;

    /// <summary>Gruppen der Objekte <paramref name="items"/> (mit Gruppen-Kindern); null, wenn kein Textfeld eine Gruppe hat.</summary>
    public static TextSizeGroups? Compute(IEnumerable<LabelItem?> items, ResolvedLabel data, DotPitch dpi)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(data);
        TextSizeGroups? groups = null;
        foreach (var box in Boxes(items))
        {
            if (box.SizeGroup is not { Length: > 0 } name || box.AutoFit is not (TextAutoFit.FontSize or TextAutoFit.FontScale)) continue;
            if (!box.Visible || !ConditionEvaluator.Evaluate(box.Condition, data, out _)) continue;
            string content = LabelRenderer.ResolveContent(box, data, out var error);
            if (error is not null) continue;
            using var block = TextBlock.Create(box, content, dpi);
            if (block.Error is not null) continue;
            int value = TextFit.FittedValue(block, box.AutoFit);
            groups ??= new TextSizeGroups();
            var target = box.AutoFit == TextAutoFit.FontSize ? groups._heights : groups._widths;
            target[name] = target.TryGetValue(name, out var current) ? Math.Min(current, value) : value;
        }
        return groups;
    }

    private static IEnumerable<TextBoxItem> Boxes(IEnumerable<LabelItem?> items)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case TextBoxItem box:
                    yield return box;
                    break;
                case GroupItem { Visible: true } group:
                    foreach (var child in Boxes(group.Items ?? [])) yield return child;
                    break;
            }
        }
    }
}
