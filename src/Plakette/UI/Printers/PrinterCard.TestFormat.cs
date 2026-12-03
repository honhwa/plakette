// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.TestLabels;
using Plakette.Core.Resources;

namespace Plakette.UI.Printers;

/// <summary>
/// Format des Testetiketts eines Druckers (alle Sprachen außer Brother P-touch, das sein Band in
/// <c>PrinterCard.BrotherPt.cs</c> wählt): die Formate aus <see cref="TestLabelFormats.For"/>, Vorgabe
/// <see cref="TestLabelFormats.Default"/>. Ist für den Drucker eine geladene Rolle gemerkt, steht sie als erstes Format in der
/// Auswahl (<see cref="TestLabelFormats.LoadedKey"/>) und ist vorgewählt – dasselbe Format, das der KI-Assistent nimmt
/// (<see cref="TestLabelFormats.Preferred"/>). Das Testetikett wird für das gewählte Format gestaltet. Die Wahl gilt für die
/// Karte und wird nicht gespeichert; sie bleibt, solange Sprache, Profil und gemerkte Rolle des Druckers gleich bleiben.
/// </summary>
public partial class PrinterCard
{
    private ComboBox _formatBox = null!;
    private StackPanel _formatRow = null!;
    private string? _formatFor;
    private string? _formatLoaded;
    private PrinterDefinition? _formatPrinter;

    /// <summary>Die Auswahl des Formats für das Testetikett (Tests).</summary>
    internal ComboBox TestFormatBox => _formatBox;

    /// <summary>Die Zeile mit der Auswahl des Formats (Tests).</summary>
    internal Control TestFormatRow => _formatRow;

    /// <summary>Kennung des gewählten Formats; null, wenn die Auswahl nicht gezeigt wird (Brother P-touch, druckt nicht).</summary>
    internal string? TestFormatKey => _formatRow.IsVisible && _formatBox.SelectedItem is ComboBoxItem { Tag: string key } ? key : null;

    /// <summary>Baut die Auswahl und setzt sie vor „Testetikett drucken“.</summary>
    private void BuildTestFormat()
    {
        _formatBox = new ComboBox { MinWidth = 150, MaxWidth = 260 };
        _formatBox.SelectionChanged += (_, _) => ShowFormatTip();
        Avalonia.Automation.AutomationProperties.SetName(_formatBox, PrinterStrings.Printers_TestFormat);
        ToolTip.SetTip(_formatBox, PrinterStrings.Printers_TestFormatTip);
        _formatRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 8, 6),
            IsVisible = false,
            Children =
            {
                new TextBlock
                {
                    Text = PrinterStrings.Printers_TestFormat, Classes = { "caption" }, FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0),
                },
                _formatBox,
            },
        };
        if (TestButton.Parent is Panel panel) panel.Children.Insert(panel.Children.IndexOf(TestButton), _formatRow);
    }

    /// <summary>
    /// Zeigt die Auswahl, solange der Drucker druckt (<paramref name="prints"/>) und kein Brother P-touch ist; füllt sie neu,
    /// wenn sich Sprache oder Profil geändert haben.
    /// </summary>
    private void ShowTestFormat(PrinterDefinition printer, bool prints)
    {
        _formatPrinter = printer;
        _formatRow.IsVisible = prints && printer.Language != PrinterLanguage.BrotherPt;
        if (!_formatRow.IsVisible) return;
        var loaded = TestLabelFormats.Loaded(printer);
        string signature = printer.Language + "|" + Core.Devices.Profiles.PrinterProfiles.For(printer).Id;
        string loadedSignature = loaded is null ? "" : string.Create(CultureInfo.InvariantCulture, $"{loaded.Key}|{loaded.WidthMm}|{loaded.HeightMm}|{loaded.Media}");
        if (signature != _formatFor || loadedSignature != _formatLoaded)
        {
            // Eine neu gemerkte Rolle wird vorgewählt; sonst bleibt die Wahl, solange es das Format noch gibt
            bool loadedChanged = loadedSignature != _formatLoaded;
            _formatFor = signature;
            _formatLoaded = loadedSignature;
            string? previous = TestFormatKey;
            _formatBox.Items.Clear();
            if (loaded is not null)
                _formatBox.Items.Add(new ComboBoxItem { Content = DeviceStrings.Device_Media_Title + " (" + loaded.Name + ")", Tag = TestLabelFormats.LoadedKey });
            foreach (var format in TestLabelFormats.For(printer)) _formatBox.Items.Add(new ComboBoxItem { Content = format.Name, Tag = format.Key });
            string key = loadedChanged || previous is null ? (loaded is not null ? TestLabelFormats.LoadedKey : TestLabelFormats.Default(printer).Key)
                : previous == TestLabelFormats.LoadedKey ? previous
                : TestLabelFormats.Resolve(printer, previous).Key;
            _formatBox.SelectedItem = _formatBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == key)
                ?? _formatBox.Items.OfType<ComboBoxItem>().FirstOrDefault();
        }
        ShowFormatTip();
    }

    /// <summary>Der Tipp des Knopfs nennt Format und dpi des Testetiketts.</summary>
    private void ShowFormatTip()
    {
        if (_formatPrinter is not { } printer || !_formatRow.IsVisible) return;
        var format = TestLabelFormats.Resolve(printer, TestFormatKey);
        int dpi = printer.Language == PrinterLanguage.BrotherQl ? 300 : Core.Format.LabelValidator.NearestDpi(printer.Dpi);
        var tip = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_TestTip, format.Name, dpi);
        ToolTip.SetTip(TestButton, tip);
        Avalonia.Automation.AutomationProperties.SetName(TestButton, tip);
    }
}
