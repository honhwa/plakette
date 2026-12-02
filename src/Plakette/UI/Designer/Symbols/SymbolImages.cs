// SPDX-License-Identifier: MIT
using Avalonia.Media.Imaging;
using Plakette.Core.Rendering;
using Plakette.Core.Symbols;
using Plakette.UI.Rendering;

namespace Plakette.UI.Designer;

/// <summary>
/// Vorschaubilder der Symbole für die Symbolbibliothek (Spezifikation 0.3 §7 C16b), gezeichnet wie im Druck
/// (<see cref="SymbolPreview"/>) und je Symbol, Größe und Darstellung einmal im Prozess zwischengespeichert. Die Bilder
/// zeigen das Symbol auf weißem Etikett – in heller und dunkler Darstellung gleich, wie die Arbeitsfläche.
/// </summary>
internal static class SymbolImages
{
    private static readonly Dictionary<(string Library, string Id, int Pixels, SymbolLook Look), Bitmap> s_cache = [];
    private static readonly Lock s_lock = new();

    /// <summary>Das Bild von <paramref name="symbol"/> mit <paramref name="pixels"/> × <paramref name="pixels"/> Pixeln.</summary>
    public static Bitmap For(SymbolDefinition symbol, int pixels, SymbolLook look = SymbolLook.Black)
    {
        var key = (symbol.Library, symbol.Id, pixels, look);
        lock (s_lock)
        {
            if (s_cache.TryGetValue(key, out var cached)) return cached;
            using var rendered = SymbolPreview.Render(symbol, pixels, look);
            var bitmap = PreviewBitmap.ToAvalonia(rendered);
            s_cache[key] = bitmap;
            return bitmap;
        }
    }
}
