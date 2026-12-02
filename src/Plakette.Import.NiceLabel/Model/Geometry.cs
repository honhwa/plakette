// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Plakette.Import.NiceLabel.Model;

/// <summary>Relative Positionierung. Längen in µm.</summary>
public sealed class ItemPositioning
{
    /// <summary>Horizontal: fest, relativ zum Etikett, relativ zu Objekt.</summary>
    public PositioningKind HorizontalPositioningKind { get; set; }
    /// <summary>Vertikal.</summary>
    public PositioningKind VerticalPositioningKind { get; set; }
    /// <summary>Bezugskante horizontal.</summary>
    public BorderKind HorizontalBorderKind { get; set; }
    /// <summary>Bezugskante vertikal.</summary>
    public BorderKind VerticalBorderKind { get; set; }
    /// <summary>Abstand horizontal (µm).</summary>
    public double HorizontalOffset { get; set; }
    /// <summary>Abstand vertikal (µm).</summary>
    public double VerticalOffset { get; set; }
    /// <summary>Bezugsobjekt horizontal.</summary>
    public Ref? HorizontalRelativeItem { get; set; }
    /// <summary>Bezugsobjekt vertikal.</summary>
    public Ref? VerticalRelativeItem { get; set; }

    /// <summary>True, wenn irgendeine Richtung nicht fest ist.</summary>
    [JsonIgnore]
    public bool IsRelative => HorizontalPositioningKind != PositioningKind.Fixed || VerticalPositioningKind != PositioningKind.Fixed;
}

/// <summary>Punkt (µm).</summary>
public sealed record PointUm(double X, double Y);

/// <summary>Rechteck aus Importkompatibilität (<c>LegacyInfo</c>).</summary>
public sealed record LegacyRect(double Left, double Top, double Width, double Height);

/// <summary>Geometrie eines Objekts. Alle Längen in µm, Winkel in Grad (im Uhrzeigersinn, um den Ankerpunkt).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(PositionGeometry), "Position")]
[JsonDerivedType(typeof(RectGeometry), "Rect")]
[JsonDerivedType(typeof(PathGeometry), "Path")]
[JsonDerivedType(typeof(PointGeometry), "Points")]
[JsonDerivedType(typeof(EllipseGeometry), "Ellipse")]
public abstract class Geometry
{
    /// <summary>Drehung in Grad.</summary>
    public double Rotation { get; set; }
    /// <summary>Ankerpunkt.</summary>
    public AnchoringPoint AnchoringPoint { get; set; }
    /// <summary>Relative Positionierung.</summary>
    public ItemPositioning? Positioning { get; set; }
    /// <summary>Ursprüngliches Rechteck aus Altformaten.</summary>
    public LegacyRect? LegacyInfo { get; set; }
    /// <summary>Beschnitt-Polygone.</summary>
    public List<List<PointUm>>? Clippings { get; set; }
}

/// <summary>Nur Position (Text, Barcode).</summary>
public sealed class PositionGeometry : Geometry
{
    /// <summary>X des Ankerpunkts.</summary>
    public double X { get; set; }
    /// <summary>Y des Ankerpunkts.</summary>
    public double Y { get; set; }
}

/// <summary>Rechteck (Rechteck, Bild, Inverse, Textfeld, Gruppe).</summary>
public class RectGeometry : Geometry
{
    /// <summary>Links.</summary>
    public double Left { get; set; }
    /// <summary>Oben.</summary>
    public double Top { get; set; }
    /// <summary>Breite.</summary>
    public double Width { get; set; }
    /// <summary>Höhe.</summary>
    public double Height { get; set; }
}

/// <summary>Ellipsenpfad für Text auf Pfad.</summary>
public sealed class PathGeometry : RectGeometry
{
    /// <summary>Pfadbreite.</summary>
    public double PathWidth { get; set; }
    /// <summary>Pfadhöhe.</summary>
    public double PathHeight { get; set; }
    /// <summary>Pfad links.</summary>
    public double PathLeft { get; set; }
    /// <summary>Pfad oben.</summary>
    public double PathTop { get; set; }
    /// <summary>Startwinkel.</summary>
    public double StartAngle { get; set; }
    /// <summary>Zeichenwinkel.</summary>
    public double TextAngle { get; set; }
    /// <summary>Im Uhrzeigersinn.</summary>
    public bool ClockwiseDirection { get; set; } = true;
}

/// <summary>Linie (Start- und Endpunkt).</summary>
public sealed class PointGeometry : Geometry
{
    /// <summary>Start X.</summary>
    public double StartPointX { get; set; }
    /// <summary>Start Y.</summary>
    public double StartPointY { get; set; }
    /// <summary>Ende X.</summary>
    public double EndPointX { get; set; }
    /// <summary>Ende Y.</summary>
    public double EndPointY { get; set; }
}

/// <summary>Ellipse (Mittelpunkt, Radien).</summary>
public sealed class EllipseGeometry : Geometry
{
    /// <summary>Mitte X.</summary>
    public double CenterPointX { get; set; }
    /// <summary>Mitte Y.</summary>
    public double CenterPointY { get; set; }
    /// <summary>Radius X.</summary>
    public double RadiusX { get; set; }
    /// <summary>Radius Y.</summary>
    public double RadiusY { get; set; }
}
