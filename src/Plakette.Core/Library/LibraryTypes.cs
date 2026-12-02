// SPDX-License-Identifier: MIT
namespace Plakette.Core.Library;

/// <summary>Wer in der Bibliothek arbeitet: Name (für Versionen, Freigaben, Sperren) und Rechner.</summary>
/// <param name="Name">Angezeigter Name, z. B. der Anmeldename oder ein eingestellter Name.</param>
/// <param name="Machine">Rechnername.</param>
public sealed record LibraryUser(string Name, string Machine)
{
    /// <summary>
    /// Der Benutzer dieses Prozesses: <paramref name="configuredName"/> (Einstellung), sonst der Anmeldename; dazu der
    /// Rechnername.
    /// </summary>
    public static LibraryUser Current(string? configuredName = null) =>
        new(string.IsNullOrWhiteSpace(configuredName) ? Environment.UserName : configuredName.Trim(), Environment.MachineName);

    /// <summary>Derselbe Benutzer am selben Rechner (ohne Groß-/Kleinschreibung)?</summary>
    public bool Same(string name, string machine) =>
        string.Equals(Name, name, StringComparison.OrdinalIgnoreCase) && string.Equals(Machine, machine, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Wie eine Version entstand.</summary>
public enum LibraryVersionKind
{
    /// <summary>Neu angelegt oder geändert eingecheckt.</summary>
    Commit,
    /// <summary>Zurückgerollt: Inhalt einer älteren Version als neue Version.</summary>
    Rollback,
    /// <summary>Aus einer fremden Datei umgewandelt (Stapel-Umwandlung, Import).</summary>
    Import,
    /// <summary>Aus dem Papierkorb wiederhergestellt.</summary>
    Restore,
}

/// <summary>Eine Version einer Vorlage.</summary>
/// <param name="Number">Laufende Nummer ab 1.</param>
/// <param name="Comment">Kommentar beim Einchecken (kann leer sein).</param>
/// <param name="User">Wer die Version angelegt hat.</param>
/// <param name="Machine">Rechner, an dem sie entstand.</param>
/// <param name="Time">Zeitpunkt.</param>
/// <param name="Sha256">Prüfsumme des Inhalts (hex, klein).</param>
/// <param name="Size">Größe in Bytes.</param>
/// <param name="Kind">Wie die Version entstand.</param>
/// <param name="BasedOn">Bei einem Zurückrollen die Nummer der übernommenen Version, sonst null.</param>
public sealed record LibraryVersion(int Number, string Comment, string User, string Machine, DateTimeOffset Time, string Sha256, long Size,
    LibraryVersionKind Kind = LibraryVersionKind.Commit, int? BasedOn = null);

/// <summary>Eine Freigabe (oder ihr Widerruf) mit Name und Zeit.</summary>
/// <param name="Version">Freigegebene Version.</param>
/// <param name="User">Wer freigegeben hat.</param>
/// <param name="Machine">Rechner.</param>
/// <param name="Time">Zeitpunkt.</param>
/// <param name="Comment">Kommentar (kann leer sein).</param>
/// <param name="Revoked">true = Widerruf der bis dahin geltenden Freigabe.</param>
public sealed record LibraryApproval(int Version, string User, string Machine, DateTimeOffset Time, string Comment, bool Revoked = false);

/// <summary>Wer eine Vorlage zum Bearbeiten ausgecheckt hat.</summary>
/// <param name="User">Benutzer.</param>
/// <param name="Machine">Rechner.</param>
/// <param name="Time">Seit wann.</param>
public sealed record LibraryCheckOut(string User, string Machine, DateTimeOffset Time);

/// <summary>Eine Vorlage der Bibliothek, wie sie gerade auf der Platte steht.</summary>
/// <param name="Path">Pfad relativ zur Bibliothek mit „/“, z. B. „Versand/Paket.plakette“.</param>
/// <param name="Tags">Schlagwörter.</param>
/// <param name="Description">Beschreibung.</param>
/// <param name="Versions">Alle Versionen, älteste zuerst.</param>
/// <param name="Approval">Geltende Freigabe; null = nicht freigegeben.</param>
/// <param name="CheckOut">Ausgecheckt von; null = frei.</param>
/// <param name="Modified">Die Datei weicht von der letzten Version ab (bearbeitet, noch nicht eingecheckt, oder von außen geändert).</param>
/// <param name="FileTime">Letzte Änderung der Datei.</param>
/// <param name="Size">Größe der Datei.</param>
public sealed record LibraryEntry(string Path, IReadOnlyList<string> Tags, string Description, IReadOnlyList<LibraryVersion> Versions,
    LibraryApproval? Approval, LibraryCheckOut? CheckOut, bool Modified, DateTimeOffset FileTime, long Size)
{
    /// <summary>Dateiname ohne Ordner und Endung.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Ordner relativ zur Bibliothek („“ = oberste Ebene).</summary>
    public string Folder => Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : "";

    /// <summary>Letzte Version; null = noch nie eingecheckt.</summary>
    public LibraryVersion? Latest => Versions.Count == 0 ? null : Versions[^1];

    /// <summary>Ist die letzte Version freigegeben?</summary>
    public bool LatestApproved => Approval is not null && Latest is { } latest && Approval.Version == latest.Number && !Modified;
}

/// <summary>Ein Eintrag im Papierkorb der Bibliothek.</summary>
/// <param name="Id">Kennung im Papierkorb.</param>
/// <param name="OriginalPath">Wo die Vorlage lag (relativ zur Bibliothek).</param>
/// <param name="DeletedBy">Wer gelöscht hat.</param>
/// <param name="DeletedAt">Wann.</param>
/// <param name="Versions">Anzahl der Versionen, die mit wiederhergestellt werden.</param>
public sealed record LibraryTrashEntry(string Id, string OriginalPath, string DeletedBy, DateTimeOffset DeletedAt, int Versions);

/// <summary>Ergebnis der Verbindungsprüfung eines Bibliotheksordners (lokal oder Netzlaufwerk).</summary>
/// <param name="Exists">Der Ordner ist erreichbar.</param>
/// <param name="IsLibrary">Er ist schon als Bibliothek eingerichtet.</param>
/// <param name="CanWrite">Plakette kann dort schreiben (Probedatei angelegt und entfernt).</param>
/// <param name="Templates">Anzahl der Vorlagen (nur wenn erreichbar).</param>
/// <param name="Milliseconds">Dauer der Prüfung.</param>
/// <param name="Problem">Was nicht geht, in der Sprache der Oberfläche; null = alles in Ordnung.</param>
public sealed record LibraryCheck(bool Exists, bool IsLibrary, bool CanWrite, int Templates, long Milliseconds, string? Problem);

/// <summary>Was mit der Bibliothek schiefging (für Exitcodes und Fehlercodes der Befehlszeile).</summary>
public enum LibraryErrorKind
{
    /// <summary>Ordner oder Vorlage gibt es nicht.</summary>
    NotFound,
    /// <summary>Der Ordner ist keine Bibliothek.</summary>
    NotALibrary,
    /// <summary>Ein anderer Benutzer hat die Vorlage ausgecheckt.</summary>
    Locked,
    /// <summary>Die Vorlage ist nicht (von diesem Benutzer) ausgecheckt.</summary>
    NotCheckedOut,
    /// <summary>Das Ziel gibt es schon.</summary>
    Exists,
    /// <summary>Ungültiger Pfad (absolut, „..“, versteckt, falsche Endung).</summary>
    InvalidPath,
    /// <summary>Diese Version gibt es nicht.</summary>
    InvalidVersion,
    /// <summary>Die Bibliothek ist gerade gesperrt (ein anderer schreibt).</summary>
    Busy,
    /// <summary>Kein gültiges Etikett.</summary>
    InvalidLabel,
    /// <summary>Lesen oder Schreiben gescheitert.</summary>
    Io,
}

/// <summary>Fehler der Bibliothek mit übersetzter Meldung und Art (für Exitcodes).</summary>
public sealed class LibraryException : Exception
{
    /// <summary>Mit Art und übersetzter Meldung.</summary>
    public LibraryException(LibraryErrorKind kind, string message, Exception? inner = null) : base(message, inner) => Kind = kind;

    /// <summary>Was schiefging.</summary>
    public LibraryErrorKind Kind { get; }

    /// <summary>Fester Fehlercode für Befehlszeile und JSON, z. B. „library.locked“.</summary>
    public string Code => "library." + System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(Kind.ToString());
}
