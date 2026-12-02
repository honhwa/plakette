// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>Strichart von Linien und Umrissen.</summary>
public enum LineStyle
{
    /// <summary>Durchgezogen.</summary>
    Solid,
    /// <summary>Kein Strich.</summary>
    None,
    /// <summary>Gepunktet.</summary>
    Dotted,
    /// <summary>Gestrichelt.</summary>
    Dashed,
    /// <summary>Strich-Punkt.</summary>
    DashDot,
    /// <summary>Strich-Punkt-Punkt.</summary>
    DashDotDot,
    /// <summary>Löschen: weißer Strich über allem darunter.</summary>
    Erase,
}

/// <summary>Füllart von Flächen.</summary>
public enum FillStyle
{
    /// <summary>Keine Füllung.</summary>
    None,
    /// <summary>Voll (Vordergrund- bzw. Füllfarbe).</summary>
    Solid,
    /// <summary>Löschen: weiß deckend.</summary>
    Erase,
    /// <summary>Schraffur rechts diagonal.</summary>
    HatchRightDiagonal,
    /// <summary>Schraffur links diagonal.</summary>
    HatchLeftDiagonal,
    /// <summary>Schraffur senkrecht.</summary>
    HatchVertical,
    /// <summary>Schraffur waagerecht.</summary>
    HatchHorizontal,
    /// <summary>Schraffur Kreuz.</summary>
    HatchCross,
    /// <summary>Schraffur Kreuz diagonal.</summary>
    HatchDiagonalCross,
    /// <summary>Grau 25 %.</summary>
    Gray25,
    /// <summary>Grau 50 %.</summary>
    Gray50,
    /// <summary>Grau 75 %.</summary>
    Gray75,
}

/// <summary>Spitze an einem Ende eines offenen Polygons (Pfeil).</summary>
public enum ArrowHead
{
    /// <summary>Keine Spitze.</summary>
    None,
    /// <summary>Gefülltes Dreieck.</summary>
    Filled,
    /// <summary>Offene Spitze (zwei Striche).</summary>
    Open,
}

/// <summary>
/// Linie: ein Strich der Länge <see cref="LengthMm"/> und Stärke <see cref="ThicknessMm"/>, gedreht um
/// <see cref="LabelItem.Angle"/> (0° waagerecht, 90° senkrecht, jeder andere Winkel schräg). Die beiden Endpunkte berechnet
/// <see cref="ItemGeometry.LineEndpoints"/>; <see cref="ItemGeometry.SetLineEndpoints"/> setzt Länge, Winkel und Lage aus ihnen.
/// </summary>
public sealed class LineItem : LabelItem
{
    /// <summary>Länge in mm.</summary>
    public double LengthMm { get; set; } = 30;

    /// <summary>Strichstärke in mm.</summary>
    public double ThicknessMm { get; set; } = 0.5;

    /// <summary>Strichart.</summary>
    public LineStyle Style { get; set; } = LineStyle.Solid;
}

/// <summary>Rechteck mit Umriss und Füllung, auch gerundet; mit <see cref="LabelItem.Inverted"/> eine invertierte Fläche (0.1).</summary>
public sealed class RectangleItem : LabelItem
{
    /// <summary>Größte Rundung (ZPL <c>^GB</c>, 0 … 8).</summary>
    public const int MaxRounding = 8;

    /// <summary>Breite in mm.</summary>
    public double WidthMm { get; set; } = 30;

    /// <summary>Höhe in mm.</summary>
    public double HeightMm { get; set; } = 20;

    /// <summary>Strichstärke in mm (gefüllt: die kleinere Kante).</summary>
    public double ThicknessMm { get; set; } = 0.5;

    /// <summary>Strichart des Umrisses.</summary>
    public LineStyle OutlineStyle { get; set; } = LineStyle.Solid;

    /// <summary>Füllart.</summary>
    public FillStyle FillStyle { get; set; } = FillStyle.None;

    /// <summary>Füllfarbe als <c>#RRGGBB</c>; null = Vordergrundfarbe.</summary>
    public string? FillColor { get; set; }

    /// <summary>Rundung der Ecken wie ZPL <c>^GB</c> (0 … 8; Radius = Rundung/8 × halbe kleinere Kante).</summary>
    public int Rounding { get; set; }

    /// <summary>Sicht für Code aus Plakette 0.1: ganz gefüllt (<see cref="FillStyle.Solid"/>). Wird nicht gespeichert.</summary>
    [JsonIgnore]
    public bool Filled
    {
        get => FillStyle == FillStyle.Solid;
        set => FillStyle = value ? FillStyle.Solid : FillStyle.None;
    }
}

/// <summary>Ellipse; bei gleicher Breite und Höhe ein Kreis (ZPL <c>^GC</c>, sonst <c>^GE</c>).</summary>
public sealed class EllipseItem : LabelItem
{
    /// <summary>Breite in mm.</summary>
    public double WidthMm { get; set; } = 20;

    /// <summary>Höhe in mm.</summary>
    public double HeightMm { get; set; } = 20;

    /// <summary>Strichstärke in mm.</summary>
    public double ThicknessMm { get; set; } = 0.5;

    /// <summary>Strichart des Umrisses.</summary>
    public LineStyle OutlineStyle { get; set; } = LineStyle.Solid;

    /// <summary>Füllart.</summary>
    public FillStyle FillStyle { get; set; } = FillStyle.None;

    /// <summary>Füllfarbe als <c>#RRGGBB</c>; null = Vordergrundfarbe.</summary>
    public string? FillColor { get; set; }

    /// <summary>Sicht für Code aus Plakette 0.1: ganz gefüllt (<see cref="FillStyle.Solid"/>). Wird nicht gespeichert.</summary>
    [JsonIgnore]
    public bool Filled
    {
        get => FillStyle == FillStyle.Solid;
        set => FillStyle = value ? FillStyle.Solid : FillStyle.None;
    }
}

/// <summary>Invertierungsfläche: kehrt Schwarz und Weiß aller Objekte darunter um (ZPL gefülltes <c>^GB</c> mit <c>^FR</c>).</summary>
public sealed class InverseItem : LabelItem
{
    /// <summary>Breite in mm.</summary>
    public double WidthMm { get; set; } = 30;

    /// <summary>Höhe in mm.</summary>
    public double HeightMm { get; set; } = 10;
}

/// <summary>
/// Polygon oder Linienzug, mit Pfeilspitzen auch ein Pfeil. Die Punkte sind in mm relativ zur oberen linken Ecke des
/// ungedrehten Objekts; Breite und Höhe ergeben sich aus ihnen.
/// </summary>
public sealed class PolygonItem : LabelItem
{
    /// <summary>Ecken in Reihenfolge (mindestens 2, geschlossen mindestens 3).</summary>
    public List<PointMm> Points { get; set; } = [];

    /// <summary>Geschlossen (letzter mit erstem Punkt verbunden, füllbar).</summary>
    public bool Closed { get; set; } = true;

    /// <summary>Strichstärke in mm.</summary>
    public double ThicknessMm { get; set; } = 0.5;

    /// <summary>Strichart.</summary>
    public LineStyle OutlineStyle { get; set; } = LineStyle.Solid;

    /// <summary>Füllart (nur geschlossen).</summary>
    public FillStyle FillStyle { get; set; } = FillStyle.None;

    /// <summary>Füllfarbe als <c>#RRGGBB</c>; null = Vordergrundfarbe.</summary>
    public string? FillColor { get; set; }

    /// <summary>Spitze am ersten Punkt (nur offen).</summary>
    public ArrowHead ArrowStart { get; set; } = ArrowHead.None;

    /// <summary>Spitze am letzten Punkt (nur offen).</summary>
    public ArrowHead ArrowEnd { get; set; } = ArrowHead.None;

    /// <summary>Länge der Pfeilspitzen in mm.</summary>
    public double ArrowSizeMm { get; set; } = 3;
}
