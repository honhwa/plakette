// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Rendering;

// Bild: was Vorschau und Druck von ImageItem darstellen (B7: alles außer freier Drehung, die B4 umsetzt)
internal static partial class RenderSupport
{
    // Alle Quellen (eingebettet, eingebettete Datei, verknüpft, aus Daten), alle Formate, Einpassen, Beschneiden, Spiegeln,
    // Einfärben mit der Farbe des Objekts (Colors: die Farbe färbt nur das Bild), alle Rasterarten, Seite der Datei und Ablage im Drucker
    private static ItemSupport ImageSupport => new(
    [
        "imageBase64",
        "path",
        "assetId",
        "originalFileName",
        "widthMm",
        "heightMm",
        "fit",
        "ditherMode",
        "threshold",
        "mirrorHorizontal",
        "mirrorVertical",
        "colorize",
        "clipToFrame",
        "originalWidthMm",
        "originalHeightMm",
        "page",
        "storeInPrinter",
        "clipContours",
    ], Colors: true);

}
