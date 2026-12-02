// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.UI.Printers;

/// <summary>
/// Spezifikation 0.3 §7 C17: Schalter „Direkt über USB senden (am Windows-Druckdienst vorbei)“ für Brother P-touch an einer
/// Warteschlange (Standard an) und „Drucker abfragen“ über USB (Band, Farben, Fehler; das Band des Testetiketts wird aus der
/// Antwort vorbelegt). Die Karte meldet nur Wünsche; die Seite speichert und fragt ab.
/// </summary>
public partial class PrinterCard
{
    private CheckBox _directUsbBox = null!;

    /// <summary>Der Schalter „Direkt über USB senden“ wurde umgestellt.</summary>
    internal event Action<PrinterCard, bool>? DirectUsbChosen;

    /// <summary>Bietet die Plattform den direkten USB-Weg an (Windows)? Die Seite setzt es vor <see cref="Show"/>.</summary>
    internal bool DirectUsbAvailable { get; set; }

    /// <summary>Der Schalter „Direkt über USB senden“ (Tests).</summary>
    internal CheckBox DirectUsbBox => _directUsbBox;

    /// <summary>Baut den Schalter und setzt ihn unter die Zeile mit Sprache und Familie.</summary>
    private void BuildDirectUsb()
    {
        _directUsbBox = new CheckBox { Content = PtRasterStrings.PtRaster_Usb_Ui_Direct, Margin = new Thickness(2, 0, 0, 4), IsVisible = false };
        ToolTip.SetTip(_directUsbBox, PtRasterStrings.PtRaster_Usb_Ui_DirectTip);
        Avalonia.Automation.AutomationProperties.SetName(_directUsbBox, PtRasterStrings.PtRaster_Usb_Ui_Direct);
        _directUsbBox.IsCheckedChanged += (_, _) =>
        {
            if (!_deviceLoading && _directUsbBox.IsVisible) DirectUsbChosen?.Invoke(this, _directUsbBox.IsChecked == true);
        };
        DeviceRow.Children.Add(_directUsbBox);
    }

    /// <summary>Wird <paramref name="printer"/> über USB abgefragt (statt über das Netz)?</summary>
    private bool UsbQuery(PrinterDefinition printer) => DirectUsbAvailable && BrotherPtUsb.Enabled(printer);

    /// <summary>Schalter nur bei einer Warteschlange mit Brother P-touch-Raster, solange der Drucker druckt; Tipp des Knopfs „Abfragen“.</summary>
    private void ShowDirectUsb(PrinterDefinition printer, bool prints)
    {
        _directUsbBox.IsVisible = prints && DirectUsbAvailable && printer is { Kind: PrinterKind.System, Language: PrinterLanguage.BrotherPt };
        _directUsbBox.IsChecked = printer.DirectUsb != false;
        ToolTip.SetTip(_queryButton, UsbQuery(printer) ? PtRasterStrings.PtRaster_Usb_Ui_QueryTip : DeviceStrings.Device_Ui_QueryTip);
    }

    /// <summary>Stellt das Band des Testetiketts auf <paramref name="tapeMm"/>, wenn es in der Auswahl steht (Antwort der Abfrage).</summary>
    internal void SelectTestTape(double tapeMm)
    {
        if (_tapeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is double mm && Math.Abs(mm - tapeMm) < 0.01) is { } item)
            _tapeBox.SelectedItem = item;
    }
}
