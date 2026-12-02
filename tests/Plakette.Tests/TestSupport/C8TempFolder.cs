// SPDX-License-Identifier: MIT
namespace Plakette.Tests.TestSupport;

/// <summary>
/// Eigener, leerer Ordner je Test des Automationskerns (C8) wie <see cref="TempFolder"/>, aber mit langen Namen: %TEMP% nennt
/// unter Windows mitunter kurze Namen (8.3, z. B. „RUNNER~1“), die der Bereich der KI ablehnt.
/// </summary>
internal sealed class C8TempFolder : IDisposable
{
    private readonly TempFolder _inner = new();

    /// <summary>Legt den Ordner an.</summary>
    public C8TempFolder() => Path = LongNames(_inner.Path);

    /// <summary>Voller Pfad des Ordners, ohne kurze Namen.</summary>
    public string Path { get; }

    /// <summary>Pfad einer Datei oder eines Ordners darin.</summary>
    public string File(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>Löscht den Ordner samt Inhalt.</summary>
    public void Dispose() => _inner.Dispose();

    // Je Teil mit „~“ den einzigen Ordner nehmen, dessen langer Name mit dem Anfang des kurzen beginnt
    private static string LongNames(string folder)
    {
        if (!OperatingSystem.IsWindows() || !folder.Contains('~', StringComparison.Ordinal)) return folder;
        var root = System.IO.Path.GetPathRoot(folder) ?? "";
        var current = root;
        foreach (var part in folder[root.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part;
            if (part.IndexOf('~', StringComparison.Ordinal) is var tilde and > 0)
            {
                try
                {
                    var matches = new DirectoryInfo(current).GetDirectories(part[..tilde] + "*");
                    if (matches.Length == 1) name = matches[0].Name;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Dann bleibt der kurze Name
                }
            }
            current = System.IO.Path.Combine(current, name);
        }
        return current;
    }
}
