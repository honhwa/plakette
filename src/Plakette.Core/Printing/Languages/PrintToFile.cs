// SPDX-License-Identifier: MIT
using Plakette.Core.Extensibility;
using Plakette.Core.Format;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// „Druck in Datei“ (Spezifikation 0.3 §4.2): Endung, Dateityp und Muster des Speichern-Dialogs je Sprache aus dem Katalog
/// und der Schutz der Etikettendateien – Druckdaten landen nie in einer Datei, die Plakette als Etikett öffnen kann.
/// </summary>
public static class PrintToFile
{
    /// <summary>
    /// Ist <paramref name="path"/> eine Etikettendatei, in die nie Druckdaten geschrieben werden dürfen: <c>.plakette</c>,
    /// die Vorlagen anderer Etikettenprogramme (<see cref="LabelImport.ModuleOnlyExtensions"/>) und jede Endung eines
    /// geladenen Importmoduls für Etiketten? Endungen von Druckdaten (die Sprachen des Katalogs und der Import von
    /// Druckdaten, z. B. <c>.zpl</c>/<c>.prn</c>/<c>.txt</c>) zählen nicht dazu.
    /// </summary>
    /// <param name="path">Ziel (auch relativ).</param>
    /// <param name="catalog">Die geladenen Module; null = <see cref="PlaketteModules.Current"/>.</param>
    public static bool IsLabelTarget(string path, ModuleCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (LabelFile.IsLabelPath(path)) return true;
        string extension;
        try
        {
            extension = Path.GetExtension(Path.GetFullPath(path.Trim()));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            extension = Path.GetExtension(path.Trim());
        }
        if (extension.Length == 0) return false;
        if (LabelImport.ModuleOnlyExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return true;
        if (PrinterLanguageCatalog.All.Any(i => i.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase))) return false;
        catalog ??= PlaketteModules.Current;
        // Importer von Druckdaten (ZPL, ab C18 auch die übrigen Druckersprachen) lesen keine Etikettendateien
        return catalog.Importers.Any(i => i is not (Import.Zpl.ZplImporter or Import.Printer.PrinterDataImporter or Import.PrinterCode.IPrinterCodeImporter)
            && i.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Endung ohne Punkt für den Speichern-Dialog (z. B. „epl“; Raster „pdf“).</summary>
    public static string DefaultExtension(Model.PrinterLanguage language) => PrinterLanguages.Extension(language).TrimStart('.');

    /// <summary>Muster des Speichern-Dialogs (z. B. „*.epl“).</summary>
    public static string Pattern(Model.PrinterLanguage language) => "*" + PrinterLanguages.Extension(language);

    /// <summary>MIME-Typ für den Speichern-Dialog: PDF beim Raster, sonst wie bisher bei ZPL Text.</summary>
    public static string MimeType(Model.PrinterLanguage language) =>
        !PrinterLanguages.IsRaw(language) ? "application/pdf" : "text/plain";

    /// <summary>
    /// Die gedruckte Sprache, deren Endung <paramref name="path"/> trägt (z. B. „.epl“ → EPL2, „.pdf“ → Raster); null = keine
    /// Endung einer Sprache.
    /// </summary>
    public static Model.PrinterLanguage? LanguageOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string extension = Path.GetExtension(path.Trim());
        if (extension.Length == 0) return null;
        return PrinterLanguageCatalog.Implemented.FirstOrDefault(i => i.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase))?.Language;
    }

    /// <summary>Hängt die Endung der Sprache an, wenn <paramref name="path"/> keine hat.</summary>
    public static string WithExtension(string path, Model.PrinterLanguage language)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Path.GetExtension(path).Length == 0 ? path + PrinterLanguages.Extension(language) : path;
    }
}
