// SPDX-License-Identifier: MIT
using System.Diagnostics;

namespace Plakette.Core.Settings;

/// <summary>
/// Sperre über eine eigene Sperrdatei neben einer Datei (SEC-032): Wer eine Datei liest, ändert und atomar ersetzt
/// (<see cref="AtomicFile"/>), hält solange die Sperrdatei exklusiv offen – auch andere Prozesse und Rechner (Freigabe)
/// warten. Unter Windows wird die Sperrdatei danach entfernt; unter Linux und macOS bleibt sie liegen (sonst könnten zwei
/// Prozesse verschiedene Sperrdateien gleichen Namens halten).
/// </summary>
internal sealed class FileLock : IDisposable
{
    // Wie lange „Zugriff verweigert“ als gerade gelöschte Sperrdatei gilt
    private static readonly TimeSpan DeletePending = TimeSpan.FromSeconds(2);

    private readonly FileStream _stream;
    private readonly string _path;

    private FileLock(FileStream stream, string path)
    {
        _stream = stream;
        _path = path;
    }

    /// <summary>Die Sperrdatei zu <paramref name="file"/>.</summary>
    public static string PathFor(string file) => Path.GetFullPath(file) + ".lock";

    /// <summary>Wartet bis <paramref name="timeout"/> auf die Sperre.</summary>
    /// <exception cref="IOException">Sperre nicht bekommen (Zeit abgelaufen) oder Ordner nicht beschreibbar.</exception>
    /// <exception cref="UnauthorizedAccessException">Keine Rechte im Ordner.</exception>
    public static FileLock Acquire(string file, TimeSpan timeout)
    {
        var path = PathFor(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None), path);
            }
            catch (IOException) when (stopwatch.Elapsed < timeout)
            {
                Thread.Sleep(25);
            }
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows() && stopwatch.Elapsed < timeout && stopwatch.Elapsed < DeletePending)
            {
                // Windows: die Sperrdatei wird gerade vom Vorgänger gelöscht („delete pending“); fehlen wirklich die Rechte, kommt
                // die Ausnahme nach kurzer Zeit doch
                Thread.Sleep(25);
            }
        }
    }

    /// <summary>
    /// Schreibt unter der Sperre atomar (<see cref="AtomicFile"/>) und wiederholt bis zu zwei Sekunden, wenn ein anderes
    /// Programm (Virenscanner, Sicherung) die Zieldatei kurz offen hält.
    /// </summary>
    public static void Replace(string path, byte[] content)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                AtomicFile.Write(path, content, ownerOnly: false);
                return;
            }
            catch (Exception ex) when ((ex is UnauthorizedAccessException || (ex is IOException io && FileProblems.IsSharingViolation(io)))
                                       && stopwatch.Elapsed < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>Gibt die Sperre frei.</summary>
    public void Dispose()
    {
        _stream.Dispose();
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            File.Delete(_path);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            // Hält sie schon der Nächste, bleibt sie – er löscht sie
        }
    }
}
