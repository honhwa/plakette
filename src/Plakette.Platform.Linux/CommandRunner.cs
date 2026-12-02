// SPDX-License-Identifier: MIT
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Plakette.Platform.Linux;

/// <summary>
/// Startet Befehle des Systems (z. B. <c>lp</c>, <c>lpstat</c>) – als Schnittstelle, damit die Auswertung ohne das echte
/// Programm testbar ist.
/// </summary>
public interface ICommandRunner
{
    /// <summary>Voller Pfad eines ausführbaren Programms (Suche im PATH und in den Standardordnern), null wenn es fehlt.</summary>
    string? FindExecutable(string name);

    /// <summary>
    /// Startet <paramref name="fileName"/> mit genau diesen Argumenten (ohne Shell), schreibt <paramref name="standardInput"/>
    /// auf stdin und wartet höchstens <paramref name="timeout"/>. Eine Zeitüberschreitung beendet den Prozess und liefert
    /// <see cref="CommandResult.TimedOut"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="ct"/> wurde abgebrochen (der Prozess wird beendet); <see cref="OperationCanceledException.CancellationToken"/>
    /// ist <paramref name="ct"/>.
    /// </exception>
    /// <exception cref="Win32Exception">Das Programm ließ sich nicht starten.</exception>
    Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, byte[]? standardInput, TimeSpan timeout, CancellationToken ct);
}

/// <summary>Ergebnis eines Befehls.</summary>
/// <param name="ExitCode">Exitcode (bei Zeitüberschreitung -1).</param>
/// <param name="StandardOutput">Ausgabe auf stdout.</param>
/// <param name="StandardError">Ausgabe auf stderr.</param>
/// <param name="TimedOut">Der Befehl wurde wegen Zeitüberschreitung beendet.</param>
public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut = false);

/// <summary>
/// <see cref="ICommandRunner"/> mit <see cref="Process"/>: Argumente nur über <see cref="ProcessStartInfo.ArgumentList"/>,
/// nie über eine Shell. Die Sprache der Befehle wird auf „C“ gestellt (<see cref="LocaleVariables"/>), weil ihre Ausgaben
/// ausgewertet werden.
/// </summary>
/// <remarks>
/// Eine Garantie für englische Ausgaben ist das nicht: CUPS wählt seine Sprache selbst (unter macOS z. B. aus den
/// Systemeinstellungen, wenn die Umgebung nicht eindeutig ist). Die Auswertung in <see cref="CupsOutput"/> kommt deshalb
/// ohne den genauen Wortlaut aus, wo es geht.
/// </remarks>
public sealed class ProcessCommandRunner : ICommandRunner
{
    /// <summary>Ordner, die zusätzlich zum PATH durchsucht werden (Apps unter macOS starten mit einem knappen PATH).</summary>
    private static readonly string[] StandardFolders = ["/usr/bin", "/bin", "/usr/sbin", "/sbin", "/usr/local/bin", "/opt/homebrew/bin"];

    /// <summary>
    /// Umgebungsvariablen für die Sprache „C“: <c>LC_ALL</c>, <c>LC_MESSAGES</c> und <c>LANG</c>. <c>SOFTWARE</c> (beliebiger
    /// Wert) bringt CUPS unter macOS dazu, <c>LANG</c> zu beachten statt der Sprache aus den Systemeinstellungen.
    /// <c>LANGUAGE</c> wird entfernt.
    /// </summary>
    public static IReadOnlyDictionary<string, string> LocaleVariables { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["LC_ALL"] = "C",
        ["LC_MESSAGES"] = "C",
        ["LANG"] = "C",
        ["SOFTWARE"] = "Plakette",
    };

    /// <summary>Wie lange nach dem Beenden eines Prozesses noch auf seine Ausgaben gewartet wird.</summary>
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// SEC-027: Suchreihenfolge – erst die Ordner des Systems (<c>/usr/bin</c>, <c>/bin</c>, <c>/usr/sbin</c>, <c>/sbin</c>),
    /// dann die absoluten Einträge aus PATH (relative wie „.“ oder „bin“ fallen weg), zuletzt die übrigen Standardordner.
    /// </summary>
    internal static IReadOnlyList<string> SearchFolders(string? path)
    {
        var system = OperatingSystem.IsWindows() ? Array.Empty<string>() : StandardFolders[..4];
        var rest = OperatingSystem.IsWindows() ? Array.Empty<string>() : StandardFolders[4..];
        var fromPath = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified);
        return system.Concat(fromPath).Concat(rest).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <inheritdoc/>
    public string? FindExecutable(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\']) >= 0) return null;
        foreach (var folder in SearchFolders(Environment.GetEnvironmentVariable("PATH")))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(folder, name);
                if (IsExecutable(candidate)) return candidate;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Ungültiger oder unlesbarer Eintrag im PATH: überspringen
            }
        }
        return null;
    }

    /// <inheritdoc/>
    public async Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, byte[]? standardInput, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        ct.ThrowIfCancellationRequested();

        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        // Feste Sprache: die Ausgaben von lpstat werden ausgewertet (LANGUAGE ginge unter GNU vor LC_MESSAGES)
        foreach (var (name, value) in LocaleVariables) info.Environment[name] = value;
        info.Environment.Remove("LANGUAGE");

        using var process = new Process { StartInfo = info };
        process.Start();
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutSource.CancelAfter(timeout);
        try
        {
            var stdin = process.StandardInput.BaseStream;
            try
            {
                if (standardInput is { Length: > 0 }) await stdin.WriteAsync(standardInput, timeoutSource.Token).ConfigureAwait(false);
                stdin.Close();
            }
            catch (IOException)
            {
                // Der Prozess hat stdin vorzeitig geschlossen (z. B. Fehler beim Start) – sein Exitcode sagt mehr
            }
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            Kill(process);
            // Mit dem Token des Aufrufers (nicht dem verknüpften), damit er den eigenen Abbruch erkennt
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ex.Message, ex, ct);
            return new CommandResult(-1, await Drain(output).ConfigureAwait(false), await Drain(error).ConfigureAwait(false), TimedOut: true);
        }

        return new CommandResult(process.ExitCode, await Drain(output).ConfigureAwait(false), await Drain(error).ConfigureAwait(false));
    }

    /// <summary>Ausgabe eines Stroms, höchstens <see cref="DrainTimeout"/> lang abgewartet (ein Kindprozess kann ihn offen halten).</summary>
    private static async Task<string> Drain(Task<string> reading)
    {
        try
        {
            return await reading.WaitAsync(DrainTimeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException)
        {
            return "";
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            Trace.TraceWarning($"Plakette: Prozess ließ sich nicht beenden: {ex.GetType().Name} {ex.Message}");
        }
    }

    private static bool IsExecutable(string path)
    {
        if (!File.Exists(path)) return false;
        if (OperatingSystem.IsWindows()) return true;
        const UnixFileMode anyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(path) & anyExecute) != 0;
    }
}
