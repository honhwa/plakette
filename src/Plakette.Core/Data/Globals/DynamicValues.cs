// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Plakette.Core.Data;

/// <summary>
/// Dynamischer Wert (Kapitel 14 DA-250 … DA-257, DF-586 … DF-590): die zuletzt verwendeten Werte der Variablen mit
/// <see cref="Variable.RememberLastValue"/> in der Datei <c>Name.dvv</c> neben dem Etikett. Ist der Ordner des Etiketts
/// nicht beschreibbar, liegt sie im Ordner <c>Plakette/dynamic-values</c> der lokalen Anwendungsdaten. Nur für gespeicherte
/// Etiketten; je Etikett, kein Ersatz für globale Variablen.
/// </summary>
/// <remarks>
/// Je Variable eine Zeile, Felder durch Tabulator getrennt: Name, Wert (nur ASCII, andere Zeichen als „?“), Stand der
/// Wiederholung, Datum und Uhrzeit des letzten Laufs (<c>yyyy-MM-dd</c>, <c>HH:mm:ss</c>, Ortszeit mit Versatz als
/// sechstes Feld), Wert vollständig (UTF-8). Tabulatoren und Zeilenumbrüche im Wert stehen als
/// <c>&lt;HT&gt;</c>/<c>&lt;CR&gt;</c>/<c>&lt;LF&gt;</c> (Sonderzeichen-Syntax). Beim Lesen gilt der vollständige
/// Wert, sonst der ASCII-Wert. Die Datei ist UTF-8 ohne BOM.
/// </remarks>
public static class DynamicValues
{
    /// <summary>Endung der Datei.</summary>
    public const string Extension = ".dvv";

    /// <summary>Die Datei neben dem Etikett.</summary>
    public static string PathNextTo(string labelPath) => Path.ChangeExtension(Path.GetFullPath(labelPath), Extension);

    /// <summary>Der Ausweichort für ein Etikett, dessen Ordner nicht beschreibbar ist.</summary>
    public static string FallbackPath(string labelPath)
    {
        var full = Path.GetFullPath(labelPath);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant())))[..12].ToLowerInvariant();
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return Path.Combine(root, "Plakette", "dynamic-values", Path.GetFileNameWithoutExtension(full) + "-" + hash + Extension);
    }

    /// <summary>Liest die gemerkten Werte des Etiketts (neben dem Etikett, sonst am Ausweichort); fehlt die Datei, leer.</summary>
    public static IReadOnlyDictionary<string, RememberedValue> Read(string labelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(labelPath);
        foreach (var path in new[] { PathNextTo(labelPath), FallbackPath(labelPath) })
        {
            try
            {
                if (File.Exists(path)) return Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Plakette: gemerkte Werte „{path}“ nicht lesbar: {ex.GetType().Name}");
            }
        }
        return new Dictionary<string, RememberedValue>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Schreibt die Werte (ersetzt vorhandene Zeilen derselben Namen, andere bleiben). Gelingt es neben dem Etikett nicht,
    /// am Ausweichort. Liefert den Pfad; null, wenn nirgends geschrieben werden konnte.
    /// </summary>
    /// <remarks>
    /// SEC-032: Lesen, Zusammenführen und Schreiben geschehen unter einer Sperrdatei (parallele Läufe verlieren keine
    /// Aktualisierung); geschrieben wird atomar über eine Temp-Datei, ein Absturz hinterlässt nie eine leere Datei.
    /// </remarks>
    public static string? Write(string labelPath, IReadOnlyDictionary<string, RememberedValue> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(labelPath);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0) return null;
        foreach (var path in new[] { PathNextTo(labelPath), FallbackPath(labelPath) })
        {
            try
            {
                using var gate = Settings.FileLock.Acquire(path, LockTimeout);
                var merged = new Dictionary<string, RememberedValue>(Read(labelPath), StringComparer.OrdinalIgnoreCase);
                foreach (var (name, value) in values) merged[name] = value;
                Settings.FileLock.Replace(path, new UTF8Encoding(false).GetBytes(Serialize(merged)));
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Plakette: gemerkte Werte „{path}“ nicht schreibbar: {ex.GetType().Name}");
            }
        }
        return null;
    }

    /// <summary>Wie lange auf die Sperre der Datei gewartet wird.</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Der Inhalt einer Datei (sortiert nach Namen, deterministisch).</summary>
    public static string Serialize(IReadOnlyDictionary<string, RememberedValue> values)
    {
        var sb = new StringBuilder();
        foreach (var (name, value) in values.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase))
        {
            string full = SpecialCharacters.Encode(value.Value);
            string ascii = new(full.Select(c => c <= '\u007F' ? c : '?').ToArray());
            string date = "", time = "", offset = "";
            if (value.ResetTime is { } t)
            {
                date = t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                time = t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                offset = t.ToString("zzz", CultureInfo.InvariantCulture);
            }
            sb.Append(name).Append('\t').Append(ascii).Append('\t').Append(value.Repeat.ToString(CultureInfo.InvariantCulture))
              .Append('\t').Append(date).Append('\t').Append(time).Append('\t').Append(offset).Append('\t').Append(full).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Liest den Inhalt einer Datei; kaputte Zeilen fallen weg.</summary>
    public static IReadOnlyDictionary<string, RememberedValue> Parse(string text)
    {
        var result = new Dictionary<string, RememberedValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            var fields = line.Split('\t');
            if (fields.Length < 2 || !Variable.IsValidName(fields[0])) continue;
            string value = SpecialCharacters.Decode(fields.Length >= 7 && fields[6].Length > 0 ? fields[6] : fields[1]);
            int repeat = fields.Length >= 3 && int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? Math.Max(0, r) : 0;
            DateTimeOffset? reset = null;
            if (fields.Length >= 5 && fields[3].Length > 0)
            {
                string stamp = fields[3] + "T" + (fields[4].Length > 0 ? fields[4] : "00:00:00") + (fields.Length >= 6 ? fields[5] : "");
                if (DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)) reset = parsed;
            }
            result[fields[0]] = new RememberedValue(value, repeat, reset);
        }
        return result;
    }
}
