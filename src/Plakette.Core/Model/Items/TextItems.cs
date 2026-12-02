// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>Schriftart eines Textes.</summary>
public enum TextFont
{
    /// <summary>Druckerschrift (ZPL <c>^A</c>), im Drucker eingebaut; welche, sagt <see cref="TextItemBase.PrinterFont"/>.</summary>
    Printer,
    /// <summary>Beliebige Schrift, mit Skia gerendert und als Grafik (<c>^GFA</c>) gesendet – exakt wie die Vorschau.</summary>
    Graphic,
}

/// <summary>Ausrichtung eines Textes in seiner Box (ZPL <c>^FB</c>).</summary>
public enum TextAlign
{
    /// <summary>Linksbündig (<c>L</c>).</summary>
    Left,
    /// <summary>Zentriert (<c>C</c>).</summary>
    Center,
    /// <summary>Rechtsbündig (<c>R</c>).</summary>
    Right,
    /// <summary>Blocksatz (<c>J</c>).</summary>
    Justify,
}

/// <summary>Wie sich ein Text an seinen Rahmen anpasst (Auto-Fit).</summary>
public enum TextAutoFit
{
    /// <summary>Keine Anpassung; was nicht passt, ist ein Fehler oder wird abgeschnitten (<see cref="TextBoxItem.IgnoreOverflow"/>).</summary>
    None,
    /// <summary>Schriftgröße zwischen Minimum und Maximum anpassen.</summary>
    FontSize,
    /// <summary>Schriftbreite (Skalierung in %) zwischen Minimum und Maximum anpassen.</summary>
    FontScale,
    /// <summary>Höhe des Rahmens an den Inhalt anpassen.</summary>
    Height,
}

/// <summary>Form einer Seite des Rahmens, an der ein Textfeld umbricht (Umfließ-Kontur).</summary>
public enum TextContour
{
    /// <summary>Gerade Kante.</summary>
    Rectangular,
    /// <summary>Oben abgeschrägt.</summary>
    TopBevel,
    /// <summary>Unten abgeschrägt.</summary>
    BottomBevel,
    /// <summary>In der Mitte ausgespart.</summary>
    MiddleCut,
    /// <summary>Oben ausgespart.</summary>
    TopCut,
    /// <summary>Unten ausgespart.</summary>
    BottomCut,
}

/// <summary>
/// Gemeinsame Eigenschaften der Textobjekte mit einer Schrift (<see cref="TextItem"/>, <see cref="TextBoxItem"/>,
/// <see cref="ArcTextItem"/>). Inhalt mit Platzhaltern <c>{Name}</c>.
/// </summary>
public abstract class TextItemBase : LabelItem
{
    /// <summary>Kleinste Schrifthöhe und -breite in mm.</summary>
    public const double MinFontMm = 1;
    /// <summary>Größte Schrifthöhe und -breite in mm.</summary>
    public const double MaxFontMm = 100;
    /// <summary>Größter Betrag für Zeichen- und Zeilenabstand in mm.</summary>
    public const double MaxSpacingMm = 100;

    /// <summary>Inhalt; ein Zeilenumbruch (<c>\n</c>) trennt Zeilen, <c>{Name}</c> setzt den Wert einer Datenquelle ein.</summary>
    public string Content { get; set; } = "Text";

    /// <summary>Druckerschrift oder Grafikschrift.</summary>
    public TextFont Font { get; set; } = TextFont.Printer;

    /// <summary>Name der Druckerschrift (<c>0</c>, <c>A</c> … <c>H</c>, <c>P</c> … <c>V</c>, <c>GS</c> oder eine geladene Schrift); null = <c>0</c>.</summary>
    public string? PrinterFont { get; set; }

    /// <summary>Schrifthöhe in mm (1 … 100).</summary>
    public double FontHeightMm { get; set; } = 4.0;

    /// <summary>Schriftbreite in mm; null = wie die Höhe (bei Druckerschrift) bzw. natürliche Breite (Grafikschrift).</summary>
    public double? FontWidthMm { get; set; }

    /// <summary>Schriftfamilie der Grafikschrift; null = „Inter“.</summary>
    public string? FontFamily { get; set; }

    /// <summary>Fett.</summary>
    public bool Bold { get; set; }

    /// <summary>Kursiv.</summary>
    public bool Italic { get; set; }

    /// <summary>Unterstrichen.</summary>
    public bool Underline { get; set; }

    /// <summary>Durchgestrichen.</summary>
    public bool Strikeout { get; set; }

    /// <summary>Zusätzlicher Zeichenabstand in mm (−100 … 100, 0 = Schrift).</summary>
    public double CharacterSpacingMm { get; set; }

    /// <summary>Zusätzlicher Zeilenabstand in mm (−100 … 100, 0 = Schrift).</summary>
    public double LineSpacingMm { get; set; }

    /// <summary>Ausrichtung der Zeilen.</summary>
    public TextAlign Alignment { get; set; } = TextAlign.Left;

    /// <summary>Gespiegelt (waagerecht).</summary>
    public bool Mirror { get; set; }

    /// <summary>Rechts nach links (mit Formung der Schrift).</summary>
    public bool RightToLeft { get; set; }

    /// <summary>Gestapelt: Zeichen untereinander.</summary>
    public bool Stacked { get; set; }

    /// <summary>Inhalt aus einem RFID-Tag lesen und drucken (Read &amp; Print); null = aus <see cref="Content"/>.</summary>
    public RfidReadSource? ReadFromTag { get; set; }

    /// <summary>Kleinster Breitenfaktor in %.</summary>
    public const double MinFontScalePercent = 0.01;
    /// <summary>Größter Breitenfaktor in %.</summary>
    public const double MaxFontScalePercent = 1000;

    /// <summary>
    /// Breitenfaktor der Schrift in % (B5, Kapitel 14 OB-238/OB-612: 100 = normal, 200 = doppelt breit, 0,01 … 1000):
    /// wirkt auf die Breite aus <see cref="FontWidthMm"/> bzw. – ohne sie – auf die Höhe (Druckerschrift) bzw. die
    /// natürliche Breite (Grafikschrift). „Skalierung zurücksetzen“ stellt 100 ein.
    /// </summary>
    public double FontScalePercent { get; set; } = 100;
}

/// <summary>Text mit Druckerschrift oder Grafikschrift (Plakette 0.1); mit <see cref="BoxWidthMm"/> ein Absatz mit Umbruch (<c>^FB</c>).</summary>
public sealed class TextItem : TextItemBase
{
    /// <summary>Größte Zeilenzahl einer Textbox.</summary>
    public const int MaxLinesLimit = 99;

    /// <summary>Breite der Textbox in mm; null = einzeilig und frei breit. Gesetzt → ZPL <c>^FB</c> mit Umbruch.</summary>
    public double? BoxWidthMm { get; set; }

    /// <summary>Höchstzahl der Zeilen in der Box (1 … 99).</summary>
    public int MaxLines { get; set; } = 1;

    /// <summary>
    /// Auto-Fit in der Box (B5): <see cref="TextAutoFit.FontSize"/> verkleinert die Schrift bis <see cref="AutoFitMinFontMm"/>,
    /// <see cref="TextAutoFit.FontScale"/> die Schriftbreite bis <see cref="AutoFitMinScalePercent"/>, bis der Inhalt in
    /// <see cref="MaxLines"/> Zeilen der Box passt; größte Werte sind <see cref="TextItemBase.FontHeightMm"/> bzw. die
    /// eingestellte Breite. Nur mit Box; <see cref="TextAutoFit.Height"/> gibt es beim Text nicht (Fehler am Objekt).
    /// </summary>
    public TextAutoFit AutoFit { get; set; } = TextAutoFit.None;

    /// <summary>Kleinste Schrifthöhe bei Auto-Fit in mm; null = 1,4 mm (4 pt).</summary>
    public double? AutoFitMinFontMm { get; set; }

    /// <summary>Kleinste Schriftbreite bei Auto-Fit in % der eingestellten Breite (1 … 100).</summary>
    public double AutoFitMinScalePercent { get; set; } = 10;
}

/// <summary>Textfeld: fester Rahmen mit Umbruch, Auto-Fit und Umfließ-Konturen.</summary>
public sealed class TextBoxItem : TextItemBase
{
    /// <summary>Breite des Rahmens in mm.</summary>
    public double WidthMm { get; set; } = 40;

    /// <summary>Höhe des Rahmens in mm.</summary>
    public double HeightMm { get; set; } = 20;

    /// <summary>Anpassung an den Rahmen.</summary>
    public TextAutoFit AutoFit { get; set; } = TextAutoFit.None;

    /// <summary>Kleinste Schrifthöhe bei Auto-Fit in mm; null = 1,4 mm (4 pt).</summary>
    public double? AutoFitMinFontMm { get; set; }

    /// <summary>Größte Schrifthöhe bei Auto-Fit in mm; null = <see cref="TextItemBase.FontHeightMm"/>.</summary>
    public double? AutoFitMaxFontMm { get; set; }

    /// <summary>Kleinste Schriftbreite bei Auto-Fit in % (1 … 100000).</summary>
    public double AutoFitMinScalePercent { get; set; } = 10;

    /// <summary>Größte Schriftbreite bei Auto-Fit in % (1 … 100000).</summary>
    public double AutoFitMaxScalePercent { get; set; } = 100;

    /// <summary>Was nicht in den Rahmen passt, abschneiden statt als Fehler melden.</summary>
    public bool IgnoreOverflow { get; set; }

    /// <summary>Größengruppe: alle Textfelder mit demselben Namen bekommen dieselbe (kleinste) Auto-Fit-Größe; null = keine.</summary>
    public string? SizeGroup { get; set; }

    /// <summary>Umfließ-Kontur links.</summary>
    public TextContour ContourLeft { get; set; } = TextContour.Rectangular;

    /// <summary>Umfließ-Kontur rechts.</summary>
    public TextContour ContourRight { get; set; } = TextContour.Rectangular;

    /// <summary>Aussparung links, waagerecht in mm (≥ 0,1).</summary>
    public double ContourLeftWidthMm { get; set; } = 5;

    /// <summary>Aussparung links, senkrecht in mm (≥ 0,1).</summary>
    public double ContourLeftHeightMm { get; set; } = 5;

    /// <summary>Aussparung rechts, waagerecht in mm (≥ 0,1).</summary>
    public double ContourRightWidthMm { get; set; } = 5;

    /// <summary>Aussparung rechts, senkrecht in mm (≥ 0,1).</summary>
    public double ContourRightHeightMm { get; set; } = 5;
}

/// <summary>Formatierter Text (gemischte Schriften, Absätze) in einem Rahmen.</summary>
public sealed class RichTextItem : LabelItem
{
    /// <summary>Breite des Rahmens in mm.</summary>
    public double WidthMm { get; set; } = 60;

    /// <summary>Höhe des Rahmens in mm.</summary>
    public double HeightMm { get; set; } = 30;

    /// <summary>Absätze in Reihenfolge.</summary>
    public List<RichTextParagraph> Paragraphs { get; set; } = [];

    /// <summary>Anpassung an den Rahmen (<see cref="TextAutoFit.FontScale"/> wirkt wie <see cref="TextAutoFit.FontSize"/>).</summary>
    public TextAutoFit AutoFit { get; set; } = TextAutoFit.None;

    /// <summary>Kleinste Schrifthöhe bei Auto-Fit in mm; null = 1,4 mm.</summary>
    public double? AutoFitMinFontMm { get; set; }

    /// <summary>Was nicht in den Rahmen passt, abschneiden statt als Fehler melden.</summary>
    public bool IgnoreOverflow { get; set; }

    /// <summary>Rechts nach links.</summary>
    public bool RightToLeft { get; set; }
}

/// <summary>Ein Absatz eines <see cref="RichTextItem"/>.</summary>
public sealed class RichTextParagraph
{
    /// <summary>Ausrichtung.</summary>
    public TextAlign Alignment { get; set; } = TextAlign.Left;

    /// <summary>Zusätzlicher Zeilenabstand in mm.</summary>
    public double LineSpacingMm { get; set; }

    /// <summary>Textstücke mit gleicher Formatierung.</summary>
    public List<RichTextRun> Runs { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Ein Stück Text mit einer Formatierung; Inhalt mit Platzhaltern <c>{Name}</c>.</summary>
public sealed class RichTextRun
{
    /// <summary>Text mit Platzhaltern.</summary>
    public string Text { get; set; } = "";

    /// <summary>Schriftfamilie; null = „Inter“.</summary>
    public string? FontFamily { get; set; }

    /// <summary>Schrifthöhe in mm (1 … 100).</summary>
    public double FontHeightMm { get; set; } = 4.0;

    /// <summary>Fett.</summary>
    public bool Bold { get; set; }

    /// <summary>Kursiv.</summary>
    public bool Italic { get; set; }

    /// <summary>Unterstrichen.</summary>
    public bool Underline { get; set; }

    /// <summary>Durchgestrichen.</summary>
    public bool Strikeout { get; set; }

    /// <summary>Farbe als <c>#RRGGBB</c>; null = Farbe des Objekts.</summary>
    public string? Color { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Text entlang einer Ellipse (Text auf Bogen); die Ellipse füllt den Rahmen <see cref="WidthMm"/> × <see cref="HeightMm"/>.</summary>
public sealed class ArcTextItem : TextItemBase
{
    /// <summary>Breite der Ellipse in mm.</summary>
    public double WidthMm { get; set; } = 40;

    /// <summary>Höhe der Ellipse in mm.</summary>
    public double HeightMm { get; set; } = 40;

    /// <summary>Startwinkel auf der Ellipse in Grad (0 = oben, im Uhrzeigersinn).</summary>
    public double StartAngle { get; set; }

    /// <summary>Zusätzliche Drehung jedes Zeichens in Grad.</summary>
    public double CharacterAngle { get; set; }

    /// <summary>Laufrichtung im Uhrzeigersinn (sonst gegen den Uhrzeigersinn).</summary>
    public bool Clockwise { get; set; } = true;
}
