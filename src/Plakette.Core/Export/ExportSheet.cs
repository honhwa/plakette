// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Export;

/// <summary>
/// Der Bogen eines PDF-Exports: Seitengröße und die Felder, in denen die Etiketten der Reihe nach stehen (Spalten,
/// Zeilen, Ränder, Abstände, Füllreihenfolge und Startecke). Ohne Bogen ist die Seite so groß wie das Etikett.
/// </summary>
/// <param name="PageWidthMm">Seitenbreite in mm.</param>
/// <param name="PageHeightMm">Seitenhöhe in mm.</param>
/// <param name="Cells">Obere linke Ecke jedes Felds in mm, in Füllreihenfolge.</param>
/// <param name="CaptionMm">Höhe der Proof-Zeile unter jedem Etikett (0 = keine).</param>
public sealed record ExportSheet(double PageWidthMm, double PageHeightMm, IReadOnlyList<(double X, double Y)> Cells, double CaptionMm)
{
    /// <summary>Höhe der Proof-Zeile in mm.</summary>
    public const double ProofCaptionMm = 6;

    /// <summary>Etiketten je Seite.</summary>
    public int PerPage => Cells.Count;

    /// <summary>
    /// Der Bogen für ein Etikett von <paramref name="widthMm"/> × <paramref name="heightMm"/> mit seiner Einrichtung
    /// <paramref name="setup"/> und den Einstellungen des Exports.
    /// </summary>
    /// <exception cref="LabelExportException">Das Etikett passt nicht auf den Bogen (übersetzte Meldung).</exception>
    public static ExportSheet For(LabelSetup setup, double widthMm, double heightMm, ExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(settings);
        double caption = settings.Proof ? ProofCaptionMm : 0;
        var layout = setup.Layout ?? new PageLayoutSettings();
        var paper = setup.Paper ?? new PaperSettings();
        double cellH = heightMm + caption;

        switch (settings.Sheet)
        {
            case ExportSheetKind.Single:
                return new ExportSheet(widthMm, cellH, [(0, 0)], caption);
            case ExportSheetKind.Custom:
            {
                var (w, h) = settings.SheetSize ?? (210, 297);
                if (settings.Landscape) (w, h) = (h, w);
                return Grid(w, h, widthMm, cellH, caption, settings.Columns, settings.Rows,
                    settings.MarginLeft ?? 0, settings.MarginTop ?? 0, settings.GapX ?? 0, settings.GapY ?? 0, LayoutOrder.Horizontal, LayoutCorner.TopLeft);
            }
        }

        // Wie das Etikett eingerichtet ist
        int columns = settings.Columns ?? Math.Max(1, layout.Columns);
        int rows = settings.Rows ?? Math.Max(1, layout.Rows);
        double left = settings.MarginLeft ?? Math.Max(0, layout.MarginLeftMm), top = settings.MarginTop ?? Math.Max(0, layout.MarginTopMm);
        double gapX = settings.GapX ?? Math.Max(0, layout.HorizontalGapMm), gapY = settings.GapY ?? Math.Max(0, layout.VerticalGapMm);
        if (paper.Kind == PaperKind.Sheet)
        {
            var (pw, ph) = SheetSizeOf(paper, columns, rows, widthMm, cellH, left, top, gapX, gapY, layout);
            return Grid(pw, ph, widthMm, cellH, caption, columns, rows, left, top, gapX, gapY, layout.Order, layout.StartCorner);
        }
        if (columns == 1 && rows == 1 && left == 0 && top == 0) return new ExportSheet(widthMm, cellH, [(0, 0)], caption);
        // Rolle mit mehreren Bahnen: die Seite ist so groß wie die Felder
        double width = left + columns * widthMm + (columns - 1) * gapX + Math.Max(0, layout.MarginRightMm);
        double height = top + rows * cellH + (rows - 1) * gapY + Math.Max(0, layout.MarginBottomMm);
        return Grid(width, height, widthMm, cellH, caption, columns, rows, left, top, gapX, gapY, layout.Order, layout.StartCorner);
    }

    private static (double Width, double Height) SheetSizeOf(PaperSettings paper, int columns, int rows, double w, double h,
        double left, double top, double gapX, double gapY, PageLayoutSettings layout)
    {
        double width = paper.WidthMm ?? 0, height = paper.HeightMm ?? 0;
        if ((width <= 0 || height <= 0) && paper.FormatName is { } name && ExportSettings.PaperSizes.TryGetValue(name.Replace(" ", "", StringComparison.Ordinal), out var known))
        {
            // Papierformate stehen im Hochformat; Querformat tauscht die Seiten
            (width, height) = paper.Orientation == PaperOrientation.Landscape ? (known.Height, known.Width) : known;
        }
        if (width <= 0) width = left + columns * w + (columns - 1) * gapX + Math.Max(0, layout.MarginRightMm);
        if (height <= 0) height = top + rows * h + (rows - 1) * gapY + Math.Max(0, layout.MarginBottomMm);
        return (Math.Min(width, ExportSettings.MaxSheetMm), Math.Min(height, ExportSettings.MaxSheetMm));
    }

    private static ExportSheet Grid(double pageW, double pageH, double w, double h, double caption, int? wantColumns, int? wantRows,
        double left, double top, double gapX, double gapY, LayoutOrder order, LayoutCorner corner)
    {
        const double Tolerance = 1e-6;
        int fitColumns = w <= 0 ? 0 : (int)Math.Floor((pageW - left + gapX + Tolerance) / (w + gapX));
        int fitRows = h <= 0 ? 0 : (int)Math.Floor((pageH - top + gapY + Tolerance) / (h + gapY));
        int columns = Math.Min(wantColumns ?? fitColumns, ExportSettings.MaxCells);
        int rows = Math.Min(wantRows ?? fitRows, ExportSettings.MaxCells);
        if (columns < 1 || rows < 1 || columns > fitColumns || rows > fitRows)
            throw new LabelExportException(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Sheet_DoesNotFit,
                Mm(w), Mm(h), Mm(pageW), Mm(pageH), Math.Max(1, wantColumns ?? 1), Math.Max(1, wantRows ?? 1)));
        var cells = new List<(double, double)>(columns * rows);
        bool right = corner is LayoutCorner.TopRight or LayoutCorner.BottomRight;
        bool bottom = corner is LayoutCorner.BottomLeft or LayoutCorner.BottomRight;
        for (int a = 0; a < (order == LayoutOrder.Horizontal ? rows : columns); a++)
        {
            for (int b = 0; b < (order == LayoutOrder.Horizontal ? columns : rows); b++)
            {
                int column = order == LayoutOrder.Horizontal ? b : a;
                int row = order == LayoutOrder.Horizontal ? a : b;
                if (right) column = columns - 1 - column;
                if (bottom) row = rows - 1 - row;
                cells.Add((left + column * (w + gapX), top + row * (h + gapY)));
            }
        }
        return new ExportSheet(pageW, pageH, cells, caption);
    }

    private static string Mm(double mm) => mm.ToString("0.##", CultureInfo.CurrentCulture);
}
