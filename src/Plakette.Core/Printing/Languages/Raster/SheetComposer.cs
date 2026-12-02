// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Printing.Languages.Raster;

/// <summary>Lage eines Etiketts auf der Seite (obere linke Ecke) in mm.</summary>
/// <param name="X">Abstand von der linken Papierkante.</param>
/// <param name="Y">Abstand von der oberen Papierkante.</param>
public readonly record struct SheetCell(double X, double Y);

/// <summary>Eine Seite für den Rasterdruck: Papiergröße und die Plätze der Etiketten in Füllreihenfolge.</summary>
/// <param name="PageWidthMm">Breite des Papiers in mm (in der gedruckten Ausrichtung).</param>
/// <param name="PageHeightMm">Höhe des Papiers in mm.</param>
/// <param name="Cells">Plätze der Etiketten, in der Reihenfolge, in der sie gefüllt werden.</param>
/// <param name="IsSheet">Ein Bogen fester Größe (sonst Rolle: die Seite ist so groß wie das Layout).</param>
/// <param name="PaperName">Bekanntes Papierformat („A4“, „Letter“ …) für den Treiber; null = eigene Größe.</param>
public sealed record SheetPlan(double PageWidthMm, double PageHeightMm, IReadOnlyList<SheetCell> Cells, bool IsSheet, string? PaperName);

/// <summary>
/// Seitenlayout für Bögen und Laserdrucker (B17, Kapitel 14 IC-450): Etiketten je Reihe und Spalte, Abstände, Ränder,
/// Füllreihenfolge (waagerecht oder senkrecht) und Ecke des ersten Etiketts; bei einem Bogen die Papiergröße aus
/// <see cref="PaperSettings"/> (Format oder Breite/Höhe, Ausrichtung). Passt das Layout nicht auf den Bogen, ist das ein
/// Fehler statt eines still abgeschnittenen Etiketts.
/// </summary>
public static class SheetComposer
{
    /// <summary>Bekannte Papierformate (Hochformat, mm).</summary>
    public static IReadOnlyDictionary<string, (double Width, double Height)> Formats { get; } =
        new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
        {
            ["A3"] = (297, 420),
            ["A4"] = (210, 297),
            ["A5"] = (148, 210),
            ["A6"] = (105, 148),
            ["Letter"] = (215.9, 279.4),
            ["Legal"] = (215.9, 355.6),
        };

    /// <summary>Toleranz beim Prüfen, ob das Layout auf das Papier passt (Rundung in mm).</summary>
    private const double Tolerance = 0.05;

    /// <summary>Plant die Seite für die Einrichtung <paramref name="setup"/>.</summary>
    /// <exception cref="InvalidOperationException">Das Layout passt nicht auf den Bogen (übersetzte Meldung).</exception>
    public static SheetPlan Plan(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var layout = setup.Layout ?? new PageLayoutSettings();
        var paper = setup.Paper ?? new PaperSettings();
        double width = setup.WidthMm, height = setup.HeightMm;
        int columns = Math.Clamp(layout.Columns, 1, 100), rows = Math.Clamp(layout.Rows, 1, 100);
        double gapX = Positive(layout.HorizontalGapMm), gapY = Positive(layout.VerticalGapMm);
        double left = Positive(layout.MarginLeftMm), top = Positive(layout.MarginTopMm);
        double right = Positive(layout.MarginRightMm), bottom = Positive(layout.MarginBottomMm);
        double contentW = columns * width + (columns - 1) * gapX, contentH = rows * height + (rows - 1) * gapY;

        bool sheet = paper.Kind == PaperKind.Sheet;
        double pageW = left + contentW + right, pageH = top + contentH + bottom;
        string? name = null;
        if (sheet)
        {
            (double w, double h)? size = paper.WidthMm is { } pw && paper.HeightMm is { } ph && pw > 0 && ph > 0 ? (pw, ph)
                : paper.FormatName is { } format && Formats.TryGetValue(format.Trim(), out var known) ? known : null;
            if (size is { } s)
            {
                bool landscape = paper.Orientation == PaperOrientation.Landscape;
                // Wie der Designer: Querformat stellt das Blatt quer, sonst gilt es, wie es angegeben ist
                (pageW, pageH) = landscape ? (Math.Max(s.w, s.h), Math.Min(s.w, s.h)) : (s.w, s.h);
                if (paper.FormatName is { } formatName && Formats.TryGetValue(formatName.Trim(), out var f)
                    && Math.Abs(Math.Min(f.Width, f.Height) - Math.Min(s.w, s.h)) < Tolerance && Math.Abs(Math.Max(f.Width, f.Height) - Math.Max(s.w, s.h)) < Tolerance)
                    name = Formats.Keys.First(k => k.Equals(formatName.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            if (left + contentW > pageW + Tolerance || top + contentH > pageH + Tolerance)
                throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_Sheet_DoesNotFit,
                    columns, rows, Mm(left + contentW), Mm(top + contentH), Mm(pageW), Mm(pageH)));
        }

        var cells = new List<SheetCell>(columns * rows);
        bool vertical = layout.Order == LayoutOrder.Vertical;
        bool fromRight = layout.StartCorner is LayoutCorner.TopRight or LayoutCorner.BottomRight;
        bool fromBottom = layout.StartCorner is LayoutCorner.BottomLeft or LayoutCorner.BottomRight;
        int outer = vertical ? columns : rows, inner = vertical ? rows : columns;
        for (int a = 0; a < outer; a++)
        {
            for (int b = 0; b < inner; b++)
            {
                int column = vertical ? a : b, row = vertical ? b : a;
                if (fromRight) column = columns - 1 - column;
                if (fromBottom) row = rows - 1 - row;
                cells.Add(new SheetCell(left + column * (width + gapX), top + row * (height + gapY)));
            }
        }
        return new SheetPlan(Math.Max(pageW, width), Math.Max(pageH, height), cells, sheet, name);
    }

    private static double Positive(double value) => double.IsFinite(value) && value > 0 ? value : 0;

    private static string Mm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);
}
