// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Catalog;

/// <summary>Woher ein Eintrag des Etikettenkatalogs kommt.</summary>
public enum StockSource
{
    /// <summary>Mit Plakette geliefert (generische Einträge, nur lesen).</summary>
    BuiltIn,
    /// <summary>Firmenkatalog (Richtlinie <c>catalog.company</c>, nur lesen).</summary>
    Company,
    /// <summary>Eigene Einträge des Benutzers (bearbeitbar).</summary>
    User,
}

/// <summary>
/// Ein Eintrag des Etikettenkatalogs (E7, Kapitel 14 OB-111 … OB-157): Etikettenmaße, Material, Papier, Seitenlayout
/// (mehrbahnig, Bögen) und Eckenradien, dazu Angaben zum Material (Familie, Hersteller, Artikelnummer, Beschreibung,
/// Autor). Alle Längen in Millimetern; <see cref="Unit"/> ist nur die Einheit der Anzeige.
/// </summary>
/// <remarks>
/// Die Angaben unter <see cref="Printer"/>, <see cref="Background"/> und <see cref="Inventory"/> werden gespeichert und
/// angezeigt, aber beim Übernehmen nicht ausgewertet (wie in den Vorbildern ungenutzt); unbekannte Felder bleiben in
/// <see cref="Extra"/> erhalten.
/// </remarks>
public sealed class LabelStock
{
    /// <summary>Kennung, eindeutig im Katalog (eingebaute beginnen mit „plakette.“).</summary>
    public string Id { get; set; } = "";

    /// <summary>Name; leer = aus den Maßen („100 × 50 mm“). Eindeutig je Familie und Hersteller (OB-152).</summary>
    public string Name { get; set; } = "";

    /// <summary>Materialfamilie bzw. Art (OB-116); eingebaute Schlüssel wie „roll“, „lab“, „sheetA4“ werden übersetzt.</summary>
    public string Family { get; set; } = "";

    /// <summary>Hersteller bzw. Lieferant (Baum nach Hersteller, UI-809); leer = ohne.</summary>
    public string Manufacturer { get; set; } = "";

    /// <summary>Artikelnummer des Materials (OB-119); leer = keine.</summary>
    public string PartNumber { get; set; } = "";

    /// <summary>Titel (OB-120); leer = keiner.</summary>
    public string Title { get; set; } = "";

    /// <summary>Beschreibung (OB-121).</summary>
    public string Description { get; set; } = "";

    /// <summary>Autor (OB-122).</summary>
    public string Author { get; set; } = "";

    /// <summary>Merkmale (OB-118), z. B. „tube“, „freezer“, „directThermal“; eingebaute Schlüssel werden übersetzt.</summary>
    public List<string>? Flags { get; set; }

    /// <summary>Einheit, in der der Eintrag angezeigt wird (OB-123); die Werte stehen immer in mm.</summary>
    public DisplayUnit Unit { get; set; } = DisplayUnit.Millimeter;

    /// <summary>Breite eines Etiketts in mm (OB-128).</summary>
    public double WidthMm { get; set; } = 100;

    /// <summary>Höhe eines Etiketts in mm (OB-128).</summary>
    public double HeightMm { get; set; } = 50;

    /// <summary>Materialart (Lücke, Endlos, Schwarzmarke).</summary>
    public MediaType Media { get; set; } = MediaType.Gap;

    /// <summary>Empfohlene Auflösung in dpi; null = jede (das Etikett behält seine).</summary>
    public int? Dpi { get; set; }

    /// <summary>Rolle oder Blatt (OB-125).</summary>
    public PaperKind Paper { get; set; } = PaperKind.Roll;

    /// <summary>Name des Papierformats (OB-124), z. B. „A4“; null = benutzerdefiniert.</summary>
    public string? PaperFormat { get; set; }

    /// <summary>Seitenbreite in mm (Blatt, OB-126); null = aus dem Layout.</summary>
    public double? PaperWidthMm { get; set; }

    /// <summary>Seitenhöhe in mm (Blatt, OB-126); null = aus dem Layout.</summary>
    public double? PaperHeightMm { get; set; }

    /// <summary>Ausrichtung des Mediums (OB-127).</summary>
    public PaperOrientation Orientation { get; set; } = PaperOrientation.Portrait;

    /// <summary>Linker Rand bzw. Versatz des ersten Etiketts in mm (OB-129).</summary>
    public double MarginLeftMm { get; set; }

    /// <summary>Oberer Rand in mm (OB-129).</summary>
    public double MarginTopMm { get; set; }

    /// <summary>Rechter Rand in mm (Rolle; beim Blatt berechnet).</summary>
    public double MarginRightMm { get; set; }

    /// <summary>Unterer Rand in mm (Rolle; beim Blatt berechnet).</summary>
    public double MarginBottomMm { get; set; }

    /// <summary>Etiketten nebeneinander (OB-130, 1 … 100).</summary>
    public int Columns { get; set; } = 1;

    /// <summary>Etiketten untereinander (OB-130, 1 … 100).</summary>
    public int Rows { get; set; } = 1;

    /// <summary>Waagerechter Abstand zwischen den Etiketten in mm (OB-131).</summary>
    public double HorizontalGapMm { get; set; }

    /// <summary>Senkrechter Abstand in mm (OB-131).</summary>
    public double VerticalGapMm { get; set; }

    /// <summary>Eckenradius waagerecht in mm (OB-132, höchstens halbe Breite).</summary>
    public double CornerRadiusXMm { get; set; }

    /// <summary>Eckenradius senkrecht in mm (OB-132, höchstens halbe Höhe).</summary>
    public double CornerRadiusYMm { get; set; }

    /// <summary>Füllreihenfolge (OB-141).</summary>
    public LayoutOrder Order { get; set; } = LayoutOrder.Horizontal;

    /// <summary>Ecke des ersten Etiketts (OB-141).</summary>
    public LayoutCorner StartCorner { get; set; } = LayoutCorner.TopLeft;

    /// <summary>Um 180° gedreht drucken (OB-150).</summary>
    public bool Rotate180 { get; set; }

    /// <summary>Druckversatz nach rechts in mm (OB-151, <c>^LH</c>); null = keiner.</summary>
    public double? PrintOffsetXMm { get; set; }

    /// <summary>Druckversatz nach unten in mm (OB-151); null = keiner.</summary>
    public double? PrintOffsetYMm { get; set; }

    /// <summary>Angaben zum Drucker (OB-134 … OB-140); gespeichert, nicht ausgewertet. null = keine.</summary>
    public StockPrinterHints? Printer { get; set; }

    /// <summary>Hintergrundbild (OB-142 … OB-147); gespeichert, nicht ausgewertet. null = keins.</summary>
    public StockBackground? Background { get; set; }

    /// <summary>Lagerbestand (OB-148, OB-149); gespeichert, nicht ausgewertet. null = keiner.</summary>
    public StockInventory? Inventory { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Herkunft (beim Laden gesetzt, nicht gespeichert).</summary>
    [JsonIgnore]
    public StockSource Source { get; set; } = StockSource.User;

    /// <summary>Der angezeigte Name: <see cref="Name"/> oder die Maße in der Einheit des Eintrags.</summary>
    [JsonIgnore]
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name.Trim()
        : LabelsPerPage > 1 ? string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Stock_SizeAcross, SizeText(CultureInfo.CurrentCulture), Math.Max(1, Columns), Math.Max(1, Rows))
        : SizeText(CultureInfo.CurrentCulture);

    /// <summary>Die Maße eines Etiketts, z. B. „100 × 50 mm“ bzw. „4 × 6 Zoll“.</summary>
    public string SizeText(CultureInfo culture) => string.Format(culture, CatalogStrings.Catalog_Stock_Size,
        DisplayUnits.Format(WidthMm, Unit, Dpi ?? 203, culture), DisplayUnits.Format(HeightMm, Unit, Dpi ?? 203, culture), DisplayUnits.Symbol(Unit));

    /// <summary>Etiketten je Seite bzw. Reihe (nebeneinander × untereinander).</summary>
    [JsonIgnore]
    public int LabelsPerPage => Math.Max(1, Columns) * Math.Max(1, Rows);

    /// <summary>Tiefe Kopie (über JSON, mit allen unbekannten Feldern); die Herkunft bleibt.</summary>
    public LabelStock Clone()
    {
        var copy = JsonSerializer.Deserialize<LabelStock>(JsonSerializer.Serialize(this, StockCatalogFile.Options), StockCatalogFile.Options)!;
        copy.Source = Source;
        return copy;
    }
}

/// <summary>Drucker-Angaben eines Katalogeintrags (OB-134 … OB-140); werden gespeichert, aber nicht ausgewertet.</summary>
public sealed class StockPrinterHints
{
    /// <summary>Druckertreiber (OB-134).</summary>
    public string? Driver { get; set; }

    /// <summary>Druckergerät (OB-135).</summary>
    public string? Device { get; set; }

    /// <summary>Anschluss bzw. Druckausgang (OB-136).</summary>
    public string? Port { get; set; }

    /// <summary>Standard-Druckmenge (OB-137); null = keine.</summary>
    public int? DefaultQuantity { get; set; }

    /// <summary>Ist Standarddrucker (OB-138).</summary>
    public bool IsDefaultPrinter { get; set; }

    /// <summary>Druckereinstellungen als Base64 (OB-139), undurchsichtig; null = keine.</summary>
    public string? Settings { get; set; }

    /// <summary>Druckseiten (OB-140); null = alle.</summary>
    public string? Pages { get; set; }

    /// <summary>Unbekannte Felder.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Hintergrundbild eines Katalogeintrags (OB-142 … OB-147); wird gespeichert, aber nicht ausgewertet.</summary>
public sealed class StockBackground
{
    /// <summary>Bild einbetten (OB-143).</summary>
    public bool Embed { get; set; }

    /// <summary>Bild mitdrucken (OB-144).</summary>
    public bool Print { get; set; }

    /// <summary>Lage des Bildes (OB-145).</summary>
    public BackgroundFit Fit { get; set; } = BackgroundFit.Stretch;

    /// <summary>Pfad des Bildes (OB-146); null = keiner.</summary>
    public string? Path { get; set; }

    /// <summary>Bilddaten als Base64 (OB-146); null = keine.</summary>
    public string? Data { get; set; }

    /// <summary>Drehung in Grad (OB-147).</summary>
    public int Rotation { get; set; }

    /// <summary>Unbekannte Felder.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Lagerbestand eines Katalogeintrags (OB-148, OB-149); wird gespeichert, aber nicht ausgewertet.</summary>
public sealed class StockInventory
{
    /// <summary>Etiketten auf einer Rolle (OB-148); null = unbekannt.</summary>
    public int? LabelsPerRoll { get; set; }

    /// <summary>Mindestmenge (OB-149); null = keine.</summary>
    public int? MinimumQuantity { get; set; }

    /// <summary>Aktion beim Erreichen der Mindestmenge (OB-149), frei.</summary>
    public string? Action { get; set; }

    /// <summary>Text der Aktion (OB-149).</summary>
    public string? ActionText { get; set; }

    /// <summary>Unbekannte Felder.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
