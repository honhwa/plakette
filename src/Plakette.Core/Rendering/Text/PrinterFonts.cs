// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Plakette.Core.Rendering;

/// <summary>Art einer Druckerschrift.</summary>
public enum PrinterFontKind
{
    /// <summary>Skalierbare Schrift 0 (<c>^A0</c>): Höhe und Breite getrennt in Punkten, ab 10 Punkten.</summary>
    Scalable,
    /// <summary>Bitmap-Schrift A … H: Höhe und Breite in ganzen Vielfachen (1 … 10) der Grundmatrix.</summary>
    Bitmap,
    /// <summary>In den Drucker geladene TrueType-/OpenType-Schrift (<c>^A@</c> mit Laufwerk und Dateiname).</summary>
    Loaded,
    /// <summary>Eingebaute Schrift ohne öffentliche Metriken (P … V, GS): noch nicht dargestellt.</summary>
    NotYetShown,
}

/// <summary>
/// Maße einer Bitmap-Druckerschrift bei einer Auflösung (öffentliche ZPL-Referenz, Tabellen „Font Matrices“ und
/// „Intercharacter Gap and Baseline Parameters“), alle in Punkten der Grundmatrix (Vergrößerung 1).
/// </summary>
/// <param name="Height">Höhe der Matrix.</param>
/// <param name="Width">Breite der Matrix.</param>
/// <param name="Gap">Zeichenabstand (konstant, nach jedem Zeichen).</param>
/// <param name="Baseline">Grundlinie von der Oberkante der Matrix.</param>
/// <param name="Estimated">Abstand und Grundlinie sind aus der 8-Punkte/mm-Tabelle hochgerechnet (die Referenz nennt sie nur dort).</param>
public sealed record BitmapFontMatrix(int Height, int Width, int Gap, int Baseline, bool Estimated = false)
{
    /// <summary>Vorschub eines Zeichens (Matrix plus Abstand).</summary>
    public int Cell => Width + Gap;
}

/// <summary>
/// Angaben zu einer Druckerschrift für Schriftliste und Vorschau (Kapitel 14 OB-570 … OB-577): Name, Familie,
/// Zeichensatz, Größen, unterstützte Ausrichtung und Effekte.
/// </summary>
/// <param name="Name">Name wie in <c>printerFont</c> (<c>0</c>, <c>A</c> … oder <c>E:NAME.TTF</c>).</param>
/// <param name="Kind">Art.</param>
/// <param name="Family">Familie bzw. Typ laut Referenz (z. B. „U-L-D“, „OCR-B“, „CG Triumvirate Bold Condensed“).</param>
/// <param name="UppercaseOnly">Nur Großbuchstaben (Typ „U“ bzw. OCR-A).</param>
public sealed record PrinterFontInfo(string Name, PrinterFontKind Kind, string Family, bool UppercaseOnly = false)
{
    /// <summary>Unicode über <c>^CI28</c>: alle Zeichen der Codepage 850 (Schrift 0 zusätzlich 1252); geladene Schriften: was die Schrift enthält.</summary>
    public bool Unicode => Kind is PrinterFontKind.Scalable or PrinterFontKind.Loaded;

    /// <summary>Höhe und Breite unabhängig skalierbar (alle Druckerschriften in ZPL, Bitmap-Schriften in Stufen).</summary>
    public bool ScalesIndependently => Kind != PrinterFontKind.NotYetShown;

    /// <summary>Links, zentriert, rechts und Blocksatz im Feldblock <c>^FB</c>.</summary>
    public bool SupportsAlignment => Kind != PrinterFontKind.NotYetShown;

    /// <summary>Invertiert über <c>^FR</c>.</summary>
    public bool SupportsInverse => Kind != PrinterFontKind.NotYetShown;

    /// <summary>Spiegeln, rechts nach links, fett, kursiv, unterstrichen, durchgestrichen: nicht im Drucker – solcher Text geht als Grafik.</summary>
    public bool SupportsEffects => false;

    /// <summary>Kleinster zusätzlicher Zeichenabstand in Punkten (<c>^FP</c>).</summary>
    public int MinCharacterSpacingDots => 0;

    /// <summary>Größter zusätzlicher Zeichenabstand in Punkten (<c>^FP</c>).</summary>
    public int MaxCharacterSpacingDots => 9999;
}

/// <summary>
/// Die Druckerschriften des ZPL-Druckers (Spezifikation 0.2 §4.1, <c>TextItemBase.printerFont</c>): skalierbare Schrift 0,
/// Bitmap-Schriften A … H mit ihren Matrizen je Auflösung aus der öffentlichen ZPL-Referenz, geladene Schriften
/// (<c>R:</c>/<c>E:</c>/<c>B:</c>/<c>A:</c> mit Dateinamen). P … V und GS sind bekannt, aber noch nicht dargestellt.
/// </summary>
public static partial class PrinterFonts
{
    /// <summary>Größte Vergrößerung der Bitmap-Schriften (ZPL <c>^A</c>: ganzzahlig 1 … 10).</summary>
    public const int MaxMagnification = 10;

    /// <summary>Name der skalierbaren Standardschrift.</summary>
    public const string Scalable = "0";

    private static readonly PrinterFontInfo[] s_builtIn =
    [
        new("0", PrinterFontKind.Scalable, "CG Triumvirate Bold Condensed"),
        new("A", PrinterFontKind.Bitmap, "U-L-D"),
        new("B", PrinterFontKind.Bitmap, "U", UppercaseOnly: true),
        new("C", PrinterFontKind.Bitmap, "U-L-D"),
        new("D", PrinterFontKind.Bitmap, "U-L-D"),
        new("E", PrinterFontKind.Bitmap, "OCR-B"),
        new("F", PrinterFontKind.Bitmap, "U-L-D"),
        new("G", PrinterFontKind.Bitmap, "U-L-D"),
        new("H", PrinterFontKind.Bitmap, "OCR-A", UppercaseOnly: true),
        new("GS", PrinterFontKind.NotYetShown, "SYMBOL"),
        new("P", PrinterFontKind.NotYetShown, "U-L-D"),
        new("Q", PrinterFontKind.NotYetShown, "U-L-D"),
        new("R", PrinterFontKind.NotYetShown, "U-L-D"),
        new("S", PrinterFontKind.NotYetShown, "U-L-D"),
        new("T", PrinterFontKind.NotYetShown, "U-L-D"),
        new("U", PrinterFontKind.NotYetShown, "U-L-D"),
        new("V", PrinterFontKind.NotYetShown, "U-L-D"),
    ];

    /// <summary>Die eingebauten Druckerschriften in der Reihenfolge der Schriftliste.</summary>
    public static IReadOnlyList<PrinterFontInfo> BuiltIn => s_builtIn;

    /// <summary>Name einer geladenen Schrift: Laufwerk, Doppelpunkt, 1 … 16 Zeichen, Endung (ZPL-Dateinamen).</summary>
    [GeneratedRegex(@"^[REBA]:[A-Z0-9_\-]{1,16}\.(TTF|OTF|TTE)$", RegexOptions.CultureInvariant)]
    private static partial Regex LoadedName();

    /// <summary>
    /// Name in einheitlicher Schreibweise: null/leer → <c>0</c>, Großbuchstaben, ohne Leerraum. Unbekanntes bleibt (dann
    /// liefert <see cref="Find"/> null).
    /// </summary>
    public static string Normalize(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Scalable : name.Trim().ToUpperInvariant();

    /// <summary>Ist <paramref name="name"/> eine geladene Schrift (<c>E:ARIAL.TTF</c>)?</summary>
    public static bool IsLoadedName(string? name) => name is not null && LoadedName().IsMatch(Normalize(name));

    /// <summary>Angaben zur Schrift; null = unbekannter Name.</summary>
    public static PrinterFontInfo? Find(string? name)
    {
        string key = Normalize(name);
        foreach (var font in s_builtIn)
            if (font.Name == key) return font;
        if (!LoadedName().IsMatch(key)) return null;
        // .TTE (TrueType-Erweiterung) hat keine eigenen Zeichen für die Vorschau
        return new PrinterFontInfo(key, key.EndsWith(".TTE", StringComparison.Ordinal) ? PrinterFontKind.NotYetShown : PrinterFontKind.Loaded,
            Path.GetFileNameWithoutExtension(key[2..]));
    }

    /// <summary>Matrix einer Bitmap-Schrift bei <paramref name="dpi"/>; null bei anderen Schriften.</summary>
    /// <remarks>
    /// 203 dpi = 8 Punkte/mm, 300 dpi = 12 Punkte/mm, 600 dpi = 24 Punkte/mm. Die Tabelle „Font Matrices“ nennt die Matrix
    /// je Auflösung; Zeichenabstand und Grundlinie stehen nur für 8 Punkte/mm in der Referenz. Für E und H, deren Matrix
    /// sich mit der Auflösung ändert, sind sie bei 300/600 dpi im Verhältnis der Matrix hochgerechnet (Kalibrierung am
    /// Drucker steht aus, <c>docs/limitations.md</c>).
    /// </remarks>
    public static BitmapFontMatrix? Matrix(string? name, int dpi)
    {
        bool high = dpi >= 300;
        return Normalize(name) switch
        {
            "A" => new(9, 5, 1, 7),
            "B" => new(11, 7, 2, 11),
            "C" or "D" => new(18, 10, 2, 14),
            "E" => high ? new(42, 20, 7, 35, Estimated: true) : new(28, 15, 5, 23),
            "F" => new(26, 13, 3, 21),
            "G" => new(60, 40, 8, 48),
            "H" => high ? new(34, 22, 10, 34, Estimated: true) : new(21, 13, 6, 21),
            _ => null,
        };
    }

    /// <summary>
    /// Vergrößerung einer Bitmap-Schrift für eine gewünschte Größe in Punkten: auf das nächste ganze Vielfache der
    /// Grundgröße gerundet (wie der Drucker, OB-579), 1 … <see cref="MaxMagnification"/>.
    /// </summary>
    public static int Magnification(int requestedDots, int baseDots)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baseDots);
        int magnification = (int)Math.Round(requestedDots / (double)baseDots, MidpointRounding.AwayFromZero);
        return Math.Clamp(magnification, 1, MaxMagnification);
    }

    /// <summary>Die verfügbaren Rasterhöhen einer Bitmap-Schrift in Punkten (OB-571); leer bei anderen Schriften.</summary>
    public static IReadOnlyList<int> RasterHeights(string? name, int dpi) =>
        Matrix(name, dpi) is { } m ? Enumerable.Range(1, MaxMagnification).Select(i => i * m.Height).ToList() : [];

    /// <summary>Die verfügbaren Rasterbreiten einer Bitmap-Schrift in Punkten (OB-571); leer bei anderen Schriften.</summary>
    public static IReadOnlyList<int> RasterWidths(string? name, int dpi) =>
        Matrix(name, dpi) is { } m ? Enumerable.Range(1, MaxMagnification).Select(i => i * m.Width).ToList() : [];

    private static readonly Lazy<HashSet<char>> s_cp850 = new(() => Decoded(850), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<HashSet<char>> s_cp1252 = new(() => Decoded(1252), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Druckt der Drucker <paramref name="text"/> mit der eingebauten Schrift so, wie es dasteht? Nur druckbares ASCII und
    /// die Zeichen der Codepage 850 (Schrift 0 zusätzlich 1252, z. B. „€“) – unter <c>^CI28</c> bilden die Drucker diese
    /// Zeichen auf ihre Schriften ab. Alles andere geht als Grafik.
    /// </summary>
    public static bool IsNativeText(string text, PrinterFontKind kind)
    {
        foreach (char c in text)
        {
            if (c is >= ' ' and <= '~') continue;
            if (c is '\n' or '\r') continue;
            if (s_cp850.Value.Contains(c)) continue;
            if (kind == PrinterFontKind.Scalable && s_cp1252.Value.Contains(c)) continue;
            return false;
        }
        return true;
    }

    /// <summary>Die druckbaren Zeichen 0x80 … 0xFF einer Codepage als Unicode.</summary>
    private static HashSet<char> Decoded(int codePage)
    {
        var set = new HashSet<char>();
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(codePage,
            EncoderFallback.ExceptionFallback, new DecoderReplacementFallback("�"));
        if (encoding is null) return set;
        for (int b = 0x80; b <= 0xFF; b++)
        {
            string decoded = encoding.GetString([(byte)b]);
            if (decoded.Length == 1 && decoded[0] != '�' && !char.IsControl(decoded[0])) set.Add(decoded[0]);
        }
        return set;
    }

    /// <summary>Kurze Beschreibung der Größen einer Schrift für die Schriftliste („9 × 5 Punkte, Abstand 1“), in invarianter Schreibweise.</summary>
    internal static string MatrixText(BitmapFontMatrix matrix) =>
        string.Create(CultureInfo.InvariantCulture, $"{matrix.Height} × {matrix.Width}");
}
