// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using HarfBuzzSharp;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>Geformter Text: Glyphen in sichtbarer Reihenfolge mit Lage (Ursprung auf der Grundlinie) und Vorschub.</summary>
/// <param name="Glyphs">Glyphen der Schrift.</param>
/// <param name="Positions">Lage jeder Glyphe relativ zum Anfang des Laufs.</param>
/// <param name="Clusters">Index des Zeichens im Text, zu dem die Glyphe gehört.</param>
/// <param name="Advance">Vorschub des ganzen Laufs.</param>
internal sealed record ShapedRun(ushort[] Glyphs, SKPoint[] Positions, int[] Clusters, float Advance);

/// <summary>
/// Formt Text mit HarfBuzz (HarfBuzzSharp, MIT): Ligaturen, Kontextformen (Arabisch), indische Schriften, kombinierende
/// Zeichen, Richtung. Die HarfBuzz-Schrift wird je Skia-Schrift einmal angelegt und gemerkt.
/// </summary>
internal static class TextShaper
{
    /// <summary>Maßstab der HarfBuzz-Schrift (Einheiten je Schriftgröße 1); Ergebnisse werden auf die Skia-Größe umgerechnet.</summary>
    private const int Scale = 512;

    /// <summary>So viele Schriften werden höchstens gemerkt (danach wird jedes Mal neu angelegt).</summary>
    private const int CacheLimit = 256;

    private static readonly ConcurrentDictionary<SKTypeface, Font?> s_fonts = new(ReferenceEqualityComparer.Instance);

    /// <summary>Formt <paramref name="text"/> mit <paramref name="font"/> (Größe und Streckung wie eingestellt); null, wenn HarfBuzz die Schrift nicht lesen kann.</summary>
    public static ShapedRun? Shape(SKFont font, string text, bool rightToLeft)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (text.Length == 0) return new ShapedRun([], [], [], 0);
        var hb = FontFor(font.Typeface ?? SKTypeface.Default);
        if (hb is null) return null;
        using var buffer = new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(text);
        buffer.Direction = rightToLeft ? Direction.RightToLeft : Direction.LeftToRight;
        buffer.GuessSegmentProperties();
        hb.Shape(buffer);
        var infos = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;
        float sx = font.Size / Scale * font.ScaleX;
        float sy = font.Size / Scale;
        var glyphs = new ushort[infos.Length];
        var points = new SKPoint[infos.Length];
        var clusters = new int[infos.Length];
        float x = 0;
        for (int i = 0; i < infos.Length; i++)
        {
            glyphs[i] = (ushort)infos[i].Codepoint;
            clusters[i] = (int)infos[i].Cluster;
            points[i] = new SKPoint(x + positions[i].XOffset * sx, -positions[i].YOffset * sy);
            x += positions[i].XAdvance * sx;
        }
        return new ShapedRun(glyphs, points, clusters, x);
    }

    private static Font? FontFor(SKTypeface typeface)
    {
        if (s_fonts.TryGetValue(typeface, out var cached)) return cached;
        var font = Create(typeface);
        return s_fonts.Count < CacheLimit ? s_fonts.GetOrAdd(typeface, font) : font;
    }

    private static Font? Create(SKTypeface typeface)
    {
        try
        {
            var asset = typeface.OpenStream(out int index);
            if (asset is null) return null;
            int size = asset.Length;
            if (size <= 0)
            {
                asset.Dispose();
                return null;
            }
            Blob blob;
            IntPtr memory = asset.GetMemoryBase();
            if (memory != IntPtr.Zero)
            {
                blob = new Blob(memory, size, MemoryMode.ReadOnly, asset.Dispose);
            }
            else
            {
                IntPtr copy = Marshal.AllocCoTaskMem(size);
                asset.Read(copy, size);
                asset.Dispose();
                blob = new Blob(copy, size, MemoryMode.ReadOnly, () => Marshal.FreeCoTaskMem(copy));
            }
            using (blob)
            {
                blob.MakeImmutable();
                using var face = new Face(blob, index) { Index = index, UnitsPerEm = typeface.UnitsPerEm };
                var font = new Font(face);
                font.SetScale(Scale, Scale);
                font.SetFunctionsOpenType();
                return font;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.TraceWarning($"Plakette: Schrift für die Formung nicht lesbar: {ex.GetType().Name}");
            return null;
        }
    }
}
