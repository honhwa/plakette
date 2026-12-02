// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Printers;

/// <summary>
/// Die Regeln der Seite Drucker ohne Oberfläche (Spezifikation §9.3, §9.4): Drucker in den Einstellungen anlegen,
/// umbenennen, dpi setzen, als Standard festlegen und entfernen, dazu das Prüfen der Eingaben für Netzwerk und Datei.
/// Alle Änderungen liefern neue Einstellungen; gespeichert wird über <see cref="AppState.UpdateSettings"/>.
/// </summary>
internal static class PrinterSetup
{
    /// <summary>Eine neue, in <paramref name="printers"/> noch nicht vergebene Kennung (8 Hex-Zeichen).</summary>
    public static string NewId(IEnumerable<PrinterDefinition> printers)
    {
        var used = new HashSet<string>(printers.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var id = Guid.NewGuid().ToString("N")[..8];
            if (!used.Contains(id)) return id;
        }
    }

    /// <summary>
    /// Hängt <paramref name="printer"/> an. Ist es der erste Drucker, wird er auch Standard, damit die Statuskarte und
    /// das Drucken ihn ausdrücklich verwenden.
    /// </summary>
    public static PlaketteSettings Add(PlaketteSettings settings, PrinterDefinition printer) => settings with
    {
        Printers = [.. settings.Printers, printer],
        DefaultPrinterId = settings.Printers.Count == 0 ? printer.Id : settings.DefaultPrinterId,
    };

    /// <summary>Neuer Name (ohne Leerraum am Rand); ein leerer Name ändert nichts.</summary>
    public static PlaketteSettings Rename(PlaketteSettings settings, string id, string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length == 0 ? settings : Change(settings, id, p => p with { Name = trimmed });
    }

    /// <summary>Neue Auflösung (nächste aus 203/300/600).</summary>
    public static PlaketteSettings SetDpi(PlaketteSettings settings, string id, int dpi) =>
        Change(settings, id, p => p with { Dpi = LabelValidator.NearestDpi(dpi) });

    /// <summary>Macht den Drucker zum Standard; eine unbekannte Kennung ändert nichts.</summary>
    public static PlaketteSettings SetDefault(PlaketteSettings settings, string id) =>
        Find(settings, id) is { } printer ? settings with { DefaultPrinterId = printer.Id } : settings;

    /// <summary>Entfernt den Drucker. War er der Standard, gibt es danach keinen ausdrücklichen Standard mehr (null).</summary>
    public static PlaketteSettings Remove(PlaketteSettings settings, string id)
    {
        if (Find(settings, id) is not { } printer) return settings;
        bool wasDefault = string.Equals(settings.DefaultPrinterId, printer.Id, StringComparison.OrdinalIgnoreCase);
        return settings with
        {
            Printers = settings.Printers.Where(p => !ReferenceEquals(p, printer)).ToArray(),
            DefaultPrinterId = wasDefault ? null : settings.DefaultPrinterId,
        };
    }

    /// <summary>Drucker mit der Kennung (ohne Groß-/Kleinschreibung), sonst null.</summary>
    public static PrinterDefinition? Find(PlaketteSettings settings, string id) =>
        settings.Printers.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ist schon ein Drucker derselben Art mit demselben Ziel eingerichtet? Dann dieser, sonst null.</summary>
    public static PrinterDefinition? FindSameTarget(PlaketteSettings settings, PrinterKind kind, string address)
    {
        var comparer = kind == PrinterKind.File ? SettingsStore.PathComparer : StringComparer.OrdinalIgnoreCase;
        var key = TargetKey(kind, address);
        return settings.Printers.FirstOrDefault(p => p.Kind == kind && comparer.Equals(TargetKey(kind, p.Address), key));
    }

    /// <summary>Netzwerkadressen vergleichbar machen: „drucker“ und „drucker:9100“ sind dasselbe Ziel.</summary>
    private static string TargetKey(PrinterKind kind, string address)
    {
        if (kind == PrinterKind.Network && NetworkTransport.ParseAddress(address) is { } endpoint)
            return NetworkTransport.DisplayEndpoint(endpoint.Host, endpoint.Port);
        return address.Trim();
    }

    private static PlaketteSettings Change(PlaketteSettings settings, string id, Func<PrinterDefinition, PrinterDefinition> change)
    {
        if (Find(settings, id) is not { } printer) return settings;
        return settings with { Printers = settings.Printers.Select(p => ReferenceEquals(p, printer) ? change(p) : p).ToArray() };
    }

    // ================= Eingaben prüfen =================

    /// <summary>
    /// Netzwerkadresse aus Host und Port: Port leer = im Host angegeben oder 9100. Geprüft mit
    /// <see cref="NetworkTransport.ParseAddress"/>; gespeichert als „host“ (Port 9100) bzw. „host:port“, IPv6 in eckigen
    /// Klammern. Bei einer ungültigen Eingabe null und eine übersetzte Meldung in <paramref name="error"/>.
    /// </summary>
    public static string? NetworkAddress(string? host, string? port, out string? error)
    {
        var h = (host ?? "").Trim();
        var p = (port ?? "").Trim();
        error = null;
        if (h.Length == 0)
        {
            error = PrinterStrings.Printers_Network_HostMissing;
            return null;
        }
        string entered = h;
        if (p.Length > 0)
        {
            // Eine IPv6-Adresse ohne Klammern bekommt sie, damit der Port nicht als Teil der Adresse gelesen wird
            bool bareIpv6 = h.Count(c => c == ':') > 1 && !h.StartsWith('[');
            entered = (bareIpv6 ? "[" + h + "]" : h) + ":" + p;
        }
        if (NetworkTransport.ParseAddress(entered) is not { } endpoint)
        {
            error = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_Network_InvalidAddress, entered);
            return null;
        }
        if (endpoint.Port != NetworkTransport.DefaultPort) return NetworkTransport.DisplayEndpoint(endpoint.Host, endpoint.Port);
        return endpoint.Host.Contains(':', StringComparison.Ordinal) ? "[" + endpoint.Host + "]" : endpoint.Host;
    }

    /// <summary>
    /// Pfad der .zpl-Datei: vollständiger Pfad (ein relativer hinge vom zufälligen Arbeitsordner ab und wird
    /// abgelehnt), ohne Endung mit „.zpl“; der Ordner muss existieren, ein Ordner selbst ist kein Ziel, der Dateiname
    /// muss auf diesem System gültig sein. Bei einer ungültigen Eingabe null und eine übersetzte Meldung in
    /// <paramref name="error"/>.
    /// </summary>
    public static string? FilePath(string? input, out string? error) => FilePath(input, out error, Core.Model.PrinterLanguage.Zpl);

    /// <summary>
    /// Wie <see cref="FilePath(string?, out string?)"/> für einen Drucker der Sprache <paramref name="language"/>
    /// (Spezifikation 0.3 §4.2): ohne Endung kommt die Endung der Sprache dazu (z. B. „.epl“, Raster „.pdf“); nie eine Datei,
    /// die Plakette als Etikett öffnet (<c>.plakette</c>, <c>.nlbl</c>, <c>.lbl</c> und die Endungen geladener Importmodule).
    /// </summary>
    public static string? FilePath(string? input, out string? error, Core.Model.PrinterLanguage language)
    {
        var text = (input ?? "").Trim().Trim('"');
        error = null;
        if (text.Length == 0)
        {
            error = PrinterStrings.Printers_File_PathMissing;
            return null;
        }
        string full;
        try
        {
            if (text.IndexOf('\0') >= 0 || !Path.IsPathFullyQualified(text))
            {
                error = string.Format(CultureInfo.CurrentCulture,
                    text.IndexOf('\0') >= 0 ? PrinterStrings.Printers_File_PathInvalid : PrinterStrings.Printers_File_PathRelative, text);
                return null;
            }
            full = Path.GetFullPath(text);
            var name = Path.GetFileName(full);
            var typed = Path.GetFileName(text);
            // Erst den Namen prüfen: unter Windows ist z. B. „CON“ ein Gerät, kein Ordner. Auch den eingegebenen Namen,
            // denn GetFullPath entfernt unter Windows Punkte und Leerzeichen am Ende still.
            if ((name.Length > 0 && !IsValidFileName(name)) || (typed.Length > 0 && !IsValidFileName(typed)))
            {
                error = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathInvalid, text);
                return null;
            }
            if (name.Length == 0 || Directory.Exists(full))
            {
                error = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_IsFolder, text);
                return null;
            }
            full = Core.Printing.Languages.PrintToFile.WithExtension(full, language);
            // Nie in eine Etikettdatei: die Druckdaten überschrieben ein Etikett, womöglich das offene
            if (Core.Printing.Languages.PrintToFile.IsLabelTarget(full))
            {
                error = string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_File_TargetIsLabelFile, text);
                return null;
            }
            // Auch mit der angehängten Endung darf der Name nicht zu lang werden
            if (Path.GetFileName(full).Length > MaxFileNameLength)
            {
                error = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathInvalid, text);
                return null;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathInvalid, text);
            return null;
        }
        var folder = Path.GetDirectoryName(full);
        if (folder is null || !Directory.Exists(folder))
        {
            error = string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_File_FolderMissing, folder ?? text);
            return null;
        }
        return full;
    }

    /// <summary>
    /// Spezifikation 0.3 §4.2: Sprache eines neuen Datei-Druckers aus der eingegebenen Endung (z. B. „…\demo.epl“ → EPL2,
    /// „.pdf“ → Raster); ohne Endung einer Sprache ZPL wie bisher.
    /// </summary>
    public static Core.Model.PrinterLanguage FileLanguage(string? input) =>
        Core.Printing.Languages.PrintToFile.LanguageOf((input ?? "").Trim().Trim('"')) ?? Core.Model.PrinterLanguage.Zpl;

    /// <summary>
    /// Ein Drucker mit neuer Sprache (Profil wieder nach der Sprache). Ein Datei-Drucker, dessen Datei die Endung der alten
    /// Sprache trägt (z. B. „demo.zpl“), schreibt danach in die Datei mit der Endung der neuen („demo.epl“); jede andere
    /// Datei bleibt, wie der Anwender sie gewählt hat.
    /// </summary>
    public static PrinterDefinition WithLanguage(PrinterDefinition printer, Core.Model.PrinterLanguage language)
    {
        ArgumentNullException.ThrowIfNull(printer);
        var changed = printer with { Language = language, ProfileId = null };
        if (printer.Kind != PrinterKind.File || printer.Language == language || string.IsNullOrWhiteSpace(printer.Address)) return changed;
        string address = printer.Address;
        string oldExtension = Core.Printing.Languages.PrinterLanguages.Extension(printer.Language);
        string newExtension = Core.Printing.Languages.PrinterLanguages.Extension(language);
        if (!Core.Printing.Languages.PrinterLanguageCatalog.IsImplemented(language)
            || !Path.GetExtension(address).Equals(oldExtension, StringComparison.OrdinalIgnoreCase)) return changed;
        string renamed = Path.ChangeExtension(address, newExtension);
        if (Core.Printing.Languages.PrintToFile.IsLabelTarget(renamed) || Path.GetFileName(renamed).Length > MaxFileNameLength) return changed;
        return changed with { Address = renamed };
    }

    /// <summary>Längster Dateiname in Zeichen, den die üblichen Dateisysteme (NTFS, APFS, ext4) annehmen.</summary>
    internal const int MaxFileNameLength = 255;

    /// <summary>
    /// Unter Windows reservierte Gerätenamen – als Dateiname (auch mit Endung) kein Ziel für eine Datei. Dazu gehören
    /// auch COM und LPT mit hochgestellter Ziffer ¹, ² und ³.
    /// </summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>
    /// Ist <paramref name="name"/> auf diesem System ein gültiger Dateiname? Nicht leer, höchstens
    /// <see cref="MaxFileNameLength"/> Zeichen, keine unzulässigen Zeichen (<see cref="Path.GetInvalidFileNameChars"/>);
    /// unter Windows zusätzlich kein Gerätename (CON, NUL, COM1, COM¹ …, auch mit Endung) und kein Punkt oder
    /// Leerzeichen am Ende (Windows würde sie still entfernen).
    /// </summary>
    internal static bool IsValidFileName(string name)
    {
        if (name.Length == 0 || name.Length > MaxFileNameLength || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        if (!OperatingSystem.IsWindows()) return true;
        if (name.EndsWith('.') || name.EndsWith(' ')) return false;
        int dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        return !ReservedNames.Contains(stem);
    }

    /// <summary>Vorschlag für den Namen eines neuen Druckers: Warteschlange, Host bzw. Dateiname.</summary>
    public static string SuggestedName(PrinterKind kind, string address) => kind switch
    {
        PrinterKind.Network => NetworkTransport.ParseAddress(address) is { } endpoint ? endpoint.Host : address,
        PrinterKind.File => Path.GetFileName(address) is { Length: > 0 } name ? name : address,
        _ => address,
    };

    // ================= Anzeige =================

    /// <summary>Wohin der Drucker druckt, zum Anzeigen: Warteschlange, „host:port“ oder Pfad.</summary>
    public static string Target(PrinterDefinition printer) => printer.Kind switch
    {
        PrinterKind.Network when NetworkTransport.ParseAddress(printer.Address) is { } endpoint => NetworkTransport.DisplayEndpoint(endpoint.Host, endpoint.Port),
        _ => printer.Address,
    };

    /// <summary>Art und Ziel in einer Zeile, z. B. „Netzwerk · 192.168.1.50:9100“.</summary>
    public static string Summary(PrinterDefinition printer) =>
        string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_Target, MainWindow.KindLabel(printer.Kind), Target(printer));

    /// <summary>
    /// „Etikett ist für 203 dpi angelegt, Drucker hat 300 dpi“, wenn die Auflösungen abweichen, sonst null. Auch null, wenn
    /// <paramref name="language"/> immer im selben Raster druckt (Spezifikation 0.3 §7 C14: Brother P-touch, 180 dpi).
    /// </summary>
    public static string? DpiHint(int documentDpi, int printerDpi, PrinterLanguage language = PrinterLanguage.Zpl) =>
        documentDpi == printerDpi || Core.Printing.Languages.BrotherPtLanguage.IgnoresLabelDpi(language)
        ? null
        : string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_DpiMismatch, documentDpi, printerDpi);

    /// <summary>„300 dpi“.</summary>
    public static string DpiLabel(int dpi) => string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_Dpi, dpi);
}
