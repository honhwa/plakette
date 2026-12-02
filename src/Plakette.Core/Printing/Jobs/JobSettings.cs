// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Printing.Jobs;

/// <summary>Wie die Menge eines Auftrags angegeben ist (Kapitel 14 DR-094 … DR-099).</summary>
public enum QuantityMode
{
    /// <summary>Anzahl verschiedener Etiketten (<see cref="PrintJob.Quantity"/>).</summary>
    Labels,
    /// <summary>Anzahl Seiten (nur bei mehreren Etiketten je Seite): die Menge ergibt sich aus den Plätzen der Seiten.</summary>
    Pages,
    /// <summary>Unbegrenzt: alle Datensätze bzw. bis ein Zähler seine Grenze erreicht, sonst die Höchstmenge des Druckers.</summary>
    Unlimited,
}

/// <summary>Was der Auftrag mit dem Format im Drucker tut (Store/Recall, Kapitel 14 DR-226 ff., IC-523).</summary>
public enum StoreMode
{
    /// <summary>Normal drucken (alles senden).</summary>
    None,
    /// <summary>Das Format im Drucker speichern (<c>^DF</c>), nichts drucken.</summary>
    Store,
    /// <summary>Das gespeicherte Format abrufen (<c>^XF</c>) und nur die Werte der variablen Felder senden.</summary>
    Recall,
}

/// <summary>
/// Druckereinstellungen nur für diesen Auftrag (Kapitel 14 DR-068, DR-065): sie ersetzen die Werte des Etiketts beim
/// Druck, werden aber nie im Etikett gespeichert. Null = Wert des Etiketts.
/// </summary>
public sealed record PrinterOverrides
{
    /// <summary>Schwärzung 0 … 30 (<c>~SD</c>).</summary>
    public int? Darkness { get; init; }

    /// <summary>Geschwindigkeit in Zoll je Sekunde (<c>^PR</c>).</summary>
    public int? SpeedIps { get; init; }

    /// <summary>Druckmodus (<c>^MM</c>).</summary>
    public PrintMode? PrintMode { get; init; }

    /// <summary>Druckkorrektur senkrecht in mm (<c>^LT</c>).</summary>
    public double? TopShiftMm { get; init; }

    /// <summary>Druckkorrektur waagerecht in mm (<c>^LS</c>).</summary>
    public double? LeftShiftMm { get; init; }

    /// <summary>Um 180° gedreht drucken.</summary>
    public bool? Rotate180 { get; init; }

    /// <summary>Materialart (<c>^MN</c>).</summary>
    public MediaType? Media { get; init; }

    /// <summary>Ist etwas gesetzt?</summary>
    public bool IsEmpty => Darkness is null && SpeedIps is null && PrintMode is null && TopShiftMm is null && LeftShiftMm is null && Rotate180 is null && Media is null;

    /// <summary>Setzt die Werte in die Einrichtung <paramref name="setup"/> (einer Kopie des Etiketts) ein.</summary>
    public void ApplyTo(LabelSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (Darkness is { } darkness) setup.Darkness = darkness;
        if (SpeedIps is { } speed) setup.SpeedIps = speed;
        if (PrintMode is { } mode) setup.PrintMode = mode;
        if (TopShiftMm is { } top) setup.TopShiftMm = top;
        if (LeftShiftMm is { } left) setup.LeftShiftMm = left;
        if (Rotate180 is { } rotate) setup.Rotate180 = rotate;
        if (Media is { } media) setup.Media = media;
    }
}

/// <summary>
/// Einstellungen eines Druckauftrags über Menge und Kopien hinaus (Druckdialog, Befehlszeile; Kapitel 14 DR-094 …
/// DR-105, FO-014 … FO-020): Mengenart, Sätze, übersprungene Etiketten, Store/Recall, Testdruck. Sie gelten nur für
/// diesen Auftrag und werden nie im Etikett gespeichert.
/// </summary>
public sealed record JobSettings
{
    /// <summary>Die Standardwerte (wie Plakette 0.1).</summary>
    public static JobSettings Default { get; } = new();

    /// <summary>Größte Zahl der Sätze.</summary>
    public const int MaxSets = 999;

    /// <summary>Größte Zahl übersprungener Etiketten (Plätze auf der ersten Seite).</summary>
    public const int MaxSkipped = 9_999;

    /// <summary>Mengenart.</summary>
    public QuantityMode Mode { get; init; } = QuantityMode.Labels;

    /// <summary>Anzahl Seiten bei <see cref="QuantityMode.Pages"/> (≥ 1).</summary>
    public int Pages { get; init; } = 1;

    /// <summary>Etikettensätze: die ganze Folge so oft wiederholen (A,A;B,B × 3, DR-104), ≥ 1.</summary>
    public int Sets { get; init; } = 1;

    /// <summary>Übersprungene Plätze am Anfang der ersten Seite (angebrochener Bogen, DR-102), ≥ 0.</summary>
    public int SkippedLabels { get; init; }

    /// <summary>Druckereinstellungen nur für diesen Auftrag; null = die des Etiketts.</summary>
    public PrinterOverrides? Overrides { get; init; }

    /// <summary>Store/Recall; <see cref="StoreMode.None"/> = normal (bzw. Recall, wenn das Etikett <c>print.recall</c> hat).</summary>
    public StoreMode Store { get; init; } = StoreMode.None;

    /// <summary>Speicherort für Store/Recall; null = aus <c>print.recall</c> bzw. RAM.</summary>
    public PrinterStorage? Storage { get; init; }

    /// <summary>Name des Formats im Drucker; null = aus <c>print.recall</c> bzw. aus dem Namen des Etiketts.</summary>
    public string? FormatName { get; init; }

    /// <summary>Testdruck (DR-014, UI-101): ein Etikett mit den Anfangswerten, Pflichtangaben werden nicht geprüft.</summary>
    public bool TestPrint { get; init; }

    /// <summary>Druck in Datei: an die Datei anhängen statt sie zu ersetzen (DR-113, DF-051).</summary>
    public bool AppendToFile { get; init; }

    /// <summary>Kopf/Fuß-Trennkommentare (<c>^FX HEADER</c> …) in die Ausgabe schreiben (Druck in Datei, DR-115).</summary>
    public bool SectionComments { get; init; }
}
