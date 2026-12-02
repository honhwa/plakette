// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Catalog;

/// <summary>
/// Aufteilung einer Richtung des Papiers (OB-155): erster Rand, Etikettlänge, Anzahl, Abstand, letzter Rand und
/// Gesamtlänge in mm.
/// </summary>
/// <param name="FirstMarginMm">Linker bzw. oberer Rand.</param>
/// <param name="LabelMm">Breite bzw. Höhe eines Etiketts.</param>
/// <param name="Count">Etiketten nebeneinander bzw. untereinander.</param>
/// <param name="GapMm">Abstand zwischen den Etiketten.</param>
/// <param name="LastMarginMm">Rechter bzw. unterer Rand (beim Blatt aus Papiergröße minus Layout, OB-041/OB-042).</param>
/// <param name="TotalMm">Gesamtlänge (Papierbreite bzw. -höhe).</param>
public sealed record AxisLayout(double FirstMarginMm, double LabelMm, int Count, double GapMm, double LastMarginMm, double TotalMm);

/// <summary>
/// Katalogeintrag und Etikett: übernehmen (OB-111), vergleichen (Warnung bei abweichenden Maßen, OB-153/UI-744),
/// einen Eintrag aus den Maßen des Etiketts bilden bzw. aktualisieren (OB-154) und das Layout je Richtung beschreiben.
/// </summary>
public static class StockLayout
{
    /// <summary>Toleranz beim Vergleich von Maßen in mm.</summary>
    public const double ToleranceMm = 0.01;

    /// <summary>
    /// Übernimmt den Eintrag ins Etikett: Größe, Material, Papier, Seitenlayout, Eckenradien, Drehung und Druckversatz
    /// (die Vorlage überschreibt manuell gesetzte Maße, OB-111); merkt Kennung und Namen (OB-055, Nachtrag B11). Die
    /// Auflösung ändert sich nur, wenn der Eintrag eine empfiehlt und <paramref name="takeDpi"/> gesetzt ist.
    /// </summary>
    public static void Apply(LabelDefinition label, LabelStock stock, bool takeDpi = false)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(stock);
        var setup = label.Setup ??= new LabelSetup();
        setup.WidthMm = stock.WidthMm;
        setup.HeightMm = stock.HeightMm;
        setup.Media = stock.Media;
        if (takeDpi && stock.Dpi is { } dpi && Units.SupportedDpi.Contains(dpi)) setup.Dpi = dpi;
        setup.Rotate180 = stock.Rotate180;
        if (stock.PrintOffsetXMm is { } offsetX) setup.OffsetXMm = offsetX;
        if (stock.PrintOffsetYMm is { } offsetY) setup.OffsetYMm = offsetY;
        bool sheet = stock.Paper == PaperKind.Sheet;
        setup.Layout = new PageLayoutSettings
        {
            Columns = Math.Max(1, stock.Columns),
            Rows = Math.Max(1, stock.Rows),
            HorizontalGapMm = stock.HorizontalGapMm,
            VerticalGapMm = stock.VerticalGapMm,
            MarginLeftMm = stock.MarginLeftMm,
            MarginTopMm = stock.MarginTopMm,
            MarginRightMm = stock.MarginRightMm,
            MarginBottomMm = stock.MarginBottomMm,
            Order = stock.Order,
            StartCorner = stock.StartCorner,
            CornerRadiusXMm = Math.Min(stock.CornerRadiusXMm, stock.WidthMm / 2),
            CornerRadiusYMm = Math.Min(stock.CornerRadiusYMm, stock.HeightMm / 2),
            Extra = setup.Layout?.Extra,
        };
        setup.Paper = new PaperSettings
        {
            Kind = stock.Paper,
            FormatName = sheet ? stock.PaperFormat : null,
            WidthMm = sheet ? stock.PaperWidthMm : null,
            HeightMm = sheet ? stock.PaperHeightMm : null,
            Orientation = stock.Orientation,
            EpsonMediaType = setup.Paper?.EpsonMediaType,
            Borderless = setup.Paper?.Borderless ?? false,
            Extra = setup.Paper?.Extra,
        };
        label.StockId = stock.Id;
        label.StockName = stock.DisplayName;
    }

    /// <summary>Passen die Maße des Etiketts (Größe, Layout, Papier) zum Eintrag?</summary>
    public static bool Matches(LabelSetup setup, LabelStock stock) => Differences(setup, stock).Count == 0;

    /// <summary>Die abweichenden Angaben als JSON-Namen des Etiketts (z. B. „widthMm“, „layout.columns“); leer = passt.</summary>
    public static IReadOnlyList<string> Differences(LabelSetup setup, LabelStock stock)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(stock);
        var layout = setup.Layout ?? new PageLayoutSettings();
        var paper = setup.Paper ?? new PaperSettings();
        var result = new List<string>();
        void Check(string name, double a, double b)
        {
            if (!double.IsFinite(a) || Math.Abs(a - b) > ToleranceMm) result.Add(name);
        }
        Check("widthMm", setup.WidthMm, stock.WidthMm);
        Check("heightMm", setup.HeightMm, stock.HeightMm);
        if (layout.Columns != Math.Max(1, stock.Columns)) result.Add("layout.columns");
        if (layout.Rows != Math.Max(1, stock.Rows)) result.Add("layout.rows");
        Check("layout.horizontalGapMm", layout.HorizontalGapMm, stock.HorizontalGapMm);
        Check("layout.verticalGapMm", layout.VerticalGapMm, stock.VerticalGapMm);
        Check("layout.marginLeftMm", layout.MarginLeftMm, stock.MarginLeftMm);
        Check("layout.marginTopMm", layout.MarginTopMm, stock.MarginTopMm);
        if (paper.Kind != stock.Paper) result.Add("paper.kind");
        if (stock.Paper == PaperKind.Sheet)
        {
            Check("paper.widthMm", paper.WidthMm ?? 0, stock.PaperWidthMm ?? 0);
            Check("paper.heightMm", paper.HeightMm ?? 0, stock.PaperHeightMm ?? 0);
        }
        return result;
    }

    /// <summary>Ein neuer Eintrag aus den Maßen des Etiketts (Stock aus aktuellen Maßen, OB-154).</summary>
    public static LabelStock FromLabel(LabelDefinition label, string id = "", string name = "", string family = "")
    {
        ArgumentNullException.ThrowIfNull(label);
        var stock = new LabelStock { Id = id, Name = name, Family = family, Source = StockSource.User };
        Update(stock, label);
        return stock;
    }

    /// <summary>Überschreibt Maße, Material, Papier und Layout des Eintrags mit denen des Etiketts (OB-154).</summary>
    public static void Update(LabelStock stock, LabelDefinition label)
    {
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(label);
        var setup = label.Setup ?? new LabelSetup();
        var layout = setup.Layout ?? new PageLayoutSettings();
        var paper = setup.Paper ?? new PaperSettings();
        stock.WidthMm = setup.WidthMm;
        stock.HeightMm = setup.HeightMm;
        stock.Media = setup.Media;
        stock.Dpi = setup.Dpi;
        stock.Unit = setup.DisplayUnit is DisplayUnit.Inch ? DisplayUnit.Inch : setup.DisplayUnit is DisplayUnit.Centimeter ? DisplayUnit.Centimeter : DisplayUnit.Millimeter;
        stock.Columns = Math.Max(1, layout.Columns);
        stock.Rows = Math.Max(1, layout.Rows);
        stock.HorizontalGapMm = layout.HorizontalGapMm;
        stock.VerticalGapMm = layout.VerticalGapMm;
        stock.MarginLeftMm = layout.MarginLeftMm;
        stock.MarginTopMm = layout.MarginTopMm;
        stock.MarginRightMm = layout.MarginRightMm;
        stock.MarginBottomMm = layout.MarginBottomMm;
        stock.Order = layout.Order;
        stock.StartCorner = layout.StartCorner;
        stock.CornerRadiusXMm = layout.CornerRadiusXMm;
        stock.CornerRadiusYMm = layout.CornerRadiusYMm;
        stock.Paper = paper.Kind;
        stock.PaperFormat = paper.Kind == PaperKind.Sheet ? paper.FormatName : null;
        stock.PaperWidthMm = paper.Kind == PaperKind.Sheet ? paper.WidthMm : null;
        stock.PaperHeightMm = paper.Kind == PaperKind.Sheet ? paper.HeightMm : null;
        stock.Orientation = paper.Orientation;
        stock.Rotate180 = setup.Rotate180;
        stock.PrintOffsetXMm = setup.OffsetXMm > 0 ? setup.OffsetXMm : null;
        stock.PrintOffsetYMm = setup.OffsetYMm > 0 ? setup.OffsetYMm : null;
    }

    /// <summary>
    /// Die Aufteilung je Richtung (OB-155). Beim Blatt ergeben sich rechter und unterer Rand aus der Papiergröße minus
    /// Layout (OB-041/OB-042), bei der Rolle gelten die gespeicherten Ränder.
    /// </summary>
    public static (AxisLayout Horizontal, AxisLayout Vertical) Describe(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var layout = setup.Layout ?? new PageLayoutSettings();
        int columns = Math.Max(1, layout.Columns), rows = Math.Max(1, layout.Rows);
        double contentW = columns * setup.WidthMm + (columns - 1) * layout.HorizontalGapMm;
        double contentH = rows * setup.HeightMm + (rows - 1) * layout.VerticalGapMm;
        var (right, bottom) = ComputedMargins(setup);
        double totalW = layout.MarginLeftMm + contentW + right, totalH = layout.MarginTopMm + contentH + bottom;
        return (new AxisLayout(layout.MarginLeftMm, setup.WidthMm, columns, layout.HorizontalGapMm, right, totalW),
            new AxisLayout(layout.MarginTopMm, setup.HeightMm, rows, layout.VerticalGapMm, bottom, totalH));
    }

    /// <summary>Rechter und unterer Rand: beim Blatt Papiergröße (nach Ausrichtung) minus Layout, sonst die gespeicherten.</summary>
    public static (double Right, double Bottom) ComputedMargins(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var layout = setup.Layout ?? new PageLayoutSettings();
        if (PaperSize(setup) is not { } size) return (layout.MarginRightMm, layout.MarginBottomMm);
        int columns = Math.Max(1, layout.Columns), rows = Math.Max(1, layout.Rows);
        double contentW = columns * setup.WidthMm + (columns - 1) * layout.HorizontalGapMm;
        double contentH = rows * setup.HeightMm + (rows - 1) * layout.VerticalGapMm;
        return (size.Width - layout.MarginLeftMm - contentW, size.Height - layout.MarginTopMm - contentH);
    }

    /// <summary>Größe des Blatts nach Ausrichtung; null bei Rolle oder ohne Maße.</summary>
    public static (double Width, double Height)? PaperSize(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Paper is not { Kind: PaperKind.Sheet, WidthMm: { } w, HeightMm: { } h } paper || w <= 0 || h <= 0) return null;
        return paper.Orientation == PaperOrientation.Landscape ? (Math.Max(w, h), Math.Min(w, h)) : (Math.Min(w, h), Math.Max(w, h));
    }

    /// <summary>Passt das Layout auf das Blatt (rechter und unterer Rand nicht negativ)? Rolle: immer.</summary>
    public static bool FitsPaper(LabelSetup setup)
    {
        var (right, bottom) = ComputedMargins(setup);
        return PaperSize(setup) is null || (right >= -ToleranceMm && bottom >= -ToleranceMm);
    }
}
