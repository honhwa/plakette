// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Globalization;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Schriften für Vorschau und Grafikdruck. Inter (Regular und Bold, SIL OFL 1.1, aus Avalonia.Fonts.Inter) ist in
/// Plakette.Core eingebettet: Das Rendering braucht keine Systemschriften und sieht auf jedem System gleich aus.
/// </summary>
internal static class EmbeddedFonts
{
    /// <summary>Name der eingebetteten Familie (Standard der Grafikschrift).</summary>
    public const string InterFamily = "Inter";

    private const string ResourcePrefix = "Plakette.Core.Rendering.Fonts.";

    private static readonly Lazy<SKTypeface> s_bold = new(() => Load("Inter-Bold.ttf"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<SKTypeface> s_regular = new(() => Load("Inter-Regular.ttf"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly ConcurrentDictionary<(string Family, bool Bold, bool Italic), SKTypeface?> s_system = new();
    private static readonly Lazy<float> s_interBoldAsciiAdvance = new(() => AsciiAdvancePerEm(InterBold), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly ConcurrentDictionary<(SKTypeface Typeface, bool Embolden), (float Top, float Bottom)> s_latinExtent = new();
    private static readonly ConcurrentDictionary<(int Codepoint, bool Bold, bool Italic), SKTypeface?> s_fallback = new();

    /// <summary>So viele Ersatzschriften-Anfragen werden höchstens gemerkt (danach wird jedes Mal gefragt).</summary>
    private const int FallbackCacheLimit = 8192;

    /// <summary>Lateinische Schrift für <see cref="LatinExtentPerEm"/>: druckbares ASCII, Latin-1 und Latin Extended-A.</summary>
    private static readonly string s_latinSample = string.Concat(
        Enumerable.Range(0x20, 0x7F - 0x20).Concat(Enumerable.Range(0xA0, 0x180 - 0xA0)).Select(c => (char)c));

    /// <summary>Inter Bold – Vorschau der Druckerschrift 0 und der fetten Grafikschrift.</summary>
    public static SKTypeface InterBold => s_bold.Value;

    /// <summary>Inter Regular – Grafikschrift und Klarschriftzeile der Barcodes.</summary>
    public static SKTypeface InterRegular => s_regular.Value;

    /// <summary>Mittlere Vorschubbreite der druckbaren ASCII-Zeichen (U+0020 … U+007E) von Inter Bold je Schriftgröße 1.</summary>
    public static float InterBoldAsciiAdvancePerEm => s_interBoldAsciiAdvance.Value;

    /// <summary>
    /// Schrift einer Grafikschrift: „Inter“ (oder leer) → eingebettet; sonst die Systemschrift, wenn es sie gibt, sonst
    /// wieder Inter. <paramref name="syntheticBold"/>/<paramref name="syntheticItalic"/>: Der Schnitt fehlt und wird
    /// nachgebildet (Verstärken bzw. Schrägstellen).
    /// </summary>
    public static SKTypeface Resolve(string? family, bool bold, bool italic, out bool syntheticBold, out bool syntheticItalic) =>
        Resolve(family, bold, italic, out syntheticBold, out syntheticItalic, out _);

    /// <summary>
    /// Wie <see cref="Resolve(string?, bool, bool, out bool, out bool)"/>, mit Schriftzuordnung und Ersatztabelle
    /// (<see cref="FontMap"/>): erst die Zuordnung von Familie und Schnitt, dann die Systemschrift, dann der Ersatz aus der
    /// Tabelle, zuletzt Inter. <paramref name="substituted"/>: Die verlangte Familie gibt es nicht, es gilt ein Ersatz.
    /// </summary>
    public static SKTypeface Resolve(string? family, bool bold, bool italic, out bool syntheticBold, out bool syntheticItalic, out bool substituted)
    {
        SKTypeface? typeface = null;
        substituted = false;
        if (!string.IsNullOrWhiteSpace(family) && !string.Equals(family.Trim(), InterFamily, StringComparison.OrdinalIgnoreCase))
        {
            string wanted = family.Trim();
            var map = FontMap.Current;
            if (FontMap.Map(map, wanted, bold, italic) is { } mapping)
            {
                int weight = mapping.TargetWeight is { } w ? Math.Clamp(w, 100, 900) : bold ? (int)SKFontStyleWeight.Bold : (int)SKFontStyleWeight.Normal;
                typeface = s_system.GetOrAdd((mapping.Target.Trim().ToLowerInvariant() + "|" + weight, bold, italic), key => MatchSystem(mapping.Target.Trim(), weight, key.Italic));
            }
            typeface ??= s_system.GetOrAdd((wanted.ToLowerInvariant(), bold, italic), key => MatchSystem(wanted, key.Bold, key.Italic));
            if (typeface is null)
            {
                substituted = true;
                if (FontMap.Substitute(map, wanted) is { } replacement && !string.Equals(replacement, InterFamily, StringComparison.OrdinalIgnoreCase))
                    typeface = s_system.GetOrAdd((replacement.ToLowerInvariant(), bold, italic), key => MatchSystem(replacement, key.Bold, key.Italic));
            }
        }

        if (typeface is null)
        {
            syntheticBold = false;
            syntheticItalic = italic;
            return bold ? InterBold : InterRegular;
        }
        syntheticBold = bold && typeface.FontWeight < (int)SKFontStyleWeight.SemiBold;
        syntheticItalic = italic && typeface.FontSlant == SKFontStyleSlant.Upright;
        return typeface;
    }

    /// <summary>
    /// Ersatzschrift der Grafikschrift: eine Systemschrift, die das Unicode-Zeichen <paramref name="codepoint"/> enthält
    /// (z. B. eine chinesische Schrift für „你“), im passenden Schnitt; ohne solche Schrift null – dann zeigt die Schrift ihr
    /// Ersatzzeichen. Ergebnisse werden gemerkt.
    /// </summary>
    public static SKTypeface? Fallback(int codepoint, bool bold, bool italic)
    {
        var key = (codepoint, bold, italic);
        if (s_fallback.TryGetValue(key, out var cached)) return cached;
        var typeface = MatchCharacter(codepoint, bold, italic);
        if (s_fallback.Count < FallbackCacheLimit) typeface = s_fallback.GetOrAdd(key, typeface);
        return typeface;
    }

    private static SKTypeface? MatchCharacter(int codepoint, bool bold, bool italic)
    {
        if (codepoint is < 0 or > 0x10FFFF || (codepoint <= 0xFFFF && char.IsControl((char)codepoint))) return null;
        try
        {
            var style = new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            var match = SKFontManager.Default.MatchCharacter(null, style, null, codepoint);
            return match is not null && match.ContainsGlyph(codepoint) ? match : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    /// Senkrechte Ausdehnung je Schriftgröße 1 (oben negativ): die Schriftmaße (Ascent, Descent) vereinigt mit der Tinte
    /// der lateinischen Schrift samt Akzenten (U+0020 … U+017F, z. B. „Å“ ragt bei Inter über den Ascent).
    /// </summary>
    public static (float Top, float Bottom) LatinExtentPerEm(SKTypeface typeface, bool embolden)
    {
        ArgumentNullException.ThrowIfNull(typeface);
        return s_latinExtent.GetOrAdd((typeface, embolden), static key =>
        {
            const float size = 1000;
            using var font = new SKFont(key.Typeface, size)
            {
                LinearMetrics = true,
                Subpixel = true,
                Hinting = SKFontHinting.None,
                Embolden = key.Embolden,
            };
            font.GetFontMetrics(out var m);
            var ink = TextBlock.InkOf(font, s_latinSample);
            float top = Math.Min(m.Ascent, ink.Top), bottom = Math.Max(m.Descent, ink.Bottom);
            // Schrift ohne brauchbare Maße: übliche Verhältnisse
            if (!(bottom - top > 0) || !float.IsFinite(top) || !float.IsFinite(bottom)) return (-0.8f, 0.2f);
            return (top / size, bottom / size);
        });
    }

    /// <summary>Vergisst die gefundenen Systemschriften (nach einer neuen Schriftzuordnung).</summary>
    internal static void ClearSystemCache() => s_system.Clear();

    private static SKTypeface? MatchSystem(string family, bool bold, bool italic) =>
        MatchSystem(family, bold ? (int)SKFontStyleWeight.Bold : (int)SKFontStyleWeight.Normal, italic);

    private static SKTypeface? MatchSystem(string family, int weight, bool italic)
    {
        try
        {
            var style = new SKFontStyle(weight, (int)SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            var match = SKFontManager.Default.MatchFamily(family, style);
            // Manche Systeme liefern statt „nicht gefunden“ die Standardschrift – dann lieber Inter
            if (match is null || !string.Equals(match.FamilyName, family, StringComparison.OrdinalIgnoreCase)) return null;
            return match;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static float AsciiAdvancePerEm(SKTypeface typeface)
    {
        using var font = new SKFont(typeface, 1000) { LinearMetrics = true, Subpixel = true, Hinting = SKFontHinting.None };
        float sum = 0;
        int count = 0;
        for (char c = ' '; c <= '~'; c++)
        {
            sum += font.MeasureText(c.ToString());
            count++;
        }
        return sum / count / 1000f;
    }

    private static SKTypeface Load(string file)
    {
        using var stream = typeof(EmbeddedFonts).Assembly.GetManifestResourceStream(ResourcePrefix + file)
            ?? throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_FontMissing, file));
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var data = SKData.CreateCopy(memory.ToArray());
        return SKTypeface.FromData(data)
            ?? throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Render_FontMissing, file));
    }
}
