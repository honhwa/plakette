// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

// Objektarten von B4 (das Textfeld setzt B5): Invertierungsfläche, Polygon, formatierter Text, Text auf Bogen, Symbol, Vorlagenbild,
// Tabelle, RFID- und NFC-Tag
internal static partial class RenderSupport
{
    private static ItemSupport InverseSupport => new([
        "widthMm",
        "heightMm",
    ]);

    private static ItemSupport PolygonSupport => new(
        [
            "points",
            "closed",
            "thicknessMm",
            "outlineStyle",
            "fillStyle",
            "fillColor",
            "arrowStart",
            "arrowEnd",
            "arrowSizeMm",
        ],
        Colors: true);

    /// <summary>Formatierter Text: Absätze mit Ausrichtung und Zeilenabstand, Stücke mit Schrift, Stil und Farbe; rechts nach links kommt mit B5.</summary>
    private static ItemSupport RichTextSupport => new(
        [
            "widthMm",
            "heightMm",
            "paragraphs",
            "autoFit",
            "autoFitMinFontMm",
            "ignoreOverflow",
            // Rechts nach links mit Formung (R1-Rest, B5: Bidi und TextShaper)
            "rightToLeft",
        ],
        Colors: true);

    /// <summary>Text auf Bogen: Grafikschrift (die Druckerschrift wird wie ihre Vorschau gezeichnet), Laufweite, Ausrichtung am Startwinkel.</summary>
    private static ItemSupport ArcTextSupport => new(
        [
            "content",
            "font",
            "fontHeightMm",
            "fontWidthMm",
            "fontFamily",
            "bold",
            "italic",
            "characterSpacingMm",
            "alignment",
            "widthMm",
            "heightMm",
            "startAngle",
            "characterAngle",
            "clockwise",
        ],
        Colors: true);

    private static ItemSupport SymbolSupport => new(
        [
            "library",
            "symbolId",
            "widthMm",
            "heightMm",
        ],
        Colors: true);

    /// <summary>Vorlagenbild (nur Designer): eingebettete Daten, eingebettete Datei des Dokuments oder verknüpfte Datei in jedem Format von B7.</summary>
    private static ItemSupport TracingImageSupport => new(
        [
            "imageBase64",
            "path",
            "assetId",
            "widthMm",
            "heightMm",
            "opacityPercent",
        ]);

    /// <summary>Tabelle: Linien und Zellen; die Objekte der Zellen prüft die Anordnung einzeln.</summary>
    private static ItemSupport TableSupport => new(
        [
            "columns",
            "rows",
            "borderThicknessMm",
            "borderStyle",
            "innerBorders",
            "cellPaddingMm",
        ],
        // Gedreht bzw. beschnitten mit ihren Zellen als ein Bild (CompositeDrawing, wie Gruppen)
        Colors: true);

    /// <summary>RFID-Tag: unsichtbar, im Designer eine Marke; was auf den Tag geschrieben wird, druckt erst B10.</summary>
    private static ItemSupport RfidSupport => new([
        "writeEnabled",
        "tagType",
        "fields",
        "accessPassword",
        "killPassword",
        "readPower",
        "writePower",
        "antenna",
        "programPositionMm",
        "retries",
        "maxBadTags",
        "verifyWrite",
        "checkValidEpc",
        "eas",
        "feedWithoutPrint",
        "powerLevel",
        "marginRead",
        // B10: Einrichtung ^RS, Treibereinstellungen (nur weitergegeben)
        "voidLengthMm",
        "errorHandling",
        "printerSettings",
    ]);

    /// <summary>NFC-Tag: unsichtbar, im Designer eine Marke; die Kodierung baut B17.</summary>
    private static ItemSupport NfcSupport => new([
        "data",
        "tagType",
        "lock",
    ]);
}
