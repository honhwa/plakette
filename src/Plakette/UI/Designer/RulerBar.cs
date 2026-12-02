// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Model;
using Plakette.Core.Settings;

namespace Plakette.UI.Designer;

/// <summary>
/// Lineal am oberen bzw. linken Rand der Arbeitsfläche, in mm oder Zoll (Einstellung „Einheit“). Null liegt an der
/// linken bzw. oberen Kante des Etiketts; der Bereich des Etiketts ist hinterlegt, die Auswahl markiert (UI-458). Bei
/// gedrehter Ansicht zeigt es die andere Achse bzw. läuft rückwärts. Ziehen aus dem Lineal legt eine Hilfslinie an
/// (die Seite übergibt den Zeiger an die Fläche).
/// </summary>
internal sealed class RulerBar : Control
{
    /// <summary>Breite (senkrecht) bzw. Höhe (waagerecht) des Lineals.</summary>
    public const double Thickness = 22;

    /// <summary>Hintergrund.</summary>
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<RulerBar, IBrush?>(nameof(Background));
    /// <summary>Bereich des Etiketts.</summary>
    public static readonly StyledProperty<IBrush?> LabelRangeProperty = AvaloniaProperty.Register<RulerBar, IBrush?>(nameof(LabelRange));
    /// <summary>Striche und Zahlen.</summary>
    public static readonly StyledProperty<IBrush?> TickBrushProperty = AvaloniaProperty.Register<RulerBar, IBrush?>(nameof(TickBrush));
    /// <summary>Trennlinie zur Arbeitsfläche.</summary>
    public static readonly StyledProperty<IBrush?> EdgeBrushProperty = AvaloniaProperty.Register<RulerBar, IBrush?>(nameof(EdgeBrush));

    private double _origin, _pixelsPerMm = 1, _lengthMm;
    private MeasureUnit _unit;
    private bool _reversed;
    private (double From, double To)? _mark;

    static RulerBar()
    {
        AffectsRender<RulerBar>(BackgroundProperty, LabelRangeProperty, TickBrushProperty, EdgeBrushProperty);
    }

    /// <summary>Neues Lineal; Farben aus den Theme-Ressourcen.</summary>
    public RulerBar()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Cross);
        this.SetResource(BackgroundProperty, "ApplicationBackgroundBrush");
        this.SetResource(LabelRangeProperty, "CardBackgroundFillColorDefaultBrush");
        this.SetResource(TickBrushProperty, "TextFillColorSecondaryBrush");
        this.SetResource(EdgeBrushProperty, "DividerStrokeColorDefaultBrush");
    }

    /// <summary>Waagerecht (oben) oder senkrecht (links).</summary>
    public Orientation Orientation { get; set; }

    /// <summary>Hintergrund.</summary>
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    /// <summary>Bereich des Etiketts.</summary>
    public IBrush? LabelRange { get => GetValue(LabelRangeProperty); set => SetValue(LabelRangeProperty, value); }
    /// <summary>Striche und Zahlen.</summary>
    public IBrush? TickBrush { get => GetValue(TickBrushProperty); set => SetValue(TickBrushProperty, value); }
    /// <summary>Trennlinie.</summary>
    public IBrush? EdgeBrush { get => GetValue(EdgeBrushProperty); set => SetValue(EdgeBrushProperty, value); }

    /// <summary>Setzt Lage des Nullpunkts (Punkte im Lineal), Maßstab, Länge des Etiketts und Einheit.</summary>
    public void Update(double origin, double pixelsPerMm, double lengthMm, MeasureUnit unit, bool reversed = false, (double From, double To)? mark = null)
    {
        if (origin == _origin && pixelsPerMm == _pixelsPerMm && lengthMm == _lengthMm && unit == _unit && reversed == _reversed && mark == _mark) return;
        (_origin, _pixelsPerMm, _lengthMm, _unit, _reversed, _mark) = (origin, pixelsPerMm, lengthMm, unit, reversed, mark);
        InvalidateVisual();
    }

    /// <summary>Läuft das Lineal rückwärts (gedrehte Ansicht)?</summary>
    public bool Reversed => _reversed;

    /// <summary>Markierter Bereich in mm (Auswahl), sonst null.</summary>
    public (double From, double To)? Mark => _mark;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) =>
        Orientation == Orientation.Horizontal ? new Size(0, Thickness) : new Size(Thickness, 0);

    /// <summary>
    /// Abstand der beschrifteten Striche in der Einheit: der kleinste aus 1–2–5–10 …, der mindestens 48 Punkte breit
    /// ist; dazu die Unterteilung.
    /// </summary>
    internal static (double Major, int Minor) Steps(double pixelsPerUnit, MeasureUnit unit)
    {
        double[] candidates = unit == MeasureUnit.Inch
            ? [0.125, 0.25, 0.5, 1, 2, 5, 10, 20, 50]
            : unit == MeasureUnit.Centimeter ? [0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 50, 100]
            : [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000, 50000];
        double major = candidates.FirstOrDefault(c => c * pixelsPerUnit >= 48, candidates[^1]);
        int minor = unit == MeasureUnit.Inch ? (major >= 1 ? 8 : 4) : (major is 2 or 20 or 200 ? 4 : major is 1 ? 2 : 5);
        while (minor > 1 && major / minor * pixelsPerUnit < 4) minor /= 2;
        return (major, Math.Max(1, minor));
    }

    /// <summary>
    /// Liegt die Zahl am Strich <paramref name="at"/> ganz im Lineal der Länge <paramref name="length"/>? Waagerecht
    /// steht sie rechts vom Strich (ab <paramref name="at"/> + 3), senkrecht gedreht darüber (bis <paramref name="at"/> − 3).
    /// </summary>
    internal static bool LabelFits(double at, double textWidth, double length, bool horizontal) => horizontal
        ? at + 3 >= 0 && at + 3 + textWidth <= length
        : at - 3 - textWidth >= 0 && at - 3 <= length;

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        bool horizontal = Orientation == Orientation.Horizontal;
        var size = Bounds.Size;
        double length = horizontal ? size.Width : size.Height;
        context.FillRectangle(Background ?? Brushes.Transparent, new Rect(size));
        if (_pixelsPerMm <= 0) return;

        // B11: alle Anzeigeeinheiten (mm je Einheit)
        double unitMm = _unit == MeasureUnit.Inch ? Units.MmPerInch : DesignerUnits.ToMm(1, _unit);
        double pixelsPerUnit = _pixelsPerMm * unitMm;
        double direction = _reversed ? -1 : 1;
        // Gedreht: Werte wachsen nach links bzw. oben (der Nullpunkt liegt dann an der rechten bzw. unteren Kante)
        double origin = _origin;
        double labelEnd = origin + direction * _lengthMm * _pixelsPerMm;
        double rangeStart = Math.Min(origin, labelEnd), rangeLength = Math.Abs(labelEnd - origin);
        if (LabelRange is { } range)
            context.FillRectangle(range, horizontal
                ? new Rect(rangeStart, 0, rangeLength, size.Height)
                : new Rect(0, rangeStart, size.Width, rangeLength));
        if (_mark is { } mark && TickBrush is ISolidColorBrush { Color: var markColor })
        {
            double a = origin + direction * mark.From * _pixelsPerMm, b = origin + direction * mark.To * _pixelsPerMm;
            var band = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(0x40, markColor.R, markColor.G, markColor.B));
            context.FillRectangle(band, horizontal ? new Rect(Math.Min(a, b), 0, Math.Abs(b - a), size.Height) : new Rect(0, Math.Min(a, b), size.Width, Math.Abs(b - a)));
        }

        var tick = TickBrush ?? Brushes.Gray;
        var pen = new Pen(tick, 1);
        var (major, minor) = Steps(pixelsPerUnit, _unit);
        double step = major / minor;
        // Bereich der sichtbaren Werte (in Schritten), auch rückwärts
        double v1 = (0 - origin) * direction / pixelsPerUnit, v2 = (length - origin) * direction / pixelsPerUnit;
        long first = (long)Math.Floor(Math.Min(v1, v2) / step) - 1;
        long last = (long)Math.Ceiling(Math.Max(v1, v2) / step) + 1;
        var typeface = new Typeface(TextElement.GetFontFamily(this));
        double thickness = horizontal ? size.Height : size.Width;
        for (long i = first; i <= last; i++)
        {
            double value = i * step;
            double at = Math.Round(origin + direction * value * pixelsPerUnit) + 0.5;
            bool isMajor = i % minor == 0;
            double tickLength = isMajor ? thickness * 0.5 : (minor % 2 == 0 && i % (minor / 2) == 0 ? thickness * 0.3 : thickness * 0.18);
            if (horizontal) context.DrawLine(pen, new Point(at, size.Height - tickLength), new Point(at, size.Height));
            else context.DrawLine(pen, new Point(size.Width - tickLength, at), new Point(size.Width, at));
            if (!isMajor) continue;
            var text = new FormattedText(Math.Round(value, 3).ToString("0.###", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, typeface, 10, tick);
            // Nur ganz sichtbare Zahlen: Eine halb abgeschnittene („20“ statt „120“) wäre irreführend
            if (!LabelFits(at, text.Width, length, horizontal)) continue;
            if (horizontal) context.DrawText(text, new Point(at + 3, 1));
            else
            {
                using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(1, at - 3)))
                    context.DrawText(text, new Point(0, 0));
            }
        }
        if (EdgeBrush is { } edge)
        {
            var edgePen = new Pen(edge, 1);
            if (horizontal) context.DrawLine(edgePen, new Point(0, size.Height - 0.5), new Point(size.Width, size.Height - 0.5));
            else context.DrawLine(edgePen, new Point(size.Width - 0.5, 0), new Point(size.Width - 0.5, size.Height));
        }
    }
}
