// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Databases;

/// <summary>Ein Parameter einer Abfrage: Name (ohne Vorsatz, bei „?“ nur zur Anzeige) und Wert (Text, Zahl, Datum, Wahrheitswert oder null).</summary>
public sealed record SqlParameterValue(string Name, object? Value);

/// <summary>Eine fertige Abfrage: SQL-Text ohne eingesetzte Werte und die Parameter in Reihenfolge.</summary>
public sealed record SqlQuery(string Text, IReadOnlyList<SqlParameterValue> Parameters);

/// <summary>
/// Baut die Abfrage einer Datenbank: Tabelle mit den eingelesenen Feldern oder eigene Abfrage, Filter (verschachtelte
/// Gruppen, UND/ODER/ENTWEDER-ODER, NICHT), Sortierung und Begrenzung je Dialekt. <b>Werte werden nie in den SQL-Text
/// eingesetzt</b>, sondern als Parameter übergeben (Filterwerte, Parameter der eigenen Abfrage).
/// </summary>
public static class SqlQueryBuilder
{
    /// <summary>Name der eingeschlossenen eigenen Abfrage, wenn Filter, Sortierung oder Begrenzung dazukommen.</summary>
    internal const string InnerAlias = "plakette_q";

    /// <summary>Die Abfrage für <paramref name="source"/>.</summary>
    /// <param name="source">Die Datenbank.</param>
    /// <param name="dialect">Eigenheiten der Datenbank.</param>
    /// <param name="values">Werte der Variablen für Platzhalter in Filterwerten und Parametern.</param>
    /// <param name="limit">Höchstzahl der Datensätze (Vorschau); null = alle.</param>
    /// <param name="culture">Kultur zum Lesen von Zahlen und Datum in Filterwerten.</param>
    /// <exception cref="DatabaseException">Keine Tabelle, Platzhalter unbekannt, Filterwert passt nicht zum Feld (übersetzt).</exception>
    public static SqlQuery Build(DatabaseSource source, SqlDialect dialect, IReadOnlyDictionary<string, string> values, int? limit, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(values);
        var parameters = new List<SqlParameterValue>();
        var fields = AllFields(source);
        bool custom = !string.IsNullOrWhiteSpace(source.Query);

        string from;
        string select;
        if (custom)
        {
            var inner = CustomQuery(source, dialect, values, parameters);
            bool wrap = source.Filter is not null || source.Sort.Count > 0 || limit is not null;
            if (!wrap) return new SqlQuery(inner, parameters);
            from = "(" + inner + ") " + InnerAlias;
            select = "*";
        }
        else
        {
            var table = source.Tables.FirstOrDefault(t => t is not null && !string.IsNullOrWhiteSpace(t.Name))
                ?? throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_NoTable, source.Name));
            from = dialect.Quote(table.Name.Trim());
            var included = table.Fields.Where(f => f is not null && f.Include).ToList();
            select = included.Count == 0 ? "*" : string.Join(", ", included.Select(f => dialect.Quote(f.Column ?? f.Name)));
        }

        string Column(string fieldName)
        {
            var field = fields.FirstOrDefault(f => string.Equals(f.Name, fieldName, StringComparison.OrdinalIgnoreCase));
            var column = field?.Column ?? field?.Name ?? fieldName;
            // In einer eingeschlossenen Abfrage gilt nur der Spaltenname
            if (custom && column.LastIndexOf('.') is var dot and > 0) column = column[(dot + 1)..];
            return dialect.Quote(column);
        }

        var sql = new StringBuilder("SELECT ");
        if (limit is { } top)
        {
            if (dialect.Limit == SqlLimitStyle.Top) sql.Append("TOP ").Append(top.ToString(CultureInfo.InvariantCulture)).Append(' ');
            if (dialect.Limit == SqlLimitStyle.First) sql.Append("FIRST ").Append(top.ToString(CultureInfo.InvariantCulture)).Append(' ');
        }
        sql.Append(select).Append(" FROM ").Append(from);
        if (source.Filter is { } filter && !IsEmpty(filter))
            sql.Append(" WHERE ").Append(Condition(filter, dialect, fields, Column, values, parameters, culture));
        var order = source.Sort.Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Field)).ToList();
        if (order.Count > 0)
            sql.Append(" ORDER BY ").Append(string.Join(", ", order.Select(s => Column(s.Field) + (s.Descending ? " DESC" : " ASC"))));
        if (limit is { } n)
        {
            if (dialect.Limit == SqlLimitStyle.Limit) sql.Append(" LIMIT ").Append(n.ToString(CultureInfo.InvariantCulture));
            if (dialect.Limit == SqlLimitStyle.FetchFirst) sql.Append(" FETCH FIRST ").Append(n.ToString(CultureInfo.InvariantCulture)).Append(" ROWS ONLY");
        }
        return new SqlQuery(sql.ToString(), parameters);
    }

    /// <summary>Alle Felder aller Tabellen.</summary>
    internal static List<DatabaseField> AllFields(DatabaseSource source) =>
        (source.Tables ?? []).Where(t => t is not null).SelectMany(t => t.Fields ?? []).Where(f => f is not null).ToList();

    /// <summary>Hat die Gruppe (auch verschachtelt) keine Bedingung?</summary>
    internal static bool IsEmpty(FilterGroup group) =>
        (group.Conditions ?? []).All(c => c is null) && (group.Groups ?? []).All(g => g is null || IsEmpty(g));

    /// <summary>
    /// Die eigene Abfrage mit ihren Parametern: Platzhalter „@Name“ bzw. „:Name“ werden bei ODBC in „?“ umgeschrieben (in
    /// Reihenfolge, auch mehrfach), sonst auf den Vorsatz des Dialekts gebracht.
    /// </summary>
    internal static string CustomQuery(DatabaseSource source, SqlDialect dialect, IReadOnlyDictionary<string, string> values, List<SqlParameterValue> parameters)
    {
        // SEC-005: eine eigene Abfrage aus der Datei ist genau eine lesende Anweisung
        SqlReadOnly.Check(source.Query, source.Name);
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in source.QueryParameters ?? [])
        {
            if (parameter is null) continue;
            var name = (parameter.Name ?? "").Trim().TrimStart('@', ':', '?', '$');
            if (name.Length > 0) byName[name] = Render(parameter.Value, values, source.Name);
        }
        var query = source.Query!.Trim().TrimEnd(';');
        var sb = new StringBuilder();
        int i = 0;
        while (i < query.Length)
        {
            char c = query[i];
            // Texte und Namen in Anführungszeichen und Kommentare unverändert übernehmen
            if (c is '\'' or '"' or '`' or '[')
            {
                char close = c == '[' ? ']' : c;
                int end = query.IndexOf(close, i + 1);
                while (end > 0 && end + 1 < query.Length && query[end + 1] == close && c != '[') end = query.IndexOf(close, end + 2);
                end = end < 0 ? query.Length - 1 : end;
                sb.Append(query, i, end - i + 1);
                i = end + 1;
                continue;
            }
            if (c == '-' && i + 1 < query.Length && query[i + 1] == '-')
            {
                int end = query.IndexOfAny(['\r', '\n'], i);
                end = end < 0 ? query.Length : end;
                sb.Append(query, i, end - i);
                i = end;
                continue;
            }
            if ((c is '@' or ':') && i + 1 < query.Length && (char.IsLetter(query[i + 1]) || query[i + 1] == '_')
                && (i == 0 || !char.IsLetterOrDigit(query[i - 1]) && query[i - 1] is not (':' or '@')))
            {
                int end = i + 1;
                while (end < query.Length && (char.IsLetterOrDigit(query[end]) || query[end] == '_')) end++;
                var name = query[(i + 1)..end];
                if (byName.TryGetValue(name, out var value))
                {
                    if (dialect.NamedParameters)
                    {
                        sb.Append(dialect.ParameterPrefix).Append(name);
                        if (!parameters.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                            parameters.Add(new SqlParameterValue(name, value));
                    }
                    else
                    {
                        sb.Append('?');
                        parameters.Add(new SqlParameterValue(name, value));
                    }
                    i = end;
                    continue;
                }
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static string Condition(FilterGroup group, SqlDialect dialect, List<DatabaseField> fields, Func<string, string> column,
        IReadOnlyDictionary<string, string> values, List<SqlParameterValue> parameters, CultureInfo culture)
    {
        var parts = new List<string>();
        foreach (var condition in group.Conditions ?? [])
        {
            if (condition is null) continue;
            parts.Add(Comparison(condition, dialect, fields, column, values, parameters, culture));
        }
        foreach (var child in group.Groups ?? [])
        {
            if (child is null || IsEmpty(child)) continue;
            parts.Add(Condition(child, dialect, fields, column, values, parameters, culture));
        }
        string body = parts.Count switch
        {
            0 => "1=1",
            1 => parts[0],
            _ => group.Logic switch
            {
                FilterLogic.Or => string.Join(" OR ", parts),
                // Ungerade Zahl erfüllter Bedingungen: Summe der Treffer modulo 2
                FilterLogic.Xor => string.Format(CultureInfo.InvariantCulture, dialect.ModFormat,
                    string.Join(" + ", parts.Select(p => "CASE WHEN " + p + " THEN 1 ELSE 0 END")), 2) + " = 1",
                _ => string.Join(" AND ", parts),
            },
        };
        return (group.Negate ? "NOT (" : "(") + body + ")";
    }

    private static string Comparison(FilterCondition condition, SqlDialect dialect, List<DatabaseField> fields, Func<string, string> column,
        IReadOnlyDictionary<string, string> values, List<SqlParameterValue> parameters, CultureInfo culture)
    {
        var field = fields.FirstOrDefault(f => string.Equals(f.Name, condition.Field, StringComparison.OrdinalIgnoreCase));
        var type = field?.Type ?? DatabaseFieldType.Text;
        var col = column(condition.Field ?? "");
        switch (condition.Operator)
        {
            case FilterOperator.IsEmpty:
                return type == DatabaseFieldType.Text ? "(" + col + " IS NULL OR " + col + " = '')" : col + " IS NULL";
            case FilterOperator.IsNotEmpty:
                return type == DatabaseFieldType.Text ? "(" + col + " IS NOT NULL AND " + col + " <> '')" : col + " IS NOT NULL";
        }
        var text = Render(condition.Value, values, condition.Field ?? "");
        object? value = condition.Operator == FilterOperator.Like ? text : Typed(text, field, culture);
        string name = "p" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(new SqlParameterValue(name, value));
        string placeholder = dialect.NamedParameters ? dialect.ParameterPrefix + name : "?";
        string op = condition.Operator switch
        {
            FilterOperator.NotEqual => "<>",
            FilterOperator.Greater => ">",
            FilterOperator.GreaterOrEqual => ">=",
            FilterOperator.Less => "<",
            FilterOperator.LessOrEqual => "<=",
            FilterOperator.Like => "LIKE",
            _ => "=",
        };
        return col + " " + op + " " + placeholder;
    }

    /// <summary>Setzt die Variablen in einen Filter- oder Parameterwert ein (übersetzter Fehler bei unbekanntem Namen).</summary>
    internal static string Render(string? template, IReadOnlyDictionary<string, string> values, string where)
    {
        try
        {
            return Template.Parse(template ?? "").Render(values);
        }
        catch (TemplateException ex)
        {
            throw new DatabaseException(DatabaseErrorKind.Invalid,
                string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FilterValue, where, ex.Message), ex);
        }
    }

    /// <summary>Filterwert im Datentyp des Felds (Zahl, Datum, Wahrheitswert), sonst Text.</summary>
    /// <exception cref="DatabaseException">Der Wert passt nicht zum Datentyp.</exception>
    internal static object? Typed(string text, DatabaseField? field, CultureInfo culture)
    {
        var type = field?.Type ?? DatabaseFieldType.Text;
        var trimmed = text.Trim();
        switch (type)
        {
            case DatabaseFieldType.Number:
                if (RecordFilter.TryNumber(trimmed, culture, out var number)) return number;
                break;
            case DatabaseFieldType.Date:
                if (RecordFilter.TryDate(trimmed, field?.DateFormat, culture, out var date)) return date;
                break;
            case DatabaseFieldType.Boolean:
                if (RecordFilter.TryBoolean(trimmed, out var flag)) return flag;
                break;
            default:
                return text;
        }
        throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FilterType,
            field?.Name ?? "", text, TypeName(type)));
    }

    /// <summary>Anzeigename eines Datentyps in der Sprache der Oberfläche.</summary>
    public static string TypeName(DatabaseFieldType type) => type switch
    {
        DatabaseFieldType.Number => DatabaseStrings.Database_Type_Number,
        DatabaseFieldType.Date => DatabaseStrings.Database_Type_Date,
        DatabaseFieldType.Boolean => DatabaseStrings.Database_Type_Boolean,
        DatabaseFieldType.Binary => DatabaseStrings.Database_Type_Binary,
        _ => DatabaseStrings.Database_Type_Text,
    };
}
