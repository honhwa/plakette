// SPDX-License-Identifier: MIT
namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Ein Medium der Raster-Referenz (300 dpi), eigene Abschrift der Tabellen aus „Raster Command Reference
/// QL-800/810W/820NWB“, Version 1.01, §2.3.2 (Seitengröße) und §2.3.5 (Nadeln je Rasterzeile).
/// </summary>
/// <param name="DieCut">Gestanztes Etikett (sonst Endlosband).</param>
/// <param name="WidthMm">Nennbreite in mm (Feld n3 von <c>ESC i z</c>).</param>
/// <param name="LengthMm">Nennlänge in mm (Feld n4; Endlosband 0).</param>
/// <param name="WidthDots">Breite in Punkten (Spalte 1).</param>
/// <param name="LengthDots">Länge in Punkten (Spalte 2; Endlosband 0 = frei).</param>
/// <param name="PrintWidthDots">Breite des Druckbereichs in Punkten (Spalte 3).</param>
/// <param name="PrintLengthDots">Länge des Druckbereichs in Punkten (Spalte 4; Endlosband 0 = frei).</param>
/// <param name="WidthOffsetDots">Breitenversatz in Punkten (Spalte 5).</param>
/// <param name="LengthOffsetDots">Längenversatz in Punkten (Spalte 6; Endlosband 0 – dort gilt der Rand aus <c>ESC i d</c>, §2.3.3).</param>
/// <param name="LeftPins">Nadeln für den linken Rand (§2.3.5); null = die Referenz nennt sie nicht.</param>
/// <param name="PrintPins">Nadeln des Druckbereichs.</param>
/// <param name="RightPins">Nadeln für den rechten Rand.</param>
internal sealed record BrotherQlReferenceMedium(
    bool DieCut, int WidthMm, int LengthMm, int WidthDots, int LengthDots, int PrintWidthDots, int PrintLengthDots,
    int WidthOffsetDots, int LengthOffsetDots, int? LeftPins, int PrintPins, int? RightPins)
{
    /// <summary>Lesbarer Name, z. B. „29 × 90 mm gestanzt“.</summary>
    public override string ToString() => DieCut ? $"{WidthMm} × {LengthMm} mm gestanzt" : $"{WidthMm} mm endlos";
}

/// <summary>Eine Seite (ein Etikett) mit den abgelesenen Steuercodes und dem gezeichneten Druckbereich.</summary>
internal sealed class BrotherQlReferencePage
{
    /// <summary>Nummer der Seite ab 0.</summary>
    public int Index { get; init; }

    /// <summary>Befehlsmodus aus <c>ESC i a</c>; null = nicht gesendet.</summary>
    public int? CommandMode { get; set; }

    /// <summary>Die zehn Bytes n1 … n10 von <c>ESC i z</c>; null = nicht gesendet.</summary>
    public byte[]? PrintInformation { get; set; }

    /// <summary>Gültigkeitsbits n1.</summary>
    public int? ValidFlags => PrintInformation?[0];

    /// <summary>Medienart n2 (<c>0Ah</c> endlos, <c>0Bh</c> gestanzt).</summary>
    public int? MediaType => PrintInformation?[1];

    /// <summary>Breite n3 in mm.</summary>
    public int? WidthMm => PrintInformation?[2];

    /// <summary>Länge n4 in mm.</summary>
    public int? LengthMm => PrintInformation?[3];

    /// <summary>Zahl der Rasterzeilen n5 … n8 (Little-Endian).</summary>
    public long? RasterCount => PrintInformation is { } p ? p[4] | (long)p[5] << 8 | (long)p[6] << 16 | (long)p[7] << 24 : null;

    /// <summary>n9: 0 = erste Seite, 1 = weitere Seite.</summary>
    public int? StartingPage => PrintInformation?[8];

    /// <summary>n10 (fest 0).</summary>
    public int? Fixed => PrintInformation?[9];

    /// <summary>Byte von <c>ESC i M</c>; null = nicht gesendet.</summary>
    public int? VariousMode { get; set; }

    /// <summary>Byte von <c>ESC i A</c>; null = nicht gesendet.</summary>
    public int? CutEvery { get; set; }

    /// <summary>Byte von <c>ESC i K</c>; null = nicht gesendet.</summary>
    public int? ExpandedMode { get; set; }

    /// <summary>Rand aus <c>ESC i d</c> in Punkten; null = nicht gesendet.</summary>
    public int? Margin { get; set; }

    /// <summary>Das zugeordnete Medium; null = unbekannt.</summary>
    public BrotherQlReferenceMedium? Medium { get; set; }

    /// <summary>Zahl der empfangenen Rasterzeilen.</summary>
    public int RasterLines { get; set; }

    /// <summary>Abschluss der Seite: <c>0Ch</c> (weitere Seite folgt) oder <c>1Ah</c> (letzte Seite); null = fehlt.</summary>
    public byte? End { get; set; }

    /// <summary>Der Druckbereich (Breite = Nadeln des Druckbereichs, Höhe = Rasterzeilen); null = Medium unbekannt.</summary>
    public IndependentCanvas? Canvas { get; set; }

    /// <summary>Automatischer Schnitt (Bit 7 von <c>ESC i M</c> = <c>40h</c>)?</summary>
    public bool AutoCut => VariousMode is { } m && (m & 0x40) != 0;

    /// <summary>Schnitt am Ende (Bit 4 von <c>ESC i K</c> = <c>08h</c>; ohne Befehl laut Referenz an).</summary>
    public bool CutAtEnd => ExpandedMode is not { } k || (k & 0x08) != 0;
}

/// <summary>Was der Leser aus einem Datenstrom abliest.</summary>
internal sealed class BrotherQlReference
{
    /// <summary>Probleme: unbekannte Befehle, fehlende Pflichtbefehle, Zweifelsfälle, Bereichsüberschreitungen.</summary>
    public List<string> Problems { get; } = [];

    /// <summary>Zahl der <c>00h</c> (Invalidate) am Anfang.</summary>
    public int InvalidateBytes { get; set; }

    /// <summary>Folgte darauf <c>ESC @</c>?</summary>
    public bool Initialized { get; set; }

    /// <summary>Die Seiten in der Reihenfolge des Stroms.</summary>
    public List<BrotherQlReferencePage> Pages { get; } = [];

    /// <summary>
    /// Seiten, nach denen geschnitten wird (1-basiert): mit Auto-Schnitt nach je n Seiten (<c>ESC i A</c>, Zähler über den
    /// ganzen Auftrag), mit „Schnitt am Ende“ nach der letzten Seite (Einstellungen der jeweiligen Seite).
    /// </summary>
    public IReadOnlyList<int> CutPositions()
    {
        var cuts = new SortedSet<int>();
        for (int i = 0; i < Pages.Count; i++)
        {
            var page = Pages[i];
            if (page.AutoCut && (i + 1) % Math.Max(1, page.CutEvery ?? 1) == 0) cuts.Add(i + 1);
        }
        if (Pages.Count > 0 && Pages[^1].CutAtEnd) cuts.Add(Pages.Count);
        return [.. cuts];
    }
}

/// <summary>
/// Unabhängiger Prüf-Leser für Brother QL-Raster (Spezifikation 0.3 §4.7, §7 C3). Geschrieben allein nach der öffentlichen
/// „Raster Command Reference QL-800/810W/820NWB“, Version 1.01 (Brother), und §4/§7 der Spezifikation 0.3; Abschnitte und
/// Seiten stehen an den Stellen im Code. Nutzt keinen Code von Plakette (weder Erzeuger noch Medientabelle noch
/// <c>Units</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Aufbau (Referenz §2.1):</b> einmal Invalidate (400 × <c>00h</c>) und <c>ESC @</c>; je Seite die Steuercodes
/// (<c>ESC i a</c>, <c>ESC i !</c>, <c>ESC i z</c>, <c>ESC i M</c>, <c>ESC i A</c>, <c>ESC i K</c>, <c>ESC i d</c>), dann
/// die Rasterzeilen (<c>g 00h 5Ah</c> + 90 Byte), dann <c>0Ch</c> bzw. nach der letzten Seite <c>1Ah</c>. <c>Z</c>,
/// <c>M</c> (Kompression) und <c>w</c> (zwei Farben) sind Probleme: Der QL-800 kennt <c>Z</c> und Kompression nicht
/// (Referenz S. 31 und S. 33), zwei Farben bildet der Leser nicht nach.
/// </para>
/// <para>
/// <b>Bildrichtung (eigene Herleitung aus §2.3.2 und §2.3.5):</b> In der Abbildung der Nadeln (S. 19) läuft das Band nach
/// links aus dem Drucker, Rasterzeile 1 liegt am vorderen Rand; das erste Byte einer Zeile liegt am Ende mit den Nadeln
/// des rechten Randes, das letzte Byte am Ende mit den Nadeln des linken Randes; je Byte kommt das höchstwertige Bit
/// zuerst (S. 18). Dieselbe Lage zeigt die Seitengröße im Querformat (S. 13): oben der Breitenversatz, links der
/// Längenversatz. Im Hochformat derselben Seite (Vorschub nach oben, Schrift im Druckbereich lesbar) liegt der vordere
/// Rand oben und die Seite des ersten Bytes rechts. Für das Etikett, wie man es liest (x nach rechts, y nach unten), heißt
/// das: Rasterzeile k ist Zeile y = k, und Bit i einer Zeile (0 = höchstwertiges Bit des ersten Bytes) ist nach den
/// rechten Randnadeln der Punkt x = Druckbreite − 1 − (i − rechte Randnadeln). Die Zeile ist also gegenüber der
/// Leserichtung gespiegelt. Ob die Abbildungen von der bedruckten Seite aus gezeichnet sind, sagt die Referenz nicht;
/// das bleibt ein Hardware-Prüfpunkt (Spiegelung).
/// </para>
/// <para>
/// <b>Druckbereich:</b> Die gezeichnete Fläche ist der Druckbereich des Mediums: so breit wie seine Nadeln, so lang wie
/// die gesendeten Rasterzeilen (gestanzt: genau die Länge des Druckbereichs, Rasterzeile 0 beginnt nach dem
/// Längenversatz). Schwarze Punkte auf Randnadeln sind ein Problem. Das Medium ergibt sich aus n2 … n4 von
/// <c>ESC i z</c>.
/// </para>
/// <para>
/// <b>Länge bei Endlosband (gewählte Lesart, Entscheidung des Koordinators beim Zusammenführen von C3):</b> §2.3.2 (a)
/// rechnet die Länge als Druckbereich plus zweimal den Längenversatz, und der Längenversatz verweist bei Endlosband auf
/// den Vorschub aus §2.3.3 (<c>ESC i d</c>). Die Seite ist also so lang wie die Rasterzeilen plus zweimal der Rand; für
/// die Grenzen aus §2.3.4 (12,7 … 1 000 mm) zählt diese Länge. Ob der Drucker den Rand wirklich vor und nach dem Bild
/// vorschiebt, ist ein Hardware-Prüfpunkt.
/// </para>
/// </remarks>
internal static class BrotherQlReferenceReader
{
    private const byte Esc = 0x1B;

    /// <summary>Gesamtzahl der Nadeln des Kopfes (Referenz §2.3.5).</summary>
    public const int TotalPins = 720;

    /// <summary>Bytes je Rasterzeile ohne Kompression (Referenz S. 30, <c>g</c>: n = 90).</summary>
    public const int BytesPerLine = 90;

    /// <summary>Länge des Invalidate (Referenz §2.1: 400 Byte).</summary>
    public const int InvalidateLength = 400;

    /// <summary>Kleinster und größter Rand bei Endlosband in Punkten (Referenz §2.3.3).</summary>
    public const int MinContinuousMargin = 35, MaxContinuousMargin = 1500;

    /// <summary>Kürzeste und längste Seite bei Endlosband in Punkten (Referenz §2.3.4: 12,7 mm bzw. 1 000 mm).</summary>
    public const int MinContinuousLength = 150, MaxContinuousLength = 11811;

    /// <summary>
    /// Die Medien der Referenz bei 300 dpi (§2.3.2 Spalten 1 – 6, §2.3.5 Nadeln). Runde Etiketten fehlen (nicht
    /// nachgebildet). 62 × 60 und 62 × 75 mm stehen in §2.3.2, aber nicht in der Nadeltabelle von §2.3.5.
    /// </summary>
    public static IReadOnlyList<BrotherQlReferenceMedium> Media { get; } =
    [
        // Endlosband: Breite, Punkte, Druckbreite, Breitenversatz; Nadeln links, Druckbereich, rechts
        new(false, 12, 0, 142, 0, 106, 0, 18, 0, 585, 106, 29),
        new(false, 29, 0, 342, 0, 306, 0, 18, 0, 408, 306, 6),
        new(false, 38, 0, 449, 0, 413, 0, 18, 0, 295, 413, 12),
        new(false, 50, 0, 590, 0, 554, 0, 18, 0, 154, 554, 12),
        new(false, 54, 0, 636, 0, 590, 0, 23, 0, 130, 590, 0),
        new(false, 62, 0, 732, 0, 696, 0, 18, 0, 12, 696, 12),
        // gestanzte Etiketten: Breite × Länge, Punkte, Druckbereich, Versätze; Nadeln
        new(true, 17, 54, 201, 636, 165, 566, 18, 35, 555, 165, 0),
        new(true, 17, 87, 201, 1026, 165, 956, 18, 35, 555, 165, 0),
        new(true, 23, 23, 272, 272, 236, 202, 18, 35, 442, 236, 42),
        new(true, 29, 42, 342, 495, 306, 425, 18, 35, 408, 306, 6),
        new(true, 29, 90, 342, 1061, 306, 991, 18, 35, 408, 306, 6),
        new(true, 38, 90, 449, 1061, 413, 991, 18, 35, 295, 413, 12),
        new(true, 39, 48, 461, 565, 425, 495, 18, 35, 289, 425, 6),
        new(true, 52, 29, 614, 341, 578, 271, 18, 35, 142, 578, 0),
        new(true, 54, 29, 638, 341, 602, 271, 18, 35, 59, 602, 59),
        new(true, 60, 86, 708, 1024, 672, 954, 18, 35, 24, 672, 24),
        new(true, 62, 29, 732, 341, 696, 271, 18, 35, 12, 696, 12),
        new(true, 62, 60, 732, 716, 696, 645, 18, 35, null, 696, null),
        new(true, 62, 75, 732, 891, 696, 820, 18, 35, null, 696, null),
        new(true, 62, 100, 732, 1179, 696, 1109, 18, 35, 12, 696, 12),
    ];

    /// <summary>Das Medium mit dieser Art und diesem Nennmaß (Endlosband: Länge 0); null = nicht in der Referenz.</summary>
    public static BrotherQlReferenceMedium? Find(bool dieCut, int widthMm, int lengthMm) =>
        Media.FirstOrDefault(m => m.DieCut == dieCut && m.WidthMm == widthMm && (!dieCut || m.LengthMm == lengthMm));

    /// <summary>Liest den Datenstrom <paramref name="data"/>.</summary>
    public static BrotherQlReference Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var state = new State(data);
        state.Run();
        return state.Result;
    }

    private sealed class State(byte[] data)
    {
        private int _pos;
        private BrotherQlReferencePage? _page;
        private bool _ended;

        /// <summary>Wurde das Medium der laufenden Seite schon bestimmt (<see cref="Prepare"/>)?</summary>
        private bool _prepared;

        /// <summary>Die Rasterzeilen der laufenden Seite im Druckbereich (Länge = Nadeln des Druckbereichs).</summary>
        private readonly List<bool[]> _rows = [];

        public BrotherQlReference Result { get; } = new();

        public void Run()
        {
            // Referenz §2.1 (1): Invalidate und Initialize genau einmal am Anfang
            while (_pos < data.Length && data[_pos] == 0x00) _pos++;
            Result.InvalidateBytes = _pos;
            if (_pos != InvalidateLength) Problem($"Invalidate mit {_pos} statt {InvalidateLength} Byte 00h");
            if (_pos + 1 < data.Length && data[_pos] == Esc && data[_pos + 1] == (byte)'@')
            {
                Result.Initialized = true;
                _pos += 2;
            }
            else Problem("ESC @ (Initialize) fehlt nach dem Invalidate");

            while (_pos < data.Length && !_ended)
                if (!Step()) break;

            if (_page is not null) Problem($"Seite {_page.Index}: endet ohne 0Ch bzw. 1Ah");
            if (_ended && _pos < data.Length) Problem($"{data.Length - _pos} Byte nach 1Ah (Druck mit Vorschub, Ende des Auftrags)");
            if (!_ended && Result.Pages.Count > 0 && _page is null) Problem("Letzte Seite endet mit 0Ch statt 1Ah");
            if (Result.Pages.Count == 0) Problem("Keine Seite");
        }

        /// <summary>Ein Befehl; false = nicht weiterlesbar (Länge unbekannt).</summary>
        private bool Step()
        {
            byte b = data[_pos];
            switch (b)
            {
                case Esc:
                    return Escape();
                case (byte)'g':
                    return Raster();
                case 0x0C:
                case 0x1A:
                    EndPage(b);
                    return true;
                case (byte)'Z':
                    // Referenz S. 31: der QL-800 kennt Zero raster graphics nicht
                    EnsurePrepared(Page());
                    Page().RasterLines++;
                    _rows.Add([]);
                    Problem($"Seite {Page().Index}: Z (leere Rasterzeile) – der QL-800 kennt den Befehl nicht");
                    _pos++;
                    return true;
                case (byte)'M':
                    // Referenz S. 33: der QL-800 kann keine Kompression
                    Problem($"Seite {Page().Index}: M {Byte(_pos + 1)} (Kompression) – der QL-800 kann keine Kompression");
                    _pos += 2;
                    return true;
                case (byte)'w':
                    Problem($"Seite {Page().Index}: w (zwei Farben) wird nicht nachgebildet");
                    if (_pos + 2 >= data.Length) return false;
                    _pos += 3 + data[_pos + 2];
                    EnsurePrepared(Page());
                    Page().RasterLines++;
                    _rows.Add([]);
                    return true;
                case 0x00:
                    Problem($"00h (Invalidate) an Byte {_pos}, nicht am Anfang");
                    _pos++;
                    return true;
                default:
                    Problem($"Unbekanntes Byte {b:X2}h an Stelle {_pos}; Rest nicht lesbar");
                    return false;
            }
        }

        private bool Escape()
        {
            if (_pos + 1 >= data.Length)
            {
                Problem("ESC am Ende der Daten");
                return false;
            }
            if (data[_pos + 1] == (byte)'@')
            {
                Problem($"ESC @ an Stelle {_pos}, nicht am Anfang");
                _pos += 2;
                return true;
            }
            if (data[_pos + 1] != (byte)'i' || _pos + 2 >= data.Length)
            {
                Problem($"ESC {Byte(_pos + 1)} an Stelle {_pos} unbekannt; Rest nicht lesbar");
                return false;
            }
            byte command = data[_pos + 2];
            int length = command switch
            {
                (byte)'a' or (byte)'!' or (byte)'M' or (byte)'A' or (byte)'K' => 1,
                (byte)'d' => 2,
                (byte)'z' => 10,
                (byte)'S' => 0,
                _ => -1,
            };
            if (length < 0)
            {
                Problem($"ESC i {Byte(_pos + 2)} an Stelle {_pos} unbekannt; Rest nicht lesbar");
                return false;
            }
            if (_pos + 3 + length > data.Length)
            {
                Problem($"ESC i {(char)command} an Stelle {_pos}: Parameter abgeschnitten");
                return false;
            }
            var parameters = data.AsSpan(_pos + 3, length);
            _pos += 3 + length;
            if (command == (byte)'S')
            {
                Problem("ESC i S (Statusabfrage) in den Druckdaten");
                return true;
            }
            var page = Page();
            // Referenz §2.1 (2): Steuercodes stehen am Anfang jeder Seite, vor den Rasterdaten
            if (page.RasterLines > 0) Problem($"Seite {page.Index}: ESC i {(char)command} nach den Rasterdaten");
            switch (command)
            {
                case (byte)'a':
                    // S. 29: 1 = Rastermodus (muss gewählt sein)
                    page.CommandMode = parameters[0];
                    if (parameters[0] != 1) Problem($"Seite {page.Index}: ESC i a {parameters[0]} statt 1 (Rastermodus)");
                    break;
                case (byte)'!':
                    // S. 30: 0 = Statusmeldungen, 1 = keine
                    if (parameters[0] > 1) Problem($"Seite {page.Index}: ESC i ! {parameters[0]} unbekannt");
                    break;
                case (byte)'z':
                    page.PrintInformation = parameters.ToArray();
                    break;
                case (byte)'M':
                    // S. 35: nur Bit 7 (40h) ist belegt
                    page.VariousMode = parameters[0];
                    if ((parameters[0] & ~0x40) != 0) Problem($"Seite {page.Index}: ESC i M {parameters[0]:X2}h setzt unbelegte Bits");
                    break;
                case (byte)'A':
                    // S. 34: 1 … 255
                    page.CutEvery = parameters[0];
                    if (parameters[0] == 0) Problem($"Seite {page.Index}: ESC i A 0 (erlaubt 1 … 255)");
                    break;
                case (byte)'K':
                    // S. 35: Bit 1 (01h) zwei Farben, Bit 4 (08h) Schnitt am Ende, Bit 7 (40h) 600 dpi in Vorschubrichtung
                    page.ExpandedMode = parameters[0];
                    if ((parameters[0] & 0x01) != 0) Problem($"Seite {page.Index}: ESC i K mit zwei Farben wird nicht nachgebildet");
                    if ((parameters[0] & 0x40) != 0) Problem($"Seite {page.Index}: ESC i K mit hoher Auflösung (600 dpi) wird nicht nachgebildet");
                    if ((parameters[0] & ~0x49) != 0) Problem($"Seite {page.Index}: ESC i K {parameters[0]:X2}h setzt unbelegte Bits");
                    break;
                case (byte)'d':
                    // S. 28: Rand in Punkten = n1 + n2 · 256
                    page.Margin = parameters[0] | parameters[1] << 8;
                    break;
            }
            return true;
        }

        /// <summary>Referenz S. 30: <c>g</c>, s = 00h, n = 90 ohne Kompression, dann n Byte.</summary>
        private bool Raster()
        {
            var page = Page();
            if (_pos + 2 >= data.Length)
            {
                Problem($"Seite {page.Index}: g abgeschnitten");
                return false;
            }
            byte s = data[_pos + 1];
            int n = data[_pos + 2];
            if (s != 0) Problem($"Seite {page.Index}: g mit s = {s:X2}h statt 00h");
            if (n != BytesPerLine) Problem($"Seite {page.Index}: g mit {n} statt {BytesPerLine} Byte");
            if (_pos + 3 + n > data.Length)
            {
                Problem($"Seite {page.Index}: Rasterzeile abgeschnitten");
                return false;
            }
            var line = data.AsSpan(_pos + 3, n);
            _pos += 3 + n;
            EnsurePrepared(page);
            int y = page.RasterLines++;
            var row = new bool[page.Medium?.PrintPins ?? 0];
            _rows.Add(row);
            if (page.Medium is not { RightPins: { } right } medium || n != BytesPerLine) return true;
            int outside = 0;
            for (int i = 0; i < TotalPins; i++)
            {
                if ((line[i >> 3] & (0x80 >> (i & 7))) == 0) continue;
                int x = medium.PrintPins - 1 - (i - right);
                if (i < right || x < 0) outside++;
                else row[x] = true;
            }
            if (outside > 0) Problem($"Seite {page.Index}, Rasterzeile {y}: {outside} schwarze Punkte außerhalb des Druckbereichs");
            return true;
        }

        /// <summary>
        /// Bestimmt das Medium der Seite einmal: vor der ersten Rasterzeile gleich welcher Art (<c>g</c>, <c>Z</c>,
        /// <c>w</c>), bei einer Seite ohne Rasterzeilen am Seitenende.
        /// </summary>
        private void EnsurePrepared(BrotherQlReferencePage page)
        {
            if (_prepared) return;
            _prepared = true;
            Prepare(page);
        }

        /// <summary>Medium aus <c>ESC i z</c> bestimmen.</summary>
        private void Prepare(BrotherQlReferencePage page)
        {
            if (page.PrintInformation is not { } info)
            {
                Problem($"Seite {page.Index}: Rasterdaten ohne ESC i z (Medium unbekannt)");
                return;
            }
            // S. 32: n1 Gültigkeitsbits 02h Art, 04h Breite, 08h Länge, 40h Qualität, 80h Wiederherstellung
            int flags = info[0];
            if ((flags & ~(0x02 | 0x04 | 0x08 | 0x40 | 0x80)) != 0) Problem($"Seite {page.Index}: n1 {flags:X2}h setzt unbelegte Bits");
            if ((flags & 0x02) == 0 || (flags & 0x04) == 0) Problem($"Seite {page.Index}: n1 {flags:X2}h ohne gültige Art bzw. Breite");
            bool? dieCut = info[1] switch { 0x0A => false, 0x0B => true, _ => null };
            if (dieCut is null)
            {
                Problem($"Seite {page.Index}: Medienart n2 {info[1]:X2}h unbekannt");
                return;
            }
            if (dieCut == true && (flags & 0x08) == 0) Problem($"Seite {page.Index}: gestanztes Etikett ohne gültige Länge (n1 {flags:X2}h)");
            if (dieCut == false && info[3] != 0) Problem($"Seite {page.Index}: Endlosband mit Länge n4 = {info[3]} (Referenz: 0)");
            var medium = Find(dieCut.Value, info[2], info[3]);
            if (medium is null)
            {
                Problem($"Seite {page.Index}: Medium {info[2]} × {info[3]} mm ({(dieCut.Value ? "gestanzt" : "endlos")}) nicht in der Referenz");
                return;
            }
            if (medium.RightPins is null) Problem($"Seite {page.Index}: Nadeln für {medium} nennt die Referenz nicht (§2.3.5)");
            page.Medium = medium;
        }

        private void EndPage(byte end)
        {
            var page = Page();
            page.End = end;
            _pos++;
            Check(page);
            _rows.Clear();
            _prepared = false;
            _page = null;
            if (end == 0x1A) _ended = true;
        }

        /// <summary>Prüfungen einer abgeschlossenen Seite.</summary>
        private void Check(BrotherQlReferencePage page)
        {
            if (page.CommandMode is null) Problem($"Seite {page.Index}: ESC i a (Rastermodus) fehlt");
            if (page.PrintInformation is not { } info)
            {
                Problem($"Seite {page.Index}: ESC i z fehlt");
                return;
            }
            // auch eine Seite ohne Rasterzeilen bekommt ihr Medium, damit die Längenregeln unten greifen
            EnsurePrepared(page);
            if (page.RasterLines == 0) Problem($"Seite {page.Index}: keine Rasterzeilen");
            if (page.RasterCount != page.RasterLines)
                Problem($"Seite {page.Index}: ESC i z nennt {page.RasterCount} Rasterzeilen, gesendet {page.RasterLines}");
            int expectedStart = page.Index == 0 ? 0 : 1;
            if (info[8] != expectedStart) Problem($"Seite {page.Index}: n9 = {info[8]} statt {expectedStart}");
            if (info[9] != 0) Problem($"Seite {page.Index}: n10 = {info[9]} statt 0");
            if (page.VariousMode is null) Problem($"Seite {page.Index}: ESC i M fehlt (Auto-Schnitt ohne Angabe)");
            if (page.Margin is null) Problem($"Seite {page.Index}: ESC i d (Rand) fehlt");
            if (page.Medium is { } medium)
            {
                if (medium.DieCut)
                {
                    // §2.3.3: bei gestanzten Etiketten ist der Rand 0; §2.3.2: die Länge ist die des Druckbereichs
                    if (page.Margin is not (null or 0)) Problem($"Seite {page.Index}: Rand {page.Margin} bei gestanztem Etikett (nur 0)");
                    if (page.RasterLines != medium.PrintLengthDots)
                        Problem($"Seite {page.Index}: {page.RasterLines} Rasterzeilen statt der Länge des Druckbereichs {medium.PrintLengthDots} ({medium})");
                }
                else
                {
                    if (page.Margin is { } margin && (margin < MinContinuousMargin || margin > MaxContinuousMargin))
                        Problem($"Seite {page.Index}: Rand {margin} außerhalb von {MinContinuousMargin} … {MaxContinuousMargin} Punkten");
                    // §2.3.2 (a): Länge = Druckbereich + zweimal der Rand (gewählte Lesart, Kopf der Klasse)
                    long length = page.RasterLines + 2L * (page.Margin ?? 0);
                    if (length < MinContinuousLength || length > MaxContinuousLength)
                        Problem($"Seite {page.Index}: Länge {length} Punkte außerhalb von {MinContinuousLength} … {MaxContinuousLength} (12,7 … 1 000 mm; {page.RasterLines} Rasterzeilen und zweimal der Rand)");
                }
                var canvas = new IndependentCanvas(medium.PrintPins, _rows.Count);
                for (int y = 0; y < _rows.Count; y++)
                    for (int x = 0; x < _rows[y].Length && x < canvas.Width; x++)
                        canvas[x, y] = _rows[y][x];
                page.Canvas = canvas;
            }
        }

        /// <summary>Die laufende Seite; legt sie bei Bedarf an.</summary>
        private BrotherQlReferencePage Page()
        {
            if (_page is null)
            {
                _page = new BrotherQlReferencePage { Index = Result.Pages.Count };
                Result.Pages.Add(_page);
            }
            return _page;
        }

        private string Byte(int index) => index < data.Length ? $"{data[index]:X2}h" : "(Ende)";

        private void Problem(string text) => Result.Problems.Add(text);
    }
}
