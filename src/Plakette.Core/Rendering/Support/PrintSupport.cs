// SPDX-License-Identifier: MIT
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;

namespace Plakette.Core.Rendering;

/// <summary>
/// Was der Druck vom Etikett (Einrichtung, Seiten) schon umsetzt. Wie bei <see cref="RenderSupport"/>: jede Einstellung, die
/// hier nicht eingetragen ist, muss ihren Standardwert haben – sonst bricht der Druck mit „wird in dieser Version noch nicht
/// gedruckt“ ab, statt sie still wegzulassen. B10 und B17 tragen ein, was sie umsetzen.
/// </summary>
internal static class PrintSupport
{
    /// <summary>
    /// Einstellungen von <see cref="LabelSetup"/>, die der Druck umsetzt oder die den Ausdruck nicht ändern (Anzeigeeinheit,
    /// gebundener Drucker, Druck-in-Datei-Vorgaben werden von der Oberfläche ausgewertet). Seit B10 auch Druckmodus,
    /// Schneidwerk, Seitenlayout, variable Länge, eigene ZPL und Store/Recall (ZplWriter.Job.cs).
    /// </summary>
    private static readonly string[] s_setup =
    [
        "widthMm",
        "heightMm",
        "dpi",
        "media",
        "darkness",
        "speedIps",
        "rotate180",
        "offsetXMm",
        "offsetYMm",
        "displayUnit",
        "printer",
        "print",
        // B7: Hintergrundbild (mitdrucken) als Grafik, Farbe des Materials nur im Designer
        "background",
        // B10: Ersatzdrucker wählt nur den Drucker
        "alternativePrinters",
        // B11: Seitenlayout – außerhalb von ZPL und Raster geprüft je Eigenschaft (s_layout)
        "layout",
    ];

    /// <summary>
    /// Eigenschaften des Seitenlayouts, die den Ausdruck nicht ändern (B11: Eckenradien sind nur Darstellung im
    /// Designer). Mehrere Etiketten nebeneinander/untereinander, Abstände und Ränder druckt B10 (ZPL) bzw. B17 (Raster).
    /// </summary>
    private static readonly string[] s_layout =
    [
        "cornerRadiusXMm",
        "cornerRadiusYMm",
    ];

    /// <summary>Optionen des Auftrags, die den Ausdruck nicht ändern.</summary>
    private static readonly string[] s_print =
    [
        "sendIdenticalAsCopies",
        "mergeGraphics",
        "jobName",
        "outputFile",
        "appendToFile",
        "synchronous",
        "abortOnFontSubstitution",
        // B19: Stapeldruck mit Kopf- und Fußetikett (ZplWriter.Batch.cs)
        "batch",
    ];

    /// <summary>
    /// Die Einstellungen des ersten Etiketts, die der Druck noch nicht umsetzt, als JSON-Pfad relativ zum Etikett
    /// (z. B. <c>setup.cutter</c>, <c>pages</c>); leer = alles wird gedruckt.
    /// </summary>
    public static IReadOnlyList<string> Unsupported(LabelDocument document) => Unsupported(document, PrinterLanguage.Zpl);

    /// <summary>
    /// Wie <see cref="Unsupported(LabelDocument)"/> für eine bestimmte Druckersprache (B17, Spezifikation 0.3 §4.3): Was über die
    /// Grundliste hinaus umgesetzt ist, steht in der Beschreibung der Sprache (<see cref="PrinterLanguageInfo.Support"/>);
    /// „ZPL als ganze Grafik“ hat nur die Grundliste. Eine Bindung an eine Sprache, die diese Plakette nicht kennt oder noch
    /// nicht druckt, meldet <c>setup.printer.language</c>; Werte, die die Sprache nicht kann, meldet ihr
    /// <see cref="LanguageSupport.CheckValue"/>.
    /// </summary>
    public static IReadOnlyList<string> Unsupported(LabelDocument document, PrinterLanguage language)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new List<string>();
        var label = document.PrimaryLabel;
        var info = PrinterLanguageCatalog.Find(language);
        // B17: ZPL als ganze Grafik (ZplGraphicWriter) hat nur die Grundliste
        var support = info is null || label.Setup?.Printer?.WholeLabelAsGraphic == true && language == PrinterLanguage.Zpl
            ? LanguageSupport.Basic
            : info.Support;
        if (label.Setup is { } setup)
        {
            string[] setupList = [.. s_setup, .. support.Setup];
            string[] printList = [.. s_print, .. support.Print];
            if (RenderSupport.FirstUnsupported(setup, [], setupList) is { } property) result.Add("setup." + property);
            if (setup.Print is { } print && RenderSupport.FirstUnsupported(print, [], printList) is { } option)
                result.Add("setup.print." + option);
            // §4.1: unbekannte (spätere Version) oder noch nicht gedruckte Sprache des Etiketts bzw. des Auftrags
            if (setup.Printer is { } printer && !PrinterLanguageCatalog.IsImplemented(printer.Language)) result.Add("setup.printer.language");
            else if (info is not { Implemented: true }) result.Add("setup.printer.language");
            if (!LanguageSupport.Covers(support.Layout) && setup.Layout is { } layout
                && RenderSupport.FirstUnsupported(layout, [], [.. s_layout, .. support.Layout]) is { } part)
                result.Add("setup.layout." + part);
            if (setupList.Contains("paper", StringComparer.Ordinal) && !LanguageSupport.Covers(support.Paper) && setup.Paper is { } paper
                && RenderSupport.FirstUnsupported(paper, [], [.. support.Paper]) is { } paperProperty)
                result.Add("setup.paper." + paperProperty);
            if (support.CheckValue?.Invoke(setup) is { } value) result.Add(value);
        }
        // B10: Rückseite mit Duplex, Kopf/Fuß mit Stapel oder variabler Länge (ZPL); B17: Rückseite des Rumpfs beim Raster;
        // andere Seiten mit Objekten fehlten sonst still
        bool planned = support.Pages == LanguagePages.Planned;
        var main = label.MainPage;
        var options = label.Setup?.Print;
        var back = support.Pages == LanguagePages.DuplexBack && options is { Duplex: not DuplexMode.None } ? BackPage(label) : null;
        foreach (var page in label.Pages ?? [])
        {
            if (page is null || ReferenceEquals(page, main) || ReferenceEquals(page, back)) continue;
            if (!(page.Items ?? []).Any(i => i is not null)) continue;
            bool printed = planned && page switch
            {
                { Role: PageRole.Body, Side: PageSide.Back } => options?.Duplex is DuplexMode.Duplex or DuplexMode.BackOnly,
                { Role: PageRole.Header or PageRole.Footer, Side: PageSide.Front } => options?.Batch is not null || label.Setup?.VariableLength is not null,
                _ => false,
            };
            if (!printed) result.Add("pages");
            else if (page.VerticalAlignment != ContentAlignment.None) result.Add("pages.verticalAlignment");
            // B19: Kopf- und Fußetikett eines Stapels haben die Größe des Etiketts (eine eigene Höhe nur beim Beleg)
            if (printed && page.Role is PageRole.Header or PageRole.Footer && label.Setup?.VariableLength is null && page.HeightMm is not null)
                result.Add("pages.heightMm");
        }
        if (back is not null && (back.HeightMm is not null || back.VerticalAlignment != ContentAlignment.None)) result.Add("pages");
        if (main.HeightMm is not null) result.Add("pages.heightMm");
        if (main.VerticalAlignment != ContentAlignment.None) result.Add("pages.verticalAlignment");
        return result.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Zusammenführung B10/B17: Einstellungen des Auftrags (<see cref="Printing.Jobs.JobSettings"/>), die nur der
    /// ZPL-Erzeuger mit Auftragsplanung umsetzt (Seiten, unbegrenzt, Sätze, übersprungene Etiketten, Store/Recall); in den
    /// anderen Sprachen und bei ZPL als ganze Grafik sind sie „noch nicht gedruckt“ statt still weggelassen.
    /// </summary>
    public static IReadOnlyList<string> UnsupportedJob(Printing.Jobs.JobSettings? settings)
    {
        var result = new List<string>();
        if (settings is null) return result;
        if (settings.Mode != Printing.Jobs.QuantityMode.Labels) result.Add("job.mode");
        if (settings.Sets != 1) result.Add("job.sets");
        if (settings.SkippedLabels != 0) result.Add("job.skippedLabels");
        if (settings.Store != Printing.Jobs.StoreMode.None) result.Add("job.store");
        return result;
    }

    /// <summary>B17: Die Rückseite des Rumpfs; null, wenn es keine gibt.</summary>
    internal static LabelPage? BackPage(LabelDefinition label) =>
        (label.Pages ?? []).FirstOrDefault(p => p is { Role: PageRole.Body, Side: PageSide.Back });
}
