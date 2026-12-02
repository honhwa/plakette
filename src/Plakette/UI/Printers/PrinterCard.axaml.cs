// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.UI.Printers;

/// <summary>
/// Karte eines eingerichteten Druckers auf der Seite Drucker. Die Karte ändert selbst nichts, sie meldet Wünsche
/// (Name, dpi, Standard, Testetikett, Entfernen) an die Seite; die Seite speichert und ruft dann <see cref="Show"/> auf.
/// </summary>
public partial class PrinterCard : UserControl
{
    private bool _loading;
    private string _name = "";

    /// <summary>Für den XAML-Vorschauer.</summary>
    public PrinterCard()
    {
        InitializeComponent();
        foreach (var dpi in Units.SupportedDpi) DpiBox.Items.Add(new ComboBoxItem { Content = PrinterSetup.DpiLabel(dpi), Tag = dpi });
        DpiBox.SelectionChanged += DpiBox_SelectionChanged;
        NameBox.LostFocus += (_, _) => CommitName();
        NameBox.KeyDown += NameBox_KeyDown;
        DefaultButton.Click += (_, _) => DefaultRequested?.Invoke(this);
        TestButton.Click += (_, _) => TestRequested?.Invoke(this);
        RemoveButton.Click += (_, _) => RemoveRequested?.Invoke(this);
        // B17: Druckersprache, Familie, Abfrage, Treiber, Verschlüsselung
        BuildDevice();
        // Spezifikation 0.3 §7 C15: Symbol der Druckerart, Familie und Material (PrinterUx/PrinterCard.Family.cs)
        BuildFamily();
    }

    /// <summary>Symbol je Druckerart (Netzwerk = Link, Datei = Dokument, System = Gerät); auch für die Statuskarte des Hauptfensters.</summary>
    internal static string GlyphFor(PrinterKind kind) => kind switch
    {
        PrinterKind.Network => "\uE71B",
        PrinterKind.File => "\uE8A5",
        _ => "\uE7F4",
    };

    /// <summary>Kennung des gezeigten Druckers.</summary>
    internal string PrinterId { get; private set; } = "";

    /// <summary>Der Name wurde geändert (Eingabe bestätigt oder Feld verlassen); leer, wenn das Feld geleert wurde.</summary>
    internal event Action<PrinterCard, string>? NameCommitted;

    /// <summary>Eine andere Auflösung wurde gewählt.</summary>
    internal event Action<PrinterCard, int>? DpiChosen;

    /// <summary>„Als Standard festlegen“.</summary>
    internal event Action<PrinterCard>? DefaultRequested;

    /// <summary>„Testetikett drucken“.</summary>
    internal event Action<PrinterCard>? TestRequested;

    /// <summary>„Entfernen“.</summary>
    internal event Action<PrinterCard>? RemoveRequested;

    /// <summary>Zeigt <paramref name="printer"/>; <paramref name="documentDpi"/> ist die Auflösung des offenen Etiketts.</summary>
    internal void Show(PrinterDefinition printer, bool isDefault, int documentDpi)
    {
        _loading = true;
        try
        {
            PrinterId = printer.Id;
            _name = printer.Name;
            // Wer gerade tippt, behält seinen Text, bis er die Eingabe bestätigt
            if (!NameBox.IsKeyboardFocusWithin) NameBox.Text = printer.Name;
            KindGlyph.Text = GlyphFor(printer.Kind);
            KindCircle.SetResource(Border.BackgroundProperty, isDefault ? "AccentFillColorDefaultBrush" : "ControlFillColorDefaultBrush");
            KindGlyph.SetResource(TextBlock.ForegroundProperty, isDefault ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush");
            // C15: Symbol der Druckerart statt der Anschlussart, Familie und Material unter dem Namen
            ShowFamily(printer, isDefault);
            DefaultBadge.IsVisible = isDefault;
            DefaultButton.IsVisible = !isDefault;
            TargetText.Text = PrinterSetup.Summary(printer);
            ToolTip.SetTip(TargetText, PrinterSetup.Target(printer));
            DpiBox.SelectedItem = DpiBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag! == printer.Dpi);
            var hint = PrinterSetup.DpiHint(documentDpi, printer.Dpi, printer.Language);
            DpiHint.IsVisible = hint is not null;
            DpiHintText.Text = hint ?? "";
            ToolTip.SetTip(DpiHint, hint is null ? null : PrinterStrings.Printers_DpiMismatchTip);
            ToolTip.SetTip(TestButton, string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestTip, printer.Dpi));
            ToolTip.SetTip(RemoveButton, string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_RemoveTip, printer.Name));
            Avalonia.Automation.AutomationProperties.SetName(RemoveButton, string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_RemoveTip, printer.Name));
            Avalonia.Automation.AutomationProperties.SetName(TestButton, string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestTip, printer.Dpi));
            ShowDevice(printer);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Testetikett wird gedruckt: Knopf gesperrt und mit „Wird gedruckt …“.</summary>
    internal bool Busy
    {
        get => !TestButton.IsEnabled;
        set
        {
            TestButton.IsEnabled = !value;
            TestText.Text = value ? PrinterStrings.Printers_TestBusy : PrinterStrings.Printers_Test;
        }
    }

    /// <summary>
    /// Den Namen übernehmen (wie Verlassen des Feldes). Danach zeigt das Feld den gespeicherten Namen (ohne Leerraum am
    /// Rand) – <see cref="Show"/> lässt das Feld in Ruhe, solange es den Fokus hat.
    /// </summary>
    internal void CommitName()
    {
        var text = NameBox.Text ?? "";
        if (text.Trim() != _name) NameCommitted?.Invoke(this, text);
        if (NameBox.Text != _name) NameBox.Text = _name;
    }

    private void NameBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitName();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            NameBox.Text = _name;
            e.Handled = true;
        }
    }

    private void DpiBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || DpiBox.SelectedItem is not ComboBoxItem { Tag: int dpi }) return;
        DpiChosen?.Invoke(this, dpi);
    }
}
