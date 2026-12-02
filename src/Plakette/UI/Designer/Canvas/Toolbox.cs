// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// Der Werkzeugkasten (B3, UI-240 ff.): alle Objektarten als Knöpfe mit Symbol und (abschaltbarer) Beschriftung. Ein Klick
/// wählt das Werkzeug – der nächste Klick auf die Fläche fügt ein, Ziehen auf der Fläche zieht einen Rahmen auf; Ziehen aus
/// dem Werkzeugkasten auf die Fläche fügt an der Stelle ein; Eingabe auf einem Knopf fügt mitten ein. Text, Textfeld und
/// Barcode haben ein Klappmenü „Schnell-Datenquelle“: vorhandene Variable wählen oder neu anlegen.
/// </summary>
internal sealed class Toolbox : StackPanel
{
    private readonly DesignerSession _session;
    private readonly Func<LabelCanvas> _canvas;
    private readonly Action<ItemKind> _insertCentered;
    private readonly List<(ItemKind Kind, Button Button, TextBlock Label)> _tools = [];
    // Je Werkzeug die Zeile im Kasten und der Pfeil der Schnell-Datenquelle (einfache Ansicht)
    private readonly Dictionary<ItemKind, (Control Row, Control? Quick)> _rows = [];
    // Ziehen aus dem Werkzeugkasten auf die Fläche
    private ItemKind? _dragKind;
    private Point _dragStart;
    private bool _dragging;

    /// <summary>Die Werkzeuge in ihrer Reihenfolge mit Symbol.</summary>
    public static readonly (ItemKind Kind, string Icon)[] Kinds =
    [
        (ItemKind.Text, DesignerIcons.ToolText), (ItemKind.TextBox, DesignerIcons.ToolTextBox), (ItemKind.RichText, DesignerIcons.ToolRichText),
        (ItemKind.ArcText, DesignerIcons.ToolArcText), (ItemKind.Barcode, DesignerIcons.ToolBarcode), (ItemKind.Image, DesignerIcons.ToolImage),
        (ItemKind.Rectangle, DesignerIcons.ToolRectangle), (ItemKind.Line, DesignerIcons.ToolLine), (ItemKind.Ellipse, DesignerIcons.ToolEllipse),
        (ItemKind.Inverse, DesignerIcons.ToolInverse), (ItemKind.Polygon, DesignerIcons.ToolPolygon), (ItemKind.Symbol, DesignerIcons.ToolSymbol),
        (ItemKind.Table, DesignerIcons.ToolTable), (ItemKind.TracingImage, DesignerIcons.ToolTracing), (ItemKind.Rfid, DesignerIcons.ToolRfid),
        (ItemKind.Nfc, DesignerIcons.ToolNfc),
    ];

    /// <summary>Werkzeugkasten für die Sitzung; <paramref name="insertCentered"/> fügt mitten ein (Bild: mit Dateidialog).</summary>
    public Toolbox(DesignerSession session, Func<LabelCanvas> canvas, Action<ItemKind> insertCentered)
    {
        _session = session;
        _canvas = canvas;
        _insertCentered = insertCentered;
        Orientation = Orientation.Vertical;
        Margin = new Thickness(2, 4, 2, 4);
        Spacing = 1;
        foreach (var (kind, icon) in Kinds) Children.Add(Tool(kind, icon));
        var menu = new ContextMenu();
        var labels = new MenuItem { Header = CanvasStrings.Canvas_Toolbox_ShowLabels, ToggleType = MenuItemToggleType.CheckBox, IsChecked = session.State.View.ToolboxLabels };
        labels.Click += (_, _) => ShowLabels(!session.State.View.ToolboxLabels);
        menu.Items.Add(labels);
        menu.Opening += (_, _) => labels.IsChecked = session.State.View.ToolboxLabels;
        ContextMenu = menu;
        ShowLabels(session.State.View.ToolboxLabels);
        AddHandler(PointerMovedEvent, OnDragMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnDragReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>Anzeigename einer Objektart.</summary>
    public static string KindLabel(ItemKind kind) => kind switch
    {
        ItemKind.Image => DesignerStrings.Designer_Type_Image,
        _ => DesignerSession.TypeLabel(DesignerSession.Create(kind)),
    };

    /// <summary>Der Knopf eines Werkzeugs (Tests).</summary>
    public Button ButtonFor(ItemKind kind) => _tools.First(t => t.Kind == kind).Button;

    /// <summary>Beschriftungen der Werkzeuge ein- bzw. ausblenden (UI-259).</summary>
    public void ShowLabels(bool show)
    {
        _session.State.View.ToolboxLabels = show;
        foreach (var (_, button, label) in _tools)
        {
            label.IsVisible = show;
            button.Width = show ? 60 : 36;
        }
    }

    private Control Tool(ItemKind kind, string icon)
    {
        string name = KindLabel(kind);
        // UX-005: lange Namen („Formatierter Text“, „Text auf Bogen“) in zwei Zeilen statt abgeschnitten; der ganze Name auch als Tooltip
        var label = new TextBlock { Text = name, FontSize = 9, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 56 };
        var content = new StackPanel { Spacing = 2 };
        var symbol = DesignerIcons.Create(icon, 18);
        symbol.HorizontalAlignment = HorizontalAlignment.Center;
        content.Children.Add(symbol);
        content.Children.Add(label);
        var button = new Button { Content = content, Padding = new Thickness(2, 4), MinWidth = 0, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Classes.Add("tool");
        ToolTip.SetTip(button, string.Format(CultureInfo.CurrentCulture, CanvasStrings.Canvas_Toolbox_Tip, name));
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => Arm(kind);
        button.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            _insertCentered(kind);
            e.Handled = true;
        };
        button.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            _dragKind = kind;
            _dragStart = e.GetPosition(this);
            _dragging = false;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        _tools.Add((kind, button, label));
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        pair.Children.Add(button);
        // Platz für den Pfeil der Schnell-Datenquelle auch ohne Pfeil: alle Werkzeuge stehen bündig
        if (kind is not (ItemKind.Text or ItemKind.TextBox or ItemKind.Barcode))
        {
            pair.Children.Add(new Border { Width = 12 });
            _rows[kind] = (pair, null);
            return pair;
        }

        // Schnell-Datenquelle (UI-253, UI-258): Pfeil neben dem Werkzeug
        var quick = new Button { Content = DesignerIcons.Create(DesignerIcons.Expanded, 8), Padding = new Thickness(0, 4), MinWidth = 0, Width = 12,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch };
        ToolTip.SetTip(quick, CanvasStrings.Canvas_Toolbox_QuickSource);
        Avalonia.Automation.AutomationProperties.SetName(quick, string.Format(CultureInfo.CurrentCulture, CanvasStrings.Canvas_Toolbox_QuickSourceFor, name));
        var flyout = new MenuFlyout();
        flyout.Opening += (_, _) => FillQuickMenu(flyout, kind);
        quick.Flyout = flyout;
        pair.Children.Add(quick);
        _rows[kind] = (pair, quick);
        return pair;
    }

    /// <summary>
    /// Einfache Ansicht: nur die Werkzeuge aus <see cref="SimpleView.Tools"/>, ohne Schnell-Datenquelle (Variablen gibt es
    /// dort nicht); sonst alle.
    /// </summary>
    public void ApplyViewMode(bool simple)
    {
        foreach (var (kind, (row, quick)) in _rows)
        {
            row.IsVisible = SimpleView.ShowsTool(kind, simple);
            // Der Pfeil bleibt als leerer Platz stehen, damit die Werkzeuge bündig bleiben
            if (quick is null) continue;
            quick.Opacity = simple ? 0 : 1;
            quick.IsHitTestVisible = !simple;
            quick.IsTabStop = !simple;
        }
    }

    /// <summary>Ist das Werkzeug im Kasten zu sehen (Tests)?</summary>
    internal bool ShowsTool(ItemKind kind) => _rows[kind].Row.IsVisible;

    /// <summary>
    /// Legt ein neues Objekt der Art an (die Seite setzt die Vorgaben: Schrift neuer Texte B5, Stil der letzten Form B4);
    /// ohne Angabe die Vorgaben des Modells. null = die Objektart ist abgeschaltet (Richtlinie, B18; die Seite meldet es).
    /// </summary>
    public Func<ItemKind, LabelItem?> Create { get; set; } = DesignerSession.Create;

    /// <summary>
    /// Objektarten, die beim Einfügen einen Dialog brauchen (Datei, Zwischenablage, Symbolbibliothek – Spezifikation 0.3 §7 C16b)
    /// und darum gleich mittig eingefügt werden.
    /// </summary>
    internal static bool NeedsDialog(ItemKind kind) => kind is ItemKind.Image or ItemKind.TracingImage or ItemKind.RichTextFromClipboard or ItemKind.Symbol;

    /// <summary>Werkzeug wählen: der nächste Klick auf die Fläche fügt ein (Esc bricht ab).</summary>
    public void Arm(ItemKind kind)
    {
        if (NeedsDialog(kind))
        {
            // Ein Bild braucht seine Datei: gleich den Dialog
            _insertCentered(kind);
            return;
        }
        var canvas = _canvas();
        if (Create(kind) is null) return;
        canvas.Tool = () => Create(kind) ?? DesignerSession.Create(kind);
        canvas.Focus();
        ArmedKind = kind;
        Armed?.Invoke(kind);
    }

    /// <summary>Das gewählte Werkzeug, sonst null.</summary>
    public ItemKind? ArmedKind { get; set; }

    /// <summary>Ein Werkzeug wurde gewählt (Hinweisleiste).</summary>
    public event Action<ItemKind>? Armed;

    /// <summary>Menü der Schnell-Datenquelle: Variablen des Etiketts, dann neue Variable je Art.</summary>
    internal void FillQuickMenu(MenuFlyout flyout, ItemKind kind)
    {
        flyout.Items.Clear();
        var pick = new MenuItem { Header = CanvasStrings.Canvas_Toolbox_PickSource };
        foreach (var variable in _session.Variables)
        {
            var entry = new MenuItem { Header = Template.Placeholder(variable.Name) + " · " + PropertyPanel.VariableTypeLabel(variable) };
            var name = variable.Name;
            entry.Click += (_, _) => InsertBound(kind, name);
            pick.Items.Add(entry);
        }
        if (pick.Items.Count == 0) pick.Items.Add(new MenuItem { Header = DesignerStrings.Designer_Props_NoVariables, IsEnabled = false });
        flyout.Items.Add(pick);
        var create = new MenuItem { Header = CanvasStrings.Canvas_Toolbox_NewSource };
        // Neue Variable (UI-254), aktuelles Datum (UI-255), aktuelle Uhrzeit (UI-256), Zähler (UI-257)
        foreach (var (label, variableKind, content) in new (string, VariableKind, DateTimeContent?)[]
        {
            (DesignerStrings.Designer_VariableType_Prompt, VariableKind.Prompt, null), (DesignerStrings.Designer_VariableType_Counter, VariableKind.Counter, null),
            (DataLabels.DateKind(DateTimeContent.Date), VariableKind.DateTime, DateTimeContent.Date),
            (DataLabels.DateKind(DateTimeContent.Time), VariableKind.DateTime, DateTimeContent.Time),
        })
        {
            var entry = new MenuItem { Header = label };
            entry.Click += (_, _) => InsertWithNewSource(kind, variableKind, content);
            create.Items.Add(entry);
        }
        flyout.Items.Add(create);
    }

    /// <summary>
    /// Schnell-Datenquelle „neu“: legt die Variable an (Datum bzw. Uhrzeit mit ihrem Standardformat) und fügt das Objekt
    /// mit ihr als Inhalt ein – ein Schritt im Verlauf.
    /// </summary>
    internal LabelItem? InsertWithNewSource(ItemKind kind, VariableKind variableKind, DateTimeContent? content = null)
    {
        using var step = _session.BeginTransaction(string.Format(CultureInfo.CurrentCulture, CanvasStrings.Canvas_History_Add, KindLabel(kind)));
        var variable = _session.AddVariable(variableKind);
        if (variable is DateTimeVariable date && content is { } dateKind)
        {
            _session.Edit(_ =>
            {
                date.Kind = dateKind;
                date.Format = dateKind == DateTimeContent.Time ? DateTimeFormat.TimeFormats[0] : DateTimeVariable.DefaultFormat;
            });
        }
        return InsertBound(kind, variable.Name);
    }

    /// <summary>Fügt ein Objekt ein, dessen Inhalt die Datenquelle <paramref name="name"/> ist (mitten auf dem Etikett).</summary>
    public LabelItem? InsertBound(ItemKind kind, string name)
    {
        if (Create(kind) is not { } item) return null;
        switch (item)
        {
            case TextItemBase text: text.Content = Template.Placeholder(name); break;
            case BarcodeItem barcode: barcode.Content = Template.Placeholder(name); break;
        }
        var inserted = _session.Insert(item);
        _canvas().Focus();
        return inserted;
    }

    private void OnDragMoved(object? sender, PointerEventArgs e)
    {
        if (_dragKind is null) return;
        var point = e.GetPosition(this);
        if (!_dragging && (Math.Abs(point.X - _dragStart.X) > 6 || Math.Abs(point.Y - _dragStart.Y) > 6)) _dragging = true;
    }

    private void OnDragReleased(object? sender, PointerReleasedEventArgs e)
    {
        var kind = _dragKind;
        bool dragging = _dragging;
        _dragKind = null;
        _dragging = false;
        if (kind is not { } k || !dragging) return;
        var canvas = _canvas();
        var at = e.GetPosition(canvas);
        if (at.X < 0 || at.Y < 0 || at.X > canvas.Bounds.Width || at.Y > canvas.Bounds.Height) return;
        DropAt(k, at);
        e.Handled = true;
    }

    /// <summary>Fügt ein Werkzeug an der Stelle <paramref name="canvasPoint"/> der Fläche ein (Ziehen aus dem Werkzeugkasten).</summary>
    public LabelItem? DropAt(ItemKind kind, Point canvasPoint)
    {
        if (NeedsDialog(kind))
        {
            _insertCentered(kind);
            return null;
        }
        var canvas = _canvas();
        var (x, y) = canvas.ToMm(canvasPoint);
        if (Create(kind) is not { } created) return null;
        var item = _session.InsertAt(created, x, y);
        canvas.Focus();
        return item;
    }
}
