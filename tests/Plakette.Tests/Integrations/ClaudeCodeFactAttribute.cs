// SPDX-License-Identifier: MIT
namespace Plakette.Tests.Integrations;

/// <summary>
/// Test, der Claude Code auf dem Rechner braucht (<c>claude plugin validate</c>, Spezifikation 0.3 §7 C12 Abnahme 4): Pflicht,
/// sobald Claude Code da ist; ohne Claude Code überspringt er sich. Gesucht wird <c>PLAKETTE_CLAUDE</c>, sonst
/// <c>claude</c> im Suchpfad.
/// </summary>
public sealed class ClaudeCodeFactAttribute : FactAttribute
{
    /// <summary>Überspringt den Test, wenn <c>claude</c> nicht gefunden wird.</summary>
    public ClaudeCodeFactAttribute()
    {
        if (ExecutablePath() is null) Skip = "Claude Code ist auf diesem Rechner nicht installiert (claude fehlt im Suchpfad).";
    }

    /// <summary>Das Programm <c>claude</c>: zuerst <c>PLAKETTE_CLAUDE</c>, dann der Suchpfad; null = nicht vorhanden.</summary>
    public static string? ExecutablePath()
    {
        if (Environment.GetEnvironmentVariable("PLAKETTE_CLAUDE") is { Length: > 0 } given && File.Exists(given)) return given;
        // Unter Windows zuerst die echte Exe, dann die Startskripte einer npm-Installation
        string[] names = OperatingSystem.IsWindows() ? ["claude.exe", "claude.cmd"] : ["claude"];
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                string candidate;
                try
                {
                    candidate = Path.Combine(folder.Trim().Trim('"'), name);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }
}
