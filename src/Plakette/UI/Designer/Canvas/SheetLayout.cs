// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.UI.Designer;

/// <summary>
/// Das Papier um das bearbeitete Etikett (UI-437/UI-439/UI-447), in mm relativ zur oberen linken Ecke des Etiketts:
/// Ränder, mehrere Etiketten nebeneinander bzw. untereinander mit Abständen, bei einem Bogen die Größe des Blatts. Das
/// bearbeitete Etikett ist das erste.
/// </summary>
/// <param name="X">Linke Kante des Papiers (≤ 0).</param>
/// <param name="Y">Obere Kante des Papiers (≤ 0).</param>
/// <param name="Width">Breite des Papiers.</param>
/// <param name="Height">Höhe des Papiers.</param>
/// <param name="Cells">Die Plätze aller Etiketten (das erste ist das bearbeitete).</param>
/// <param name="IsSheet">Ein Bogen (Papier gelb), sonst Rolle.</param>
/// <param name="Margins">Der Bereich innerhalb der Ränder.</param>
internal sealed record SheetLayout(double X, double Y, double Width, double Height, IReadOnlyList<RectMm> Cells, bool IsSheet, RectMm Margins)
{
    /// <summary>Ein einzelnes Etikett ohne Papier drumherum.</summary>
    public static SheetLayout Single(double width, double height) =>
        new(0, 0, width, height, [new RectMm(0, 0, width, height)], false, new RectMm(0, 0, width, height));

    /// <summary>Hat das Papier mehr als das eine Etikett (Ränder, weitere Etiketten oder Bogen)?</summary>
    public bool HasPaper => Cells.Count > 1 || IsSheet || X < 0 || Y < 0 || Width > Cells[0].Width + 1e-9 || Height > Cells[0].Height + 1e-9;

    /// <summary>Das Papier für die Einrichtung <paramref name="setup"/> und ein Etikett der Größe <paramref name="width"/> × <paramref name="height"/>.</summary>
    public static SheetLayout For(LabelSetup setup, double width, double height)
    {
        var layout = setup.Layout ?? new PageLayoutSettings();
        int columns = Math.Clamp(layout.Columns, 1, 100), rows = Math.Clamp(layout.Rows, 1, 100);
        double gapX = Positive(layout.HorizontalGapMm), gapY = Positive(layout.VerticalGapMm);
        double left = Positive(layout.MarginLeftMm), top = Positive(layout.MarginTopMm);
        double right = Positive(layout.MarginRightMm), bottom = Positive(layout.MarginBottomMm);
        var cells = new List<RectMm>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++)
                cells.Add(new RectMm(c * (width + gapX), r * (height + gapY), width, height));
        double contentW = columns * width + (columns - 1) * gapX, contentH = rows * height + (rows - 1) * gapY;
        double paperW = left + contentW + right, paperH = top + contentH + bottom;
        bool sheet = setup.Paper?.Kind == PaperKind.Sheet;
        if (sheet && setup.Paper!.WidthMm is { } pw && setup.Paper.HeightMm is { } ph && pw > 0 && ph > 0)
        {
            bool landscape = setup.Paper.Orientation == PaperOrientation.Landscape;
            (paperW, paperH) = landscape ? (Math.Max(pw, ph), Math.Min(pw, ph)) : (pw, ph);
        }
        return new SheetLayout(-left, -top, Math.Max(paperW, width), Math.Max(paperH, height), cells, sheet,
            new RectMm(0, 0, Math.Max(width, paperW - left - right), Math.Max(height, paperH - top - bottom)));
    }

    private static double Positive(double value) => double.IsFinite(value) && value > 0 ? value : 0;
}
