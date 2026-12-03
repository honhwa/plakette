// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Plakette.Core.Resources;

namespace Plakette.UI;

/// <summary>
/// Befehlsleiste in einer Zeile (UX-005): Was nicht mehr hineinpasst, rückt in das Menü „Weitere Befehle“ (…) am Ende –
/// statt dass die Leiste in mehrere Zeilen umbricht und der Arbeitsfläche Höhe nimmt. Knöpfe erscheinen dort mit ihrem
/// zugänglichen Namen bzw. Tooltip, Klappknöpfe öffnen ihr Menü am „…“-Knopf, Trenner werden zu Trennlinien.
/// Angeheftete Befehle (<see cref="PinnedProperty"/>, z. B. „Drucken“) stehen immer rechts am Ende der Leiste und
/// rücken nie ins Menü – auch nicht bei schmalem Fenster, langer Sprache oder großer Skalierung.
/// </summary>
internal sealed class OverflowStrip : Panel
{
    private readonly DropDownButton _more;
    private readonly MenuFlyout _menu = new() { Placement = PlacementMode.BottomEdgeAlignedRight };
    private readonly List<Control> _hidden = [];
    // Die Befehle der letzten Messung, die die Leiste zeigt (Include, ohne überzählige Trenner)
    private List<Control> _shown = [];
    // Befehle, die die Leiste außerhalb anordnet und deshalb aus der Tab-Reihenfolge nimmt (nur die, die vorher Tab-Stopp waren)
    private readonly HashSet<Control> _untabbed = [];

    /// <summary>Befehl, der immer sichtbar rechts am Ende der Leiste steht und nie ins Menü „Weitere Befehle“ rückt.</summary>
    public static readonly AttachedProperty<bool> PinnedProperty =
        AvaloniaProperty.RegisterAttached<OverflowStrip, Control, bool>("Pinned");

    /// <summary>Ob <paramref name="control"/> angeheftet ist.</summary>
    public static bool GetPinned(Control control) => control.GetValue(PinnedProperty);

    /// <summary>Heftet <paramref name="control"/> rechts an (oder löst es).</summary>
    public static void SetPinned(Control control, bool value) => control.SetValue(PinnedProperty, value);

    // Abstand zwischen den übrigen Befehlen und den angehefteten
    private const double PinnedGap = 4;

    // Die angehefteten Befehle der letzten Messung
    private List<Control> _pinned = [];

    static OverflowStrip() => AffectsParentMeasure<OverflowStrip>(PinnedProperty);

    /// <summary>Leere Leiste mit dem Knopf „Weitere Befehle“.</summary>
    public OverflowStrip()
    {
        ClipToBounds = true;
        _more = new DropDownButton
        {
            Content = new TextBlock { Text = "", Classes = { "icon" }, FontSize = 14 },
            Flyout = _menu,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _more.Classes.Add("tool");
        ToolTip.SetTip(_more, Strings.App_Command_More);
        AutomationProperties.SetName(_more, Strings.App_Command_More);
        _menu.Opening += (_, _) => FillMenu();
        Children.Add(_more);
    }

    /// <summary>
    /// Welche Befehle die Leiste überhaupt zeigt (einfache Ansicht); null = alle sichtbaren. Ausgelassene stehen auch
    /// nicht unter „Weitere Befehle“; Trenner ohne Befehl dazwischen fallen weg. Nach dem Ändern <see cref="Layoutable.InvalidateMeasure"/>.
    /// </summary>
    internal Func<Control, bool>? Include { get; set; }

    /// <summary>
    /// Die Befehle, die die Leiste von links her zeigt (sichtbar, nicht ausgelassen, nicht angeheftet), ohne doppelte
    /// Trenner und ohne Trenner am Rand.
    /// </summary>
    private List<Control> Shown()
    {
        var shown = new List<Control>();
        foreach (var child in Children)
        {
            if (ReferenceEquals(child, _more) || !child.IsVisible || GetPinned(child)) continue;
            if (Include is { } include && !include(child)) continue;
            if (child is Border && (shown.Count == 0 || shown[^1] is Border)) continue;
            shown.Add(child);
        }
        if (shown.Count > 0 && shown[^1] is Border) shown.RemoveAt(shown.Count - 1);
        return shown;
    }

    /// <summary>Die angehefteten Befehle, die die Leiste zeigt (sichtbar und nicht ausgelassen).</summary>
    private List<Control> Pinned() =>
        Children.Where(c => !ReferenceEquals(c, _more) && c.IsVisible && GetPinned(c) && (Include is not { } include || include(c))).ToList();

    /// <summary>Der Knopf „Weitere Befehle“ (Tests).</summary>
    internal DropDownButton MoreButton => _more;

    /// <summary>Die Befehle, die gerade im Menü „Weitere Befehle“ stehen (Tests).</summary>
    internal IReadOnlyList<Control> Hidden => _hidden;

    /// <summary>Die angehefteten Befehle, die die Leiste gerade rechts zeigt (Tests).</summary>
    internal IReadOnlyList<Control> PinnedShown => _pinned;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double total = 0, height = 0, pinned = 0;
        foreach (var child in Children) child.Measure(Size.Infinity);
        _shown = Shown();
        _pinned = Pinned();
        foreach (var child in _shown)
        {
            total += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        foreach (var child in _pinned)
        {
            pinned += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        // Lücke vor den angehefteten Befehlen nur, wenn links überhaupt etwas steht
        if (_pinned.Count > 0 && _shown.Count > 0) pinned += PinnedGap;
        height = Math.Max(height, _more.DesiredSize.Height);
        _hidden.Clear();
        if (double.IsFinite(availableSize.Width) && total + pinned > availableSize.Width)
        {
            // Die angehefteten Befehle bekommen ihren Platz zuerst, dann „…“, dann die übrigen von links
            double limit = availableSize.Width - pinned - _more.DesiredSize.Width, x = 0;
            bool full = false;
            foreach (var child in _shown)
            {
                if (!full && x + child.DesiredSize.Width <= limit) x += child.DesiredSize.Width;
                else
                {
                    full = true;
                    _hidden.Add(child);
                }
            }
            // Ein Trenner am Ende der sichtbaren Befehle wäre ohne Nachbarn
            var visible = _shown.Where(c => !_hidden.Contains(c)).ToList();
            if (visible.Count > 0 && visible[^1] is Border) _hidden.Insert(0, visible[^1]);
            return new Size(availableSize.Width, height);
        }
        return new Size(total + pinned, height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (var child in Children)
        {
            if (ReferenceEquals(child, _more) || _pinned.Contains(child)) continue;
            var size = child.DesiredSize;
            if (_hidden.Contains(child) || !_shown.Contains(child))
            {
                // Außerhalb der Leiste (abgeschnitten): nicht zu sehen, nicht anklickbar und nicht per Tab erreichbar
                // (sonst lösten Tab und Enter unsichtbare Befehle aus); unter „Weitere Befehle“ bleiben sie erreichbar
                child.Arrange(new Rect(-100_000, 0, size.Width, size.Height));
                SetTabStop(child, false);
                continue;
            }
            SetTabStop(child, true);
            child.Arrange(new Rect(x, (finalSize.Height - size.Height) / 2, size.Width, size.Height));
            x += size.Width;
        }
        var more = _more.DesiredSize;
        _more.Arrange(_hidden.Count > 0 ? new Rect(x, (finalSize.Height - more.Height) / 2, more.Width, more.Height) : new Rect(-100_000, 0, more.Width, more.Height));
        SetTabStop(_more, _hidden.Count > 0);
        // Angeheftete Befehle rechtsbündig am Ende der Leiste
        double right = finalSize.Width - _pinned.Sum(c => c.DesiredSize.Width);
        foreach (var child in _pinned)
        {
            var size = child.DesiredSize;
            SetTabStop(child, true);
            child.Arrange(new Rect(right, (finalSize.Height - size.Height) / 2, size.Width, size.Height));
            right += size.Width;
        }
        return finalSize;
    }

    /// <summary>Nimmt einen Befehl aus der Tab-Reihenfolge bzw. gibt ihm seinen Tab-Stopp zurück.</summary>
    private void SetTabStop(Control child, bool reachable)
    {
        if (!reachable)
        {
            if (!_untabbed.Contains(child) && KeyboardNavigation.GetIsTabStop(child))
            {
                KeyboardNavigation.SetIsTabStop(child, false);
                _untabbed.Add(child);
            }
        }
        else if (_untabbed.Remove(child)) KeyboardNavigation.SetIsTabStop(child, true);
    }

    private void FillMenu()
    {
        _menu.Items.Clear();
        foreach (var child in _hidden)
        {
            if (child is Border)
            {
                if (_menu.Items.Count > 0 && _menu.Items[^1] is not Separator) _menu.Items.Add(new Separator());
                continue;
            }
            if (Entry(child) is { } entry) _menu.Items.Add(entry);
        }
        if (_menu.Items.Count > 0 && _menu.Items[^1] is Separator) _menu.Items.RemoveAt(_menu.Items.Count - 1);
    }

    /// <summary>Ein Eintrag für einen ausgeblendeten Befehl; null, wenn er keinen Namen hat.</summary>
    private MenuItem? Entry(Control child)
    {
        string? header = AutomationProperties.GetName(child) is { Length: > 0 } name ? name : ToolTip.GetTip(child) as string;
        if (string.IsNullOrWhiteSpace(header)) return null;
        var item = new MenuItem { Header = header, IsEnabled = child.IsEnabled };
        switch (child)
        {
            case DropDownButton { Flyout: { } flyout }:
                // Das Menü des Klappknopfs (auch eines, das sich beim Öffnen füllt) erscheint am „…“-Knopf
                item.Click += (_, _) => flyout.ShowAt(_more);
                break;
            case ToggleButton toggle:
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = toggle.IsChecked == true;
                item.Click += (_, _) =>
                {
                    toggle.IsChecked = toggle.IsChecked != true;
                    toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                };
                break;
            case Button { Flyout: { } attached }:
                item.Click += (_, _) => attached.ShowAt(_more);
                break;
            case Button button:
                item.Click += (_, _) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                break;
            default:
                return null;
        }
        return item;
    }
}
