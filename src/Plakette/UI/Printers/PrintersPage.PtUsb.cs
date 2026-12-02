// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Usb;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.UI.Printers;

namespace Plakette.UI.Pages;

/// <summary>
/// Spezifikation 0.3 §7 C17 auf der Seite Drucker: Schalter „Direkt über USB senden“ speichern und „Drucker abfragen“ für
/// Brother P-touch über USB (Band, Farben, Fehler; das Band des Testetiketts wird aus der Antwort vorbelegt).
/// </summary>
public partial class PrintersPage
{
    /// <summary>Verbindet Schalter und Plattform der Karte.</summary>
    private void WirePtUsb(PrinterCard card)
    {
        try
        {
            card.DirectUsbAvailable = _state.Platform().Printers is IUsbPrinterAccess;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException)
        {
            // Ohne Plattform kein direkter Weg; die Karte zeigt den Rest wie bisher
            System.Diagnostics.Trace.TraceWarning($"Plakette: Plattform für den direkten USB-Weg nicht verfügbar: {ex.Message}");
            card.DirectUsbAvailable = false;
        }
        // Standard (an) wird nicht gespeichert: an = null, aus = false
        card.DirectUsbChosen += (c, on) => Change(c.PrinterId, p => p with { DirectUsb = on ? null : false });
    }

    /// <summary>
    /// Fragt einen P-touch über USB ab, wenn der direkte Weg für ihn gilt; true = erledigt (Ergebnis auf der Karte), false =
    /// kein P-touch über USB, die normale Abfrage ist dran.
    /// </summary>
    internal async Task<bool> QueryPtUsbAsync(PrinterCard card, PrinterDefinition printer)
    {
        if (!card.DirectUsbAvailable || !BrotherPtUsb.Enabled(printer)) return false;
        card.ShowReport(PtRasterStrings.PtRaster_Usb_Ui_Querying, false);
        try
        {
            var report = await BrotherPtUsb.QueryAsync(printer, _state.Platform(), CancellationToken.None);
            card.ShowReport(report.Text, report.HasProblems);
            if (report.TapeMm is { } mm) card.SelectTestTape(mm);
        }
        catch (IOException ex)
        {
            card.ShowReport(ex.Message, true);
        }
        return true;
    }
}
