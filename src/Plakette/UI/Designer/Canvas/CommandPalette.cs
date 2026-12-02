// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>Ein Befehl der Befehlspalette: Name (wie im Menü), Tastenkürzel zur Anzeige und die Aktion.</summary>
/// <param name="Name">Name in der Sprache der Oberfläche.</param>
/// <param name="Gesture">Tastenkürzel als Text („Strg+G“), sonst leer.</param>
/// <param name="Run">Ausführen.</param>
internal sealed record PaletteCommand(string Name, string Gesture, Action Run);

/// <summary>
/// Befehlspalette (IC-386, Strg+K): ein Suchfeld über der Arbeitsfläche; Tippen filtert alle Befehle des Designers nach
/// Wortanfängen und Teilen, Pfeiltasten wählen, Eingabe führt aus, Esc schließt.
/// </summary>
internal sealed class CommandPalette
{
    private readonly Popup _popup;
    private readonly TextBox _search;
    private readonly ListBox _list;
    private readonly Func<IReadOnlyList<PaletteCommand>> _commands;
    private List<PaletteCommand> _shown = [];

    /// <summary>Palette über <paramref name="target"/> mit den Befehlen aus <paramref name="commands"/> (bei jedem Öffnen neu gelesen).</summary>
    public CommandPalette(Control target, Func<IReadOnlyList<PaletteCommand>> commands)
    {
        _commands = commands;
        _search = new TextBox { PlaceholderText = CanvasStrings.Canvas_Palette_Placeholder, MinWidth = 380 };
        Avalonia.Automation.AutomationProperties.SetName(_search, CanvasStrings.Canvas_Palette_Name);
        _list = new ListBox { MaxHeight = 320, Margin = new Thickness(0, 6, 0, 0) };
        Avalonia.Automation.AutomationProperties.SetName(_list, CanvasStrings.Canvas_Palette_Name);
        var panel = new StackPanel { Margin = new Thickness(10) };
        panel.Children.Add(_search);
        panel.Children.Add(_list);
        var card = new Border { Child = panel, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        card.SetResource(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        card.SetResource(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        _popup = new Popup
        {
            Child = card, PlacementTarget = target, Placement = PlacementMode.Top, IsLightDismissEnabled = true,
            HorizontalOffset = 0, VerticalOffset = 60,
        };
        if (target is Panel host) host.Children.Add(_popup);
        _search.TextChanged += (_, _) => Filter();
        _search.AddHandler(InputElement.KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _list.DoubleTapped += (_, _) => RunSelected();
    }

    /// <summary>Ist die Palette offen?</summary>
    public bool IsOpen => _popup.IsOpen;

    /// <summary>Das Suchfeld (Tests).</summary>
    public TextBox Search => _search;

    /// <summary>Die angezeigten Befehle (Tests).</summary>
    public IReadOnlyList<PaletteCommand> Shown => _shown;

    /// <summary>Öffnet die Palette mit leerem Suchfeld.</summary>
    public void Open()
    {
        _search.Text = "";
        Filter();
        _popup.IsOpen = true;
        Dispatcher.UIThread.Post(() => _search.Focus());
    }

    /// <summary>Schließt die Palette.</summary>
    public void Close() => _popup.IsOpen = false;

    /// <summary>Befehle, deren Name alle eingegebenen Wörter enthält (ohne Groß-/Kleinschreibung), Wortanfänge zuerst.</summary>
    internal static List<PaletteCommand> Match(IEnumerable<PaletteCommand> commands, string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return commands
            .Where(c => words.All(w => c.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(c => words.Length > 0 && c.Name.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
            .ThenBy(c => c.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    private void Filter()
    {
        _shown = Match(_commands(), _search.Text);
        _list.Items.Clear();
        foreach (var command in _shown)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new TextBlock { Text = command.Name, VerticalAlignment = VerticalAlignment.Center });
            var gesture = new TextBlock { Text = command.Gesture, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            gesture.Classes.Add("caption");
            Grid.SetColumn(gesture, 1);
            row.Children.Add(gesture);
            _list.Items.Add(new ListBoxItem { Content = row });
        }
        if (_shown.Count > 0) _list.SelectedIndex = 0;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when _shown.Count > 0:
                _list.SelectedIndex = Math.Min(_shown.Count - 1, _list.SelectedIndex + 1);
                break;
            case Key.Up when _shown.Count > 0:
                _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                break;
            case Key.Enter:
                RunSelected();
                break;
            case Key.Escape:
                Close();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Führt den gewählten Befehl aus und schließt.</summary>
    public void RunSelected()
    {
        int index = _list.SelectedIndex;
        if (index < 0 || index >= _shown.Count) return;
        var command = _shown[index];
        Close();
        command.Run();
    }
}
