// SPDX-License-Identifier: MIT
using Plakette.Core.Printing.Languages;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Querprüfung gegen eine Druckersprache, die erst ein späterer Baustein druckt (Spezifikation 0.3 §4.7 Nr. 7): Solange die
/// Sprache als „noch nicht gedruckt“ gilt (<see cref="PrinterLanguageInfo.Implemented"/> im Sprachkatalog), überspringt sich
/// der Test selbst; ab der Zusammenführung ihres Erzeugers läuft er. Ein unbekanntes Kürzel überspringt nicht – der Test
/// läuft und scheitert, damit ein Tippfehler auffällt.
/// </summary>
public sealed class LanguageImplementedFactAttribute : FactAttribute
{
    /// <summary>Test für die Sprache mit dem Kürzel <paramref name="language"/> (JSON-Name, z. B. „jscript“).</summary>
    public LanguageImplementedFactAttribute(string language)
    {
        Language = language;
        if (LanguageImplemented.SkipReason(language) is { } reason) Skip = reason;
    }

    /// <summary>Das Kürzel der Sprache (JSON-Name), gegen die der Test prüft.</summary>
    public string Language { get; }
}

/// <summary>
/// Wie <see cref="LanguageImplementedFactAttribute"/>, für Querprüfungen mit Fällen (<c>[MemberData]</c>, z. B. über alle
/// gemeinsamen Fälle der Sprachen, <see cref="LanguageCases"/>).
/// </summary>
public sealed class LanguageImplementedTheoryAttribute : TheoryAttribute
{
    /// <summary>Test mit Fällen für die Sprache mit dem Kürzel <paramref name="language"/> (JSON-Name, z. B. „brotherQl“).</summary>
    public LanguageImplementedTheoryAttribute(string language)
    {
        Language = language;
        if (LanguageImplemented.SkipReason(language) is { } reason) Skip = reason;
    }

    /// <summary>Das Kürzel der Sprache (JSON-Name), gegen die der Test prüft.</summary>
    public string Language { get; }
}

/// <summary>Gemeinsame Prüfung der beiden Attribute.</summary>
internal static class LanguageImplemented
{
    /// <summary>Grund zum Überspringen; null = die Sprache wird gedruckt (oder ist unbekannt), der Test läuft.</summary>
    public static string? SkipReason(string language) =>
        PrinterLanguageCatalog.Find(language) is { Implemented: false }
            ? $"Die Druckersprache „{language}“ wird noch nicht gedruckt (Spezifikation 0.3 §4.7 Nr. 7)."
            : null;
}
