// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Printing;
using Plakette.Core.Resources;

namespace Plakette.UI.Print;

/// <summary>Ein Eintrag der Druckerauswahl: Name, darunter Art und Auflösung.</summary>
/// <param name="Printer">Der eingerichtete Drucker.</param>
public sealed record PrinterChoice(PrinterDefinition Printer)
{
    /// <summary>Anzeigename (ohne Namen die Adresse).</summary>
    public string Label => string.IsNullOrWhiteSpace(Printer.Name) ? Printer.Address : Printer.Name;

    /// <summary>Art und Auflösung, z. B. „Netzwerk · 203 dpi“.</summary>
    public string Detail => string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Page_PrinterDetail, MainWindow.KindLabel(Printer.Kind), Printer.Dpi);
}
