// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Der Katalog der Druckersprachen (Spezifikation 0.3 §4.2): je Sprache eine <see cref="PrinterLanguageInfo"/> aus ihrer Datei
/// unter <c>Printing/Languages/Info/</c>. Namen, Endungen, Erzeuger, umgesetzte Einstellungen, Fähigkeiten, Treibererkennung,
/// Statusabfrage, Formatversion, Standardprofil und Punktraster stehen nur dort; der Rest von Plakette liest sie hier.
/// </summary>
public static class PrinterLanguageCatalog
{
    /// <summary>
    /// Alle Beschreibungen in der Reihenfolge der Auswahl: ZPL, EPL2, CPCL, TSPL, DPL, SBPL, cab JScript, Brother QL raster,
    /// Brother P-touch raster, Raster – auch die noch nicht gedruckten (<see cref="PrinterLanguageInfo.Implemented"/>).
    /// </summary>
    public static IReadOnlyList<PrinterLanguageInfo> All =>
        s_notPrintedForTests.Value is { } hidden ? [.. s_all.Select(i => hidden.Contains(i.Language) ? i with { Implemented = false } : i)] : s_all;

    /// <summary>Die Beschreibungen aus den Info-Dateien, unverändert.</summary>
    private static readonly IReadOnlyList<PrinterLanguageInfo> s_all =
    [
        ZplLanguage.Info,
        Epl2Language.Info,
        CpclLanguage.Info,
        TsplLanguage.Info,
        DplLanguage.Info,
        SbplLanguage.Info,
        JscriptLanguage.Info,
        BrotherQlLanguage.Info,
        // Nachtrag 0.3 (§7 C14): Brother P-touch-Raster, wie die übrigen Kürzel vor Raster
        BrotherPtLanguage.Info,
        RasterLanguage.Info,
    ];

    /// <summary>Sprachen, die im laufenden Testablauf als „noch nicht gedruckt“ gelten (<see cref="TreatAsNotPrintedForTests"/>).</summary>
    private static readonly AsyncLocal<PrinterLanguage[]?> s_notPrintedForTests = new();

    /// <summary>
    /// Nur Tests: <paramref name="languages"/> gelten bis zum Freigeben des Ergebnisses als bekannt, aber „noch nicht gedruckt“
    /// (<see cref="PrinterLanguageInfo.Implemented"/> = false, §4.1). Seit C2 und C4 druckt Plakette jede bekannte Sprache;
    /// die Regeln für noch nicht gedruckte Sprachen (eine spätere Sprache aus einer neueren Version des Katalogs) bleiben so
    /// prüfbar. Gilt nur im aufrufenden Ablauf (<see cref="AsyncLocal{T}"/>), parallel laufende Tests sehen den Katalog unverändert.
    /// </summary>
    internal static IDisposable TreatAsNotPrintedForTests(params PrinterLanguage[] languages)
    {
        var before = s_notPrintedForTests.Value;
        s_notPrintedForTests.Value = [.. before ?? [], .. languages];
        return new Restore(() => s_notPrintedForTests.Value = before);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>Die gedruckten Sprachen (Auswahllisten) in derselben Reihenfolge.</summary>
    public static IReadOnlyList<PrinterLanguageInfo> Implemented => [.. All.Where(i => i.Implemented)];

    /// <summary>Die Beschreibung einer Sprache; null für einen Wert, den diese Plakette nicht kennt (spätere Version).</summary>
    public static PrinterLanguageInfo? Find(PrinterLanguage language)
    {
        foreach (var info in All)
            if (info.Language == language) return info;
        return null;
    }

    /// <summary>Die Beschreibung zu einem Kürzel (JSON-Name wie „jscript“, ohne Groß-/Kleinschreibung); null = unbekannt.</summary>
    public static PrinterLanguageInfo? Find(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var text = key.Trim();
        foreach (var info in All)
            if (info.Key.Equals(text, StringComparison.OrdinalIgnoreCase)) return info;
        return null;
    }

    /// <summary>Wird die Sprache gedruckt (bekannt und <see cref="PrinterLanguageInfo.Implemented"/>)?</summary>
    public static bool IsImplemented(PrinterLanguage language) => Find(language) is { Implemented: true };

    /// <summary>Das Punktraster einer Sprache bei <paramref name="dpi"/> (§4.6); unbekannte Sprache: das der ZPL-Drucker.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> ist nicht positiv.</exception>
    public static DotPitch Pitch(PrinterLanguage language, int dpi) => DotPitch.Of(dpi, Find(language)?.DotsPerMm);

    /// <summary>
    /// Die kleinste Formatversion, die eine Datei mit einer Bindung an <paramref name="language"/> braucht (E1); 2 für jede
    /// Sprache aus 0.2. Ein Wert, den diese Plakette nicht kennt (z. B. aus einer späteren Version), braucht die höchste
    /// lesbare Version – sonst läse Plakette 0.2 die Datei und druckte sie still als ZPL.
    /// </summary>
    public static int MinFormatVersion(PrinterLanguage language) => Find(language)?.MinFormatVersion ?? LabelDocument.CurrentFormatVersion;
}
