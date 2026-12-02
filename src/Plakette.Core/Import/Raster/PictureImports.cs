// SPDX-License-Identifier: MIT
using Plakette.Core.Extensibility;

namespace Plakette.Core.Import.Raster;

/// <summary>
/// Die Importer, die aus einem Bild ein Etikett machen (Spezifikation §7 C18c): Bilddateien
/// (<see cref="ImageFileImporter"/>) und Brother-Rasterdaten (<see cref="BrotherRasterImporter"/>). Ihre Etiketten haben
/// keine Datenquellen; Bilddateien gehören außerdem nicht in die Umwandlung ganzer Ordner (Vorlagenordner enthalten Logos
/// und Hintergrundbilder, die keine Etiketten werden sollen).
/// </summary>
public static class PictureImports
{
    /// <summary>Liefert der Importer <paramref name="importerId"/> nur ein Bild, nie Datenquellen (Variablen, Funktionen)?</summary>
    public static bool IsPictureImporter(string? importerId) =>
        string.Equals(importerId, ImageFileImporter.ImporterId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(importerId, BrotherRasterImporter.ImporterId, StringComparison.OrdinalIgnoreCase);

    /// <summary>Bleibt der Importer bei der Umwandlung ganzer Ordner außen vor (Bilddateien)? Rasterdaten (<c>.bin</c>) nicht.</summary>
    public static bool IsSkippedInFolders(ILabelImporter importer)
    {
        ArgumentNullException.ThrowIfNull(importer);
        return string.Equals(importer.Id, ImageFileImporter.ImporterId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Lesen die Endung von <paramref name="path"/> nur Importer, die ein Bild liefern (keine Datenquellen)? false, wenn
    /// kein Importer sie liest.
    /// </summary>
    public static bool OnlyPictureImporters(ModuleCatalog catalog, string path)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(path);
        var extension = Path.GetExtension(path);
        var matching = catalog.Importers.Where(i => i.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)).ToList();
        return matching.Count > 0 && matching.All(i => IsPictureImporter(i.Id));
    }
}
