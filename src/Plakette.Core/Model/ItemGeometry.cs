// SPDX-License-Identifier: MIT
namespace Plakette.Core.Model;

/// <summary>Rechnungen zur Lage von Objekten in mm: Winkel, Ankerpunkt, Endpunkte von Linien.</summary>
public static class ItemGeometry
{
    /// <summary>Winkel auf 0 ≤ Winkel &lt; 360 gebracht; nicht endlich → 0.</summary>
    public static double NormalizeAngle(double degrees)
    {
        if (!double.IsFinite(degrees)) return 0;
        double value = degrees % 360;
        if (value < 0) value += 360;
        // −0 und Rundungsreste knapp unter 360 werden 0
        return value >= 360 || value == 0 ? 0 : value;
    }

    /// <summary>Ist der Winkel eine Vierteldrehung (0, 90, 180, 270°)?</summary>
    public static bool IsQuarterTurn(double degrees) => NormalizeAngle(degrees) % 90 == 0;

    /// <summary>Die Vierteldrehung, auf die der Winkel abgerundet fällt (für Code aus Plakette 0.1).</summary>
    public static Rotation QuarterTurnOf(double degrees) => (Rotation)(int)(NormalizeAngle(degrees) / 90);

    /// <summary>Anteil (0, ½, 1) der Breite und Höhe, an dem der Ankerpunkt im umschließenden Rechteck liegt.</summary>
    public static (double Fx, double Fy) AnchorFraction(AnchorPoint anchor) => anchor switch
    {
        AnchorPoint.TopCenter => (0.5, 0),
        AnchorPoint.TopRight => (1, 0),
        AnchorPoint.MiddleLeft => (0, 0.5),
        AnchorPoint.Center => (0.5, 0.5),
        AnchorPoint.MiddleRight => (1, 0.5),
        AnchorPoint.BottomLeft => (0, 1),
        AnchorPoint.BottomCenter => (0.5, 1),
        AnchorPoint.BottomRight => (1, 1),
        _ => (0, 0),
    };

    /// <summary>
    /// Die beiden Endpunkte einer Linie in mm (Mittellinie des Strichs): der Strich von Länge × Stärke wird um den Winkel
    /// gedreht, sein umschließendes Rechteck liegt mit dem Ankerpunkt bei X, Y. Start ist das Ende, das bei 0° links liegt.
    /// </summary>
    public static (PointMm Start, PointMm End) LineEndpoints(LineItem line)
    {
        ArgumentNullException.ThrowIfNull(line);
        double angle = NormalizeAngle(line.Angle) * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double length = line.LengthMm, thickness = line.ThicknessMm;
        // Ecken des ungedrehten Strichs um seine Mitte gedreht → umschließendes Rechteck
        double width = Math.Abs(length * cos) + Math.Abs(thickness * sin);
        double height = Math.Abs(length * sin) + Math.Abs(thickness * cos);
        var (fx, fy) = AnchorFraction(line.Anchor);
        double centerX = line.X - fx * width + width / 2;
        double centerY = line.Y - fy * height + height / 2;
        double dx = length / 2 * cos, dy = length / 2 * sin;
        return (new PointMm(centerX - dx, centerY - dy), new PointMm(centerX + dx, centerY + dy));
    }

    /// <summary>
    /// Setzt Länge, Winkel und Lage einer Linie so, dass ihre Mittellinie von <paramref name="start"/> nach
    /// <paramref name="end"/> geht (Ankerpunkt und Stärke bleiben).
    /// </summary>
    public static void SetLineEndpoints(LineItem line, PointMm start, PointMm end)
    {
        ArgumentNullException.ThrowIfNull(line);
        double dx = end.X - start.X, dy = end.Y - start.Y;
        line.LengthMm = Math.Sqrt(dx * dx + dy * dy);
        line.Angle = line.LengthMm == 0 ? 0 : NormalizeAngle(Math.Atan2(dy, dx) * 180 / Math.PI);
        double angle = line.Angle * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double width = Math.Abs(line.LengthMm * cos) + Math.Abs(line.ThicknessMm * sin);
        double height = Math.Abs(line.LengthMm * sin) + Math.Abs(line.ThicknessMm * cos);
        var (fx, fy) = AnchorFraction(line.Anchor);
        double centerX = (start.X + end.X) / 2, centerY = (start.Y + end.Y) / 2;
        line.X = centerX - width / 2 + fx * width;
        line.Y = centerY - height / 2 + fy * height;
    }
}
