// SPDX-License-Identifier: MIT
using Plakette.Core.Model;

namespace Plakette.Core.Data.Databases;

/// <summary>
/// Pfade von Datenbankdateien: relativ zum Ordner des Etiketts speichern, beim Öffnen auflösen, bei „Speichern unter“ in
/// einen anderen Ordner umrechnen, Pfade auf anderen Rechnern erkennen.
/// </summary>
public static class DatabasePaths
{
    /// <summary>Endungen der Dateiarten (Kleinbuchstaben mit Punkt), für Öffnen-Dialoge und das Erkennen der Art.</summary>
    public static IReadOnlyDictionary<DatabaseKind, string[]> Extensions { get; } = new Dictionary<DatabaseKind, string[]>
    {
        [DatabaseKind.Csv] = [".csv", ".txt", ".tsv", ".tab", ".prn"],
        [DatabaseKind.Excel] = [".xlsx", ".xlsm", ".xls"],
        [DatabaseKind.Access] = [".accdb", ".mdb"],
        [DatabaseKind.Sqlite] = [".sqlite", ".sqlite3", ".db", ".db3"],
        [DatabaseKind.Dbase] = [".dbf"],
        [DatabaseKind.SqlServer] = [".mdf"],
    };

    /// <summary>Die Art zu einer Dateiendung; null = unbekannt.</summary>
    public static DatabaseKind? KindFor(string path)
    {
        var extension = Path.GetExtension(path ?? "").ToLowerInvariant();
        foreach (var (kind, extensions) in Extensions)
            if (extensions.Contains(extension)) return kind;
        return null;
    }

    /// <summary>Voller Pfad: absolut bleibt, relativ gilt ab <paramref name="labelFolder"/> (sonst ab dem Arbeitsordner).</summary>
    public static string Resolve(string path, string? labelFolder)
    {
        ArgumentNullException.ThrowIfNull(path);
        var trimmed = path.Trim();
        if (Path.IsPathFullyQualified(trimmed) || IsUnc(trimmed)) return trimmed;
        var folder = string.IsNullOrEmpty(labelFolder) ? Directory.GetCurrentDirectory() : labelFolder;
        // Wie Path.GetFullPath(Path.Combine(…)); unter Linux/macOS bleibt „\??\UNC\server\…“ bzw. ein Etikett auf
        // „\\server\freigabe“ ein anderer Rechner wie unter Windows, statt als Name im Ordner zu gelten (PathGuard.FullPath)
        return Security.PathGuard.FullPath(trimmed, folder);
    }

    /// <summary>
    /// Pfad zum Speichern: relativ zu <paramref name="labelFolder"/>, wenn die Datei auf demselben Laufwerk liegt
    /// (Ordnertrenner „/“, damit die Datei unter allen Systemen gilt), sonst absolut. Ohne Ordner bleibt der Pfad absolut.
    /// </summary>
    public static string MakeRelative(string fullPath, string? labelFolder)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        if (string.IsNullOrEmpty(labelFolder) || IsUnc(fullPath) != IsUnc(labelFolder)) return fullPath;
        if (!string.Equals(Path.GetPathRoot(Path.GetFullPath(fullPath)), Path.GetPathRoot(Path.GetFullPath(labelFolder)), StringComparison.OrdinalIgnoreCase))
            return fullPath;
        var relative = Path.GetRelativePath(labelFolder, fullPath);
        return Path.IsPathFullyQualified(relative) ? fullPath : relative.Replace('\\', '/');
    }

    /// <summary>
    /// Pfad zum Speichern einer gewählten Datei: relativ (mit „/“), wenn sie im Ordner des Etiketts oder darunter liegt,
    /// sonst absolut. So bleiben Etikett und Datenbank zusammen kopierbar, ohne lange „../“-Ketten.
    /// </summary>
    public static string ForSaving(string fullPath, string? labelFolder)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        if (string.IsNullOrEmpty(labelFolder) || !Path.IsPathFullyQualified(fullPath)) return fullPath;
        var relative = MakeRelative(fullPath, labelFolder);
        return relative == fullPath || relative.StartsWith("..", StringComparison.Ordinal) ? fullPath : relative;
    }

    /// <summary>
    /// Beim Speichern in <paramref name="newFolder"/>: relative Pfade auf den neuen Ordner umrechnen (<see cref="Rebase"/>)
    /// und absolute Pfade im Ordner des Etiketts oder darunter relativ machen (<see cref="ForSaving"/>).
    /// </summary>
    /// <returns>Zahl der geänderten Pfade.</returns>
    public static int PrepareSave(LabelDocument document, string? oldFolder, string newFolder)
    {
        ArgumentNullException.ThrowIfNull(document);
        int changed = Rebase(document, oldFolder, newFolder);
        foreach (var label in document.Labels ?? [])
        {
            foreach (var database in label?.Databases ?? [])
            {
                if (database?.Connection?.FilePath is not { Length: > 0 } path || !Path.IsPathFullyQualified(path) || IsUnc(path)) continue;
                var saved = ForSaving(path, newFolder);
                if (saved == path) continue;
                database.Connection.FilePath = saved;
                changed++;
            }
        }
        return changed;
    }

    /// <summary>
    /// „Speichern unter“ in einen anderen Ordner: relative Dateipfade aller Datenbanken so umrechnen, dass sie weiter auf
    /// dieselbe Datei zeigen (liegt sie nun auf einem anderen Laufwerk, wird der Pfad absolut). Absolute Pfade bleiben.
    /// </summary>
    /// <returns>Zahl der geänderten Pfade.</returns>
    public static int Rebase(LabelDocument document, string? oldFolder, string newFolder)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(newFolder);
        if (string.IsNullOrEmpty(oldFolder)) return 0;
        if (string.Equals(Path.GetFullPath(oldFolder).TrimEnd('\\', '/'), Path.GetFullPath(newFolder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return 0;
        int changed = 0;
        foreach (var label in document.Labels ?? [])
        {
            foreach (var database in label?.Databases ?? [])
            {
                if (database?.Connection?.FilePath is not { Length: > 0 } path) continue;
                if (Path.IsPathFullyQualified(path) || IsUnc(path)) continue;
                var full = Resolve(path, oldFolder);
                var rebased = MakeRelative(full, newFolder);
                if (rebased == path) continue;
                database.Connection.FilePath = rebased;
                changed++;
            }
        }
        return changed;
    }

    /// <summary>
    /// Liegt der Pfad auf einem anderen Rechner? Entscheidet der zentrale Wächter <see cref="Security.PathGuard"/> (UNC,
    /// „\\.\UNC\…“, „\\?\GLOBALROOT\Device\Mup\…“, „file://server/…“, Netzlaufwerke, Verknüpfungen dorthin). Relative
    /// Pfade gelten hier als lokal; sie werden erst mit dem Ordner des Etiketts aufgelöst und dann erneut geprüft.
    /// </summary>
    public static bool IsRemote(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim();
        // Unter Linux/macOS ist „\??\UNC\server\…“ nicht absolut, meint aber wie unter Windows einen anderen Rechner
        if (!p.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && !Path.IsPathRooted(p) && !IsUnc(p) && !Security.PathGuard.StaysAsWritten(p))
            return false;
        return Security.PathGuard.IsRemote(p);
    }

    /// <summary>Beginnt mit zwei Ordnertrennern (UNC; unter Linux/macOS nur „\\“ bzw. „//server“ ohne Bedeutung, gilt trotzdem).</summary>
    private static bool IsUnc(string path) =>
        path.Length > 2 && (path[0] is '\\' or '/') && path[1] == path[0] && path[2] is not ('\\' or '/');
}
