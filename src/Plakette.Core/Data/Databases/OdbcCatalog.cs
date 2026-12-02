// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Microsoft.Win32;

namespace Plakette.Core.Data.Databases;

/// <summary>Eine eingerichtete ODBC-Datenquelle (DSN) mit ihrem Treiber.</summary>
/// <param name="Name">Name des DSN.</param>
/// <param name="Driver">Name des Treibers (Anzeige); leer = unbekannt.</param>
/// <param name="System">Für alle Benutzer eingerichtet (System-DSN), sonst für den Benutzer.</param>
public sealed record OdbcSource(string Name, string Driver, bool System);

/// <summary>
/// Die eingerichteten ODBC-Datenquellen und Treiber: unter Windows aus der Registrierung (Benutzer- und System-DSN, 64 Bit),
/// unter Linux und macOS aus <c>odbc.ini</c>/<c>odbcinst.ini</c> von unixODBC bzw. iODBC (Benutzer- und Systemdatei).
/// </summary>
public static class OdbcCatalog
{
    /// <summary>Die Datenquellen, sortiert nach Name; Benutzer-DSN vor System-DSN gleichen Namens.</summary>
    public static IReadOnlyList<OdbcSource> Sources()
    {
        var result = new List<OdbcSource>();
        try
        {
            if (OperatingSystem.IsWindows())
            {
                result.AddRange(FromRegistry(Registry.CurrentUser, system: false));
                result.AddRange(FromRegistry(Registry.LocalMachine, system: true));
            }
            else
            {
                foreach (var (path, system) in IniFiles("odbc.ini"))
                    result.AddRange(ParseIni(SafeRead(path)).Where(s => !s.Key.Equals("ODBC Data Sources", StringComparison.OrdinalIgnoreCase) && !s.Key.Equals("ODBC", StringComparison.OrdinalIgnoreCase))
                        .Select(s => new OdbcSource(s.Key, s.Value.GetValueOrDefault("Driver") ?? s.Value.GetValueOrDefault("Description") ?? "", system)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trace.TraceWarning($"Plakette: ODBC-Datenquellen nicht lesbar: {ex.Message}");
        }
        return result.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Die installierten ODBC-Treiber.</summary>
    public static IReadOnlyList<string> Drivers()
    {
        var result = new List<string>();
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ODBC\ODBCINST.INI\ODBC Drivers");
                if (key is not null) result.AddRange(key.GetValueNames());
            }
            else
            {
                foreach (var (path, _) in IniFiles("odbcinst.ini"))
                    result.AddRange(ParseIni(SafeRead(path)).Keys.Where(k => !k.Equals("ODBC", StringComparison.OrdinalIgnoreCase) && !k.Equals("ODBC Drivers", StringComparison.OrdinalIgnoreCase)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trace.TraceWarning($"Plakette: ODBC-Treiber nicht lesbar: {ex.Message}");
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ist der Treiber für Access installiert (nur Windows)?</summary>
    public static bool HasAccessDriver() => OperatingSystem.IsWindows() && Drivers().Contains(DatabaseConnector.AccessDriver, StringComparer.OrdinalIgnoreCase);

    /// <summary>Die Dateien, in denen unixODBC/iODBC die Datenquellen bzw. Treiber hält (vorhanden oder nicht).</summary>
    public static IReadOnlyList<(string Path, bool System)> IniFiles(string name)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var files = new List<(string, bool)>();
        if (Environment.GetEnvironmentVariable(name == "odbc.ini" ? "ODBCINI" : "ODBCSYSINI") is { Length: > 0 } fromEnv)
            files.Add((name == "odbc.ini" ? fromEnv : Path.Combine(fromEnv, name), false));
        if (name == "odbc.ini" && home.Length > 0) files.Add((Path.Combine(home, ".odbc.ini"), false));
        if (OperatingSystem.IsMacOS())
        {
            if (home.Length > 0) files.Add((Path.Combine(home, "Library", "ODBC", name), false));
            files.Add((Path.Combine("/Library/ODBC", name), true));
        }
        files.Add((Path.Combine("/etc", name), true));
        files.Add((Path.Combine("/usr/local/etc", name), true));
        return files;
    }

    private static string SafeRead(string path) => File.Exists(path) ? File.ReadAllText(path) : "";

    /// <summary>Liest eine INI-Datei: Abschnitt → (Schlüssel → Wert), ohne Groß-/Kleinschreibung.</summary>
    internal static Dictionary<string, Dictionary<string, string>> ParseIni(string text)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var raw in TextFileReader.Lines(text))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line.EndsWith(']'))
            {
                var name = line[1..^1].Trim();
                if (!sections.TryGetValue(name, out current)) sections[name] = current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            int eq = line.IndexOf('=', StringComparison.Ordinal);
            if (current is null || eq <= 0) continue;
            current[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return sections;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static IEnumerable<OdbcSource> FromRegistry(RegistryKey root, bool system)
    {
        using var key = root.OpenSubKey(@"SOFTWARE\ODBC\ODBC.INI\ODBC Data Sources");
        if (key is null) yield break;
        foreach (var name in key.GetValueNames())
            yield return new OdbcSource(name, key.GetValue(name) as string ?? "", system);
    }
}
