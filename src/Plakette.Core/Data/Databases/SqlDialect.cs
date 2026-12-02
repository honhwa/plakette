// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Core.Data.Databases;

/// <summary>Wie eine Abfrage die Zahl der Datensätze begrenzt.</summary>
public enum SqlLimitStyle
{
    /// <summary>Keine Begrenzung in SQL (der Leser hört nach n Datensätzen auf).</summary>
    None,
    /// <summary><c>SELECT TOP n</c> (SQL Server, Access).</summary>
    Top,
    /// <summary><c>LIMIT n</c> (SQLite, PostgreSQL, MySQL/MariaDB).</summary>
    Limit,
    /// <summary><c>FETCH FIRST n ROWS ONLY</c> (Oracle 12c und neuer, SQL-Norm).</summary>
    FetchFirst,
    /// <summary><c>SELECT FIRST n</c> (Informix).</summary>
    First,
}

/// <summary>
/// Eigenheiten einer SQL-Datenbank: Quotierung von Namen, Parameterzeichen, Begrenzung der Datensätze (Vorschau) und
/// Rest-Funktion. Je Art bzw. – bei ODBC – je Treiber (SQL Server, MySQL/MariaDB, Access, Oracle, PostgreSQL, SQLite,
/// FoxPro, Informix, Gupta/SQLBase, sonst die SQL-Norm).
/// </summary>
/// <param name="Name">Name zur Anzeige und für Tests.</param>
/// <param name="OpenQuote">Zeichen vor einem Namen.</param>
/// <param name="CloseQuote">Zeichen nach einem Namen (im Namen verdoppelt).</param>
/// <param name="ParameterPrefix">Vorsatz benannter Parameter („@“, „:“); null = Fragezeichen in Reihenfolge (ODBC).</param>
/// <param name="Limit">Begrenzung.</param>
/// <param name="ModFormat">Rest der Division mit {0} und {1}.</param>
public sealed record SqlDialect(string Name, string OpenQuote, string CloseQuote, string? ParameterPrefix, SqlLimitStyle Limit, string ModFormat)
{
    /// <summary>Microsoft SQL Server.</summary>
    public static readonly SqlDialect SqlServer = new("sqlServer", "[", "]", "@", SqlLimitStyle.Top, "({0}) % {1}");

    /// <summary>SQLite.</summary>
    public static readonly SqlDialect Sqlite = new("sqlite", "\"", "\"", "@", SqlLimitStyle.Limit, "({0}) % {1}");

    /// <summary>PostgreSQL.</summary>
    public static readonly SqlDialect PostgreSql = new("postgreSql", "\"", "\"", "@", SqlLimitStyle.Limit, "({0}) % {1}");

    /// <summary>MySQL/MariaDB.</summary>
    public static readonly SqlDialect MySql = new("mySql", "`", "`", "@", SqlLimitStyle.Limit, "({0}) % {1}");

    /// <summary>Allgemein über ODBC (SQL-Norm, Fragezeichen als Parameter, ODBC-Funktion für den Rest).</summary>
    public static readonly SqlDialect OdbcStandard = new("odbc", "\"", "\"", null, SqlLimitStyle.None, "{{fn MOD({0}, {1})}}");

    /// <summary>Für eine Art; bei ODBC und Access nach dem Treibernamen (<paramref name="odbcDriver"/>).</summary>
    public static SqlDialect For(DatabaseKind kind, string? odbcDriver = null) => kind switch
    {
        DatabaseKind.SqlServer => SqlServer,
        DatabaseKind.Sqlite => Sqlite,
        DatabaseKind.PostgreSql => PostgreSql,
        DatabaseKind.MySql => MySql,
        DatabaseKind.Access => ForOdbcDriver("Microsoft Access Driver"),
        _ => ForOdbcDriver(odbcDriver),
    };

    /// <summary>ODBC: Quotierung und Begrenzung nach dem Namen des Treibers; Parameter immer als „?“.</summary>
    public static SqlDialect ForOdbcDriver(string? driver)
    {
        var d = (driver ?? "").ToLowerInvariant();
        if (d.Contains("sql server", StringComparison.Ordinal) || d.Contains("sqlsrv", StringComparison.Ordinal) || d.Contains("sqlncli", StringComparison.Ordinal))
            return new("odbc:sqlServer", "[", "]", null, SqlLimitStyle.Top, "({0}) % {1}");
        if (d.Contains("access", StringComparison.Ordinal) || d.Contains("*.mdb", StringComparison.Ordinal) || d.Contains("odbcjt", StringComparison.Ordinal) || d.Contains("aceodbc", StringComparison.Ordinal))
            return new("odbc:access", "[", "]", null, SqlLimitStyle.Top, "({0}) MOD {1}");
        if (d.Contains("mysql", StringComparison.Ordinal) || d.Contains("mariadb", StringComparison.Ordinal))
            return new("odbc:mySql", "`", "`", null, SqlLimitStyle.Limit, "({0}) % {1}");
        if (d.Contains("oracle", StringComparison.Ordinal) || d.Contains("sqora", StringComparison.Ordinal))
            return new("odbc:oracle", "\"", "\"", null, SqlLimitStyle.FetchFirst, "MOD({0}, {1})");
        if (d.Contains("postgres", StringComparison.Ordinal) || d.Contains("psqlodbc", StringComparison.Ordinal))
            return new("odbc:postgreSql", "\"", "\"", null, SqlLimitStyle.Limit, "({0}) % {1}");
        if (d.Contains("sqlite", StringComparison.Ordinal))
            return new("odbc:sqlite", "\"", "\"", null, SqlLimitStyle.Limit, "({0}) % {1}");
        if (d.Contains("foxpro", StringComparison.Ordinal) || d.Contains("vfpodbc", StringComparison.Ordinal))
            return new("odbc:foxPro", "", "", null, SqlLimitStyle.Top, "MOD({0}, {1})");
        if (d.Contains("informix", StringComparison.Ordinal))
            return new("odbc:informix", "\"", "\"", null, SqlLimitStyle.First, "MOD({0}, {1})");
        if (d.Contains("gupta", StringComparison.Ordinal) || d.Contains("sqlbase", StringComparison.Ordinal))
            return new("odbc:gupta", "\"", "\"", null, SqlLimitStyle.None, "@MOD({0}, {1})");
        return OdbcStandard;
    }

    /// <summary>Benannte Parameter (sonst „?“ in Reihenfolge)?</summary>
    public bool NamedParameters => ParameterPrefix is not null;

    /// <summary>
    /// Quotiert einen Namen; „Schema.Tabelle“ bzw. „Tabelle.Spalte“ wird je Teil quotiert. Jeder Teil wird immer selbst
    /// quotiert (SEC-033): ein schon quotierter Teil nur, wenn er gültig quotiert ist (dann ohne seine Zeichen neu), das
    /// schließende Zeichen im Namen wird verdoppelt. Steuerzeichen sind nie Teil eines Namens; ohne Quotierung (FoxPro)
    /// nur Buchstaben, Ziffern, „_“ und „$“.
    /// </summary>
    /// <exception cref="DatabaseException">Steuerzeichen bzw. ein Name, der sich in diesem Dialekt nicht sicher schreiben lässt.</exception>
    public string Quote(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        if (identifier.Any(char.IsControl)) throw Unsafe(identifier);
        var sb = new StringBuilder();
        foreach (var part in SplitParts(identifier))
        {
            if (sb.Length > 0) sb.Append('.');
            var name = Unquoted(part);
            if (OpenQuote.Length == 0)
            {
                if (name.Length == 0 || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '$')) throw Unsafe(identifier);
                sb.Append(name);
                continue;
            }
            sb.Append(OpenQuote).Append(name.Replace(CloseQuote, CloseQuote + CloseQuote, StringComparison.Ordinal)).Append(CloseQuote);
        }
        return sb.ToString();
    }

    // Ein gültig quotierter Teil („[a]]b]“ → „a]b“); sonst der Teil selbst als Name
    private string Unquoted(string part)
    {
        if (OpenQuote.Length == 0 || part.Length < 2 || !part.StartsWith(OpenQuote, StringComparison.Ordinal) || !part.EndsWith(CloseQuote, StringComparison.Ordinal))
            return part;
        var inner = part[OpenQuote.Length..^CloseQuote.Length];
        var doubled = CloseQuote + CloseQuote;
        var probe = inner.Replace(doubled, "", StringComparison.Ordinal);
        return probe.Contains(CloseQuote, StringComparison.Ordinal) ? part : inner.Replace(doubled, CloseQuote, StringComparison.Ordinal);
    }

    private static DatabaseException Unsafe(string identifier) =>
        new(DatabaseErrorKind.Invalid, string.Format(System.Globalization.CultureInfo.CurrentCulture, Plakette.Core.Resources.DatabaseStrings.Database_Error_IdentifierInvalid,
            new string(identifier.Select(c => char.IsControl(c) ? '?' : c).ToArray())));

    /// <summary>Teilt am Punkt, außer innerhalb schon quotierter Teile.</summary>
    private IEnumerable<string> SplitParts(string identifier)
    {
        var current = new StringBuilder();
        bool inQuote = false;
        foreach (char c in identifier)
        {
            if (!inQuote && OpenQuote.Length > 0 && c == OpenQuote[0] && current.Length == 0) inQuote = true;
            else if (inQuote && CloseQuote.Length > 0 && c == CloseQuote[0]) inQuote = false;
            if (c == '.' && !inQuote)
            {
                yield return current.ToString();
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        yield return current.ToString();
    }
}
