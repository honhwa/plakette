// SPDX-License-Identifier: MIT
namespace Plakette.UI.Designer;

/// <summary>Rechteck in mm auf dem Etikett (Ursprung oben links).</summary>
/// <param name="X">Linke Kante.</param>
/// <param name="Y">Obere Kante.</param>
/// <param name="Width">Breite.</param>
/// <param name="Height">Höhe.</param>
internal readonly record struct RectMm(double X, double Y, double Width, double Height)
{
    /// <summary>Rechte Kante.</summary>
    public double Right => X + Width;

    /// <summary>Untere Kante.</summary>
    public double Bottom => Y + Height;

    /// <summary>Waagerechte Mitte.</summary>
    public double CenterX => X + Width / 2;

    /// <summary>Senkrechte Mitte.</summary>
    public double CenterY => Y + Height / 2;

    /// <summary>Liegt der Punkt im Rechteck (mit Rand <paramref name="tolerance"/>)?</summary>
    public bool Contains(double x, double y, double tolerance = 0) =>
        x >= X - tolerance && x <= Right + tolerance && y >= Y - tolerance && y <= Bottom + tolerance;

    /// <summary>Liegt dieses Rechteck ganz in <paramref name="outer"/>?</summary>
    public bool IsInside(RectMm outer) => X >= outer.X && Y >= outer.Y && Right <= outer.Right && Bottom <= outer.Bottom;

    /// <summary>Rechteck aus zwei Ecken in beliebiger Reihenfolge.</summary>
    public static RectMm FromCorners(double x1, double y1, double x2, double y2) =>
        new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));

    /// <summary>Das kleinste Rechteck um alle.</summary>
    public static RectMm Union(IEnumerable<RectMm> rects)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        bool any = false;
        foreach (var r in rects)
        {
            any = true;
            left = Math.Min(left, r.X);
            top = Math.Min(top, r.Y);
            right = Math.Max(right, r.Right);
            bottom = Math.Max(bottom, r.Bottom);
        }
        return any ? new RectMm(left, top, right - left, bottom - top) : default;
    }
}

/// <summary>Wie ein Objekt beim Klicken getroffen wird.</summary>
internal enum HitKind
{
    /// <summary>Überall im umschließenden Rechteck (Text, Barcode, Linie, Bild, gefüllte Flächen).</summary>
    Area,
    /// <summary>Nur auf dem Strich eines ungefüllten (auch abgerundeten) Rechtecks; innen liegt, was darunter ist.</summary>
    RectangleOutline,
    /// <summary>Nur auf dem Strich einer ungefüllten Ellipse.</summary>
    EllipseOutline,
}

/// <summary>Trefferfläche eines Objekts in mm.</summary>
/// <param name="Bounds">Umschließendes Rechteck nach der Drehung.</param>
/// <param name="Kind">Fläche oder nur Strich.</param>
/// <param name="StrokeMm">Strichstärke (nach innen) bei <see cref="HitKind.RectangleOutline"/> und <see cref="HitKind.EllipseOutline"/>.</param>
/// <param name="RadiusMm">Eckenradius bei <see cref="HitKind.RectangleOutline"/>.</param>
internal readonly record struct HitShape(RectMm Bounds, HitKind Kind = HitKind.Area, double StrokeMm = 0, double RadiusMm = 0)
{
    /// <summary>
    /// Trefferfläche eines Objekts: ungefüllte Rechtecke und Ellipsen nur auf ihrem Strich (so wie sie gezeichnet
    /// werden – auch invertiert, denn dann wird nur der Strich umgekehrt), alles andere im ganzen Rechteck.
    /// </summary>
    public static HitShape For(Core.Model.LabelItem item, RectMm bounds) => item switch
    {
        Core.Model.RectangleItem { FillStyle: Core.Model.FillStyle.None } r => new HitShape(bounds, HitKind.RectangleOutline, Positive(r.ThicknessMm),
            Math.Clamp(r.Rounding, 0, Core.Model.RectangleItem.MaxRounding) / (double)Core.Model.RectangleItem.MaxRounding
                * Math.Min(bounds.Width, bounds.Height) / 2),
        Core.Model.EllipseItem { FillStyle: Core.Model.FillStyle.None } e => new HitShape(bounds, HitKind.EllipseOutline, Positive(e.ThicknessMm)),
        _ => new HitShape(bounds),
    };

    private static double Positive(double value) => double.IsFinite(value) && value > 0 ? value : 0;

    /// <summary>Liegt der Punkt auf der Fläche bzw. auf dem Strich (mit Rand <paramref name="tolerance"/>)?</summary>
    public bool Contains(double x, double y, double tolerance)
    {
        if (!Bounds.Contains(x, y, tolerance)) return false;
        double half = Math.Min(Bounds.Width, Bounds.Height) / 2;
        // Strich so dick wie die halbe kleinere Kante: das Objekt ist voll, wie eine Fläche
        if (Kind == HitKind.Area || StrokeMm + tolerance >= half) return true;
        double distance = Kind == HitKind.EllipseOutline ? EllipseDistance(x, y) : RoundRectDistance(x, y);
        // Abstand zum äußeren Rand (innen negativ): getroffen auf dem Strich nach innen und knapp daneben
        return distance <= tolerance && distance >= -(StrokeMm + tolerance);
    }

    /// <summary>Vorzeichenbehafteter Abstand zum Rand des (abgerundeten) Rechtecks, innen negativ.</summary>
    private double RoundRectDistance(double x, double y)
    {
        double r = Math.Clamp(RadiusMm, 0, Math.Min(Bounds.Width, Bounds.Height) / 2);
        double qx = Math.Abs(x - Bounds.CenterX) - (Bounds.Width / 2 - r);
        double qy = Math.Abs(y - Bounds.CenterY) - (Bounds.Height / 2 - r);
        double outside = Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2));
        return outside + Math.Min(Math.Max(qx, qy), 0) - r;
    }

    /// <summary>Angenäherter vorzeichenbehafteter Abstand zum Rand der Ellipse im Rechteck, innen negativ.</summary>
    private double EllipseDistance(double x, double y)
    {
        double a = Bounds.Width / 2, b = Bounds.Height / 2;
        if (a <= 0 || b <= 0) return 0;
        double dx = x - Bounds.CenterX, dy = y - Bounds.CenterY;
        double k0 = Math.Sqrt(dx * dx / (a * a) + dy * dy / (b * b));
        double k1 = Math.Sqrt(dx * dx / (a * a * a * a) + dy * dy / (b * b * b * b));
        // Im Mittelpunkt: so weit innen wie die kleinere Halbachse
        return k1 > 0 ? k0 * (k0 - 1) / k1 : -Math.Min(a, b);
    }
}

/// <summary>Ausrichten im Designer.</summary>
internal enum AlignMode
{
    /// <summary>Linke Kanten.</summary>
    Left,
    /// <summary>Waagerechte Mitten.</summary>
    CenterHorizontal,
    /// <summary>Rechte Kanten.</summary>
    Right,
    /// <summary>Obere Kanten.</summary>
    Top,
    /// <summary>Senkrechte Mitten.</summary>
    CenterVertical,
    /// <summary>Untere Kanten.</summary>
    Bottom,
}

/// <summary>Griff zur Größenänderung eines gewählten Objekts (Kanten und Ecken).</summary>
[Flags]
internal enum ResizeHandle
{
    /// <summary>Kein Griff.</summary>
    None = 0,
    /// <summary>Linke Kante.</summary>
    Left = 1,
    /// <summary>Obere Kante.</summary>
    Top = 2,
    /// <summary>Rechte Kante.</summary>
    Right = 4,
    /// <summary>Untere Kante.</summary>
    Bottom = 8,
    /// <summary>Ecke oben links.</summary>
    TopLeft = Top | Left,
    /// <summary>Ecke oben rechts.</summary>
    TopRight = Top | Right,
    /// <summary>Ecke unten links.</summary>
    BottomLeft = Bottom | Left,
    /// <summary>Ecke unten rechts.</summary>
    BottomRight = Bottom | Right,
}

/// <summary>Die Rechenregeln des Designers: Fang, Pfeiltasten, Ausrichten, Treffer, Rahmenauswahl, Reihenfolge, Größe.</summary>
internal static class DesignerGeometry
{
    /// <summary>Schritt der Pfeiltasten mit Umschalt in mm.</summary>
    public const double FineStepMm = 0.1;

    /// <summary>Kleinste Größe beim Ziehen an einem Griff (mm).</summary>
    public const double MinSizeMm = 0.1;

    /// <summary>Rundet auf 4 Nachkommastellen (gegen Gleitkomma-Reste wie 12.300000000000001).</summary>
    public static double Clean(double mm) => Math.Round(mm, 4, MidpointRounding.AwayFromZero);

    /// <summary>Auf das nächste Vielfache von <paramref name="grid"/> (Raster ≤ 0: unverändert).</summary>
    public static double Snap(double mm, double grid) =>
        grid > 0 && double.IsFinite(grid) ? Clean(Math.Round(mm / grid, MidpointRounding.AwayFromZero) * grid) : Clean(mm);

    /// <summary>Auf den nächsten Rasterpunkt eines um <paramref name="offset"/> verschobenen Rasters (B18: Rasterversatz).</summary>
    public static double Snap(double mm, double grid, double offset) =>
        offset == 0 ? Snap(mm, grid) : Clean(Snap(mm - offset, grid) + offset);

    /// <summary>Schritt einer Pfeiltaste: ein Rasterschritt, mit Umschalt 0,1 mm.</summary>
    public static double NudgeStep(double grid, bool fine) => fine || !(grid > 0) ? FineStepMm : grid;

    /// <summary>
    /// Verschiebung je Rechteck zum Ausrichten an <paramref name="reference"/> (bei einem Objekt das Etikett, bei mehreren
    /// das Rechteck um alle).
    /// </summary>
    public static IReadOnlyList<(double Dx, double Dy)> Align(IReadOnlyList<RectMm> rects, RectMm reference, AlignMode mode)
    {
        var result = new (double, double)[rects.Count];
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            result[i] = mode switch
            {
                AlignMode.Left => (reference.X - r.X, 0),
                AlignMode.CenterHorizontal => (reference.CenterX - r.CenterX, 0),
                AlignMode.Right => (reference.Right - r.Right, 0),
                AlignMode.Top => (0, reference.Y - r.Y),
                AlignMode.CenterVertical => (0, reference.CenterY - r.CenterY),
                _ => (0, reference.Bottom - r.Bottom),
            };
        }
        return result;
    }

    /// <summary>Index des obersten Rechtecks (das letzte in der Zeichenreihenfolge) unter dem Punkt, sonst −1.</summary>
    public static int HitTest(IReadOnlyList<RectMm> rects, double x, double y, double tolerance)
    {
        for (int i = rects.Count - 1; i >= 0; i--)
            if (rects[i].Contains(x, y, tolerance)) return i;
        return -1;
    }

    /// <summary>
    /// Index des obersten Objekts (das letzte in der Zeichenreihenfolge), dessen Fläche bzw. Strich unter dem Punkt
    /// liegt, sonst −1. Das Innere eines ungefüllten Rechtecks oder einer Ellipse trifft, was darunter liegt.
    /// </summary>
    public static int HitTest(IReadOnlyList<HitShape> shapes, double x, double y, double tolerance)
    {
        for (int i = shapes.Count - 1; i >= 0; i--)
            if (shapes[i].Contains(x, y, tolerance)) return i;
        return -1;
    }

    /// <summary>Rahmenauswahl: die Indizes der Rechtecke, die ganz im Rahmen liegen.</summary>
    public static IReadOnlyList<int> FrameSelect(IReadOnlyList<RectMm> rects, RectMm frame) => FrameSelect(rects, frame, touching: false);

    /// <summary>Rahmenauswahl (B18, Einstellung „Auswahlrahmen“): ganz eingeschlossen oder – mit <paramref name="touching"/> – berührt.</summary>
    public static IReadOnlyList<int> FrameSelect(IReadOnlyList<RectMm> rects, RectMm frame, bool touching)
    {
        var result = new List<int>();
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            bool hit = touching
                ? r.X <= frame.Right && r.Right >= frame.X && r.Y <= frame.Bottom && r.Bottom >= frame.Y
                : r.IsInside(frame);
            if (hit) result.Add(i);
        }
        return result;
    }

    /// <summary>Rahmenauswahl „teilweise“: die Indizes der Rechtecke, die den Rahmen berühren oder schneiden.</summary>
    public static IReadOnlyList<int> FrameTouch(IReadOnlyList<RectMm> rects, RectMm frame)
    {
        var result = new List<int>();
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            if (r.X <= frame.Right && r.Right >= frame.X && r.Y <= frame.Bottom && r.Bottom >= frame.Y) result.Add(i);
        }
        return result;
    }

    /// <summary>
    /// Seitenverhältnis halten (Umschalt beim Ziehen, „Seitenverhältnis beibehalten“): das Rechteck <paramref name="next"/>
    /// wird so angepasst, dass es das Verhältnis von <paramref name="start"/> hat; die gegenüberliegende Ecke bzw. Kante bleibt.
    /// </summary>
    public static RectMm KeepAspect(RectMm start, RectMm next, ResizeHandle handle)
    {
        if (start.Width <= 0 || start.Height <= 0) return next;
        double ratio = start.Width / start.Height;
        bool horizontal = (handle & (ResizeHandle.Left | ResizeHandle.Right)) != 0;
        bool vertical = (handle & (ResizeHandle.Top | ResizeHandle.Bottom)) != 0;
        double width = next.Width, height = next.Height;
        if (horizontal && vertical)
        {
            // Ecke: der größere Zug zählt
            if (width / start.Width >= height / start.Height) height = width / ratio;
            else width = height * ratio;
        }
        else if (horizontal) height = width / ratio;
        else width = height * ratio;
        width = Math.Max(MinSizeMm, Clean(width));
        height = Math.Max(MinSizeMm, Clean(height));
        double x = (handle & ResizeHandle.Left) != 0 ? start.Right - width : horizontal ? start.X : start.CenterX - width / 2;
        double y = (handle & ResizeHandle.Top) != 0 ? start.Bottom - height : vertical ? start.Y : start.CenterY - height / 2;
        return new RectMm(x, y, width, height);
    }

    /// <summary>
    /// Neue Reihenfolge, wenn die gewählten Einträge einen Schritt nach vorn (zum Ende der Liste, also nach oben)
    /// bzw. nach hinten gehen. Die gewählten behalten ihre Reihenfolge untereinander; was schon ganz vorn liegt, bleibt.
    /// </summary>
    public static List<T> MoveInOrder<T>(IReadOnlyList<T> items, Func<T, bool> selected, bool forward)
    {
        var list = items.ToList();
        if (forward)
        {
            for (int i = list.Count - 2; i >= 0; i--)
                if (selected(list[i]) && !selected(list[i + 1])) (list[i], list[i + 1]) = (list[i + 1], list[i]);
        }
        else
        {
            for (int i = 1; i < list.Count; i++)
                if (selected(list[i]) && !selected(list[i - 1])) (list[i], list[i - 1]) = (list[i - 1], list[i]);
        }
        return list;
    }

    /// <summary>
    /// Lage nach einer Vierteldrehung um die Mitte: Breite und Höhe des umschließenden Rechtecks tauschen, die Mitte
    /// bleibt.
    /// </summary>
    public static (double X, double Y) RotateAboutCenter(RectMm bounds) =>
        (Clean(bounds.CenterX - bounds.Height / 2), Clean(bounds.CenterY - bounds.Width / 2));

    /// <summary>
    /// Neues Rechteck beim Ziehen an einem Griff um (<paramref name="dx"/>, <paramref name="dy"/>) mm. Die gezogenen
    /// Kanten fangen am Raster (<paramref name="grid"/> &gt; 0), die gegenüberliegenden bleiben; mindestens
    /// <see cref="MinSizeMm"/>.
    /// </summary>
    public static RectMm Resize(RectMm start, ResizeHandle handle, double dx, double dy, double grid) =>
        Resize(start, handle, dx, dy, grid, grid, 0, 0);

    /// <summary>Wie <see cref="Resize(RectMm, ResizeHandle, double, double, double)"/> mit eigenem Raster je Achse und Rasterversatz (B18).</summary>
    public static RectMm Resize(RectMm start, ResizeHandle handle, double dx, double dy, double gridX, double gridY, double offsetX, double offsetY)
    {
        double left = start.X, top = start.Y, right = start.Right, bottom = start.Bottom;
        double FitX(double value) => gridX > 0 ? Snap(value, gridX, offsetX) : Clean(value);
        double FitY(double value) => gridY > 0 ? Snap(value, gridY, offsetY) : Clean(value);
        if (handle.HasFlag(ResizeHandle.Left)) left = Math.Min(FitX(start.X + dx), right - MinSizeMm);
        if (handle.HasFlag(ResizeHandle.Right)) right = Math.Max(FitX(start.Right + dx), left + MinSizeMm);
        if (handle.HasFlag(ResizeHandle.Top)) top = Math.Min(FitY(start.Y + dy), bottom - MinSizeMm);
        if (handle.HasFlag(ResizeHandle.Bottom)) bottom = Math.Max(FitY(start.Bottom + dy), top + MinSizeMm);
        // Nicht gezogene Kanten bleiben genau, wie sie waren (kein Aufrunden durch Clean)
        return new RectMm(left, top, right - left, bottom - top);
    }
}
