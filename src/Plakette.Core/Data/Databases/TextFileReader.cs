// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Liest Textdateien (CSV, getrennt oder mit fester Breite) mit eigenem Leser: Kodierung (BOM, UTF-8 oder Codepage),
/// Feldtrenner aus einem oder mehreren Zeichen, Textqualifizierer (verdoppelt = das Zeichen selbst, Zeilenumbrüche im
/// Wert erlaubt), Kopfzeile, Startzeile. Alle Werte bleiben Text – führende Nullen gehen nie verloren.
/// </summary>
/// <remarks>
/// Zeilen zählen als Datensätze (ein Wert mit Zeilenumbruch in Qualifizierern bleibt ein Datensatz); <see cref="TextFileSettings.StartRow"/>
/// ist der erste gelesene Datensatz, mit Kopfzeile ist er die Kopfzeile. Leere Zeilen werden übersprungen. Ohne Kopfzeile
/// heißen die Spalten „#1“, „#2“ …
/// </remarks>
public static class TextFileReader
{
    static TextFileReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Die üblichen Feldtrenner zur Auswahl: Tabulator, Semikolon, Komma, senkrechter Strich.</summary>
    public static IReadOnlyList<string> CommonDelimiters { get; } = ["\t", ";", ",", "|"];

    /// <summary>Die Codepages zur Auswahl (neben den Kodierungen von <see cref="FileEncoding"/>).</summary>
    public static IReadOnlyList<int> CommonCodePages { get; } = [65001, 1252, 1250, 1251, 28591, 28605, 850, 437, 932, 936, 949, 950];

    /// <summary>Feldtrenner aus der Einstellung: „\t“ (auch als zwei Zeichen geschrieben) ist der Tabulator; leer = Komma.</summary>
    public static string Delimiter(TextFileSettings settings)
    {
        var d = settings?.Delimiter ?? ",";
        if (d.Length == 0) return ",";
        return d.Replace("\\t", "\t", StringComparison.Ordinal);
    }

    /// <summary>Die Kodierung der Einstellung; bei <see cref="FileEncoding.Auto"/> nach BOM, sonst UTF-8, wenn gültig, sonst Windows-1252.</summary>
    /// <exception cref="DatabaseException">Die Codepage gibt es nicht.</exception>
    public static Encoding EncodingFor(TextFileSettings settings, ReadOnlySpan<byte> data, out int preamble)
    {
        preamble = 0;
        if (settings?.CodePage is { } codePage)
        {
            try
            {
                var encoding = Encoding.GetEncoding(codePage);
                preamble = PreambleLength(data, encoding);
                return encoding;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                throw new DatabaseException(DatabaseErrorKind.Invalid,
                    string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_CodePage, codePage), ex);
            }
        }
        switch (settings?.Encoding ?? FileEncoding.Auto)
        {
            case FileEncoding.Ascii: return Encoding.ASCII;
            case FileEncoding.Utf8: preamble = PreambleLength(data, Encoding.UTF8); return new UTF8Encoding(false);
            case FileEncoding.Utf16: preamble = PreambleLength(data, Encoding.Unicode); return Encoding.Unicode;
            case FileEncoding.Utf16BigEndian: preamble = PreambleLength(data, Encoding.BigEndianUnicode); return Encoding.BigEndianUnicode;
            case FileEncoding.Windows1252: return Encoding.GetEncoding(1252);
        }
        // Automatisch: BOM, sonst UTF-8, wenn die Bytes gültiges UTF-8 sind, sonst Windows-1252
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) { preamble = 3; return new UTF8Encoding(false); }
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) { preamble = 2; return Encoding.Unicode; }
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) { preamble = 2; return Encoding.BigEndianUnicode; }
        try
        {
            new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(data);
            return new UTF8Encoding(false);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252);
        }
    }

    private static int PreambleLength(ReadOnlySpan<byte> data, Encoding encoding)
    {
        var preamble = encoding.Preamble;
        return preamble.Length > 0 && data.StartsWith(preamble) ? preamble.Length : 0;
    }

    /// <summary>Liest die Datei als Text (Größengrenze, Kodierung).</summary>
    /// <exception cref="DatabaseException">Datei fehlt, ist zu groß oder nicht lesbar.</exception>
    public static string ReadText(string path, TextFileSettings settings, DatabaseContext context)
    {
        var data = ReadBytes(path, context);
        var encoding = EncodingFor(settings, data, out int preamble);
        return encoding.GetString(data, preamble, data.Length - preamble);
    }

    /// <summary>Liest die Bytes einer Datei mit Größengrenze; übersetzte Fehler.</summary>
    internal static byte[] ReadBytes(string path, DatabaseContext context)
    {
        // SEC-004: Geräte nie, Dateien auf anderen Rechnern nur bestätigt – vor jedem Zugriff
        DatabaseConnector.CheckFile(path, context);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw NotFound(path);
            if (info.Length > context.MaxFileBytes)
                throw new DatabaseException(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FileTooLarge,
                    path, info.Length / (1024 * 1024), context.MaxFileBytes / (1024 * 1024)));
            return File.ReadAllBytes(path);
        }
        catch (FileNotFoundException ex) { throw NotFound(path, ex); }
        catch (DirectoryNotFoundException ex) { throw NotFound(path, ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DatabaseException(DatabaseErrorKind.TableNotOpened, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FileUnreadable, path, ex.Message), ex);
        }
    }

    internal static DatabaseException NotFound(string path, Exception? inner = null)
    {
        var message = string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FileNotFound, path);
        return inner is null ? new DatabaseException(DatabaseErrorKind.FileNotFound, message) : new DatabaseException(DatabaseErrorKind.FileNotFound, message, inner);
    }

    /// <summary>
    /// Liest die Datensätze. Getrennt: Spalten aus der Kopfzeile (bzw. „#1“ …). Feste Breite: je Feld mit
    /// <see cref="DatabaseField.Offset"/>/<see cref="DatabaseField.Width"/> eine Spalte unter <see cref="DatabaseField.Column"/>
    /// bzw. dem Namen; Leerraum am Rand fällt weg.
    /// </summary>
    /// <param name="path">Voller Pfad.</param>
    /// <param name="settings">Einstellungen (null = Standard).</param>
    /// <param name="fields">Felder (nur bei fester Breite gebraucht).</param>
    /// <param name="context">Grenzen.</param>
    /// <param name="limit">Höchstzahl der Datensätze (Vorschau); null = alle bis <see cref="DatabaseContext.MaxRecords"/>.</param>
    /// <param name="ct">Abbruch.</param>
    /// <exception cref="DatabaseException">Datei fehlt, zu groß, zu viele Datensätze, Codepage unbekannt.</exception>
    public static RecordSet Read(string path, TextFileSettings? settings, IReadOnlyList<DatabaseField> fields, DatabaseContext context, int? limit, CancellationToken ct)
    {
        settings ??= new TextFileSettings();
        var text = ReadText(path, settings, context);
        return Parse(text, settings, fields, context.MaxRecords, limit, ct);
    }

    /// <summary>Wie <see cref="Read"/>, aber aus Text (Tests, Vorschau im Assistenten).</summary>
    public static RecordSet Parse(string text, TextFileSettings? settings, IReadOnlyList<DatabaseField> fields, int maxRecords, int? limit, CancellationToken ct)
    {
        settings ??= new TextFileSettings();
        int startRow = Math.Max(1, settings.StartRow);
        var records = settings.Structure == TextFileStructure.FixedWidth
            ? Lines(text).Select(line => new[] { line })
            : Records(text, Delimiter(settings), settings.Qualifier ?? "");

        var rows = new List<string?[]>();
        List<string>? columns = null;
        int index = 0;
        bool truncated = false;
        foreach (var record in records)
        {
            ct.ThrowIfCancellationRequested();
            index++;
            if (index < startRow) continue;
            if (record.Length == 0 || record.Length == 1 && record[0].Length == 0) continue;
            CheckColumns(record.Length);
            long chars = 0;
            foreach (var value in record) chars += value.Length;
            if (chars > MaxRecordChars)
                throw new DatabaseException(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_RecordTooLong, index, MaxRecordChars / (1024 * 1024)));
            if (settings.Structure == TextFileStructure.FixedWidth)
            {
                columns ??= FixedColumns(fields);
                if (settings.HeaderRow && index == startRow) continue;
                if (Full(rows.Count)) { truncated = true; break; }
                rows.Add(SplitFixed(record[0], fields));
                continue;
            }
            if (columns is null)
            {
                if (settings.HeaderRow)
                {
                    columns = HeaderNames(record);
                    continue;
                }
                columns = Enumerable.Range(1, record.Length).Select(i => "#" + i.ToString(CultureInfo.InvariantCulture)).ToList();
            }
            if (record.Length > columns.Count)
                for (int i = columns.Count; i < record.Length; i++) columns.Add("#" + (i + 1).ToString(CultureInfo.InvariantCulture));
            if (Full(rows.Count)) { truncated = true; break; }
            rows.Add(record);
        }
        return new RecordSet(columns ?? (settings.Structure == TextFileStructure.FixedWidth ? FixedColumns(fields) : []), rows, truncated);

        bool Full(int count)
        {
            if (limit is { } max && count >= max) return true;
            if (count >= maxRecords)
                throw new DatabaseException(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_TooManyRecords, maxRecords));
            return false;
        }
    }

    /// <summary>Die ersten <paramref name="max"/> Zeilen als Text (Vorschau der Struktur im Assistenten), ohne Zeilenende.</summary>
    public static IReadOnlyList<string> PreviewLines(string text, int max) => Lines(text).Take(Math.Max(0, max)).ToList();

    /// <summary>Höchstzahl der Spalten einer Datei bzw. Tabelle (SEC-030).</summary>
    public const int MaxColumns = 4096;

    /// <summary>Höchstzahl der Zeichen eines Datensatzes (SEC-030).</summary>
    public const int MaxRecordChars = 16 * 1024 * 1024;

    /// <summary>Spaltennamen aus der Kopfzeile: getrimmt, leer = „#n“, doppelt mit „_2“, „_3“ … (in linearer Zeit).</summary>
    /// <exception cref="DatabaseException">Mehr als <see cref="MaxColumns"/> Spalten.</exception>
    internal static List<string> HeaderNames(IReadOnlyList<string> record)
    {
        CheckColumns(record.Count);
        var names = new List<string>(record.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Je Name die nächste freie Nummer: gleiche Namen kosten so nicht jedes Mal einen Durchlauf ab „_2“
        var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < record.Count; i++)
        {
            var name = record[i].Trim();
            if (name.Length == 0) name = "#" + (i + 1).ToString(CultureInfo.InvariantCulture);
            var unique = name;
            if (!seen.Add(unique))
            {
                int n = next.GetValueOrDefault(name, 2);
                do unique = name + "_" + (n++).ToString(CultureInfo.InvariantCulture);
                while (!seen.Add(unique));
                next[name] = n;
            }
            names.Add(unique);
        }
        return names;
    }

    /// <summary>Wirft bei mehr als <see cref="MaxColumns"/> Spalten.</summary>
    internal static void CheckColumns(int count)
    {
        if (count > MaxColumns)
            throw new DatabaseException(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_TooManyColumns, MaxColumns));
    }

    private static List<string> FixedColumns(IReadOnlyList<DatabaseField> fields) =>
        fields.Where(f => f is not null && f.Include).Select(f => f.Column ?? f.Name).ToList();

    private static string?[] SplitFixed(string line, IReadOnlyList<DatabaseField> fields)
    {
        var included = fields.Where(f => f is not null && f.Include).ToList();
        var row = new string?[included.Count];
        for (int i = 0; i < included.Count; i++)
        {
            // SEC-030: negative Angaben aus der Datei sind ein Fehler, kein Absturz
            if (included[i].Offset is < 0 || included[i].Width is < 0)
                throw new DatabaseException(DatabaseErrorKind.Invalid, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_FixedWidthInvalid, included[i].Name));
            int offset = included[i].Offset ?? 0;
            int width = included[i].Width ?? Math.Max(0, line.Length - offset);
            if (offset >= line.Length) { row[i] = ""; continue; }
            row[i] = line.Substring(offset, Math.Min(width, line.Length - offset)).Trim();
        }
        return row;
    }

    /// <summary>Zeilen ohne Zeilenende (CR, LF, CRLF).</summary>
    internal static IEnumerable<string> Lines(string text)
    {
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is not ('\r' or '\n')) continue;
            yield return text[start..i];
            if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            start = i + 1;
        }
        if (start < text.Length) yield return text[start..];
    }

    /// <summary>Getrennte Datensätze; Qualifizierer umschließen Werte, verdoppelt stehen sie für sich selbst.</summary>
    internal static IEnumerable<string[]> Records(string text, string delimiter, string qualifier)
    {
        var fields = new List<string>();
        var value = new StringBuilder();
        bool quoted = false, wasQuoted = false;
        char q = qualifier.Length > 0 ? qualifier[0] : '\0';
        bool hasQualifier = qualifier.Length > 0;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == q)
                {
                    if (i + 1 < text.Length && text[i + 1] == q)
                    {
                        value.Append(q);
                        i += 2;
                        continue;
                    }
                    quoted = false;
                    i++;
                    continue;
                }
                value.Append(c);
                i++;
                continue;
            }
            if (hasQualifier && c == q && (value.Length == 0 || IsBlank(value)) && !wasQuoted)
            {
                // Leerraum vor dem Qualifizierer zählt nicht zum Wert
                value.Clear();
                quoted = true;
                wasQuoted = true;
                i++;
                continue;
            }
            if (string.CompareOrdinal(text, i, delimiter, 0, delimiter.Length) == 0)
            {
                fields.Add(Finish(value, wasQuoted));
                wasQuoted = false;
                i += delimiter.Length;
                continue;
            }
            if (c is '\r' or '\n')
            {
                fields.Add(Finish(value, wasQuoted));
                wasQuoted = false;
                yield return fields.ToArray();
                fields.Clear();
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                i++;
                continue;
            }
            value.Append(c);
            i++;
        }
        if (value.Length > 0 || fields.Count > 0 || wasQuoted)
        {
            fields.Add(Finish(value, wasQuoted));
            yield return fields.ToArray();
        }

        static string Finish(StringBuilder value, bool wasQuoted)
        {
            // Nicht umschlossene Werte behalten ihren Text genau; nach dem schließenden Qualifizierer zählt Leerraum nicht
            var result = wasQuoted ? value.ToString().TrimEnd(' ', '\t') : value.ToString();
            value.Clear();
            return result;
        }

        static bool IsBlank(StringBuilder value)
        {
            for (int k = 0; k < value.Length; k++) if (value[k] is not (' ' or '\t')) return false;
            return true;
        }
    }

    /// <summary>
    /// Schlägt Einstellungen für eine unbekannte Datei vor: Feldtrenner (Tabulator, Semikolon, Komma, senkrechter Strich –
    /// der, der in den ersten Zeilen am gleichmäßigsten vorkommt), Qualifizierer „"“, Kopfzeile, wenn die erste Zeile keine
    /// Zahlen enthält, aber eine spätere.
    /// </summary>
    public static TextFileSettings Suggest(string text)
    {
        var lines = Lines(text).Where(l => l.Length > 0).Take(20).ToList();
        var best = ",";
        double bestScore = 0;
        foreach (var candidate in CommonDelimiters)
        {
            var counts = lines.Select(l => Count(l, candidate)).ToList();
            if (counts.Count == 0 || counts[0] == 0) continue;
            int same = counts.Count(n => n == counts[0]);
            double score = counts[0] * (double)same / counts.Count;
            if (score > bestScore) { bestScore = score; best = candidate; }
        }
        var settings = new TextFileSettings { Delimiter = best };
        if (lines.Count >= 2)
        {
            var first = Records(lines[0], best, "\"").FirstOrDefault() ?? [];
            var second = Records(lines[1], best, "\"").FirstOrDefault() ?? [];
            bool firstHasNumber = first.Any(IsNumber);
            bool secondHasNumber = second.Any(IsNumber);
            settings.HeaderRow = !firstHasNumber || !secondHasNumber;
        }
        return settings;

        static int Count(string line, string delimiter)
        {
            int n = 0;
            for (int at = line.IndexOf(delimiter, StringComparison.Ordinal); at >= 0; at = line.IndexOf(delimiter, at + delimiter.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        static bool IsNumber(string value) => value.Length > 0 && double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    /// <summary>
    /// Schlägt Spaltenumbrüche für feste Breite vor: Stellen, an denen in allen Zeilen ein Leerzeichen steht und danach
    /// in mindestens einer Zeile ein Zeichen folgt.
    /// </summary>
    public static IReadOnlyList<int> SuggestBreaks(IReadOnlyList<string> lines)
    {
        var sample = lines.Where(l => l.Length > 0).Take(50).ToList();
        if (sample.Count == 0) return [];
        int width = sample.Max(l => l.Length);
        var breaks = new List<int>();
        for (int col = 1; col < width; col++)
        {
            bool allBlank = sample.All(l => col - 1 >= l.Length || l[col - 1] == ' ');
            bool anyText = sample.Any(l => col < l.Length && l[col] != ' ');
            if (allBlank && anyText) breaks.Add(col);
        }
        return breaks;
    }

    /// <summary>Felder fester Breite aus Spaltenumbrüchen (Positionen in Zeichen, aufsteigend); Namen „Feld1“ … in der Datei als Name.</summary>
    public static List<DatabaseField> FieldsFromBreaks(IReadOnlyList<int> breaks, int lineWidth, Func<int, string> name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var points = breaks.Where(b => b > 0).Distinct().Order().ToList();
        var fields = new List<DatabaseField>();
        int start = 0;
        foreach (var end in points.Append(Math.Max(lineWidth, points.LastOrDefault() + 1)))
        {
            if (end <= start) continue;
            fields.Add(new DatabaseField { Name = name(fields.Count + 1), Offset = start, Width = end - start });
            start = end;
        }
        return fields;
    }
}
