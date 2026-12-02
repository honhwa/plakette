// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.Core.Printing.Jobs;

/// <summary>
/// Seitenlayout eines Auftrags (Kapitel 14 OB-046 … OB-054, DR-019, DR-020, DR-471): Etiketten je Reihe und Spalte,
/// Abstände, Ränder, Füllreihenfolge und Startecke, Rolle oder Blatt. Auf der Rolle ist jede Reihe ein eigenes Format
/// (die Lücke des Materials trennt die Reihen); auf dem Blatt ist das ganze Blatt ein Format. Die Etiketten eines
/// Formats stehen nebeneinander, jedes mit eigenem Ursprung (<c>^LH</c>).
/// </summary>
public sealed class JobGeometry
{
    private JobGeometry(LabelSetup setup)
    {
        var layout = setup.Layout ?? new PageLayoutSettings();
        var paper = setup.Paper ?? new PaperSettings();
        Columns = Math.Max(1, layout.Columns);
        Rows = Math.Max(1, layout.Rows);
        Sheet = paper.Kind == PaperKind.Sheet;
        LabelWidthMm = setup.WidthMm;
        LabelHeightMm = setup.HeightMm;
        Layout = layout;
        double contentWidth = layout.MarginLeftMm + Columns * setup.WidthMm + (Columns - 1) * layout.HorizontalGapMm;
        double contentHeight = layout.MarginTopMm + Rows * setup.HeightMm + (Rows - 1) * layout.VerticalGapMm;
        if (Sheet)
        {
            double width = paper.WidthMm ?? contentWidth + layout.MarginRightMm;
            double height = paper.HeightMm ?? contentHeight + layout.MarginBottomMm;
            if (paper.Orientation == PaperOrientation.Landscape) (width, height) = (height, width);
            PageWidthMm = width;
            PageHeightMm = height;
            FitsPaper = contentWidth + layout.MarginRightMm <= width + 1e-9 && contentHeight + layout.MarginBottomMm <= height + 1e-9;
        }
        else
        {
            PageWidthMm = contentWidth + layout.MarginRightMm;
            PageHeightMm = layout.MarginTopMm + setup.HeightMm + layout.MarginBottomMm;
            FitsPaper = true;
        }
    }

    /// <summary>Das Layout eines Etiketts.</summary>
    public static JobGeometry For(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return new JobGeometry(setup);
    }

    /// <summary>Etiketten nebeneinander.</summary>
    public int Columns { get; }

    /// <summary>Etiketten untereinander je Seite.</summary>
    public int Rows { get; }

    /// <summary>Blatt statt Rolle.</summary>
    public bool Sheet { get; }

    /// <summary>Etiketten je Seite (OB-052).</summary>
    public int CellsPerPage => Columns * Rows;

    /// <summary>Etiketten je Format: auf der Rolle eine Reihe, auf dem Blatt die ganze Seite.</summary>
    public int CellsPerFormat => Sheet ? CellsPerPage : Columns;

    /// <summary>Gibt es mehr als ein Etikett je Format oder ein Blatt (sonst druckt der Auftrag wie Plakette 0.1)?</summary>
    public bool IsLayout => CellsPerPage > 1 || Sheet || Layout.MarginLeftMm > 0 || Layout.MarginTopMm > 0 || Layout.MarginRightMm > 0 || Layout.MarginBottomMm > 0;

    /// <summary>Breite eines Formats in mm (<c>^PW</c>).</summary>
    public double PageWidthMm { get; }

    /// <summary>
    /// Breite eines Formats in Punkten (<c>^PW</c>): mindestens bis zum rechten Rand der letzten Spalte, so wie deren
    /// Ursprung und Breite einzeln gerundet werden – die gerundete Gesamtbreite schnitte sonst einen Punkt ab (ZPL-014).
    /// </summary>
    public int PageWidthDots(int dpi) =>
        Math.Max(Units.ToDots(PageWidthMm, dpi),
            Units.ToDots(CellOrigin(Columns - 1, 0).X, dpi) + Units.ToDots(LabelWidthMm, dpi) + Units.ToDots(Layout.MarginRightMm, dpi));

    /// <summary>Länge eines Formats in mm (<c>^LL</c>): die Reihe auf der Rolle bzw. das Blatt.</summary>
    public double PageHeightMm { get; }

    /// <summary>Höhe einer ganzen Seite in mm (für die Vorschau, auf der Rolle alle Reihen).</summary>
    public double PreviewHeightMm => Sheet ? PageHeightMm : Layout.MarginTopMm + Rows * LabelHeightMm + (Rows - 1) * Layout.VerticalGapMm + Layout.MarginBottomMm;

    /// <summary>Passt das Layout (Ränder, Etiketten, Abstände) auf das Blatt (OB-053)?</summary>
    public bool FitsPaper { get; }

    private double LabelWidthMm { get; }

    private double LabelHeightMm { get; }

    private PageLayoutSettings Layout { get; }

    /// <summary>Linke obere Ecke des Platzes (Spalte, Reihe) in mm relativ zum Format.</summary>
    public (double X, double Y) CellOrigin(int column, int row) =>
        (Layout.MarginLeftMm + column * (LabelWidthMm + Layout.HorizontalGapMm),
         Layout.MarginTopMm + (Sheet ? row * (LabelHeightMm + Layout.VerticalGapMm) : 0));

    /// <summary>Linke obere Ecke des Platzes in der Vorschau einer ganzen Seite (auf der Rolle untereinander).</summary>
    public (double X, double Y) PreviewOrigin(int column, int row) =>
        (Layout.MarginLeftMm + column * (LabelWidthMm + Layout.HorizontalGapMm),
         Layout.MarginTopMm + row * (LabelHeightMm + Layout.VerticalGapMm));

    /// <summary>Spalte und Reihe des <paramref name="slot"/>-ten Etiketts einer Seite (Füllreihenfolge, Startecke; OB-050, OB-051).</summary>
    public (int Column, int Row) Place(int slot)
    {
        int column, row;
        if (Layout.Order == LayoutOrder.Vertical)
        {
            column = slot / Rows;
            row = slot % Rows;
        }
        else
        {
            row = slot / Columns;
            column = slot % Columns;
        }
        if (Layout.StartCorner is LayoutCorner.TopRight or LayoutCorner.BottomRight) column = Columns - 1 - column;
        if (Layout.StartCorner is LayoutCorner.BottomLeft or LayoutCorner.BottomRight) row = Rows - 1 - row;
        return (column, row);
    }

    /// <summary>Die Formate einer Seite: Plätze in Druckreihenfolge (Reihe für Reihe von oben), mit Aktion danach.</summary>
    internal IEnumerable<(PlannedCell[] Cells, bool Break)> Formats(IReadOnlyList<(int Index, bool Break)> page)
    {
        var placed = new List<(PlannedCell Cell, bool Break)>(page.Count);
        for (int slot = 0; slot < page.Count; slot++)
        {
            var (column, row) = Place(slot);
            placed.Add((new PlannedCell(page[slot].Index, column, row), page[slot].Break));
        }
        if (Sheet)
        {
            yield return (placed.Select(p => p.Cell).OrderBy(c => c.Row).ThenBy(c => c.Column).ToArray(), placed.Any(p => p.Break));
            yield break;
        }
        foreach (var row in placed.GroupBy(p => p.Cell.Row).OrderBy(g => g.Key))
            yield return (row.Select(p => p.Cell with { Row = 0 }).OrderBy(c => c.Column).ToArray(), row.Any(p => p.Break));
    }

    /// <summary>Prüft das Layout gegen das Blatt; ein Fehler als <see cref="ZplException"/>.</summary>
    internal void Check()
    {
        if (!FitsPaper)
            throw ZplException.General(string.Format(CultureInfo.CurrentCulture, JobStrings.Job_Layout_DoesNotFit, PageWidthMm, PageHeightMm));
    }
}
