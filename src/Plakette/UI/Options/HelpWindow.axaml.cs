// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Resources;

namespace Plakette.UI.Options;

/// <summary>
/// Die Hilfe als eigenes Fenster (Kapitel 14 UI-187, UI-179 … UI-186): Themen links mit Suche, Text rechts, unten die
/// Links (Anleitungen, Schulung, Wissensdatenbank, Support, Startseite – nur, wenn es eine Adresse gibt) und der Ordner
/// mit den Beispielen. Alles ohne Netz lesbar.
/// </summary>
public partial class HelpWindow : Window
{
    private static readonly string[] LinkKeys = ["UserGuide", "Training", "KnowledgeBase", "Support", "HomePage"];
    private readonly AppState _state = null!;
    private bool _filling;

    /// <summary>Für den XAML-Vorschauer.</summary>
    public HelpWindow() => InitializeComponent();

    internal HelpWindow(AppState state, string topic)
    {
        InitializeComponent();
        _state = state;
        foreach (var key in LinkKeys)
        {
            if (Help.Link(state.Settings, key) is null) continue;
            var button = new Button
            {
                Content = ButtonContent("", OptionsStrings.ResourceManager.GetString("Options_Help_Link_" + key, OptionsStrings.Culture) ?? key),
                Tag = key,
            };
            ToolTip.SetTip(button, Help.Link(state.Settings, key)!.AbsoluteUri);
            button.Click += (_, _) => Help.OpenLink(_state, key);
            LinkPanel.Children.Add(button);
        }
        TopicList.ItemsSource = Help.TopicsFor(state.Settings);
        ShowTopic(topic);
        KeyDown += (_, e) =>
        {
            // Strg+F (macOS ⌘F): ins Suchfeld der Hilfe, wie auf den Seiten mit Suchfeld
            if (Shortcuts.IsFind(e))
            {
                e.Handled = true;
                SearchBox.Focus();
                SearchBox.SelectAll();
                return;
            }
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    /// <summary>Das angezeigte Thema (Tests).</summary>
    internal string CurrentTopic { get; private set; } = "";

    /// <summary>Zeigt das Thema <paramref name="id"/> (unbekannt: Erste Schritte) und wählt es in der Liste.</summary>
    internal void ShowTopic(string? id)
    {
        var topic = Help.Find(id, Help.TopicsFor(_state.Settings));
        CurrentTopic = topic.Id;
        TopicTitle.Text = topic.Title;
        TopicBody.Children.Clear();
        foreach (var block in Blocks(topic.Body)) TopicBody.Children.Add(block);
        TextScroller.Offset = default;
        _filling = true;
        try { TopicList.SelectedItem = (TopicList.ItemsSource as IEnumerable<HelpTopic>)?.FirstOrDefault(t => t.Id == topic.Id); }
        finally { _filling = false; }
    }

    /// <summary>Absätze („\n\n“), Aufzählungen („• “) und Zwischentitel („## “) als Textblöcke.</summary>
    internal static IEnumerable<Control> Blocks(string body)
    {
        foreach (var paragraph in body.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (paragraph.StartsWith("## ", StringComparison.Ordinal))
            {
                var heading = new TextBlock { Text = paragraph[3..], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
                heading.Classes.Add("bodyStrong");
                yield return heading;
                continue;
            }
            var lines = paragraph.Split('\n', StringSplitOptions.TrimEntries);
            if (lines.All(l => l.StartsWith("• ", StringComparison.Ordinal)))
            {
                var list = new StackPanel { Spacing = 4 };
                foreach (var line in lines)
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("18,*") };
                    var bullet = new TextBlock { Text = "•", HorizontalAlignment = HorizontalAlignment.Center };
                    bullet.Classes.Add("body");
                    var text = new TextBlock { Text = line[2..], TextWrapping = TextWrapping.Wrap };
                    text.Classes.Add("body");
                    Grid.SetColumn(text, 1);
                    row.Children.Add(bullet);
                    row.Children.Add(text);
                    list.Children.Add(row);
                }
                yield return list;
                continue;
            }
            var block = new TextBlock { Text = string.Join("\n", lines), TextWrapping = TextWrapping.Wrap };
            block.Classes.Add("body");
            yield return block;
        }
    }

    private static StackPanel ButtonContent(string glyph, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Text = glyph };
        icon.Classes.Add("glyph");
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private void TopicList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_filling || TopicList.SelectedItem is not HelpTopic topic || topic.Id == CurrentTopic) return;
        ShowTopic(topic.Id);
    }

    private void Search_TextChanged(object? sender, TextChangedEventArgs e)
    {
        var matches = Help.Search(SearchBox.Text, Help.TopicsFor(_state.Settings));
        TopicList.ItemsSource = matches;
        NoMatchText.IsVisible = matches.Count == 0;
        if (matches.Count > 0 && matches.All(t => t.Id != CurrentTopic)) ShowTopic(matches[0].Id);
        else if (matches.Count > 0) ShowTopic(CurrentTopic);
    }

    private void Samples_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Services.Shell.ShowInExplorer(Samples.Folder()) is { } error) _state.Report(NoticeKind.Warning, error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _state.Report(NoticeKind.Warning, ex.Message);
        }
    }

    // ================= Öffnen =================

    private static HelpWindow? _open;

    /// <summary>Das offene Hilfefenster, sonst null (Tests).</summary>
    internal static HelpWindow? Current => _open;

    /// <summary>Öffnet die Hilfe beim Thema <paramref name="topic"/> (ein schon offenes Fenster springt dorthin).</summary>
    internal static HelpWindow Show(Window owner, AppState state, string topic)
    {
        if (_open is { } open)
        {
            open.ShowTopic(topic);
            open.Activate();
            return open;
        }
        var window = new HelpWindow(state, topic);
        _open = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_open, window)) _open = null; };
        window.Show(owner);
        return window;
    }
}
