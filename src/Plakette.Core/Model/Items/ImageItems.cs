// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Plakette.Core.Model;

/// <summary>Wie ein Bild in seinen Rahmen kommt.</summary>
public enum ImageFit
{
    /// <summary>Auf den Rahmen gestreckt (Plakette 0.1).</summary>
    Stretch,
    /// <summary>Originalgröße (bei der Auflösung des Bildes), am Ankerpunkt.</summary>
    KeepOriginal,
    /// <summary>Proportional eingepasst (ganz sichtbar).</summary>
    Proportional,
    /// <summary>Proportional füllend (Rahmen ganz gefüllt, Überstand beschnitten).</summary>
    ProportionalFill,
    /// <summary>Gekachelt.</summary>
    Tile,
}

/// <summary>Umwandlung eines Bildes in 1 Bit.</summary>
public enum DitherMode
{
    /// <summary>Fehlerdiffusion nach Floyd-Steinberg (Plakette 0.1 mit „Rastern“).</summary>
    FloydSteinberg,
    /// <summary>Feste Schwelle (<see cref="ImageItem.Threshold"/>).</summary>
    Threshold,
    /// <summary>Geordnetes Raster (Bayer).</summary>
    Ordered,
    /// <summary>
    /// Automatisch (B7): Plakette wählt je Bild – Strichzeichnungen und Logos mit wenigen Farben mit fester Schwelle,
    /// Fotos und Verläufe mit Floyd-Steinberg.
    /// </summary>
    Auto,
}

/// <summary>
/// Bild, skaliert und als 1-Bit-Grafik (<c>^GFA</c>) gedruckt. Quelle: <see cref="ImageBase64"/> (eingebettet, hat
/// Vorrang) oder <see cref="Path"/> (verknüpft, relativ zum Ordner des Etiketts; mit Platzhalter z. B. <c>{Bild}</c> ein
/// Bild aus einer Variablen).
/// </summary>
public sealed class ImageItem : LabelItem
{
    /// <summary>Eingebettete Bilddaten (Originaldatei) als Base64; leer = verknüpft über <see cref="Path"/>.</summary>
    public string ImageBase64 { get; set; } = "";

    /// <summary>Pfad der verknüpften Datei (absolut oder relativ zum Ordner des Etiketts), auch mit Platzhaltern; null = keiner.</summary>
    public string? Path { get; set; }

    /// <summary>Kennung einer eingebetteten Datei in <see cref="LabelDocument.Assets"/> (Vorrang nach <see cref="ImageBase64"/>, vor <see cref="Path"/>); null = keine.</summary>
    public string? AssetId { get; set; }

    /// <summary>Dateiname beim Einbetten (nur Anzeige und „als Datei speichern“); null = unbekannt.</summary>
    public string? OriginalFileName { get; set; }

    /// <summary>Breite des Rahmens in mm.</summary>
    public double WidthMm { get; set; } = 30;

    /// <summary>Höhe des Rahmens in mm.</summary>
    public double HeightMm { get; set; } = 30;

    /// <summary>Einpassen in den Rahmen.</summary>
    public ImageFit Fit { get; set; } = ImageFit.Stretch;

    /// <summary>Umwandlung in 1 Bit.</summary>
    public DitherMode DitherMode { get; set; } = DitherMode.FloydSteinberg;

    /// <summary>Schwelle für Schwarz (0 … 255).</summary>
    public int Threshold { get; set; } = 128;

    /// <summary>Sicht für Code aus Plakette 0.1: Floyd-Steinberg (true) oder feste Schwelle (false). Wird nicht gespeichert.</summary>
    [JsonIgnore]
    public bool Dither
    {
        get => DitherMode != DitherMode.Threshold;
        set => DitherMode = value ? DitherMode.FloydSteinberg : DitherMode.Threshold;
    }

    /// <summary>Waagerecht spiegeln.</summary>
    public bool MirrorHorizontal { get; set; }

    /// <summary>Senkrecht spiegeln.</summary>
    public bool MirrorVertical { get; set; }

    /// <summary>Mit der Vordergrundfarbe einfärben (jedes nicht weiße, nicht durchsichtige Pixel in <see cref="LabelItem.Color"/>).</summary>
    public bool Colorize { get; set; }

    /// <summary>Variable Bilder auf den Rahmen beschneiden.</summary>
    public bool ClipToFrame { get; set; } = true;

    /// <summary>Breite des Bildes beim Einfügen in mm (für „Originalgröße“); null = unbekannt.</summary>
    public double? OriginalWidthMm { get; set; }

    /// <summary>Höhe des Bildes beim Einfügen in mm; null = unbekannt.</summary>
    public double? OriginalHeightMm { get; set; }

    /// <summary>Seite der Bilddatei (TIFF, PDF), ab 1 (B7).</summary>
    public int Page { get; set; } = 1;

    /// <summary>
    /// Im Drucker ablegen statt in jedem Etikett mitsenden (B7): einmal je Auftrag mit <c>~DG</c> in den Speicher des
    /// Druckers geladen und je Etikett mit <c>^XG</c> abgerufen; null = mit jedem Etikett als <c>^GFA</c>.
    /// </summary>
    public PrinterStorage? StoreInPrinter { get; set; }

    /// <summary>
    /// Beschnittkonturen des Bildes (B7): geschlossene Polygone in mm relativ zur oberen linken Ecke des ungedrehten
    /// Objekts; sichtbar ist das Bild nur innerhalb der Konturen (Regel „nonzero“: gleich umlaufende Konturen vereinigen
    /// sich, gegenläufige schneiden Löcher). null = kein Beschnitt außer dem Rahmen.
    /// </summary>
    public List<List<PointMm>>? ClipContours { get; set; }
}

/// <summary>Symbol aus einer Bibliothek (z. B. GHS, Pfeile, Recycling, Verpackung), als Vektor gezeichnet.</summary>
public sealed class SymbolItem : LabelItem
{
    /// <summary>Bibliothek, z. B. „ghs“.</summary>
    public string Library { get; set; } = "";

    /// <summary>Kennung des Symbols in der Bibliothek, z. B. „ghs01“.</summary>
    public string SymbolId { get; set; } = "";

    /// <summary>Breite in mm.</summary>
    public double WidthMm { get; set; } = 15;

    /// <summary>Höhe in mm.</summary>
    public double HeightMm { get; set; } = 15;
}

/// <summary>
/// Vorlagenbild (E2): ein Scan des alten Etiketts, halbtransparent hinterlegt zum Nachzeichnen. Nur im Designer; es wird nie
/// gedruckt und nie exportiert.
/// </summary>
public sealed class TracingImageItem : LabelItem
{
    /// <summary>Bilddaten als Base64; leer = verknüpft über <see cref="Path"/>.</summary>
    public string ImageBase64 { get; set; } = "";

    /// <summary>Pfad der verknüpften Datei; null = keiner.</summary>
    public string? Path { get; set; }

    /// <summary>Kennung einer eingebetteten Datei in <see cref="LabelDocument.Assets"/>; null = keine.</summary>
    public string? AssetId { get; set; }

    /// <summary>Breite in mm.</summary>
    public double WidthMm { get; set; } = 50;

    /// <summary>Höhe in mm.</summary>
    public double HeightMm { get; set; } = 30;

    /// <summary>Deckkraft in % (1 … 100).</summary>
    public int OpacityPercent { get; set; } = 40;
}
