// SPDX-License-Identifier: MIT
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;
using Plakette.Core.Resources;
using Plakette.Core.Security;

namespace Plakette.Core.Data.Databases;

// Sicherheit der Verbindungen (SEC-003, SEC-004, SEC-005, SEC-018, SEC-019): freie Parameter nur aus einer Allow-List,
// Ziele auf anderen Rechnern (Dateien und Server) nur nach Bestätigung, eigenes SQL nur nach Bestätigung und nur lesend,
// TLS zu Servern auf anderen Rechnern.
public static partial class DatabaseConnector
{
    /// <summary>
    /// Freie Parameter der Verbindung (<see cref="DatabaseConnection.Parameters"/>), die eine Datei setzen darf – je Treiber
    /// die kanonischen Namen, wie der Treiber sie in die Verbindungszeichenfolge schreibt (Kleinbuchstaben). Ziel, Datei,
    /// Treiber, Anmeldung, Verschlüsselung, Modus und Ladefunktionen bestimmt nur Plakette.
    /// </summary>
    internal static readonly IReadOnlyDictionary<DatabaseKind, HashSet<string>> AllowedParameters = new Dictionary<DatabaseKind, HashSet<string>>
    {
        [DatabaseKind.SqlServer] = new(StringComparer.OrdinalIgnoreCase)
        {
            "command timeout", "connect retry count", "connect retry interval", "packet size", "max pool size", "min pool size",
            "pooling", "load balance timeout", "workstation id", "current language", "application name", "multiple active result sets",
        },
        [DatabaseKind.Sqlite] = new(StringComparer.OrdinalIgnoreCase) { "default timeout", "cache", "pooling", "foreign keys" },
        [DatabaseKind.PostgreSql] = new(StringComparer.OrdinalIgnoreCase)
        {
            "command timeout", "application name", "keepalive", "tcp keepalive", "maximum pool size", "minimum pool size", "pooling",
            "connection idle lifetime", "connection lifetime", "search path", "timezone", "client encoding", "encoding",
            "read buffer size", "write buffer size",
        },
        [DatabaseKind.MySql] = new(StringComparer.OrdinalIgnoreCase)
        {
            "default command timeout", "keep alive", "maximum pool size", "minimum pool size", "pooling", "character set",
            "connection lifetime", "application name", "use compression", "convert zero datetime", "allow zero datetime",
            "treat tiny as boolean",
        },
        // ODBC reicht jeden Schlüssel an den Treiber durch (auch SERVER, DATABASE, DBQ …): keiner ist harmlos
        [DatabaseKind.Odbc] = new(StringComparer.OrdinalIgnoreCase),
        [DatabaseKind.Oracle] = new(StringComparer.OrdinalIgnoreCase),
        [DatabaseKind.Access] = new(StringComparer.OrdinalIgnoreCase),
    };

    /// <summary>
    /// Übernimmt die freien Parameter: nur Schlüssel der Allow-List (nach dem kanonischen Namen des Treibers, also auch für
    /// Synonyme wie „Server“ statt „Data Source“), nie Geheimnisse.
    /// </summary>
    /// <exception cref="DatabaseException">Geheimnis, nicht erlaubter oder ungültiger Parameter.</exception>
    private static void ApplyParameters(DbConnectionStringBuilder builder, DatabaseSource source, Func<DbConnectionStringBuilder> fresh)
    {
        var c = source.Connection ?? new DatabaseConnection();
        var allowed = AllowedParameters.GetValueOrDefault(source.Kind) ?? [];
        foreach (var (key, value) in c.Parameters ?? [])
        {
            // Geheimnisse gehören nie in die Datei; LabelValidator meldet sie, hier werden sie nie verwendet
            if (IsSecretName(key))
                throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_SecretParameter, source.Name, key));
            string canonical;
            try
            {
                canonical = CanonicalKey(fresh(), key, value);
            }
            catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or FormatException or InvalidCastException or OverflowException)
            {
                throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_Parameter, source.Name, key), ex);
            }
            if (!allowed.Contains(canonical))
                throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_ParameterNotAllowed, source.Name, key));
            builder[key] = value;
        }
    }

    // Der Name, unter dem der Treiber den Schlüssel schreibt (z. B. „server“ → „data source“); ohne Treiber-Builder der Schlüssel selbst
    private static string CanonicalKey(DbConnectionStringBuilder probe, string key, string value)
    {
        probe[key] = value;
        var written = new DbConnectionStringBuilder { ConnectionString = probe.ConnectionString };
        foreach (string k in written.Keys) return k.Trim().ToLowerInvariant();
        return key.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Ziel auf einem anderen Rechner, das nur nach Bestätigung geöffnet wird: eine Datei auf einem anderen Rechner (nach dem
    /// Pfad-Wächter, relativ ab dem Ordner des Etiketts) oder ein Server, der nicht dieser Rechner ist (alle Hosts einer
    /// Liste; mit jeder Anmeldung, nicht nur der des Betriebssystems); null = kein solches Ziel.
    /// </summary>
    /// <param name="source">Die Datenbank.</param>
    /// <param name="context">Für relative Dateipfade (Ordner des Etiketts); null = relative Pfade gelten als lokal.</param>
    public static string? RemoteTarget(DatabaseSource source, DatabaseContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var connection = source.Connection ?? new DatabaseConnection();
        if (FileOf(connection, context) is { } full && PathGuard.Classify(full).Kind == PathKind.Remote) return full;
        return ServerTarget(source);
    }

    // Ein Server, der nicht dieser Rechner ist (alle Hosts einer Liste); null = keiner
    private static string? ServerTarget(DatabaseSource source)
    {
        var connection = source.Connection ?? new DatabaseConnection();
        if (source.Kind is DatabaseKind.SqlServer or DatabaseKind.PostgreSql or DatabaseKind.MySql && !string.IsNullOrWhiteSpace(connection.Server)
            && Hosts(source.Kind, connection.Server).Any(h => !IsLocalHost(h)))
            return source.Kind.ToString().ToLowerInvariant() + "://" + connection.Server.Trim().ToLowerInvariant()
                + (connection.Port is { } port ? ":" + port.ToString(CultureInfo.InvariantCulture) : "");
        return null;
    }

    /// <summary>Der Server (mit Port) bzw. DSN oder die Datei der Verbindung, für Rückfragen und den Anmeldedialog.</summary>
    public static string DescribeTarget(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var c = source.Connection ?? new DatabaseConnection();
        if (!string.IsNullOrWhiteSpace(c.Server))
            return c.Server.Trim() + (c.Port is { } port ? ":" + port.ToString(CultureInfo.InvariantCulture) : "")
                + (string.IsNullOrWhiteSpace(c.Database) ? "" : " / " + c.Database.Trim());
        if (!string.IsNullOrWhiteSpace(c.Dsn)) return "DSN " + c.Dsn.Trim();
        return c.FilePath?.Trim() ?? "";
    }

    // Die Datei der Verbindung als voller Pfad (ohne Zugriff); null = keine
    private static string? FileOf(DatabaseConnection connection, DatabaseContext? context)
    {
        if (string.IsNullOrWhiteSpace(connection.FilePath)) return null;
        var path = connection.FilePath.Trim();
        try
        {
            if (context is not null) return DatabasePaths.Resolve(path, context.LabelFolder);
            return DatabasePaths.IsRemote(path) || Path.IsPathRooted(path) ? path : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>
    /// Die Hosts eines Servers: SQL Server „host\instanz,port“ (auch „tcp:“, „np:\\host\pipe\…“), PostgreSQL und MySQL auch
    /// Listen „host1,host2:port“.
    /// </summary>
    internal static IReadOnlyList<string> Hosts(DatabaseKind kind, string server)
    {
        var s = server.Trim();
        if (kind == DatabaseKind.SqlServer)
        {
            foreach (var prefix in new[] { "tcp:", "np:", "lpc:", "admin:" })
                if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { s = s[prefix.Length..]; break; }
            // Benannte Pipe „\\host\pipe\…“: der Rechner ist „host“
            if (s.StartsWith(@"\\", StringComparison.Ordinal)) return [s[2..].Split('\\')[0]];
            var host = s.Split(',')[0].Split('\\')[0];
            return [host];
        }
        return s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(h => h.StartsWith('[') && h.IndexOf(']') is var end and > 0 ? h[..(end + 1)] : h.Split(':')[0]).ToList();
    }

    /// <summary>Ist der Host dieser Rechner (localhost, Loopback, Unix-Socket, LocalDB)?</summary>
    internal static bool IsLocalHost(string host)
    {
        var h = host.Trim().ToLowerInvariant();
        if (h.StartsWith('/')) return true;
        h = h.TrimStart('(').TrimEnd(')');
        return h is "" or "." or "localhost" or "127.0.0.1" or "::1" or "[::1]" or "local" or "localdb";
    }

    // Liegt der Server der Verbindung auf diesem Rechner (für TLS)?
    private static bool IsLocalServer(DatabaseKind kind, string? server) =>
        string.IsNullOrWhiteSpace(server) || Hosts(kind, server).All(IsLocalHost);

    /// <summary>
    /// Prüft, ob das Ziel ohne Rückfrage geöffnet werden darf. Im Bereich der KI (<see cref="PathGuard.TrustedHostsOnly"/>)
    /// gelten <see cref="DatabaseContext.AllowRemote"/> und <see cref="DatabaseContext.ConfirmedTargets"/> nicht: Dateien nur
    /// von Rechnern aus <c>files.trustedHosts</c>, Server auf anderen Rechnern nie.
    /// </summary>
    /// <exception cref="DatabaseException"><see cref="DatabaseErrorKind.RemoteBlocked"/> bzw. <see cref="DatabaseErrorKind.Invalid"/> (Gerät, Richtlinie verbietet).</exception>
    public static void CheckRemote(DatabaseSource source, DatabaseContext context)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(context);
        var connection = source.Connection ?? new DatabaseConnection();
        if (FileOf(connection, context) is { } full) CheckFile(full, context);
        if (ServerTarget(source) is not { } target) return;
        // C9 (Spezifikation 0.3 §6.8): im Bereich der KI gibt es keine Bestätigung und keinen vertrauenswürdigen Rahmen – ein
        // Server auf einem anderen Rechner wird ohne Verbindung abgelehnt, auch mit AllowRemote oder bestätigtem Ziel
        if (PathGuard.IsTrustedHostsOnly)
            throw new DatabaseException(DatabaseErrorKind.RemoteBlocked, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_RemoteBlocked, target));
        if (PathGuard.IsLocalOnly || !context.AllowRemote && !context.ConfirmedTargets.Contains(target))
            throw new DatabaseException(DatabaseErrorKind.RemoteBlocked, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_RemoteBlocked, target));
    }

    /// <summary>
    /// Darf die Datei gelesen werden? Geräte nie; auf anderen Rechnern nur bestätigt (<see cref="DatabaseContext.ConfirmedTargets"/>),
    /// im vertrauenswürdigen Rahmen (<see cref="DatabaseContext.AllowRemote"/>) oder wenn der Pfad-Wächter es erlaubt
    /// (vertrauenswürdiger Rechner, Einstellung); in Vorschaubildern nie. Im Bereich der KI
    /// (<see cref="PathGuard.TrustedHostsOnly"/>) nur Rechner aus <c>files.trustedHosts</c> – ohne
    /// <see cref="DatabaseContext.AllowRemote"/> und Bestätigungen. Greift nicht auf die Datei zu.
    /// </summary>
    /// <exception cref="DatabaseException">Gerät, Richtlinie verbietet, nicht bestätigt.</exception>
    internal static void CheckFile(string full, DatabaseContext context)
    {
        var verdict = PathGuard.Classify(full);
        if (verdict.Kind == PathKind.Local) return;
        if (verdict.Kind == PathKind.Device)
            throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, Strings.Core_Path_Device, full));
        var blocked = new DatabaseException(DatabaseErrorKind.RemoteBlocked, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_RemoteBlocked, full));
        if (PathGuard.IsLocalOnly) throw blocked;
        // C9 (Spezifikation 0.3 §6.8, SEC-039, SEC-044): im Bereich der KI entscheidet nur der Pfad-Wächter (Rechner aus
        // files.trustedHosts) – AllowRemote und Bestätigungen gelten dort nicht, eine Ablehnung greift nicht auf die Datei zu
        if (PathGuard.IsTrustedHostsOnly)
        {
            if (PathGuard.Denial(full) is { } refused) throw new DatabaseException(DatabaseErrorKind.RemoteBlocked, refused);
            return;
        }
        if (context.AllowRemote) return;
        var denial = PathGuard.Denial(full);
        if (denial is null) return;
        // „files.remote = Deny“ gilt auch nach einer Bestätigung
        if (PathGuard.Mode == RemoteFileAccess.Deny) throw new DatabaseException(DatabaseErrorKind.Invalid, denial);
        if (!context.ConfirmedTargets.Contains(full)) throw blocked;
    }

    /// <summary>
    /// Schlüssel der Bestätigung einer eigenen Abfrage (<see cref="DatabaseSource.Query"/>): Prüfwert aus Ziel und SQL-Text,
    /// steht nach der Bestätigung in <see cref="DatabaseContext.ConfirmedTargets"/>; null = keine eigene Abfrage.
    /// </summary>
    public static string? QueryKey(DatabaseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(source.Query)) return null;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(DatabaseLogins.TargetKey(source) + "\u001F" + source.Query.Trim()));
        return "sql:" + Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// Eigenes SQL aus der Datei läuft nur nach Bestätigung (Ziel und Text, <see cref="QueryKey"/>) oder im vertrauenswürdigen
    /// Rahmen (<see cref="DatabaseContext.AllowCustomQueries"/>), nie in Vorschaubildern.
    /// </summary>
    /// <exception cref="DatabaseException"><see cref="DatabaseErrorKind.QueryNotConfirmed"/>.</exception>
    public static void CheckQuery(DatabaseSource source, DatabaseContext context)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(context);
        if (QueryKey(source) is not { } key) return;
        if (!PathGuard.IsLocalOnly && (context.AllowCustomQueries || context.ConfirmedTargets.Contains(key))) return;
        throw new DatabaseException(DatabaseErrorKind.QueryNotConfirmed, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_QueryNotConfirmed, source.Name));
    }

    // TLS zu Servern auf anderen Rechnern: Zertifikat und Name werden geprüft; abschalten nur über die Einstellung
    private static void RequireTls(DbConnectionStringBuilder builder, DatabaseSource source, DatabaseContext context)
    {
        if (context.AllowUnencrypted || IsLocalServer(source.Kind, source.Connection?.Server)) return;
        switch (builder)
        {
            case SqlConnectionStringBuilder sql:
                sql.Encrypt = SqlConnectionEncryptOption.Mandatory;
                sql.TrustServerCertificate = false;
                break;
            case NpgsqlConnectionStringBuilder pg:
                pg.SslMode = SslMode.VerifyFull;
                break;
            case MySqlConnectionStringBuilder my:
                my.SslMode = MySqlSslMode.VerifyFull;
                break;
        }
    }

    /// <summary>
    /// Beginnt für das Lesen eine Transaktion, die am Ende zurückgerollt wird (SQL Server, ODBC, PostgreSQL und MySQL
    /// zusätzlich als „READ ONLY“); SQLite und Access sind schon nur lesend geöffnet. null = keine (Treiber kann es nicht).
    /// </summary>
    internal static DbTransaction? BeginReadOnly(DbConnection connection, DatabaseSource source)
    {
        try
        {
            switch (connection)
            {
                case Microsoft.Data.Sqlite.SqliteConnection:
                    return null;
                case MySqlConnection my:
                {
                    using (var set = my.CreateCommand())
                    {
                        set.CommandText = "SET TRANSACTION READ ONLY";
                        set.ExecuteNonQuery();
                    }
                    return my.BeginTransaction();
                }
                case NpgsqlConnection pg:
                {
                    var transaction = pg.BeginTransaction();
                    using var set = pg.CreateCommand();
                    set.Transaction = transaction;
                    set.CommandText = "SET TRANSACTION READ ONLY";
                    set.ExecuteNonQuery();
                    return transaction;
                }
                case OdbcConnection when source.Kind == DatabaseKind.Access:
                    return null;
                default:
                    return connection.BeginTransaction();
            }
        }
        catch (Exception ex) when (ex is OdbcException or InvalidOperationException or NotSupportedException)
        {
            // Treiber ohne Transaktionen (ODBC-Textdateien u. Ä.): nur der Schutz der Anweisung (SqlReadOnly) und die Rechte des Kontos
            Trace.TraceWarning($"Plakette: Datenbank „{source.Name}“ ohne Transaktion gelesen: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>Rollt die Lese-Transaktion zurück (Fehler nur im Trace).</summary>
    internal static void EndReadOnly(DbTransaction? transaction, DatabaseSource source)
    {
        if (transaction is null) return;
        try
        {
            if (transaction.Connection is { State: ConnectionState.Open }) transaction.Rollback();
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            Trace.TraceWarning($"Plakette: Datenbank „{source.Name}“: Zurückrollen fehlgeschlagen: {ex.GetType().Name}");
        }
        finally
        {
            transaction.Dispose();
        }
    }
}
