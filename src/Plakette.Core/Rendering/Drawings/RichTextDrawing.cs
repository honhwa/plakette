// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Formatierter Text (<see cref="RichTextItem"/>) in einem Rahmen, als Grafik gedruckt: Absätze untereinander, jeder mit
/// eigener Ausrichtung und zusätzlichem Zeilenabstand, darin Stücke mit eigener Schrift (Familie, Höhe, fett, kursiv,
/// unterstrichen, durchgestrichen, Farbe). Umbruch an Leerzeichen über Stückgrenzen hinweg, zu lange Wörter zwischen
/// Schriftzeichen; Leerzeichen am Zeilenumbruch entfallen. Eine Zeile ist so hoch wie ihre größte Schrift (Ascent +
/// Descent), die Grundlinien der Stücke liegen auf einer Höhe; ein leerer Absatz ist so hoch wie seine erste Schrift.
/// Auto-Fit „Schriftgröße“ (und „Schriftbreite“, die hier wie die Größe wirkt) verkleinert alle Schriften im selben
/// Verhältnis (auf 1/1000 genau), bis der Text passt – höchstens bis die kleinste Schrift die Mindesthöhe (Standard
/// 1,4 mm) erreicht; „Höhe“ macht den Rahmen so hoch wie den Text. Passt der Text nicht, ist das ein Fehler am Objekt,
/// mit „Überschuss ignorieren“ entfallen die Zeilen, die nicht ganz hineinpassen (die erste bleibt).
/// </summary>
internal sealed class RichTextDrawing : ItemDrawing
{
    /// <summary>Trennt die eingesetzten Inhalte der Stücke in <see cref="PlacedItem.Content"/> (Steuerzeichen „Einheitentrenner“).</summary>
    internal const char RunSeparator = '\u001F';

    /// <summary>Kleinste Schrifthöhe beim Auto-Fit, wenn keine eingestellt ist (4 pt).</summary>
    internal const double DefaultMinFontMm = 4 * Units.MmPerInch / 72;

    private readonly List<Line> _lines;
    private readonly List<RunStyle> _styles;
    private readonly int _width, _height;
    private readonly string? _error;

    /// <summary>
    /// Ein gesetztes Stück einer Zeile (x vom linken Rand, Vorschub); geformt (<paramref name="Shaped"/>, mit der Schrift
    /// <paramref name="Font"/>) bei Text von rechts nach links und Schriften, die Formung brauchen.
    /// </summary>
    private readonly record struct Piece(string Text, int Run, float X, float Advance, SKFont? Font = null, ShapedRun? Shaped = null);

    /// <summary>Eine Zeile: Stücke, Grundlinie, Oberkante und Höhe.</summary>
    private sealed record Line(List<Piece> Pieces, float Baseline, float Top, float Height);

    /// <summary>Ein Stück Text vor dem Setzen: Leerzeichen oder Teil eines Worts.</summary>
    private readonly record struct Token(int Run, string Text, bool Space);

    /// <summary>Stil eines Stücks zum Zeichnen.</summary>
    private sealed record RunStyle(TextFonts Fonts, bool Underline, bool Strikeout, string? Color);

    private RichTextDrawing(List<Line> lines, List<RunStyle> styles, int width, int height, string? error)
    {
        _lines = lines;
        _styles = styles;
        _width = width;
        _height = height;
        _error = error;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    /// <summary>Die gesetzten Zeilen als Text (Tests).</summary>
    public IReadOnlyList<string> Lines => _lines.Select(l => string.Concat(l.Pieces.Select(p => p.Text))).ToList();

    /// <summary>Verkleinerung durch Auto-Fit (1 = keine; Tests).</summary>
    public double Scale { get; private init; } = 1;

    /// <summary>
    /// Die Inhalte der Stücke mit eingesetzten Werten, getrennt durch <see cref="RunSeparator"/> (in der Reihenfolge der
    /// Absätze und Stücke). Fehler (Syntax, fehlender Wert) des ersten fehlerhaften Stücks in <paramref name="error"/>.
    /// </summary>
    public static string ResolveContent(RichTextItem item, ResolvedLabel data, out string? error)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(data);
        error = null;
        var sb = new StringBuilder();
        bool first = true;
        foreach (var run in Runs(item))
        {
            if (!first) sb.Append(RunSeparator);
            first = false;
            string text = run.Text ?? "";
            var template = Template.Parse(text);
            string value = text;
            if (!template.IsValid) error ??= template.Error;
            else
            {
                try
                {
                    value = template.Render(data.Values);
                }
                catch (TemplateException ex)
                {
                    error ??= ex.Message;
                }
            }
            sb.Append(value.Replace(RunSeparator, ' '));
        }
        return sb.ToString();
    }

    private static IEnumerable<RichTextRun> Runs(RichTextItem item) =>
        (item.Paragraphs ?? []).Where(p => p is not null).SelectMany(p => (p.Runs ?? []).Where(r => r is not null));

    /// <summary>Setzt den formatierten Text; <paramref name="resolved"/> aus <see cref="ResolveContent"/> (null = die Texte der Stücke).</summary>
    public static RichTextDrawing Create(RichTextItem item, string? resolved, DotPitch dpi)
    {
        var runs = Runs(item).ToList();
        string[] texts = resolved?.Split(RunSeparator) is { } parts && parts.Length == runs.Count && runs.Count > 0
            ? parts
            : runs.Select(r => r.Text ?? "").ToArray();
        int width = LabelLayout.Dots(item.WidthMm, dpi), frameHeight = LabelLayout.Dots(item.HeightMm, dpi);

        double scale = 1;
        if (item.AutoFit is TextAutoFit.FontSize or TextAutoFit.FontScale && runs.Count > 0 && !FitsAt(1))
        {
            double smallest = runs.Min(r => Clamp(r.FontHeightMm));
            double min = item.AutoFitMinFontMm is { } m && double.IsFinite(m) && m > 0 ? m : DefaultMinFontMm;
            double low = Math.Min(1, min / smallest);
            if (!FitsAt(low)) scale = low;
            else
            {
                // Halbieren auf 1/1000 genau (deterministisch, ohne Abhängigkeit von Gleitkomma-Feinheiten der Schrift)
                int lo = (int)Math.Ceiling(low * 1000), hi = 1000;
                while (hi - lo > 1)
                {
                    int middle = (lo + hi) / 2;
                    if (FitsAt(middle / 1000.0)) lo = middle;
                    else hi = middle;
                }
                scale = FitsAt(lo / 1000.0) ? lo / 1000.0 : low;
            }
        }

        var (lines, styles) = Set(item, runs, texts, scale, width, dpi);
        float bottom = Bottom(lines);
        int height = item.AutoFit == TextAutoFit.Height ? Math.Max(1, (int)Math.Ceiling(bottom)) : frameHeight;
        string? error = null;
        if (bottom > height + 0.01f)
        {
            if (item.IgnoreOverflow)
            {
                while (lines.Count > 1 && lines[^1].Top + lines[^1].Height > height + 0.01f) lines.RemoveAt(lines.Count - 1);
            }
            else error = ObjectStrings.Object_RichText_Overflow;
        }
        return new RichTextDrawing(lines, styles, width, height, error) { Scale = scale };

        bool FitsAt(double factor)
        {
            var (l, s) = Set(item, runs, texts, factor, width, dpi);
            foreach (var style in s) style.Fonts.Dispose();
            return Bottom(l) <= frameHeight + 0.01f;
        }
    }

    private static float Bottom(List<Line> lines) => lines.Count == 0 ? 0 : lines[^1].Top + lines[^1].Height;

    /// <summary>Setzt alle Absätze mit dem Faktor <paramref name="scale"/> für die Schriftgrößen.</summary>
    private static (List<Line> Lines, List<RunStyle> Styles) Set(RichTextItem item, List<RichTextRun> runs, string[] texts, double scale, int width, DotPitch dpi)
    {
        var styles = new List<RunStyle>(runs.Count);
        foreach (var run in runs)
        {
            float size = (float)Math.Max(1, Units.ToDots(Clamp(run.FontHeightMm), dpi) * scale);
            var typeface = EmbeddedFonts.Resolve(run.FontFamily, run.Bold, run.Italic, out bool syntheticBold, out bool syntheticItalic);
            var font = new SKFont(typeface, size)
            {
                LinearMetrics = true,
                Subpixel = true,
                Hinting = SKFontHinting.None,
                Edging = SKFontEdging.Antialias,
                Embolden = syntheticBold,
                SkewX = syntheticItalic ? -0.2f : 0,
            };
            styles.Add(new RunStyle(new TextFonts(font, run.Bold, run.Italic, EmbeddedFonts.Fallback), run.Underline, run.Strikeout, run.Color ?? item.Color));
        }

        var lines = new List<Line>();
        float y = 0;
        int index = 0;
        foreach (var paragraph in (item.Paragraphs ?? []).Where(p => p is not null))
        {
            int count = (paragraph.Runs ?? []).Count(r => r is not null);
            var range = Enumerable.Range(index, count).ToList();
            index += count;
            double spacingMm = double.IsFinite(paragraph.LineSpacingMm) ? paragraph.LineSpacingMm : 0;
            float extra = (float)(Math.Sign(spacingMm) * Units.ToDots(Math.Abs(spacingMm), dpi) * scale);
            var align = Enum.IsDefined(paragraph.Alignment) ? paragraph.Alignment : TextAlign.Left;
            // Ein leerer Absatz ohne Stücke hat die Höhe der Standardschrift des Objekts bzw. des vorigen Stücks
            int fallback = range.Count > 0 ? range[0] : Math.Min(index, styles.Count) - 1;
            y = Paragraph(range, texts, styles, width, align, y, extra, fallback, lines, item.RightToLeft);
        }
        return (lines, styles);
    }

    /// <summary>Setzt einen Absatz ab der Höhe <paramref name="top"/> und liefert seine Unterkante.</summary>
    private static float Paragraph(List<int> runs, string[] texts, List<RunStyle> styles, int width, TextAlign align, float top, float extra,
        int fallback, List<Line> lines, bool rightToLeft)
    {
        // Wörter mit den Leerzeichen davor; Leerzeichen am Absatzanfang bleiben, am Ende entfallen
        var groups = new List<(List<Token> Spaces, List<Token> Word)>();
        var spaces = new List<Token>();
        var word = new List<Token>();
        foreach (int run in runs)
        {
            string text = texts[run].Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
            int i = 0;
            while (i < text.Length)
            {
                bool space = text[i] == ' ';
                int j = i;
                while (j < text.Length && (text[j] == ' ') == space) j++;
                if (space)
                {
                    if (word.Count > 0)
                    {
                        groups.Add((spaces, word));
                        spaces = [];
                        word = [];
                    }
                    spaces.Add(new Token(run, text[i..j], true));
                }
                else word.Add(new Token(run, text[i..j], false));
                i = j;
            }
        }
        if (word.Count > 0) groups.Add((spaces, word));

        float y = top;
        var line = new List<Token>();
        float used = 0;
        bool firstLine = true;
        float Measure(IEnumerable<Token> tokens) => tokens.Sum(t => styles[t.Run].Fonts.MeasureText(t.Text));

        for (int g = 0; g < groups.Count; g++)
        {
            var (before, text) = groups[g];
            float wordWidth = Measure(text);
            // Leerzeichen vor dem Wort: in der Zeile, und am Anfang des Absatzes; nach einem Umbruch entfallen sie
            bool keepSpaces = line.Count > 0 || (firstLine && g == 0);
            float spaceWidth = keepSpaces ? Measure(before) : 0;
            if (line.Count > 0 && used + spaceWidth + wordWidth > width)
            {
                y = Emit(line, styles, width, align, last: false, y, extra, fallback, lines, rightToLeft);
                firstLine = false;
                line = [];
                used = 0;
                keepSpaces = false;
                spaceWidth = 0;
            }
            if (keepSpaces) line.AddRange(before);
            used += spaceWidth;
            if (used + wordWidth <= width)
            {
                line.AddRange(text);
                used += wordWidth;
                continue;
            }
            // Zu langes Wort: zwischen Schriftzeichen teilen
            foreach (var token in text)
            {
                var elements = StringInfo.GetTextElementEnumerator(token.Text);
                var sb = new StringBuilder();
                while (elements.MoveNext())
                {
                    string element = elements.GetTextElement();
                    float advance = styles[token.Run].Fonts.MeasureText(element);
                    if (used + advance > width && (used > 0 || sb.Length > 0))
                    {
                        if (sb.Length > 0) line.Add(new Token(token.Run, sb.ToString(), false));
                        y = Emit(line, styles, width, align, last: false, y, extra, fallback, lines, rightToLeft);
                        firstLine = false;
                        line = [];
                        used = 0;
                        sb.Clear();
                    }
                    sb.Append(element);
                    used += advance;
                }
                if (sb.Length > 0) line.Add(new Token(token.Run, sb.ToString(), false));
            }
        }
        return Emit(line, styles, width, align, last: true, y, extra, fallback, lines, rightToLeft);
    }

    /// <summary>Hängt eine Zeile an: Höhe aus den Schriften, Lage der Stücke nach der Ausrichtung; Ergebnis ist ihre Unterkante.</summary>
    private static float Emit(List<Token> tokens, List<RunStyle> styles, int width, TextAlign align, bool last, float top, float extra,
        int fallback, List<Line> lines, bool rightToLeft)
    {
        float ascent = 0, descent = 0;
        var used = tokens.Select(t => t.Run).Distinct().ToList();
        if (used.Count == 0 && fallback >= 0 && fallback < styles.Count) used.Add(fallback);
        foreach (int run in used)
        {
            styles[run].Fonts.Primary.GetFontMetrics(out var m);
            ascent = Math.Max(ascent, -m.Ascent);
            descent = Math.Max(descent, m.Descent);
        }
        float height = Math.Max(0, ascent + descent + extra);
        string lineText = string.Concat(tokens.Select(t => t.Text));
        if (rightToLeft || Bidi.HasRightToLeft(lineText) || Bidi.NeedsShaping(lineText))
        {
            lines.Add(new Line(BidiPieces(tokens, styles, width, align, rightToLeft, lineText), top + ascent, top, height));
            return top + height;
        }
        float total = tokens.Sum(t => styles[t.Run].Fonts.MeasureText(t.Text));
        int gaps = tokens.Count(t => t.Space);
        float x = align switch
        {
            TextAlign.Center => (width - total) / 2,
            TextAlign.Right => width - total,
            _ => 0,
        };
        float stretch = align == TextAlign.Justify && !last && gaps > 0 ? Math.Max(0, (width - total) / gaps) : 0;
        x = Math.Max(0, x);
        var pieces = new List<Piece>(tokens.Count);
        foreach (var token in tokens)
        {
            float advance = styles[token.Run].Fonts.MeasureText(token.Text);
            pieces.Add(new Piece(token.Text, token.Run, x, advance));
            x += advance + (token.Space ? stretch : 0);
        }
        lines.Add(new Line(pieces, top + ascent, top, height));
        return top + height;
    }

    /// <summary>
    /// Stücke einer Zeile mit Text von rechts nach links bzw. Formung (B5: <see cref="Bidi"/>, <see cref="TextShaper"/>):
    /// Läufe in sichtbarer Reihenfolge, je Lauf die Stücke der Stile und Ersatzschriften (bei rechts nach links in
    /// umgekehrter Folge), geformt mit HarfBuzz. Die Ausrichtung bleibt absolut (links ist links); Blocksatz entfällt.
    /// </summary>
    private static List<Piece> BidiPieces(List<Token> tokens, List<RunStyle> styles, int width, TextAlign align, bool rightToLeft, string lineText)
    {
        // Zu jeder Stelle des Zeilentexts das Stück (Stil) der Eingabe
        var owner = new int[lineText.Length];
        int position = 0;
        foreach (var token in tokens)
        {
            for (int k = 0; k < token.Text.Length; k++) owner[position + k] = token.Run;
            position += token.Text.Length;
        }
        var pieces = new List<Piece>();
        float x = 0;
        foreach (var run in Bidi.VisualRuns(lineText, rightToLeft))
        {
            // Teile gleichen Stils innerhalb des Laufs
            var parts = new List<(int Style, string Text)>();
            int start = run.Start;
            for (int i = run.Start + 1; i <= run.Start + run.Length; i++)
            {
                if (i < run.Start + run.Length && owner[i] == owner[start]) continue;
                parts.Add((owner[start], lineText[start..i]));
                start = i;
            }
            if (run.RightToLeft) parts.Reverse();
            foreach (var (style, text) in parts)
            {
                var segments = styles[style].Fonts.Segments(text);
                IEnumerable<(string Text, SKFont Font)> ordered = run.RightToLeft ? Enumerable.Reverse(segments) : segments;
                foreach (var (part, font) in ordered)
                {
                    if ((run.RightToLeft || Bidi.NeedsShaping(part)) && TextShaper.Shape(font, part, run.RightToLeft) is { } shaped)
                    {
                        pieces.Add(new Piece(part, style, x, shaped.Advance, font, shaped));
                        x += shaped.Advance;
                    }
                    else
                    {
                        float advance = font.MeasureText(part);
                        pieces.Add(new Piece(part, style, x, advance, font));
                        x += advance;
                    }
                }
            }
        }
        float shift = align switch
        {
            TextAlign.Center => (width - x) / 2,
            TextAlign.Right => width - x,
            _ => 0,
        };
        shift = Math.Max(0, shift);
        for (int i = 0; i < pieces.Count; i++) pieces[i] = pieces[i] with { X = pieces[i].X + shift };
        return pieces;
    }

    /// <summary>Zeichnet ein geformtes bzw. einer Schrift zugeordnetes Stück.</summary>
    private static void DrawPiece(SKCanvas canvas, Piece piece, RunStyle style, float baseline, SKPaint paint)
    {
        if (piece.Shaped is { } shaped && piece.Font is { } shapedFont)
        {
            for (int i = 0; i < shaped.Glyphs.Length; i++)
            {
                using var glyph = shapedFont.GetGlyphPath(shaped.Glyphs[i]);
                if (glyph is null) continue;
                var p = shaped.Positions[i];
                glyph.Transform(SKMatrix.CreateTranslation(piece.X + p.X, baseline + p.Y));
                canvas.DrawPath(glyph, paint);
            }
            return;
        }
        if (piece.Font is { } font && !ReferenceEquals(font, style.Fonts.Primary))
        {
            using var path = font.GetTextPath(piece.Text, new SKPoint(piece.X, baseline));
            if (path is not null) canvas.DrawPath(path, paint);
            return;
        }
        style.Fonts.DrawText(canvas, piece.Text, piece.X, baseline, paint);
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, _width, _height));
        foreach (var line in _lines)
        {
            foreach (var piece in line.Pieces)
            {
                var style = _styles[piece.Run];
                using var paint = new SKPaint { Color = ShapeStyles.Ink(style.Color, color), IsAntialias = true, Style = SKPaintStyle.Fill };
                if (!string.IsNullOrWhiteSpace(piece.Text)) DrawPiece(canvas, piece, style, line.Baseline, paint);
                if (!style.Underline && !style.Strikeout) continue;
                var font = style.Fonts.Primary;
                font.GetFontMetrics(out var m);
                float thickness = Math.Max(1, m.UnderlineThickness is { } t && t > 0 ? t : font.Size / 14);
                if (style.Underline)
                {
                    float position = m.UnderlinePosition is { } u ? u : font.Size / 10;
                    canvas.DrawRect(piece.X, line.Baseline + position, piece.Advance, thickness, paint);
                }
                if (style.Strikeout)
                {
                    float position = m.StrikeoutPosition is { } s && s != 0 ? s : -font.Size * 0.3f;
                    float strike = m.StrikeoutThickness is { } st && st > 0 ? st : thickness;
                    canvas.DrawRect(piece.X, line.Baseline + position, piece.Advance, Math.Max(1, strike), paint);
                }
            }
        }
        canvas.Restore();
    }

    public override void Dispose()
    {
        foreach (var style in _styles) style.Fonts.Dispose();
        _styles.Clear();
    }

    private static double Clamp(double mm) => double.IsFinite(mm) ? Math.Clamp(mm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm) : TextItemBase.MinFontMm;
}
