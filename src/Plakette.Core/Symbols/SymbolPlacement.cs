// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Rendering;

namespace Plakette.Core.Symbols;

/// <summary>Darstellung eines eingefügten Symbols.</summary>
public enum SymbolLook
{
    /// <summary>Schwarz auf dem Etikett (das Symbol allein).</summary>
    Black,
    /// <summary>Weiß auf einer schwarzen Fläche: gefülltes Rechteck mit dem invertierten Symbol darüber, als Gruppe.</summary>
    WhiteOnBlack,
}

/// <summary>
/// Neue Objekte für ein Symbol der Bibliothek (Spezifikation 0.3 §7 C16b), nur aus vorhandenen Objektarten: schwarz ein
/// <see cref="SymbolItem"/>; weiß auf schwarz eine Gruppe aus einem gefüllten <see cref="RectangleItem"/> und dem
/// Symbol mit <see cref="LabelItem.Inverted"/> (ZPL <c>^FR</c>), so dass jede Druckersprache genau die Vorschau druckt.
/// </summary>
public static class SymbolPlacement
{
    /// <summary>Kleinste Größe eines Symbols in mm.</summary>
    public const double MinSizeMm = 2;

    /// <summary>Größte Größe eines Symbols in mm.</summary>
    public const double MaxSizeMm = 400;

    /// <summary>Größe neuer Symbole, wenn das Etikett groß genug ist (mm).</summary>
    public const double DefaultSizeMm = 15;

    /// <summary>Rand der schwarzen Fläche um das Symbol, als Anteil der Kante.</summary>
    public const double PlateMargin = 0.12;

    /// <summary>Rundung der Ecken der schwarzen Fläche (ZPL <c>^GB</c>, 0 … 8).</summary>
    public const int PlateRounding = 2;

    /// <summary>
    /// Vorschlag für die Größe eines neuen Symbols auf einem Etikett <paramref name="widthMm"/> × <paramref name="heightMm"/>:
    /// <see cref="DefaultSizeMm"/>, auf schmalen Etiketten (z. B. 6–12-mm-Band) drei Viertel der kleineren Kante, auf
    /// halbe Millimeter abgerundet.
    /// </summary>
    public static double SuggestedSize(double widthMm, double heightMm)
    {
        double smaller = Math.Min(widthMm, heightMm);
        if (!(smaller > 0)) return DefaultSizeMm;
        double size = Math.Min(DefaultSizeMm, Math.Floor(smaller * 0.75 * 2) / 2);
        return Math.Clamp(size, MinSizeMm, MaxSizeMm);
    }

    /// <summary>Das neue Objekt für <paramref name="symbol"/> in der Kantenlänge <paramref name="sizeMm"/> (oben links bei 0, 0).</summary>
    public static LabelItem Create(SymbolDefinition symbol, double sizeMm, SymbolLook look)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        double size = Math.Round(Math.Clamp(sizeMm, MinSizeMm, MaxSizeMm), 2);
        if (look == SymbolLook.Black)
            return new SymbolItem { Library = symbol.Library, SymbolId = symbol.Id, WidthMm = size, HeightMm = size };

        double margin = Math.Round(size * PlateMargin, 2);
        var plate = new RectangleItem { WidthMm = size, HeightMm = size, FillStyle = FillStyle.Solid, Rounding = PlateRounding };
        var mark = new SymbolItem
        {
            Library = symbol.Library, SymbolId = symbol.Id, X = margin, Y = margin,
            WidthMm = Math.Round(size - 2 * margin, 2), HeightMm = Math.Round(size - 2 * margin, 2), Inverted = true,
        };
        return new GroupItem { WidthMm = size, HeightMm = size, Items = [plate, mark] };
    }

    /// <summary>Das Symbol eines eingefügten Objekts (allein oder auf der schwarzen Fläche); null bei anderen Objekten.</summary>
    public static SymbolItem? SymbolOf(LabelItem? item) => item switch
    {
        SymbolItem symbol => symbol,
        GroupItem { Items: [RectangleItem, SymbolItem { Inverted: true } symbol] } => symbol,
        _ => null,
    };
}
