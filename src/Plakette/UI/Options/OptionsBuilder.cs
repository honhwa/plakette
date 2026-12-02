// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Options;

/// <summary>
/// Baut die Karten der Seite Einstellungen im Stil der übrigen (<see cref="SettingCard"/>: Symbol, Titel, Beschreibung,
/// Steuerelement rechts, sofort wirksam). Jedes Steuerelement kennt den Namen seiner Einstellung: Legt eine Richtlinie
/// sie fest, ist es gesperrt und zeigt „Von Ihrer Organisation festgelegt“.
/// </summary>
internal sealed class OptionsBuilder(AppState state, Panel target)
{
    private readonly List<Action<PlaketteSettings>> _loaders = [];
    private bool _loading;

    /// <summary>Die Abschnitte (Kennung → Überschrift) für die Sprungmarken oben auf der Seite.</summary>
    public List<(string Id, string Title, TextBlock Header)> Sections { get; } = [];

    /// <summary>Wird gerade geladen (Änderungen der Steuerelemente sind dann keine Eingaben)?</summary>
    public bool Loading => _loading;

    /// <summary>Alle Steuerelemente auf die Werte von <paramref name="settings"/>.</summary>
    public void Load(PlaketteSettings settings)
    {
        _loading = true;
        try
        {
            foreach (var load in _loaders) load(settings);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Eine Überschrift eines Abschnitts (mit Hilfethema für F1).</summary>
    public TextBlock Section(string id, string title, string helpTopic = "settings")
    {
        var header = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        header.Classes.Add("section");
        // Schnellhilfe neben der Überschrift (Kapitel 14 UI-306): öffnet das Hilfethema des Abschnitts
        var help = new Button { Padding = new Thickness(6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, Tag = helpTopic };
        help.Classes.Add("ghost");
        var icon = new TextBlock { Text = "", FontSize = 13 };
        icon.Classes.Add("icon");
        help.Content = icon;
        ToolTip.SetTip(help, OptionsStrings.Options_Help_OpenTip);
        Avalonia.Automation.AutomationProperties.SetName(help, OptionsStrings.Options_Help_OpenTip);
        help.Click += (_, _) =>
        {
            if (TopLevel.GetTopLevel(help) is Window window) HelpWindow.Show(window, state, helpTopic);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(header);
        row.Children.Add(help);
        Help.SetTopic(row, helpTopic);
        target.Children.Add(row);
        Sections.Add((id, title, header));
        return header;
    }

    /// <summary>Ein Hinweistext unter einer Überschrift.</summary>
    public TextBlock Note(string text)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 8) };
        note.Classes.Add("caption");
        note.FontSize = 13;
        target.Children.Add(note);
        return note;
    }

    /// <summary>Eine Karte; <paramref name="lockProperty"/> sperrt das Steuerelement, wenn eine Richtlinie die Einstellung festlegt.</summary>
    public SettingCard Card(string glyph, string header, string? description, Control content, params string[] lockProperty)
    {
        var card = new SettingCard { Glyph = glyph, Header = header, Description = description };
        var locked = lockProperty.Where(state.IsLocked).ToArray();
        if (locked.Length > 0)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var icon = new TextBlock { Text = "", VerticalAlignment = VerticalAlignment.Center };
            icon.Classes.Add("icon");
            var caption = new TextBlock { Text = OptionsStrings.Options_Policy_Locked, VerticalAlignment = VerticalAlignment.Center };
            caption.Classes.Add("caption");
            content.IsEnabled = false;
            ToolTip.SetTip(card, OptionsStrings.Options_Policy_LockedTip);
            panel.Children.Add(icon);
            panel.Children.Add(caption);
            panel.Children.Add(content);
            card.Content = panel;
        }
        else card.Content = content;
        Avalonia.Automation.AutomationProperties.SetName(content, header);
        // UX-018: Zahlenfelder in einer Zeile mit Einheit haben selbst den Namen der Einstellung (sonst „Bearbeiten“)
        if (content is Panel panelContent)
            foreach (var number in panelContent.Children.OfType<NumericUpDown>())
                if (string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(number))) Avalonia.Automation.AutomationProperties.SetName(number, header);
        target.Children.Add(card);
        return card;
    }

    /// <summary>Eine Karte mit mehreren Feldern unter dem Titel (statt eines Steuerelements rechts).</summary>
    public Border Group(string glyph, string header, string? description, Control content, params string[] lockProperty)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        var icon = new TextBlock { Text = glyph, FontSize = 18, Margin = new Thickness(2, 0, 18, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.Classes.Add("icon");
        var titles = new StackPanel();
        var title = new TextBlock { Text = header };
        title.Classes.Add("body");
        titles.Children.Add(title);
        if (!string.IsNullOrEmpty(description))
        {
            var desc = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            desc.Classes.Add("caption");
            titles.Children.Add(desc);
        }
        if (lockProperty.Any(state.IsLocked))
        {
            content.IsEnabled = false;
            var locked = new TextBlock { Text = OptionsStrings.Options_Policy_Locked, Margin = new Thickness(0, 2, 0, 0) };
            locked.Classes.Add("caption");
            titles.Children.Add(locked);
        }
        Grid.SetColumn(titles, 1);
        content.Margin = new Thickness(0, 10, 0, 0);
        content.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(content, 1);
        Grid.SetRow(content, 1);
        grid.Children.Add(icon);
        grid.Children.Add(titles);
        grid.Children.Add(content);
        var border = new Border { Child = grid, Padding = new Thickness(16, 12), Margin = new Thickness(0, 0, 0, 4) };
        border.Classes.Add("card");
        target.Children.Add(border);
        return border;
    }

    /// <summary>Ein Schalter (an/aus).</summary>
    public CheckBox Toggle(string property, Func<PlaketteSettings, bool> get, Func<PlaketteSettings, bool, PlaketteSettings> set)
    {
        var toggle = new CheckBox();
        toggle.Classes.Add("toggle");
        toggle.Tag = property;
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (_loading) return;
            state.UpdateSettings(s => set(s, toggle.IsChecked == true));
        };
        _loaders.Add(s => toggle.IsChecked = get(s));
        return toggle;
    }

    /// <summary>Eine Auswahl aus festen Werten.</summary>
    public ComboBox Choice<T>(string property, IReadOnlyList<(T Value, string Label)> items, Func<PlaketteSettings, T> get,
        Func<PlaketteSettings, T, PlaketteSettings> set, double width = 220)
    {
        var box = new ComboBox { Width = width, Tag = property };
        foreach (var (value, label) in items) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem { Tag: T value }) return;
            state.UpdateSettings(s => set(s, value));
        };
        _loaders.Add(s =>
        {
            var current = get(s);
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, current));
        });
        return box;
    }

    /// <summary>Eine Zahl in festen Grenzen; <paramref name="unit"/> rechts daneben (z. B. „mm“).</summary>
    public Control Number(string property, double min, double max, double step, string format, string? unit,
        Func<PlaketteSettings, double> get, Func<PlaketteSettings, double, PlaketteSettings> set, double width = 140)
    {
        var box = new NumericUpDown
        {
            Width = width,
            Minimum = (decimal)min,
            Maximum = (decimal)max,
            Increment = (decimal)step,
            FormatString = format,
            ParsingNumberStyle = NumberStyles.Float,
            Tag = property,
        };
        box.ValueChanged += (_, e) =>
        {
            if (_loading || e.NewValue is not { } value) return;
            state.UpdateSettings(s => set(s, (double)value));
        };
        _loaders.Add(s => box.Value = (decimal)Math.Clamp(get(s), min, max));
        if (unit is null) return box;
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(box);
        var caption = new TextBlock { Text = unit, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        caption.Classes.Add("caption");
        caption.FontSize = 13;
        panel.Children.Add(caption);
        return panel;
    }

    /// <summary>Ein Text, übernommen mit der Eingabetaste oder beim Verlassen des Feldes (Esc stellt ihn wieder her).</summary>
    public TextBox Text(string property, Func<PlaketteSettings, string> get, Func<PlaketteSettings, string, PlaketteSettings> set,
        string? watermark = null, double width = 220)
    {
        var box = new TextBox { Width = width, PlaceholderText = watermark, Tag = property };
        void Commit()
        {
            if (_loading) return;
            state.UpdateSettings(s => set(s, box.Text ?? ""));
            box.Text = get(state.Settings);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = get(state.Settings); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Commit();
        _loaders.Add(s => { if (!box.IsFocused) box.Text = get(s); });
        return box;
    }

    /// <summary>Ein Knopf mit Symbol und Text.</summary>
    public static Button Button(string glyph, string text, Action click)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Text = glyph };
        icon.Classes.Add("glyph");
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = panel };
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Mehrere Steuerelemente nebeneinander (umbrechend), je mit Beschriftung darüber.</summary>
    public static WrapPanel Row(params (string Label, Control Control)[] fields)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 12, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (label, control) in fields)
        {
            var cell = new StackPanel();
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) };
            caption.Classes.Add("caption");
            cell.Children.Add(caption);
            cell.Children.Add(control);
            Avalonia.Automation.AutomationProperties.SetName(control, label);
            row.Children.Add(cell);
        }
        return row;
    }

    /// <summary>Lädt zusätzlich etwas, das kein einzelnes Steuerelement ist (z. B. eine Liste).</summary>
    public void OnLoad(Action<PlaketteSettings> load) => _loaders.Add(load);
}
