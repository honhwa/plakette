// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>
/// Ein Objekt, das die Kette (noch) nicht darstellt: hat die Größe, die es hätte, und den Fehler „wird in dieser Version noch
/// nicht dargestellt“; gezeichnet wird nichts (mit <see cref="RenderOptions.ShowErrors"/> die rote Markierung).
/// </summary>
internal sealed class UnsupportedDrawing : ItemDrawing
{
    private readonly ItemDrawing? _inner;
    private readonly int _width, _height;
    private readonly string _error;

    /// <summary>Ein vorbereitetes Objekt, an dem eine Eigenschaft noch nicht dargestellt wird.</summary>
    public UnsupportedDrawing(ItemDrawing inner, string error)
    {
        _inner = inner;
        _width = inner.Width;
        _height = inner.Height;
        _error = error;
    }

    private UnsupportedDrawing(int width, int height, string error)
    {
        _width = width;
        _height = height;
        _error = error;
    }

    /// <summary>Eine Objektart ohne Darstellung; die Größe kommt aus ihrem Rahmen.</summary>
    public static UnsupportedDrawing Create(LabelItem item, DotPitch dpi)
    {
        var (widthMm, heightMm) = item switch
        {
            TextBoxItem box => (box.WidthMm, box.HeightMm),
            RichTextItem rich => (rich.WidthMm, rich.HeightMm),
            ArcTextItem arc => (arc.WidthMm, arc.HeightMm),
            InverseItem inverse => (inverse.WidthMm, inverse.HeightMm),
            SymbolItem symbol => (symbol.WidthMm, symbol.HeightMm),
            TracingImageItem tracing => (tracing.WidthMm, tracing.HeightMm),
            TableItem table => ((table.Columns ?? []).Sum(c => c?.WidthMm ?? 0), (table.Rows ?? []).Sum(r => r?.HeightMm ?? 0)),
            PolygonItem polygon when polygon.Points is { Count: > 0 } points => (points.Max(p => p.X), points.Max(p => p.Y)),
            _ => (0.0, 0.0),
        };
        int width = widthMm > 0 ? LabelLayout.Dots(widthMm, dpi) : 0;
        int height = heightMm > 0 ? LabelLayout.Dots(heightMm, dpi) : 0;
        return new UnsupportedDrawing(width, height, RenderSupport.Check(item) ?? RenderSupport.Feature("type"));
    }

    public override int Width => _width;
    public override int Height => _height;
    public override string? Error => _error;

    public override void Draw(SKCanvas canvas, SKColor color)
    {
    }

    public override void Dispose() => _inner?.Dispose();
}

/// <summary>
/// Eine Gruppe für sich gemessen (Designer): das Rechteck der sichtbaren Kinder in den Koordinaten der Gruppe, ohne Werte
/// der Datenquellen. Gezeichnet werden Gruppen nie als Ganzes – <see cref="LabelArrangement"/> legt die Kinder einzeln.
/// </summary>
internal sealed class GroupDrawing : ItemDrawing
{
    private readonly string? _error;

    private GroupDrawing(DotRect children, string? error)
    {
        Children = children;
        _error = error;
    }

    /// <summary>Rechteck der Kinder relativ zum Ursprung der Gruppe.</summary>
    public DotRect Children { get; }

    /// <summary>Misst die Kinder mit ihren gespeicherten Inhalten; eine gedrehte Gruppe mit dem gedrehten Rechteck um die Mitte von Rahmen und Kindern.</summary>
    public static GroupDrawing Create(GroupItem group, DotPitch dpi)
    {
        using var arrangement = LabelArrangement.ArrangeGroup(group, ResolvedLabel.Empty, dpi);
        var children = arrangement.Union;
        if (LabelArrangement.IsComposite(group) && ItemGeometry.NormalizeAngle(group.Angle) != 0)
        {
            int fw = Units.ToDots(double.IsFinite(group.WidthMm) ? group.WidthMm : 0, dpi), fh = Units.ToDots(double.IsFinite(group.HeightMm) ? group.HeightMm : 0, dpi);
            var rect = children;
            if (fw > 0 && fh > 0) rect = rect.IsEmpty ? new DotRect(0, 0, fw, fh) : rect.Union(new DotRect(0, 0, fw, fh));
            var (w, h) = LabelLayout.RotatedSize(group.Angle, Math.Max(1, rect.Width), Math.Max(1, rect.Height));
            children = new DotRect((int)Math.Round(rect.X + rect.Width / 2.0 - w / 2.0, MidpointRounding.AwayFromZero),
                (int)Math.Round(rect.Y + rect.Height / 2.0 - h / 2.0, MidpointRounding.AwayFromZero), w, h);
        }
        return new GroupDrawing(children, RenderSupport.Check(group));
    }

    public override int Width => Children.Width;
    public override int Height => Children.Height;
    public override string? Error => _error;

    public override void Draw(SKCanvas canvas, SKColor color)
    {
    }
}
