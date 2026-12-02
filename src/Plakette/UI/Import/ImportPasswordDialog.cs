// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Resources;
using Plakette.Import.NiceLabel.Mapping;

namespace Plakette.UI.Import;

/// <summary>
/// Passwortabfrage beim Import (aufgebaut wie die übrigen Rückfragen): Datei aus ZebraDesigner 3/NiceLabel mit dem Hinweis
/// auf das Standardpasswort des Herstellers bzw. ein geschütztes <c>.lbl</c> mit eigenem Text; maskiertes Feld, „Passwort
/// merken“ (geschützter Speicher; vorgewählt nur beim Containerpasswort mit einer vom System geschützten Ablage, sonst mit
/// Hinweis), Öffnen und Abbrechen. Nach einem falschen Passwort mit Fehlerhinweis.
/// </summary>
internal sealed class ImportPasswordDialog : Window
{
    private ImportPasswordAnswer? _answer;

    /// <summary>Der gerade offene Dialog (Tests); nach dem Schließen wieder null, damit kein geschlossener Dialog erreichbar bleibt.</summary>
    internal static ImportPasswordDialog? LastOpened { get; private set; }

    /// <summary>Maskiertes Feld für das Passwort.</summary>
    internal TextBox PasswordBox { get; }

    /// <summary>„Passwort merken“.</summary>
    internal CheckBox RememberBox { get; }

    /// <summary>Hinweis unter „Passwort merken“, wenn die Ablage nur durch Dateirechte bzw. nur im Speicher geschützt ist.</summary>
    internal TextBlock StorageWarning { get; }

    /// <summary>Hinweis nach einem falschen Passwort (sonst unsichtbar).</summary>
    internal TextBlock ErrorText { get; }

    /// <summary>Öffnen.</summary>
    internal Button OpenButton { get; }

    /// <summary>Abbrechen.</summary>
    internal Button CancelButton { get; }

    /// <summary>Baut den Dialog für <paramref name="request"/>.</summary>
    internal ImportPasswordDialog(ImportPasswordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        bool container = request.SecretKey == NiceLabelLabelImporter.ZipPasswordKey;
        Title = container ? ImportPasswordStrings.ImportPassword_Title_Container : ImportPasswordStrings.ImportPassword_Title_Label;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        CanMinimize = false;
        CanMaximize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        this.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        this.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");

        var icon = new TextBlock { Text = request.Wrong ? "" : "", FontSize = 22, Margin = new Thickness(0, 2, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.Classes.Add("icon");
        icon.SetResource(TextBlock.ForegroundProperty, request.Wrong ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush");
        var text = new TextBlock
        {
            Text = container ? ImportPasswordStrings.ImportPassword_Text_Container : ImportPasswordStrings.ImportPassword_Text_Label,
            TextWrapping = TextWrapping.Wrap,
        };
        text.Classes.Add("body");
        var file = new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, ImportPasswordStrings.ImportPassword_File, request.FileName),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        };
        file.Classes.Add("caption");
        var message = new StackPanel();
        message.Children.Add(text);
        message.Children.Add(file);

        PasswordBox = new TextBox { PasswordChar = '•', RevealPassword = false, Margin = new Thickness(0, 4, 0, 0) };
        AutomationName(PasswordBox, ImportPasswordStrings.ImportPassword_Field);
        var label = new TextBlock { Text = ImportPasswordStrings.ImportPassword_Field, Margin = new Thickness(0, 16, 0, 0) };
        label.Classes.Add("body");
        ErrorText = new TextBlock { Text = ImportPasswordStrings.ImportPassword_Wrong, TextWrapping = TextWrapping.Wrap, IsVisible = request.Wrong, Margin = new Thickness(0, 6, 0, 0) };
        ErrorText.Classes.Add("caption");
        ErrorText.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        // Vorgewählt nur beim Containerpasswort mit einer vom System geschützten Ablage (siehe AppState.Request)
        RememberBox = new CheckBox { Content = ImportPasswordStrings.ImportPassword_Remember, IsChecked = request.RememberByDefault, Margin = new Thickness(0, 10, 0, 0) };
        StorageWarning = new TextBlock { Text = request.StorageWarning ?? "", TextWrapping = TextWrapping.Wrap, IsVisible = request.StorageWarning is not null, Margin = new Thickness(28, 2, 0, 0) };
        StorageWarning.Classes.Add("caption");
        StorageWarning.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");

        OpenButton = new Button { Content = ImportPasswordStrings.ImportPassword_Open, MinWidth = 96, IsDefault = true };
        OpenButton.Classes.Add("accent");
        CancelButton = new Button { Content = ImportPasswordStrings.ImportPassword_Cancel, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        OpenButton.Click += (_, _) => Confirm();
        CancelButton.Click += (_, _) => Close();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        body.Children.Add(icon);
        Grid.SetColumn(message, 1);
        body.Children.Add(message);
        var fields = new StackPanel { Margin = new Thickness(38, 0, 0, 0) };
        fields.Children.Add(label);
        fields.Children.Add(PasswordBox);
        fields.Children.Add(ErrorText);
        fields.Children.Add(RememberBox);
        fields.Children.Add(StorageWarning);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        row.Children.Add(OpenButton);
        row.Children.Add(CancelButton);
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(body);
        root.Children.Add(fields);
        root.Children.Add(row);
        Content = root;
        Opened += (_, _) => PasswordBox.Focus();
        // Das Feld zeigt den Wert nie wieder: beim Schließen leeren und den Dialog nicht länger festhalten
        Closed += (_, _) =>
        {
            PasswordBox.Text = "";
            if (ReferenceEquals(LastOpened, this)) LastOpened = null;
        };
    }

    /// <summary>Fragt nach dem Passwort; null = abgebrochen (Abbrechen, Esc, Schließen).</summary>
    internal static async Task<ImportPasswordAnswer?> AskAsync(Visual owner, ImportPasswordRequest request)
    {
        var dialog = new ImportPasswordDialog(request);
        LastOpened = dialog;
        if (TopLevel.GetTopLevel(owner) is Window main && main.IsVisible)
        {
            // Modal über dem obersten modalen Fenster (z. B. der Stapel-Umwandlung), sonst über dem Hauptfenster
            var window = TopmostOwned(main);
            await dialog.ShowDialog(window);
            return dialog.TakeAnswer();
        }
        var done = new TaskCompletionSource();
        dialog.Closed += (_, _) => done.TrySetResult();
        dialog.Show();
        await done.Task;
        return dialog.TakeAnswer();
    }

    /// <summary>
    /// Besitzer der Abfrage: das zuletzt geöffnete sichtbare modale Fenster (<see cref="Window.IsDialog"/>), das
    /// <paramref name="window"/> (mittelbar) gehört, sonst <paramref name="window"/> selbst. Nicht modale Fenster
    /// (Importbericht, Hilfe, Formular …) werden übergangen – über ihnen wäre die Abfrage nur zu ihnen modal und das
    /// Hauptfenster währenddessen bedienbar; modale Fenster in ihnen zählen aber mit.
    /// </summary>
    internal static Window TopmostOwned(Window window) => TopmostModal(window) ?? window;

    private static Window? TopmostModal(Window window)
    {
        var owned = window.OwnedWindows;
        for (int i = owned.Count - 1; i >= 0; i--)
        {
            var child = owned[i];
            if (!child.IsVisible || child is ImportPasswordDialog) continue;
            if (TopmostModal(child) is { } deeper) return deeper;
            if (child.IsDialog) return child;
        }
        return null;
    }

    /// <summary>Gibt die Antwort genau einmal heraus und vergisst sie: der Dialog hält das Passwort danach nicht mehr.</summary>
    private ImportPasswordAnswer? TakeAnswer()
    {
        var answer = _answer;
        _answer = null;
        return answer;
    }

    private void Confirm()
    {
        var password = PasswordBox.Text ?? "";
        if (password.Length == 0)
        {
            PasswordBox.Focus();
            return;
        }
        _answer = new ImportPasswordAnswer(password, RememberBox.IsChecked == true);
        Close();
    }

    private static void AutomationName(Control control, string name) => Avalonia.Automation.AutomationProperties.SetName(control, name);
}
