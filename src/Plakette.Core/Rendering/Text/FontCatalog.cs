// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Plakette.Core.Settings;
using SkiaSharp;

namespace Plakette.Core.Rendering;

/// <summary>Ein Eintrag der Schriftliste: Systemschrift (Grafikschrift) oder Druckerschrift.</summary>
/// <param name="Name">Familie (Systemschrift) bzw. Name der Druckerschrift (<c>0</c>, <c>A</c>, <c>E:ARIAL.TTF</c>).</param>
/// <param name="IsPrinterFont">Druckerschrift (in der Liste mit Druckersymbol).</param>
/// <param name="Printer">Angaben zur Druckerschrift; null bei Systemschriften.</param>
public sealed record FontEntry(string Name, bool IsPrinterFont, PrinterFontInfo? Printer);

/// <summary>
/// Die Schriftliste (Kapitel 14 OB-564 … OB-566, UI-083/085): alle Systemschriften dieses Rechners (Windows, Linux über
/// fontconfig, macOS – über Skia), die eingebaute Inter und die Druckerschriften, auf Wunsch nur die Druckerschriften.
/// </summary>
public static class FontCatalog
{
    private static readonly Lazy<IReadOnlyList<string>> s_system = new(LoadSystemFamilies, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Familien der Systemschriften, sortiert (ohne Groß-/Kleinschreibung), ohne Doppelte; Inter immer dabei.</summary>
    public static IReadOnlyList<string> SystemFamilies => s_system.Value;

    /// <summary>
    /// Die Schriftliste: erst die Druckerschriften (eingebaut, dann <paramref name="loadedFonts"/>), dann – außer bei
    /// <paramref name="printerFontsOnly"/> – die Systemschriften.
    /// </summary>
    public static IReadOnlyList<FontEntry> Entries(bool printerFontsOnly, IEnumerable<string>? loadedFonts = null)
    {
        var list = new List<FontEntry>();
        foreach (var font in PrinterFonts.BuiltIn)
            if (font.Kind != PrinterFontKind.NotYetShown) list.Add(new FontEntry(font.Name, true, font));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in (loadedFonts ?? []).Concat(PrinterFontStore.Names()))
        {
            if (PrinterFonts.Find(name) is not { Kind: PrinterFontKind.Loaded } info || !seen.Add(info.Name)) continue;
            list.Add(new FontEntry(info.Name, true, info));
        }
        if (!printerFontsOnly)
            foreach (var family in SystemFamilies) list.Add(new FontEntry(family, false, null));
        return list;
    }

    private static IReadOnlyList<string> LoadSystemFamilies()
    {
        var families = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { EmbeddedFonts.InterFamily };
        try
        {
            foreach (var family in SKFontManager.Default.GetFontFamilies())
                if (!string.IsNullOrWhiteSpace(family) && !family.StartsWith('.')) families.Add(family.Trim());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Ohne Schriftverwaltung bleibt Inter (das Rendering braucht keine Systemschriften)
            Trace.TraceWarning($"Plakette: Systemschriften nicht lesbar: {ex.GetType().Name}");
        }
        return families.ToList();
    }
}

/// <summary>
/// Schriftdateien auf diesem Rechner (Kapitel 14 IC-382): die Schriftordner des Systems (Windows: Fonts und die
/// Schriften des Benutzers; Linux: /usr/share/fonts, /usr/local/share/fonts, ~/.local/share/fonts, ~/.fonts; macOS:
/// /System/Library/Fonts, /Library/Fonts, ~/Library/Fonts) und der Ordner der in Drucker geladenen Schriften
/// (<see cref="PrinterFontStore"/>).
/// </summary>
public static class FontFiles
{
    /// <summary>Die Schriftordner des Systems (nur vorhandene).</summary>
    public static IReadOnlyList<string> SystemDirectories()
    {
        var dirs = new List<string>();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        if (OperatingSystem.IsWindows())
        {
            dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.Fonts, Environment.SpecialFolderOption.DoNotVerify));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Microsoft", "Windows", "Fonts"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            dirs.Add("/System/Library/Fonts");
            dirs.Add("/Library/Fonts");
            dirs.Add(Path.Combine(home, "Library", "Fonts"));
        }
        else
        {
            dirs.Add("/usr/share/fonts");
            dirs.Add("/usr/local/share/fonts");
            dirs.Add(Path.Combine(home, ".local", "share", "fonts"));
            dirs.Add(Path.Combine(home, ".fonts"));
        }
        return dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Sucht eine Schriftdatei nach Dateinamen (ohne Groß-/Kleinschreibung): erst im Ordner der geladenen Schriften, dann
    /// in den Schriftordnern des Systems (mit Unterordnern); null = nicht gefunden.
    /// </summary>
    public static string? Find(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        foreach (var dir in new[] { PrinterFontStore.Directory }.Concat(SystemDirectories()))
        {
            try
            {
                if (!System.IO.Directory.Exists(dir)) continue;
                var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };
                var match = System.IO.Directory.EnumerateFiles(dir, fileName, options).FirstOrDefault();
                if (match is not null) return match;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Unlesbarer Ordner: weiter mit dem nächsten
            }
        }
        return null;
    }
}

/// <summary>
/// Ordner der in Drucker geladenen Schriften: Plakette legt dort beim Laden in den Drucker eine Kopie der Datei unter
/// ihrem Druckernamen ab (<c>E:ARIAL.TTF</c> → <c>ARIAL.TTF</c>), damit die Vorschau dieselbe Schrift zeigt.
/// </summary>
public static class PrinterFontStore
{
    private static string? s_directory;

    /// <summary>Der Ordner (unter dem Datenordner des Benutzers, <c>druckerschriften</c>); Tests setzen einen eigenen.</summary>
    public static string Directory
    {
        get => s_directory ?? Path.Combine(AppPaths.DataDirectory, "druckerschriften");
        set
        {
            s_directory = value;
            ClearCache();
        }
    }

    /// <summary>Die Namen der abgelegten Schriften als <c>E:NAME.TTF</c> (Laufwerk E:, wo der Drucker sie meist hat).</summary>
    public static IReadOnlyList<string> Names()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return [];
            return System.IO.Directory.EnumerateFiles(Directory)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Select(n => "E:" + n.ToUpperInvariant())
                .Where(PrinterFonts.IsLoadedName)
                .Order(StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Legt eine Kopie der Schrift für die Vorschau ab (überschreibt eine gleichnamige).</summary>
    /// <exception cref="IOException">Schreiben gescheitert.</exception>
    public static string Save(string printerName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        string key = PrinterFonts.Normalize(printerName);
        if (!PrinterFonts.IsLoadedName(key)) throw new ArgumentException(null, nameof(printerName));
        System.IO.Directory.CreateDirectory(Directory);
        string path = Path.Combine(Directory, key[2..]);
        File.WriteAllBytes(path, data);
        ClearCache();
        return path;
    }

    /// <summary>Die Datei zur geladenen Schrift <paramref name="printerName"/> (abgelegt oder gleichnamig im System); null = keine.</summary>
    public static string? FileFor(string printerName)
    {
        string key = PrinterFonts.Normalize(printerName);
        return PrinterFonts.IsLoadedName(key) ? FontFiles.Find(key[2..]) : null;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKTypeface?> s_typefaces = new(StringComparer.Ordinal);

    /// <summary>Die Schrift zur geladenen Schrift <paramref name="printerName"/> für die Vorschau (gemerkt); null = keine Datei.</summary>
    internal static SKTypeface? Typeface(string printerName)
    {
        string key = PrinterFonts.Normalize(printerName);
        return s_typefaces.GetOrAdd(key, static k =>
        {
            var file = FileFor(k);
            if (file is null) return null;
            try
            {
                return SKTypeface.FromFile(file);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
        });
    }

    /// <summary>Vergisst die gemerkten Schriften (nach dem Ablegen einer Schrift oder in Tests).</summary>
    public static void ClearCache() => s_typefaces.Clear();
}
