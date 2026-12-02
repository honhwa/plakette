// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Gelesene Datensätze einer Tabelle als Text: Spaltennamen und Zeilen (je Zeile ein Wert je Spalte, null = leer bzw.
/// NULL). Unveränderlich; Leser liefern die Spalten der Quelle, <see cref="Project"/> macht daraus die Felder des Etiketts.
/// </summary>
public sealed class RecordSet
{
    private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Übernimmt Spalten und Zeilen (kürzere Zeilen gelten als mit leeren Werten aufgefüllt).</summary>
    /// <param name="columns">Spaltennamen in Reihenfolge.</param>
    /// <param name="rows">Die Zeilen.</param>
    /// <param name="truncated">Es gibt mehr Datensätze, als gelesen wurden (Vorschau mit Höchstzahl).</param>
    public RecordSet(IReadOnlyList<string> columns, IReadOnlyList<string?[]> rows, bool truncated = false)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        Columns = columns;
        Rows = rows;
        Truncated = truncated;
        for (int i = 0; i < columns.Count; i++) _index.TryAdd(columns[i] ?? "", i);
    }

    /// <summary>Ohne Spalten und Zeilen.</summary>
    public static RecordSet Empty { get; } = new([], []);

    /// <summary>Spaltennamen.</summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>Die Datensätze.</summary>
    public IReadOnlyList<string?[]> Rows { get; }

    /// <summary>Zahl der Datensätze.</summary>
    public int Count => Rows.Count;

    /// <summary>Es gibt mehr Datensätze, als gelesen wurden (Höchstzahl der Vorschau).</summary>
    public bool Truncated { get; }

    /// <summary>
    /// Index der Spalte: Name ohne Groß-/Kleinschreibung, sonst „#n“ (1-basiert, z. B. für Textdateien ohne Kopfzeile);
    /// -1 = gibt es nicht.
    /// </summary>
    public int IndexOf(string? column)
    {
        if (string.IsNullOrEmpty(column)) return -1;
        if (_index.TryGetValue(column, out var at)) return at;
        if (column.Length > 1 && column[0] == '#'
            && int.TryParse(column.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number >= 1 && number <= Columns.Count)
            return number - 1;
        return -1;
    }

    /// <summary>Wert in Zeile <paramref name="row"/>, Spalte <paramref name="column"/> (außerhalb = null).</summary>
    public string? Value(int row, int column)
    {
        var values = Rows[row];
        return column >= 0 && column < values.Length ? values[column] : null;
    }

    /// <summary>
    /// Macht aus den Spalten der Quelle die eingelesenen Felder des Etiketts (<see cref="DatabaseField.Include"/>), in
    /// ihrer Reihenfolge und unter ihrem Namen: Spalte = <see cref="DatabaseField.Column"/>, sonst der Name; „Tabelle.Spalte“
    /// gilt auch nur mit dem Teil nach dem letzten Punkt.
    /// </summary>
    /// <exception cref="DatabaseException">Eine Spalte gibt es nicht (übersetzt, mit Datenbank und Feld).</exception>
    public RecordSet Project(string database, IEnumerable<DatabaseField> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var included = fields.Where(f => f is not null && f.Include).ToList();
        var map = new int[included.Count];
        for (int i = 0; i < included.Count; i++)
        {
            var field = included[i];
            var column = field.Column ?? field.Name;
            int at = IndexOf(column);
            if (at < 0 && column.LastIndexOf('.') is var dot and > 0) at = IndexOf(column[(dot + 1)..]);
            if (at < 0)
                throw new DatabaseException(DatabaseErrorKind.FieldMissing,
                    string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FieldMissing, database, field.Name, column));
            map[i] = at;
        }
        var rows = new List<string?[]>(Rows.Count);
        foreach (var source in Rows)
        {
            var row = new string?[map.Length];
            for (int i = 0; i < map.Length; i++) row[i] = map[i] < source.Length ? source[map[i]] : null;
            rows.Add(row);
        }
        return new RecordSet(included.Select(f => f.Name).ToList(), rows, Truncated);
    }

    /// <summary>Nur die Zeilen <paramref name="indices"/> in dieser Reihenfolge.</summary>
    public RecordSet Select(IEnumerable<int> indices) =>
        new(Columns, indices.Where(i => i >= 0 && i < Rows.Count).Select(i => Rows[i]).ToList(), Truncated);
}
