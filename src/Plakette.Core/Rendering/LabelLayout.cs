// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

/// <summary>Rechteck in Druckerpunkten (ganzzahlig), Ursprung oben links auf dem Etikett.</summary>
/// <param name="X">Linke Kante.</param>
/// <param name="Y">Obere Kante.</param>
/// <param name="Width">Breite (≥ 0).</param>
/// <param name="Height">Höhe (≥ 0).</param>
public readonly record struct DotRect(int X, int Y, int Width, int Height)
{
    /// <summary>Rechte Kante (ausschließlich).</summary>
    public int Right => X + Width;

    /// <summary>Untere Kante (ausschließlich).</summary>
    public int Bottom => Y + Height;

    /// <summary>Ohne Fläche.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Um (<paramref name="dx"/>, <paramref name="dy"/>) verschoben.</summary>
    public DotRect Offset(int dx, int dy) => this with { X = X + dx, Y = Y + dy };

    /// <summary>Das kleinste Rechteck um beide (ein leeres zählt nicht).</summary>
    public DotRect Union(DotRect other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        int x = Math.Min(X, other.X), y = Math.Min(Y, other.Y);
        return new DotRect(x, y, Math.Max(Right, other.Right) - x, Math.Max(Bottom, other.Bottom) - y);
    }
}

/// <summary>Lage eines Objekts: das umschließende Rechteck nach der Drehung und ein Fehler (z. B. ungültiger Barcode-Inhalt).</summary>
/// <param name="Bounds">Umschließendes Rechteck nach der Drehung in Punkten (mit dem Ankerpunkt bei <c>ToDots(X)</c>, <c>ToDots(Y)</c>).</param>
/// <param name="Error">Fehler in der Sprache der Oberfläche, sonst null.</param>
public sealed record ItemLayout(DotRect Bounds, string? Error);

/// <summary>
/// Das eine Layout für Designer, Vorschau, PNG-Export und Grafik-Anteile im ZPL (Spezifikation §6.2), gerechnet in
/// Druckerpunkten des Dokument-dpi. Ganze Etiketten (Ebenen, Gruppen, relative Positionen) ordnet
/// <see cref="LabelArrangement"/>.
/// </summary>
public static class LabelLayout
{
    /// <summary>
    /// Misst ein Objekt für sich (ohne relative Position; Gruppen mit den Kindern ohne Werte). <paramref name="resolvedContent"/>
    /// ist der Inhalt mit eingesetzten Werten (Text, Barcode); bei anderen Objekten wird er nicht verwendet.
    /// </summary>
    public static ItemLayout Measure(LabelItem item, string resolvedContent, DotPitch dpi)
    {
        using var drawing = Prepare(item, resolvedContent, dpi);
        return new ItemLayout(BoundsOf(item, drawing, dpi), drawing.Error);
    }

    /// <summary>
    /// Größe des Objekts vor der Drehung (Breite, Höhe in Punkten) – bei R90 und R270 sind Breite und Höhe der
    /// <see cref="ItemLayout.Bounds"/> vertauscht.
    /// </summary>
    public static (int Width, int Height) UnrotatedSize(ItemLayout layout, Rotation rotation)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return IsQuarterTurn(rotation) ? (layout.Bounds.Height, layout.Bounds.Width) : (layout.Bounds.Width, layout.Bounds.Height);
    }

    /// <summary>
    /// Bereitet ein Objekt zum Messen und Zeichnen vor (ungedreht, in Punkten). Stellt die Kette etwas am Objekt noch nicht
    /// dar (<see cref="RenderSupport"/>), hat die Vorbereitung diesen Fehler – mit der Größe, die das Objekt hätte.
    /// </summary>
    /// <remarks><paramref name="sizeGroups"/>: Größengruppen der Textfelder des Etiketts (B5); null = keine.</remarks>
    internal static ItemDrawing Prepare(LabelItem item, string? resolvedContent, DotPitch dpi, TextSizeGroups? sizeGroups = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi.Dpi, nameof(dpi));
        ItemDrawing drawing = item switch
        {
            TextItem text => new TextDrawing(TextBlock.Create(text, resolvedContent ?? "", dpi), text.Color),
            TextBoxItem textBox => new TextDrawing(TextBlock.Create(textBox, resolvedContent ?? "", dpi, sizeGroups), textBox.Color),
            BarcodeItem barcode => BarcodeDrawing.Create(barcode, resolvedContent ?? "", dpi),
            LineItem line => (ItemDrawing?)DiagonalLineDrawing.TryCreate(line, dpi) ?? new LineDrawing(line, dpi),
            RectangleItem rect => new RectangleDrawing(rect, dpi),
            EllipseItem ellipse => new EllipseDrawing(ellipse, dpi),
            ImageItem image => ImageDrawing.Create(image, resolvedContent, dpi),
            GroupItem group => GroupDrawing.Create(group, dpi),
            // Objektarten von B4 (Rendering/Drawings/), je eine Zeile
            InverseItem inverse => new InverseDrawing(inverse, dpi),
            PolygonItem polygon => PolygonDrawing.Create(polygon, dpi),
            RichTextItem richText => RichTextDrawing.Create(richText, resolvedContent, dpi),
            ArcTextItem arcText => ArcTextDrawing.Create(arcText, resolvedContent ?? "", dpi),
            SymbolItem symbol => SymbolDrawing.Create(symbol, dpi),
            TracingImageItem tracing => TracingImageDrawing.Create(tracing, dpi),
            TableItem table => TableDrawing.Create(table, dpi),
            RfidTagItem or NfcTagItem => new TagDrawing(item, dpi),
            _ => UnsupportedDrawing.Create(item, dpi),
        };
        // Was noch nicht dargestellt wird, geht vor anderen Fehlern (z. B. „Bild fehlt“ bei einem verknüpften Bild)
        if (drawing is not (UnsupportedDrawing or GroupDrawing) && RenderSupport.Check(item) is { } unsupported)
            return new UnsupportedDrawing(drawing, unsupported);
        // Beschnitt (clip): Gruppen und Tabellen beschneidet die Anordnung als Ganzes (CompositeDrawing)
        if (item is not (GroupItem or TableItem) && drawing is not UnsupportedDrawing && ClipDrawing.Applies(item))
            return new ClipDrawing(drawing, item.Clip!, dpi);
        return drawing;
    }

    /// <summary>
    /// Umschließendes Rechteck nach der Drehung, mit dem Ankerpunkt bei <c>ToDots(X)</c>, <c>ToDots(Y)</c>.
    /// <paramref name="width"/> × <paramref name="height"/> ist die Größe vor der Drehung (<paramref name="prerotated"/>:
    /// schon gedreht).
    /// </summary>
    internal static DotRect BoundsOf(LabelItem item, int width, int height, DotPitch dpi, bool prerotated = false)
    {
        int x = Units.ToDots(double.IsFinite(item.X) ? item.X : 0, dpi);
        int y = Units.ToDots(double.IsFinite(item.Y) ? item.Y : 0, dpi);
        var (w, h) = prerotated ? (width, height) : RotatedSize(item.Angle, width, height);
        var (ax, ay) = AnchorOffset(item.Anchor, w, h);
        return new DotRect(x - ax, y - ay, w, h);
    }

    /// <summary>
    /// Größe des umschließenden Rechtecks eines Rechtecks <paramref name="width"/> × <paramref name="height"/> nach der
    /// Drehung um <paramref name="angle"/> Grad: Vierteldrehungen genau (vertauscht bei 90°/270°), sonst auf ganze
    /// Punkte aufgerundet.
    /// </summary>
    internal static (int Width, int Height) RotatedSize(double angle, int width, int height)
    {
        double normalized = ItemGeometry.NormalizeAngle(angle);
        if (ItemGeometry.IsQuarterTurn(normalized))
            return normalized is 90 or 270 ? (height, width) : (width, height);
        double radians = normalized * Math.PI / 180;
        double cos = Math.Abs(Math.Cos(radians)), sin = Math.Abs(Math.Sin(radians));
        // Winzige Rundungsreste der Winkelfunktionen machen keinen zusätzlichen Punkt
        int w = (int)Math.Ceiling(width * cos + height * sin - 1e-9);
        int h = (int)Math.Ceiling(width * sin + height * cos - 1e-9);
        return (Math.Max(1, w), Math.Max(1, h));
    }

    /// <summary>Größe eines vorbereiteten Objekts nach der Drehung.</summary>
    internal static (int Width, int Height) RotatedSize(LabelItem item, ItemDrawing drawing) =>
        drawing.Prerotated ? (drawing.Width, drawing.Height) : RotatedSize(item.Angle, drawing.Width, drawing.Height);

    /// <summary>
    /// Umschließendes Rechteck eines vorbereiteten Objekts. Bei einer Gruppe liegt der Rahmen mit dem Ankerpunkt bei X, Y,
    /// das Rechteck ist das der Kinder darin.
    /// </summary>
    internal static DotRect BoundsOf(LabelItem item, ItemDrawing drawing, DotPitch dpi)
    {
        if (drawing is GroupDrawing group && item is GroupItem groupItem)
        {
            var (ox, oy) = GroupOrigin(groupItem, Units.ToDots(Finite(item.X), dpi), Units.ToDots(Finite(item.Y), dpi), dpi);
            return group.Children.Offset(ox, oy);
        }
        return BoundsOf(item, drawing.Width, drawing.Height, dpi, drawing.Prerotated);
    }

    /// <summary>
    /// Ursprung der Kinder einer Gruppe: der Rahmen <see cref="GroupItem.WidthMm"/> × <see cref="GroupItem.HeightMm"/> liegt
    /// mit dem Ankerpunkt bei (<paramref name="anchorX"/>, <paramref name="anchorY"/>).
    /// </summary>
    internal static (int X, int Y) GroupOrigin(GroupItem group, int anchorX, int anchorY, DotPitch dpi)
    {
        var (ax, ay) = AnchorOffset(group.Anchor, Units.ToDots(Finite(group.WidthMm), dpi), Units.ToDots(Finite(group.HeightMm), dpi));
        return (anchorX - ax, anchorY - ay);
    }

    /// <summary>Abstand des Ankerpunkts von der oberen linken Ecke eines Rechtecks <paramref name="width"/> × <paramref name="height"/> (Mitte abgerundet).</summary>
    internal static (int X, int Y) AnchorOffset(AnchorPoint anchor, int width, int height)
    {
        var (fx, fy) = ItemGeometry.AnchorFraction(anchor);
        return (Part(fx, width), Part(fy, height));
        static int Part(double fraction, int size) => fraction <= 0 ? 0 : fraction >= 1 ? size : size / 2;
    }

    internal static bool IsQuarterTurn(Rotation rotation) => rotation is Rotation.R90 or Rotation.R270;

    /// <summary>mm → Punkte, mindestens 1 (auch bei ungültigen Werten).</summary>
    internal static int Dots(double mm, DotPitch dpi) => double.IsFinite(mm) ? Math.Max(1, Units.ToDots(mm, dpi)) : 1;

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;

    /// <summary>Werte für <see cref="Prepare"/> bei Kindern einer Gruppe, die ohne Auftrag gemessen werden (Designer).</summary>
    internal static ResolvedLabel NoValues => ResolvedLabel.Empty;
}
