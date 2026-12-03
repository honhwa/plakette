// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.UI.Devices;

namespace Plakette.UI.Printers;

/// <summary>
/// B17: Druckweg eines eingerichteten Druckers – Sprache (Rohdaten oder Raster), Druckerfamilie mit ihren Fähigkeiten,
/// Druckköpfe, Abfrage (Kennung, Zustand, Schriften), Treibereigenschaften und Verschlüsselung (TLS).
/// </summary>
public partial class PrinterCard
{
    private ComboBox _languageBox = null!;
    private ComboBox _profileBox = null!;
    private NumericUpDown _headsBox = null!;
    private Button _queryButton = null!, _driverButton = null!, _tlsButton = null!;
    private TextBlock _capabilities = null!, _report = null!, _notes = null!;
    private bool _deviceLoading;

    /// <summary>Eine andere Sprache wurde gewählt.</summary>
    internal event Action<PrinterCard, PrinterLanguage>? LanguageChosen;

    /// <summary>Eine andere Druckerfamilie wurde gewählt.</summary>
    internal event Action<PrinterCard, string>? ProfileChosen;

    /// <summary>Eine andere Zahl der Druckköpfe wurde gewählt.</summary>
    internal event Action<PrinterCard, int>? HeadsChosen;

    /// <summary>„Drucker abfragen“ (Netzwerk).</summary>
    internal event Action<PrinterCard>? QueryRequested;

    /// <summary>„Druckereigenschaften“ (System).</summary>
    internal event Action<PrinterCard>? DriverRequested;

    /// <summary>„Verschlüsselt (TLS)“ ein- bzw. ausschalten (Netzwerk).</summary>
    internal event Action<PrinterCard>? TlsRequested;

    /// <summary>Die Auswahl der Sprache (Tests).</summary>
    internal ComboBox LanguageBox => _languageBox;

    /// <summary>Die Auswahl der Familie (Tests).</summary>
    internal ComboBox ProfileBox => _profileBox;

    /// <summary>Die Zeile mit den Fähigkeiten (Tests).</summary>
    internal TextBlock CapabilitiesText => _capabilities;

    /// <summary>Das Ergebnis der letzten Abfrage.</summary>
    internal TextBlock ReportText => _report;

    /// <summary>Spezifikation 0.3 §4.4: die Hinweise des Profils (Tests).</summary>
    internal TextBlock NotesText => _notes;

    /// <summary>Der Knopf „Druckereigenschaften“ bzw. „Systemeinstellungen des Druckers“ (Tests).</summary>
    internal Button DriverButton => _driverButton;

    /// <summary>Der Knopf „Abfragen“ (Tests).</summary>
    internal Button QueryButton => _queryButton;

    private void BuildDevice()
    {
        _languageBox = new ComboBox { Width = 230 };
        foreach (var (label, value) in DeviceUi.LanguageChoices()) _languageBox.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        _languageBox.SelectionChanged += (_, _) =>
        {
            if (!_deviceLoading && _languageBox.SelectedItem is ComboBoxItem { Tag: PrinterLanguage language }) LanguageChosen?.Invoke(this, language);
        };
        Avalonia.Automation.AutomationProperties.SetName(_languageBox, DeviceStrings.Device_Ui_Language);
        _profileBox = new ComboBox { Width = 290 };
        _profileBox.SelectionChanged += (_, _) =>
        {
            if (!_deviceLoading && _profileBox.SelectedItem is ComboBoxItem { Tag: string id }) ProfileChosen?.Invoke(this, id);
        };
        Avalonia.Automation.AutomationProperties.SetName(_profileBox, DeviceStrings.Device_Ui_Profile);
        _headsBox = new NumericUpDown { Minimum = 1, Maximum = 8, Increment = 1, FormatString = "0", Width = 110 };
        _headsBox.ValueChanged += (_, _) =>
        {
            if (!_deviceLoading && _headsBox.Value is { } value) HeadsChosen?.Invoke(this, (int)value);
        };
        Avalonia.Automation.AutomationProperties.SetName(_headsBox, DeviceStrings.Device_Ui_Heads);
        _queryButton = new Button { Content = DeviceStrings.Device_Ui_Query, Margin = new Thickness(0, 0, 8, 6) };
        ToolTip.SetTip(_queryButton, DeviceStrings.Device_Ui_QueryTip);
        _queryButton.Click += (_, _) => QueryRequested?.Invoke(this);
        // Windows: Dialog des Treibers; macOS und Linux: Angaben der Warteschlange und Druckereinstellungen des Systems
        var (driverText, driverTip) = SystemPrinterSettings.ButtonText(OperatingSystem.IsWindows());
        _driverButton = new Button { Content = driverText, Margin = new Thickness(0, 0, 8, 6) };
        ToolTip.SetTip(_driverButton, driverTip);
        _driverButton.Click += (_, _) => DriverRequested?.Invoke(this);
        _tlsButton = new Button { Margin = new Thickness(0, 0, 8, 6) };
        _tlsButton.Click += (_, _) => TlsRequested?.Invoke(this);
        _capabilities = new TextBlock { Classes = { "caption" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0) };
        _report = new TextBlock { Classes = { "caption" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 0), IsVisible = false };
        // Spezifikation 0.3 §4.4: Hinweis des Profils und Quelle
        _notes = new TextBlock { Classes = { "caption" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0), IsVisible = false };

        StackPanel Labeled(string text, Control control) => new()
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 16, 6),
            Children = { new TextBlock { Text = text, Classes = { "caption" }, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) }, control },
        };
        DeviceRow.Children.Add(new WrapPanel
        {
            Children =
            {
                Labeled(DeviceStrings.Device_Ui_Language, _languageBox),
                Labeled(DeviceStrings.Device_Ui_Profile, _profileBox),
                Labeled(DeviceStrings.Device_Ui_Heads, _headsBox),
                _queryButton, _driverButton, _tlsButton,
            },
        });
        // Einrichtung durch die KI: geladene Rolle
        BuildLoadedMedia();
        // Spezifikation 0.3 §7 C17: Brother P-touch direkt über USB
        BuildDirectUsb();
        DeviceRow.Children.Add(_capabilities);
        DeviceRow.Children.Add(_notes);
        DeviceRow.Children.Add(_report);
        // Spezifikation 0.3 §7 C14: Band für das Testetikett (Brother P-touch)
        BuildTestTape();
        // Format des Testetiketts (alle übrigen Sprachen)
        BuildTestFormat();
    }

    private void ShowDevice(PrinterDefinition printer)
    {
        _deviceLoading = true;
        try
        {
            _languageBox.SelectedItem = _languageBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (PrinterLanguage)i.Tag! == printer.Language);
            var profile = PrinterProfiles.For(printer);
            _profileBox.Items.Clear();
            foreach (var p in PrinterProfiles.All.Where(p => p.Language == printer.Language))
                _profileBox.Items.Add(new ComboBoxItem { Content = p.DisplayName, Tag = p.Id });
            _profileBox.SelectedItem = _profileBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == profile.Id);
            _profileBox.IsEnabled = _profileBox.Items.Count > 1;
            _headsBox.Value = printer.Heads;
            // Spezifikation 0.3 §5.3: Eintrag einer neueren Plakette – Sprache unbekannt, der Drucker druckt nicht; §4.1: eine
            // bekannte, aber noch nicht gedruckte Sprache (z. B. aus der Richtlinie) steht nicht in der Auswahl – Name und Hinweis
            bool notPrinted = !printer.FromNewerVersion && !Core.Printing.Languages.PrinterLanguageCatalog.IsImplemented(printer.Language);
            // Ein solcher Drucker druckt nie: keine Fähigkeiten eines Ersatzprofils, kein Testetikett, keine Abfrage – nur der Hinweis
            bool neverPrints = printer.FromNewerVersion || notPrinted;
            _capabilities.Text = neverPrints ? "" : DeviceUi.Capabilities(profile);
            _capabilities.IsVisible = !neverPrints;
            TestButton.IsVisible = !neverPrints;
            ShowTestTape(printer, !neverPrints);
            ShowTestFormat(printer, !neverPrints);
            _languageBox.PlaceholderText = printer.FromNewerVersion ? DeviceStrings.Device_Language_FromNewerVersion
                : notPrinted ? Core.Printing.Languages.PrinterLanguages.DisplayName(printer.Language) : null;
            _notes.Text = printer.FromNewerVersion ? DeviceStrings.Device_Language_FromNewerVersion
                : notPrinted ? DeviceUi.Format(DeviceStrings.Device_Language_NotPrintedYet, Core.Printing.Languages.PrinterLanguages.DisplayName(printer.Language))
                : DeviceUi.Notes(profile);
            _notes.IsVisible = _notes.Text.Length > 0;
            bool group = printer.Kind == PrinterKind.Group;
            _languageBox.IsEnabled = !group;
            // Spezifikation 0.3 §4.5: „Abfragen“ nach den Fähigkeiten der Sprache und des Profils (andere Sprachen: nur der Status)
            // C17: Brother P-touch an einer Warteschlange wird direkt über USB abgefragt
            _queryButton.IsVisible = (printer.Kind == PrinterKind.Network && profile.Query || UsbQuery(printer)) && !neverPrints;
            ShowDirectUsb(printer, !neverPrints);
            ShowLoadedMedia(printer);
            _driverButton.IsVisible = printer.Kind == PrinterKind.System;
            _tlsButton.IsVisible = printer.Kind == PrinterKind.Network;
            _tlsButton.Content = printer.CertificateSha256 is null ? DeviceStrings.Device_Ui_TlsOn : DeviceStrings.Device_Ui_TlsOff;
            ToolTip.SetTip(_tlsButton, printer.CertificateSha256 is null ? DeviceStrings.Device_Ui_TlsOnTip : DeviceUi.Format(DeviceStrings.Device_Ui_TlsPinned, printer.CertificateSha256));
            if (printer.Fonts.Count > 0 && !_report.IsVisible)
            {
                _report.Text = DeviceUi.Format(DeviceStrings.Device_Query_Fonts, string.Join(", ", printer.Fonts));
                _report.IsVisible = true;
            }
        }
        finally
        {
            _deviceLoading = false;
        }
    }

    /// <summary>Zeigt das Ergebnis einer Abfrage unter der Karte.</summary>
    internal void ShowReport(string text, bool problem)
    {
        _report.Text = text;
        _report.IsVisible = true;
        _report.SetResource(TextBlock.ForegroundProperty, problem ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush");
    }
}
