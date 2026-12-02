// SPDX-License-Identifier: MIT
namespace Plakette.UI.Designer;

/// <summary>Eine Hilfslinie, an der beim Ziehen gerade gefangen wurde (magenta gezeichnet).</summary>
/// <param name="Vertical">Senkrechte Linie bei <paramref name="Position"/> = X (sonst waagerecht bei Y).</param>
/// <param name="Position">Lage in mm auf der Seite.</param>
/// <param name="From">Anfang der Linie in mm (Y bzw. X).</param>
/// <param name="To">Ende der Linie in mm.</param>
internal readonly record struct SnapLine(bool Vertical, double Position, double From, double To);

/// <summary>Ergebnis des Fangens: die Verschiebung nach dem Fangen und die Linien, an denen gefangen wurde.</summary>
/// <param name="Dx">Waagerechte Verschiebung in mm.</param>
/// <param name="Dy">Senkrechte Verschiebung in mm.</param>
/// <param name="Lines">Gefangene Kanten und Mitten.</param>
internal sealed record SnapResult(double Dx, double Dy, IReadOnlyList<SnapLine> Lines);

/// <summary>
/// Fangen an Objekten (B3, UI-444/UI-481): Kanten und Mitten des gezogenen Rechtecks rasten an Kanten und Mitten der
/// anderen Objekte, des Etiketts und an Hilfslinien ein, wenn sie näher als die Toleranz liegen. Liefert die angepasste
/// Verschiebung und die Linien zum Anzeigen.
/// </summary>
internal static class SnapEngine
{
    /// <summary>Toleranz in Bildschirmpunkten (wird mit dem Zoom in mm umgerechnet).</summary>
    public const double TolerancePixels = 5;

    /// <summary>Winkel, an denen die freie Drehung einrastet (Grad), und ihre Toleranz.</summary>
    public const double AngleTolerance = 3;

    /// <summary>
    /// Fängt das Rechteck <paramref name="moving"/> (Lage vor dem Ziehen) bei der Verschiebung (<paramref name="dx"/>,
    /// <paramref name="dy"/>) an den Zielen: <paramref name="targets"/> (andere Objekte), <paramref name="page"/> (Etikett)
    /// und <paramref name="guides"/>. Nur die angegebenen Kanten fangen (<paramref name="edgesX"/>/<paramref name="edgesY"/>:
    /// beim Verschieben alle drei, beim Ziehen an einem Griff nur die gezogene).
    /// </summary>
    public static SnapResult Snap(RectMm moving, double dx, double dy, IReadOnlyList<RectMm> targets, RectMm page, IReadOnlyList<GuideLine> guides,
        double tolerance, SnapEdges edgesX = SnapEdges.All, SnapEdges edgesY = SnapEdges.All)
    {
        var shifted = moving with { X = moving.X + dx, Y = moving.Y + dy };
        var xTargets = new List<(double Value, double From, double To)>();
        var yTargets = new List<(double Value, double From, double To)>();
        void AddRect(RectMm r)
        {
            foreach (var x in new[] { r.X, r.CenterX, r.Right }) xTargets.Add((x, r.Y, r.Bottom));
            foreach (var y in new[] { r.Y, r.CenterY, r.Bottom }) yTargets.Add((y, r.X, r.Right));
        }
        foreach (var target in targets) AddRect(target);
        AddRect(page);
        foreach (var guide in guides)
        {
            if (guide.Horizontal) yTargets.Add((guide.PositionMm, page.X, page.Right));
            else xTargets.Add((guide.PositionMm, page.Y, page.Bottom));
        }

        var (bestX, lineX) = Best(Edges(shifted.X, shifted.CenterX, shifted.Right, edgesX), xTargets, tolerance);
        var (bestY, lineY) = Best(Edges(shifted.Y, shifted.CenterY, shifted.Bottom, edgesY), yTargets, tolerance);
        var lines = new List<SnapLine>();
        double rdx = dx + (bestX ?? 0), rdy = dy + (bestY ?? 0);
        var final = moving with { X = moving.X + rdx, Y = moving.Y + rdy };
        if (lineX is { } lx) lines.Add(new SnapLine(true, lx.Value, Math.Min(lx.From, final.Y), Math.Max(lx.To, final.Bottom)));
        if (lineY is { } ly) lines.Add(new SnapLine(false, ly.Value, Math.Min(ly.From, final.X), Math.Max(ly.To, final.Right)));
        return new SnapResult(rdx, rdy, lines);
    }

    private static IEnumerable<double> Edges(double start, double center, double end, SnapEdges edges)
    {
        if ((edges & SnapEdges.Start) != 0) yield return start;
        if ((edges & SnapEdges.Center) != 0) yield return center;
        if ((edges & SnapEdges.End) != 0) yield return end;
    }

    /// <summary>Die kleinste Korrektur, mit der eine der Kanten auf ein Ziel fällt (innerhalb der Toleranz), und das Ziel.</summary>
    private static (double? Delta, (double Value, double From, double To)? Target) Best(IEnumerable<double> edges,
        List<(double Value, double From, double To)> targets, double tolerance)
    {
        double? best = null;
        (double, double, double)? hit = null;
        foreach (var edge in edges)
        {
            foreach (var target in targets)
            {
                double delta = target.Value - edge;
                if (Math.Abs(delta) > tolerance) continue;
                if (best is null || Math.Abs(delta) < Math.Abs(best.Value) - 1e-9)
                {
                    best = delta;
                    hit = target;
                }
            }
        }
        return (best, hit);
    }

    /// <summary>
    /// Fängt einen Winkel (Grad) bei 0/90/180/270° (Toleranz <see cref="AngleTolerance"/>); mit <paramref name="step"/>
    /// &gt; 0 auf Vielfache davon (Umschalt: 15°).
    /// </summary>
    public static double SnapAngle(double degrees, double step = 0)
    {
        double angle = Core.Model.ItemGeometry.NormalizeAngle(degrees);
        if (step > 0) return Core.Model.ItemGeometry.NormalizeAngle(Math.Round(angle / step) * step);
        double nearest = Math.Round(angle / 90) * 90;
        return Math.Abs(angle - nearest) <= AngleTolerance ? Core.Model.ItemGeometry.NormalizeAngle(nearest) : Math.Round(angle, 1);
    }
}

/// <summary>Welche Kanten eines Rechtecks beim Fangen zählen.</summary>
[Flags]
internal enum SnapEdges
{
    /// <summary>Keine.</summary>
    None = 0,
    /// <summary>Linke bzw. obere Kante.</summary>
    Start = 1,
    /// <summary>Mitte.</summary>
    Center = 2,
    /// <summary>Rechte bzw. untere Kante.</summary>
    End = 4,
    /// <summary>Alle drei.</summary>
    All = Start | Center | End,
}
