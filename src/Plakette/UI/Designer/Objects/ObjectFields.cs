// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;

namespace Plakette.UI.Designer;

/// <summary>Inhalt einer Tabellenzelle im Zellen-Editor.</summary>
internal enum CellContent { Empty, Text, Barcode }

/// <summary>Änderungen an einer Tabelle aus den Eigenschaften: Zahl der Spalten und Zeilen, Maße, Zellen und ihr Inhalt.</summary>
internal static class TableEditing
{
    /// <summary>Höchstzahl der Spalten bzw. Zeilen im Designer.</summary>
    public const int MaxCount = 50;

    /// <summary>Setzt die Zahl der Spalten: neue bekommen 20 mm und in jeder Zeile eine leere Zelle; überzählige Zellen entfallen.</summary>
    public static void SetColumns(TableItem table, int count)
    {
        count = Math.Clamp(count, 1, MaxCount);
        while (table.Columns.Count < count)
        {
            table.Columns.Add(new TableColumn());
            foreach (var row in table.Rows) row.Cells.Add(new TableCell());
        }
        if (table.Columns.Count > count) table.Columns.RemoveRange(count, table.Columns.Count - count);
        foreach (var row in table.Rows)
        {
            int used = 0;
            int keep = 0;
            foreach (var cell in row.Cells)
            {
                if (used >= count) break;
                cell.ColumnSpan = Math.Clamp(cell.ColumnSpan, 1, count - used);
                used += cell.ColumnSpan;
                keep++;
            }
            if (row.Cells.Count > keep) row.Cells.RemoveRange(keep, row.Cells.Count - keep);
        }
    }

    /// <summary>Setzt die Zahl der Zeilen: neue bekommen 8 mm und je Spalte eine leere Zelle.</summary>
    public static void SetRows(TableItem table, int count)
    {
        count = Math.Clamp(count, 1, MaxCount);
        while (table.Rows.Count < count)
            table.Rows.Add(new TableRow { Cells = [.. Enumerable.Range(0, Math.Max(1, table.Columns.Count)).Select(_ => new TableCell())] });
        if (table.Rows.Count > count) table.Rows.RemoveRange(count, table.Rows.Count - count);
        foreach (var row in table.Rows)
            foreach (var cell in row.Cells)
                cell.RowSpan = Math.Max(1, cell.RowSpan);
    }

    /// <summary>
    /// Die Zelle, die den Platz (Zeile, Spalte) belegt – wie beim Setzen der Tabelle (nächste freie Spalte, verbundene
    /// Zellen belegen mehrere Plätze); null, wenn dort keine Zelle steht.
    /// </summary>
    public static TableCell? CellAt(TableItem table, int row, int column)
    {
        int rows = table.Rows.Count, columns = table.Columns.Count;
        if (row < 0 || column < 0 || row >= rows || column >= columns) return null;
        var owner = new TableCell?[rows, columns];
        for (int i = 0; i < rows; i++)
        {
            int c = 0;
            foreach (var cell in table.Rows[i].Cells)
            {
                while (c < columns && owner[i, c] is not null) c++;
                if (c >= columns) break;
                int columnSpan = Math.Clamp(cell.ColumnSpan, 1, columns - c), rowSpan = Math.Clamp(cell.RowSpan, 1, rows - i);
                for (int r = i; r < i + rowSpan; r++)
                    for (int k = c; k < c + columnSpan; k++)
                        owner[r, k] ??= cell;
                c += columnSpan;
            }
        }
        return owner[row, column];
    }

    /// <summary>Art des Inhalts einer Zelle.</summary>
    public static CellContent ContentOf(TableCell cell) => cell.Item switch
    {
        TextItem => CellContent.Text,
        BarcodeItem => CellContent.Barcode,
        _ => CellContent.Empty,
    };

    /// <summary>Setzt den Inhalt einer Zelle (neues Objekt mit freier Kennung im Etikett).</summary>
    public static void SetContent(TableItem table, TableCell cell, CellContent content)
    {
        if (ContentOf(cell) == content) return;
        cell.Item = content switch
        {
            CellContent.Text => new TextItem { Content = "Text", FontHeightMm = 3 },
            CellContent.Barcode => new BarcodeItem { Content = "123456", HeightMm = Math.Max(1, (table.Rows.FirstOrDefault()?.HeightMm ?? 8) - 2 * table.CellPaddingMm) },
            _ => null,
        };
    }

    /// <summary>Maße als „20; 30; 10“ in der Anzeigeeinheit.</summary>
    public static string FormatSizes(IEnumerable<double> sizes, MeasureUnit unit) =>
        string.Join("; ", sizes.Select(s => DesignerUnits.Format(s, unit, CultureInfo.CurrentCulture)));

    /// <summary>Liest genau <paramref name="count"/> Maße (getrennt durch „;“) in der Anzeigeeinheit; null bei einem Fehler.</summary>
    public static List<double>? ParseSizes(string text, int count, MeasureUnit unit)
    {
        var parts = text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != count) return null;
        var list = new List<double>();
        foreach (var part in parts)
        {
            if (!DesignerUnits.TryParseLength(part, unit, CultureInfo.CurrentCulture, out var mm) || mm < LabelValidator.MinSizeMm || mm > LabelValidator.MaxSizeMm)
                return null;
            list.Add(DesignerGeometry.Clean(mm));
        }
        return list;
    }
}

/// <summary>Vorschau der Umfließ-Konturen eines Textfelds (Kontur-Editor): Rahmen und die ausgesparten Flächen links und rechts.</summary>
internal sealed class ContourPreviewField : IPropertyField
{
    private readonly ContourPreview _preview;

    public ContourPreviewField(TextBoxItem item)
    {
        _preview = new ContourPreview(item) { Height = 96, Margin = new Thickness(0, 0, 0, 10) };
        Avalonia.Automation.AutomationProperties.SetName(_preview, Core.Resources.ObjectStrings.Object_Props_Boundaries);
    }

    /// <inheritdoc/>
    public Control View => _preview;

    /// <inheritdoc/>
    public void Refresh() => _preview.InvalidateVisual();

    /// <summary>Die Flächen der Konturen in mm (Tests): links und rechts je ein Vieleck, leer bei „gerade“.</summary>
    internal static IReadOnlyList<Point> Polygon(TextContour contour, double width, double height, double frameWidth, double frameHeight, bool right)
    {
        Point P(double x, double y) => new(right ? frameWidth - x : x, y);
        return contour switch
        {
            TextContour.TopBevel => [P(0, 0), P(width, 0), P(0, height)],
            TextContour.BottomBevel => [P(0, frameHeight), P(width, frameHeight), P(0, frameHeight - height)],
            TextContour.TopCut => [P(0, 0), P(width, 0), P(width, height), P(0, height)],
            TextContour.BottomCut => [P(0, frameHeight - height), P(width, frameHeight - height), P(width, frameHeight), P(0, frameHeight)],
            TextContour.MiddleCut => [P(0, (frameHeight - height) / 2), P(width, (frameHeight - height) / 2), P(width, (frameHeight + height) / 2), P(0, (frameHeight + height) / 2)],
            _ => [],
        };
    }

    private sealed class ContourPreview(TextBoxItem item) : Control
    {
        public override void Render(DrawingContext context)
        {
            double w = Math.Max(0.1, item.WidthMm), h = Math.Max(0.1, item.HeightMm);
            double scale = Math.Min(Bounds.Width / w, Bounds.Height / h);
            if (!(scale > 0) || !double.IsFinite(scale)) return;
            var origin = new Point((Bounds.Width - w * scale) / 2, (Bounds.Height - h * scale) / 2);
            var stroke = this.FindResource("TextFillColorSecondaryBrush") as IBrush ?? Brushes.Gray;
            IBrush accent = this.FindResource("SystemAccentColor") is Color color ? new SolidColorBrush(Color.FromArgb(0x60, color.R, color.G, color.B)) : Brushes.LightBlue;
            context.FillRectangle(Brushes.White, new Rect(origin, new Size(w * scale, h * scale)));
            foreach (var (contour, cw, ch, right) in new[]
            {
                (item.ContourLeft, item.ContourLeftWidthMm, item.ContourLeftHeightMm, false),
                (item.ContourRight, item.ContourRightWidthMm, item.ContourRightHeightMm, true),
            })
            {
                var points = Polygon(contour, cw, ch, w, h, right);
                if (points.Count < 3) continue;
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(origin + points[0] * scale, true);
                    foreach (var p in points.Skip(1)) g.LineTo(origin + p * scale);
                    g.EndFigure(true);
                }
                context.DrawGeometry(accent, null, geometry);
            }
            context.DrawRectangle(null, new Pen(stroke, 1), new Rect(origin, new Size(w * scale, h * scale)));
        }
    }
}
