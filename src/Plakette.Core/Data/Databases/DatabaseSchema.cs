// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Core.Data.Databases;

/// <summary>Felder aus Spalten einer Quelle: gültige, eindeutige Namen für das Etikett und Datentypen.</summary>
public static class DatabaseSchema
{
    /// <summary>
    /// Ein Feld zu einer Spalte: Name nach den Regeln für Datenquellen (Buchstaben, Ziffern, „_“, höchstens
    /// <see cref="Variable.MaxNameLength"/> Zeichen, eindeutig in <paramref name="taken"/>), Spalte = Name der Quelle, wenn er
    /// abweicht.
    /// </summary>
    public static DatabaseField FieldFor(string column, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var name = NameFor(column, taken);
        return new DatabaseField { Name = name, Column = string.Equals(name, column, StringComparison.Ordinal) ? null : column };
    }

    /// <summary>Ein gültiger, freier Name aus einem beliebigen Spaltennamen (z. B. „Artikel-Nr.“ → „Artikel_Nr“).</summary>
    public static string NameFor(string? column, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var sb = new StringBuilder();
        foreach (var rune in (column ?? "").Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            if (Rune.IsLetter(rune) || Rune.IsDigit(rune) && Rune.GetUnicodeCategory(rune) == UnicodeCategory.DecimalDigitNumber) sb.Append(rune.ToString());
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        var name = sb.ToString().Trim('_');
        if (name.Length == 0) name = Resources.DatabaseStrings.Database_Name_Field;
        if (!char.IsLetter(name[0]) && name[0] != '_') name = "_" + name;
        if (name.Length > Variable.MaxNameLength) name = name[..Variable.MaxNameLength];
        var unique = name;
        for (int n = 2; taken.Contains(unique) || !Variable.IsValidName(unique); n++)
        {
            var suffix = "_" + n.ToString(CultureInfo.InvariantCulture);
            unique = (name.Length + suffix.Length > Variable.MaxNameLength ? name[..(Variable.MaxNameLength - suffix.Length)] : name) + suffix;
            if (n > 10_000) break;
        }
        taken.Add(unique);
        return unique;
    }

    /// <summary>Felder zu den Spalten (alle Text).</summary>
    public static List<DatabaseField> FieldsFor(IEnumerable<string> columns)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return columns.Select(c => FieldFor(c, taken)).ToList();
    }

    /// <summary>Datentyp zu einem .NET-Typ des Treibers.</summary>
    public static DatabaseFieldType TypeOf(Type? type)
    {
        if (type is null) return DatabaseFieldType.Text;
        if (type == typeof(bool)) return DatabaseFieldType.Boolean;
        if (type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly)) return DatabaseFieldType.Date;
        if (type == typeof(byte[])) return DatabaseFieldType.Binary;
        if (type == typeof(byte) || type == typeof(short) || type == typeof(int) || type == typeof(long) || type == typeof(sbyte)
            || type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong) || type == typeof(float) || type == typeof(double)
            || type == typeof(decimal))
            return DatabaseFieldType.Number;
        return DatabaseFieldType.Text;
    }

    /// <summary>
    /// Der Name einer neuen Datenbank aus einem Tabellen- bzw. Dateinamen: gültig und frei im Namensraum des Etiketts
    /// (<paramref name="taken"/> enthält alle Namen von Variablen, Funktionen und Datenbanken).
    /// </summary>
    public static string DatabaseNameFor(string? source, ISet<string> taken)
    {
        var bare = source ?? "";
        // Datei (mit Ordner oder bekannter Endung): Name ohne Endung; „Schema.Tabelle“: die Tabelle
        if (bare.IndexOfAny(['/', '\\']) >= 0 || DatabasePaths.KindFor(bare) is not null) bare = Path.GetFileNameWithoutExtension(bare);
        else if (bare.LastIndexOf('.') is var dot and > 0) bare = bare[(dot + 1)..];
        return NameFor(bare.Length == 0 ? Resources.DatabaseStrings.Database_Name_Data : bare, taken);
    }
}
