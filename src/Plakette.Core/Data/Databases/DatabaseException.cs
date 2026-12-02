// SPDX-License-Identifier: MIT
namespace Plakette.Core.Data.Databases;

/// <summary>Art eines Datenbankfehlers (für Oberfläche und Tests; die Meldung ist übersetzt).</summary>
public enum DatabaseErrorKind
{
    /// <summary>Die Datei gibt es nicht.</summary>
    FileNotFound,
    /// <summary>Treiber bzw. Anbieter fehlt (ODBC-Treiber nicht installiert, Art auf diesem System nicht verfügbar).</summary>
    ProviderNotFound,
    /// <summary>Keine Verbindung zum Server bzw. zur Datenquelle.</summary>
    NotConnected,
    /// <summary>Anmeldung fehlt oder ist falsch.</summary>
    LoginFailed,
    /// <summary>Ein Feld gibt es in der Tabelle nicht.</summary>
    FieldMissing,
    /// <summary>Die Tabelle lässt sich nicht öffnen (gibt es nicht, keine Rechte, Abfrage fehlerhaft).</summary>
    TableNotOpened,
    /// <summary>Die Datei hat ein ungültiges oder beschädigtes Format.</summary>
    InvalidFormat,
    /// <summary>Das Dateiformat ist unbekannt.</summary>
    UnknownFormat,
    /// <summary>Zeitlimit überschritten.</summary>
    Timeout,
    /// <summary>Zu groß (Datei, entpackte Daten, Zahl der Datensätze).</summary>
    TooLarge,
    /// <summary>Pfad auf einem anderen Rechner, ohne Bestätigung nicht geöffnet.</summary>
    RemoteBlocked,
    /// <summary>Die Verbindung muss neu eingerichtet werden.</summary>
    ReconnectNeeded,
    /// <summary>Die Einstellungen der Datenbank sind unvollständig oder ungültig.</summary>
    Invalid,
    /// <summary>Eigenes SQL aus der Datei, noch nicht bestätigt (SEC-005).</summary>
    QueryNotConfirmed,
}

/// <summary>Ein Fehler beim Öffnen oder Lesen einer Datenbank, mit übersetzter Meldung (nie mit Passwörtern).</summary>
public sealed class DatabaseException : Exception
{
    /// <summary>Mit Art und übersetzter Meldung.</summary>
    public DatabaseException(DatabaseErrorKind kind, string message) : base(message) => Kind = kind;

    /// <summary>Mit Art, übersetzter Meldung und der Ursache (nur für den Trace).</summary>
    public DatabaseException(DatabaseErrorKind kind, string message, Exception inner) : base(message, inner) => Kind = kind;

    /// <summary>Die Art des Fehlers.</summary>
    public DatabaseErrorKind Kind { get; }
}
