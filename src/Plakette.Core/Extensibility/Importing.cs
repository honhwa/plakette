// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Extensibility;

/// <summary>
/// Liest eine fremde Datei (z. B. ZPL, Etiketten anderer Programme) in ein Dokument der Formatversion 2. Nur lesen: gespeichert
/// wird immer <c>.plakette</c>. Ein Importer kennt Plakettes Kern, der Kern kennt keinen Importer (Module, siehe
/// <see cref="ModuleCatalog"/>).
/// </summary>
public interface ILabelImporter
{
    /// <summary>Feste Kennung (z. B. „zpl“), auch für geheime Werte und Optionen.</summary>
    string Id { get; }

    /// <summary>Name für die Oberfläche in der aktuellen Sprache.</summary>
    string DisplayName { get; }

    /// <summary>Endungen mit Punkt in Kleinbuchstaben (z. B. „.zpl“, „.prn“).</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Meldungstexte zu den Codes des Berichts (je Sprache); null = Plakette zeigt Code und Werte.</summary>
    IImportMessages? Messages { get; }

    /// <summary>Kann der Importer die Datei lesen? <paramref name="header"/> sind ihre ersten Bytes (höchstens 4 KiB). Wirft nicht.</summary>
    bool CanImport(string fileName, ReadOnlySpan<byte> header);

    /// <summary>
    /// Liest die Datei. Bösartige oder kaputte Daten (zu groß, zu tief verschachtelt, Pfade mit „..“) werden mit
    /// <see cref="LabelImportException"/> abgelehnt; geheime Werte stehen nie in Meldung, Bericht oder Dokument.
    /// </summary>
    /// <param name="input">Die Daten (lesbar, nicht unbedingt durchsuchbar).</param>
    /// <param name="sourceName">Dateiname für Bericht und <see cref="LabelDefinition.OriginalFileName"/>.</param>
    /// <param name="options">Optionen, geheime Werte, Grenzen.</param>
    /// <param name="cancellationToken">Abbruch.</param>
    ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken);
}

/// <summary>Optionen eines Imports.</summary>
public sealed class ImportOptions
{
    /// <summary>Voller Pfad der Quelle (für relative Bild- und Datenbankpfade); null = unbekannt.</summary>
    public string? SourcePath { get; init; }

    /// <summary>Einstellungen ohne Geheimnisse je Importer (z. B. „codepage“ → „1252“).</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Geheime Werte, die der Benutzer überschrieben hat (z. B. ein Passwort); null = keine.</summary>
    public ISecretSource? Secrets { get; init; }

    /// <summary>Kultur der Meldungen; null = Oberfläche.</summary>
    public CultureInfo? Culture { get; init; }

    /// <summary>Größte Eingabe in Bytes (Schutz vor Bomben); Standard 256 MiB.</summary>
    public long MaxInputBytes { get; init; } = 256L * 1024 * 1024;
}

/// <summary>Ergebnis eines Imports.</summary>
/// <param name="Document">Das gelesene Dokument (noch nicht normalisiert; <see cref="LabelImport"/> normalisiert).</param>
/// <param name="Report">Was übernommen, angenähert oder nicht übernommen wurde.</param>
public sealed record ImportResult(LabelDocument Document, ImportReport Report);

/// <summary>Wie ein Element der Quelle im Dokument ankam (E12).</summary>
public enum ImportOutcome
{
    /// <summary>1:1 übernommen.</summary>
    Taken,
    /// <summary>Angenähert (z. B. Schrift ersetzt, Skript als Formel).</summary>
    Approximated,
    /// <summary>Nicht übernommen (fehlt).</summary>
    Missing,
}

/// <summary>Ein Eintrag des Import-Berichts, sprachunabhängig: Code und Werte, übersetzt beim Anzeigen.</summary>
/// <param name="Outcome">Übernommen, angenähert oder fehlt.</param>
/// <param name="Code">Feste Kennung des Falls (z. B. „font.substituted“), vom Importer festgelegt.</param>
/// <param name="Arguments">Werte für die Meldung (keine Geheimnisse).</param>
/// <param name="Location">Stelle in der Quelle (z. B. „Etikett 1 / Objekt „Titel““); null = Datei.</param>
/// <param name="ItemId">Kennung des Objekts im neuen Dokument; null = keins.</param>
public sealed record ImportReportEntry(ImportOutcome Outcome, string Code, IReadOnlyList<string> Arguments, string? Location = null, string? ItemId = null);

/// <summary>Übersetzt die Codes eines Importers.</summary>
public interface IImportMessages
{
    /// <summary>Meldung zu <paramref name="code"/> mit <paramref name="arguments"/> in <paramref name="culture"/>; null = unbekannter Code.</summary>
    string? Format(string code, IReadOnlyList<string> arguments, CultureInfo culture);
}

/// <summary>Bericht eines Imports (E12) für Oberfläche, Befehlszeile und Stapel-Umwandlung (E13).</summary>
public sealed class ImportReport
{
    /// <summary>Neuer Bericht.</summary>
    public ImportReport(string importerId, string sourceName)
    {
        ImporterId = importerId ?? "";
        SourceName = sourceName ?? "";
    }

    /// <summary>Kennung des Importers.</summary>
    public string ImporterId { get; }

    /// <summary>Name der Quelle.</summary>
    public string SourceName { get; }

    /// <summary>Einträge in der Reihenfolge der Quelle.</summary>
    public List<ImportReportEntry> Entries { get; } = [];

    /// <summary>Fügt einen Eintrag an.</summary>
    public void Add(ImportOutcome outcome, string code, string? location = null, string? itemId = null, params string[] arguments) =>
        Entries.Add(new ImportReportEntry(outcome, code, arguments, location, itemId));

    /// <summary>Anzahl der Einträge mit diesem Ergebnis.</summary>
    public int Count(ImportOutcome outcome) => Entries.Count(e => e.Outcome == outcome);

    /// <summary>
    /// Ein Eintrag als Text: Ergebnis, Stelle und die Meldung des Importers – oder Code und Werte, wenn er den Code nicht
    /// übersetzt.
    /// </summary>
    public static string Describe(ImportReportEntry entry, IImportMessages? messages, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        culture ??= CultureInfo.CurrentUICulture;
        string outcome = entry.Outcome switch
        {
            ImportOutcome.Taken => Strings.Core_Import_Outcome_Taken,
            ImportOutcome.Approximated => Strings.Core_Import_Outcome_Approximated,
            _ => Strings.Core_Import_Outcome_Missing,
        };
        string message = messages?.Format(entry.Code, entry.Arguments, culture)
            ?? (entry.Arguments.Count == 0 ? entry.Code : entry.Code + " (" + string.Join(", ", entry.Arguments) + ")");
        return entry.Location is null
            ? string.Format(culture, Strings.Core_Import_Entry, outcome, message)
            : string.Format(culture, Strings.Core_Import_EntryAt, outcome, entry.Location, message);
    }
}

/// <summary>
/// Maschinenlesbarer Grund eines gescheiterten Imports, auf den Oberfläche und Befehlszeile gezielt reagieren können
/// (z. B. nach einem Passwort fragen); <see cref="None"/> = ein gewöhnlicher Fehler.
/// </summary>
public enum ImportProblem
{
    /// <summary>Kein besonderer Grund (die Meldung sagt alles).</summary>
    None,
    /// <summary>Die Datei ist mit einem Passwort geschützt, und es wurde keins übergeben.</summary>
    PasswordRequired,
    /// <summary>Das übergebene Passwort passt nicht.</summary>
    PasswordWrong,
}

/// <summary>Ein Import ist gescheitert; die Meldung ist übersetzt und enthält keine Geheimnisse.</summary>
public sealed class LabelImportException : Exception
{
    /// <summary>Mit Meldung.</summary>
    public LabelImportException(string message) : base(message) { }

    /// <summary>Mit Meldung und Ursache.</summary>
    public LabelImportException(string message, Exception inner) : base(message, inner) { }

    /// <summary>
    /// Mit Meldung und maschinenlesbarem Grund: welcher geheime Wert (<paramref name="importerId"/> und
    /// <paramref name="secretKey"/> wie in <see cref="ISecretSource.Get"/>) fehlt bzw. nicht passt. Der Wert selbst steht nie darin.
    /// </summary>
    public LabelImportException(string message, ImportProblem problem, string importerId, string secretKey) : base(message)
    {
        Problem = problem;
        ImporterId = importerId;
        SecretKey = secretKey;
    }

    /// <summary>Grund für Oberfläche und Befehlszeile; <see cref="ImportProblem.None"/> = gewöhnlicher Fehler.</summary>
    public ImportProblem Problem { get; }

    /// <summary>Kennung des Importers, dessen geheimer Wert gebraucht wird; null = keiner.</summary>
    public string? ImporterId { get; }

    /// <summary>Schlüssel des geheimen Werts (z. B. das Passwort des Containers); null = keiner.</summary>
    public string? SecretKey { get; }
}
