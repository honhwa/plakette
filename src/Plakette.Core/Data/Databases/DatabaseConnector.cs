// SPDX-License-Identifier: MIT
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Verbindungen zu SQL-Datenbanken über ADO.NET: SQL Server (Microsoft.Data.SqlClient), SQLite (Microsoft.Data.Sqlite),
/// PostgreSQL (Npgsql), MySQL/MariaDB (MySqlConnector), ODBC unter allen Systemen (System.Data.Odbc), Access über den
/// ODBC-Treiber von Microsoft (nur Windows), Oracle über einen ODBC-DSN. Nur lesend, mit Zeitlimits; Passwörter kommen aus
/// <see cref="DatabaseContext.Logins"/> und erscheinen nie in Meldungen.
/// </summary>
public static partial class DatabaseConnector
{
    /// <summary>Name des ODBC-Treibers für Access.</summary>
    public const string AccessDriver = "Microsoft Access Driver (*.mdb, *.accdb)";

    /// <summary>Server von SQL Server LocalDB, wenn eine .mdf-Datei ohne Server angehängt wird.</summary>
    public const string LocalDbServer = @"(localdb)\MSSQLLocalDB";

    /// <summary>Schalter von Microsoft.Data.SqlClient: auch unter Windows die verwaltete Netzwerkschicht (keine native SNI-Bibliothek).</summary>
    internal const string ManagedNetworkingSwitch = "Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows";

    // Vor der ersten Verbindung: Plakette liefert die native SNI-Bibliothek nicht mit (Lizenz), TCP genügt
    static DatabaseConnector() => AppContext.SetSwitch(ManagedNetworkingSwitch, true);

    /// <summary>Ist die Art eine SQL-Datenbank (über ADO.NET), keine Datei mit eigenem Leser?</summary>
    public static bool IsSql(DatabaseKind kind) => kind is DatabaseKind.SqlServer or DatabaseKind.Sqlite or DatabaseKind.PostgreSql
        or DatabaseKind.MySql or DatabaseKind.Odbc or DatabaseKind.Access or DatabaseKind.Oracle;

    /// <summary>Lässt sich die Art auf diesem System öffnen? Access nur unter Windows; sonst null, ansonsten der Grund (übersetzt).</summary>
    public static string? Unavailable(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Kind == DatabaseKind.Access && !OperatingSystem.IsWindows()) return DatabaseStrings.Database_Error_AccessWindowsOnly;
        if (source.Kind == DatabaseKind.Oracle && string.IsNullOrWhiteSpace(source.Connection?.Dsn)) return DatabaseStrings.Database_Error_OracleOdbc;
        return null;
    }

    /// <summary>Öffnet die Verbindung (nur lesend, so weit der Treiber das kennt).</summary>
    /// <exception cref="DatabaseException">Treiber fehlt, Server nicht erreichbar, Anmeldung falsch, Zeitlimit (übersetzt).</exception>
    public static DbConnection Open(DatabaseSource source, DatabaseContext context, CancellationToken ct) => Open(source, context, ct, writable: false);

    /// <summary>
    /// Öffnet die Verbindung; mit <paramref name="writable"/> auch schreibend (B16: SQL-Aktionen der Formulare, nur nach
    /// Richtlinie bzw. Bestätigung), sonst nur lesend, so weit der Treiber das kennt.
    /// </summary>
    /// <exception cref="DatabaseException">Treiber fehlt, Server nicht erreichbar, Anmeldung falsch, Zeitlimit (übersetzt).</exception>
    public static DbConnection Open(DatabaseSource source, DatabaseContext context, CancellationToken ct, bool writable)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(context);
        if (Unavailable(source) is { } reason) throw new DatabaseException(DatabaseErrorKind.ProviderNotFound, reason);
        CheckRemote(source, context);
        var connection = Create(source, context, writable);
        try
        {
            using var registration = ct.Register(() =>
            {
                try { connection.Dispose(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Trace.TraceWarning($"Plakette: Abbruch beim Verbinden: {ex.GetType().Name}"); }
            });
            connection.Open();
            ct.ThrowIfCancellationRequested();
            return connection;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not DatabaseException)
        {
            connection.Dispose();
            ct.ThrowIfCancellationRequested();
            throw Translate(ex, source);
        }
    }

    /// <summary>Legt die Verbindung an (noch nicht geöffnet); Passwort nur im Verbindungsobjekt.</summary>
    /// <exception cref="DatabaseException">Angaben fehlen oder ein Parameter ist ungültig.</exception>
    internal static DbConnection Create(DatabaseSource source, DatabaseContext context, bool writable = false)
    {
        var c = source.Connection ?? new DatabaseConnection();
        var connectTimeout = c.TimeoutSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : context.ConnectTimeout;
        int connectSeconds = Math.Max(1, (int)Math.Ceiling(connectTimeout.TotalSeconds));
        var login = c.Authentication is DatabaseAuthentication.Prompt or DatabaseAuthentication.CredentialStore ? context.Logins.Get(source) : null;
        if (c.Authentication is DatabaseAuthentication.Prompt or DatabaseAuthentication.CredentialStore && login?.Password is null)
            throw new DatabaseException(DatabaseErrorKind.LoginFailed, c.Authentication == DatabaseAuthentication.Prompt
                ? string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_LoginRequired, source.Name)
                : string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_CredentialMissing, source.Name, c.CredentialKey ?? ""));
        string? user = login?.UserName ?? c.UserName;
        string? password = login?.Password?.Use(p => new string(p));
        try
        {
            DbConnectionStringBuilder builder;
            switch (source.Kind)
            {
                case DatabaseKind.SqlServer:
                {
                    var b = new SqlConnectionStringBuilder
                    {
                        DataSource = Required(string.IsNullOrWhiteSpace(c.Server) && !string.IsNullOrWhiteSpace(c.FilePath) ? LocalDbServer : c.Server, source, "server")
                            + (c.Port is { } port ? "," + port.ToString(CultureInfo.InvariantCulture) : ""),
                        ConnectTimeout = connectSeconds,
                        ApplicationIntent = writable ? ApplicationIntent.ReadWrite : ApplicationIntent.ReadOnly,
                        ApplicationName = "Plakette",
                        PersistSecurityInfo = false,
                    };
                    if (!string.IsNullOrWhiteSpace(c.Database)) b.InitialCatalog = c.Database.Trim();
                    if (!string.IsNullOrWhiteSpace(c.FilePath)) b.AttachDBFilename = CheckedPath(context.ResolvePath(c.FilePath), context);
                    if (c.Authentication == DatabaseAuthentication.Integrated) b.IntegratedSecurity = true;
                    else if (user is not null) { b.UserID = user; b.Password = password ?? ""; }
                    builder = b;
                    break;
                }
                case DatabaseKind.Sqlite:
                {
                    var path = CheckedPath(context.ResolvePath(Required(c.FilePath, source, "filePath")), context);
                    if (!File.Exists(path)) throw TextFileReader.NotFound(path);
                    builder = new SqliteConnectionStringBuilder { DataSource = path, Mode = writable ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = connectSeconds };
                    break;
                }
                case DatabaseKind.PostgreSql:
                {
                    var b = new NpgsqlConnectionStringBuilder
                    {
                        Host = Required(c.Server, source, "server"),
                        Timeout = Math.Min(connectSeconds, 1024),
                        ApplicationName = "Plakette",
                        PersistSecurityInfo = false,
                    };
                    if (c.Port is { } port) b.Port = port;
                    if (!string.IsNullOrWhiteSpace(c.Database)) b.Database = c.Database.Trim();
                    if (user is not null) b.Username = user;
                    if (password is not null) b.Password = password;
                    // SEC-005: auch Anweisungen außerhalb der Lese-Transaktion sind nur lesend
                    if (!writable) b.Options = "-c default_transaction_read_only=on";
                    builder = b;
                    break;
                }
                case DatabaseKind.MySql:
                {
                    var b = new MySqlConnectionStringBuilder
                    {
                        Server = Required(c.Server, source, "server"),
                        ConnectionTimeout = (uint)connectSeconds,
                        PersistSecurityInfo = false,
                        ApplicationName = "Plakette",
                    };
                    if (c.Port is { } port) b.Port = (uint)port;
                    if (!string.IsNullOrWhiteSpace(c.Database)) b.Database = c.Database.Trim();
                    if (user is not null) b.UserID = user;
                    if (password is not null) b.Password = password;
                    builder = b;
                    break;
                }
                case DatabaseKind.Access:
                {
                    var path = CheckedPath(context.ResolvePath(Required(c.FilePath, source, "filePath")), context);
                    if (!File.Exists(path)) throw TextFileReader.NotFound(path);
                    var b = new OdbcConnectionStringBuilder { Driver = AccessDriver };
                    b["DBQ"] = path;
                    if (!writable) b["ReadOnly"] = "1";
                    if (user is not null) b["UID"] = user;
                    if (password is not null) b["PWD"] = password;
                    builder = b;
                    break;
                }
                case DatabaseKind.Odbc or DatabaseKind.Oracle:
                {
                    var b = new OdbcConnectionStringBuilder { Dsn = Required(c.Dsn, source, "dsn") };
                    if (user is not null) b["UID"] = user;
                    if (password is not null) b["PWD"] = password;
                    if (c.Authentication == DatabaseAuthentication.Integrated) b["Trusted_Connection"] = "Yes";
                    builder = b;
                    break;
                }
                default:
                    throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_NotSql, source.Name));
            }
            // SEC-003: freie Parameter nur aus der Allow-List; SEC-019: TLS zu anderen Rechnern danach, nie aus der Datei
            ApplyParameters(builder, source, () => source.Kind switch
            {
                DatabaseKind.SqlServer => new SqlConnectionStringBuilder(),
                DatabaseKind.Sqlite => new SqliteConnectionStringBuilder(),
                DatabaseKind.PostgreSql => new NpgsqlConnectionStringBuilder(),
                DatabaseKind.MySql => new MySqlConnectionStringBuilder(),
                _ => new OdbcConnectionStringBuilder(),
            });
            RequireTls(builder, source, context);
            DbConnection connection = source.Kind switch
            {
                DatabaseKind.SqlServer => new SqlConnection(builder.ConnectionString),
                DatabaseKind.Sqlite => new SqliteConnection(builder.ConnectionString),
                DatabaseKind.PostgreSql => new NpgsqlConnection(builder.ConnectionString),
                DatabaseKind.MySql => new MySqlConnection(builder.ConnectionString),
                _ => new OdbcConnection(builder.ConnectionString) { ConnectionTimeout = connectSeconds },
            };
            return connection;
        }
        finally
        {
            login?.Password?.Dispose();
        }
    }

    // Eine Datei der Verbindung nach dem Pfad-Wächter (SEC-004), sonst übersetzter Fehler
    private static string CheckedPath(string full, DatabaseContext context)
    {
        CheckFile(full, context);
        return full;
    }

    /// <summary>Name eines Parameters, der ein Geheimnis wäre (wie die Prüfregel <c>database.secret</c>).</summary>
    public static bool IsSecretName(string name) => SecretPattern().IsMatch(name ?? "");

    [GeneratedRegex(@"(pass(word)?|pwd|secret|token|api[-_ ]?key|credential)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();

    private static string Required(string? value, DatabaseSource source, string property)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_Required, source.Name, property));
        return value.Trim();
    }

    /// <summary>Der Dialekt für die Verbindung (bei ODBC nach dem Treiber, den die geöffnete Verbindung meldet).</summary>
    public static SqlDialect DialectOf(DatabaseSource source, DbConnection connection)
    {
        string? driver = null;
        if (connection is OdbcConnection odbc)
        {
            try { driver = odbc.Driver; }
            catch (Exception ex) when (ex is InvalidOperationException or OdbcException) { driver = null; }
        }
        return SqlDialect.For(source.Kind, driver);
    }

    /// <summary>Führt die Abfrage aus und liest die Datensätze als Text (Spalten wie geliefert).</summary>
    /// <exception cref="DatabaseException">Abfrage fehlerhaft, Zeitlimit, zu viele Datensätze.</exception>
    public static RecordSet Query(DbConnection connection, DatabaseSource source, SqlQuery query, DatabaseContext context, int? limit, CancellationToken ct)
    {
        // SEC-005: Lesen in einer Transaktion, die zurückgerollt wird (nur lesend, wo der Treiber es kennt)
        var transaction = BeginReadOnly(connection, source);
        try
        {
            return QueryCore(connection, transaction, source, query, context, limit, ct);
        }
        finally
        {
            EndReadOnly(transaction, source);
        }
    }

    private static RecordSet QueryCore(DbConnection connection, DbTransaction? transaction, DatabaseSource source, SqlQuery query, DatabaseContext context, int? limit, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = query.Text;
        var timeout = source.Connection?.TimeoutSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : context.CommandTimeout;
        command.CommandTimeout = Math.Max(1, (int)Math.Ceiling(timeout.TotalSeconds));
        foreach (var parameter in query.Parameters)
        {
            var p = command.CreateParameter();
            p.ParameterName = command is OdbcCommand ? "?" : parameter.Name;
            p.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(p);
        }
        using var registration = ct.Register(() =>
        {
            try { command.Cancel(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Trace.TraceWarning($"Plakette: Abbruch der Abfrage: {ex.GetType().Name}"); }
        });
        try
        {
            using var reader = command.ExecuteReader(CommandBehavior.SequentialAccess);
            var columns = new List<string>();
            for (int i = 0; i < reader.FieldCount; i++) columns.Add(reader.GetName(i) ?? "#" + (i + 1).ToString(CultureInfo.InvariantCulture));
            columns = TextFileReader.HeaderNames(columns);
            var fields = SqlQueryBuilder.AllFields(source).Where(f => f.Include).ToList();
            var rows = new List<string?[]>();
            bool truncated = false;
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (limit is { } max && rows.Count >= max) { truncated = true; break; }
                if (rows.Count >= context.MaxRecords)
                    throw new DatabaseException(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_TooManyRecords, context.MaxRecords));
                var row = new string?[reader.FieldCount];
                for (int i = 0; i < row.Length; i++)
                {
                    var field = fields.FirstOrDefault(f => string.Equals(f.Column ?? f.Name, columns[i], StringComparison.OrdinalIgnoreCase));
                    row[i] = reader.IsDBNull(i) ? null : ValueText(reader.GetValue(i), field, context.Culture);
                }
                rows.Add(row);
            }
            return new RecordSet(columns, rows, truncated);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not DatabaseException)
        {
            ct.ThrowIfCancellationRequested();
            throw Translate(ex, source);
        }
    }

    /// <summary>Ein Wert als Text: Zahlen in der Kultur ohne Tausendertrennung, Datum mit dem Format des Felds bzw. der Kultur, Binärdaten als Base64.</summary>
    public static string ValueText(object value, DatabaseField? field, CultureInfo culture) => value switch
    {
        string text => text,
        DateTime date when !string.IsNullOrEmpty(field?.DateFormat) => date.ToString(field.DateFormat, culture),
        DateTime date => date.TimeOfDay == TimeSpan.Zero ? date.ToString("d", culture) : date.ToString("g", culture),
        DateTimeOffset date when !string.IsNullOrEmpty(field?.DateFormat) => date.ToString(field.DateFormat, culture),
        DateTimeOffset date => date.ToString("g", culture),
        DateOnly date when !string.IsNullOrEmpty(field?.DateFormat) => date.ToString(field.DateFormat, culture),
        DateOnly date => date.ToString("d", culture),
        TimeSpan time => time.ToString("c", CultureInfo.InvariantCulture),
        bool flag => flag ? "TRUE" : "FALSE",
        byte[] bytes => Convert.ToBase64String(bytes),
        Guid guid => guid.ToString(),
        double d => d.ToString("G15", culture),
        float f => f.ToString("G7", culture),
        IFormattable formattable => formattable.ToString(null, culture),
        _ => value.ToString() ?? "",
    };

    /// <summary>Die Tabellen und Sichten der Datenbank („Schema.Tabelle“ wo es Schemas gibt).</summary>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static IReadOnlyList<string> Tables(DbConnection connection, DatabaseSource source, CancellationToken ct)
    {
        try
        {
            if (connection is SqliteConnection)
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%' ORDER BY name";
                using var reader = command.ExecuteReader();
                var names = new List<string>();
                while (reader.Read()) names.Add(reader.GetString(0));
                return names;
            }
            using var schema = connection.GetSchema("Tables");
            var result = new List<string>();
            foreach (DataRow row in schema.Rows)
            {
                ct.ThrowIfCancellationRequested();
                string? Column(params string[] names)
                {
                    foreach (var n in names)
                        if (schema.Columns.Contains(n) && row[n] is string s && s.Length > 0) return s;
                    return null;
                }
                var type = Column("TABLE_TYPE", "table_type") ?? "";
                if (type.Contains("SYSTEM", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Column("TABLE_NAME", "table_name");
                if (name is null) continue;
                var owner = Column("TABLE_SCHEMA", "table_schema", "TABLE_SCHEM", "TABLE_OWNER");
                if (owner is "information_schema" or "pg_catalog" or "sys" or "INFORMATION_SCHEMA" or "mysql" or "performance_schema") continue;
                result.Add(owner is null || connection is MySqlConnection || source.Kind == DatabaseKind.Access ? name : owner + "." + name);
            }
            return result.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not DatabaseException)
        {
            throw Translate(ex, source);
        }
    }

    /// <summary>Die Spalten einer Abfrage ohne Datensätze: Name, Datentyp, Typ des Treibers, Länge.</summary>
    /// <exception cref="DatabaseException">Übersetzt.</exception>
    public static IReadOnlyList<DatabaseField> Columns(DbConnection connection, DatabaseSource source, SqlQuery query, CancellationToken ct)
    {
        var transaction = BeginReadOnly(connection, source);
        try
        {
            return ColumnsCore(connection, transaction, source, query, ct);
        }
        finally
        {
            EndReadOnly(transaction, source);
        }
    }

    private static IReadOnlyList<DatabaseField> ColumnsCore(DbConnection connection, DbTransaction? transaction, DatabaseSource source, SqlQuery query, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = query.Text;
        foreach (var parameter in query.Parameters)
        {
            var p = command.CreateParameter();
            p.ParameterName = command is OdbcCommand ? "?" : parameter.Name;
            p.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(p);
        }
        try
        {
            using var reader = command.ExecuteReader(CommandBehavior.SchemaOnly);
            var fields = new List<DatabaseField>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < reader.FieldCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                var column = reader.GetName(i);
                Type? type = null;
                try { type = reader.GetFieldType(i); }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or InvalidCastException) { type = null; }
                string? native = null;
                try { native = reader.GetDataTypeName(i); }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { native = null; }
                var field = DatabaseSchema.FieldFor(column, names);
                field.Type = DatabaseSchema.TypeOf(type);
                field.NativeType = native;
                fields.Add(field);
            }
            return fields;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not DatabaseException)
        {
            throw Translate(ex, source);
        }
    }

    /// <summary>Übersetzt eine Ausnahme eines Treibers in eine <see cref="DatabaseException"/> (Meldung des Treibers nur als Einzelheit).</summary>
    internal static DatabaseException Translate(Exception ex, DatabaseSource source)
    {
        // Die Meldungen der Treiber enthalten keine Passwörter; sie stehen zusätzlich im Trace
        Trace.TraceWarning($"Plakette: Datenbank „{source.Name}“: {ex.GetType().Name} {ex.Message}");
        string detail = ex.Message;
        var (kind, pattern) = Classify(ex);
        return new DatabaseException(kind, string.Format(CultureInfo.CurrentCulture, pattern, detail), ex);
    }

    private static (DatabaseErrorKind Kind, string Pattern) Classify(Exception ex)
    {
        switch (ex)
        {
            case TimeoutException or SqlException { Number: -2 }:
            case NpgsqlException { InnerException: TimeoutException }:
            case MySqlException { ErrorCode: MySqlErrorCode.CommandTimeoutExpired }:
            case OdbcException o when State(o) is "HYT00" or "HYT01":
                return (DatabaseErrorKind.Timeout, DatabaseStrings.Database_Error_Timeout);
            case SqlException { Number: 18456 or 18452 or 18470 or 18486 or 18487 or 18488 }:
            case PostgresException { SqlState: "28P01" or "28000" }:
            case MySqlException { ErrorCode: MySqlErrorCode.AccessDenied or MySqlErrorCode.DatabaseAccessDenied }:
            case OdbcException o2 when State(o2) is "28000":
                return (DatabaseErrorKind.LoginFailed, DatabaseStrings.Database_Error_LoginFailed);
            case SqlException { Number: 208 }:
            case PostgresException { SqlState: "42P01" }:
            case MySqlException { ErrorCode: MySqlErrorCode.NoSuchTable }:
            case OdbcException o3 when State(o3) is "42S02" or "42000":
                return (DatabaseErrorKind.TableNotOpened, DatabaseStrings.Database_Error_TableNotOpened);
            case SqlException { Number: 207 }:
            case PostgresException { SqlState: "42703" }:
            case MySqlException { ErrorCode: MySqlErrorCode.BadFieldError }:
            case OdbcException o4 when State(o4) is "42S22" or "07002":
                return (DatabaseErrorKind.FieldMissing, DatabaseStrings.Database_Error_ColumnMissing);
            case OdbcException o5 when State(o5) is "IM002" or "IM003" or "IM014":
                return (DatabaseErrorKind.ProviderNotFound, DatabaseStrings.Database_Error_ProviderNotFound);
            case OdbcException o6 when State(o6) is "08001" or "08004" or "08S01":
            case SqlException { Number: 53 or 2 or -1 or 10060 or 10061 or 4060 or 11001 }:
            case PostgresException { SqlState: "3D000" }:
            case NpgsqlException { InnerException: SocketException }:
            case MySqlException { ErrorCode: MySqlErrorCode.UnableToConnectToHost or MySqlErrorCode.UnknownDatabase }:
            case SocketException:
                return (DatabaseErrorKind.NotConnected, DatabaseStrings.Database_Error_NotConnected);
            case SqliteException { SqliteErrorCode: 26 }:
                return (DatabaseErrorKind.InvalidFormat, DatabaseStrings.Database_Error_InvalidDatabase);
            case SqliteException { SqliteErrorCode: 14 }:
                return (DatabaseErrorKind.NotConnected, DatabaseStrings.Database_Error_NotConnected);
            case SqliteException s when s.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase):
                return (DatabaseErrorKind.TableNotOpened, DatabaseStrings.Database_Error_TableNotOpened);
            case SqliteException s2 when s2.Message.Contains("no such column", StringComparison.OrdinalIgnoreCase):
                return (DatabaseErrorKind.FieldMissing, DatabaseStrings.Database_Error_ColumnMissing);
            case DllNotFoundException or TypeInitializationException or EntryPointNotFoundException:
                return (DatabaseErrorKind.ProviderNotFound, DatabaseStrings.Database_Error_ProviderNotFound);
            default:
                return (DatabaseErrorKind.TableNotOpened, DatabaseStrings.Database_Error_QueryFailed);
        }

        static string State(OdbcException e) => e.Errors.Count > 0 ? e.Errors[0].SQLState ?? "" : "";
    }

    /// <summary>Bekannter Typ einer Ausnahme beim Arbeiten mit einem Treiber (für Aufrufer, die nur bestimmte fangen).</summary>
    internal static bool IsDriverException(Exception ex) => ex is DbException or InvalidOperationException or SocketException or TimeoutException;

    /// <summary>Für Tests: die Verbindungszeichenfolge ohne Passwort (zeigt, welche Angaben verwendet werden).</summary>
    internal static string DescribeWithoutSecrets(DatabaseSource source, DatabaseContext context)
    {
        using var connection = Create(source, context);
        var builder = new DbConnectionStringBuilder { ConnectionString = connection.ConnectionString };
        foreach (var key in builder.Keys.Cast<string>().ToList())
            if (IsSecretName(key)) builder.Remove(key);
        return builder.ConnectionString;
    }

    /// <summary>Ein geheimer Wert ist nicht leer?</summary>
    internal static bool HasValue(SecretValue? value) => value is { Length: > 0 };
}
