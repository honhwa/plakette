// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel.Model;

/// <summary>Papierformat.</summary>
public sealed class PaperDetails
{
    /// <summary>Id (DMPAPER_*, 256 = benutzerdefiniert).</summary>
    public int Id { get; set; }
    /// <summary>Name.</summary>
    public string? Name { get; set; }
    /// <summary>Epson-Sonderfall.</summary>
    public bool IsCustomEpsonPaper { get; set; }
}

/// <summary>Medium. Längen in µm.</summary>
public sealed class Media
{
    /// <summary>Rolle oder Blatt.</summary>
    public MediaType Type { get; set; } = MediaType.Roll;
    /// <summary>Veraltetes Papierformat.</summary>
    public int? PaperFormat { get; set; }
    /// <summary>Papierformat.</summary>
    public PaperDetails? Paper { get; set; }
    /// <summary>Seitenbreite.</summary>
    public double Width { get; set; }
    /// <summary>Seitenhöhe.</summary>
    public double Height { get; set; }
    /// <summary>1 = Hochformat, 2 = Querformat.</summary>
    public int Orientation { get; set; } = 1;
    /// <summary>Variable Etikettenhöhe.</summary>
    public bool IsVariableLabelSizeEnabled { get; set; }
    /// <summary>Abstand bei variabler Höhe.</summary>
    public double VariableLabelSizeOffset { get; set; }
    /// <summary>Anzeigeeinheit.</summary>
    public MeasurementUnit MediaUnit { get; set; } = MeasurementUnit.Centimeter;
    /// <summary>RFID-Tag.</summary>
    public RfidTag? Rfid { get; set; }
    /// <summary>Epson-Medientyp.</summary>
    public int EpsonMediaTypeId { get; set; }
    /// <summary>Epson randlos.</summary>
    public bool IsEpsonBorderlessPrintingEnabled { get; set; }
}

/// <summary>Seitenlayout. Längen in µm.</summary>
public sealed class PageLayout
{
    /// <summary>Originaltyp (SingleFormatLayout/WebFormatLayout).</summary>
    public string TypeName { get; set; } = "SingleFormatLayout";
    /// <summary>Etikettenbreite.</summary>
    public double ElementWidth { get; set; }
    /// <summary>Etikettenhöhe.</summary>
    public double ElementHeight { get; set; }
    /// <summary>Linker Rand.</summary>
    public double HorizontalOffset { get; set; }
    /// <summary>Oberer Rand.</summary>
    public double VerticalOffset { get; set; }
    /// <summary>Eckenradius horizontal.</summary>
    public double HorizontalRadius { get; set; }
    /// <summary>Eckenradius vertikal.</summary>
    public double VerticalRadius { get; set; }
    /// <summary>Etikettenvorlage.</summary>
    public string? StockName { get; set; }
    /// <summary>Korrektur horizontal.</summary>
    public double HorizontalCorrection { get; set; }
    /// <summary>Korrektur vertikal.</summary>
    public double VerticalCorrection { get; set; }
    /// <summary>Etiketten nebeneinander.</summary>
    public int HorizontalCount { get; set; } = 1;
    /// <summary>Etiketten untereinander.</summary>
    public int VerticalCount { get; set; } = 1;
    /// <summary>Abstand horizontal.</summary>
    public double HorizontalGap { get; set; }
    /// <summary>Abstand vertikal.</summary>
    public double VerticalGap { get; set; }
    /// <summary>Verarbeitungsreihenfolge (Flags Horizontal=1, Vertical=2, Top=4, Bottom=8, Left=16, Right=32).</summary>
    public int WebSettings { get; set; } = 1 | 4 | 16;
}

/// <summary>Etikettenfläche (Vorder-/Rückseite, Kopf/Rumpf/Fuß).</summary>
public sealed class DocumentDesign
{
    /// <summary>Id.</summary>
    public Guid Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Typ laut Datei.</summary>
    public FormatType Type { get; set; } = FormatType.Main;
    /// <summary>Wirksamer Typ (0 = Unknown gilt als Main).</summary>
    public FormatType EffectiveType => Type == FormatType.Unknown ? FormatType.Main : Type;
    /// <summary>Breite (µm).</summary>
    public double Width { get; set; }
    /// <summary>Höhe (µm).</summary>
    public double Height { get; set; }
    /// <summary>Vertikale Ausrichtung bei variabler Höhe.</summary>
    public DocumentVerticalAlignment VerticalAlignment { get; set; }
    /// <summary>Unklar.</summary>
    public bool WireMark { get; set; }
    /// <summary>Ebenen.</summary>
    public List<LayerItem> Layers { get; set; } = [];
    /// <summary>Objekte (flach, Gruppen über <see cref="Label.Groups"/>).</summary>
    public List<LabelItem> Items { get; set; } = [];
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}

/// <summary>Eigener ZPL-Code vor bzw. nach dem Etikett (nur Text, nie ausgeführt).</summary>
public sealed class ZplScript
{
    /// <summary>Aktiv.</summary>
    public bool Enabled { get; set; }
    /// <summary>ZPL-Text.</summary>
    public string? Script { get; set; }
}

/// <summary>Dokumenteigenschaften.</summary>
public sealed class DocumentProperties
{
    /// <summary>Autor.</summary>
    public string? Author { get; set; }
    /// <summary>Kommentar.</summary>
    public string? Comments { get; set; }
    /// <summary>Version.</summary>
    public string? Version { get; set; }
    /// <summary>Titel (.lbl).</summary>
    public string? Title { get; set; }
}

/// <summary>Etikett (Format-Dokument).</summary>
public sealed class Label
{
    /// <summary>Id.</summary>
    public Guid Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Beschreibung (Tab „Info“).</summary>
    public string? Description { get; set; }
    /// <summary>Name des Container-Eintrags.</summary>
    public string EntryName { get; set; } = "";
    /// <summary>Medium.</summary>
    public Media Media { get; set; } = new();
    /// <summary>Layout.</summary>
    public PageLayout PageLayout { get; set; } = new();
    /// <summary>Flächen.</summary>
    public List<DocumentDesign> Designs { get; set; } = [];
    /// <summary>Hintergrund.</summary>
    public BackgroundItem? Background { get; set; }
    /// <summary>Gruppen.</summary>
    public List<GroupItem> Groups { get; set; } = [];
    /// <summary>Druckszenarien (Drucker, Schneidwerk).</summary>
    public List<PrintScenario> PrintScenarios { get; set; } = [];
    /// <summary>Datenquellen auf Format-Ebene (bei .nlbl meist leer, sie liegen im Manifest).</summary>
    public DataSourceCatalog DataSources { get; set; } = new();
    /// <summary>Dokumenteigenschaften.</summary>
    public DocumentProperties? DocumentProperties { get; set; }
    /// <summary>Originaler Speicherpfad.</summary>
    public string? OriginalFileName { get; set; }
    /// <summary>Speicherzeitpunkt (aus OLE-Datum, lokale Zeit).</summary>
    public DateTime? OriginalTimeStamp { get; set; }
    /// <summary>Skriptsprache des Etiketts.</summary>
    public ScriptType ScriptType { get; set; }
    /// <summary>Druckformular verwenden.</summary>
    public bool UseFormForPrinting { get; set; }
    /// <summary>Store/Recall-Druckformular.</summary>
    public bool UseStoreRecallPrintForm { get; set; }
    /// <summary>Druckformular.</summary>
    public StructureNode? FormForPrintingReference { get; set; }
    /// <summary>ZPL vor dem Etikett.</summary>
    public ZplScript? HeaderZpl { get; set; }
    /// <summary>ZPL nach dem Etikett.</summary>
    public ZplScript? FooterZpl { get; set; }
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}
