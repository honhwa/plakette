// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Liest eine Datenbank des Etiketts – Dateien (CSV, Excel, dBASE) mit eigenem Leser, SQL-Datenbanken über
/// <see cref="DatabaseConnector"/> – und liefert die Datensätze unter den Feldnamen des Etiketts, gefiltert und sortiert.
/// Dazu für den Assistenten: Tabellen, Felder mit Datentyp, Rohdaten und die erzeugte SQL-Abfrage.
/// </summary>
/// <remarks>
/// Alle Methoden arbeiten synchron (die Oberfläche ruft sie auf dem Threadpool) und werfen nur
/// <see cref="DatabaseException"/> mit übersetzter Meldung oder <see cref="OperationCanceledException"/>.
/// </remarks>
public static class DatabaseReader
{
    /// <summary>Die Datensätze unter den Feldnamen, gefiltert und sortiert, höchstens <paramref name="limit"/>.</summary>
    /// <param name="source">Die Datenbank.</param>
    /// <param name="context">Ordner, Anmeldungen, Grenzen.</param>
    /// <param name="values">Werte der Variablen für Filterwerte und Parameter.</param>
    /// <param name="limit">Höchstzahl (Vorschau); null = alle.</param>
    /// <param name="ct">Abbruch.</param>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static RecordSet Read(DatabaseSource source, DatabaseContext context, IReadOnlyDictionary<string, string> values, int? limit, CancellationToken ct)
    {
        Check(source);
        var fields = SqlQueryBuilder.AllFields(source);
        if (DatabaseConnector.IsSql(source.Kind))
        {
            DatabaseConnector.CheckQuery(source, context);
            using var connection = DatabaseConnector.Open(source, context, ct);
            var dialect = DatabaseConnector.DialectOf(source, connection);
            var query = SqlQueryBuilder.Build(source, dialect, values, limit, context.Culture);
            var raw = DatabaseConnector.Query(connection, source, query, context, limit, ct);
            return fields.Count == 0 ? raw : raw.Project(source.Name, fields);
        }
        bool filtered = source.Filter is { } filter && !SqlQueryBuilder.IsEmpty(filter) || source.Sort.Count > 0;
        var records = ReadFile(source, context, filtered ? null : limit, ct);
        var projected = fields.Count == 0 ? records : records.Project(source.Name, fields);
        if (!filtered) return projected;
        var result = RecordFilter.Apply(projected, source, values, context.Culture);
        return limit is { } max && result.Count > max ? new RecordSet(result.Columns, result.Rows.Take(max).ToList(), truncated: true) : result;
    }

    /// <summary>Die Spalten und Datensätze der Quelle, wie sie dort heißen (ohne Felder, Filter, Sortierung) – Vorschau im Assistenten.</summary>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static RecordSet ReadRaw(DatabaseSource source, DatabaseContext context, IReadOnlyDictionary<string, string> values, int? limit, CancellationToken ct)
    {
        if (source.NeedsReconnect) throw Reconnect(source);
        if (DatabaseConnector.IsSql(source.Kind))
        {
            DatabaseConnector.CheckQuery(source, context);
            using var connection = DatabaseConnector.Open(source, context, ct);
            var dialect = DatabaseConnector.DialectOf(source, connection);
            var bare = Bare(source);
            var query = SqlQueryBuilder.Build(bare, dialect, values, limit, context.Culture);
            return DatabaseConnector.Query(connection, bare, query, context, limit, ct);
        }
        return ReadFile(source, context, limit, ct);
    }

    /// <summary>Tabellen der Datenbank (Excel: Arbeitsblätter; Textdatei und dBASE: keine Auswahl, leer).</summary>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static IReadOnlyList<string> Tables(DatabaseSource source, DatabaseContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        switch (source.Kind)
        {
            case DatabaseKind.Csv or DatabaseKind.Dbase:
                return [];
            case DatabaseKind.Excel:
                return ExcelReader.Sheets(FilePath(source, context), context);
        }
        using var connection = DatabaseConnector.Open(source, context, ct);
        return DatabaseConnector.Tables(connection, source, ct);
    }

    /// <summary>
    /// Die Felder einer Tabelle (bzw. der eigenen Abfrage, wenn <paramref name="table"/> null ist und die Datenbank eine
    /// hat): gültige Namen, Spalte, Datentyp und Typ des Treibers. Dateien liefern Textfelder.
    /// </summary>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static IReadOnlyList<DatabaseField> Fields(DatabaseSource source, string? table, DatabaseContext context, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        var probe = Bare(source);
        if (table is not null)
        {
            probe.Query = null;
            probe.Tables = [new DatabaseTable { Name = table }];
        }
        if (DatabaseConnector.IsSql(source.Kind))
        {
            DatabaseConnector.CheckQuery(probe, context);
            using var connection = DatabaseConnector.Open(probe, context, ct);
            var dialect = DatabaseConnector.DialectOf(probe, connection);
            var query = SqlQueryBuilder.Build(probe, dialect, values, 0, context.Culture);
            // Ohne Begrenzung im Dialekt: die Abfrage liefert dank SchemaOnly trotzdem keine Datensätze
            return DatabaseConnector.Columns(connection, probe, query, ct);
        }
        if (source.Kind == DatabaseKind.Csv && source.TextFile?.Structure == TextFileStructure.FixedWidth)
            return SqlQueryBuilder.AllFields(source);
        var raw = ReadFile(probe, context, 1, ct);
        return DatabaseSchema.FieldsFor(raw.Columns);
    }

    /// <summary>Die SQL-Abfrage, wie sie gesendet würde (Register „SQL“); null bei Dateien. Der Dialekt folgt der Art (ODBC: SQL-Norm).</summary>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static SqlQuery? Query(DatabaseSource source, IReadOnlyDictionary<string, string> values, int? limit, CultureInfo culture, string? odbcDriver = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!DatabaseConnector.IsSql(source.Kind)) return null;
        return SqlQueryBuilder.Build(source, SqlDialect.For(source.Kind, odbcDriver), values, limit, culture);
    }

    /// <summary>Verbindung testen: öffnet die Datenbank bzw. liest die Datei an (übersetzter Fehler, sonst nichts).</summary>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static void Test(DatabaseSource source, DatabaseContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (DatabaseConnector.IsSql(source.Kind))
        {
            using var connection = DatabaseConnector.Open(source, context, ct);
            return;
        }
        ReadFile(Bare(source), context, 1, ct);
    }

    /// <summary>Der volle Pfad der Datei (relativ ab Etikettordner); prüft Ziele auf anderen Rechnern.</summary>
    /// <exception cref="DatabaseException">Kein Pfad bzw. Ziel nicht bestätigt.</exception>
    public static string FilePath(DatabaseSource source, DatabaseContext context)
    {
        var path = source.Connection?.FilePath;
        if (string.IsNullOrWhiteSpace(path))
            throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_Required, source.Name, "filePath"));
        DatabaseConnector.CheckRemote(source, context);
        try
        {
            return context.ResolvePath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new DatabaseException(DatabaseErrorKind.FileNotFound, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FileNotFound, path), ex);
        }
    }

    private static RecordSet ReadFile(DatabaseSource source, DatabaseContext context, int? limit, CancellationToken ct)
    {
        var path = FilePath(source, context);
        var table = source.Tables.FirstOrDefault(t => t is not null);
        return source.Kind switch
        {
            DatabaseKind.Csv => TextFileReader.Read(path, source.TextFile, table?.Fields ?? [], context, limit, ct),
            DatabaseKind.Excel => ExcelReader.Read(path, table?.Name, context, limit, ct),
            DatabaseKind.Dbase => DbaseReader.Read(path, context, limit, ct),
            _ => throw new DatabaseException(DatabaseErrorKind.UnknownFormat, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_UnknownFormat, path)),
        };
    }

    /// <summary>Prüft, was vor jedem Lesen gelten muss: nicht „neu verbinden“, höchstens eine Tabelle ohne eigene Abfrage.</summary>
    private static void Check(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.NeedsReconnect) throw Reconnect(source);
        if (string.IsNullOrWhiteSpace(source.Query) && source.Tables.Count(t => t is not null) > 1)
            throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_SeveralTables, source.Name));
    }

    private static DatabaseException Reconnect(DatabaseSource source) =>
        new(DatabaseErrorKind.ReconnectNeeded, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_Reconnect, source.Name,
            string.IsNullOrWhiteSpace(source.ReconnectHint) ? "" : " " + source.ReconnectHint.Trim()));

    /// <summary>Kopie ohne Felder, Filter und Sortierung (Rohdaten, Spalten der Quelle).</summary>
    private static DatabaseSource Bare(DatabaseSource source) => new()
    {
        Name = source.Name,
        Kind = source.Kind,
        Connection = source.Connection,
        TextFile = source.TextFile,
        Tables = source.Tables.Where(t => t is not null).Take(1).Select(t => new DatabaseTable
        {
            Name = t.Name,
            // Bei fester Breite bestimmen die Felder die Spalten
            Fields = source.TextFile?.Structure == TextFileStructure.FixedWidth ? t.Fields : [],
        }).ToList(),
        Query = source.Query,
        QueryParameters = source.QueryParameters,
    };
}
