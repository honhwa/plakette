// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ExcelDataReader;
using ExcelNumberFormat;
using Plakette.Core.Resources;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Liest Excel-Dateien (.xlsx, .xlsm, .xls) ohne Office (ExcelDataReader, MIT): Tabellen sind die Arbeitsblätter, die
/// erste Zeile enthält die Feldnamen, alle Werte werden als Text so geliefert, wie Excel sie anzeigt (Zahlenformat der
/// Zelle, z. B. „00000“ – führende Nullen bleiben; Textzellen unverändert).
/// </summary>
/// <remarks>
/// Schutz gegen bösartige Dateien: Größe der Datei, bei xlsx/xlsm vorab Zahl, entpackte Größe und Packrate der Einträge
/// (ZIP-Bombe), Höchstzahl der Datensätze. Nur lesend; Makros werden nie ausgeführt.
/// </remarks>
public static class ExcelReader
{
    /// <summary>Höchstzahl der Einträge im Paket einer xlsx-Datei.</summary>
    internal const int MaxEntries = 10_000;

    /// <summary>Größte Packrate (entpackt/gepackt) eines Eintrags über 1 MiB.</summary>
    internal const int MaxRatio = 200;

    static ExcelReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Die Namen der Arbeitsblätter in Reihenfolge.</summary>
    /// <exception cref="DatabaseException">Datei fehlt, ist zu groß, beschädigt oder keine Excel-Datei.</exception>
    public static IReadOnlyList<string> Sheets(string path, DatabaseContext context)
    {
        var names = new List<string>();
        Open(path, context, reader =>
        {
            do names.Add(reader.Name ?? "");
            while (reader.NextResult());
        });
        return names;
    }

    /// <summary>
    /// Liest ein Arbeitsblatt (leer = das erste): Spalten aus der ersten Zeile, dann die Datensätze (leere Zeilen
    /// übersprungen).
    /// </summary>
    /// <exception cref="DatabaseException">Datei fehlt, beschädigt, Blatt fehlt, zu viele Datensätze.</exception>
    public static RecordSet Read(string path, string? sheet, DatabaseContext context, int? limit, CancellationToken ct)
    {
        RecordSet? result = null;
        bool found = false;
        Open(path, context, reader =>
        {
            do
            {
                if (!string.IsNullOrEmpty(sheet) && !string.Equals(reader.Name, sheet, StringComparison.OrdinalIgnoreCase)) continue;
                found = true;
                result = ReadSheet(reader, context, limit, ct);
                return;
            }
            while (reader.NextResult());
        });
        if (!found)
            throw new DatabaseException(DatabaseErrorKind.TableNotOpened, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_SheetMissing, sheet ?? "", path));
        return result ?? RecordSet.Empty;
    }

    private static RecordSet ReadSheet(IExcelDataReader reader, DatabaseContext context, int? limit, CancellationToken ct)
    {
        List<string>? columns = null;
        var rows = new List<string?[]>();
        bool truncated = false;
        var formats = new Dictionary<string, NumberFormat>(StringComparer.Ordinal);
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            int count = reader.FieldCount;
            // SEC-030: nicht je Zeile ein beliebig großes Feld anlegen
            TextFileReader.CheckColumns(count);
            var values = new string?[count];
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                values[i] = CellText(reader, i, context.Culture, formats);
                any |= !string.IsNullOrEmpty(values[i]);
            }
            if (!any) continue;
            if (columns is null)
            {
                columns = TextFileReader.HeaderNames(values.Select(v => v ?? "").ToList());
                continue;
            }
            if (limit is { } max && rows.Count >= max) { truncated = true; break; }
            if (rows.Count >= context.MaxRecords)
                throw new DatabaseException(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_TooManyRecords, context.MaxRecords));
            for (int i = columns.Count; i < count; i++) columns.Add("#" + (i + 1).ToString(CultureInfo.InvariantCulture));
            rows.Add(values);
        }
        return new RecordSet(columns ?? [], rows, truncated);
    }

    /// <summary>Text der Zelle wie in Excel angezeigt: Zahlenformat der Zelle, sonst Text bzw. Wert in der Kultur.</summary>
    internal static string? CellText(IExcelDataReader reader, int column, CultureInfo culture, Dictionary<string, NumberFormat> formats)
    {
        var value = reader.GetValue(column);
        switch (value)
        {
            case null:
                return null;
            case string text:
                return text;
            case bool flag:
                return flag ? "TRUE" : "FALSE";
        }
        string? formatString = null;
        try { formatString = reader.GetNumberFormatString(column); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IndexOutOfRangeException) { formatString = null; }
        if (!string.IsNullOrEmpty(formatString))
        {
            if (!formats.TryGetValue(formatString, out var format)) formats[formatString] = format = new NumberFormat(formatString);
            if (format.IsValid)
            {
                try
                {
                    return format.Format(value, culture);
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidCastException or OverflowException)
                {
                    Trace.TraceWarning($"Plakette: Zahlenformat „{formatString}“ nicht anwendbar: {ex.Message}");
                }
            }
        }
        return value switch
        {
            DateTime date => date.TimeOfDay == TimeSpan.Zero ? date.ToString("d", culture) : date.ToString("g", culture),
            double number => number.ToString("G15", culture),
            IFormattable formattable => formattable.ToString(null, culture),
            _ => value.ToString(),
        };
    }

    private static void Open(string path, DatabaseContext context, Action<IExcelDataReader> read)
    {
        var data = TextFileReader.ReadBytes(path, context);
        if (IsZip(data)) CheckPackage(data, path, context);
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var reader = ExcelReaderFactory.CreateReader(stream, new ExcelReaderConfiguration { FallbackEncoding = Encoding.GetEncoding(1252) });
            read(reader);
        }
        catch (DatabaseException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ExcelDataReader.Exceptions.HeaderException)
        {
            throw new DatabaseException(DatabaseErrorKind.UnknownFormat, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_UnknownFormat, path), ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Plakette: Excel-Datei „{path}“ nicht lesbar: {ex.GetType().Name} {ex.Message}");
            throw new DatabaseException(DatabaseErrorKind.InvalidFormat, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_InvalidFormat, path), ex);
        }
    }

    private static bool IsZip(ReadOnlySpan<byte> data) => data.Length >= 4 && data[0] == 'P' && data[1] == 'K' && data[2] == 3 && data[3] == 4;

    /// <summary>Prüft das ZIP-Paket vorab: Zahl der Einträge, entpackte Gesamtgröße, Packrate (ZIP-Bombe).</summary>
    internal static void CheckPackage(byte[] data, string path, DatabaseContext context)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data, writable: false), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries) throw Bomb(path);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                total += entry.Length;
                if (entry.Length < 0 || total > context.MaxUnpackedBytes) throw Bomb(path);
                if (entry.Length > 1024 * 1024 && entry.CompressedLength > 0 && entry.Length / entry.CompressedLength > MaxRatio) throw Bomb(path);
            }
        }
        catch (InvalidDataException ex)
        {
            throw new DatabaseException(DatabaseErrorKind.InvalidFormat, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_InvalidFormat, path), ex);
        }
    }

    private static DatabaseException Bomb(string path) =>
        new(DatabaseErrorKind.TooLarge, string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Error_PackageTooLarge, path));
}
