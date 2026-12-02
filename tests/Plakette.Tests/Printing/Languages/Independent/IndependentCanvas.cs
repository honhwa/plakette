// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Eigene Zeichenfläche der unabhängigen Prüf-Leser (Spezifikation 0.3 §4.7 Nr. 2): ein Feld je Druckpunkt, <c>true</c> =
/// schwarz. Ursprung oben links, x nach rechts, y nach unten (Lage des Etiketts, wie man es liest). Nutzt bewusst keinen
/// Code von Plakette, nur .NET.
/// </summary>
internal sealed class IndependentCanvas
{
    private readonly bool[,] _dots;

    /// <summary>Leere (weiße) Fläche.</summary>
    public IndependentCanvas(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        _dots = new bool[width, height];
    }

    /// <summary>Breite in Punkten.</summary>
    public int Width => _dots.GetLength(0);

    /// <summary>Höhe in Punkten.</summary>
    public int Height => _dots.GetLength(1);

    /// <summary>Ein Punkt; außerhalb der Fläche weiß (lesen) bzw. ohne Wirkung (schreiben).</summary>
    public bool this[int x, int y]
    {
        get => Contains(x, y) && _dots[x, y];
        set
        {
            if (Contains(x, y)) _dots[x, y] = value;
        }
    }

    /// <summary>Liegt der Punkt auf der Fläche?</summary>
    public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    /// <summary>Zahl der schwarzen Punkte.</summary>
    public int BlackCount()
    {
        int count = 0;
        foreach (bool dot in _dots)
            if (dot) count++;
        return count;
    }

    /// <summary>Um 180° gedreht (Punkt x, y → Breite − 1 − x, Höhe − 1 − y).</summary>
    public IndependentCanvas Rotated180() => Map(Width, Height, (x, y) => this[Width - 1 - x, Height - 1 - y]);

    /// <summary>Waagerecht gespiegelt (x → Breite − 1 − x).</summary>
    public IndependentCanvas Mirrored() => Map(Width, Height, (x, y) => this[Width - 1 - x, y]);

    /// <summary>Schwarz und weiß vertauscht.</summary>
    public IndependentCanvas Inverted() => Map(Width, Height, (x, y) => !this[x, y]);

    /// <summary>
    /// Der Ausschnitt ab (<paramref name="left"/>, <paramref name="top"/>) in der Größe <paramref name="width"/> ×
    /// <paramref name="height"/>; was außerhalb dieser Fläche liegt, ist weiß.
    /// </summary>
    public IndependentCanvas Cropped(int left, int top, int width, int height) => Map(width, height, (x, y) => this[left + x, top + y]);

    /// <summary>Gleich große Fläche, Inhalt um (<paramref name="dx"/>, <paramref name="dy"/>) verschoben; was hinausfällt, entfällt.</summary>
    public IndependentCanvas Shifted(int dx, int dy) => Map(Width, Height, (x, y) => this[x - dx, y - dy]);

    /// <summary>
    /// Fläche aus Textzeilen für Handfälle: <c>#</c> = schwarz, <c>.</c> = weiß; alle Zeilen gleich lang.
    /// </summary>
    public static IndependentCanvas FromRows(params string[] rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        int width = rows.Length == 0 ? 0 : rows[0].Length;
        var canvas = new IndependentCanvas(width, rows.Length);
        for (int y = 0; y < rows.Length; y++)
        {
            if (rows[y].Length != width) throw new ArgumentException("Zeilen ungleich lang.", nameof(rows));
            for (int x = 0; x < width; x++) canvas[x, y] = rows[y][x] == '#';
        }
        return canvas;
    }

    /// <summary>
    /// null = Punkt für Punkt gleich; sonst eine kurze Beschreibung des Unterschieds (Größe oder Zahl der abweichenden
    /// Punkte, der erste davon und das umschließende Rechteck aller Abweichungen).
    /// </summary>
    public string? Difference(IndependentCanvas expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (expected.Width != Width || expected.Height != Height)
            return $"Größe {Width} × {Height} statt {expected.Width} × {expected.Height} Punkte";
        int count = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        string? first = null;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                if (_dots[x, y] == expected._dots[x, y]) continue;
                count++;
                first ??= $"({x}, {y}) ist {(_dots[x, y] ? "schwarz" : "weiß")}";
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }
        return count == 0 ? null : $"{count} Punkte verschieden, zuerst {first}, Bereich x {minX}…{maxX}, y {minY}…{maxY}";
    }

    /// <summary>Die Fläche als Textzeilen (<c>#</c>/<c>.</c>), für Meldungen kleiner Handfälle.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++) text.Append(_dots[x, y] ? '#' : '.');
            text.Append('\n');
        }
        return text.ToString();
    }

    private static IndependentCanvas Map(int width, int height, Func<int, int, bool> source)
    {
        var result = new IndependentCanvas(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                result._dots[x, y] = source(x, y);
        return result;
    }
}
