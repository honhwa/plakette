// SPDX-License-Identifier: MIT
using Plakette.Core.Resources;

namespace Plakette.Cli;

/// <summary>
/// Strg+C in der Befehlszeile: das erste Drücken bricht den laufenden Befehl über den Token ab (er endet sauber mit
/// Exitcode 3), jedes weitere beendet den Prozess sofort mit Exitcode 3 – für den Fall, dass der Befehl nicht reagiert
/// (z. B. hängt das System beim Öffnen einer Warteschlange).
/// </summary>
/// <remarks>
/// Beendet wird nicht im Signal-Handler selbst, sondern auf einem eigenen Hintergrund-Thread
/// (<see cref="ExitOnOwnThread"/>): so kehrt der Handler sofort zurück, und das Beenden kann nicht auf das Ende des
/// Handlers warten, gleich wie das System Strg+C zustellt.
/// </remarks>
internal sealed class CancelKeyHandler(CancellationTokenSource cts, Func<TextWriter> error, Action<int> exit)
{
    private int _presses;

    /// <summary>Wie oft Strg+C bisher gedrückt wurde.</summary>
    public int Presses => Volatile.Read(ref _presses);

    /// <summary>Für <see cref="Console.CancelKeyPress"/>: der Prozess wird nie vom System hart beendet.</summary>
    public void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        Press();
    }

    /// <summary>Ein Strg+C: beim ersten Mal den Befehl abbrechen, danach „Abgebrochen.“ und Exitcode 3.</summary>
    public void Press()
    {
        if (Interlocked.Increment(ref _presses) == 1)
        {
            // Beim ersten Mal nicht hart beenden: der Befehl bricht ab, eine halb geschriebene Datei entsteht nicht
            cts.Cancel();
            return;
        }
        try
        {
            error().WriteLine(CliStrings.Cli_Cancelled);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // stderr ist weg – beendet wird trotzdem
        }
        exit(CommandLine.ExitError);
    }

    /// <summary>Beendet den Prozess mit <paramref name="code"/> von einem eigenen Hintergrund-Thread aus.</summary>
    public static void ExitOnOwnThread(int code) =>
        new Thread(() => Environment.Exit(code)) { IsBackground = true, Name = "Plakette Strg+C" }.Start();
}
