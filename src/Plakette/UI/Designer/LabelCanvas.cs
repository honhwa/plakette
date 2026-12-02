// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.UI.Rendering;

namespace Plakette.UI.Designer;

/// <summary>
/// Die Arbeitsfläche des Designers: das Etikett weiß auf <c>ViewfinderBackground</c>, gezeichnet mit
/// <see cref="LabelRenderer"/> (dasselbe Bild wie beim Druck, ein Pixel je Druckerpunkt), darüber Raster, Papier,
/// Druckbereich, Auswahl, Anfasser, Hilfslinien, Objektmarker und Fehler (<c>Canvas/LabelCanvas.Overlay.cs</c>). Maus und
/// Tastatur stehen in <c>Canvas/LabelCanvas.Input.cs</c>: Klick wählt, Umschalt/Strg-Klick nimmt dazu oder heraus, Ziehen
/// verschiebt (mit Fangen), Ziehen im Leeren wählt mit einem Rahmen, 8 Anfasser ändern die Größe, der Dreh-Anfasser dreht,
/// Strg+Klick auf einen Anfasser setzt den Ankerpunkt, Leertaste+Ziehen verschiebt die Ansicht.
/// </summary>
internal sealed partial class LabelCanvas : Control
{
    /// <summary>Rand um das Etikett in Bildschirmpunkten.</summary>
    public const double Pad = 24;

    /// <summary>Höchstzahl der Pixel des Vorschaubilds; größere Etiketten werden verkleinert gezeichnet.</summary>
    public const long MaxPreviewPixels = 16_000_000;

    /// <summary>Bildschirmpunkte je mm bei 100 % (Originalgröße auf dem Bildschirm).</summary>
    public const double PixelsPerMmAt100 = 96 / Units.MmPerInch;

    /// <summary>Kleinster Zoom (10 %).</summary>
    public const double MinZoom = 0.1;

    /// <summary>Größter Zoom (3000 %).</summary>
    public const double MaxZoom = 30;

    /// <summary>Zoomstufen der Liste (Faktor), 10 … 3000 %; dazwischen ist jeder Wert möglich.</summary>
    public static readonly double[] ZoomLevels = [0.1, 0.25, 0.5, 0.75, 1, 2, 5, 10, 20, 30];

    /// <summary>Faktor je Raste des Mausrads mit Strg (etwa ±20 %).</summary>
    public const double WheelFactor = 1.2;

    /// <summary>Faktor von „Vergrößern“/„Verkleinern“ (Schrittweite 10 %).</summary>
    public const double StepFactor = 1.1;

    /// <summary>Schwelle der 1-Bit-Vorschau, dieselbe wie für die Grafik im ZPL.</summary>
    public const int PrintThreshold = 128;

    private const double HandleSize = 8;
    private const double DragThreshold = 3;

    /// <summary>Ab dieser Strecke (Bildschirmpunkte) beginnt die Rahmenauswahl (UI-508).</summary>
    private const double FrameThreshold = 5;

    /// <summary>Treffertoleranz eines Klicks in Bildschirmpunkten (UI-506).</summary>
    public const double HitTolerance = 5;

    /// <summary>Fläche um das Etikett.</summary>
    public static readonly StyledProperty<IBrush?> ViewfinderProperty = AvaloniaProperty.Register<LabelCanvas, IBrush?>(nameof(Viewfinder));
    /// <summary>Rasterlinien.</summary>
    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<LabelCanvas, IBrush?>(nameof(GridBrush));
    /// <summary>Auswahl und Griffe.</summary>
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty = AvaloniaProperty.Register<LabelCanvas, IBrush?>(nameof(SelectionBrush));
    /// <summary>Füllung des Auswahlrahmens.</summary>
    public static readonly StyledProperty<IBrush?> FrameFillProperty = AvaloniaProperty.Register<LabelCanvas, IBrush?>(nameof(FrameFill));
    /// <summary>Füllung der Griffe.</summary>
    public static readonly StyledProperty<IBrush?> HandleFillProperty = AvaloniaProperty.Register<LabelCanvas, IBrush?>(nameof(HandleFill));
    /// <summary>Fehler am Objekt.</summary>
    public static readonly StyledProperty<IBrush?> ErrorBrushProperty = AvaloniaProperty.Register<LabelCanvas, IBrush?>(nameof(ErrorBrush));
    /// <summary>Schatten/Rand des Etiketts.</summary>
    public static readonly StyledProperty<IBrush?> LabelEdgeProperty = AvaloniaProperty.Register<LabelCanvas, IBrush?>(nameof(LabelEdge));

    private readonly PreviewBitmap _preview = new();
    private DesignerSession? _session;
    private double _zoom = 1;
    private bool _renderPending, _bitmapDirty = true;
    private string? _renderError;

    static LabelCanvas()
    {
        AffectsRender<LabelCanvas>(ViewfinderProperty, GridBrushProperty, SelectionBrushProperty, FrameFillProperty, HandleFillProperty,
            ErrorBrushProperty, LabelEdgeProperty);
        FocusableProperty.OverrideDefaultValue<LabelCanvas>(true);
    }

    /// <summary>
    /// Neue Arbeitsfläche; Farben aus den Theme-Ressourcen. Auswahl, Raster und Rahmen folgen der Akzentfarbe des
    /// Systems (der Grundton ist auf dem weißen Etikett und auf der dunklen Fläche lesbar). Fehler und Griffe liegen auf
    /// dem immer weißen Etikett und nehmen deshalb in beiden Themes die Ressourcen des hellen Themes.
    /// </summary>
    public LabelCanvas()
    {
        ClipToBounds = true;
        this.SetResource(ViewfinderProperty, "ViewfinderBackground");
        this.SetResource(LabelEdgeProperty, "CardStrokeColorDefaultBrush");
        Bind(SelectionBrushProperty, this.GetResourceObservable("SystemAccentColor", value => Tint(value, 0xFF)));
        Bind(GridBrushProperty, this.GetResourceObservable("SystemAccentColor", value => Tint(value, 0x17)));
        Bind(FrameFillProperty, this.GetResourceObservable("SystemAccentColor", value => Tint(value, 0x26)));
        ErrorBrush = LightThemeBrush("SystemFillColorCriticalBrush");
        HandleFill = LightThemeBrush("ButtonBackground");
        Avalonia.Automation.AutomationProperties.SetName(this, DesignerStrings.Designer_Canvas);
        // Seite verlassen: Bild freigeben; beim Zurückkehren neu zeichnen
        DetachedFromVisualTree += (_, _) => _preview.Dispose();
        AttachedToVisualTree += (_, _) => InvalidateLabel();
    }

    /// <summary>Die Akzentfarbe mit eigener Deckkraft als Pinsel (null, wenn die Ressource keine Farbe ist).</summary>
    private static IBrush? Tint(object? value, byte alpha) =>
        value is Color color ? new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)) : null;

    /// <summary>Ein Pinsel aus dem hellen Theme (für Zeichen auf dem weißen Etikett), unabhängig vom eingestellten Theme.</summary>
    private static IBrush? LightThemeBrush(string key) =>
        Application.Current?.TryGetResource(key, Avalonia.Styling.ThemeVariant.Light, out var value) == true ? value as IBrush : null;

    /// <summary>Fläche um das Etikett.</summary>
    public IBrush? Viewfinder { get => GetValue(ViewfinderProperty); set => SetValue(ViewfinderProperty, value); }
    /// <summary>Rasterlinien.</summary>
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    /// <summary>Auswahl und Griffe.</summary>
    public IBrush? SelectionBrush { get => GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }
    /// <summary>Füllung des Auswahlrahmens.</summary>
    public IBrush? FrameFill { get => GetValue(FrameFillProperty); set => SetValue(FrameFillProperty, value); }
    /// <summary>Füllung der Griffe.</summary>
    public IBrush? HandleFill { get => GetValue(HandleFillProperty); set => SetValue(HandleFillProperty, value); }
    /// <summary>Fehler am Objekt.</summary>
    public IBrush? ErrorBrush { get => GetValue(ErrorBrushProperty); set => SetValue(ErrorBrushProperty, value); }
    /// <summary>Rand des Etiketts.</summary>
    public IBrush? LabelEdge { get => GetValue(LabelEdgeProperty); set => SetValue(LabelEdgeProperty, value); }

    /// <summary>Der Arbeitsstand, den die Fläche zeigt und ändert.</summary>
    public DesignerSession? Session
    {
        get => _session;
        set
        {
            if (_session is not null)
            {
                _session.Replaced -= CancelGesture;
                _session.State.View.Changed -= InvalidateOverlay;
            }
            CancelGesture();
            _session = value;
            if (_session is not null)
            {
                _session.Replaced += CancelGesture;
                _session.State.View.Changed += InvalidateOverlay;
            }
            InvalidateLabel();
            InvalidateMeasure();
        }
    }

    /// <summary>Zoom als Faktor (1 = 100 % = Originalgröße), 0,1 … 30, stufenlos.</summary>
    public double Zoom
    {
        get => _zoom;
        set
        {
            var zoom = ClampZoom(value);
            if (zoom == _zoom) return;
            _zoom = zoom;
            InvalidateMeasure();
            InvalidateVisual();
            ViewChanged?.Invoke();
        }
    }

    /// <summary>Zoom auf 10 … 3000 % begrenzt und auf ganze Prozent gerundet; nicht endlich → 100 %.</summary>
    public static double ClampZoom(double zoom) =>
        double.IsFinite(zoom) ? Math.Clamp(Math.Round(zoom * 100) / 100, MinZoom, MaxZoom) : 1;

    /// <summary>Bildschirmpunkte je mm beim aktuellen Zoom.</summary>
    public double PixelsPerMm => _zoom * PixelsPerMmAt100;

    /// <summary>Wie oft das Etikett neu gezeichnet wurde (Tests: nur bei Änderungen).</summary>
    public int RenderCount { get; private set; }

    /// <summary>Das aktuelle Etikettenbild (Tests), null vor dem ersten Zeichnen oder nach einem Fehler.</summary>
    internal WriteableBitmap? PreviewImage => _preview.Bitmap;

    /// <summary>Wie oft ein neues Vorschaubild angelegt wurde (Tests: keine neuen Bilder beim Ziehen).</summary>
    public int BitmapAllocations => _preview.Allocations;

    /// <summary>Lage oder Maßstab des Etiketts auf der Fläche haben sich geändert (für die Lineale).</summary>
    public event Action? ViewChanged;

    /// <summary>Strg+Mausrad: Zoom mit dem Faktor an der Stelle <c>Position</c> (Flächenkoordinaten).</summary>
    public event Action<double, Point>? WheelZoom;

    /// <summary>Breite und Höhe der bearbeiteten Seite in mm, so wie Druck und Vorschau sie in Punkten haben.</summary>
    public (double Width, double Height) LabelSizeMm
    {
        get
        {
            if (_session is null) return (0, 0);
            var setup = _session.Setup;
            var (width, height) = _session.PageSizeMm;
            return (Units.ToMm(Math.Max(1, Units.ToDots(width, setup.Dpi)), setup.Dpi),
                Units.ToMm(Math.Max(1, Units.ToDots(height, setup.Dpi)), setup.Dpi));
        }
    }

    /// <summary>Das Papier um das Etikett (mehrere Etiketten nebeneinander, Bogen, Ränder) in mm relativ zum Etikett.</summary>
    internal SheetLayout Sheet => _renderSheet ?? (_session is null ? SheetLayout.Single(0, 0) : SheetLayout.For(_session.Setup, LabelSizeMm.Width, LabelSizeMm.Height));

    // UX-002: während eines Bildes gilt ein Papier (ToScreen fragt es sonst je Objekt neu ab)
    private SheetLayout? _renderSheet;

    /// <summary>Linke obere Ecke des Etiketts auf der Fläche.</summary>
    public Point LabelOrigin
    {
        get
        {
            var sheet = Sheet;
            double s = PixelsPerMm;
            double left = Math.Max(Pad, Math.Round((Bounds.Width - sheet.Width * s) / 2)) - sheet.X * s;
            double top = Math.Max(Pad, Math.Round((Bounds.Height - sheet.Height * s) / 2)) - sheet.Y * s;
            return new Point(Math.Round(left), Math.Round(top));
        }
    }

    /// <summary>Punkt der Fläche in mm auf dem Etikett.</summary>
    public (double X, double Y) ToMm(Point point)
    {
        var origin = LabelOrigin;
        return ((point.X - origin.X) / PixelsPerMm, (point.Y - origin.Y) / PixelsPerMm);
    }

    /// <summary>Rechteck in mm auf der Fläche.</summary>
    public Rect ToScreen(RectMm rect)
    {
        var origin = LabelOrigin;
        double s = PixelsPerMm;
        return new Rect(origin.X + rect.X * s, origin.Y + rect.Y * s, rect.Width * s, rect.Height * s);
    }

    /// <summary>Punkt in mm auf der Fläche.</summary>
    public Point ToScreen(double x, double y)
    {
        var origin = LabelOrigin;
        return new Point(origin.X + x * PixelsPerMm, origin.Y + y * PixelsPerMm);
    }

    /// <summary>
    /// Zoom, bei dem das ganze Papier mit dem Etikett in <paramref name="viewport"/> passt – auf eine 10-%-Stufe abgerundet
    /// (UI-469).
    /// </summary>
    public double FitZoom(Size viewport) => FitZoom(viewport, new RectMm(Sheet.X, Sheet.Y, Sheet.Width, Sheet.Height));

    /// <summary>Zoom, bei dem <paramref name="area"/> (mm) in <paramref name="viewport"/> passt, auf 10 % abgerundet.</summary>
    public static double FitZoom(Size viewport, RectMm area)
    {
        if (area.Width <= 0 || area.Height <= 0 || viewport.Width <= 2 * Pad || viewport.Height <= 2 * Pad) return 1;
        double fit = Math.Min((viewport.Width - 2 * Pad) / (area.Width * PixelsPerMmAt100), (viewport.Height - 2 * Pad) / (area.Height * PixelsPerMmAt100));
        double stepped = Math.Floor(fit * 10 + 1e-9) / 10;
        return Math.Clamp(stepped < MinZoom ? MinZoom : stepped, MinZoom, MaxZoom);
    }

    /// <summary>Die nächste Zoomstufe der Liste über bzw. (<paramref name="steps"/> &lt; 0) unter <paramref name="zoom"/>.</summary>
    public static double StepZoom(double zoom, int steps)
    {
        if (steps == 0) return Math.Clamp(zoom, ZoomLevels[0], ZoomLevels[^1]);
        int index = steps > 0
            ? Array.FindIndex(ZoomLevels, z => z > zoom + 1e-9) + steps - 1
            : Array.FindLastIndex(ZoomLevels, z => z < zoom - 1e-9) + steps + 1;
        if (steps > 0 && index < steps - 1) index = ZoomLevels.Length - 1; // schon die größte Stufe
        return ZoomLevels[Math.Clamp(index, 0, ZoomLevels.Length - 1)];
    }

    // ================= Neu zeichnen =================

    /// <summary>Das Etikett hat sich geändert: Bild neu zeichnen (gebündelt, einmal je Durchlauf der Oberfläche).</summary>
    public void InvalidateLabel()
    {
        _bitmapDirty = true;
        InvalidateMeasure();
        InvalidateVisual();
        if (_renderPending) return;
        _renderPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _renderPending = false;
            if (_bitmapDirty) RenderLabel();
        }, DispatcherPriority.Render);
    }

    /// <summary>Nur die Auswahl oder das Raster hat sich geändert: Überlagerung neu zeichnen, das Etikettenbild bleibt.</summary>
    public void InvalidateOverlay() => InvalidateVisual();

    /// <summary>Zeichnet das Etikettenbild jetzt (sonst gebündelt nach einer Änderung).</summary>
    public void RenderLabel()
    {
        _bitmapDirty = false;
        if (_session is null) return;
        var document = _session.View;
        var setup = document.Setup;
        long pixels = (long)Math.Max(1, Units.ToDots(setup.WidthMm, setup.Dpi)) * Math.Max(1, Units.ToDots(setup.HeightMm, setup.Dpi));
        double scale = pixels > MaxPreviewPixels ? Math.Sqrt((double)MaxPreviewPixels / pixels) : 1;
        // Ein Pixel je Punkt: 1 Bit mit Schwelle 128 wie beim Druck (ZPL-Grafik). Nur das verkleinerte Bild sehr großer
        // Etiketten bleibt in Graustufen. Fehler zeichnet die Überlagerung (im Bild würden sie mit der Schwelle schwarz).
        // Designer: auch nicht druckbare Objekte und Entwurfsebenen, ohne im Designer ausgeblendete Ebenen
        var options = new Core.Rendering.RenderOptions { Scale = scale, MonochromeThreshold = scale == 1 ? PrintThreshold : null, Target = RenderTarget.Designer };
        try
        {
            using var bitmap = LabelRenderer.Render(document, _session.Analysis.Data, options);
            _preview.Update(bitmap);
            _renderError = null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InsufficientMemoryException)
        {
            _renderError = string.Format(System.Globalization.CultureInfo.CurrentCulture, DesignerStrings.Designer_Error_Preview, ex.Message);
            // Kein veraltetes Bild stehen lassen (und seinen Speicher freigeben): das Etikett bleibt leer mit rotem Rand
            _preview.Dispose();
        }
        RenderCount++;
        InvalidateVisual();
        Rendered?.Invoke();
    }

    /// <summary>Das Etikettenbild wurde neu gezeichnet (oder das Zeichnen ist fehlgeschlagen, siehe <see cref="RenderError"/>).</summary>
    public event Action? Rendered;

    /// <summary>Fehler beim Zeichnen des Etiketts (zu groß, zu wenig Speicher), sonst null.</summary>
    public string? RenderError => _renderError;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var sheet = Sheet;
        return new Size(Math.Ceiling(sheet.Width * PixelsPerMm + 2 * Pad), Math.Ceiling(sheet.Height * PixelsPerMm + 2 * Pad));
    }

    /// <inheritdoc/>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ViewChanged?.Invoke();
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Viewfinder ?? Brushes.Transparent, new Rect(Bounds.Size));
        if (_session is null) return;
        _renderSheet = null;
        _renderSheet = Sheet;
        try { RenderLabelAndOverlay(context); }
        finally
        {
            _renderSheet = null;
            _renderMedia = null;
        }
    }

    private void RenderLabelAndOverlay(DrawingContext context)
    {
        if (_session is null) return;
        var (w, h) = LabelSizeMm;
        var origin = LabelOrigin;
        var label = new Rect(origin.X, origin.Y, w * PixelsPerMm, h * PixelsPerMm);

        // C15: Medium passend zum Drucker (Band, Rolle, Träger) hinter dem Etikett (PrinterUx/LabelCanvas.Media.cs)
        _renderMedia = PrinterUx.MediaView.For(_session.State, _session.Setup);
        DrawMediaBack(context, label, _renderMedia);
        DrawSheet(context, label);
        // Das Etikett: weiß wie das Material (C15: P-touch in der Bandfarbe der Ansicht), darauf das Bild aus dem Renderer
        if (LabelEdge is { } edge) context.DrawRectangle(null, new Pen(edge, 1), label.Inflate(0.5));
        context.FillRectangle(LabelFill(_renderMedia), label);
        if (_renderError is not null && ErrorBrush is { } failed) context.DrawRectangle(null, new Pen(failed, 2), label.Inflate(1));
        if (_preview.Bitmap is { } bitmap)
        {
            // Vergrößert: Punkte scharf zeigen (wie gedruckt); verkleinert: weich verkleinern (Pixelansicht: immer scharf)
            double pixelsPerDot = label.Width / bitmap.PixelSize.Width;
            var mode = pixelsPerDot >= 1 || _session.State.View.PixelView ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
            DrawLabelImage(context, bitmap, new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                new Rect(label.X, label.Y, bitmap.PixelSize.Width * label.Width / Math.Max(1, bitmap.PixelSize.Width), Math.Min(label.Height, bitmap.PixelSize.Height * pixelsPerDot)), mode, _renderMedia);
        }

        // B11: gerundete Ecken des Etiketts (Catalog/LabelCanvas.Catalog.cs)
        DrawLabelCorners(context, label);
        // C15: Ecken auf dem Träger, Schnittkanten, nicht druckbarer Bereich
        DrawMediaFront(context, label, _renderMedia);
        // Vorlagenbilder und RFID-/NFC-Marken (B4, Objects/LabelCanvas.Objects.cs)
        DrawObjectOverlays(context);
        if (_session.State.Settings.ShowGrid) DrawGrid(context, label);
        DrawPrintArea(context, label);
        // B17: Grenzen der Druckköpfe eines Mehrkopf-Druckers (UI/Devices/LabelCanvas.Devices.cs)
        DrawHeads(context, label);
        DrawItems(context);
        DrawGuides(context);
        DrawGesture(context);
    }
}
