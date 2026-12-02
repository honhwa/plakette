// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using SkiaSharp;

namespace Plakette.Core.Export;

/// <summary>Wie ein Export zeichnet.</summary>
public enum ExportMode
{
    /// <summary>Formen und Text als Vektor (Schriften eingebettet), Bilder als Raster.</summary>
    Vector,
    /// <summary>„Wie gedruckt“: das 1-Bit-Druckraster des Etiketts in seiner Auflösung.</summary>
    Printed,
}

/// <summary>Wo die Etiketten im PDF stehen.</summary>
public enum ExportSheetKind
{
    /// <summary>Wie das Etikett eingerichtet ist: Bogen bzw. mehrbahnig aus <c>setup.layout</c>/<c>setup.paper</c>, sonst ein Etikett je Seite.</summary>
    Label,
    /// <summary>Immer ein Etikett je Seite in Etikettengröße.</summary>
    Single,
    /// <summary>Eigener Bogen (Papierformat bzw. Breite × Höhe) mit Spalten, Zeilen, Rändern und Abständen.</summary>
    Custom,
}

/// <summary>
/// Die Schlüssel von <see cref="Extensibility.ExportOptions.Settings"/> für die eingebauten Exporter (PDF, PNG, SVG).
/// Werte sind Text in invarianter Schreibweise (Punkt als Dezimaltrenner, Farben <c>#RRGGBB</c>).
/// </summary>
public static class ExportKeys
{
    /// <summary><c>vector</c> (Standard) oder <c>printed</c> („wie gedruckt“, 1 Bit).</summary>
    public const string Mode = "mode";
    /// <summary>Farbe des Drucks (Schwarz im Etikett), <c>#RRGGBB</c>.</summary>
    public const string Foreground = "foreground";
    /// <summary>Farbe des Hintergrunds (Weiß im Etikett), <c>#RRGGBB</c>.</summary>
    public const string Background = "background";
    /// <summary><c>label</c> (Standard), <c>single</c>, ein Papierformat (<c>a4</c>, <c>a5</c>, <c>a3</c>, <c>letter</c>, <c>legal</c>) oder <c>Breite x Höhe</c> in mm.</summary>
    public const string Sheet = "sheet";
    /// <summary>Ausrichtung des Bogens: <c>portrait</c> oder <c>landscape</c>.</summary>
    public const string Orientation = "orientation";
    /// <summary>Etiketten nebeneinander (1 … 100); fehlt = so viele, wie passen.</summary>
    public const string Columns = "columns";
    /// <summary>Etiketten untereinander je Seite (1 … 100); fehlt = so viele, wie passen.</summary>
    public const string Rows = "rows";
    /// <summary>Linker Rand in mm.</summary>
    public const string MarginLeft = "marginLeft";
    /// <summary>Oberer Rand in mm.</summary>
    public const string MarginTop = "marginTop";
    /// <summary>Waagerechter Abstand zwischen Etiketten in mm.</summary>
    public const string GapX = "gapX";
    /// <summary>Senkrechter Abstand zwischen Etiketten in mm.</summary>
    public const string GapY = "gapY";
    /// <summary><c>true</c>: Umriss jedes Etiketts zeichnen (Schneidekontur, grau).</summary>
    public const string Outline = "outline";
    /// <summary><c>true</c>: Proof – unter jedem Etikett eine Zeile mit Titel, Größe, Auflösung und Nummer.</summary>
    public const string Proof = "proof";
    /// <summary>Datum und Uhrzeit für die Proof-Zeile (Text, wie er erscheinen soll); fehlt = ohne.</summary>
    public const string ProofDate = "proofDate";
    /// <summary>Titel (Dokumentinfo des PDF, Proof-Zeile); fehlt = Name bzw. Beschreibung des Etiketts.</summary>
    public const string Title = "title";
    /// <summary><c>true</c>: PDF/A-2b (Archiv).</summary>
    public const string PdfA = "pdfa";

    /// <summary>Alle Schlüssel.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Mode, Foreground, Background, Sheet, Orientation, Columns, Rows, MarginLeft, MarginTop, GapX, GapY, Outline, Proof, ProofDate, Title, PdfA];
}

/// <summary>
/// Die gelesenen Einstellungen eines Exports (<see cref="ExportKeys"/>). Unbekannte Schlüssel und ungültige Werte sind
/// ein Fehler (<see cref="Extensibility.LabelExportException"/>), nie still übergangen.
/// </summary>
public sealed record ExportSettings
{
    /// <summary>Größter Bogen in mm (je Seite).</summary>
    public const double MaxSheetMm = 2000;

    /// <summary>Höchstens so viele Spalten bzw. Zeilen.</summary>
    public const int MaxCells = 100;

    /// <summary>Wie gezeichnet wird.</summary>
    public ExportMode Mode { get; init; } = ExportMode.Vector;

    /// <summary>Farbe des Drucks; null = schwarz.</summary>
    public SKColor? Foreground { get; init; }

    /// <summary>Farbe des Hintergrunds; null = weiß.</summary>
    public SKColor? Background { get; init; }

    /// <summary>Wo die Etiketten stehen.</summary>
    public ExportSheetKind Sheet { get; init; } = ExportSheetKind.Label;

    /// <summary>Bogengröße in mm (Hochformat) bei <see cref="ExportSheetKind.Custom"/>.</summary>
    public (double Width, double Height)? SheetSize { get; init; }

    /// <summary>Querformat.</summary>
    public bool Landscape { get; init; }

    /// <summary>Spalten; null = so viele, wie passen.</summary>
    public int? Columns { get; init; }

    /// <summary>Zeilen; null = so viele, wie passen.</summary>
    public int? Rows { get; init; }

    /// <summary>Linker Rand in mm; null = Einrichtung des Etiketts bzw. 0.</summary>
    public double? MarginLeft { get; init; }

    /// <summary>Oberer Rand in mm; null = Einrichtung des Etiketts bzw. 0.</summary>
    public double? MarginTop { get; init; }

    /// <summary>Waagerechter Abstand in mm; null = Einrichtung des Etiketts bzw. 0.</summary>
    public double? GapX { get; init; }

    /// <summary>Senkrechter Abstand in mm; null = Einrichtung des Etiketts bzw. 0.</summary>
    public double? GapY { get; init; }

    /// <summary>Umriss jedes Etiketts zeichnen.</summary>
    public bool Outline { get; init; }

    /// <summary>Proof-Zeile unter jedem Etikett.</summary>
    public bool Proof { get; init; }

    /// <summary>Datum der Proof-Zeile; null = ohne.</summary>
    public string? ProofDate { get; init; }

    /// <summary>Titel; null = aus dem Etikett.</summary>
    public string? Title { get; init; }

    /// <summary>PDF/A-2b.</summary>
    public bool PdfA { get; init; }

    /// <summary>Gesetzte Farben (Druck oder Hintergrund nicht schwarz/weiß)?</summary>
    public bool HasColors => Foreground is { } f && f != SKColors.Black || Background is { } b && b != SKColors.White;

    /// <summary>Die bekannten Papierformate in mm (Hochformat).</summary>
    public static IReadOnlyDictionary<string, (double Width, double Height)> PaperSizes { get; } = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
    {
        ["a3"] = (297, 420),
        ["a4"] = (210, 297),
        ["a5"] = (148, 210),
        ["a6"] = (105, 148),
        ["letter"] = (215.9, 279.4),
        ["legal"] = (215.9, 355.6),
    };

    /// <summary>Liest die Einstellungen.</summary>
    /// <exception cref="Extensibility.LabelExportException">Unbekannter Schlüssel oder ungültiger Wert (übersetzte Meldung).</exception>
    public static ExportSettings Parse(IReadOnlyDictionary<string, string>? settings)
    {
        var result = new ExportSettings();
        if (settings is null) return result;
        foreach (var (key, raw) in settings)
        {
            string value = (raw ?? "").Trim();
            if (!ExportKeys.All.Contains(key, StringComparer.OrdinalIgnoreCase))
                throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Unknown, key, string.Join(", ", ExportKeys.All)));
            string k = ExportKeys.All.First(a => a.Equals(key, StringComparison.OrdinalIgnoreCase));
            result = k switch
            {
                ExportKeys.Mode => result with { Mode = ParseMode(value) },
                ExportKeys.Foreground => result with { Foreground = ParseColor(k, value) },
                ExportKeys.Background => result with { Background = ParseColor(k, value) },
                ExportKeys.Sheet => ParseSheet(result, value),
                ExportKeys.Orientation => result with { Landscape = ParseOrientation(value) },
                ExportKeys.Columns => result with { Columns = ParseCount(k, value) },
                ExportKeys.Rows => result with { Rows = ParseCount(k, value) },
                ExportKeys.MarginLeft => result with { MarginLeft = ParseLength(k, value) },
                ExportKeys.MarginTop => result with { MarginTop = ParseLength(k, value) },
                ExportKeys.GapX => result with { GapX = ParseLength(k, value) },
                ExportKeys.GapY => result with { GapY = ParseLength(k, value) },
                ExportKeys.Outline => result with { Outline = ParseBool(k, value) },
                ExportKeys.Proof => result with { Proof = ParseBool(k, value) },
                ExportKeys.ProofDate => result with { ProofDate = value.Length == 0 ? null : value },
                ExportKeys.Title => result with { Title = value.Length == 0 ? null : value },
                ExportKeys.PdfA => result with { PdfA = ParseBool(k, value) },
                _ => result,
            };
        }
        return result;
    }

    /// <summary>Hinweise für gesetzte Schlüssel, die ein Format nicht verwendet („… gilt nur für PDF“).</summary>
    public static IReadOnlyList<string> Unused(IReadOnlyDictionary<string, string>? settings, IReadOnlyCollection<string> used, string format)
    {
        if (settings is null) return [];
        return settings.Keys.Where(k => !used.Contains(k, StringComparer.OrdinalIgnoreCase))
            .Select(k => string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Unused, k, format)).ToList();
    }

    /// <summary>Text einer Farbe für <see cref="ExportKeys.Foreground"/>/<see cref="ExportKeys.Background"/>.</summary>
    public static string ColorText(SKColor color) => string.Create(CultureInfo.InvariantCulture, $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}");

    private static ExportMode ParseMode(string value) => value.ToLowerInvariant() switch
    {
        "vector" or "vektor" => ExportMode.Vector,
        "printed" or "gedruckt" or "raster" => ExportMode.Printed,
        _ => throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Mode, value)),
    };

    private static SKColor ParseColor(string key, string value)
    {
        // Durchsichtigkeit hat im Druck keine Bedeutung: #AARRGGBB wird mit Weiß verrechnet
        if (!LabelColor.TryParse(value, out uint argb)) throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Color, key, value));
        byte a = (byte)(argb >> 24);
        byte Mix(byte c) => (byte)((c * a + 255 * (255 - a)) / 255);
        return new SKColor(Mix((byte)(argb >> 16)), Mix((byte)(argb >> 8)), Mix((byte)argb));
    }

    private static ExportSettings ParseSheet(ExportSettings result, string value)
    {
        string lower = value.ToLowerInvariant();
        if (lower is "label" or "etikett" or "") return result with { Sheet = ExportSheetKind.Label, SheetSize = null };
        if (lower is "single" or "einzeln" or "none") return result with { Sheet = ExportSheetKind.Single, SheetSize = null };
        if (PaperSizes.TryGetValue(lower, out var size)) return result with { Sheet = ExportSheetKind.Custom, SheetSize = size };
        var parts = lower.Split(['x', '×', '*'], StringSplitOptions.TrimEntries);
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h)
            && w is >= 1 and <= MaxSheetMm && h is >= 1 and <= MaxSheetMm)
            return result with { Sheet = ExportSheetKind.Custom, SheetSize = (w, h) };
        throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Sheet, value, string.Join(", ", PaperSizes.Keys), MaxSheetMm));
    }

    private static bool ParseOrientation(string value) => value.ToLowerInvariant() switch
    {
        "portrait" or "hoch" or "hochformat" => false,
        "landscape" or "quer" or "querformat" => true,
        _ => throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Orientation, value)),
    };

    private static int ParseCount(string key, string value)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= MaxCells) return n;
        throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Count, key, value, MaxCells));
    }

    private static double ParseLength(string key, string value)
    {
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double mm) && double.IsFinite(mm) && mm is >= 0 and <= MaxSheetMm) return mm;
        throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Length, key, value, MaxSheetMm));
    }

    private static bool ParseBool(string key, string value) => value.ToLowerInvariant() switch
    {
        "true" or "1" or "ja" or "yes" or "" => true,
        "false" or "0" or "nein" or "no" => false,
        _ => throw Fail(string.Format(CultureInfo.CurrentCulture, ExportStrings.Export_Setting_Bool, key, value)),
    };

    private static Extensibility.LabelExportException Fail(string message) => new(message);
}
