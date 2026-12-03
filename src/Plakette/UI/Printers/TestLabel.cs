// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.TestLabels;

namespace Plakette.UI.Printers;

/// <summary>
/// Das Testetikett der Seite Drucker (Spezifikation §9.3): das ICT-Baden-Testetikett aus
/// <see cref="TestLabelFormats"/>/<see cref="TestLabelDesigner"/> – je Format ein eigenes Layout mit Logo, Werbetext,
/// QR-Code und Fußzeile, dazu Rahmen am Druckbereich, Druckername, Sprache, dpi, Zeitpunkt, Umlaute und Code 128. Das
/// Format wählt der Benutzer auf der Druckerkarte; vorgewählt ist die gemerkte geladene Rolle, sonst bei Brother P-touch das
/// 12-mm-Band, bei Brother QL das 62-mm-Endlosband, beim Rasterdruck A4 bzw. Letter und sonst 50 × 25 mm
/// (<see cref="TestLabelFormats.Preferred"/>).
/// </summary>
internal static class TestLabel
{
    /// <summary>
    /// Baut das Testetikett für <paramref name="printer"/> zum Zeitpunkt <paramref name="now"/>. <paramref name="tapeMm"/> ist
    /// bei Brother P-touch die Breite des eingelegten Bandes, <paramref name="formatKey"/> sonst das gewählte Format
    /// (<see cref="TestLabelFormat.Key"/> oder <see cref="TestLabelFormats.LoadedKey"/>); null = die gemerkte geladene Rolle,
    /// sonst die Vorgabe (<see cref="TestLabelFormats.Preferred"/>).
    /// </summary>
    public static LabelDocument Create(PrinterDefinition printer, DateTimeOffset now, double? tapeMm = null, string? formatKey = null, bool branded = true)
    {
        ArgumentNullException.ThrowIfNull(printer);
        var key = printer.Language == PrinterLanguage.BrotherPt ? (tapeMm is { } mm ? TestLabelFormats.TapeKey(mm) : null) : formatKey;
        var format = key is null ? TestLabelFormats.Preferred(printer) : TestLabelFormats.Resolve(printer, key);
        return TestLabelFormats.Create(printer, now, format, branded);
    }

    /// <summary>Der Auftrag: ein Etikett, eine Kopie, ohne Variablen (Argumente wie bei <see cref="Create"/>).</summary>
    public static PrintJob Job(PrinterDefinition printer, DateTimeOffset now, double? tapeMm = null, string? formatKey = null, bool branded = true) =>
        new(Create(printer, now, tapeMm, formatKey, branded), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
}
