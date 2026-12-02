// SPDX-License-Identifier: MIT
namespace Plakette.Core.Settings;

/// <summary>Hilfslinien einer Etikettdatei (Designer, R1-Rest zu B3): Lagen in mm, getrennt nach Richtung.</summary>
public sealed record FileGuides
{
    /// <summary>Voller Pfad der Etikettdatei.</summary>
    public string File { get; init; } = "";

    /// <summary>Waagerechte Hilfslinien: Abstand von oben in mm.</summary>
    public IReadOnlyList<double> Horizontal { get; init; } = [];

    /// <summary>Senkrechte Hilfslinien: Abstand von links in mm.</summary>
    public IReadOnlyList<double> Vertical { get; init; } = [];
}

/// <summary>
/// Was sich der Designer über das Etikett hinaus merkt (R1-Rest): Hilfslinien je Datei und verständliche Namen der
/// geheimen Werte (z. B. Server, Datenbank und Benutzer eines Datenbankpassworts statt des Schlüssels mit Prüfwert).
/// </summary>
public static class ViewMemory
{
    /// <summary>So viele Dateien merken sich ihre Hilfslinien (die zuletzt geänderten).</summary>
    public const int MaxGuideFiles = 20;

    /// <summary>Höchstzahl der Hilfslinien je Richtung und Datei.</summary>
    public const int MaxGuidesPerDirection = 100;

    /// <summary>Größte Lage einer Hilfslinie in mm (größer als jedes Etikett).</summary>
    public const double MaxGuideMm = 2000;

    /// <summary>Höchstzahl der gemerkten Namen geheimer Werte.</summary>
    public const int MaxSecretNames = 500;

    /// <summary>Die Hilfslinien einer Datei; null, wenn keine gemerkt sind.</summary>
    public static FileGuides? GuidesFor(PlaketteSettings settings, string? file)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(file)) return null;
        return settings.Guides.FirstOrDefault(g => SamePath(g.File, file));
    }

    /// <summary>Merkt die Hilfslinien einer Datei (vorne in der Liste); keine Linien = Eintrag entfernen.</summary>
    public static PlaketteSettings WithGuides(PlaketteSettings settings, string file, IEnumerable<double> horizontal, IEnumerable<double> vertical)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        var entry = new FileGuides { File = file, Horizontal = [.. horizontal], Vertical = [.. vertical] };
        var rest = settings.Guides.Where(g => !SamePath(g.File, file));
        var list = entry.Horizontal.Count + entry.Vertical.Count == 0 ? rest.ToList() : [entry, .. rest];
        return settings with { Guides = NormalizeGuides(list) };
    }

    /// <summary>Bereinigt die gemerkten Hilfslinien: Pfade ohne Doppelte, Lagen endlich und im Bereich, gerundet.</summary>
    public static IReadOnlyList<FileGuides> NormalizeGuides(IReadOnlyList<FileGuides>? guides)
    {
        var result = new List<FileGuides>();
        foreach (var g in guides ?? [])
        {
            if (g is null || string.IsNullOrWhiteSpace(g.File) || result.Any(r => SamePath(r.File, g.File))) continue;
            var h = Clean(g.Horizontal);
            var v = Clean(g.Vertical);
            if (h.Count + v.Count == 0) continue;
            result.Add(new FileGuides { File = g.File.Trim(), Horizontal = h, Vertical = v });
            if (result.Count == MaxGuideFiles) break;
        }
        return result;

        static List<double> Clean(IReadOnlyList<double>? values) => (values ?? [])
            .Where(v => double.IsFinite(v) && v >= 0 && v <= MaxGuideMm).Select(v => Math.Round(v, 3)).Distinct().Take(MaxGuidesPerDirection).ToList();
    }

    /// <summary>Schlüssel eines geheimen Werts in <see cref="PlaketteSettings.SecretNames"/>.</summary>
    public static string SecretKey(string module, string key) => module + "/" + key;

    /// <summary>Der gemerkte Name eines geheimen Werts; null = keiner.</summary>
    public static string? SecretName(PlaketteSettings settings, string module, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.SecretNames.TryGetValue(SecretKey(module, key), out var name) ? name : null;
    }

    /// <summary>Merkt den Namen eines geheimen Werts (ohne das Geheimnis selbst).</summary>
    public static PlaketteSettings WithSecretName(PlaketteSettings settings, string module, string key, string name)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var names = new Dictionary<string, string>(settings.SecretNames, StringComparer.Ordinal) { [SecretKey(module, key)] = name };
        return settings with { SecretNames = NormalizeSecretNames(names) };
    }

    /// <summary>Bereinigt die Namen: Schlüssel und Namen nicht leer, Namen höchstens 200 Zeichen, höchstens <see cref="MaxSecretNames"/>.</summary>
    public static IReadOnlyDictionary<string, string> NormalizeSecretNames(IReadOnlyDictionary<string, string>? names)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in names ?? new Dictionary<string, string>())
        {
            var k = key?.Trim() ?? "";
            var v = value?.Trim() ?? "";
            if (k.Length == 0 || v.Length == 0 || k.Length > 300) continue;
            result[k] = v.Length > 200 ? v[..200] : v;
            if (result.Count == MaxSecretNames) break;
        }
        return result;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
