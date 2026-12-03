// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.TestLabels;

namespace Plakette.UI.Printers;

/// <summary>
/// Das Testetikett der Seite Drucker (Spezifikation §9.3): das ICT-Baden-Testetikett aus
/// <see cref="TestLabelFormats"/>/<see cref="TestLabelDesigner"/> – je Format ein eigenes Layout mit Logo, Werbetext,
/// QR-Code und Fußzeile, dazu Rahmen am Druckbereich, Druckername, Sprache, dpi, Zeitpunkt, Umlaute und Code 128. Das
/// Format wählt der Benutzer auf der Druckerkarte (bei Brother P-touch das eingelegte Band, Vorgabe 12 mm; bei Brother QL
/// das Medium, Vorgabe 62-mm-Endlosband; beim Rasterdruck A4 bzw. Letter; sonst 50 × 25 mm).
/// </summary>
internal static class TestLabel
{
    /// <summary>
    /// Baut das Testetikett für <paramref name="printer"/> zum Zeitpunkt <paramref name="now"/>. <paramref name="tapeMm"/> ist
    /// bei Brother P-touch die Breite des eingelegten Bandes (null = 12 mm), <paramref name="formatKey"/> sonst das gewählte
    /// Format (<see cref="TestLabelFormat.Key"/>; null = Vorgabe).
    /// </summary>
    public static LabelDocument Create(PrinterDefinition printer, DateTimeOffset now, double? tapeMm = null, string? formatKey = null)
    {
        ArgumentNullException.ThrowIfNull(printer);
        var key = printer.Language == PrinterLanguage.BrotherPt ? TestLabelFormats.TapeKey(tapeMm ?? Core.Printing.Languages.BrotherPtMedia.TestLabelTapeMm) : formatKey;
        return TestLabelFormats.Create(printer, now, TestLabelFormats.Resolve(printer, key));
    }

    /// <summary>Der Auftrag: ein Etikett, eine Kopie, ohne Variablen (Argumente wie bei <see cref="Create"/>).</summary>
    public static PrintJob Job(PrinterDefinition printer, DateTimeOffset now, double? tapeMm = null, string? formatKey = null) =>
        new(Create(printer, now, tapeMm, formatKey), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
}
