// SPDX-License-Identifier: MIT
namespace Plakette.Core.Settings;

/// <summary>Welcher Ordner der Optionen (Kapitel 14 UI-840 … UI-844, DF-612 … DF-614).</summary>
public enum FolderKind
{
    /// <summary>Etiketten.</summary>
    Labels,
    /// <summary>Bilder.</summary>
    Pictures,
    /// <summary>Datenbanken (CSV, Excel, SQLite …).</summary>
    Database,
    /// <summary>Formulare und Solutions.</summary>
    Forms,
}

/// <summary>
/// Die Ordner der Optionen als Startort von Dialogen und als Ausweich-Suchort (UI-844): Fehlt eine verknüpfte Datei an
/// ihrem gespeicherten Ort, sucht Plakette sie unter ihrem Namen im Ordner der Optionen und dann neben dem Etikett.
/// Bilder (B7), Datenbanken (B9) und Formulare (B16) lösen ihre Pfade hierüber auf.
/// </summary>
public static class FolderFallback
{
    /// <summary>
    /// Die Einstellungen des laufenden Programms für die Ausweich-Suche in Vorschau und Druck (Bilder B7, Datenbanken
    /// B9); null = keine Ausweich-Suche (Befehlszeile ohne Einstellungen, Tests). Setzt die App beim Start und bei jeder Änderung.
    /// </summary>
    public static PlaketteSettings? Active { get; set; }

    /// <summary>
    /// Ausweich-Pfad einer fehlenden Datei mit den <see cref="Active"/> Einstellungen: gleicher Name im Ordner der
    /// Optionen, dann im Ordner <paramref name="labelFolder"/>; null = keiner (oder keine Einstellungen).
    /// </summary>
    public static string? FindMissing(string path, FolderKind kind, string? labelFolder)
    {
        if (Active is not { } settings || string.IsNullOrWhiteSpace(path)) return null;
        string? labelPath = string.IsNullOrEmpty(labelFolder) ? null : Path.Combine(labelFolder, "label.plakette");
        return Find(path, settings, kind, labelPath);
    }

    /// <summary>Der eingestellte Ordner der Art ("" = keiner).</summary>
    public static string Folder(PlaketteSettings settings, FolderKind kind)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return kind switch
        {
            FolderKind.Pictures => settings.PicturesFolder,
            FolderKind.Database => settings.DatabaseFolder,
            FolderKind.Forms => settings.FormsFolder,
            _ => settings.LabelsFolder,
        };
    }

    /// <summary>
    /// Der Pfad einer verknüpften Datei, wie er gilt: <paramref name="path"/> selbst, wenn es die Datei gibt; sonst eine
    /// Datei gleichen Namens im Ordner der Optionen, sonst neben dem Etikett (<paramref name="labelPath"/>); null, wenn
    /// es keine gibt. Relative Pfade gelten zum Ordner des Etiketts. Wirft nie.
    /// </summary>
    public static string? Find(string? path, PlaketteSettings settings, FolderKind kind, string? labelPath = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var labelFolder = string.IsNullOrEmpty(labelPath) ? null : Path.GetDirectoryName(Path.GetFullPath(labelPath));
            var direct = Path.IsPathRooted(path) || labelFolder is null ? path : Path.Combine(labelFolder, path);
            if (File.Exists(direct)) return Path.GetFullPath(direct);
            var name = Path.GetFileName(path.Replace('\\', '/').TrimEnd('/'));
            if (name.Length == 0) return null;
            foreach (var folder in new[] { Folder(settings, kind), labelFolder ?? "" })
            {
                if (folder.Length == 0) continue;
                var candidate = Path.Combine(folder, name);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
