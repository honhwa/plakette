// SPDX-License-Identifier: MIT
using Avalonia;
using Plakette.Core.Model;

namespace Plakette.UI.Designer;

/// <summary>
/// Größe ändern bei freiem Winkel (R1-Rest zu B3/B4): Die Griffe liegen an Ecken und Kantenmitten des gedrehten Rahmens;
/// gezogen wird in den Achsen des Objekts, die gegenüberliegende Kante bleibt auf dem Etikett stehen.
/// </summary>
internal static class RotatedResize
{
    /// <summary>Griffe bei freiem Winkel: links/rechts ändern die Breite, oben/unten die Höhe (in den Achsen des Objekts).</summary>
    public static ResizeHandle HandlesFor(LabelItem item)
    {
        if (item.Locked || ItemGeometry.IsQuarterTurn(item.Angle) || item is LineItem or GroupItem) return ResizeHandle.None;
        bool width = ItemSizes.CanResizeWidth(item) || item is BarcodeItem, height = ItemSizes.CanResizeHeight(item) || item is BarcodeItem;
        var result = ResizeHandle.None;
        if (width) result |= ResizeHandle.Left | ResizeHandle.Right;
        if (height) result |= ResizeHandle.Top | ResizeHandle.Bottom;
        return result;
    }

    /// <summary>Die Griffe mit ihrer Lage in mm auf der Seite (Mitte <paramref name="centerX"/>/<paramref name="centerY"/>, Rahmen <paramref name="width"/> × <paramref name="height"/>).</summary>
    public static IEnumerable<(ResizeHandle Handle, double X, double Y)> Points(ResizeHandle allowed, double centerX, double centerY, double width, double height, double angle)
    {
        bool horizontal = (allowed & (ResizeHandle.Left | ResizeHandle.Right)) != 0;
        bool vertical = (allowed & (ResizeHandle.Top | ResizeHandle.Bottom)) != 0;
        var list = new List<(ResizeHandle, double, double)>();
        if (horizontal)
        {
            list.Add((ResizeHandle.Left, -0.5, 0));
            list.Add((ResizeHandle.Right, 0.5, 0));
        }
        if (vertical)
        {
            list.Add((ResizeHandle.Top, 0, -0.5));
            list.Add((ResizeHandle.Bottom, 0, 0.5));
        }
        if (horizontal && vertical)
        {
            list.Add((ResizeHandle.TopLeft, -0.5, -0.5));
            list.Add((ResizeHandle.TopRight, 0.5, -0.5));
            list.Add((ResizeHandle.BottomLeft, -0.5, 0.5));
            list.Add((ResizeHandle.BottomRight, 0.5, 0.5));
        }
        var (cos, sin) = CosSin(angle);
        foreach (var (handle, fx, fy) in list)
        {
            double lx = fx * width, ly = fy * height;
            yield return (handle, centerX + lx * cos - ly * sin, centerY + lx * sin + ly * cos);
        }
    }

    /// <summary>Verschiebung auf der Seite (mm) in den Achsen des um <paramref name="angle"/> gedrehten Objekts.</summary>
    public static (double X, double Y) ToLocal(double dx, double dy, double angle)
    {
        var (cos, sin) = CosSin(angle);
        return (dx * cos + dy * sin, -dx * sin + dy * cos);
    }

    /// <summary>
    /// Ändert die Größe eines frei gedrehten Objekts: Rahmen <paramref name="startWidth"/> × <paramref name="startHeight"/>
    /// mit der Mitte <paramref name="startCenterX"/>/<paramref name="startCenterY"/> zu Beginn, gezogen um
    /// (<paramref name="localDx"/>, <paramref name="localDy"/>) in den Achsen des Objekts. Die gegenüberliegende Kante bleibt
    /// stehen; der Ankerpunkt folgt dem neuen umschließenden Rechteck (Teil eines Ziehvorgangs, ohne eigenen Schritt).
    /// </summary>
    public static void Apply(DesignerSession session, LabelItem item, ResizeHandle handle, double localDx, double localDy, bool keepAspect,
        double startWidth, double startHeight, double startCenterX, double startCenterY)
    {
        double sx = (handle & ResizeHandle.Right) != 0 ? 1 : (handle & ResizeHandle.Left) != 0 ? -1 : 0;
        double sy = (handle & ResizeHandle.Bottom) != 0 ? 1 : (handle & ResizeHandle.Top) != 0 ? -1 : 0;
        double width = startWidth + sx * localDx, height = startHeight + sy * localDy;
        if (keepAspect && startWidth > 0 && startHeight > 0)
        {
            double factor = sx != 0 && sy != 0 ? Math.Max(width / startWidth, height / startHeight) : sx != 0 ? width / startWidth : height / startHeight;
            width = startWidth * factor;
            height = startHeight * factor;
        }
        width = Math.Max(0.1, width);
        height = Math.Max(0.1, height);
        var (current, currentH) = session.UnrotatedSizeOf(item);
        bool widthChanged = sx != 0 || keepAspect, heightChanged = sy != 0 || keepAspect;
        switch (item)
        {
            case BarcodeItem barcode:
                BarcodeResize.Apply(barcode, widthChanged, width, heightChanged, height, current, currentH);
                break;
            case ImageItem image:
                DesignerSession.ResizeImage(image, widthChanged ? ItemSizes.Clamp(image, width) : null, heightChanged ? ItemSizes.Clamp(image, height) : null);
                break;
            default:
                ItemSizes.Set(item, widthChanged ? width : null, heightChanged ? height : null);
                break;
        }
        // Mit der Größe, die das Objekt wirklich hat (Barcodes in ganzen Modulen): die gegenüberliegende Kante bleibt stehen
        var (newWidth, newHeight) = session.UnrotatedSizeOf(item);
        double shiftX = sx * (newWidth - startWidth) / 2, shiftY = sy * (newHeight - startHeight) / 2;
        var (cos, sin) = CosSin(item.Angle);
        double centerX = startCenterX + shiftX * cos - shiftY * sin, centerY = startCenterY + shiftX * sin + shiftY * cos;
        session.CenterAt(item, centerX, centerY);
    }

    private static (double Cos, double Sin) CosSin(double angle)
    {
        double radians = ItemGeometry.NormalizeAngle(angle) * Math.PI / 180;
        return (Math.Cos(radians), Math.Sin(radians));
    }
}

internal sealed partial class DesignerSession
{
    /// <summary>Setzt die Lage so, dass die Mitte des umschließenden Rechtecks bei (<paramref name="centerX"/>, <paramref name="centerY"/>) mm liegt (Teil einer Änderung).</summary>
    internal void CenterAt(LabelItem item, double centerX, double centerY)
    {
        var bounds = ModelBoundsOf(item);
        MoveBy(item, centerX - bounds.CenterX, centerY - bounds.CenterY);
    }
}

internal sealed partial class LabelCanvas
{
    /// <summary>Griffe eines frei gedrehten Objekts auf der Fläche (Ecken und Kantenmitten des gedrehten Rahmens).</summary>
    private IEnumerable<(ResizeHandle Handle, Point Point)> RotatedHandles(LabelItem item, RectMm bounds)
    {
        if (_session is null) yield break;
        var allowed = RotatedResize.HandlesFor(item);
        if (allowed == ResizeHandle.None) yield break;
        var (w, h) = _session.UnrotatedSizeOf(item);
        foreach (var (handle, x, y) in RotatedResize.Points(allowed, bounds.CenterX, bounds.CenterY, w, h, item.Angle))
            yield return (handle, ToScreen(x, y));
    }

    /// <summary>Größe ändern bei freiem Winkel: Mausweg in die Achsen des Objekts, gegenüberliegende Kante bleibt (ohne Fangen).</summary>
    private void RotatedResizeTo(Point point, bool keepAspect)
    {
        if (_session is null || _anchor is null) return;
        var (x0, y0) = ToMm(_pressPoint);
        var (x1, y1) = ToMm(point);
        var (lx, ly) = RotatedResize.ToLocal(x1 - x0, y1 - y0, _anchor.Angle);
        var key = new RectMm(lx, ly, 0, 0);
        if (_session.InGesture && key == _lastResize) return;
        if (!_session.InGesture) _session.BeginGesture(_session.Describe(Core.Resources.CanvasStrings.Canvas_History_Resize, _anchor));
        _lastResize = key;
        RotatedResize.Apply(_session, _anchor, _resizeHandle, lx, ly, keepAspect || _anchor.KeepAspectRatio,
            _rotatedStart.Width, _rotatedStart.Height, _anchorStart.CenterX, _anchorStart.CenterY);
        _session.GestureChanged();
    }

    /// <summary>Größe des Rahmens zu Beginn eines Ziehvorgangs bei freiem Winkel.</summary>
    private (double Width, double Height) _rotatedStart;
}
