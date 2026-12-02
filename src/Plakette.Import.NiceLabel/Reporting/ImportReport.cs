// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Plakette.Import.NiceLabel.Reporting;

/// <summary>Ergebnisart eines Berichtseintrags.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReportStatus>))]
public enum ReportStatus
{
    /// <summary>Inhalt wurde vollständig in das Zwischenmodell übernommen.</summary>
    Uebernommen,

    /// <summary>Inhalt wurde übernommen, aber abgeleitet, ergänzt oder vereinfacht.</summary>
    Angenaehert,

    /// <summary>Inhalt wurde nicht übernommen (Grund im Eintrag).</summary>
    NichtUebernommen,
}

/// <summary>Fachlicher Bereich eines Berichtseintrags.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReportCategory>))]
public enum ReportCategory
{
    /// <summary>Datei, Container, Manifest.</summary>
    Datei,
    /// <summary>Sicherheit (Passwörter, Sperren, Grenzwerte).</summary>
    Sicherheit,
    /// <summary>Etikett als Ganzes (Medium, Layout, Seiten).</summary>
    Etikett,
    /// <summary>Etikettenobjekt.</summary>
    Objekt,
    /// <summary>Variable, Zähler, Datum/Zeit.</summary>
    Variable,
    /// <summary>Funktion.</summary>
    Funktion,
    /// <summary>Datenbank.</summary>
    Datenbank,
    /// <summary>Drucker, Druckszenario, Schneidwerk.</summary>
    Druck,
    /// <summary>RFID.</summary>
    Rfid,
    /// <summary>Skript (nie ausgeführt).</summary>
    Skript,
    /// <summary>Formular (.nsln/.xff).</summary>
    Formular,
    /// <summary>Verweis zwischen Elementen.</summary>
    Verweis,
    /// <summary>Einzelne Eigenschaft oder unbekanntes Element.</summary>
    Eigenschaft,
}

/// <summary>Ein Eintrag im Import-Bericht.</summary>
public sealed class ReportEntry
{
    /// <summary>Ergebnis.</summary>
    public ReportStatus Status { get; init; }

    /// <summary>Fachlicher Bereich.</summary>
    public ReportCategory Category { get; init; }

    /// <summary>Was betroffen ist, z. B. „Text 'Titel'“.</summary>
    public string Subject { get; init; } = "";

    /// <summary>Begründung bzw. Erläuterung (deutsch).</summary>
    public string Reason { get; init; } = "";

    /// <summary>Ort in der Datei, z. B. „Formats/Etikett: /DocumentDesigns/DocumentDesign[1]/Items/Item[3]“.</summary>
    public string Location { get; init; } = "";

    /// <summary>
    /// Sprachunabhängiger Code für Fälle, die nur beim Lesen sichtbar sind (z. B. „source.container.path“); der
    /// Plakette-Bericht übernimmt diese Einträge mit <see cref="Arguments"/>. null = im Zwischenmodell sichtbar, der
    /// Plakette-Bericht entsteht aus dem Modell.
    /// </summary>
    public string? Code { get; init; }

    /// <summary>Werte zu <see cref="Code"/> (bereinigt, ohne Geheimnisse).</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];
}

/// <summary>Import-Bericht einer Datei: übernommen, angenähert, nicht übernommen.</summary>
public sealed class ImportReport
{
    private readonly List<ReportEntry> _entries = [];
    private readonly object _lock = new();

    /// <summary>Name der importierten Datei (ohne Verzeichnis).</summary>
    public string FileName { get; init; } = "";

    /// <summary>Erkanntes Quellformat (z. B. „nlbl“, „lbl“).</summary>
    public string SourceFormat { get; set; } = "";

    /// <summary>Alle Einträge in Reihenfolge des Imports.</summary>
    public IReadOnlyList<ReportEntry> Entries
    {
        get { lock (_lock) { return _entries.ToArray(); } }
    }

    /// <summary>Anzahl übernommener Einträge.</summary>
    public int CountUebernommen => Count(ReportStatus.Uebernommen);

    /// <summary>Anzahl angenäherter Einträge.</summary>
    public int CountAngenaehert => Count(ReportStatus.Angenaehert);

    /// <summary>Anzahl nicht übernommener Einträge.</summary>
    public int CountNichtUebernommen => Count(ReportStatus.NichtUebernommen);

    /// <summary>Fügt einen Eintrag hinzu. Texte werden vorher von Geheimnissen bereinigt.</summary>
    public void Add(ReportStatus status, ReportCategory category, string subject, string reason, string location = "", string? code = null, params string[] arguments)
    {
        var entry = new ReportEntry
        {
            Status = status,
            Category = category,
            Subject = Scrub(subject),
            Reason = Scrub(reason),
            Location = Scrub(location),
            Code = code,
            Arguments = arguments.Select(Scrub).ToArray(),
        };
        lock (_lock) { _entries.Add(entry); }
    }

    /// <summary>Kurzform für „übernommen“.</summary>
    public void Ok(ReportCategory category, string subject, string reason = "übernommen", string location = "", string? code = null, params string[] arguments)
        => Add(ReportStatus.Uebernommen, category, subject, reason, location, code, arguments);

    /// <summary>Kurzform für „angenähert“.</summary>
    public void Approx(ReportCategory category, string subject, string reason, string location = "", string? code = null, params string[] arguments)
        => Add(ReportStatus.Angenaehert, category, subject, reason, location, code, arguments);

    /// <summary>Kurzform für „nicht übernommen“.</summary>
    public void Missing(ReportCategory category, string subject, string reason, string location = "", string? code = null, params string[] arguments)
        => Add(ReportStatus.NichtUebernommen, category, subject, reason, location, code, arguments);

    private int Count(ReportStatus s)
    {
        lock (_lock) { return _entries.Count(e => e.Status == s); }
    }

    /// <summary>Filter, der Passwörter aus allen Texten entfernt (Standard plus Passwörter des Aufrufers).</summary>
    internal Security.SecretScrubber Scrubber { get; set; } = Security.SecretScrubber.None;

    private string Scrub(string text) => Scrubber.Scrub(text);
}
