// SPDX-License-Identifier: MIT
namespace Plakette.Import.NiceLabel.Model;

/// <summary>Öffentlicher Teil eines Win32-DEVMODE. Der treiberprivate Teil bleibt opak.</summary>
public sealed class DevModeInfo
{
    /// <summary>Quelle: DEVMODEW (nlbl) oder DEVMODEA (lbl).</summary>
    public bool IsUnicode { get; set; } = true;
    /// <summary>dmDeviceName.</summary>
    public string? DeviceName { get; set; }
    /// <summary>dmSpecVersion.</summary>
    public int SpecVersion { get; set; }
    /// <summary>dmDriverVersion.</summary>
    public int DriverVersion { get; set; }
    /// <summary>dmSize.</summary>
    public int Size { get; set; }
    /// <summary>dmDriverExtra (Länge des opaken Treiberteils).</summary>
    public int DriverExtra { get; set; }
    /// <summary>dmFields.</summary>
    public uint Fields { get; set; }
    /// <summary>dmOrientation (1 hoch, 2 quer).</summary>
    public int? Orientation { get; set; }
    /// <summary>dmPaperSize.</summary>
    public int? PaperSize { get; set; }
    /// <summary>dmPaperLength in 0,1 mm.</summary>
    public int? PaperLength { get; set; }
    /// <summary>dmPaperWidth in 0,1 mm.</summary>
    public int? PaperWidth { get; set; }
    /// <summary>dmScale.</summary>
    public int? Scale { get; set; }
    /// <summary>dmCopies.</summary>
    public int? Copies { get; set; }
    /// <summary>dmDefaultSource.</summary>
    public int? DefaultSource { get; set; }
    /// <summary>dmPrintQuality (positiv = dpi).</summary>
    public int? PrintQuality { get; set; }
    /// <summary>dmYResolution.</summary>
    public int? YResolution { get; set; }
    /// <summary>dmColor.</summary>
    public int? Color { get; set; }
    /// <summary>dmDuplex.</summary>
    public int? Duplex { get; set; }
    /// <summary>dmCollate.</summary>
    public int? Collate { get; set; }
    /// <summary>dmFormName.</summary>
    public string? FormName { get; set; }
    /// <summary>dmMediaType.</summary>
    public int? MediaType { get; set; }
    /// <summary>dmDitherType.</summary>
    public int? DitherType { get; set; }
    /// <summary>Abgeleitete Auflösung in dpi (horizontal), falls erkennbar.</summary>
    public int? DpiX { get; set; }
    /// <summary>Abgeleitete Auflösung in dpi (vertikal), falls erkennbar.</summary>
    public int? DpiY { get; set; }
}

/// <summary>Drucker eines Druckszenarios.</summary>
public sealed class Printer
{
    /// <summary>Windows-Druckername.</summary>
    public string? Name { get; set; }
    /// <summary>Treibername.</summary>
    public string? DriverName { get; set; }
    /// <summary>Gespeicherter Name beim Laden.</summary>
    public string? LoadedName { get; set; }
    /// <summary>Gespeicherter Treibername beim Laden.</summary>
    public string? LoadedDriverName { get; set; }
    /// <summary>DEVMODE (opak, vollständig).</summary>
    public BinaryBlob? DevModeBuffer { get; set; }
    /// <summary>Gespeicherter DEVMODE beim Laden (opak).</summary>
    public BinaryBlob? LoadedDevModeBuffer { get; set; }
    /// <summary>Öffentlicher Teil des DEVMODE.</summary>
    public DevModeInfo? DevMode { get; set; }
    /// <summary>Treiber-Standards verwenden.</summary>
    public bool UseDefaultPrinterSettings { get; set; }
    /// <summary>Erweiterte Treiberschnittstelle.</summary>
    public bool UseAdvancedInterface { get; set; } = true;
    /// <summary>Grafiken zusammenfassen.</summary>
    public bool MergeGraphicsObjects { get; set; }
    /// <summary>Art des Zusammenfassens.</summary>
    public MergeGraphicsObjectsType MergeGraphicsObjectsType { get; set; }
    /// <summary>Normal- oder Recall-Druck.</summary>
    public PrintType PrintType { get; set; }
    /// <summary>Speicherort Store/Recall.</summary>
    public string? StoreVariant { get; set; }
    /// <summary>Auflösung aus DEVMODE oder Druckername (dpi).</summary>
    public int? Dpi { get; set; }
    /// <summary>Herkunft von <see cref="Dpi"/>: „devmode“ oder „name“.</summary>
    public string? DpiSource { get; set; }
}

/// <summary>Schneidwerk.</summary>
public sealed class CutterDefinition
{
    /// <summary>Aktiv.</summary>
    public bool Enabled { get; set; }
    /// <summary>Wann geschnitten wird.</summary>
    public CutterProcessingType CutterProcessingType { get; set; } = CutterProcessingType.AtEndOfPrintJob;
    /// <summary>Alle n Etiketten.</summary>
    public int NumberOfLabelsToCutBy { get; set; } = 1;
    /// <summary>Bedingung (Datenquelle).</summary>
    public DataValue? CutterCondition { get; set; }
    /// <summary>Weitere Verweise.</summary>
    public List<Ref> References { get; set; } = [];
}

/// <summary>Druckszenario (Druckerbindung).</summary>
public sealed class PrintScenario
{
    /// <summary>Id.</summary>
    public Guid Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Drucker.</summary>
    public Printer? Printer { get; set; }
    /// <summary>Schneidwerk.</summary>
    public CutterDefinition? Cutter { get; set; }
    /// <summary>180°-Drehung.</summary>
    public PrintRotationType PrintRotation { get; set; }
    /// <summary>Gleiche Etiketten als Kopien.</summary>
    public bool OptimizeSameCopies { get; set; } = true;
    /// <summary>Auch Rückseite drucken.</summary>
    public bool PrintAlsoOnBackside { get; set; }
    /// <summary>Rückseite drehen.</summary>
    public bool RotateBacksidePrint { get; set; }
    /// <summary>Doppelseitig.</summary>
    public bool IsDoublesidedPrint { get; set; }
    /// <summary>Druck in Datei.</summary>
    public string? OutputFileName { get; set; }
    /// <summary>An Datei anhängen.</summary>
    public bool AppendOutputFile { get; set; }
    /// <summary>Auftragsname.</summary>
    public string? PrintJobName { get; set; }
    /// <summary>Standarddrucker.</summary>
    public bool UseDefaultPrinter { get; set; }
    /// <summary>Synchroner Druck.</summary>
    public bool IsSynchronizedPrint { get; set; }
    /// <summary>Schriftersatz verhindern.</summary>
    public bool PreventFontReplacement { get; set; }
    /// <summary>Store/Recall: nur interne Variablenelemente.</summary>
    public bool AllowOnlyInternalVariableElementsForExport { get; set; } = true;
    /// <summary>Datensatzauswahl je Datenbank.</summary>
    public List<StructureNode> DataSetUsages { get; set; } = [];
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}
