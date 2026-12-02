// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Options;

/// <summary>Antwort der Abfrage der Ansicht.</summary>
/// <param name="Mode">Die gewählte Ansicht; null = geschlossen (X, Esc) – die geltende bleibt.</param>
/// <param name="DontShowAgain">„Nicht mehr anzeigen“ angehakt.</param>
internal sealed record ViewModeAnswer(ViewMode? Mode, bool DontShowAgain);

/// <summary>
/// Beim normalen Start der Desktop-App: „Wie möchten Sie Plakette nutzen?“ – einfach oder vollständig. Kommt bei jedem
/// Start, bis „Nicht mehr anzeigen“ angehakt wurde; beim ersten Start ist sie zugleich die Begrüßung (die Karte auf der
/// Seite Start erscheint dann nicht noch einmal). Nie bei Befehlszeile, MCP, Screenshots, Demo, „nur das Formular“,
/// Formular-/Druckstationsstart, Nur-lesen-Station, „nur drucken“, einem zweiten Fenster oder per Richtlinie
/// festgelegter Ansicht.
/// </summary>
internal static class ViewModePrompt
{
    /// <summary>Soll der Start nach der Ansicht fragen?</summary>
    public static bool ShouldAsk(StartOptions options, AppState state)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(state);
        if (options.Mode != AppMode.Normal || state.IsDemo) return false;
        if (options.FormOnly is not null || options.RunForm is not null || options.PrintStation || options.NewSolution) return false;
        if (options.ReadOnly || options.NewWindow) return false;
        if (state.OperatorMode == Core.Library.OperatorMode.PrintOnly) return false;
        if (state.IsLocked(nameof(PlaketteSettings.ViewMode))) return false;
        return !state.Settings.HideViewModePrompt;
    }

    /// <summary>
    /// Übernimmt die Antwort: die gewählte Ansicht (geschlossen: die bisherige), „Nicht mehr anzeigen“ und – weil die
    /// Abfrage die Begrüßung ersetzt – „erster Start erledigt“.
    /// </summary>
    public static void Apply(AppState state, ViewModeAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(answer);
        bool locked = state.IsLocked(nameof(PlaketteSettings.ViewMode));
        state.UpdateSettings(s => s with
        {
            ViewMode = answer.Mode is { } mode && !locked ? mode : s.ViewMode,
            HideViewModePrompt = s.HideViewModePrompt || answer.DontShowAgain,
            FirstRunDone = true,
        });
    }

    /// <summary>Zeigt die Abfrage über <paramref name="owner"/> und übernimmt die Antwort.</summary>
    public static async Task AskAsync(Window owner, AppState state)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var dialog = new ViewModeDialog(state.Settings.ViewMode, firstRun: !state.Settings.FirstRunDone);
        await (ShowDialog ?? (d => d.ShowDialog(owner)))(dialog);
        Apply(state, dialog.Answer);
    }

    /// <summary>Den Dialog zeigen (Tests: ohne Fenster beantworten); Standard: modal über dem Hauptfenster.</summary>
    internal static Func<ViewModeDialog, Task>? ShowDialog { get; set; }
}

/// <summary>
/// Der Dialog der Abfrage: zwei große Karten (Symbol, Titel, Beschreibung), die geltende Ansicht vorgewählt, darunter
/// „Nicht mehr anzeigen“, der Hinweis auf den Schalter unten links und „Weiter“. Ein Klick auf eine Karte wählt sie,
/// Doppelklick oder „Weiter“ bestätigt; X und Esc behalten die geltende Ansicht.
/// </summary>
internal sealed class ViewModeDialog : Window
{
    private readonly Dictionary<ViewMode, (Button Card, Border Frame, Control Mark)> _cards = [];

    /// <summary>Baut den Dialog; <paramref name="current"/> ist vorgewählt, <paramref name="firstRun"/> zeigt die Begrüßung.</summary>
    public ViewModeDialog(ViewMode current, bool firstRun)
    {
        Title = OptionsStrings.Options_View_DialogTitle;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        CanMinimize = false;
        CanMaximize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        this.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        this.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");
        Selected = current;
        Answer = new ViewModeAnswer(null, false);

        var root = new StackPanel { Margin = new Thickness(28, 22, 28, 22) };
        if (firstRun)
        {
            var welcome = new TextBlock { Text = OptionsStrings.Options_Start_Welcome, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            welcome.Classes.Add("caption");
            welcome.FontSize = 13;
            root.Children.Add(welcome);
        }
        var question = new TextBlock { Text = OptionsStrings.Options_View_Question, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) };
        question.Classes.Add("subtitle");
        root.Children.Add(question);

        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        var simple = Card(ViewMode.Simple, OptionsStrings.Options_View_SimpleTitle, OptionsStrings.Options_View_SimpleText);
        var full = Card(ViewMode.Full, OptionsStrings.Options_View_FullTitle, OptionsStrings.Options_View_FullText);
        Grid.SetColumn(full, 2);
        cards.Children.Add(simple);
        cards.Children.Add(full);
        root.Children.Add(cards);

        DontShowBox = new CheckBox { Content = OptionsStrings.Options_View_DontShowAgain, Margin = new Thickness(0, 16, 0, 0) };
        root.Children.Add(DontShowBox);
        var hint = new TextBlock { Text = OptionsStrings.Options_View_Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 0) };
        hint.Classes.Add("caption");
        root.Children.Add(hint);
        if (firstRun)
        {
            var help = new TextBlock { Text = OptionsStrings.Options_View_FirstRunHint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0) };
            help.Classes.Add("caption");
            root.Children.Add(help);
        }

        ContinueButton = new Button { Content = OptionsStrings.Options_View_Continue, MinWidth = 110, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0) };
        ContinueButton.Classes.Add("accent");
        ContinueButton.Click += (_, _) => Confirm();
        root.Children.Add(ContinueButton);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        Opened += (_, _) => _cards[Selected].Card.Focus();
        Closing += (_, _) =>
        {
            // X und Esc: die geltende Ansicht bleibt; „Nicht mehr anzeigen“ gilt trotzdem
            if (Answer.Mode is null) Answer = new ViewModeAnswer(null, DontShowBox.IsChecked == true);
        };
        Show(Selected);
    }

    /// <summary>Die vorgewählte bzw. zuletzt angeklickte Ansicht.</summary>
    internal ViewMode Selected { get; private set; }

    /// <summary>Die Antwort (vor dem Schließen: keine Wahl).</summary>
    internal ViewModeAnswer Answer { get; private set; }

    /// <summary>„Nicht mehr anzeigen“.</summary>
    internal CheckBox DontShowBox { get; }

    /// <summary>„Weiter“.</summary>
    internal Button ContinueButton { get; }

    /// <summary>Die Karte einer Ansicht (Tests).</summary>
    internal Button CardFor(ViewMode mode) => _cards[mode].Card;

    /// <summary>Wählt eine Ansicht (wie ein Klick auf ihre Karte).</summary>
    internal void Select(ViewMode mode)
    {
        Selected = mode;
        Show(mode);
    }

    /// <summary>Bestätigt die gewählte Ansicht und schließt.</summary>
    internal void Confirm()
    {
        Answer = new ViewModeAnswer(Selected, DontShowBox.IsChecked == true);
        Close();
    }

    private Button Card(ViewMode mode, string title, string text)
    {
        var icon = SimpleView.Icon(mode, 32);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(0, 0, 0, 12);
        var mark = new TextBlock { Text = "", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        mark.Classes.Add("icon");
        mark.SetResource(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        ToolTip.SetTip(mark, OptionsStrings.Options_View_Selected);
        var heading = new TextBlock { Text = title, FontSize = 16, TextWrapping = TextWrapping.Wrap };
        heading.Classes.Add("bodyStrong");
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        body.Classes.Add("caption");
        body.FontSize = 13;
        var stack = new StackPanel();
        stack.Children.Add(icon);
        stack.Children.Add(heading);
        stack.Children.Add(body);
        var layout = new Grid();
        layout.Children.Add(stack);
        layout.Children.Add(mark);
        // Eigener Rahmen für die Hervorhebung: der Rahmen des Knopfs gehört seinen Zuständen (Zeiger darüber, gedrückt)
        var frame = new Border { Child = layout, Padding = new Thickness(16, 16, 16, 18), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(7),
            MinHeight = 150 };
        var card = new Button { Content = frame, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        card.Classes.Add("card");
        AutomationProperties.SetName(card, title + ": " + text);
        card.Click += (_, _) => Select(mode);
        card.DoubleTapped += (_, _) =>
        {
            Select(mode);
            Confirm();
        };
        _cards[mode] = (card, frame, mark);
        return card;
    }

    /// <summary>Hebt die gewählte Karte hervor (Akzentrahmen und Häkchen).</summary>
    private void Show(ViewMode selected)
    {
        foreach (var (mode, (card, frame, mark)) in _cards)
        {
            bool on = mode == selected;
            if (on) frame.SetResource(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
            else
            {
                frame.ClearValue(Border.BorderBrushProperty);
                frame.BorderBrush = Brushes.Transparent;
            }
            mark.IsVisible = on;
            card.Tag = on ? "selected" : null;
        }
    }
}
