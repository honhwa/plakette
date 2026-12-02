// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Plakette.Import.NiceLabel.Model;

/// <summary>Schrift. Größen in Punkt.</summary>
public sealed class FontSpec
{
    /// <summary>Familie (Windows- oder Druckerschrift, z. B. „ZEBRA 0“).</summary>
    public string? Name { get; set; }
    /// <summary>Größe in pt.</summary>
    public double Height { get; set; } = 10;
    /// <summary>Breite in pt (0 = proportional).</summary>
    public double Width { get; set; }
    /// <summary>Zeichenabstand.</summary>
    public double HorizontalSpacing { get; set; }
    /// <summary>Zeilenabstand.</summary>
    public double VerticalSpacing { get; set; }
    /// <summary>Farbe AARRGGBB.</summary>
    public string Color { get; set; } = "FF000000";
    /// <summary>Gewicht (400 normal, ≥ 700 fett).</summary>
    public int Weight { get; set; } = 400;
    /// <summary>Kursiv.</summary>
    public bool Italic { get; set; }
    /// <summary>Unterstrichen.</summary>
    public bool Underline { get; set; }
    /// <summary>Durchgestrichen.</summary>
    public bool Strikeout { get; set; }
    /// <summary>GDI-Zeichensatz.</summary>
    public int CharSet { get; set; }
    /// <summary>GDI-Facename.</summary>
    public string? FaceName { get; set; }
    /// <summary>LOGFONT-Höhe (logische Einheiten).</summary>
    public int LogFontHeight { get; set; }
    /// <summary>LOGFONT-Breite.</summary>
    public int LogFontWidth { get; set; }
    /// <summary>LOGFONT Escapement.</summary>
    public int Escapement { get; set; }
    /// <summary>LOGFONT Orientation.</summary>
    public int Orientation { get; set; }
    /// <summary>LOGFONT OutPrecision.</summary>
    public int OutPrecision { get; set; }
    /// <summary>LOGFONT ClipPrecision.</summary>
    public int ClipPrecision { get; set; }
    /// <summary>LOGFONT Quality.</summary>
    public int Quality { get; set; }
    /// <summary>LOGFONT PitchAndFamily.</summary>
    public int PitchAndFamily { get; set; }
    /// <summary>Vermutlich Druckerschrift (Name beginnt mit „ZEBRA “ o. ä.); abgeleitet.</summary>
    public bool IsLikelyPrinterFont { get; set; }
}

/// <summary>Sichtbarkeitsbedingung.</summary>
public sealed class VisibilityCondition
{
    /// <summary>Linker Operand.</summary>
    public DataValue? Left { get; set; }
    /// <summary>Vergleich.</summary>
    public ComparisonOperator Operator { get; set; }
    /// <summary>Rechter Operand.</summary>
    public DataValue? Right { get; set; }
}

/// <summary>RFID Read&amp;Print an Text/Barcode.</summary>
public sealed class RfidReadAndPrint
{
    /// <summary>Datenformat.</summary>
    public RfidReadAndPrintDataFormat DataFormat { get; set; }
    /// <summary>Vorschau.</summary>
    public string Preview { get; set; } = "";
    /// <summary>Start.</summary>
    public int DataStart { get; set; }
    /// <summary>Länge.</summary>
    public int DataLength { get; set; }
    /// <summary>Auswahl in Bytes oder Blöcken.</summary>
    public RfidReadAndPrintSelectionType SelectionType { get; set; }
}

/// <summary>Inhalt eines Text- oder Barcodeobjekts: fest oder aus Datenquelle.</summary>
public sealed class ItemContent
{
    /// <summary>Fester Text (aus <c>Contents</c> bzw. <c>FixedContents</c>). Ist <see cref="Source"/> gesetzt, ist er nur Platzhalter des Entwurfs; die Datenquelle hat Vorrang.</summary>
    public string? FixedText { get; set; }
    /// <summary>Verknüpfte Datenquelle (Variable, Funktion, Feld, anderes Objekt).</summary>
    public Ref? Source { get; set; }
    /// <summary>Weitere eingebettete Datenquellen (<c>ExtendedDataValue</c>).</summary>
    public List<Ref>? EmbeddedSources { get; set; }
    /// <summary>Text stammt aus dem veralteten <c>FixedContents</c> (Dateiversion &lt; 3).</summary>
    public bool FromLegacyFixedContents { get; set; }
}

/// <summary>Etikettenobjekt.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(TextItem), "Text")]
[JsonDerivedType(typeof(BarcodeItem), "Barcode")]
[JsonDerivedType(typeof(RectangleItem), "Rectangle")]
[JsonDerivedType(typeof(LineItem), "Line")]
[JsonDerivedType(typeof(EllipseItem), "Ellipse")]
[JsonDerivedType(typeof(InverseItem), "Inverse")]
[JsonDerivedType(typeof(GraphicItem), "Graphic")]
[JsonDerivedType(typeof(BackgroundItem), "Background")]
[JsonDerivedType(typeof(GroupItem), "Group")]
[JsonDerivedType(typeof(LayerItem), "Layer")]
[JsonDerivedType(typeof(UnknownItem), "Unknown")]
public abstract class LabelItem : DataSourceBase
{
    /// <summary>Geometrie.</summary>
    public Geometry? Geometry { get; set; }
    /// <summary>Farbe AARRGGBB.</summary>
    public string Color { get; set; } = "FF000000";
    /// <summary>Stapelreihenfolge.</summary>
    public int ZOrder { get; set; }
    /// <summary>Druckerelement oder Grafik.</summary>
    public DeviceObjectsUsageType UsageType { get; set; } = DeviceObjectsUsageType.UseDeviceObjectIfPossible;
    /// <summary>Veraltetes Gegenstück zu <see cref="UsageType"/> (bis Dateiversion 42).</summary>
    public bool? PrintAsGraphics { get; set; }
    /// <summary>Druckbar.</summary>
    public bool IsPrintable { get; set; } = true;
    /// <summary>Sichtbar.</summary>
    public bool Visible { get; set; } = true;
    /// <summary>Position gesperrt (nur Entwurf).</summary>
    public bool PositionLocked { get; set; }
    /// <summary>Seitenverhältnis beibehalten.</summary>
    public bool KeepAspectRatio { get; set; }
    /// <summary>Rückseite.</summary>
    public bool IsItemOnBackSide { get; set; }
    /// <summary>Bedingte Sichtbarkeit (nur gesetzt, wenn aktiv).</summary>
    public VisibilityCondition? VisibilityCondition { get; set; }
    /// <summary>Kinder (Gruppe/Ebene/Verkettung).</summary>
    public List<Ref> ChildReferences { get; set; } = [];
    /// <summary>Ebene, zu der das Objekt gehört (nach Auflösung).</summary>
    public Ref? Layer { get; set; }
}

/// <summary>Text (alle Varianten: Text, Textfeld, Text auf Pfad, Rich Text).</summary>
public sealed class TextItem : LabelItem
{
    /// <summary>Abgeleitete Variante.</summary>
    public string Variant => RichTextFormatting ? "RichText" : TextType switch
    {
        TextType.TextBox => "TextBox",
        TextType.TextOnPath => "TextOnPath",
        _ => "Text",
    };
    /// <summary>Variante laut Datei.</summary>
    public TextType TextType { get; set; } = TextType.Text;
    /// <summary>Inhalt.</summary>
    public ItemContent Content { get; set; } = new();
    /// <summary>Schrift.</summary>
    public FontSpec Font { get; set; } = new();
    /// <summary>Skalierung in %.</summary>
    public double ScaleFactor { get; set; } = 100;
    /// <summary>Invers.</summary>
    public bool InverseText { get; set; }
    /// <summary>Rechts nach links.</summary>
    public bool RTLPrinting { get; set; }
    /// <summary>Gespiegelt.</summary>
    public bool Mirror { get; set; }
    /// <summary>Gestapelt.</summary>
    public bool Stacked { get; set; }
    /// <summary>Ausrichtung.</summary>
    public TextBoxAlignment TextBoxAlignment { get; set; } = TextBoxAlignment.Left;
    /// <summary>Auto-Fit.</summary>
    public BestFitType BestFit { get; set; }
    /// <summary>Kleinste Schrift bei Auto-Fit.</summary>
    public double BestFitMinimumFontSize { get; set; }
    /// <summary>Größte Schrift bei Auto-Fit.</summary>
    public double BestFitMaximumFontSize { get; set; }
    /// <summary>Kleinste Skalierung bei Auto-Fit.</summary>
    public double BestFitMinimumFontScaling { get; set; }
    /// <summary>Größte Skalierung bei Auto-Fit.</summary>
    public double BestFitMaximumFontScaling { get; set; }
    /// <summary>Überstehenden Text abschneiden.</summary>
    public bool IgnoreExcessiveContent { get; set; }
    /// <summary>Gleiche Größe in Gruppe.</summary>
    public bool UseSameSize { get; set; }
    /// <summary>Größengruppe.</summary>
    public string SizeGroup { get; set; } = "";
    /// <summary>Kontur links.</summary>
    public TextBoxBoundaryShape LeftBoundaryShape { get; set; }
    /// <summary>Kontur rechts.</summary>
    public TextBoxBoundaryShape RightBoundaryShape { get; set; }
    /// <summary>Aussparung links horizontal (µm).</summary>
    public double LeftHorizontalCutout { get; set; }
    /// <summary>Aussparung links vertikal (µm).</summary>
    public double LeftVerticalCutout { get; set; }
    /// <summary>Aussparung rechts horizontal (µm).</summary>
    public double RightHorizontalCutout { get; set; }
    /// <summary>Aussparung rechts vertikal (µm).</summary>
    public double RightVerticalCutout { get; set; }
    /// <summary>Inhalt ist RTF.</summary>
    public bool RichTextFormatting { get; set; }
    /// <summary>Eigene RTF-Darstellung.</summary>
    public bool AlternativeRendering { get; set; }
    /// <summary>RFID Read&amp;Print.</summary>
    public RfidReadAndPrint? Rfid { get; set; }
}

/// <summary>Barcode.</summary>
public sealed class BarcodeItem : LabelItem
{
    /// <summary>Inhalt.</summary>
    public ItemContent Content { get; set; } = new();
    /// <summary>Symbologie und Parameter.</summary>
    public BarcodeData Barcode { get; set; } = new();
    /// <summary>RFID Read&amp;Print.</summary>
    public RfidReadAndPrint? Rfid { get; set; }
}

/// <summary>Gemeinsame Felder von Rechteck, Linie, Ellipse.</summary>
public abstract class ShapeItem : LabelItem
{
    /// <summary>Liniendicke (µm).</summary>
    public double Thickness { get; set; }
    /// <summary>Linienstil.</summary>
    public LineStyles LineStyle { get; set; } = LineStyles.Solid;
    /// <summary>Füllstil.</summary>
    public FillStyles FillStyle { get; set; } = FillStyles.None;
    /// <summary>Füllfarbe AARRGGBB.</summary>
    public string FillColor { get; set; } = "FF000000";
}

/// <summary>Rechteck.</summary>
public sealed class RectangleItem : ShapeItem
{
    /// <summary>Eckenradius (µm).</summary>
    public double Radius { get; set; }
}

/// <summary>Linie.</summary>
public sealed class LineItem : ShapeItem;

/// <summary>Ellipse.</summary>
public sealed class EllipseItem : ShapeItem;

/// <summary>Inversbereich.</summary>
public sealed class InverseItem : LabelItem
{
    /// <summary>Veraltet: Fläche löschen.</summary>
    public bool ClearSurface { get; set; }
}

/// <summary>Bild (eingebettet und/oder verknüpft).</summary>
public class GraphicItem : LabelItem
{
    /// <summary>Verknüpfte Datei (Originalpfad, ggf. relativ).</summary>
    public string? GraphicFileName { get; set; }
    /// <summary>Eingebettete Originaldatei.</summary>
    public BinaryBlob? Embedded { get; set; }
    /// <summary>Anpassung.</summary>
    public GraphicResizeMode ResizeMode { get; set; }
    /// <summary>Vertikal spiegeln.</summary>
    public bool VerticalMirror { get; set; }
    /// <summary>Horizontal spiegeln.</summary>
    public bool HorizontalMirror { get; set; }
    /// <summary>Variables Bild beschneiden.</summary>
    public bool CropVariableGraphics { get; set; } = true;
    /// <summary>Dithering.</summary>
    public DitheringType DitheringType { get; set; }
    /// <summary>Dithering-Wert.</summary>
    public int DitheringValue { get; set; } = 100;
    /// <summary>Bild einfärben.</summary>
    public bool ForceColor { get; set; }
}

/// <summary>Hintergrund des Etiketts (Farbe, Bild).</summary>
public sealed class BackgroundItem : GraphicItem
{
    /// <summary>Hintergrundbild aktiv.</summary>
    public bool IsGraphicEnabled { get; set; }
    /// <summary>Hintergrundbild drucken.</summary>
    public bool IsGraphicPrinted { get; set; }
}

/// <summary>Gruppe (<c>SolutionItemReferenceCollectionWrapper</c>).</summary>
public sealed class GroupItem : LabelItem
{
    /// <summary>Mitglieder.</summary>
    public List<Ref> Members { get; set; } = [];
    /// <summary>Ankerpunkt der Gruppe.</summary>
    public AnchoringPoint AnchoringPoint { get; set; }
    /// <summary>Relative Position der Gruppe.</summary>
    public ItemPositioning? Positioning { get; set; }
    /// <summary>Verschachtelungstiefe (0 = oberste Ebene).</summary>
    public int Depth { get; set; }
}

/// <summary>Ebene.</summary>
public sealed class LayerItem : LabelItem
{
    /// <summary>Im Entwurf sichtbar.</summary>
    public bool IsVisibleInDesignTime { get; set; } = true;
    /// <summary>Vorschau.</summary>
    public LayerPreviewMode PreviewMode { get; set; }
}

/// <summary>Objekt unbekannten Typs (roh mitgeführt).</summary>
public sealed class UnknownItem : LabelItem
{
    /// <summary>Rohdaten.</summary>
    public RawElement? Raw { get; set; }
}
