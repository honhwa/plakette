// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;

namespace Plakette.Core.Library;

/// <summary>Welche Art von Verknüpfung das System versteht.</summary>
public enum ShortcutKind
{
    /// <summary>Windows: Verknüpfung (<c>.lnk</c>).</summary>
    WindowsLink,
    /// <summary>Linux: Starter nach freedesktop.org (<c>.desktop</c>).</summary>
    DesktopEntry,
    /// <summary>macOS: ausführbares Skript (<c>.command</c>), das der Finder per Doppelklick startet.</summary>
    MacCommand,
}

/// <summary>
/// „Verknüpfung zum Drucken erstellen“ (Kapitel 14 UI-108, UI-133): eine Verknüpfung, die Plakette mit dem Etikett direkt
/// auf der Seite <i>Drucken</i> öffnet (<c>Plakette "etikett.plakette" --page print</c>). Hier stehen Name, Argumente und
/// Inhalt der Dateien für Linux und macOS; die Windows-Verknüpfung schreibt die Oberfläche über die Shell.
/// </summary>
public static class PrintShortcut
{
    /// <summary>Startangabe für die Seite Drucken.</summary>
    public const string PageArgument = "--page";

    /// <summary>Kürzel der Seite Drucken.</summary>
    public const string PrintPage = "print";

    /// <summary>Die Art für dieses System.</summary>
    public static ShortcutKind ForThisSystem => OperatingSystem.IsWindows() ? ShortcutKind.WindowsLink
        : OperatingSystem.IsMacOS() ? ShortcutKind.MacCommand : ShortcutKind.DesktopEntry;

    /// <summary>Dateiendung je Art.</summary>
    public static string Extension(ShortcutKind kind) => kind switch
    {
        ShortcutKind.WindowsLink => ".lnk",
        ShortcutKind.MacCommand => ".command",
        _ => ".desktop",
    };

    /// <summary>Name der Verknüpfung, z. B. „Versand drucken“ (in der Sprache der Oberfläche).</summary>
    public static string DisplayName(string labelPath) =>
        string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Shortcut_Name, Path.GetFileNameWithoutExtension(labelPath));

    /// <summary>Dateiname ohne Zeichen, die das Dateisystem nicht erlaubt.</summary>
    public static string FileName(string labelPath, ShortcutKind kind)
    {
        var name = DisplayName(labelPath);
        foreach (var c in Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*'])) name = name.Replace(c, '_');
        return name + Extension(kind);
    }

    /// <summary>Argumente für Windows (eine Zeile, Pfad in Anführungszeichen).</summary>
    public static string WindowsArguments(string labelPath) => "\"" + labelPath.Replace("\"", "", StringComparison.Ordinal) + "\" " + PageArgument + " " + PrintPage;

    /// <summary>Inhalt eines Starters für Linux (freedesktop.org Desktop Entry, Exec mit maskierten Argumenten).</summary>
    public static string DesktopEntryContent(string executable, string labelPath)
    {
        var text = new StringBuilder();
        text.Append("[Desktop Entry]\n");
        text.Append("Type=Application\n");
        text.Append("Version=1.0\n");
        text.Append("Name=").Append(EscapeValue(DisplayName(labelPath))).Append('\n');
        text.Append("Comment=").Append(EscapeValue(string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Shortcut_Comment, Path.GetFileName(labelPath)))).Append('\n');
        text.Append("Exec=").Append(ExecQuote(executable)).Append(' ').Append(ExecQuote(labelPath)).Append(' ').Append(PageArgument).Append(' ').Append(PrintPage).Append('\n');
        text.Append("Icon=plakette\n");
        text.Append("Terminal=false\n");
        text.Append("Categories=Office;\n");
        return text.ToString();
    }

    /// <summary>Inhalt eines Skripts für macOS (sh, Pfade in einfachen Anführungszeichen).</summary>
    public static string MacCommandContent(string executable, string labelPath) =>
        "#!/bin/sh\n" + "exec " + ShellQuote(executable) + " " + ShellQuote(labelPath) + " " + PageArgument + " " + PrintPage + " >/dev/null 2>&1 &\n";

    /// <summary>Ein Argument der Exec-Zeile: in Anführungszeichen, „"“, „`“, „$“ und „\“ mit „\“, „%“ verdoppelt.</summary>
    internal static string ExecQuote(string value)
    {
        var text = new StringBuilder("\"");
        foreach (var c in value)
        {
            if (c is '"' or '`' or '$' or '\\') text.Append('\\');
            if (c == '%') text.Append('%');
            text.Append(c);
        }
        return text.Append('"').ToString();
    }

    /// <summary>Ein Wert einer Desktop-Datei: ohne Zeilenumbruch, „\“ verdoppelt.</summary>
    private static string EscapeValue(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal);

    /// <summary>Ein Argument für sh: in einfachen Anführungszeichen, ein „'“ als <c>'\''</c>.</summary>
    internal static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
