// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Media;

namespace Plakette.UI.Designer;

// B11: Doppelklick auf die leere Fläche, Eckenradien des Etiketts
internal sealed partial class LabelCanvas
{
    /// <summary>Doppelklick auf eine leere Stelle der Fläche: Etiketteigenschaften (UI-721).</summary>
    public event Action? EmptyDoubleClick;

    /// <summary>Meldet den Doppelklick auf eine leere Stelle (aus der Maussteuerung).</summary>
    internal void RaiseEmptyDoubleClick() => EmptyDoubleClick?.Invoke();

    /// <summary>
    /// Eckenradien des Etiketts (OB-043/OB-044, nur Darstellung): die Ecken außerhalb der Rundung in der Farbe der Fläche
    /// übermalen und die Kante gerundet zeichnen.
    /// </summary>
    private void DrawLabelCorners(DrawingContext context, Rect label)
    {
        if (_session is null) return;
        var layout = _session.Setup.Layout;
        if (layout is null) return;
        double rx = Math.Min(Math.Max(0, layout.CornerRadiusXMm) * PixelsPerMm, label.Width / 2);
        double ry = Math.Min(Math.Max(0, layout.CornerRadiusYMm) * PixelsPerMm, label.Height / 2);
        if (rx < 0.5 || ry < 0.5) return;
        var rounded = new RectangleGeometry(label, rx, ry);
        var mask = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(label.Inflate(1)), rounded);
        context.DrawGeometry(Viewfinder ?? Brushes.Transparent, null, mask);
        if (LabelEdge is { } edge) context.DrawGeometry(null, new Pen(edge, 1), rounded);
    }
}
