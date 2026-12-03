// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Data;

/// <summary>Art einer Datenbank.</summary>
public enum DatabaseKind
{
    /// <summary>Textdatei/CSV (ganze Datei = eine Tabelle).</summary>
    Csv,
    /// <summary>Excel (.xlsx, .xls, .xlsm), ohne Office gelesen; Tabellen = Arbeitsblätter.</summary>
    Excel,
    /// <summary>Access (.mdb, .accdb) über ODBC, nur Windows.</summary>
    Access,
    /// <summary>ODBC über einen DSN.</summary>
    Odbc,
    /// <summary>Microsoft SQL Server.</summary>
    SqlServer,
    /// <summary>SQLite.</summary>
    Sqlite,
    /// <summary>PostgreSQL.</summary>
    PostgreSql,
    /// <summary>MySQL/MariaDB.</summary>
    MySql,
    /// <summary>Oracle.</summary>
    Oracle,
    /// <summary>dBASE (.dbf).</summary>
    Dbase,
}

/// <summary>Anmeldung an einer Datenbank. Geheimnisse stehen nie in der Datei.</summary>
public enum DatabaseAuthentication
{
    /// <summary>Ohne Anmeldung.</summary>
    None,
    /// <summary>Anmeldung des Betriebssystems (integriert).</summary>
    Integrated,
    /// <summary>Benutzer und Passwort beim Öffnen abfragen.</summary>
    Prompt,
    /// <summary>Passwort aus dem Anmeldespeicher des Systems unter <see cref="DatabaseConnection.CredentialKey"/>.</summary>
    CredentialStore,
}

/// <summary>Aufbau einer Textdatei.</summary>
public enum TextFileStructure
{
    /// <summary>Getrennt (Trennzeichen).</summary>
    Delimited,
    /// <summary>Feste Breite (<see cref="DatabaseField.Offset"/>, <see cref="DatabaseField.Width"/>).</summary>
    FixedWidth,
}

/// <summary>Datentyp eines Felds.</summary>
public enum DatabaseFieldType
{
    /// <summary>Text.</summary>
    Text,
    /// <summary>Zahl.</summary>
    Number,
    /// <summary>Datum/Uhrzeit.</summary>
    Date,
    /// <summary>Wahrheitswert.</summary>
    Boolean,
    /// <summary>Binär (z. B. Bild).</summary>
    Binary,
}

/// <summary>Vergleich in einem Filter.</summary>
public enum FilterOperator
{
    /// <summary>=.</summary>
    Equal,
    /// <summary>&lt;&gt;.</summary>
    NotEqual,
    /// <summary>&gt;.</summary>
    Greater,
    /// <summary>&gt;=.</summary>
    GreaterOrEqual,
    /// <summary>&lt;.</summary>
    Less,
    /// <summary>&lt;=.</summary>
    LessOrEqual,
    /// <summary>LIKE (mit % und _).</summary>
    Like,
    /// <summary>IS NULL bzw. leer.</summary>
    IsEmpty,
    /// <summary>IS NOT NULL bzw. nicht leer.</summary>
    IsNotEmpty,
}

/// <summary>Verknüpfung der Bedingungen einer Filtergruppe.</summary>
public enum FilterLogic
{
    /// <summary>Alle (UND).</summary>
    And,
    /// <summary>Eine beliebige (ODER).</summary>
    Or,
    /// <summary>Genau eine ungerade Zahl (ENTWEDER-ODER); mit <see cref="FilterGroup.Negate"/> XNOR.</summary>
    Xor,
}

/// <summary>Welche Datensätze gedruckt werden.</summary>
public enum RecordSelectionMode
{
    /// <summary>Alle.</summary>
    All,
    /// <summary>Nur der erste.</summary>
    First,
    /// <summary>Nur der letzte.</summary>
    Last,
    /// <summary>Ausgewählte (beim Druck).</summary>
    Selected,
    /// <summary>Genau ein ausgewählter.</summary>
    SingleSelected,
}

/// <summary>
/// Verbindung zu einer Datenbank ohne Geheimnisse: Dateipfade relativ zum Etikett, Server, DSN und Benutzername dürfen in
/// der Datei stehen, Passwörter nie (sie kommen aus <see cref="Authentication"/>).
/// </summary>
public sealed class DatabaseConnection
{
    /// <summary>Datei (CSV, Excel, Access, SQLite, dBASE), absolut oder relativ zum Etikett; null = keine.</summary>
    public string? FilePath { get; set; }

    /// <summary>ODBC-Datenquellenname; null = keiner.</summary>
    public string? Dsn { get; set; }

    /// <summary>Server (Name oder Adresse, auch „Server\Instanz“); null = keiner.</summary>
    public string? Server { get; set; }

    /// <summary>Port; null = Standard.</summary>
    public int? Port { get; set; }

    /// <summary>Datenbank bzw. Katalog; null = Standard.</summary>
    public string? Database { get; set; }

    /// <summary>Benutzername (kein Geheimnis); null = keiner.</summary>
    public string? UserName { get; set; }

    /// <summary>Anmeldung.</summary>
    public DatabaseAuthentication Authentication { get; set; } = DatabaseAuthentication.None;

    /// <summary>Schlüssel im Anmeldespeicher des Systems bei <see cref="DatabaseAuthentication.CredentialStore"/>.</summary>
    public string? CredentialKey { get; set; }

    /// <summary>Weitere Verbindungsparameter ohne Geheimnisse (Name → Wert, sortiert); ein Passwort hier ist ein Fehler.</summary>
    public SortedDictionary<string, string> Parameters { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Zeitlimit für Verbinden und Abfrage in Sekunden (1 … 600); null = Standard (15 s Verbinden, 30 s Abfrage).</summary>
    public int? TimeoutSeconds { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Einstellungen einer Textdatei (CSV).</summary>
public sealed class TextFileSettings
{
    /// <summary>Kodierung.</summary>
    public FileEncoding Encoding { get; set; } = FileEncoding.Auto;

    /// <summary>Aufbau.</summary>
    public TextFileStructure Structure { get; set; } = TextFileStructure.Delimited;

    /// <summary>Feldtrenner (z. B. „,“, „;“, Tabulator als „\t“).</summary>
    public string Delimiter { get; set; } = ",";

    /// <summary>Textqualifizierer; leer = keiner.</summary>
    public string Qualifier { get; set; } = "\"";

    /// <summary>Erste Zeile enthält die Feldnamen.</summary>
    public bool HeaderRow { get; set; } = true;

    /// <summary>Erste gelesene Zeile (1-basiert).</summary>
    public int StartRow { get; set; } = 1;

    /// <summary>Codepage (z. B. 850, 1250, 28591); null = aus <see cref="Encoding"/>. Geht <see cref="Encoding"/> vor.</summary>
    public int? CodePage { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Ein Feld einer Datenbank; als Datenquelle <c>{Datenbank.Feld}</c>.</summary>
public sealed class DatabaseField
{
    /// <summary>Name im Etikett (Regeln wie <see cref="Variable.IsValidName"/>), eindeutig in der Datenbank.</summary>
    public string Name { get; set; } = "";

    /// <summary>Spalte in der Datenbank (auch „Tabelle.Spalte“); null = wie <see cref="Name"/>.</summary>
    public string? Column { get; set; }

    /// <summary>Datentyp.</summary>
    public DatabaseFieldType Type { get; set; } = DatabaseFieldType.Text;

    /// <summary>Länge (Textfelder); null = unbekannt.</summary>
    public int? Length { get; set; }

    /// <summary>Beginn in der Zeile bei fester Breite (0-basiert); null = keiner.</summary>
    public int? Offset { get; set; }

    /// <summary>Breite bei fester Breite; null = keine.</summary>
    public int? Width { get; set; }

    /// <summary>Feld einlesen.</summary>
    public bool Include { get; set; } = true;

    /// <summary>Datumsformat der Spalte; null = Kultur.</summary>
    public string? DateFormat { get; set; }

    /// <summary>Datentyp in der Datenbank, wie der Treiber ihn nennt (nur Anzeige, z. B. „nvarchar“); null = unbekannt.</summary>
    public string? NativeType { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine Tabelle (bzw. ein Arbeitsblatt) einer Datenbank.</summary>
public sealed class DatabaseTable
{
    /// <summary>Name, auch „Schema.Tabelle“; bei Textdateien leer.</summary>
    public string Name { get; set; } = "";

    /// <summary>Felder.</summary>
    public List<DatabaseField> Fields { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Parameter einer eigenen Abfrage.</summary>
public sealed class QueryParameter
{
    /// <summary>Name des Parameters in der Abfrage.</summary>
    public string Name { get; set; } = "";

    /// <summary>Wert mit Platzhaltern (meist eine Variable).</summary>
    public string Value { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine Bedingung eines Filters.</summary>
public sealed class FilterCondition
{
    /// <summary>Feld (<see cref="DatabaseField.Name"/>).</summary>
    public string Field { get; set; } = "";

    /// <summary>Vergleich.</summary>
    public FilterOperator Operator { get; set; } = FilterOperator.Equal;

    /// <summary>Vergleichswert mit Platzhaltern (als Abfrageparameter übergeben, nie in den SQL-Text eingesetzt).</summary>
    public string Value { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine Gruppe von Filterbedingungen (verschachtelbar).</summary>
public sealed class FilterGroup
{
    /// <summary>Verknüpfung.</summary>
    public FilterLogic Logic { get; set; } = FilterLogic.And;

    /// <summary>Ergebnis umkehren (NICHT).</summary>
    public bool Negate { get; set; }

    /// <summary>Bedingungen.</summary>
    public List<FilterCondition> Conditions { get; set; } = [];

    /// <summary>Untergruppen.</summary>
    public List<FilterGroup> Groups { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Ein Sortierfeld.</summary>
public sealed class SortField
{
    /// <summary>Feld.</summary>
    public string Field { get; set; } = "";

    /// <summary>Absteigend.</summary>
    public bool Descending { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Mehrere Datensätze in ein Feld sammeln.</summary>
public sealed class CollectRecords
{
    /// <summary>Über mehrere Etiketten verteilen.</summary>
    public bool SpanLabels { get; set; }

    /// <summary>Höchstens so viele Datensätze je Etikett; null = alle.</summary>
    public int? Limit { get; set; }

    /// <summary>Trennzeichen zwischen den Werten.</summary>
    public string Delimiter { get; set; } = ", ";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Welche Datensätze wie oft gedruckt werden.</summary>
public sealed class RecordSelection
{
    /// <summary>Auswahl.</summary>
    public RecordSelectionMode Mode { get; set; } = RecordSelectionMode.All;

    /// <summary>Datensätze beim Druck zur Auswahl anzeigen.</summary>
    public bool ShowAtPrint { get; set; }

    /// <summary>Die ersten n Datensätze überspringen.</summary>
    public int Skip { get; set; }

    /// <summary>Etiketten je Datensatz: Zahl oder Platzhalter (z. B. <c>{Artikel.Menge}</c>).</summary>
    public string CopiesPerRecord { get; set; } = "1";

    /// <summary>Die Etiketten je Datensatz lassen sich beim Druck ändern.</summary>
    public bool CopiesChangeableAtPrint { get; set; }

    /// <summary>Denselben Datensatz für den ganzen Auftrag verwenden.</summary>
    public bool SameRecordForJob { get; set; }

    /// <summary>Datensätze sammeln; null = je Etikett ein Datensatz.</summary>
    public CollectRecords? Collect { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Eine Datenbank des Etiketts. Ihre Felder sind Datenquellen <c>{Name.Feld}</c>.</summary>
public sealed class DatabaseSource
{
    /// <summary>Name (Regeln wie <see cref="Variable.IsValidName"/>), eindeutig im Namensraum des Etiketts.</summary>
    public string Name { get; set; } = "";

    /// <summary>Freie Beschreibung.</summary>
    public string Description { get; set; } = "";

    /// <summary>Art.</summary>
    public DatabaseKind Kind { get; set; } = DatabaseKind.Csv;

    /// <summary>Verbindung.</summary>
    public DatabaseConnection Connection { get; set; } = new();

    /// <summary>Einstellungen der Textdatei (nur CSV).</summary>
    public TextFileSettings? TextFile { get; set; }

    /// <summary>Tabellen mit Feldern (bei CSV genau eine ohne Namen).</summary>
    public List<DatabaseTable> Tables { get; set; } = [];

    /// <summary>Eigene SQL-Abfrage statt der Tabellen; null = keine.</summary>
    public string? Query { get; set; }

    /// <summary>Parameter der eigenen Abfrage.</summary>
    public List<QueryParameter> QueryParameters { get; set; } = [];

    /// <summary>Filter; null = alle Datensätze.</summary>
    public FilterGroup? Filter { get; set; }

    /// <summary>Sortierung in Reihenfolge.</summary>
    public List<SortField> Sort { get; set; } = [];

    /// <summary>Datensatzauswahl und Mengen.</summary>
    public RecordSelection Records { get; set; } = new();

    /// <summary>Feld zum Nachschlagen per Scan (Schlüssel eingeben → Datensatz); null = keins.</summary>
    public string? SearchField { get; set; }

    /// <summary>Höchstzahl der Datensätze in der Vorschau.</summary>
    public int PreviewLimit { get; set; } = 1000;

    /// <summary>
    /// Die Verbindung muss neu eingerichtet werden (z. B. nach einem Import, dessen Zugangsdaten nicht übernommen wurden);
    /// bis dahin wird die Datenbank nicht geöffnet.
    /// </summary>
    public bool NeedsReconnect { get; set; }

    /// <summary>Hinweis für den Benutzer, warum neu verbunden werden muss (Sprache der Datei); null = keiner.</summary>
    public string? ReconnectHint { get; set; }

    /// <summary>
    /// Verweis auf eine gespeicherte Datenquelle (Seite <i>Datenquellen</i>); null = keiner. Mit Verweis gelten Art,
    /// Verbindung und Textdatei der gespeicherten Datenquelle (<see cref="Databases.SavedDataSources.Resolve"/>); die
    /// Angaben hier sind die mitgenommene Kopie für Rechner, auf denen es die Datenquelle nicht gibt.
    /// </summary>
    public DataSourceReference? SavedSource { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Verweis einer Datenbank des Etiketts auf eine gespeicherte Datenquelle: erst über die Kennung, sonst über den Namen.</summary>
public sealed class DataSourceReference
{
    /// <summary>Kennung der gespeicherten Datenquelle (z. B. „ds-3f2a9c41b0e7“); leer = nur über den Namen.</summary>
    public string Id { get; set; } = "";

    /// <summary>Name der gespeicherten Datenquelle (z. B. „Artikel-DB“), ohne Groß-/Kleinschreibung.</summary>
    public string Name { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Verknüpfung zweier Datenbanken: zu jedem Datensatz der Hauptquelle die passenden der Detailquelle.</summary>
public sealed class DatabaseLink
{
    /// <summary>Hauptquelle (<see cref="DatabaseSource.Name"/>).</summary>
    public string Master { get; set; } = "";

    /// <summary>Schlüsselfeld der Hauptquelle.</summary>
    public string MasterField { get; set; } = "";

    /// <summary>Detailquelle.</summary>
    public string Detail { get; set; } = "";

    /// <summary>Schlüsselfeld der Detailquelle.</summary>
    public string DetailField { get; set; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
