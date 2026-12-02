// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Plakette.Import.NiceLabel.Model;

/// <summary>Datenbank. Verschlüsselte Felder sind nie enthalten, nur ihr Vorhandensein.</summary>
public sealed class Database
{
    /// <summary>Id.</summary>
    public Guid Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Beschreibung.</summary>
    public string? Description { get; set; }
    /// <summary>Originaler Typname (CSV, OleDb, Odbc, MSSql, MySql, Oracle).</summary>
    public string TypeName { get; set; } = "";
    /// <summary>Datenbanktyp (bei OleDb Excel/Access).</summary>
    public DatabaseType? DatabaseType { get; set; }
    /// <summary>Datei (CSV) bzw. Servername/Datei (OLE DB, meist relativ <c>.\Datei.xlsx</c>).</summary>
    public string? FileName { get; set; }
    /// <summary>Dateikodierung (CSV).</summary>
    public FileEncoding? FileEncoding { get; set; }
    /// <summary>Server bzw. Datei.</summary>
    public string? ServerName { get; set; }
    /// <summary>Datenbankname.</summary>
    public string? DatabaseName { get; set; }
    /// <summary>Treiber/Provider.</summary>
    public string? Driver { get; set; }
    /// <summary>Benutzername (Klartext in der Datei).</summary>
    public string? Username { get; set; }
    /// <summary>Verbindungszeichenfolge war vorhanden (verschlüsselt, nicht übernommen).</summary>
    public bool HadEncryptedConnectionString { get; set; }
    /// <summary>Passwort war vorhanden (verschlüsselt, nicht übernommen).</summary>
    public bool HadEncryptedPassword { get; set; }
    /// <summary>Alte Verbindungszeichenfolge war vorhanden (nicht übernommen).</summary>
    public bool HadLegacyConnectionString { get; set; }
    /// <summary>Hinweis für den Nutzer: Verbindung neu eingeben.</summary>
    public ReconnectHint? Reconnect { get; set; }
    /// <summary>Tabellen/Datensatzmengen.</summary>
    public List<DataSet> DataSets { get; set; } = [];
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}

/// <summary>Vorbelegung für „Verbindung bitte neu eingeben“.</summary>
public sealed class ReconnectHint
{
    /// <summary>Text für den Nutzer.</summary>
    public string Message { get; set; } = "Verbindung bitte neu eingeben";
    /// <summary>Typ.</summary>
    public string Type { get; set; } = "";
    /// <summary>Datei, falls bekannt.</summary>
    public string? FileName { get; set; }
    /// <summary>Tabellen.</summary>
    public List<string> Tables { get; set; } = [];
}

/// <summary>Tabelle bzw. Datensatzmenge.</summary>
public sealed class DataSet
{
    /// <summary>Id.</summary>
    public Guid Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Originaler Typname.</summary>
    public string TypeName { get; set; } = "";
    /// <summary>Schema.</summary>
    public string? SchemaName { get; set; }
    /// <summary>Tabelle.</summary>
    public string? TableName { get; set; }
    /// <summary>Eigenes SQL aktiv.</summary>
    public bool IsCustomSql { get; set; }
    /// <summary>Eigenes SQL (Text, nicht ausgeführt).</summary>
    public string? CustomSql { get; set; }
    /// <summary>Nur lesen.</summary>
    public bool IsReadOnly { get; set; }
    /// <summary>CSV: getrennte Felder.</summary>
    public bool? Delimited { get; set; }
    /// <summary>CSV: Feldtrenner.</summary>
    public string? Separator { get; set; }
    /// <summary>CSV: Textqualifizierer.</summary>
    public string? TextQualifier { get; set; }
    /// <summary>CSV: Kopfzeile.</summary>
    public bool? HasHeaderRow { get; set; }
    /// <summary>CSV: Startzeile.</summary>
    public int? RowIndex { get; set; }
    /// <summary>Felder.</summary>
    public List<DatabaseField> Fields { get; set; } = [];
    /// <summary>Filter aktiv.</summary>
    public bool IsFilterEnabled { get; set; }
    /// <summary>Filter (Struktur).</summary>
    public List<StructureNode> Filters { get; set; } = [];
    /// <summary>Sortierung (Struktur).</summary>
    public List<StructureNode> Sorting { get; set; } = [];
    /// <summary>Feld für Suche aktiv.</summary>
    public bool UseFieldForSearching { get; set; }
    /// <summary>Suchfeld.</summary>
    public string? SearchField { get; set; }
    /// <summary>Datensatzauswahl beim Druck.</summary>
    public DataSetUsage? Usage { get; set; }
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}

/// <summary>Datenbankfeld (Datenquelle).</summary>
public sealed class DatabaseField : DataSourceBase
{
    /// <summary>Feldname.</summary>
    public string? FieldName { get; set; }
    /// <summary>.NET-Typname ohne Assembly (z. B. System.String).</summary>
    public string? FieldType { get; set; }
    /// <summary>Nativer Typ (z. B. DBTYPE_WVARCHAR).</summary>
    public string? FieldNativeType { get; set; }
    /// <summary>Textfeld.</summary>
    public bool IsTextField { get; set; }
    /// <summary>Reihenfolge.</summary>
    public int FieldOrder { get; set; }
    /// <summary>Nur lesen.</summary>
    public bool IsReadOnly { get; set; }
    /// <summary>Formatierung (z. B. Datumsformat).</summary>
    public Contents? FormattingContents { get; set; }
    /// <summary>Kürzung.</summary>
    public int TruncationLength { get; set; }
    /// <summary>Codepage.</summary>
    public int CodePage { get; set; }
    /// <summary>Zugehörige Tabelle.</summary>
    public Ref? DataSetReference { get; set; }
}

/// <summary>Datensatzauswahl beim Druck.</summary>
public sealed class DataSetUsage
{
    /// <summary>Tabelle.</summary>
    public Ref? DataSet { get; set; }
    /// <summary>Standarddruck.</summary>
    public RecordRetrieving RecordRetrieving { get; set; }
    /// <summary>Datensatzauswahl beim Druck anzeigen.</summary>
    public bool AllowRecordSelection { get; set; }
    /// <summary>Erste Datensätze überspringen.</summary>
    public int SkipFirstRecords { get; set; }
    /// <summary>Etiketten je Datensatz.</summary>
    public DataValue? LabelsPerRecord { get; set; }
    /// <summary>Anzahl änderbar.</summary>
    public bool CanUpdateLabelsPerRecord { get; set; }
    /// <summary>Gleicher Datensatz für den ganzen Auftrag.</summary>
    public bool SingleRecord { get; set; }
    /// <summary>Datensätze sammeln (Struktur).</summary>
    public StructureNode? CollectRecords { get; set; }
}

/// <summary>Sammlung aller Datenquellen eines Containers (Manifest oder Format).</summary>
public sealed class DataSourceCatalog
{
    /// <summary>Variablen.</summary>
    public List<Variable> Variables { get; set; } = [];
    /// <summary>Funktionen.</summary>
    public List<FunctionBase> Functions { get; set; } = [];
    /// <summary>Datenbanken.</summary>
    public List<Database> Databases { get; set; } = [];
    /// <summary>Externe, globale, Spezial- und interne Datenquellen.</summary>
    public List<SpecialDataSource> Special { get; set; } = [];

    /// <summary>True, wenn nichts enthalten ist.</summary>
    [JsonIgnore]
    public bool IsEmpty => Variables.Count == 0 && Functions.Count == 0 && Databases.Count == 0 && Special.Count == 0;
}
