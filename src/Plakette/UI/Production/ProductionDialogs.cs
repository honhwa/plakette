// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Printing;
using Plakette.Core.Production;
using Plakette.Core.Resources;

namespace Plakette.UI.Production;

/// <summary>Ein Feld eines Dialogs der Produktion: Beschriftung, Vorgabe, Pflicht.</summary>
/// <param name="Label">Beschriftung.</param>
/// <param name="Value">Vorgabe.</param>
/// <param name="Required">Ohne Text kein OK.</param>
/// <param name="Multiline">Mehrzeilig.</param>
internal sealed record DialogField(string Label, string Value = "", bool Required = false, bool Multiline = false);

/// <summary>
/// Dialoge der Produktion (Freigeben mit E-Signatur light, Zurückziehen, Nachdruck mit Begründung) – aufgebaut wie die
/// Rückfragen der App (<see cref="Dialogs"/>). Tests setzen <see cref="Answer"/> und sehen keinen Dialog.
/// </summary>
internal static class ProductionDialogs
{
    /// <summary>Nur Tests: statt des Dialogs diese Antwort (Werte der Felder bzw. null = Abbrechen) und ggf. den Drucker.</summary>
    internal static Func<string, IReadOnlyList<DialogField>, (IReadOnlyList<string>? Values, PrinterDefinition? Printer)>? Answer { get; set; }

    /// <summary>
    /// Freigeben (IC-615): zeigt Vorlage, Fassung und Anmeldenamen; die Person tippt die Bedeutung und noch einmal ihren
    /// Anmeldenamen. Liefert (Bestätigung, Bedeutung) oder null.
    /// </summary>
    public static async Task<(string Confirmation, string Meaning)?> ApproveAsync(Visual owner, string template, string hash, string user)
    {
        var fields = new[]
        {
            new DialogField(ProductionStrings.Production_Ui_Meaning, ProductionStrings.Production_Approval_DefaultMeaning, Required: true),
            new DialogField(string.Format(ProductionStrings.Production_Ui_ConfirmName, user), "", Required: true),
        };
        var text = string.Format(ProductionStrings.Production_Ui_ApproveText, template, TemplateHash.Short(hash), user);
        var (values, _) = await ShowAsync(owner, ProductionStrings.Production_Ui_ApproveTitle, text, fields, null, null,
            v => Signature.Confirms(v[1], user));
        return values is null ? null : (values[1], values[0]);
    }

    /// <summary>Zurückziehen: Grund und Anmeldename. Liefert (Bestätigung, Grund) oder null.</summary>
    public static async Task<(string Confirmation, string Reason)?> RevokeAsync(Visual owner, string template, string hash, string user)
    {
        var fields = new[]
        {
            new DialogField(ProductionStrings.Production_Ui_Reason, "", Required: true, Multiline: true),
            new DialogField(string.Format(ProductionStrings.Production_Ui_ConfirmName, user), "", Required: true),
        };
        var text = string.Format(ProductionStrings.Production_Ui_RevokeText, template, TemplateHash.Short(hash));
        var (values, _) = await ShowAsync(owner, ProductionStrings.Production_Ui_RevokeTitle, text, fields, null, null,
            v => Signature.Confirms(v[1], user));
        return values is null ? null : (values[1], values[0]);
    }

    /// <summary>Nachdruck (IC-535, IC-614): Drucker wählen, Begründung (Pflicht nach Einstellung). Liefert (Drucker, Grund) oder null.</summary>
    public static async Task<(PrinterDefinition Printer, string Reason)?> ReprintAsync(Visual owner, ProductionEvent entry,
        IReadOnlyList<PrinterDefinition> printers, PrinterDefinition? preselected, bool reasonRequired)
    {
        var fields = new[] { new DialogField(ProductionStrings.Production_Ui_Reason, "", Required: reasonRequired, Multiline: true) };
        var text = string.Format(ProductionStrings.Production_Ui_ReprintText, ProductionReport.Describe(entry),
            entry.Time.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture), entry.Labels);
        var (values, printer) = await ShowAsync(owner, ProductionStrings.Production_Ui_ReprintTitle, text, fields, printers, preselected, _ => true);
        return values is null || printer is null ? null : (printer, values[0]);
    }

    private static async Task<(IReadOnlyList<string>? Values, PrinterDefinition? Printer)> ShowAsync(Visual owner, string title, string text,
        IReadOnlyList<DialogField> fields, IReadOnlyList<PrinterDefinition>? printers, PrinterDefinition? preselected,
        Func<IReadOnlyList<string>, bool> valid)
    {
        if (Answer is { } answer) return answer(title, fields);

        var dialog = new Window
        {
            Title = title,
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

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Spacing = 10 };
        var message = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        message.Classes.Add("body");
        root.Children.Add(message);

        ComboBox? printerBox = null;
        if (printers is not null)
        {
            printerBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var p in printers) printerBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
            printerBox.SelectedItem = printerBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, preselected))
                ?? printerBox.Items.OfType<ComboBoxItem>().FirstOrDefault();
            root.Children.Add(Labeled(ProductionStrings.Production_Ui_Printer, printerBox));
        }
        var boxes = new List<TextBox>();
        foreach (var field in fields)
        {
            var box = new TextBox { Text = field.Value, AcceptsReturn = field.Multiline, TextWrapping = field.Multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = field.Multiline ? 64 : 0 };
            Avalonia.Automation.AutomationProperties.SetName(box, field.Label);
            boxes.Add(box);
            root.Children.Add(Labeled(field.Label, box));
        }

        bool accepted = false;
        var ok = new Button { Content = ProductionStrings.Production_Ui_Ok, MinWidth = 96, IsDefault = true };
        ok.Classes.Add("accent");
        var cancel = new Button { Content = ProductionStrings.Production_Ui_Cancel, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        void Update()
        {
            var values = boxes.Select(b => b.Text ?? "").ToList();
            ok.IsEnabled = fields.Select((f, i) => !f.Required || values[i].Trim().Length > 0).All(x => x) && valid(values)
                && (printerBox is null || printerBox.SelectedItem is not null);
        }
        foreach (var box in boxes) box.TextChanged += (_, _) => Update();
        Update();
        ok.Click += (_, _) => { accepted = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.Close();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(ok);
        row.Children.Add(cancel);
        root.Children.Add(row);
        dialog.Content = root;
        dialog.Opened += (_, _) => (boxes.FirstOrDefault(b => string.IsNullOrEmpty(b.Text)) ?? boxes.FirstOrDefault())?.Focus();

        if (TopLevel.GetTopLevel(owner) is Window window && window.IsVisible) await dialog.ShowDialog(window);
        else
        {
            var done = new TaskCompletionSource();
            dialog.Closed += (_, _) => done.TrySetResult();
            dialog.Show();
            await done.Task;
        }
        if (!accepted) return (null, null);
        return (boxes.Select(b => b.Text ?? "").ToList(), (printerBox?.SelectedItem as ComboBoxItem)?.Tag as PrinterDefinition);
    }

    private static Control Labeled(string label, Control control)
    {
        var panel = new StackPanel { Spacing = 4 };
        var caption = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap };
        caption.Classes.Add("caption");
        panel.Children.Add(caption);
        panel.Children.Add(control);
        return panel;
    }
}
