// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Plakette.Core.Library;
using Plakette.Core.Resources;

namespace Plakette.UI.Library;

/// <summary>
/// Fenster der Bibliothek (B14): Kommentar beim Einchecken (UI-936), Kennwort setzen und entsperren (UI-862 … UI-867),
/// Verlauf mit kopierbarem Text (UI-927), Vergleich zweier Fassungen (Bild und Eigenschaften), Entwickler-Konsole
/// (UI-933). Aufgebaut wie die übrigen Rückfragen (<see cref="Dialogs"/>).
/// </summary>
internal static class LibraryDialogs
{
    /// <summary>Ein Fenster im Stil der Rückfragen.</summary>
    internal static Window NewWindow(string title, double width, double? height = null)
    {
        var window = new Window
        {
            Title = title,
            Width = width,
            CanMinimize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        if (height is { } h) { window.Height = h; window.CanResize = true; }
        else { window.SizeToContent = SizeToContent.Height; window.CanResize = false; window.CanMaximize = false; }
        window.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        window.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) window.Close();
        };
        return window;
    }

    /// <summary>Zeigt <paramref name="window"/> modal über dem Fenster von <paramref name="owner"/> (ohne sichtbares Fenster: frei) und wartet.</summary>
    internal static async Task ShowAsync(Visual owner, Window window)
    {
        if (TopLevel.GetTopLevel(owner) is Window parent && parent.IsVisible)
        {
            await window.ShowDialog(parent);
            return;
        }
        var done = new TaskCompletionSource();
        window.Closed += (_, _) => done.TrySetResult();
        window.Show();
        await done.Task;
    }

    /// <summary>Knopfzeile rechts.</summary>
    internal static StackPanel ButtonRow(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }

    internal static Button Button(string text, bool accent = false)
    {
        var button = new Button { Content = text, MinWidth = 96 };
        if (accent) button.Classes.Add("accent");
        return button;
    }

    internal static TextBlock Caption(string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        block.Classes.Add("caption");
        return block;
    }

    /// <summary>
    /// Fragt einen Text (Kommentar beim Einchecken, Freigeben, Zurückrollen); null = abgebrochen. Hinweis
    /// <paramref name="info"/> steht darüber (z. B. Name und Zeit der Freigabe).
    /// </summary>
    public static async Task<string?> AskTextAsync(Visual owner, string title, string label, string? info = null, string initial = "", string? okText = null)
    {
        var window = NewWindow(title, 480);
        var box = new TextBox { Text = initial, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 72, MaxLength = 2000 };
        Avalonia.Automation.AutomationProperties.SetName(box, label);
        string? result = null;
        var ok = Button(okText ?? LibraryStrings.Library_Ui_Ok, accent: true);
        ok.IsDefault = true;
        var cancel = Button(LibraryStrings.Library_Ui_Cancel);
        cancel.IsCancel = true;
        ok.Click += (_, _) => { result = box.Text ?? ""; window.Close(); };
        cancel.Click += (_, _) => window.Close();
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        if (info is not null) root.Children.Add(new TextBlock { Text = info, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(Caption(label));
        root.Children.Add(box);
        root.Children.Add(ButtonRow(ok, cancel));
        window.Content = root;
        window.Opened += (_, _) => box.Focus();
        await ShowAsync(owner, window);
        return result;
    }

    /// <summary>
    /// „Kennwort festlegen, um das Etikett vor Bearbeitung zu schützen“ (UI-862 … UI-865): Kennwort, Bestätigung, „Kennwort
    /// anzeigen“. null = abgebrochen.
    /// </summary>
    public static async Task<string?> AskNewPasswordAsync(Visual owner)
    {
        var window = NewWindow(LibraryStrings.Library_Protect_Title, 440);
        var password = new TextBox { PasswordChar = '•', MaxLength = 200, Tag = "password" };
        var confirm = new TextBox { PasswordChar = '•', MaxLength = 200, Tag = "confirm" };
        Avalonia.Automation.AutomationProperties.SetName(password, LibraryStrings.Library_Protect_Password);
        Avalonia.Automation.AutomationProperties.SetName(confirm, LibraryStrings.Library_Protect_Confirm);
        var show = new CheckBox { Content = LibraryStrings.Library_Protect_Show, Margin = new Thickness(0, 8, 0, 0) };
        show.IsCheckedChanged += (_, _) =>
        {
            char c = show.IsChecked == true ? '\0' : '•';
            password.PasswordChar = c;
            confirm.PasswordChar = c;
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 8, 0, 0), Tag = "error" };
        error.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        string? result = null;
        var ok = Button(LibraryStrings.Library_Protect_SetButton, accent: true);
        ok.IsDefault = true;
        var cancel = Button(LibraryStrings.Library_Ui_Cancel);
        cancel.IsCancel = true;
        ok.Click += (_, _) =>
        {
            var text = password.Text ?? "";
            string? problem = text.Length < DocumentProtector.MinLength ? LibraryStrings.Library_Protect_Empty
                : text != (confirm.Text ?? "") ? LibraryStrings.Library_Protect_Mismatch : null;
            if (problem is not null)
            {
                error.Text = problem;
                error.IsVisible = true;
                return;
            }
            result = text;
            window.Close();
        };
        cancel.Click += (_, _) => window.Close();
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(new TextBlock { Text = LibraryStrings.Library_Protect_Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(Caption(LibraryStrings.Library_Protect_Password));
        root.Children.Add(password);
        root.Children.Add(Caption(LibraryStrings.Library_Protect_Confirm));
        root.Children.Add(confirm);
        root.Children.Add(show);
        root.Children.Add(error);
        root.Children.Add(ButtonRow(ok, cancel));
        window.Content = root;
        window.Opened += (_, _) => password.Focus();
        await ShowAsync(owner, window);
        return result;
    }

    /// <summary>„Entsperren“ (UI-866/867): Kennwort eingeben; falsch → „Falsches Kennwort.“ im Fenster. true = entsperrt.</summary>
    public static async Task<bool> UnlockAsync(Visual owner, AppState state)
    {
        var window = NewWindow(LibraryStrings.Library_Unlock_Title, 420);
        var password = new TextBox { PasswordChar = '•', MaxLength = 200, Tag = "password" };
        Avalonia.Automation.AutomationProperties.SetName(password, LibraryStrings.Library_Protect_Password);
        var error = new TextBlock { Text = LibraryStrings.Library_Protect_Wrong, IsVisible = false, Margin = new Thickness(0, 8, 0, 0), Tag = "error" };
        error.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        bool unlocked = false;
        var ok = Button(LibraryStrings.Library_Unlock_Button, accent: true);
        ok.IsDefault = true;
        var cancel = Button(LibraryStrings.Library_Ui_Cancel);
        cancel.IsCancel = true;
        ok.Click += (_, _) =>
        {
            if (state.TryUnlock(password.Text ?? ""))
            {
                unlocked = true;
                window.Close();
                return;
            }
            error.IsVisible = true;
            password.SelectAll();
        };
        cancel.Click += (_, _) => window.Close();
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(new TextBlock { Text = LibraryStrings.Library_Unlock_Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(Caption(LibraryStrings.Library_Protect_Password));
        root.Children.Add(password);
        root.Children.Add(error);
        root.Children.Add(ButtonRow(ok, cancel));
        window.Content = root;
        window.Opened += (_, _) => password.Focus();
        await ShowAsync(owner, window);
        return unlocked;
    }

    /// <summary>Der Vergleich zweier Fassungen: drei Bilder (vorher, nachher, Unterschied) und die geänderten Eigenschaften.</summary>
    public static Task ShowComparisonAsync(Visual owner, string title, LabelComparison comparison)
    {
        var window = NewWindow(title, 980, 680);
        window.Content = ComparisonView(comparison, window.Close);
        return ShowAsync(owner, window);
    }

    /// <summary>Inhalt des Vergleichsfensters (auch für Tests).</summary>
    internal static Control ComparisonView(LabelComparison comparison, Action close)
    {
        var root = new DockPanel { Margin = new Thickness(20) };
        var closeButton = Button(LibraryStrings.Library_Ui_Close, accent: true);
        closeButton.IsCancel = true;
        closeButton.Click += (_, _) => close();
        var bottom = ButtonRow(closeButton);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Tag = "summary" };
        summary.Classes.Add("bodyStrong");
        summary.Text = comparison.Same ? LibraryStrings.Library_Compare_Same
            : string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Compare_Summary, comparison.Changes.Count);
        DockPanel.SetDock(summary, Dock.Top);
        root.Children.Add(summary);

        if (comparison.Image is { } image)
        {
            var images = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), Height = 230, Margin = new Thickness(0, 0, 0, 10) };
            AddImage(images, 0, LibraryStrings.Library_Compare_Before, image.Before);
            AddImage(images, 1, LibraryStrings.Library_Compare_After, image.After);
            AddImage(images, 2, LibraryStrings.Library_Compare_Difference, image.Difference);
            DockPanel.SetDock(images, Dock.Top);
            root.Children.Add(images);
            var legend = Caption(image.Same ? LibraryStrings.Library_Compare_ImageSame
                : string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Compare_ImageDifferent, image.Removed, image.Added));
            DockPanel.SetDock(legend, Dock.Top);
            root.Children.Add(legend);
        }
        else if (comparison.ImageProblem is { } problem)
        {
            var note = Caption(problem);
            DockPanel.SetDock(note, Dock.Top);
            root.Children.Add(note);
        }

        var list = new ListBox { Tag = "changes" };
        foreach (var change in comparison.Changes)
        {
            var line = new SelectableTextBlock { Text = Cli.Batch.CompareCommand.ChangeLine(change), TextWrapping = TextWrapping.Wrap };
            line.SetResource(TextBlock.ForegroundProperty, change.Kind switch
            {
                LabelChangeKind.Added => "SystemFillColorSuccessBrush",
                LabelChangeKind.Removed => "SystemFillColorCriticalBrush",
                _ => "TextFillColorPrimaryBrush",
            });
            list.Items.Add(line);
        }
        if (comparison.Changes.Count == 0) list.Items.Add(new TextBlock { Text = LibraryStrings.Library_Compare_PropertiesSame });
        root.Children.Add(list);
        return root;
    }

    private static void AddImage(Grid grid, int column, string title, byte[] png)
    {
        var panel = new DockPanel { Margin = new Thickness(column == 0 ? 0 : 6, 0, 0, 0) };
        var caption = Caption(title);
        DockPanel.SetDock(caption, Dock.Top);
        panel.Children.Add(caption);
        using var stream = new MemoryStream(png);
        var image = new Image { Source = new Bitmap(stream), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
        var border = new Border { Child = image, Padding = new Thickness(4), BorderThickness = new Thickness(1) };
        border.SetResource(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        border.Background = Brushes.White;
        panel.Children.Add(border);
        Grid.SetColumn(panel, column);
        grid.Children.Add(panel);
    }

    /// <summary>Der Verlauf als Text (für „Kopieren“, UI-927): je Version eine Zeile, dazu Freigaben.</summary>
    internal static string HistoryText(LibraryEntry entry, IReadOnlyList<LibraryApproval> approvals)
    {
        var text = new StringBuilder();
        text.AppendLine(entry.Path);
        foreach (var version in entry.Versions.Reverse()) text.AppendLine(Cli.Batch.LibraryCommand.VersionLine(version, entry.Approval));
        foreach (var approval in approvals)
            text.AppendLine(string.Format(CultureInfo.CurrentCulture, approval.Revoked ? LibraryStrings.Library_History_RevokedLine : LibraryStrings.Library_History_ApprovalLine,
                approval.Version, approval.User, Cli.Batch.LibraryCommand.Local(approval.Time), approval.Comment));
        return text.ToString();
    }

    /// <summary>Entwickler-Konsole (UI-933, Strg+Umschalt+F12): Befehle auf das offene Etikett, Antwort darunter.</summary>
    public static Task ShowConsoleAsync(Visual owner, AppState state)
    {
        var window = NewWindow(LibraryStrings.Library_Console_Title, 640, 420);
        window.Content = ConsoleView(state);
        return ShowAsync(owner, window);
    }

    /// <summary>Inhalt der Konsole (auch für Tests): Ausgabe oben, Eingabezeile unten (Eingabe führt aus).</summary>
    internal static Control ConsoleView(AppState state)
    {
        var output = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Tag = "output", Text = LibraryStrings.Library_Console_Help + Environment.NewLine };
        output.FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace");
        var input = new TextBox { Tag = "input", PlaceholderText = LibraryStrings.Library_Console_Prompt };
        Avalonia.Automation.AutomationProperties.SetName(input, LibraryStrings.Library_Console_Prompt);
        input.FontFamily = output.FontFamily;
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var line = input.Text ?? "";
            input.Text = "";
            output.Text += "> " + line + Environment.NewLine + Run(state, line) + Environment.NewLine;
            output.CaretIndex = output.Text.Length;
        };
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(input, Dock.Bottom);
        input.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(input);
        root.Children.Add(output);
        return root;
    }

    /// <summary>Führt eine Zeile der Konsole aus; eine Änderung ist ein Schritt im Designer (Rückgängig geht).</summary>
    internal static string Run(AppState state, string line)
    {
        if (state.IsEditLocked) return LibraryStrings.Library_Console_Locked;
        // Erst auf einer Kopie, damit eine reine Abfrage (liste, hilfe) keinen Schritt anlegt
        var copy = Core.Format.LabelFile.Deserialize(Core.Format.LabelFile.Serialize(state.Document));
        var result = DocumentConsole.Execute(copy, line);
        string output = result.Output;
        // Noch einmal am Etikett selbst (neue Objekte bekommen dabei ihre endgültige Kennung)
        if (result.Changed) state.ApplyEdit(document => output = DocumentConsole.Execute(document, line).Output, LibraryStrings.Library_Console_Step);
        return output;
    }
}
