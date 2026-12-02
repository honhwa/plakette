// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>Wie das Etikettenmaterial erkannt wird (ZPL <c>^MN</c>).</summary>
public enum MediaType
{
    /// <summary>Einzeletiketten mit Lücke (<c>^MNY</c>).</summary>
    Gap,
    /// <summary>Endlosmaterial (<c>^MNN</c>).</summary>
    Continuous,
    /// <summary>Einzeletiketten mit Schwarzmarke (<c>^MNM</c>).</summary>
    BlackMark,
}

/// <summary>Anzeigeeinheit eines Etiketts im Designer (das Modell bleibt in mm).</summary>
public enum DisplayUnit
{
    /// <summary>Millimeter.</summary>
    Millimeter,
    /// <summary>Zentimeter.</summary>
    Centimeter,
    /// <summary>Zoll.</summary>
    Inch,
    /// <summary>Druckerpunkte.</summary>
    Dots,
    /// <summary>Bildschirmpixel bei 100 % (96 je Zoll, B11).</summary>
    Pixel,
    /// <summary>Typografischer Punkt (1/72 Zoll, B11).</summary>
    Point,
    /// <summary>Tausendstel Zoll (mil, B11).</summary>
    Mil,
}

/// <summary>Druckmodus nach dem Druck (ZPL <c>^MM</c>).</summary>
public enum PrintMode
{
    /// <summary>Abreißen (<c>^MMT</c>).</summary>
    TearOff,
    /// <summary>Abziehen/Spenden (<c>^MMP</c>).</summary>
    PeelOff,
    /// <summary>Schneiden (<c>^MMC</c>).</summary>
    Cutter,
    /// <summary>Verzögert schneiden (<c>^MMD</c>).</summary>
    DelayedCut,
    /// <summary>Aufwickeln/Rückspulen (<c>^MMR</c>).</summary>
    Rewind,
    /// <summary>Applikator (<c>^MMA</c>).</summary>
    Applicator,
    /// <summary>Kiosk (<c>^MMK</c>).</summary>
    Kiosk,
}

/// <summary>Reihenfolge, in der mehrere Etiketten je Seite bzw. Reihe gefüllt werden.</summary>
public enum LayoutOrder
{
    /// <summary>Erst waagerecht, dann die nächste Reihe.</summary>
    Horizontal,
    /// <summary>Erst senkrecht, dann die nächste Spalte.</summary>
    Vertical,
}

/// <summary>Ecke, an der das erste Etikett der Seite liegt.</summary>
public enum LayoutCorner
{
    /// <summary>Oben links.</summary>
    TopLeft,
    /// <summary>Oben rechts.</summary>
    TopRight,
    /// <summary>Unten links.</summary>
    BottomLeft,
    /// <summary>Unten rechts.</summary>
    BottomRight,
}

/// <summary>Art des Druckmaterials.</summary>
public enum PaperKind
{
    /// <summary>Rolle: die Seite ist so groß wie das Layout (Standard für Etikettendrucker).</summary>
    Roll,
    /// <summary>Blatt: feste Seitengröße (z. B. A4-Bogen).</summary>
    Sheet,
}

/// <summary>Ausrichtung des Blattes.</summary>
public enum PaperOrientation
{
    /// <summary>Hochformat.</summary>
    Portrait,
    /// <summary>Querformat.</summary>
    Landscape,
}

/// <summary>Wann das Schneidwerk schneidet.</summary>
public enum CutMode
{
    /// <summary>Am Ende des Druckauftrags.</summary>
    EndOfJob,
    /// <summary>Nach je <see cref="CutterSettings.Count"/> Etiketten.</summary>
    EveryN,
    /// <summary>Wenn sich der Wert von <see cref="CutterSettings.VariableName"/> ändert.</summary>
    OnVariableChange,
    /// <summary>Nach so vielen Etiketten, wie <see cref="CutterSettings.VariableName"/> sagt.</summary>
    VariableQuantity,
}

/// <summary>Wie ein Hintergrundbild in die Fläche kommt.</summary>
public enum BackgroundFit
{
    /// <summary>Zentriert in Originalgröße.</summary>
    Center,
    /// <summary>Proportional eingepasst.</summary>
    Fit,
    /// <summary>Gestreckt.</summary>
    Stretch,
    /// <summary>Gekachelt in Originalgröße, beginnend oben links (B7).</summary>
    Tile,
}

/// <summary>Druckersprache, für die das Etikett gedacht ist.</summary>
public enum PrinterLanguage
{
    /// <summary>ZPL (Zebra).</summary>
    Zpl,
    /// <summary>EPL2.</summary>
    Epl2,
    /// <summary>CPCL.</summary>
    Cpcl,
    /// <summary>TSPL.</summary>
    Tspl,
    /// <summary>DPL.</summary>
    Dpl,
    /// <summary>SBPL.</summary>
    Sbpl,
    /// <summary>Raster an einen Systemdrucker (Laser, Bogen).</summary>
    Raster,
    /// <summary>
    /// cab JScript (0.3, Spezifikation 0.3 §4.1). Die Schreibweise „Jscript“ ergibt den JSON-Namen „jscript“; neue Werte nur
    /// hinten mit fester Zahl anhängen.
    /// </summary>
    Jscript = 7,
    /// <summary>Brother QL-Raster (0.3, Spezifikation 0.3 §4.1); JSON-Name „brotherQl“.</summary>
    BrotherQl = 8,
    /// <summary>
    /// Brother P-touch-Raster (Nachtrag 0.3, Spezifikation 0.3 §7 C14) für den PT-P710BT; JSON-Name „brotherPt“.
    /// </summary>
    BrotherPt = 9,
}

/// <summary>Grafikobjekte zu einer Grafik zusammenfassen (weniger Druckdaten).</summary>
public enum GraphicMerge
{
    /// <summary>Nicht zusammenfassen.</summary>
    None,
    /// <summary>Alle Grafiken.</summary>
    All,
    /// <summary>Alle außer solchen mit Zählern.</summary>
    AllExceptCounters,
    /// <summary>Nur feste Grafikobjekte.</summary>
    FixedOnly,
}

/// <summary>Doppelseitiger Druck.</summary>
public enum DuplexMode
{
    /// <summary>Nur Vorderseite.</summary>
    None,
    /// <summary>Vorder- und Rückseite.</summary>
    Duplex,
    /// <summary>Nur Rückseite.</summary>
    BackOnly,
}

/// <summary>Speicherort im Drucker für Store/Recall.</summary>
public enum PrinterStorage
{
    /// <summary>RAM (<c>R:</c>).</summary>
    Ram,
    /// <summary>Flash (<c>E:</c>).</summary>
    Flash,
    /// <summary>Speicherkarte (<c>B:</c>).</summary>
    Card,
}

/// <summary>Art eines Stapels (Kopf- und Fußetiketten je Stapel).</summary>
public enum BatchMode
{
    /// <summary>Ganzer Druckauftrag ist ein Stapel.</summary>
    WholeJob,
    /// <summary>Feste Anzahl Etiketten je Stapel.</summary>
    FixedCount,
    /// <summary>Anzahl aus einer Variablen.</summary>
    VariableQuantity,
    /// <summary>Neuer Stapel, wenn sich eine Variable ändert.</summary>
    OnVariableChange,
}

/// <summary>Kompression der Grafikdaten von <c>^GFA</c> (B10).</summary>
public enum GraphicCompression
{
    /// <summary>Keine (Hex-Daten wie in Plakette 0.1).</summary>
    None,
    /// <summary>ASCII-Kompression der ZPL (Wiederholzeichen G–Y, g–z, Zeilenende „,“ und „!“, gleiche Zeile „:“).</summary>
    Acs,
    /// <summary>Z64: zlib-komprimiert, Base64 mit Prüfsumme (<c>:Z64:…:CRC</c>).</summary>
    Z64,
}

/// <summary>B19: Druckeraktion am Ende eines Stapels.</summary>
public enum BatchAction
{
    /// <summary>Keine.</summary>
    None,
    /// <summary>Drucker hält nach dem Stapel an, bis jemand Pause bzw. Vorschub drückt (ZPL <c>^PP</c>).</summary>
    Pause,
    /// <summary>Ein leeres Etikett vorschieben (Auswerfen, ZPL <c>^PH</c>).</summary>
    FeedBlank,
}

/// <summary>Größe, Auflösung, Material und Druckeinstellungen eines Etiketts.</summary>
public sealed class LabelSetup
{
    /// <summary>Kleinste Breite in mm.</summary>
    public const double MinWidthMm = 5;
    /// <summary>Größte Breite in mm.</summary>
    public const double MaxWidthMm = 400;
    /// <summary>Kleinste Höhe in mm.</summary>
    public const double MinHeightMm = 5;
    /// <summary>Größte Höhe in mm.</summary>
    public const double MaxHeightMm = 1000;

    /// <summary>Breite in mm (5 … 400).</summary>
    public double WidthMm { get; set; } = 100;

    /// <summary>Höhe in mm (5 … 1000); bei variabler Länge die Entwurfshöhe.</summary>
    public double HeightMm { get; set; } = 50;

    /// <summary>Auflösung: 203, 300 oder 600 dpi.</summary>
    public int Dpi { get; set; } = 203;

    /// <summary>Materialart (Lücke, Endlos, Schwarzmarke).</summary>
    public MediaType Media { get; set; } = MediaType.Gap;

    /// <summary>Schwärzung: null = Druckereinstellung, sonst 0 … 30 (<c>~SD</c>).</summary>
    public int? Darkness { get; set; }

    /// <summary>Druckgeschwindigkeit in Zoll je Sekunde: null = Druckereinstellung, sonst 1 … 14 (<c>^PR</c>).</summary>
    public int? SpeedIps { get; set; }

    /// <summary>Um 180° gedreht drucken (<c>^POI</c> statt <c>^PON</c>).</summary>
    public bool Rotate180 { get; set; }

    /// <summary>Verschiebung des Ursprungs nach rechts in mm (<c>^LH</c>, 0 … 50).</summary>
    public double OffsetXMm { get; set; }

    /// <summary>Verschiebung des Ursprungs nach unten in mm (<c>^LH</c>, 0 … 50).</summary>
    public double OffsetYMm { get; set; }

    /// <summary>Druckkorrektur senkrecht in mm (<c>^LT</c>, −15 … 15); null = Druckereinstellung.</summary>
    public double? TopShiftMm { get; set; }

    /// <summary>Druckkorrektur waagerecht in mm (<c>^LS</c>, −15 … 15); null = Druckereinstellung.</summary>
    public double? LeftShiftMm { get; set; }

    /// <summary>Anzeigeeinheit im Designer; null = Einstellung des Programms.</summary>
    public DisplayUnit? DisplayUnit { get; set; }

    /// <summary>Druckmodus (<c>^MM</c>); null = Druckereinstellung.</summary>
    public PrintMode? PrintMode { get; set; }

    /// <summary>Seitenlayout: mehrere Etiketten je Reihe/Seite, Abstände, Ränder, Eckenradien.</summary>
    public PageLayoutSettings Layout { get; set; } = new();

    /// <summary>Material: Rolle oder Blatt, Papierformat, Ausrichtung.</summary>
    public PaperSettings Paper { get; set; } = new();

    /// <summary>Variable Etikettlänge (Beleg, Endlos); null = feste Länge <see cref="HeightMm"/>.</summary>
    public VariableLengthSettings? VariableLength { get; set; }

    /// <summary>Schneidwerk; null = nicht schneiden.</summary>
    public CutterSettings? Cutter { get; set; }

    /// <summary>Hintergrund (Farbe, Bild); null = weiß, ohne Bild.</summary>
    public LabelBackground? Background { get; set; }

    /// <summary>Gebundener Drucker; null = Drucker des Programms (Plakette 0.1).</summary>
    public PrinterBinding? Printer { get; set; }

    /// <summary>Eigene ZPL-Befehle vor dem Etikett (nach <c>^XA</c>); null = keine.</summary>
    public CustomCode? ZplBefore { get; set; }

    /// <summary>Eigene ZPL-Befehle nach dem Etikett (vor <c>^XZ</c>); null = keine.</summary>
    public CustomCode? ZplAfter { get; set; }

    /// <summary>Optionen des Druckauftrags (Kopien, Store/Recall, Duplex, Stapel …).</summary>
    public PrintOptions Print { get; set; } = new();

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Weitere Druckerbindungen des Etiketts (B10, z. B. ein Ersatzdrucker): Plakette nimmt die erste, deren Drucker
    /// eingerichtet ist, wenn der Drucker aus <see cref="Printer"/> fehlt. Leer = keine.
    /// </summary>
    public List<PrinterBinding> AlternativePrinters { get; set; } = [];
}

/// <summary>Seitenlayout: Etiketten je Reihe und Spalte, Abstände, Ränder und Eckenradien.</summary>
public sealed class PageLayoutSettings
{
    /// <summary>Etiketten nebeneinander (≥ 1).</summary>
    public int Columns { get; set; } = 1;

    /// <summary>Etiketten untereinander je Seite (≥ 1).</summary>
    public int Rows { get; set; } = 1;

    /// <summary>Waagerechter Abstand zwischen Etiketten in mm (≥ 0).</summary>
    public double HorizontalGapMm { get; set; }

    /// <summary>Senkrechter Abstand zwischen Etiketten in mm (≥ 0).</summary>
    public double VerticalGapMm { get; set; }

    /// <summary>Linker Rand in mm (≥ 0).</summary>
    public double MarginLeftMm { get; set; }

    /// <summary>Oberer Rand in mm (≥ 0).</summary>
    public double MarginTopMm { get; set; }

    /// <summary>Rechter Rand in mm (nur Blatt; ergibt sich sonst aus der Seitenbreite).</summary>
    public double MarginRightMm { get; set; }

    /// <summary>Unterer Rand in mm (nur Blatt).</summary>
    public double MarginBottomMm { get; set; }

    /// <summary>Füllreihenfolge.</summary>
    public LayoutOrder Order { get; set; } = LayoutOrder.Horizontal;

    /// <summary>Ecke des ersten Etiketts.</summary>
    public LayoutCorner StartCorner { get; set; } = LayoutCorner.TopLeft;

    /// <summary>Eckenradius des Etiketts waagerecht in mm (≥ 0, Darstellung).</summary>
    public double CornerRadiusXMm { get; set; }

    /// <summary>Eckenradius des Etiketts senkrecht in mm (≥ 0, Darstellung).</summary>
    public double CornerRadiusYMm { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Material: Rolle oder Blatt mit Papierformat und Ausrichtung.</summary>
public sealed class PaperSettings
{
    /// <summary>Rolle oder Blatt.</summary>
    public PaperKind Kind { get; set; } = PaperKind.Roll;

    /// <summary>Name des Papierformats (z. B. „A4“, „Letter“); null = benutzerdefiniert.</summary>
    public string? FormatName { get; set; }

    /// <summary>Seitenbreite in mm (Blatt); null = aus dem Layout.</summary>
    public double? WidthMm { get; set; }

    /// <summary>Seitenhöhe in mm (Blatt); null = aus dem Layout.</summary>
    public double? HeightMm { get; set; }

    /// <summary>Ausrichtung.</summary>
    public PaperOrientation Orientation { get; set; } = PaperOrientation.Portrait;

    /// <summary>Medientyp eines Epson-Druckers; null = keiner.</summary>
    public string? EpsonMediaType { get; set; }

    /// <summary>Randloser Druck (Epson).</summary>
    public bool Borderless { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Variable Etikettlänge: Die Höhe folgt dem Inhalt (Beleg, Endlos).</summary>
public sealed class VariableLengthSettings
{
    /// <summary>Abstand vom untersten Objekt zur Unterkante in mm.</summary>
    public double BottomGapMm { get; set; } = 2;

    /// <summary>Zusätzlicher Vorschub vor dem Etikett in mm (Kopfversatz).</summary>
    public double HeadOffsetMm { get; set; }

    /// <summary>Zusätzlicher Vorschub nach dem Etikett in mm (Endversatz).</summary>
    public double TailOffsetMm { get; set; }

    /// <summary>Kleinste Länge in mm; null = keine.</summary>
    public double? MinHeightMm { get; set; }

    /// <summary>Größte Länge in mm; null = Höchstwert des Druckers.</summary>
    public double? MaxHeightMm { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Schneidwerk: wann geschnitten wird.</summary>
public sealed class CutterSettings
{
    /// <summary>Schnittmodus.</summary>
    public CutMode Mode { get; set; } = CutMode.EndOfJob;

    /// <summary>Etiketten je Schnitt bei <see cref="CutMode.EveryN"/> (≥ 1).</summary>
    public int Count { get; set; } = 1;

    /// <summary>Variable bei <see cref="CutMode.OnVariableChange"/> und <see cref="CutMode.VariableQuantity"/>.</summary>
    public string? VariableName { get; set; }

    /// <summary>Nur schneiden, wenn die Bedingung erfüllt ist; null = immer.</summary>
    public LabelCondition? Condition { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Nach dem letzten gedruckten Etikett immer schneiden (B10, auch bei „nach je N“ und Wertwechsel).</summary>
    public bool CutAfterLast { get; set; } = true;
}

/// <summary>Hintergrund des Etiketts.</summary>
public sealed class LabelBackground
{
    /// <summary>Hintergrundfarbe als <c>#RRGGBB</c>/<c>#AARRGGBB</c>; null = weiß.</summary>
    public string? Color { get; set; }

    /// <summary>Eingebettetes Bild als Base64; leer = verknüpft über <see cref="ImagePath"/>.</summary>
    public string ImageBase64 { get; set; } = "";

    /// <summary>Pfad eines verknüpften Bildes (relativ zum Etikett); null = keins.</summary>
    public string? ImagePath { get; set; }

    /// <summary>Kennung einer eingebetteten Datei in <see cref="LabelDocument.Assets"/>; null = keine.</summary>
    public string? AssetId { get; set; }

    /// <summary>Bild mitdrucken (sonst nur im Designer).</summary>
    public bool Print { get; set; }

    /// <summary>Lage des Bildes.</summary>
    public BackgroundFit Fit { get; set; } = BackgroundFit.Stretch;

    /// <summary>Drehung des Bildes in Grad (0, 90, 180, 270).</summary>
    public int Rotation { get; set; }

    /// <summary>Umwandlung in 1 Bit.</summary>
    public DitherMode DitherMode { get; set; } = DitherMode.FloydSteinberg;

    /// <summary>Schwelle (0 … 255).</summary>
    public int Threshold { get; set; } = 128;

    /// <summary>Waagerecht spiegeln.</summary>
    public bool MirrorHorizontal { get; set; }

    /// <summary>Senkrecht spiegeln.</summary>
    public bool MirrorVertical { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Seite der Bilddatei (TIFF, PDF), ab 1 (B7).</summary>
    public int Page { get; set; } = 1;

    /// <summary>Bild einfärben (jedes nicht weiße, nicht durchsichtige Pixel in <see cref="ImageColor"/>), wie beim Bildobjekt (B7).</summary>
    public bool Colorize { get; set; }

    /// <summary>Farbe beim Einfärben als <c>#RRGGBB</c>; null = schwarz (B7).</summary>
    public string? ImageColor { get; set; }
}

/// <summary>Drucker, an den das Etikett gebunden ist.</summary>
public sealed class PrinterBinding
{
    /// <summary>Kennung eines eingerichteten Druckers (Einstellungen); null = nach Name.</summary>
    public string? PrinterId { get; set; }

    /// <summary>Name des Druckers bzw. der Warteschlange beim Speichern; null = unbekannt.</summary>
    public string? PrinterName { get; set; }

    /// <summary>Treibername beim Speichern (nur Information); null = unbekannt.</summary>
    public string? DriverName { get; set; }

    /// <summary>Immer den Standarddrucker verwenden.</summary>
    public bool UseDefaultPrinter { get; set; }

    /// <summary>Gespeicherte Druckereinstellungen übergehen und die des Druckers nehmen.</summary>
    public bool IgnoreStoredSettings { get; set; }

    /// <summary>Druckersprache.</summary>
    public PrinterLanguage Language { get; set; } = PrinterLanguage.Zpl;

    /// <summary>
    /// Undurchsichtige Daten eines Druckertreibers (z. B. aus einem Import) als Base64; Plakette wertet sie nicht aus und
    /// gibt sie unverändert weiter. null = keine.
    /// </summary>
    public string? DriverData { get; set; }

    /// <summary>Herkunft bzw. Format von <see cref="DriverData"/> (frei, z. B. der Name des Import-Moduls); null = unbekannt.</summary>
    public string? DriverDataFormat { get; set; }

    /// <summary>
    /// B17: Das ganze Etikett als eine Grafik drucken statt mit Druckerelementen (Ersatz für den „Windows-Modus“ und die
    /// abgeschaltete erweiterte Druckerschnittstelle): immer genau die Vorschau, dafür mehr Daten und keine Druckerzähler.
    /// </summary>
    public bool WholeLabelAsGraphic { get; set; }

    /// <summary>Unbekannte Felder (z. B. Treibereinstellungen aus einem Import); bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Weitere Optionen des Druckszenarios (B10; Name → Wert, z. B. aus einem Import: erweiterte Treiberschnittstelle,
    /// Datensatzauswahl je Szenario). Plakette druckt treiberlos, wertet sie nicht aus und gibt sie unverändert weiter.
    /// </summary>
    public SortedDictionary<string, string> Options { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Eigene Druckerbefehle, die unverändert gesendet werden.</summary>
public sealed class CustomCode
{
    /// <summary>Eingeschaltet (ausgeschaltet bleibt der Text erhalten, wird aber nicht gesendet).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Die Befehle.</summary>
    public string Code { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Optionen des Druckauftrags.</summary>
public sealed class PrintOptions
{
    /// <summary>Gleiche Etiketten als Kopien senden (<c>^PQ</c>) statt mehrfach.</summary>
    public bool SendIdenticalAsCopies { get; set; } = true;

    /// <summary>Grafikobjekte zusammenfassen.</summary>
    public GraphicMerge MergeGraphics { get; set; } = GraphicMerge.None;

    /// <summary>Etikett im Drucker abrufen (Recall) statt es ganz zu senden; null = normal drucken.</summary>
    public RecallSettings? Recall { get; set; }

    /// <summary>Name des Druckauftrags in der Warteschlange; null = Standard.</summary>
    public string? JobName { get; set; }

    /// <summary>Druck in Datei: Zielpfad; null = an den Drucker.</summary>
    public string? OutputFile { get; set; }

    /// <summary>Druck in Datei: an die Datei anhängen.</summary>
    public bool AppendToFile { get; set; }

    /// <summary>Synchron drucken (auf das Ende des Auftrags warten).</summary>
    public bool Synchronous { get; set; }

    /// <summary>Druck abbrechen, wenn eine Schrift ersetzt werden müsste.</summary>
    public bool AbortOnFontSubstitution { get; set; }

    /// <summary>Doppelseitiger Druck.</summary>
    public DuplexMode Duplex { get; set; } = DuplexMode.None;

    /// <summary>Rückseite um 180° drehen.</summary>
    public bool RotateBack { get; set; }

    /// <summary>Stapeldruck mit Kopf- und Fußetikett; null = ohne.</summary>
    public BatchSettings? Batch { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Kompression der Grafiken (<c>^GFA</c>) im Auftrag (B10): keine, ASCII-Kompression oder Z64.</summary>
    public GraphicCompression GraphicCompression { get; set; } = GraphicCompression.None;

    /// <summary>
    /// Variable Inhalte nur in Druckerelementen (B10, Kapitel 14 DA-070, NL-095): ein Objekt mit Datenquelle, das als
    /// Grafik gedruckt werden müsste, ist ein Fehler am Objekt.
    /// </summary>
    public bool VariablesRequireElements { get; set; }

    /// <summary>Etiketten in umgekehrter Reihenfolge drucken (B10, DR-013).</summary>
    public bool ReverseOrder { get; set; }

    /// <summary>Der Drucker hält nach je so vielen Etiketten an (Pause, <c>^PQ</c>, DR-086); null = nie.</summary>
    public int? PauseEvery { get; set; }
}

/// <summary>Etikett im Drucker speichern bzw. abrufen.</summary>
public sealed class RecallSettings
{
    /// <summary>Speicherort.</summary>
    public PrinterStorage Storage { get; set; } = PrinterStorage.Ram;

    /// <summary>Name des Formats im Drucker (ohne Endung).</summary>
    public string Name { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Beim Speichern im Drucker (Store) nur Druckerelemente variabel lassen (B10, OB-110): ein Objekt mit Datenquelle,
    /// das als Grafik ginge, ist dann ein Fehler; aus = sein Inhalt wird mit dem Wert beim Speichern eingefroren.
    /// </summary>
    public bool InternalElementsOnly { get; set; } = true;

    /// <summary>Grafiken beim Speichern als eigene Dateien (<c>~DG</c>) neben dem Format ablegen statt im Format (B10).</summary>
    public bool StoreGraphics { get; set; }

    /// <summary>Geladene Schriften (<c>E:NAME.TTF</c>) beim Speichern mit in den Drucker laden (B10, DR-246).</summary>
    public bool StoreFonts { get; set; }

    /// <summary>Kommentare (<c>^FX</c>) mit den Namen der Variablen in das gespeicherte Format schreiben (B10, DR-247).</summary>
    public bool Comments { get; set; }

    /// <summary>Speicherort beim Abruf (Recall), falls er vom Speicherort beim Speichern abweicht; null = <see cref="Storage"/>.</summary>
    public PrinterStorage? RecallStorage { get; set; }
}

/// <summary>Stapeldruck: Kopf- und Fußetikett (Seiten mit <see cref="PageRole.Header"/>/<see cref="PageRole.Footer"/>) je Stapel.</summary>
public sealed class BatchSettings
{
    /// <summary>Was ein Stapel ist.</summary>
    public BatchMode Mode { get; set; } = BatchMode.WholeJob;

    /// <summary>Etiketten je Stapel bei <see cref="BatchMode.FixedCount"/> (≥ 1).</summary>
    public int Count { get; set; } = 1;

    /// <summary>Variable bei <see cref="BatchMode.VariableQuantity"/> und <see cref="BatchMode.OnVariableChange"/>.</summary>
    public string? VariableName { get; set; }

    /// <summary>Nur Stapel bilden, wenn die Bedingung erfüllt ist; null = immer.</summary>
    public LabelCondition? Condition { get; set; }

    /// <summary>B19: Druckeraktion am Ende jedes Stapels (Kapitel 14 UI-834, DR-121).</summary>
    public BatchAction Action { get; set; } = BatchAction.None;

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
