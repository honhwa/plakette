// SPDX-License-Identifier: MIT
using Plakette.Tests.Printing.Languages.Independent;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

// Spezifikation 0.3 §7 C14 Abnahme 3: kleine unabhängige Prüf-Lesefunktion für Brother P-touch-Raster.
//
// Bestätigung: Diese Datei ist NUR aus dem öffentlichen Handbuch „Software Developer's Manual – Raster Command Reference
// PT-E550W/P750W/P710BT“, Version 1.02 (Brother, im Folgenden „Handbuch“) und §7 C14 der Spezifikation 0.3 geschrieben –
// vor dem Erzeuger (BrotherPtWriter gab es beim Schreiben dieser Datei noch nicht) und ohne Blick in ihn. Sie nutzt
// keinen Code von Plakette (kein MonoBitmap, kein Units, kein Erzeuger, keine Medientabelle des Erzeugers), nur .NET und
// die eigene Zeichenfläche der Prüf-Leser (IndependentCanvas). Die Bandtabelle ist eine eigene Abschrift der Zahlen aus
// §2.3.2 (a) und §2.3.5.

/// <summary>
/// Ein TZe-Band, eigene Abschrift aus dem Handbuch (Version 1.02): §2.3.2 (a) „Continuous length tape“ (Breite,
/// Druckbreite, Breitenversatz in Punkten bei 180 dpi) und §2.3.5 (Nadeln für den linken und rechten Rand, Nadeln des
/// Druckbereichs; 128 Nadeln, 16 Bytes je Rasterzeile).
/// </summary>
/// <param name="Name">Bandbreite laut Bezeichnung in mm (3,5 … 24).</param>
/// <param name="WidthCode">Breite in ganzen mm, wie <c>ESC i z</c> n3 und die Statusantwort sie nennen (§4 „Media width“: 3,5 mm → 4).</param>
/// <param name="WidthDots">Breite des Bandes in Punkten (Spalte 1).</param>
/// <param name="PrintDots">Druckbreite in Punkten (Spalte 3) = Nadeln des Druckbereichs (§2.3.5).</param>
/// <param name="OffsetDots">Breitenversatz in Punkten (Spalte 5).</param>
/// <param name="LeftPins">Nadeln für den linken Rand (§2.3.5).</param>
/// <param name="RightPins">Nadeln für den rechten Rand (§2.3.5).</param>
internal sealed record PtReferenceTape(double Name, int WidthCode, int WidthDots, int PrintDots, int OffsetDots, int LeftPins, int RightPins)
{
    /// <summary>Die Bänder aus §2.3.2 (a) und §2.3.5 (ohne Schrumpfschlauch).</summary>
    public static IReadOnlyList<PtReferenceTape> All { get; } =
    [
        new(3.5, 4, 24, 24, 0, 52, 52),
        new(6, 6, 42, 32, 5, 48, 48),
        new(9, 9, 64, 50, 7, 39, 39),
        new(12, 12, 84, 70, 7, 29, 29),
        new(18, 18, 128, 112, 8, 8, 8),
        new(24, 24, 170, 128, 21, 0, 0),
    ];

    /// <summary>Das Band zu n3; null = keins.</summary>
    public static PtReferenceTape? ByCode(int code) => All.FirstOrDefault(t => t.WidthCode == code);

    /// <inheritdoc/>
    public override string ToString() => $"{Name} mm";
}

/// <summary>Eine Seite (ein Etikett) mit den gelesenen Steuercodes und dem gezeichneten Abschnitt.</summary>
internal sealed class PtReferencePage
{
    /// <summary>Nummer der Seite ab 0.</summary>
    public int Index { get; init; }

    /// <summary>Befehlsmodus aus <c>ESC i a</c>; null = nicht gesendet.</summary>
    public int? CommandMode { get; set; }

    /// <summary>Wert von <c>ESC i !</c> (0 = Statusmeldungen, 1 = keine); null = nicht gesendet.</summary>
    public int? Notification { get; set; }

    /// <summary>Die zehn Bytes n1 … n10 von <c>ESC i z</c>; null = nicht gesendet.</summary>
    public byte[]? Information { get; set; }

    /// <summary>Gültigkeitsbits n1.</summary>
    public int? ValidFlags => Information?[0];

    /// <summary>Bandart n2.</summary>
    public int? MediaType => Information?[1];

    /// <summary>Breite n3 in mm.</summary>
    public int? WidthMm => Information?[2];

    /// <summary>Länge n4 in mm.</summary>
    public int? LengthMm => Information?[3];

    /// <summary>Zahl der Rasterzeilen n5 … n8 (n5 niederwertig).</summary>
    public long? RasterCount => Information is { } p ? p[4] | (long)p[5] << 8 | (long)p[6] << 16 | (long)p[7] << 24 : null;

    /// <summary>n9: 0 = erste Seite, 1 = weitere Seite.</summary>
    public int? StartingPage => Information?[8];

    /// <summary>Das Band zu n3; null = unbekannt.</summary>
    public PtReferenceTape? Tape { get; set; }

    /// <summary>Byte von <c>ESC i M</c>; null = nicht gesendet.</summary>
    public int? Mode { get; set; }

    /// <summary>Byte von <c>ESC i K</c>; null = nicht gesendet.</summary>
    public int? Advanced { get; set; }

    /// <summary>Rand (Vorschub) aus <c>ESC i d</c> in Punkten; null = nicht gesendet.</summary>
    public int? Margin { get; set; }

    /// <summary>Kompression aus <c>M</c> (0 = keine, 2 = TIFF); null = nicht gesendet.</summary>
    public int? Compression { get; set; }

    /// <summary>Gelesene Rasterzeilen (<c>G</c> und <c>Z</c>).</summary>
    public int Lines { get; set; }

    /// <summary>Davon Leerzeilen <c>Z</c>.</summary>
    public int ZeroLines { get; set; }

    /// <summary>Seitenende: <c>0Ch</c> oder <c>1Ah</c>; null = fehlt.</summary>
    public byte? End { get; set; }

    /// <summary>
    /// Der Abschnitt des Bandes in Lage des Etiketts (x entlang des Bandes, Anfang links; y quer, oben = erstes Byte der
    /// Rasterzeile): Breite = Rand + Rasterzeilen + Rand, Höhe = Bandbreite in Punkten (Spalte 1).
    /// </summary>
    public IndependentCanvas? Canvas { get; set; }

    /// <summary>Automatischer Schnitt (Bit 6 von <c>ESC i M</c>).</summary>
    public bool AutoCut => Mode is { } m && (m & 0x40) != 0;

    /// <summary>Kein Kettendruck: Vorschub und Schnitt nach dem letzten Etikett (Bit 3 von <c>ESC i K</c>).</summary>
    public bool NoChainPrinting => Advanced is { } k && (k & 0x08) != 0;
}

/// <summary>Ergebnis des Lesens: Zahl der Invalidate-Bytes, Seiten und gefundene Probleme.</summary>
internal sealed class PtReferenceResult
{
    /// <summary>Zahl der <c>00h</c> am Anfang.</summary>
    public int InvalidateBytes { get; set; }

    /// <summary>Kam <c>ESC @</c> nach dem Invalidate?</summary>
    public bool Initialized { get; set; }

    /// <summary>Die Seiten.</summary>
    public List<PtReferencePage> Pages { get; } = [];

    /// <summary>Probleme (unbekannte Befehle, fehlende Pflichtbefehle, Widersprüche, Bereichsüberschreitungen).</summary>
    public List<string> Problems { get; } = [];
}

/// <summary>
/// Unabhängiger Prüf-Leser für Brother P-touch-Raster (PT-P710BT) nach dem Handbuch Version 1.02. Zerlegt die Bytes in
/// Befehle (§3 „Print Command List“, §4 „Printing Command Details“) und zeichnet jede Seite auf eine eigene Fläche.
/// </summary>
/// <remarks>
/// <para>Was gelesen wird (Abschnitt des Handbuchs):</para>
/// <list type="bullet">
/// <item>Anfang: „Invalidate“ (§2.1 (1): 100 Bytes <c>00h</c>), dann <c>ESC @</c> („Initialize“). Andere Anzahl → Problem.</item>
/// <item>Je Seite (§2.1 (2)): <c>ESC i a</c> (1 = Rastermodus, Pflicht), <c>ESC i !</c> (0/1), <c>ESC i z</c> (Pflicht,
/// zehn Bytes), <c>ESC i M</c>, <c>ESC i K</c>, <c>ESC i d</c>, <c>M</c>. <c>ESC i A</c> ist laut §2.1 und §3 beim
/// PT-P710BT nicht vorhanden → Problem.</item>
/// <item>Rasterzeilen (§2.1 (3), §4 „G“, „Z“, „M“): <c>G n1 n2</c> + k Bytes (k = n1 + n2·256); ohne Kompression muss
/// k = 16 sein, mit TIFF (PackBits, §4 „M“) ergibt das Entpacken genau 16 Bytes. <c>Z</c> nur mit TIFF.</item>
/// <item>Seitenende (§2.1 (4)): <c>0Ch</c> vor einer weiteren Seite, <c>1Ah</c> nach der letzten; danach nichts mehr.</item>
/// </list>
/// <para>
/// Zeichnen (eigene Herleitung aus den Abbildungen, an Hardware zu prüfen): §2.3.2 (a) zeigt das Band quer
/// („Landscape“), Förderrichtung nach links, die Länge waagerecht mit dem Längenversatz links, die Breite senkrecht mit dem
/// Breitenversatz oben. §2.3.5 (erste Abbildung) zeigt in derselben Lage: Druckkopf links, „RasterLine 1“ direkt am Kopf,
/// die weiteren Zeilen rechts davon – die erste Rasterzeile ist also der linke Rand des gezeichneten Bildes, das zuerst aus
/// dem Drucker kommt. Davor und danach setzt der Drucker den Rand aus <c>ESC i d</c> („On the actual tape, margins (feed) are
/// added … at the beginning and the end“). Die zweite Abbildung in §2.3.5 zeigt eine Rasterzeile in derselben Lage
/// (Förderrichtung links): das erste Byte oben bei den Nadeln für den rechten Rand, das letzte Byte unten bei „0 pin“
/// und den Nadeln für den linken Rand; das höchstwertige Bit eines Bytes kommt zuerst (§2.3.5, „MSB LSB“). Also: Bit i
/// der Zeile (0 = höchstwertiges Bit des ersten Bytes) liegt in Zeile y = Breitenversatz + (i − Nadeln rechts) des
/// Bandes, wenn i im Druckbereich liegt; die Rasterzeile r liegt in Spalte x = Rand + r.
/// </para>
/// </remarks>
internal static class BrotherPtReferenceReader
{
    private const byte Esc = 0x1B;

    /// <summary>Invalidate laut §2.1 (1).</summary>
    public const int ExpectedInvalidate = 100;

    /// <summary>Nadeln des Kopfs (§2.3.5: „Total number of pins: 128pin“).</summary>
    public const int Pins = 128;

    /// <summary>Bytes einer entpackten Rasterzeile (§4 „G“: n = 16 ohne Kompression).</summary>
    public const int LineBytes = Pins / 8;

    /// <summary>Kleinster Rand aus <c>ESC i d</c> (§2.3.3: 2 mm = 14 Punkte).</summary>
    public const int MinMargin = 14;

    /// <summary>Größter Rand aus <c>ESC i d</c> (§2.3.3: 127 mm = 900 Punkte).</summary>
    public const int MaxMargin = 900;

    /// <summary>Kürzeste Seite in Punkten (§2.3.4: 4,4 mm = 31 Punkte).</summary>
    public const int MinLength = 31;

    /// <summary>Längste Seite in Punkten (§2.3.4: 1 000 mm = 7 086 Punkte).</summary>
    public const int MaxLength = 7086;

    /// <summary>Liest einen ganzen Auftrag.</summary>
    public static PtReferenceResult Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var result = new PtReferenceResult();
        int at = 0;
        while (at < data.Length && data[at] == 0x00) at++;
        result.InvalidateBytes = at;
        if (at != ExpectedInvalidate) result.Problems.Add($"Invalidate: {at} Bytes 00h statt {ExpectedInvalidate} (§2.1 (1)).");
        if (at + 1 < data.Length && data[at] == Esc && data[at + 1] == (byte)'@')
        {
            result.Initialized = true;
            at += 2;
        }
        else
        {
            result.Problems.Add("Initialize (ESC @) fehlt nach dem Invalidate (§2.1 (1)).");
        }

        PtReferencePage? page = null;
        var rows = new List<bool[]>();
        bool finished = false;
        while (at < data.Length)
        {
            if (finished)
            {
                result.Problems.Add($"Bytes nach dem Auftragsende 1Ah (Stelle {at}).");
                break;
            }
            byte b = data[at];
            if (page is null)
            {
                page = new PtReferencePage { Index = result.Pages.Count };
                rows.Clear();
            }
            if (b == Esc)
            {
                if (at + 2 >= data.Length)
                {
                    result.Problems.Add($"ESC am Ende abgeschnitten (Stelle {at}).");
                    break;
                }
                if (data[at + 1] != (byte)'i')
                {
                    result.Problems.Add($"Unbekannter Befehl ESC {data[at + 1]:X2}h (Stelle {at}).");
                    break;
                }
                byte command = data[at + 2];
                at += 3;
                if (page.Lines > 0) result.Problems.Add($"Seite {page.Index}: Steuerbefehl ESC i {(char)command} nach den Rasterzeilen.");
                switch ((char)command)
                {
                    case 'a':
                        if (!Need(data, at, 1, result, "ESC i a")) return result;
                        page.CommandMode = data[at++];
                        if (page.CommandMode != 1) result.Problems.Add($"Seite {page.Index}: ESC i a {page.CommandMode} ist nicht der Rastermodus (1).");
                        break;
                    case '!':
                        if (!Need(data, at, 1, result, "ESC i !")) return result;
                        page.Notification = data[at++];
                        if (page.Notification is not (0 or 1)) result.Problems.Add($"Seite {page.Index}: ESC i ! {page.Notification} (erlaubt 0 oder 1).");
                        break;
                    case 'z':
                        if (!Need(data, at, 10, result, "ESC i z")) return result;
                        page.Information = data[at..(at + 10)];
                        at += 10;
                        CheckInformation(page, result);
                        break;
                    case 'M':
                        if (!Need(data, at, 1, result, "ESC i M")) return result;
                        page.Mode = data[at++];
                        if ((page.Mode & 0x3F) != 0) result.Problems.Add($"Seite {page.Index}: ESC i M {page.Mode:X2}h setzt unbenutzte Bits 0–5.");
                        if ((page.Mode & 0x80) != 0) result.Problems.Add($"Seite {page.Index}: Spiegeldruck (ESC i M Bit 7) – Lage nicht festgelegt.");
                        break;
                    case 'K':
                        if (!Need(data, at, 1, result, "ESC i K")) return result;
                        page.Advanced = data[at++];
                        // Bits 0, 1, 5 unbenutzt; Bit 2 Halbschnitt (beim PT-P710BT nicht benutzt); Bit 6 Hochauflösung
                        // (180 × 360 dpi, liest dieser Leser nicht); Bit 7 „kein Leeren des Puffers“ (nicht erwartet)
                        if ((page.Advanced & 0x23) != 0) result.Problems.Add($"Seite {page.Index}: ESC i K {page.Advanced:X2}h setzt unbenutzte Bits.");
                        if ((page.Advanced & 0x04) != 0) result.Problems.Add($"Seite {page.Index}: Halbschnitt (ESC i K Bit 2) – beim PT-P710BT nicht benutzt.");
                        if ((page.Advanced & 0x40) != 0) result.Problems.Add($"Seite {page.Index}: Hochauflösung (ESC i K Bit 6) – dieser Leser kennt nur 180 × 180 dpi.");
                        if ((page.Advanced & 0x80) != 0) result.Problems.Add($"Seite {page.Index}: „kein Leeren des Puffers“ (ESC i K Bit 7) nicht erwartet.");
                        break;
                    case 'd':
                        if (!Need(data, at, 2, result, "ESC i d")) return result;
                        page.Margin = data[at] | data[at + 1] << 8;
                        at += 2;
                        if (page.Margin is < MinMargin or > MaxMargin)
                            result.Problems.Add($"Seite {page.Index}: Rand {page.Margin} Punkte außerhalb {MinMargin} … {MaxMargin} (§2.3.3).");
                        break;
                    case 'A':
                        result.Problems.Add($"Seite {page.Index}: ESC i A – beim PT-P710BT nicht vorhanden (§2.1, §3).");
                        at++;
                        break;
                    default:
                        result.Problems.Add($"Unbekannter Befehl ESC i {(char)command} (Stelle {at - 3}).");
                        return result;
                }
                continue;
            }
            switch (b)
            {
                case (byte)'M':
                    if (!Need(data, at + 1, 1, result, "M")) return result;
                    if (page.Lines > 0) result.Problems.Add($"Seite {page.Index}: M nach den Rasterzeilen.");
                    page.Compression = data[at + 1];
                    if (page.Compression is not (0 or 2)) result.Problems.Add($"Seite {page.Index}: Kompression {page.Compression} (erlaubt 0 oder 2, §4 „M“).");
                    at += 2;
                    break;
                case (byte)'G':
                {
                    if (!Need(data, at + 1, 2, result, "G")) return result;
                    int k = data[at + 1] | data[at + 2] << 8;
                    at += 3;
                    if (!Need(data, at, k, result, "G-Daten")) return result;
                    var raw = data[at..(at + k)];
                    at += k;
                    StartLines(page, result);
                    byte[]? line;
                    string? error = null;
                    if (page.Compression == 2)
                    {
                        line = Unpack(raw, out error);
                        if (line is not null && line.Length != LineBytes) error = $"entpackt {line.Length} Bytes statt {LineBytes}";
                    }
                    else
                    {
                        line = raw;
                        if (k != LineBytes) error = $"{k} Bytes statt {LineBytes} ohne Kompression";
                    }
                    if (error is not null || line is null)
                    {
                        result.Problems.Add($"Seite {page.Index}, Zeile {page.Lines}: {error}.");
                        line = new byte[LineBytes];
                    }
                    rows.Add(Bits(line));
                    page.Lines++;
                    break;
                }
                case (byte)'Z':
                    at++;
                    StartLines(page, result);
                    if (page.Compression != 2) result.Problems.Add($"Seite {page.Index}, Zeile {page.Lines}: Z nur mit TIFF-Kompression (§2.1 (3)).");
                    rows.Add(new bool[Pins]);
                    page.Lines++;
                    page.ZeroLines++;
                    break;
                case 0x0C:
                case 0x1A:
                    at++;
                    page.End = b;
                    Finish(page, rows, result);
                    result.Pages.Add(page);
                    page = null;
                    if (b == 0x1A) finished = true;
                    break;
                default:
                    result.Problems.Add($"Unbekanntes Byte {b:X2}h (Stelle {at}).");
                    return result;
            }
        }
        if (page is not null) result.Problems.Add($"Seite {page.Index}: Seitenende (0Ch/1Ah) fehlt.");
        if (!finished) result.Problems.Add("Auftragsende 1Ah fehlt (§2.1 (4)).");
        if (result.Pages.Count > 0 && result.Pages[^1].End != 0x1A) result.Problems.Add("Die letzte Seite endet nicht mit 1Ah.");
        for (int i = 0; i < result.Pages.Count - 1; i++)
            if (result.Pages[i].End != 0x0C) result.Problems.Add($"Seite {i}: vor einer weiteren Seite muss 0Ch stehen.");
        return result;
    }

    /// <summary>PackBits laut §4 „M“ (TIFF): n ≥ 0 → n + 1 Bytes unverändert, n &lt; 0 → nächstes Byte 1 − n Mal.</summary>
    public static byte[]? Unpack(byte[] packed, out string? error)
    {
        var line = new List<byte>(LineBytes);
        int at = 0;
        while (at < packed.Length)
        {
            int n = (sbyte)packed[at++];
            if (n >= 0)
            {
                if (at + n + 1 > packed.Length)
                {
                    error = "PackBits: Daten abgeschnitten";
                    return null;
                }
                for (int i = 0; i <= n; i++) line.Add(packed[at++]);
            }
            else
            {
                if (at >= packed.Length)
                {
                    error = "PackBits: Wiederholung ohne Byte";
                    return null;
                }
                byte value = packed[at++];
                for (int i = 0; i < 1 - n; i++) line.Add(value);
            }
        }
        error = null;
        return [.. line];
    }

    private static bool Need(byte[] data, int at, int count, PtReferenceResult result, string what)
    {
        if (at + count <= data.Length) return true;
        result.Problems.Add($"{what}: Daten abgeschnitten (Stelle {at}).");
        return false;
    }

    private static void StartLines(PtReferencePage page, PtReferenceResult result)
    {
        if (page.Lines > 0) return;
        if (page.CommandMode is null) result.Problems.Add($"Seite {page.Index}: Rasterzeilen ohne ESC i a.");
        if (page.Information is null) result.Problems.Add($"Seite {page.Index}: Rasterzeilen ohne ESC i z.");
        if (page.Compression is null) result.Problems.Add($"Seite {page.Index}: Rasterzeilen ohne M (Kompression).");
        if (page.Margin is null) result.Problems.Add($"Seite {page.Index}: Rasterzeilen ohne ESC i d (Rand).");
    }

    private static void CheckInformation(PtReferencePage page, PtReferenceResult result)
    {
        var p = page.Information!;
        // n1: 02h Bandart, 04h Breite, 08h Länge, 40h Qualität (nicht benutzt), 80h Wiederherstellung
        if ((p[0] & ~(0x02 | 0x04 | 0x08 | 0x40 | 0x80)) != 0) result.Problems.Add($"Seite {page.Index}: ESC i z n1 {p[0]:X2}h setzt unbekannte Bits.");
        if ((p[0] & 0x02) != 0 && p[1] is not (0x01 or 0x03 or 0x11 or 0x17))
            result.Problems.Add($"Seite {page.Index}: ESC i z n2 {p[1]:X2}h ist keine Bandart.");
        page.Tape = PtReferenceTape.ByCode(p[2]);
        if (page.Tape is null) result.Problems.Add($"Seite {page.Index}: ESC i z n3 = {p[2]} mm ist kein TZe-Band.");
        if (p[3] != 0) result.Problems.Add($"Seite {page.Index}: ESC i z n4 = {p[3]} (beim Band normal 0, §4).");
        int expected = result.Pages.Count == 0 ? 0 : 1;
        if (p[8] != expected) result.Problems.Add($"Seite {page.Index}: ESC i z n9 = {p[8]} statt {expected}.");
        if (p[9] != 0) result.Problems.Add($"Seite {page.Index}: ESC i z n10 = {p[9]} statt 0.");
    }

    private static bool[] Bits(byte[] line)
    {
        var bits = new bool[Pins];
        for (int i = 0; i < Pins; i++) bits[i] = (line[i >> 3] & (0x80 >> (i & 7))) != 0;
        return bits;
    }

    private static void Finish(PtReferencePage page, List<bool[]> rows, PtReferenceResult result)
    {
        if (page.RasterCount is { } count && count != page.Lines)
            result.Problems.Add($"Seite {page.Index}: ESC i z nennt {count} Rasterzeilen, gesendet {page.Lines}.");
        if (page.Tape is not { } tape || page.Margin is not { } margin) return;
        int length = 2 * margin + page.Lines;
        if (length is < MinLength or > MaxLength) result.Problems.Add($"Seite {page.Index}: Länge {length} Punkte außerhalb {MinLength} … {MaxLength} (§2.3.4).");
        var canvas = new IndependentCanvas(length, tape.WidthDots);
        bool reported = false;
        for (int r = 0; r < rows.Count; r++)
        {
            for (int i = 0; i < Pins; i++)
            {
                if (!rows[r][i]) continue;
                int inArea = i - tape.RightPins;
                if (inArea < 0 || inArea >= tape.PrintDots)
                {
                    if (!reported) result.Problems.Add($"Seite {page.Index}, Zeile {r}: Nadel {i} außerhalb des Druckbereichs ({tape}).");
                    reported = true;
                    continue;
                }
                canvas[margin + r, tape.OffsetDots + inArea] = true;
            }
        }
        page.Canvas = canvas;
    }
}
