// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using Plakette.Core.Security;

namespace Plakette.Core.Automation;

/// <summary>Eine verknüpfte Datei, die im Bereich der KI nicht gelesen wird.</summary>
/// <param name="Label">Stelle des Etiketts in der Datei (0 = erstes).</param>
/// <param name="Name">Name der Funktion bzw. Datenbank.</param>
/// <param name="Message">Übersetzte Meldung mit Name und Grund (ohne Inhalt der Datei).</param>
public sealed record LinkedFileDenial(int Label, string Name, string Message);

/// <summary>Ergebnis von <see cref="AutomationLinkedFiles.Guard"/>.</summary>
/// <param name="Document">Das Dokument zum Zeichnen bzw. Auflösen; dasselbe Objekt, wenn nichts zu ersetzen war, sonst eine Kopie.</param>
/// <param name="Withheld">Funktionen „Mit Datei verknüpfen“, deren Text ohne <c>ai.readData</c> nicht gelesen wurde (Platzhalter).</param>
/// <param name="Denied">Funktionen, deren Datei die Prüfung nicht bestand (Platzhalter, Meldung).</param>
public sealed record LinkedFileView(LabelDocument Document, IReadOnlyList<string> Withheld, IReadOnlyList<LinkedFileDenial> Denied);

/// <summary>
/// Dateien, die ein Etikett nennt, im Bereich der KI (Spezifikation 0.3 §6.8, SEC-039, SEC-044): Pfade im Dokument gelten wie
/// lesende Pfad-Argumente. Der <b>Text</b> einer verknüpften Datei („Mit Datei verknüpfen“, Inhalt Text) ist Daten wie ein
/// Datensatz: ohne <c>ai.readData</c> wird er nie gelesen; mit <c>ai.readData</c> nur, wenn der Dateiname fest ist (ohne
/// Platzhalter), die Datei eine Text-Endung (<see cref="TextExtensions"/>) hat, nicht in einem versteckten Ordner liegt und der
/// Pfad-Wächter sie im Bereich <see cref="PathGuard.TrustedHostsOnly"/> zulässt. Datenbankdateien brauchen die Endung ihrer Art
/// (<see cref="DatabasePaths.Extensions"/>). Geprüft wird nur am Namen – ohne Zugriff auf die Datei, damit auch eine Ablehnung
/// nichts über die Datei verrät.
/// </summary>
/// <remarks>
/// Grafik-Verknüpfungen und Bilder werden nur als Bild dekodiert (eine Textdatei ergibt keinen Inhalt) und bleiben beim
/// Pfad-Wächter. Die Leseregeln von Claude Code (z. B. <c>deny: Read(~/.ssh/**)</c>) gelten für MCP-Werkzeuge nicht – deshalb
/// diese Grenze im Server.
/// </remarks>
public static class AutomationLinkedFiles
{
    /// <summary>Endungen, die eine verknüpfte Textdatei im Bereich der KI haben darf.</summary>
    public static IReadOnlyList<string> TextExtensions { get; } = [".txt", ".csv", ".tsv", ".prn", ".zpl"];

    /// <summary>
    /// Die Kopie zum Zeichnen bzw. Auflösen für die KI: Jede Funktion „Mit Datei verknüpfen“ mit Inhalt Text, die nicht gelesen
    /// werden darf, wird durch einen festen Wert <c>{Name}</c> ersetzt (wie die Platzhalter der Datenbanken), ohne die Datei
    /// zu öffnen. Ohne <paramref name="readData"/> gilt das für alle, sonst für die, deren Datei <see cref="Denial"/> nicht besteht.
    /// Das Dokument selbst bleibt unverändert.
    /// </summary>
    public static LinkedFileView Guard(LabelDocument document, bool readData)
    {
        ArgumentNullException.ThrowIfNull(document);
        var folder = LabelImages.BaseDirectory(document);
        var hits = new List<(int Label, int Index, string Name, string? Reason)>();
        var labels = document.Labels ?? [];
        for (int i = 0; i < labels.Count; i++)
        {
            var functions = labels[i]?.Functions ?? [];
            for (int j = 0; j < functions.Count; j++)
            {
                if (functions[j] is not FileLinkFunction { Content: FileLinkContent.Text } link) continue;
                if (!readData) hits.Add((i, j, link.Name ?? "", null));
                else if (Denial(link.FileName, folder, TextExtensions) is { } reason) hits.Add((i, j, link.Name ?? "", reason));
            }
        }
        if (hits.Count == 0) return new LinkedFileView(document, [], []);

        // Tiefe Kopie über das Dateiformat (nur wenn etwas zu ersetzen ist); Ordner für relative Pfade wie beim Original
        var copy = LabelFile.DeserializeExact(LabelFile.Serialize(document));
        LabelImages.SetBaseDirectory(copy, folder);
        var withheld = new List<string>();
        var denied = new List<LinkedFileDenial>();
        foreach (var (label, index, name, reason) in hits.OrderByDescending(h => h.Label).ThenByDescending(h => h.Index))
        {
            var definition = copy.Labels[label];
            definition.Functions.RemoveAt(index);
            if (name.Length == 0) continue;
            definition.Variables.Add(new ConstantVariable { Name = name, Value = Template.Escape(Template.Placeholder(name)) });
            if (reason is null) withheld.Add(name);
            else denied.Add(new LinkedFileDenial(label, name, Format(AutomationStrings.Automation_LinkedFile_Denied, name, reason)));
        }
        withheld.Reverse();
        denied.Reverse();
        return new LinkedFileView(copy, withheld, denied);
    }

    /// <summary>
    /// Prüft den Namen einer Datei aus dem Dokument, ohne auf sie zuzugreifen: null = darf gelesen werden, sonst der übersetzte
    /// Grund. Abgelehnt werden Namen mit Platzhaltern, Endungen außerhalb von <paramref name="extensions"/>, Namen, die einen
    /// versteckten Ordner bzw. eine versteckte Datei nennen (ein Teil beginnt mit „.“), unter Windows kurze Namen (8.3, z. B.
    /// „SSH~1“) und Datenströme („a.exe:x.txt“), und alles, was der Pfad-Wächter im Bereich
    /// <see cref="PathGuard.TrustedHostsOnly"/> ablehnt (andere Rechner, Geräte). Ein relativer Name wird ab
    /// <paramref name="labelFolder"/> und ab dem Arbeitsordner geprüft (beide Auflösungen müssen bestehen).
    /// </summary>
    public static string? Denial(string? fileName, string? labelFolder, IReadOnlyCollection<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        var text = fileName?.Trim() ?? "";
        // Leer: die Funktion meldet selbst „kein Dateiname“, ohne etwas zu lesen
        if (text.Length == 0) return null;
        if (text.IndexOf('\0') >= 0) return Format(AutomationStrings.Automation_Path_Invalid, text.Replace("\0", "", StringComparison.Ordinal));
        if (text.Contains('{', StringComparison.Ordinal) || text.Contains('}', StringComparison.Ordinal))
            return Format(AutomationStrings.Automation_LinkedFile_Placeholder, text);
        // Versteckt: bei vollen Pfaden der ganze Pfad, bei relativen nur die Teile des Namens (der Ordner des Etiketts bzw. der
        // Arbeitsordner darf selbst in einem versteckten Ordner liegen)
        if (IsHidden(text)) return Format(AutomationStrings.Automation_LinkedFile_Hidden, text);
        // Kurze Namen (8.3, z. B. „SSH~1“ für „.ssh“) verbergen, welcher Ordner gemeint ist – ohne Zugriff nicht prüfbar
        if (OperatingSystem.IsWindows() && HasShortName(text)) return Format(AutomationStrings.Automation_LinkedFile_ShortName, text);
        var candidates = new List<string>();
        try
        {
            // Wie Path.GetFullPath; unter Linux/macOS bleibt „\\server\…“ ein anderer Rechner (PathGuard.FullPath)
            candidates.Add(PathGuard.FullPath(text));
            if (!Path.IsPathRooted(text) && !string.IsNullOrEmpty(labelFolder)) candidates.Add(PathGuard.FullPath(text, labelFolder));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Format(AutomationStrings.Automation_Path_Invalid, text);
        }
        foreach (var full in candidates.Distinct(StringComparer.Ordinal))
        {
            string? guard;
            using (PathGuard.TrustedHostsOnly()) guard = PathGuard.Denial(full);
            if (guard is not null) return guard;
            // Datenstrom (NTFS, „a.exe:x.txt“): die Endung gälte nicht für die Datei, die gelesen würde
            if (AutomationPolicy.HasStream(full, OperatingSystem.IsWindows())) return Format(AutomationStrings.Automation_Path_Invalid, text);
            if (!extensions.Contains(Path.GetExtension(full), StringComparer.OrdinalIgnoreCase))
                return Format(AutomationStrings.Automation_Path_Extension, string.Join(", ", extensions), full);
        }
        return null;
    }

    /// <summary>
    /// Prüft die Datei einer Datenbank (Verbindung mit Dateipfad) wie <see cref="Denial"/> mit den Endungen ihrer Art; null =
    /// keine Datei oder erlaubt, sonst der übersetzte Grund.
    /// </summary>
    public static string? DatabaseDenial(DatabaseSource source, string? labelFolder)
    {
        ArgumentNullException.ThrowIfNull(source);
        var path = source.Connection?.FilePath?.Trim();
        if (string.IsNullOrEmpty(path)) return null;
        var extensions = DatabasePaths.Extensions.TryGetValue(source.Kind, out var known) ? known : [];
        return Denial(path, labelFolder, extensions);
    }

    /// <summary>Nennt der Pfad einen versteckten Ordner bzw. eine versteckte Datei (ein Teil beginnt mit „.“, außer „.“ und „..“)?</summary>
    internal static bool IsHidden(string path)
    {
        var root = Path.GetPathRoot(path) ?? "";
        return path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part.StartsWith('.') && part is not "." and not "..");
    }

    /// <summary>
    /// Nennt der Pfad einen kurzen Namen (8.3) – ein Teil mit „~“ und folgender Ziffer, z. B. „SSH~1“? Unter Windows kann ein
    /// solcher Teil für einen versteckten Ordner stehen („.ssh“), was sich am Namen allein nicht erkennen lässt.
    /// </summary>
    internal static bool HasShortName(string path)
    {
        var root = Path.GetPathRoot(path) ?? "";
        return path[root.Length..].Split(['/', '\\'],StringSplitOptions.RemoveEmptyEntries).Any(IsShortNamePart);
    }

    private static bool IsShortNamePart(string part)
    {
        for (int i = part.IndexOf('~', StringComparison.Ordinal); i >= 0 && i + 1 < part.Length; i = part.IndexOf('~', i + 1))
            if (char.IsAsciiDigit(part[i + 1])) return true;
        return false;
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
