// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Core.Settings;

namespace Plakette.Core.Rendering;

/// <summary>Eine Zuordnung von Familie und Schnitt zu einer Schrift des Systems (z. B. „Arial“ schmal → „Arial Narrow“).</summary>
public sealed class FontMapping
{
    /// <summary>Familie, wie sie im Etikett steht (ohne Groß-/Kleinschreibung).</summary>
    public string Family { get; set; } = "";

    /// <summary>Nur für fett (true) bzw. nicht fett (false); null = beide.</summary>
    public bool? Bold { get; set; }

    /// <summary>Nur für kursiv (true) bzw. aufrecht (false); null = beide.</summary>
    public bool? Italic { get; set; }

    /// <summary>Nur für diese Breite (<c>ultraCondensed</c> … <c>ultraExpanded</c>, wie im Import); null = alle.</summary>
    public string? Width { get; set; }

    /// <summary>Familie der Systemschrift, die stattdessen gilt.</summary>
    public string Target { get; set; } = "";

    /// <summary>Gewicht der Zielschrift (100 … 900, z. B. 600 statt 700); null = aus fett/nicht fett.</summary>
    public int? TargetWeight { get; set; }
}

/// <summary>Inhalt der Datei <c>schriftzuordnung.json</c>.</summary>
public sealed class FontMapFile
{
    /// <summary>Zuordnungen in Reihenfolge (die erste passende gilt).</summary>
    public List<FontMapping> Mappings { get; set; } = [];

    /// <summary>Ersatz für fehlende Schriften: Familie → Ersatzfamilie (ausgeliefert leer).</summary>
    public Dictionary<string, string> Substitutions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Schriftzuordnung und Ersatztabelle (Kapitel 14 OB-604 … OB-608, DF-620/621): Familie, Gewicht, Stil und Breite eines
/// Etiketts → Systemschrift; fehlt eine Schrift, gilt der Eintrag der Ersatztabelle, sonst Inter. Ausgeliefert ist beides
/// leer; der Anwender ergänzt es in <c>schriftzuordnung.json</c> im Ordner der Einstellungen (wird beim Start gelesen).
/// </summary>
public static class FontMap
{
    /// <summary>Dateiname im Ordner der Einstellungen.</summary>
    public const string FileName = "schriftzuordnung.json";

    private static readonly JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    private static FontMapFile? s_current;

    /// <summary>Die geltende Zuordnung (beim ersten Zugriff aus der Datei; Tests setzen eine eigene mit <see cref="Use"/>).</summary>
    public static FontMapFile Current => s_current ??= Load(Path.Combine(AppPaths.ConfigDirectory, FileName), out _);

    /// <summary>Setzt die geltende Zuordnung (null = beim nächsten Zugriff neu aus der Datei lesen) und leert den Schriftspeicher.</summary>
    public static void Use(FontMapFile? map)
    {
        s_current = map;
        EmbeddedFonts.ClearSystemCache();
    }

    /// <summary>Liest eine Zuordnungsdatei; fehlt sie, ist sie leer. Fehler: leere Zuordnung und <paramref name="problem"/> (Typ der Ausnahme).</summary>
    public static FontMapFile Load(string path, out string? problem)
    {
        problem = null;
        try
        {
            if (!File.Exists(path)) return new FontMapFile();
            var map = JsonSerializer.Deserialize<FontMapFile>(File.ReadAllText(path), s_options) ?? new FontMapFile();
            map.Mappings ??= [];
            map.Substitutions = new Dictionary<string, string>(map.Substitutions ?? [], StringComparer.OrdinalIgnoreCase);
            return map;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            problem = ex.GetType().Name;
            Trace.TraceWarning($"Plakette: Schriftzuordnung „{path}“ nicht lesbar: {ex.GetType().Name}");
            return new FontMapFile();
        }
    }

    /// <summary>Schreibt eine Zuordnungsdatei (eingerückt, UTF-8).</summary>
    public static void Save(string path, FontMapFile map)
    {
        ArgumentNullException.ThrowIfNull(map);
        AtomicFile.Write(path, new System.Text.UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(map, s_options) + "\n"), ownerOnly: false);
    }

    /// <summary>Die erste passende Zuordnung; null = keine.</summary>
    internal static FontMapping? Map(FontMapFile map, string family, bool bold, bool italic, string? width = null)
    {
        foreach (var mapping in map.Mappings)
        {
            if (mapping is null || string.IsNullOrWhiteSpace(mapping.Target)) continue;
            if (!string.Equals(mapping.Family?.Trim(), family, StringComparison.OrdinalIgnoreCase)) continue;
            if (mapping.Bold is { } b && b != bold) continue;
            if (mapping.Italic is { } i && i != italic) continue;
            if (mapping.Width is { } w && !string.Equals(w, width ?? "normal", StringComparison.OrdinalIgnoreCase)) continue;
            return mapping;
        }
        return null;
    }

    /// <summary>Ersatzfamilie aus der Tabelle; null = keine.</summary>
    internal static string? Substitute(FontMapFile map, string family) =>
        map.Substitutions.TryGetValue(family, out var target) && !string.IsNullOrWhiteSpace(target) ? target.Trim() : null;
}
