// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;

namespace Plakette.Import.NiceLabel;

/// <summary>Gesamtergebnis eines Imports.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ImportStatus>))]
public enum ImportStatus
{
    /// <summary>Datei gelesen, Zwischenmodell vorhanden.</summary>
    Importiert,

    /// <summary>Datei bewusst abgelehnt (Passwort, Nutzungssperre, Grenzwert, verdächtiger Inhalt).</summary>
    Abgelehnt,

    /// <summary>Datei kaputt oder kein unterstütztes Format.</summary>
    Fehlerhaft,
}

/// <summary>Grund einer Ablehnung oder eines Fehlers (maschinenlesbar).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ImportFailure>))]
public enum ImportFailure
{
    /// <summary>Kein Fehler.</summary>
    None,
    /// <summary>Endung bzw. Inhalt unbekannt.</summary>
    UnsupportedFormat,
    /// <summary>Datei ist beschädigt oder nicht lesbar.</summary>
    Corrupt,
    /// <summary>ZIP-Container ließ sich mit dem angegebenen Passwort nicht öffnen (Passwort falsch).</summary>
    WrongContainerPassword,
    /// <summary>Etikett ist passwortgeschützt, Passwort fehlt.</summary>
    LabelPasswordRequired,
    /// <summary>Etikettenpasswort ist falsch (geprüft und abweichend).</summary>
    LabelPasswordInvalid,
    /// <summary>Etikettenpasswort lässt sich nicht prüfen (Prüfschlüssel fehlt oder ungültig, gespeichertes Passwort fehlt oder unlesbar).</summary>
    LabelPasswordUncheckable,
    /// <summary>Rechnergebundene Nutzungssperre (.lbl).</summary>
    UsageLocked,
    /// <summary>Gesperrtes Formular bzw. passwortgeschützte Lösung.</summary>
    Locked,
    /// <summary>Grenzwert überschritten (Größe, Anzahl, Tiefe).</summary>
    LimitExceeded,
    /// <summary>Unzulässiger Inhalt (DTD, Pfad außerhalb des Containers u. ä.).</summary>
    Unsafe,
    /// <summary>Zeitlimit überschritten.</summary>
    Timeout,
    /// <summary>Datei zu neu bzw. unbekannte Version.</summary>
    UnsupportedVersion,
    /// <summary>Container ist verschlüsselt, ein Passwort wurde nicht angegeben.</summary>
    ContainerPasswordRequired,
}

/// <summary>Ergebnis eines Imports: Zwischenmodell (falls gelesen) und Bericht.</summary>
public sealed class ImportResult
{
    /// <summary>Gesamtergebnis.</summary>
    public ImportStatus Status { get; init; }

    /// <summary>Grund bei Ablehnung oder Fehler.</summary>
    public ImportFailure Failure { get; init; }

    /// <summary>Meldung bei Ablehnung oder Fehler (deutsch, ohne Passwörter).</summary>
    public string? Message { get; init; }

    /// <summary>Zwischenmodell; nur bei <see cref="ImportStatus.Importiert"/>.</summary>
    public ImportedDocument? Document { get; init; }

    /// <summary>Bericht (immer vorhanden).</summary>
    public required ImportReport Report { get; init; }

    /// <summary>True, wenn das Zwischenmodell vorliegt.</summary>
    [JsonIgnore]
    public bool Succeeded => Status == ImportStatus.Importiert && Document is not null;
}

/// <summary>Interner Abbruch mit Grund; wird vom Importer in ein <see cref="ImportResult"/> verwandelt.</summary>
internal sealed class ImportAbortException(ImportFailure failure, string message) : Exception(message)
{
    /// <summary>Grund.</summary>
    public ImportFailure Failure { get; } = failure;

    /// <summary>True, wenn es sich um eine bewusste Ablehnung handelt (statt eines Fehlers).</summary>
    public bool IsRejection => Failure is not (ImportFailure.Corrupt or ImportFailure.UnsupportedFormat or ImportFailure.UnsupportedVersion);
}
