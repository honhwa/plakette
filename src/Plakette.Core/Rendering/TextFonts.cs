// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Schrift eines Textes samt Ersatzschriften: Schriftzeichen, die die Schrift nicht enthält (z. B. Chinesisch in Inter),
/// kommen aus einer Schrift, die der Ersatz-Lieferant nennt (für die Grafikschrift eine Systemschrift, siehe
/// <see cref="EmbeddedFonts.Fallback"/>). Gibt es keine, bleibt es beim Ersatzzeichen der Schrift – das Rendering setzt
/// keine Systemschriften voraus. Messen, Umrisse und Zeichnen gehen stückweise je Schrift; Ersatzstücke werden als
/// Umriss gezeichnet, damit auch Farbschriften (Emoji) einfarbig bleiben.
/// </summary>
internal sealed class TextFonts : IDisposable
{
    private readonly SKFont _primary;
    private readonly bool _bold, _italic;
    private readonly Func<int, bool, bool, SKTypeface?>? _fallback;
    private readonly Dictionary<SKTypeface, SKFont> _fallbackFonts = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// <paramref name="primary"/> ist fertig eingestellt (Größe, Streckung …); <paramref name="fallback"/> liefert zu
    /// einem Unicode-Zeichen eine Schrift, die es enthält (oder null), null = ohne Ersatzschriften.
    /// </summary>
    public TextFonts(SKFont primary, bool bold, bool italic, Func<int, bool, bool, SKTypeface?>? fallback)
    {
        ArgumentNullException.ThrowIfNull(primary);
        _primary = primary;
        _bold = bold;
        _italic = italic;
        _fallback = fallback;
    }

    /// <summary>Die eigentliche Schrift.</summary>
    public SKFont Primary => _primary;

    /// <summary>
    /// Teilt <paramref name="text"/> in Stücke je Schrift, an Grenzen von Schriftzeichen (Grapheme). Ein Schriftzeichen
    /// bleibt bei der eigentlichen Schrift, wenn sie alle seine Zeichen enthält oder keine Ersatzschrift sein erstes
    /// Zeichen hat.
    /// </summary>
    internal IReadOnlyList<(string Text, SKFont Font)> Segments(string text)
    {
        if (_fallback is null || text.Length == 0 || _primary.ContainsGlyphs(text)) return [(text, _primary)];
        var segments = new List<(string, SKFont)>();
        var current = new StringBuilder();
        SKFont? currentFont = null;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            var font = FontFor(element);
            if (currentFont is not null && !ReferenceEquals(font, currentFont))
            {
                segments.Add((current.ToString(), currentFont));
                current.Clear();
            }
            currentFont = font;
            current.Append(element);
        }
        if (currentFont is not null) segments.Add((current.ToString(), currentFont));
        return segments;
    }

    /// <summary>Vorschub von <paramref name="text"/> (Summe der Stücke).</summary>
    public float MeasureText(string text)
    {
        var segments = Segments(text);
        if (segments.Count == 1) return segments[0].Font.MeasureText(segments[0].Text);
        float sum = 0;
        foreach (var (part, font) in segments) sum += font.MeasureText(part);
        return sum;
    }

    /// <summary>Umrisse von <paramref name="text"/> mit Ursprung (<paramref name="x"/>, Grundlinie <paramref name="y"/>).</summary>
    public SKPath GetTextPath(string text, float x, float y)
    {
        var segments = Segments(text);
        if (segments.Count == 1) return segments[0].Font.GetTextPath(segments[0].Text, new SKPoint(x, y));
        var path = new SKPath();
        foreach (var (part, font) in segments)
        {
            using var piece = font.GetTextPath(part, new SKPoint(x, y));
            if (piece is not null) path.AddPath(piece);
            x += font.MeasureText(part);
        }
        return path;
    }

    /// <summary>Zeichnet <paramref name="text"/> mit Ursprung (<paramref name="x"/>, Grundlinie <paramref name="y"/>).</summary>
    public void DrawText(SKCanvas canvas, string text, float x, float y, SKPaint paint)
    {
        foreach (var (part, font) in Segments(text))
        {
            if (ReferenceEquals(font, _primary))
            {
                canvas.DrawText(part, x, y, font, paint);
            }
            else
            {
                using var path = font.GetTextPath(part, new SKPoint(x, y));
                if (path is not null) canvas.DrawPath(path, paint);
            }
            x += font.MeasureText(part);
        }
    }

    private SKFont FontFor(string element)
    {
        if (_primary.ContainsGlyphs(element)) return _primary;
        int codepoint = FirstCodepoint(element);
        if (codepoint < 0) return _primary;
        var typeface = _fallback!(codepoint, _bold, _italic);
        if (typeface is null || !typeface.ContainsGlyph(codepoint)) return _primary;
        if (_fallbackFonts.TryGetValue(typeface, out var cached)) return cached;
        var font = new SKFont(typeface, _primary.Size)
        {
            LinearMetrics = true,
            Subpixel = true,
            Hinting = SKFontHinting.None,
            Edging = SKFontEdging.Antialias,
            ScaleX = _primary.ScaleX,
            Embolden = _bold && typeface.FontWeight < (int)SKFontStyleWeight.SemiBold,
            SkewX = _italic && typeface.FontSlant == SKFontStyleSlant.Upright ? -0.2f : 0,
        };
        _fallbackFonts.Add(typeface, font);
        return font;
    }

    /// <summary>Das erste Unicode-Zeichen von <paramref name="text"/>; eine einzelne Ersatzzeichen-Hälfte → -1.</summary>
    private static int FirstCodepoint(string text)
    {
        if (text.Length == 0 || char.IsLowSurrogate(text[0])) return -1;
        if (!char.IsHighSurrogate(text[0])) return text[0];
        return text.Length > 1 && char.IsLowSurrogate(text[1]) ? char.ConvertToUtf32(text[0], text[1]) : -1;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var font in _fallbackFonts.Values) font.Dispose();
        _fallbackFonts.Clear();
        _primary.Dispose();
    }
}
