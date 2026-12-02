// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>
/// Die Arbeitsfläche des Formular-Designers: darunter das Formular, wie es läuft (<see cref="FormView"/> im Entwurf, nicht
/// bedienbar), darüber Raster (eigenes Raster der Formulare, UI-477/1136/1137), Auswahl mit acht Anfassern, Verschieben
/// und Größe ändern mit Fangen am Raster (Lage sperren und Seitenverhältnis beachten, FO-137/138) und die Marker:
/// Ereignis (Blitz, das Objekt hat Aktionen), gesperrt, Tab-Reihenfolge.
/// </summary>
internal sealed class FormCanvas : Canvas
{
    private const double Handle = 6;
    private readonly FormView _view;
    private readonly Overlay _overlay;
    private readonly List<FormObject> _selection = [];
    private FormDefinition? _form;
    private Point _press;
    private int _handle = -1;
    private Dictionary<string, (double X, double Y, double W, double H)> _start = [];
    private bool _dragging;

    public FormCanvas(FormView view)
    {
        _view = view;
        _overlay = new Overlay(this);
        Children.Add(_view);
        Children.Add(_overlay);
        Focusable = true;
        ClipToBounds = true;
        Background = Brushes.Transparent;
    }

    /// <summary>Raster in Pixeln.</summary>
    public (int X, int Y) Grid { get; set; } = (10, 10);

    /// <summary>Gesperrtes Formular: nur ansehen.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Tab-Reihenfolge als Marker zeigen.</summary>
    public bool ShowTabOrder { get; set; }

    /// <summary>Die gewählten Objekte.</summary>
    public IReadOnlyList<FormObject> Selection => _selection;

    /// <summary>Die Auswahl hat sich geändert.</summary>
    public event Action? SelectionChanged;

    /// <summary>Vor einer Änderung (Rückgängig), danach <see cref="Changed"/>.</summary>
    public event Action<string>? Changing;

    /// <summary>Lage oder Größe hat sich geändert.</summary>
    public event Action? Changed;

    /// <summary>Zeigt ein Formular.</summary>
    public void Show(LabelDocument document, string? path, FormDefinition? form)
    {
        _form = form;
        _selection.RemoveAll(o => form is null || !form.AllObjects().Contains(o));
        if (form is null)
        {
            _view.IsVisible = false;
            Width = Height = 0;
        }
        else
        {
            _view.IsVisible = true;
            _view.ShowDesign(document, path, form);
            Width = Math.Max(50, FormAccess.ToDouble(form.Get("width"), 800));
            Height = Math.Max(50, FormAccess.ToDouble(form.Get("height"), 600));
            _view.Width = Width;
            _view.Height = Height;
        }
        _overlay.Width = Width;
        _overlay.Height = Height;
        _overlay.InvalidateVisual();
    }

    /// <summary>Neu zeichnen (nach Änderungen an Objekten).</summary>
    public void Refresh()
    {
        if (_form is null) return;
        _view.Rebuild();
        _overlay.InvalidateVisual();
    }

    /// <summary>Wählt Objekte.</summary>
    public void Select(IEnumerable<FormObject> objects)
    {
        _selection.Clear();
        _selection.AddRange(objects);
        _overlay.InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <summary>Rechteck eines Objekts auf der Fläche (Gruppen: absolut).</summary>
    internal Rect RectOf(FormObject obj)
    {
        if (_form is null) return default;
        double offsetX = 0, offsetY = 0;
        var parent = _form.AllObjects().FirstOrDefault(o => o.Items.Contains(obj));
        if (parent is not null)
        {
            var p = RectOf(parent);
            offsetX = p.X;
            offsetY = p.Y;
        }
        return new Rect(offsetX + FormAccess.ToDouble(obj.Get("left")), offsetY + FormAccess.ToDouble(obj.Get("top")),
            Math.Max(1, FormAccess.ToDouble(obj.Get("width"), 1)), Math.Max(1, FormAccess.ToDouble(obj.Get("height"), 1)));
    }

    /// <summary>Das oberste Objekt an einem Punkt (Gruppen werden als Ganzes gewählt).</summary>
    internal FormObject? HitTest(Point point) =>
        _form?.Objects.AsEnumerable().Reverse().FirstOrDefault(o => RectOf(o).Contains(point));

    private int HandleAt(Point point)
    {
        if (_selection.Count != 1) return -1;
        var handles = Handles(RectOf(_selection[0]));
        for (int i = 0; i < handles.Length; i++)
            if (new Rect(handles[i].X - Handle, handles[i].Y - Handle, Handle * 2, Handle * 2).Contains(point)) return i;
        return -1;
    }

    private static Point[] Handles(Rect r) =>
    [
        r.TopLeft, new(r.Center.X, r.Top), r.TopRight, new(r.Right, r.Center.Y),
        r.BottomRight, new(r.Center.X, r.Bottom), r.BottomLeft, new(r.Left, r.Center.Y),
    ];

    private static double Snap(double value, int grid) =>
        grid <= 1 ? Math.Round(value, MidpointRounding.AwayFromZero) : Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        _press = point;
        _dragging = false;
        _handle = HandleAt(point);
        if (_handle < 0)
        {
            var hit = HitTest(point);
            if (hit is null) Select([]);
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Control))
                Select(_selection.Contains(hit) ? _selection.Where(o => o != hit).ToList() : [.. _selection, hit]);
            else if (!_selection.Contains(hit)) Select([hit]);
        }
        _start = _selection.ToDictionary(o => o.Id, o => (FormAccess.ToDouble(o.Get("left")), FormAccess.ToDouble(o.Get("top")),
            FormAccess.ToDouble(o.Get("width"), 1), FormAccess.ToDouble(o.Get("height"), 1)));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_selection.Count == 0 || ReadOnly || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var delta = e.GetPosition(this) - _press;
        if (!_dragging && Math.Abs(delta.X) + Math.Abs(delta.Y) < 3) return;
        if (!_dragging) Changing?.Invoke(FormStrings.Form_Ui_UndoMove);
        _dragging = true;
        if (_handle >= 0) Resize(_selection[0], delta);
        else MoveBy(delta);
        _view.Rebuild();
        _overlay.InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (_dragging) Changed?.Invoke();
        _dragging = false;
        _handle = -1;
    }

    /// <summary>Verschiebt die Auswahl um <paramref name="delta"/> (ab Beginn des Ziehens), am Raster gefangen.</summary>
    internal void MoveBy(Vector delta)
    {
        foreach (var obj in _selection)
        {
            if (FormAccess.IsTrue(obj.Get("lockPosition")) || !_start.TryGetValue(obj.Id, out var start)) continue;
            obj.Set("left", FormAccess.Text(Snap(start.X + delta.X, Grid.X)));
            obj.Set("top", FormAccess.Text(Snap(start.Y + delta.Y, Grid.Y)));
        }
    }

    private void Resize(FormObject obj, Vector delta)
    {
        if (FormAccess.IsTrue(obj.Get("lockPosition")) || !_start.TryGetValue(obj.Id, out var s)) return;
        double x = s.X, y = s.Y, w = s.W, h = s.H;
        bool left = _handle is 0 or 6 or 7, right = _handle is 2 or 3 or 4, top = _handle is 0 or 1 or 2, bottom = _handle is 4 or 5 or 6;
        if (right) w = Snap(s.X + s.W + delta.X, Grid.X) - x;
        if (left) { x = Snap(s.X + delta.X, Grid.X); w = s.X + s.W - x; }
        if (bottom) h = Snap(s.Y + s.H + delta.Y, Grid.Y) - y;
        if (top) { y = Snap(s.Y + delta.Y, Grid.Y); h = s.Y + s.H - y; }
        if (FormAccess.IsTrue(obj.Get("keepAspectRatio")) && s.W > 0 && s.H > 0)
        {
            double ratio = s.W / s.H;
            if (_handle is 1 or 5) w = h * ratio;
            else h = w / ratio;
        }
        obj.Set("left", FormAccess.Text(x));
        obj.Set("top", FormAccess.Text(y));
        obj.Set("width", FormAccess.Text(Math.Max(Grid.X > 1 ? Grid.X : 4, w)));
        obj.Set("height", FormAccess.Text(Math.Max(Grid.Y > 1 ? Grid.Y : 4, h)));
    }

    /// <summary>Pfeiltasten verschieben die Auswahl (mit Umschalt um das Raster).</summary>
    public void Nudge(int dx, int dy, bool grid)
    {
        if (_selection.Count == 0 || ReadOnly) return;
        Changing?.Invoke(FormStrings.Form_Ui_UndoMove);
        foreach (var obj in _selection)
        {
            if (FormAccess.IsTrue(obj.Get("lockPosition"))) continue;
            obj.Set("left", FormAccess.Text(FormAccess.ToDouble(obj.Get("left")) + dx * (grid ? Grid.X : 1)));
            obj.Set("top", FormAccess.Text(FormAccess.ToDouble(obj.Get("top")) + dy * (grid ? Grid.Y : 1)));
        }
        Refresh();
        Changed?.Invoke();
    }

    /// <summary>Die Zeichenebene über dem Formular: Raster, Auswahl, Anfasser, Marker.</summary>
    private sealed class Overlay(FormCanvas owner) : Control
    {
        private static readonly IBrush s_select = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
        private static readonly IBrush s_marker = new SolidColorBrush(Color.FromRgb(0xE8, 0x8A, 0x00));
        private static readonly IBrush s_grid = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80));
        private static readonly Typeface s_font = new("Segoe UI, Inter");

        public override void Render(DrawingContext context)
        {
            if (owner._form is not { } form) return;
            var (gx, gy) = owner.Grid;
            if (gx >= 4 && gy >= 4)
                for (double x = 0; x < Bounds.Width; x += gx)
                    for (double y = 0; y < Bounds.Height; y += gy)
                        context.FillRectangle(s_grid, new Rect(x, y, 1, 1));
            var pen = new Pen(s_select, 1, DashStyle.Dash);
            foreach (var obj in form.AllObjects())
            {
                var rect = owner.RectOf(obj);
                if (obj.Type is FormObjectTypes.Group or FormObjectTypes.Frame) context.DrawRectangle(null, new Pen(s_grid, 1, DashStyle.Dot), rect);
                var markers = new List<string>();
                // Ereignis-Marker: das Objekt löst Aktionen aus
                if (obj.HasEvents()) markers.Add("⚡");
                if (FormAccess.IsTrue(obj.Get("lockPosition"))) markers.Add("🔒");
                if (owner.ShowTabOrder && FormAccess.ToInt(obj.Get("tabOrder")) > 0) markers.Add(FormAccess.ToInt(obj.Get("tabOrder")).ToString(CultureInfo.CurrentCulture));
                double mx = rect.Right - 2;
                foreach (var marker in markers.AsEnumerable().Reverse())
                {
                    var text = new FormattedText(marker, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, s_font, 10, Brushes.White);
                    double w = Math.Max(14, text.Width + 6);
                    mx -= w;
                    var box = new Rect(mx, rect.Top + 2, w, 14);
                    context.FillRectangle(s_marker, box, 3);
                    context.DrawText(text, new Point(box.X + (box.Width - text.Width) / 2, box.Y + (box.Height - text.Height) / 2));
                    mx -= 2;
                }
            }
            foreach (var obj in owner._selection)
            {
                var rect = owner.RectOf(obj);
                context.DrawRectangle(null, pen, rect.Inflate(1));
                if (owner._selection.Count != 1) continue;
                foreach (var handle in Handles(rect))
                    context.FillRectangle(s_select, new Rect(handle.X - Handle / 2, handle.Y - Handle / 2, Handle, Handle));
            }
        }
    }
}
