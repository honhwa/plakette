// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>Eine Zelle einer gesetzten Tabelle (Punkte relativ zur oberen linken Ecke der Tabelle).</summary>
/// <param name="Row">Erste Zeile.</param>
/// <param name="Column">Erste Spalte.</param>
/// <param name="RowSpan">Zeilen, über die sie reicht.</param>
/// <param name="ColumnSpan">Spalten, über die sie reicht.</param>
/// <param name="Bounds">Rechteck der Zelle.</param>
/// <param name="Inner">Rechteck innerhalb des Innenabstands – der Behälter des Zellobjekts.</param>
/// <param name="Item">Inhalt der Zelle; null = leer.</param>
internal sealed record TableCellLayout(int Row, int Column, int RowSpan, int ColumnSpan, DotRect Bounds, DotRect Inner, LabelItem? Item);

/// <summary>
/// Tabelle (<see cref="TableItem"/>): Spalten und Zeilen mit ihren Breiten und Höhen (jede Kante einmal aus der Summe in
/// mm gerundet), Zellen von links nach rechts in die nächste freie Spalte gelegt (verbundene Zellen belegen mehrere
/// Spalten und Zeilen, Zeilen darunter überspringen sie). Gezeichnet werden nur die Linien: außen ein Rahmen nach innen
/// wie <c>^GB</c>, innen (mit <see cref="TableItem.InnerBorders"/>) mittig auf den Kanten zwischen verschiedenen Zellen.
/// Die Objekte der Zellen legt <see cref="LabelArrangement"/> als eigene Objekte in die Zellen (Druck nativ, wo möglich).
/// Mehr Zellen in einer Zeile, als Spalten frei sind, und eine Tabelle ohne Spalten oder Zeilen sind Fehler am Objekt.
/// </summary>
internal sealed class TableDrawing : ItemDrawing
{
    private readonly int _width, _height, _thickness;
    private readonly LineStyle _style;
    private readonly string? _color, _error;

    private TableDrawing(int width, int height, int thickness, LineStyle style, string? color, List<TableCellLayout> cells, List<(DotRect Rect, bool Vertical)> lines, string? error)
    {
        _width = width;
        _height = height;
        _thickness = thickness;
        _style = style;
        _color = color;
        Cells = cells;
        InnerLines = lines;
        _error = error;
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    /// <summary>Die Zellen in Reihenfolge der Zeilen.</summary>
    public IReadOnlyList<TableCellLayout> Cells { get; }

    /// <summary>Die Linien zwischen den Zellen als Rechtecke (ohne den äußeren Rahmen).</summary>
    public IReadOnlyList<(DotRect Rect, bool Vertical)> InnerLines { get; }

    /// <summary>Strichstärke in Punkten (0 = keine Linien).</summary>
    public int Thickness => _thickness;

    /// <summary>Strichart der Linien.</summary>
    public LineStyle Style => _style;

    /// <summary>Die Linien sind weiß (Löschen oder helle Farbe).</summary>
    public bool White => _style == LineStyle.Erase || ShapeStyles.IsLight(_color);

    public static TableDrawing Create(TableItem table, DotPitch dpi)
    {
        var columns = (table.Columns ?? []).Where(c => c is not null).ToList();
        var rows = (table.Rows ?? []).Where(r => r is not null).ToList();
        int[] xs = Edges(columns.Select(c => c.WidthMm), dpi);
        int[] ys = Edges(rows.Select(r => r.HeightMm), dpi);
        int width = Math.Max(1, xs[^1]), height = Math.Max(1, ys[^1]);
        double thicknessMm = double.IsFinite(table.BorderThicknessMm) ? Math.Max(0, table.BorderThicknessMm) : 0;
        int thickness = thicknessMm > 0 ? Math.Min(LabelLayout.Dots(thicknessMm, dpi), Math.Min(width, height)) : 0;
        var style = Enum.IsDefined(table.BorderStyle) ? table.BorderStyle : LineStyle.Solid;
        if (style == LineStyle.None) thickness = 0;
        int padding = Units.ToDots(double.IsFinite(table.CellPaddingMm) ? Math.Max(0, table.CellPaddingMm) : 0, dpi);

        string? error = columns.Count == 0 || rows.Count == 0 ? ObjectStrings.Object_Table_Empty : null;
        int n = columns.Count, m = rows.Count;
        var owner = new int[m, n];
        for (int i = 0; i < m; i++)
            for (int j = 0; j < n; j++) owner[i, j] = -1;
        var cells = new List<TableCellLayout>();
        for (int i = 0; i < m && error is null; i++)
        {
            int column = 0;
            foreach (var cell in (rows[i].Cells ?? []).Where(c => c is not null))
            {
                while (column < n && owner[i, column] >= 0) column++;
                if (column >= n)
                {
                    error = string.Format(CultureInfo.CurrentCulture, ObjectStrings.Object_Table_TooManyCells, i + 1);
                    break;
                }
                int columnSpan = Math.Clamp(cell.ColumnSpan, 1, n - column), rowSpan = Math.Clamp(cell.RowSpan, 1, m - i);
                for (int r = i; r < i + rowSpan; r++)
                    for (int c = column; c < column + columnSpan; c++)
                        if (owner[r, c] < 0) owner[r, c] = cells.Count;
                var bounds = new DotRect(xs[column], ys[i], xs[column + columnSpan] - xs[column], ys[i + rowSpan] - ys[i]);
                var inner = new DotRect(bounds.X + padding, bounds.Y + padding, Math.Max(0, bounds.Width - 2 * padding), Math.Max(0, bounds.Height - 2 * padding));
                cells.Add(new TableCellLayout(i, column, rowSpan, columnSpan, bounds, inner, cell.Item));
                column += columnSpan;
            }
        }
        // Leere Plätze (Zeilen mit weniger Zellen) sind je eine eigene Zelle ohne Inhalt
        int next = cells.Count;
        for (int i = 0; i < m; i++)
            for (int j = 0; j < n; j++)
                if (owner[i, j] < 0) owner[i, j] = next++;

        var lines = new List<(DotRect Rect, bool Vertical)>();
        if (thickness > 0 && table.InnerBorders && error is null)
        {
            int half = thickness / 2;
            for (int j = 1; j < n; j++)
            {
                int? start = null;
                for (int i = 0; i <= m; i++)
                {
                    bool edge = i < m && owner[i, j - 1] != owner[i, j];
                    if (edge && start is null) start = i;
                    if (!edge && start is { } s)
                    {
                        lines.Add((Clip(new DotRect(xs[j] - half, ys[s], thickness, ys[i] - ys[s]), width, height), true));
                        start = null;
                    }
                }
            }
            for (int i = 1; i < m; i++)
            {
                int? start = null;
                for (int j = 0; j <= n; j++)
                {
                    bool edge = j < n && owner[i - 1, j] != owner[i, j];
                    if (edge && start is null) start = j;
                    if (!edge && start is { } s)
                    {
                        lines.Add((Clip(new DotRect(xs[s], ys[i] - half, xs[j] - xs[s], thickness), width, height), false));
                        start = null;
                    }
                }
            }
            lines.RemoveAll(l => l.Rect.IsEmpty);
        }
        return new TableDrawing(width, height, thickness, style, table.Color, cells, lines, error);
    }

    /// <summary>Kanten aus den Größen in mm: jede Kante einmal aus der Summe gerundet.</summary>
    private static int[] Edges(IEnumerable<double> sizes, DotPitch dpi)
    {
        var edges = new List<int> { 0 };
        double sum = 0;
        foreach (var size in sizes)
        {
            sum += double.IsFinite(size) ? Math.Max(0, size) : 0;
            edges.Add(Math.Max(edges[^1], Units.ToDots(sum, dpi)));
        }
        return [.. edges];
    }

    private static DotRect Clip(DotRect rect, int width, int height)
    {
        int x = Math.Max(0, rect.X), y = Math.Max(0, rect.Y);
        int right = Math.Min(width, rect.Right), bottom = Math.Min(height, rect.Bottom);
        return new DotRect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }

    public override void Draw(SKCanvas canvas, SKColor color)
    {
        if (_thickness <= 0) return;
        if (ShapeStyles.IsDashed(_style))
        {
            using var stroke = ShapeStyles.StrokePaint(_style, _color, color, _thickness, false);
            if (stroke is null) return;
            float half = _thickness / 2f;
            canvas.DrawRect(new SKRect(half, half, _width - half, _height - half), stroke);
            foreach (var (line, vertical) in InnerLines)
            {
                if (vertical) canvas.DrawLine(line.X + half, line.Y, line.X + half, line.Bottom, stroke);
                else canvas.DrawLine(line.X, line.Y + half, line.Right, line.Y + half, stroke);
            }
            return;
        }
        using var paint = Fill(_style == LineStyle.Erase ? ShapeStyles.Paper(color) : ShapeStyles.Ink(_color, color), false);
        using var frame = new SKPath { FillType = SKPathFillType.EvenOdd };
        frame.AddRect(new SKRect(0, 0, _width, _height));
        if (2 * _thickness < Math.Min(_width, _height)) frame.AddRect(new SKRect(_thickness, _thickness, _width - _thickness, _height - _thickness));
        canvas.DrawPath(frame, paint);
        foreach (var (line, _) in InnerLines) canvas.DrawRect(line.X, line.Y, line.Width, line.Height, paint);
    }
}
