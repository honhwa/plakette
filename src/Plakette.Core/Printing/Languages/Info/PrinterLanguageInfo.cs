// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Status;
using Plakette.Core.Model;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Alles, was eine Druckersprache ausmacht, in einem Objekt (Spezifikation 0.3 §4.2): Name, Endung, Umsetzung, Fähigkeiten,
/// Erkennung im Treibernamen, Statusabfrage, Formatversion, Standardprofil, Punktraster und Erzeuger. Jede Sprache hat
/// ihre eigene Datei unter <c>Printing/Languages/Info/</c>; <see cref="PrinterLanguageCatalog"/> listet sie.
/// </summary>
/// <param name="Language">Der Wert der Aufzählung.</param>
/// <param name="Key">Das Kürzel = JSON-Name im Dateiformat (z. B. „jscript“), auch für <c>--druckersprache</c>.</param>
/// <param name="DisplayName">Anzeigename in der Sprache der Oberfläche.</param>
/// <param name="Extension">Dateiendung für „Druck in Datei“ mit Punkt (Raster: <c>.pdf</c>).</param>
/// <param name="FileTypeName">Name des Dateityps im Speichern-Dialog in der Sprache der Oberfläche.</param>
/// <param name="Implemented">false = „noch nicht gedruckt“: fehlt in jeder Auswahl, ein Etikett damit meldet <c>setup.printer.language</c>.</param>
/// <param name="Support">Umgesetzte Einstellungen über die Grundliste hinaus (§4.3).</param>
/// <param name="Capabilities">Fähigkeiten; Profile dürfen sie nur einschränken.</param>
/// <param name="DriverKeywords">Wörter im Treibernamen, an denen die Sprache erkannt wird (ganze Wörter, ohne Groß-/Kleinschreibung).</param>
/// <param name="Status">Statusabfrage; null = keine.</param>
/// <param name="MinFormatVersion">Kleinste Formatversion einer Datei, die die Sprache bindet (2; 3 für Sprachen aus 0.3, E1).</param>
/// <param name="DefaultProfileId">Profil ohne passende Profilkennung des Druckers; null = das erste Profil der Sprache.</param>
/// <param name="DotsPerMm">Punktraster je Auflösung (§4.6).</param>
public sealed record PrinterLanguageInfo(
    PrinterLanguage Language,
    string Key,
    Func<string> DisplayName,
    string Extension,
    Func<string> FileTypeName,
    bool Implemented,
    LanguageSupport Support,
    LanguageCapabilities Capabilities,
    IReadOnlyList<string> DriverKeywords,
    IPrinterStatusProtocol? Status,
    int MinFormatVersion,
    string? DefaultProfileId,
    Func<int, double> DotsPerMm)
{
    /// <summary>Der Erzeuger einer Rohsprache; null für ZPL (eigener <c>ZplWriter</c>) und Raster.</summary>
    internal Func<LabelDocument, LanguageWriter>? CreateWriter { get; init; }

    /// <summary>Sendet die Sprache Rohdaten an den Drucker (false nur für Raster über den Treiber bzw. als PDF)?</summary>
    public bool Raw { get; init; } = true;

    /// <summary>Das Punktraster bei <paramref name="dpi"/> (§4.6).</summary>
    public DotPitch Pitch(int dpi) => DotPitch.Of(dpi, DotsPerMm);
}
