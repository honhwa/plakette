// SPDX-License-Identifier: MIT
namespace Plakette.Core.Settings;

/// <summary>
/// Wo Plakette pro Benutzer speichert. Windows: %LocalAppData%\Plakette für alles. Linux: Einstellungen unter
/// $XDG_CONFIG_HOME/plakette (~/.config/plakette), Daten unter $XDG_DATA_HOME/plakette (~/.local/share/plakette). macOS:
/// ~/Library/Application Support/Plakette.
/// </summary>
public static class AppPaths
{
    /// <summary>Verzeichnis der Einstellungen.</summary>
    public static string ConfigDirectory => Resolve(config: true, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), Environment.GetEnvironmentVariable);

    /// <summary>Verzeichnis für Daten (Vorlagen, Protokolle).</summary>
    public static string DataDirectory => Resolve(config: false, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), Environment.GetEnvironmentVariable);

    /// <summary>
    /// Verzeichnis für Zwischenspeicher, die jederzeit gelöscht werden dürfen (Vorschaubilder der Seite Start, B18):
    /// Windows %LocalAppData%\Plakette\Cache, Linux $XDG_CACHE_HOME/plakette (~/.cache/plakette), macOS ~/Library/Caches/Plakette.
    /// </summary>
    public static string CacheDirectory => ResolveCache(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), Environment.GetEnvironmentVariable);

    internal static string ResolveCache(bool windows, bool macOS, Func<string, string?> env)
    {
        if (windows) return Path.Combine(Resolve(config: true, windows, macOS, env), "Cache");
        string home = env("HOME") is { Length: > 0 } h ? h
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        if (macOS) return Path.Combine(home, "Library", "Caches", "Plakette");
        string? xdg = env("XDG_CACHE_HOME");
        return Path.Combine(!string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg) ? xdg : Path.Combine(home, ".cache"), "plakette");
    }

    internal static string Resolve(bool config, bool windows, bool macOS, Func<string, string?> env)
    {
        if (windows)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Plakette");
        string home = env("HOME") is { Length: > 0 } h ? h
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        if (macOS) return Path.Combine(home, "Library", "Application Support", "Plakette");
        // XDG: nur absolute Angaben gelten, sonst der Standard
        string? xdg = env(config ? "XDG_CONFIG_HOME" : "XDG_DATA_HOME");
        string baseDir = !string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg) ? xdg
            : config ? Path.Combine(home, ".config") : Path.Combine(home, ".local", "share");
        return Path.Combine(baseDir, "plakette");
    }
}
