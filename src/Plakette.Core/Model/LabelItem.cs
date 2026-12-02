// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>
/// Drehung in Vierteldrehungen im Uhrzeigersinn (Plakette 0.1). ZPL-Orientierung: R0 → N, R90 → R, R180 → I, R270 → B.
/// Seit Formatversion 2 ist <see cref="LabelItem.Angle"/> maßgeblich; <see cref="LabelItem.Rotation"/> ist eine Sicht darauf.
/// </summary>
public enum Rotation
{
    /// <summary>Nicht gedreht (ZPL <c>N</c>).</summary>
    R0,
    /// <summary>90° im Uhrzeigersinn (ZPL <c>R</c>).</summary>
    R90,
    /// <summary>180° (ZPL <c>I</c>).</summary>
    R180,
    /// <summary>270° im Uhrzeigersinn (ZPL <c>B</c>).</summary>
    R270,
}

/// <summary>
/// Ankerpunkt eines Objekts: der Punkt seines umschließenden Rechtecks (nach der Drehung), der bei <see cref="LabelItem.X"/>,
/// <see cref="LabelItem.Y"/> liegt. Wächst der Inhalt, bleibt dieser Punkt stehen.
/// </summary>
public enum AnchorPoint
{
    /// <summary>Oben links (Standard, wie Plakette 0.1).</summary>
    TopLeft,
    /// <summary>Oben Mitte.</summary>
    TopCenter,
    /// <summary>Oben rechts.</summary>
    TopRight,
    /// <summary>Mitte links.</summary>
    MiddleLeft,
    /// <summary>Mitte.</summary>
    Center,
    /// <summary>Mitte rechts.</summary>
    MiddleRight,
    /// <summary>Unten links.</summary>
    BottomLeft,
    /// <summary>Unten Mitte.</summary>
    BottomCenter,
    /// <summary>Unten rechts.</summary>
    BottomRight,
}

/// <summary>Wie ein Objekt an den Drucker geht (Druckoptimierung).</summary>
public enum PrintElementMode
{
    /// <summary>Druckerelement (z. B. <c>^A0</c>, <c>^BC</c>, <c>^GB</c>), wenn es das Objekt wie die Vorschau druckt, sonst Grafik.</summary>
    Auto,
    /// <summary>Immer als Druckerelement; geht das nicht, ist es ein Fehler am Objekt.</summary>
    AlwaysElement,
    /// <summary>Immer als Grafik (<c>^GFA</c>).</summary>
    AlwaysGraphic,
}

/// <summary>Punkt in Millimetern (z. B. Ecke eines Polygons, relativ zum Objekt).</summary>
/// <param name="X">Nach rechts in mm.</param>
/// <param name="Y">Nach unten in mm.</param>
public readonly record struct PointMm(double X, double Y);

/// <summary>
/// Ein Objekt auf dem Etikett. Lage: Der <see cref="Anchor"/>-Punkt des umschließenden Rechtecks nach der Drehung liegt bei
/// <see cref="X"/>, <see cref="Y"/> (mm). Mit dem Standard <see cref="AnchorPoint.TopLeft"/> ist das die obere linke Ecke –
/// genau der ZPL-<c>^FO</c>-Ursprung wie in Plakette 0.1. In einer <see cref="GroupItem"/> sind X und Y relativ zum Ursprung
/// der Gruppe. Bei relativer Position (<see cref="RelativeX"/>, <see cref="RelativeY"/>) berechnet das Layout die Lage; X/Y
/// sind dann nur der zuletzt gespeicherte Wert.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextItem), "text")]
[JsonDerivedType(typeof(BarcodeItem), "barcode")]
[JsonDerivedType(typeof(LineItem), "line")]
[JsonDerivedType(typeof(RectangleItem), "rectangle")]
[JsonDerivedType(typeof(EllipseItem), "ellipse")]
[JsonDerivedType(typeof(ImageItem), "image")]
[JsonDerivedType(typeof(TextBoxItem), "textBox")]
[JsonDerivedType(typeof(RichTextItem), "richText")]
[JsonDerivedType(typeof(ArcTextItem), "arcText")]
[JsonDerivedType(typeof(InverseItem), "inverse")]
[JsonDerivedType(typeof(PolygonItem), "polygon")]
[JsonDerivedType(typeof(SymbolItem), "symbol")]
[JsonDerivedType(typeof(TracingImageItem), "tracingImage")]
[JsonDerivedType(typeof(GroupItem), "group")]
[JsonDerivedType(typeof(TableItem), "table")]
[JsonDerivedType(typeof(RfidTagItem), "rfid")]
[JsonDerivedType(typeof(NfcTagItem), "nfc")]
public abstract class LabelItem
{
    /// <summary>Kennung, eindeutig im ganzen Etikett (alle Seiten, auch in Gruppen und Tabellen); neue Objekte bekommen 8 Hex-Zeichen (<see cref="NewId"/>).</summary>
    public string Id { get; set; } = NewId();

    /// <summary>Anzeigename im Designer, z. B. „Text 1“; leer = Art und Nummer.</summary>
    public string Name { get; set; } = "";

    /// <summary>Freie Beschreibung.</summary>
    public string Description { get; set; } = "";

    /// <summary>X des Ankerpunkts in mm (siehe Klasse).</summary>
    public double X { get; set; }

    /// <summary>Y des Ankerpunkts in mm (siehe Klasse).</summary>
    public double Y { get; set; }

    /// <summary>
    /// Drehwinkel in Grad im Uhrzeigersinn, 0 ≤ Winkel &lt; 360. Vielfache von 90° sind Vierteldrehungen wie in Plakette 0.1;
    /// andere Winkel sind die freie Drehung.
    /// </summary>
    public double Angle { get; set; }

    /// <summary>
    /// Sicht auf <see cref="Angle"/> in Vierteldrehungen (für Code aus Plakette 0.1). Lesen: die Vierteldrehung, auf die der
    /// Winkel abgerundet fällt; Schreiben setzt den Winkel auf 0, 90, 180 oder 270°. Wird nicht gespeichert.
    /// </summary>
    [JsonIgnore]
    public Rotation Rotation
    {
        get => ItemGeometry.QuarterTurnOf(Angle);
        set => Angle = Enum.IsDefined(value) ? (int)value * 90 : 0;
    }

    /// <summary>Ankerpunkt (Standard oben links).</summary>
    public AnchorPoint Anchor { get; set; } = AnchorPoint.TopLeft;

    /// <summary>Waagerechte Lage relativ zum Etikettrand oder zu einem anderen Objekt; null = absolut (<see cref="X"/>).</summary>
    public HorizontalPlacement? RelativeX { get; set; }

    /// <summary>Senkrechte Lage relativ zum Etikettrand oder zu einem anderen Objekt; null = absolut (<see cref="Y"/>).</summary>
    public VerticalPlacement? RelativeY { get; set; }

    /// <summary>Kennung der Ebene (<see cref="Layer.Id"/>) auf der Seite; null = unterste Ebene. In Gruppen ohne Bedeutung (es gilt die Ebene der Gruppe).</summary>
    public string? LayerId { get; set; }

    /// <summary>Sichtbar. Aus: weder Entwurf noch Vorschau noch Druck, und das Objekt fällt aus der Kette der relativen Positionen.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Druckbar. Aus: im Designer sichtbar, nie gedruckt, bleibt Bezug für relative Positionen.</summary>
    public bool Printable { get; set; } = true;

    /// <summary>Im Designer gesperrt (nicht verschiebbar, nicht änderbar mit der Maus).</summary>
    public bool Locked { get; set; }

    /// <summary>Bedingung: nur sichtbar (und gedruckt), wenn sie erfüllt ist; null = immer.</summary>
    public LabelCondition? Condition { get; set; }

    /// <summary>Seitenverhältnis beim Ändern der Größe halten (nur Designer).</summary>
    public bool KeepAspectRatio { get; set; }

    /// <summary>Druckoptimierung: Druckerelement, wenn möglich (Standard), immer Druckerelement oder immer Grafik.</summary>
    public PrintElementMode PrintMode { get; set; } = PrintElementMode.Auto;

    /// <summary>Feld invertiert drucken (ZPL <c>^FR</c>): schwarz ↔ weiß im Objektbereich.</summary>
    public bool Inverted { get; set; }

    /// <summary>Vordergrundfarbe (Linie, Schrift, Striche) als <c>#RRGGBB</c> oder <c>#AARRGGBB</c>; null = Schwarz.</summary>
    public string? Color { get; set; }

    /// <summary>Beispielwert des Inhalts für die Vorschau im Designer; null = automatisch.</summary>
    public string? SampleValue { get; set; }

    /// <summary>Regeln für den Inhalt (erlaubte Zeichen, Länge, Inhaltsmaske); null = keine.</summary>
    public ContentRules? Rules { get; set; }

    /// <summary>Beschnitt-Polygon in mm relativ zum ungedrehten Objekt (Import); null = kein Beschnitt.</summary>
    public List<PointMm>? Clip { get; set; }

    /// <summary>Eigene ZPL-Befehle des Felds, direkt nach <c>^FO</c> gesendet (z. B. <c>^FW</c>, <c>^FPH</c>); null = keine.</summary>
    public CustomCode? FieldZpl { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Tiefe Kopie mit neuen Kennungen (auch aller Kinder einer Gruppe und der Zellen einer Tabelle). Kopiert wird über das
    /// Dateiformat, damit jede Eigenschaft – auch eine spätere – mitkommt.
    /// </summary>
    public LabelItem Clone()
    {
        var copy = Format.LabelFile.CloneItem(this);
        foreach (var item in ItemTree.SelfAndDescendants(copy)) item.Id = NewId();
        return copy;
    }

    /// <summary>Neue zufällige Kennung aus 8 Hex-Zeichen (Kleinbuchstaben).</summary>
    public static string NewId() => RandomNumberGenerator.GetHexString(8, lowercase: true);
}

/// <summary>Bezug einer relativen Position.</summary>
public enum PositionReference
{
    /// <summary>Rand des Etiketts.</summary>
    Label,
    /// <summary>Rand eines anderen Objekts (<see cref="HorizontalPlacement.ObjectId"/> bzw. <see cref="VerticalPlacement.ObjectId"/>).</summary>
    Object,
}

/// <summary>Waagerechte Bezugskante.</summary>
public enum HorizontalEdge
{
    /// <summary>Linker Rand.</summary>
    Left,
    /// <summary>Rechter Rand.</summary>
    Right,
}

/// <summary>Senkrechte Bezugskante.</summary>
public enum VerticalEdge
{
    /// <summary>Oberer Rand.</summary>
    Top,
    /// <summary>Unterer Rand.</summary>
    Bottom,
}

/// <summary>
/// Waagerechte relative Position: Der Ankerpunkt des Objekts liegt bei <see cref="Edge"/> des Bezugs plus
/// <see cref="OffsetMm"/> (positiv = nach rechts).
/// </summary>
public sealed class HorizontalPlacement
{
    /// <summary>Bezug: Etikett oder anderes Objekt.</summary>
    public PositionReference Reference { get; set; } = PositionReference.Label;

    /// <summary>Kennung des Bezugsobjekts (nur bei <see cref="PositionReference.Object"/>); es muss im selben Behälter liegen (Seite bzw. dieselbe Gruppe).</summary>
    public string? ObjectId { get; set; }

    /// <summary>Bezugskante.</summary>
    public HorizontalEdge Edge { get; set; } = HorizontalEdge.Left;

    /// <summary>Abstand in mm von der Bezugskante zum Ankerpunkt.</summary>
    public double OffsetMm { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>
/// Senkrechte relative Position: Der Ankerpunkt des Objekts liegt bei <see cref="Edge"/> des Bezugs plus
/// <see cref="OffsetMm"/> (positiv = nach unten).
/// </summary>
public sealed class VerticalPlacement
{
    /// <summary>Bezug: Etikett oder anderes Objekt.</summary>
    public PositionReference Reference { get; set; } = PositionReference.Label;

    /// <summary>Kennung des Bezugsobjekts (nur bei <see cref="PositionReference.Object"/>); es muss im selben Behälter liegen.</summary>
    public string? ObjectId { get; set; }

    /// <summary>Bezugskante.</summary>
    public VerticalEdge Edge { get; set; } = VerticalEdge.Top;

    /// <summary>Abstand in mm von der Bezugskante zum Ankerpunkt.</summary>
    public double OffsetMm { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Vergleich einer <see cref="LabelCondition"/>.</summary>
public enum ConditionOperator
{
    /// <summary>Links gleich rechts.</summary>
    Equal,
    /// <summary>Links ungleich rechts.</summary>
    NotEqual,
    /// <summary>Links ist leer (rechts ohne Bedeutung).</summary>
    Empty,
    /// <summary>Links ist nicht leer.</summary>
    NotEmpty,
    /// <summary>Links enthält rechts.</summary>
    Contains,
    /// <summary>Links enthält rechts nicht.</summary>
    NotContains,
}

/// <summary>
/// Bedingung für Sichtbarkeit bzw. Druck (Objekt, Ebene, Schneiden): Ist <see cref="Formula"/> gesetzt, gilt die Formel;
/// sonst wird <see cref="Left"/> mit <see cref="Right"/> verglichen. Beide Seiten sind Inhalte mit Platzhaltern <c>{Name}</c>.
/// </summary>
public sealed class LabelCondition
{
    /// <summary>Linke Seite (fester Text oder Platzhalter).</summary>
    public string Left { get; set; } = "";

    /// <summary>Vergleich.</summary>
    public ConditionOperator Operator { get; set; } = ConditionOperator.Equal;

    /// <summary>Rechte Seite (fester Text oder Platzhalter).</summary>
    public string Right { get; set; } = "";

    /// <summary>Groß-/Kleinschreibung beim Vergleich übergehen.</summary>
    public bool IgnoreCase { get; set; }

    /// <summary>Formel (E10), die wahr oder falsch ergibt; null = Vergleich.</summary>
    public string? Formula { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Regeln für den Inhalt eines Objekts (Datenquelle am Objekt): erlaubte Zeichen, Länge und Inhaltsmaske.</summary>
public sealed class ContentRules
{
    /// <summary>Erlaubte Zeichen.</summary>
    public Data.AllowedCharacters Allowed { get; set; } = Data.AllowedCharacters.Any;

    /// <summary>Zeichenvorrat bei <see cref="Data.AllowedCharacters.Custom"/>.</summary>
    public string? CustomCharacters { get; set; }

    /// <summary>Höchstlänge in Zeichen; null = ohne Grenze.</summary>
    public int? MaxLength { get; set; }

    /// <summary>Mindestlänge in Zeichen; null = ohne Grenze.</summary>
    public int? MinLength { get; set; }

    /// <summary>Der Inhalt muss genau <see cref="MaxLength"/> Zeichen lang sein.</summary>
    public bool FixedLength { get; set; }

    /// <summary>Inhaltsmaske: jedes <see cref="MaskCharacter"/> wird der Reihe nach durch ein Datenzeichen ersetzt, alles andere bleibt; null = keine Maske.</summary>
    public string? Mask { get; set; }

    /// <summary>Maskenzeichen (genau ein Zeichen).</summary>
    public string MaskCharacter { get; set; } = "*";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
