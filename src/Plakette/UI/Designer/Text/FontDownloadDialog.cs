// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using TextBlock = Avalonia.Controls.TextBlock;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// Was der Dialog „Schrift in den Drucker laden“ weiß (ohne Oberfläche, für Tests): Schriftdatei, Name im Drucker,
/// Befehl, Kennbuchstabe, Drucker; prüft und sendet über <see cref="PrinterFontDownload"/>.
/// </summary>
internal sealed class FontDownloadModel
{
    /// <summary>Die gelesene Schriftdatei; null = noch keine.</summary>
    public byte[]? Data { get; private set; }

    /// <summary>Name der gewählten Datei (Anzeige).</summary>
    public string? FileName { get; private set; }

    /// <summary>Name im Drucker (<c>E:NAME.TTF</c>).</summary>
    public string Name { get; set; } = "";

    /// <summary>Befehl zum Laden.</summary>
    public FontDownloadCommand Command { get; set; } = FontDownloadCommand.DownloadObject;

    /// <summary>Kennbuchstabe für <c>^CW</c>; leer = keiner.</summary>
    public string Alias { get; set; } = "";

    /// <summary>Ziel.</summary>
    public PrinterDefinition? Printer { get; set; }

    /// <summary>Übernimmt eine gelesene Datei und schlägt den Namen vor (<c>E:</c>, Großbuchstaben, ohne Sonderzeichen).</summary>
    public void SetFile(string fileName, byte[] data)
    {
        FileName = fileName;
        Data = data;
        Name = PrinterFontDownload.SuggestName(fileName);
        if (Name.EndsWith(".OTF", StringComparison.Ordinal)) Command = FontDownloadCommand.Unbounded;
    }

    /// <summary>Das ZPL zum Laden oder eine übersetzte Fehlermeldung.</summary>
    public (string? Zpl, string? Error) Build()
    {
        if (Data is null) return (null, TextStrings.Text_Download_NoFile);
        if (Printer is null) return (null, TextStrings.Text_Download_NoPrinters);
        char? alias = Alias.Trim() is { Length: > 0 } a ? (a.Length == 1 ? char.ToUpperInvariant(a[0]) : '!') : null;
        try
        {
            return (PrinterFontDownload.Create(Data, Name, Command, alias), null);
        }
        catch (ArgumentException ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>Lädt die Schrift; Ergebnis: Erfolg und Meldung.</summary>
    public async Task<(bool Success, string Message)> SendAsync(Func<Core.Platform.IPlatform>? platform, CancellationToken ct)
    {
        var (zpl, error) = Build();
        if (zpl is null) return (false, error!);
        return await PrinterFontDownload.SendAsync(Printer!, zpl, Name, Data!, platform, ct);
    }
}

/// <summary>
/// Dialog „Schrift in den Drucker laden“ (Kapitel 14 OB-591, OB-610, DR-166, DR-473): Datei wählen, Name im Drucker,
/// <c>~DY</c>/<c>~DU</c>, Kennbuchstabe, Drucker. Nach dem Laden druckt der Text mit dieser Schrift.
/// </summary>
internal static class FontDownloadDialog
{
    /// <summary>Zeigt den Dialog; nach erfolgreichem Laden wird <paramref name="text"/> auf die geladene Schrift gestellt.</summary>
    public static async Task ShowAsync(Visual owner, AppState state, DesignerSession session, TextItemBase text)
    {
        var model = new FontDownloadModel();
        var printers = state.Settings.Printers;
        model.Printer = printers.FirstOrDefault(p => p.Id == state.Settings.DefaultPrinterId) ?? printers.FirstOrDefault();

        var dialog = new Window
        {
            Title = TextStrings.Text_Download_Title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            CanMinimize = false,
            CanMaximize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        dialog.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        dialog.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        dialog.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");

        var hint = new TextBlock { Text = TextStrings.Text_Download_Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        hint.Classes.Add("caption");
        var fileName = new TextBlock { Text = TextStrings.Text_Download_NoFile, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var choose = new Button { Content = TextStrings.Text_Download_Choose };
        var fileRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        fileRow.Children.Add(choose);
        fileRow.Children.Add(fileName);
        var name = new TextBox { Text = "", PlaceholderText = "E:ARIAL.TTF" };
        var command = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        command.Items.Add(new ComboBoxItem { Content = TextStrings.Text_Download_CommandDy });
        command.Items.Add(new ComboBoxItem { Content = TextStrings.Text_Download_CommandDu });
        command.SelectedIndex = 0;
        var alias = new TextBox { MaxLength = 1, Width = 60, HorizontalAlignment = HorizontalAlignment.Left };
        var printer = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var p in printers) printer.Items.Add(new ComboBoxItem { Content = p.Name });
        printer.SelectedIndex = model.Printer is null ? -1 : printers.ToList().IndexOf(model.Printer);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), IsVisible = printers.Count == 0, Text = TextStrings.Text_Download_NoPrinters };
        var send = new Button { Content = TextStrings.Text_Download_Send, MinWidth = 96, IsDefault = true };
        send.Classes.Add("accent");
        var close = new Button { Content = TextStrings.Text_Download_Close, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        close.Click += (_, _) => dialog.Close();

        choose.Click += async (_, _) =>
        {
            if (state.Storage?.Invoke() is not { CanOpen: true } storage) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = TextStrings.Text_Download_Title,
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(TextStrings.Text_Download_FileType) { Patterns = ["*.ttf", "*.otf", "*.TTF", "*.OTF"] }, FilePickerFileTypes.All],
            });
            if (files.Count == 0) return;
            try
            {
                await using var stream = await files[0].OpenReadAsync();
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                model.SetFile(files[0].Name, memory.ToArray());
                fileName.Text = files[0].Name;
                name.Text = model.Name;
                command.SelectedIndex = model.Command == FontDownloadCommand.Unbounded ? 1 : 0;
                status.IsVisible = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                status.Text = string.Format(CultureInfo.CurrentCulture, TextStrings.Text_Download_ReadFailed, files[0].Name, ex.Message);
                status.IsVisible = true;
            }
        };
        send.Click += async (_, _) =>
        {
            model.Name = name.Text ?? "";
            model.Command = command.SelectedIndex == 1 ? FontDownloadCommand.Unbounded : FontDownloadCommand.DownloadObject;
            model.Alias = alias.Text ?? "";
            model.Printer = printer.SelectedIndex >= 0 ? printers[printer.SelectedIndex] : null;
            send.IsEnabled = false;
            try
            {
                var (ok, message) = await model.SendAsync(null, CancellationToken.None);
                status.Text = message;
                status.IsVisible = true;
                if (ok)
                {
                    string loaded = PrinterFonts.Normalize(model.Name);
                    session.Edit(_ =>
                    {
                        text.Font = TextFont.Printer;
                        text.PrinterFont = loaded;
                    });
                    state.Report(NoticeKind.Info, message);
                }
            }
            finally { send.IsEnabled = true; }
        };

        static StackPanel Row(string label, Control editor)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) };
            caption.Classes.Add("caption");
            panel.Children.Add(caption);
            panel.Children.Add(editor);
            Avalonia.Automation.AutomationProperties.SetName(editor, label);
            return panel;
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(send);
        buttons.Children.Add(close);
        var content = new StackPanel { Margin = new Thickness(24, 20) };
        content.Children.Add(hint);
        content.Children.Add(Row(TextStrings.Text_Download_File, fileRow));
        content.Children.Add(Row(TextStrings.Text_Download_Name, name));
        content.Children.Add(Row(TextStrings.Text_Download_Command, command));
        content.Children.Add(Row(TextStrings.Text_Download_Alias, alias));
        content.Children.Add(Row(TextStrings.Text_Download_Printer, printer));
        content.Children.Add(status);
        content.Children.Add(buttons);
        dialog.Content = content;

        if (TopLevel.GetTopLevel(owner) is Window window) await dialog.ShowDialog(window);
        else dialog.Show();
    }
}
