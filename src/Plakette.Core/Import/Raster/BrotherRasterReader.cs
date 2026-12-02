// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;

namespace Plakette.Core.Import.Raster;

/// <summary>Welche Brother-Rastersprache eine Datei spricht (an den Rasterbefehlen erkannt).</summary>
internal enum BrotherRasterKind
{
    /// <summary>Noch nicht erkannt (keine Rasterzeile, kein eindeutiger Medientyp).</summary>
    Unknown,
    /// <summary>Brother QL-Raster: Rasterzeilen mit <c>g</c> bzw. <c>w</c>, 720 Nadeln.</summary>
    Ql,
    /// <summary>Brother P-touch-Raster: Rasterzeilen mit <c>G</c>, 128 Nadeln.</summary>
    Pt,
}

/// <summary>Eine gelesene Seite: die Steuerwerte, die für sie galten, und ihre entpackten Rasterzeilen.</summary>
internal sealed class BrotherRasterPage
{
    /// <summary>Nummer der Seite in der Datei (ab 1).</summary>
    public int Number { get; init; }

    /// <summary>Byte, an dem die Seite beginnt (für den Bericht).</summary>
    public long Offset { get; init; }

    /// <summary>n1 … n10 von <c>ESC i z</c>; null = nicht gesendet.</summary>
    public byte[]? PrintInfo { get; set; }

    /// <summary>Parameter von <c>ESC i M</c> (0 = nicht gesendet).</summary>
    public byte Various { get; set; }

    /// <summary>Parameter von <c>ESC i A</c>; null = nicht gesendet.</summary>
    public byte? CutEvery { get; set; }

    /// <summary>Parameter von <c>ESC i K</c>; null = nicht gesendet (der Drucker schneidet dann am Ende).</summary>
    public byte? Expanded { get; set; }

    /// <summary>Rand aus <c>ESC i d</c> in Punkten; null = nicht gesendet.</summary>
    public int? Margin { get; set; }

    /// <summary>Zweifarbdaten (<c>w</c>) kamen vor.</summary>
    public bool TwoColor { get; set; }

    /// <summary>Die Rasterzeilen, entpackt auf die volle Nadelzahl der Sprache (QL 90, P-touch 16 Bytes).</summary>
    public List<byte[]> Lines { get; } = [];

    /// <summary>Rasterzeilen, die über die Höchstzahl hinausgingen und nicht gelesen wurden.</summary>
    public int DroppedLines { get; set; }

    /// <summary>Die Seite endete mit einem Druckbefehl (<c>0Ch</c> bzw. <c>1Ah</c>).</summary>
    public bool Ended { get; set; }

    /// <summary>
    /// Leere Rasterzeilen (<c>Z</c>), die kamen, bevor die Sprache feststand (ihre Länge hängt von der Sprache ab); sie
    /// werden vor die übrigen Zeilen gesetzt, sobald die Sprache erkannt ist.
    /// </summary>
    public long PendingBlankLines { get; set; }
}

/// <summary>
/// Zerlegt Brother-Rasterdaten (QL-800/810W/820NWB und PT-E550W/P750W/P710BT) in Seiten. Nur lesen: kein Befehl wird
/// ausgeführt oder an einen Drucker gesendet. Quellen: Brother, „Software Developer's Manual – Raster Command Reference
/// QL-800/810W/820NWB“, Version 1.01 (im Folgenden „QL“), §2.1 „Print data overview“, §3 „Print Command List“, §4
/// „Printing Command Details“; Brother, „Software Developer's Manual – Raster Command Reference PT-E550W/P750W/P710BT“,
/// Version 1.02 (im Folgenden „PT“), dieselben Abschnitte.
/// </summary>
/// <remarks>
/// <para>Befehle (QL §3, PT §3), mit ihrer Länge laut §4:</para>
/// <list type="bullet">
/// <item><c>00h</c> Invalidate (übersprungen), <c>ESC @</c> Initialize, <c>ESC i S</c> Statusabfrage – ohne Parameter.</item>
/// <item><c>ESC i a n</c> Befehlsmodus (1 = Raster; 0 = ESC/P, 3 = P-touch Template werden nicht gelesen),
/// <c>ESC i ! n</c> Statusmeldungen, <c>ESC i M n</c>, <c>ESC i A n</c>, <c>ESC i K n</c> – je ein Byte.</item>
/// <item><c>ESC i d n1 n2</c> Rand in Punkten (n1 + n2·256), <c>ESC i z n1 … n10</c> Druckinformation, <c>M n</c>
/// Kompression (0 keine, 2 TIFF/PackBits).</item>
/// <item>Rasterzeilen: QL <c>g s n d1 … dn</c> (s = 00h), QL zweifarbig <c>w c n d1 … dn</c> (c = 1 erste, 2 zweite Farbe;
/// QL §4 „ESC i z“: ein Paar <c>w 01h</c>/<c>w 02h</c> ist eine Rasterzeile), PT <c>G n1 n2 d1 … dk</c>
/// (k = n1 + n2·256), <c>Z</c> leere Zeile.</item>
/// <item><c>0Ch</c> Druckbefehl (Seitenende), <c>1Ah</c> Druckbefehl mit Vorschub (Ende der letzten Seite).</item>
/// </list>
/// <para>
/// Entpacken (QL §4 „M“, PT §4 „M“): mit TIFF ist jede Zeile nach dem Entpacken so lang wie alle Nadeln (90 bzw. 16 Bytes);
/// ohne Kompression beginnen die Daten ebenfalls bei Nadel 0 und der Rest ist 0 (PT §4 „G“: was nicht bis zum Ende reicht,
/// wird mit 0 gefüllt, was darüber hinausgeht, abgeschnitten). PackBits: Zahl n ≥ 0 = n + 1 verschiedene Bytes, n &lt; 0 =
/// das folgende Byte 1 − n mal (−128 ist in PackBits ein Leerbefehl).
/// </para>
/// <para>
/// Unbekannte Befehle (z. B. die internen Befehle der Treiber, PT §2.2.3 Nr. 4 „Job ID setting commands“) haben keine
/// bekannte Länge: Der Leser meldet sie und setzt am nächsten bekannten <c>ESC</c>-Befehl wieder auf. Ist das der Anfang
/// einer neuen Seite (<c>ESC @</c>, <c>ESC i a</c>, <c>ESC i z</c>), wird die laufende Seite vorher geschlossen – ihr
/// Druckbefehl lag im übersprungenen Teil.
/// </para>
/// <para>
/// Sprache: <c>g</c>/<c>w</c> sind QL, <c>G</c> ist P-touch, und <c>ESC i z</c> mit gültigem Medientyp (n1 Bit 02h, QL §4)
/// verrät QL. Eine leere Zeile <c>Z</c> gibt es in beiden; kommt sie vor der Sprache, wird sie gezählt und erst eingesetzt,
/// wenn die Sprache feststeht (am Dateiende ohne Hinweis: P-touch).
/// </para>
/// <para>
/// Bericht: höchstens <see cref="CappedReport.MaxEntries"/> Einträge; Hinweise, die sich je Zeile wiederholen können
/// (Kompression, Parameter, fremde und zu lange Rasterzeilen), stehen je Seite einmal, dazu „repeated“ mit der Anzahl.
/// </para>
/// </remarks>
internal sealed class BrotherRasterReader
{
    private const byte Esc = 0x1B;

    /// <summary>Bytes einer QL-Rasterzeile (QL §2.3.5: 720 Nadeln).</summary>
    public const int QlLineBytes = 90;

    /// <summary>Bytes einer P-touch-Rasterzeile (PT §2.3.5: 128 Nadeln).</summary>
    public const int PtLineBytes = 16;

    /// <summary>
    /// Höchstzahl der Rasterzeilen einer QL-Seite: 1 000 mm Endlosband (QL §2.3.4) mit doppelter Auflösung in
    /// Vorschubrichtung (QL §4 „ESC i K“ Bit 7, 600 dpi) und Rand.
    /// </summary>
    public const int MaxQlLines = 24_000;

    /// <summary>Höchstzahl der Rasterzeilen einer P-touch-Seite: 1 000 mm (PT §2.3.4) mit 360 dpi in Bandrichtung.</summary>
    public const int MaxPtLines = 14_200;

    /// <summary>Höchstzahl der Seiten, die gelesen werden.</summary>
    public const int MaxPages = 500;

    /// <summary>Höchste Summe der entpackten Rasterbytes aller gelesenen Seiten (Schutz vor Bomben aus <c>Z</c>-Zeilen).</summary>
    public const long MaxRasterBytes = 128L * 1024 * 1024;

    private readonly byte[] _data;
    private readonly CultureInfo _culture;
    private readonly CappedReport _report;
    private readonly CancellationToken _cancellationToken;
    private readonly List<BrotherRasterPage> _pages = [];
    private readonly List<Repeat> _repeats = [];
    private long _rasterBytes;
    private bool _rasterLimit;
    private bool _stop;

    // Steuerwerte gelten weiter, bis ein neuer Befehl sie ändert (auch über Seitengrenzen)
    private byte[]? _printInfo;
    private byte _various;
    private byte? _cutEvery, _expanded;
    private int? _margin;
    private int _compression;
    private BrotherRasterPage? _page;
    private byte[]? _firstColor;

    /// <summary>Ein je Seite einmal gemeldeter Hinweis und wie oft er danach noch vorkam.</summary>
    private sealed class Repeat(string code, ImportOutcome outcome, string command)
    {
        public string Code { get; } = code;
        public ImportOutcome Outcome { get; } = outcome;
        public string Command { get; } = command;
        public int More { get; set; }
    }

    private BrotherRasterReader(byte[] data, CultureInfo culture, CappedReport report, CancellationToken cancellationToken)
    {
        _data = data;
        _culture = culture;
        _report = report;
        _cancellationToken = cancellationToken;
    }

    /// <summary>Die erkannte Sprache.</summary>
    public BrotherRasterKind Kind { get; private set; }

    /// <summary>Die Seiten mit mindestens einer Rasterzeile oder einem Druckbefehl, in der Reihenfolge der Datei.</summary>
    public IReadOnlyList<BrotherRasterPage> Pages => _pages;

    /// <summary>
    /// Ist das ein Kopf von Brother-Rasterdaten? Nach beliebig vielen <c>00h</c> (Invalidate) muss ein <c>ESC</c>-Befehl
    /// folgen, und im Kopf steht der Wechsel in den Rastermodus (<c>ESC i a 01h</c>) oder eine Druckinformation
    /// (<c>ESC i z</c>). Wirft nicht.
    /// </summary>
    public static bool LooksLikeRaster(ReadOnlySpan<byte> header)
    {
        int at = 0;
        while (at < header.Length && header[at] == 0) at++;
        if (at >= header.Length || header[at] != Esc) return false;
        ReadOnlySpan<byte> rasterMode = [Esc, (byte)'i', (byte)'a', 0x01];
        ReadOnlySpan<byte> printInfo = [Esc, (byte)'i', (byte)'z'];
        var rest = header[at..];
        return rest.IndexOf(rasterMode) >= 0 || rest.IndexOf(printInfo) >= 0;
    }

    /// <summary>Liest <paramref name="data"/>; was nicht gelesen wird, steht über <paramref name="report"/> im Bericht.</summary>
    public static BrotherRasterReader Read(byte[] data, CultureInfo culture, CappedReport report, CancellationToken cancellationToken)
    {
        var reader = new BrotherRasterReader(data, culture, report, cancellationToken);
        reader.Run();
        return reader;
    }

    private void Run()
    {
        var data = _data;
        int at = 0, steps = 0;
        // Endet am Dateiende oder wenn nicht weitergelesen werden kann (_stop); die laufende Seite wird danach geschlossen
        while (at < data.Length && !_stop)
        {
            if ((++steps & 0xFFF) == 0) _cancellationToken.ThrowIfCancellationRequested();
            int start = at;
            byte b = data[at];
            switch (b)
            {
                case 0x00:
                    at++;
                    break;
                case Esc:
                    if (!Escape(ref at))
                    {
                        _stop = true;
                        break;
                    }
                    break;
                case (byte)'M':
                    // QL/PT §4 „M“: Kompression 0 (keine) oder 2 (TIFF); 1 ist reserviert
                    if (!Need(at, 2, "M"))
                    {
                        _stop = true;
                        break;
                    }
                    _compression = data[at + 1];
                    if (_compression is not (0 or 2)) ReportOnce(ImportOutcome.Approximated, "compression", start, "M", Number(_compression));
                    at += 2;
                    break;
                case (byte)'g':
                    {
                        // QL §4 „g“: s (00h), n, n Bytes
                        if (!Need(at, 3, "g"))
                        {
                            _stop = true;
                            break;
                        }
                        int n = data[at + 2];
                        if (!Need(at, 3 + n, "g"))
                        {
                            _stop = true;
                            break;
                        }
                        if (data[at + 1] != 0) ReportOnce(ImportOutcome.Approximated, "rasterParameter", start, "g", Hex(data[at + 1]));
                        Line(BrotherRasterKind.Ql, data.AsSpan(at + 3, n), start, "g");
                        at += 3 + n;
                        break;
                    }
                case (byte)'w':
                    {
                        // QL §4 „w“: Farbe (1 erste, 2 zweite), n, n Bytes; das Paar ist eine Rasterzeile
                        if (!Need(at, 3, "w"))
                        {
                            _stop = true;
                            break;
                        }
                        int color = data[at + 1], n = data[at + 2];
                        if (!Need(at, 3 + n, "w"))
                        {
                            _stop = true;
                            break;
                        }
                        TwoColorLine(color, data.AsSpan(at + 3, n), start);
                        at += 3 + n;
                        break;
                    }
                case (byte)'G':
                    {
                        // PT §4 „G“: n1 n2 (k = n1 + n2·256), k Bytes
                        if (!Need(at, 3, "G"))
                        {
                            _stop = true;
                            break;
                        }
                        int k = data[at + 1] | data[at + 2] << 8;
                        if (!Need(at, 3 + k, "G"))
                        {
                            _stop = true;
                            break;
                        }
                        Line(BrotherRasterKind.Pt, data.AsSpan(at + 3, k), start, "G");
                        at += 3 + k;
                        break;
                    }
                case (byte)'Z':
                    // QL/PT §4 „Z“: eine leere Rasterzeile; vor der Sprache nur gezählt (Länge noch offen)
                    if (Kind == BrotherRasterKind.Unknown)
                    {
                        if (Page(start) is { } blankPage) blankPage.PendingBlankLines++;
                    }
                    else Line(Kind, [], start, "Z");
                    at++;
                    break;
                case 0x0C:
                case 0x1A:
                    EndPage(start);
                    at++;
                    break;
                default:
                    if (!Unknown(ref at, Hex(b)))
                    {
                        _stop = true;
                        break;
                    }
                    break;
            }
        }
        if (_firstColor is not null && !_stop) FlushColor((int)(_page?.Offset ?? 0));
        if (_page is not null)
        {
            // Nach einer Grenze ist das fehlende Seitenende schon erklärt
            if (!_stop) Report(ImportOutcome.Approximated, "noEnd", PageWhere(_page));
            Close();
        }
        FlushRepeats();
        // Nur leere Zeilen und kein Hinweis auf die Sprache: P-touch (wie bisher bei einer Datei nur aus Z)
        if (Kind == BrotherRasterKind.Unknown && _pages.Any(p => p.PendingBlankLines > 0)) SetKind(BrotherRasterKind.Pt);
    }

    /// <summary>Die Sprache steht fest: die vorher gezählten leeren Zeilen jetzt als Zeilen einsetzen (vor den übrigen).</summary>
    private void SetKind(BrotherRasterKind kind)
    {
        Kind = kind;
        foreach (var page in _pages) AddPendingBlankLines(page);
        if (_page is not null) AddPendingBlankLines(_page);
    }

    private void AddPendingBlankLines(BrotherRasterPage page)
    {
        long pending = page.PendingBlankLines;
        if (pending == 0) return;
        page.PendingBlankLines = 0;
        // Vor der Sprache kann keine andere Zeile auf der Seite stehen: die leeren Zeilen stehen also vorn
        int length = Kind == BrotherRasterKind.Ql ? QlLineBytes : PtLineBytes;
        int max = Kind == BrotherRasterKind.Ql ? MaxQlLines : MaxPtLines;
        for (long i = 0; i < pending; i++)
        {
            if (page.Lines.Count >= max)
            {
                page.DroppedLines += (int)Math.Min(int.MaxValue - page.DroppedLines, pending - i);
                return;
            }
            if (!CountRasterBytes(length, (int)page.Offset, "Z")) return;
            page.Lines.Add(new byte[length]);
        }
    }

    /// <summary>Zählt <paramref name="length"/> entpackte Bytes; über <see cref="MaxRasterBytes"/> gemeldet, Lesen endet.</summary>
    private bool CountRasterBytes(int length, int start, string name)
    {
        if (_rasterBytes + length > MaxRasterBytes)
        {
            if (!_rasterLimit) ReportAt(ImportOutcome.Missing, "limit.raster", start, name, Number(MaxRasterBytes / (1024 * 1024)));
            _rasterLimit = true;
            _stop = true;
            return false;
        }
        _rasterBytes += length;
        return true;
    }

    /// <summary>Ein Befehl mit <c>ESC</c>; false = nicht weiterlesen.</summary>
    private bool Escape(ref int at)
    {
        var data = _data;
        int start = at;
        if (!Need(at, 2, "ESC")) return false;
        if (data[at + 1] == (byte)'@')
        {
            at += 2;
            return true;
        }
        if (data[at + 1] != (byte)'i')
            return Unknown(ref at, "ESC " + Printable(data[at + 1]));
        if (!Need(at, 3, "ESC i")) return false;
        byte command = data[at + 2];
        string name = "ESC i " + Printable(command);
        switch (command)
        {
            case (byte)'S':
                at += 3;
                return true;
            case (byte)'a':
                if (!Need(at, 4, name)) return false;
                if (data[at + 3] != 1)
                {
                    // QL/PT §4 „ESC i a“: nur der Rastermodus (1) ist Rasterdaten; ESC/P (0) und P-touch Template (3) nicht
                    ReportAt(ImportOutcome.Missing, "mode", start, name, Number(data[at + 3]));
                    return false;
                }
                at += 4;
                return true;
            case (byte)'!':
                if (!Need(at, 4, name)) return false;
                at += 4;
                return true;
            case (byte)'M':
                if (!Need(at, 4, name)) return false;
                _various = data[at + 3];
                at += 4;
                return true;
            case (byte)'A':
                if (!Need(at, 4, name)) return false;
                _cutEvery = data[at + 3];
                at += 4;
                return true;
            case (byte)'K':
                if (!Need(at, 4, name)) return false;
                _expanded = data[at + 3];
                at += 4;
                return true;
            case (byte)'d':
                if (!Need(at, 5, name)) return false;
                _margin = data[at + 3] | data[at + 4] << 8;
                at += 5;
                return true;
            case (byte)'z':
                if (!Need(at, 13, name)) return false;
                _printInfo = data.AsSpan(at + 3, 10).ToArray();
                if (Kind == BrotherRasterKind.Unknown && (_printInfo[0] & 0x02) != 0)
                {
                    // QL §4 „ESC i z“: Medientyp 0Ah/0Bh; PT §4: 00h, 01h, 03h, 11h, 17h, FFh
                    if (_printInfo[1] is 0x0A or 0x0B) SetKind(BrotherRasterKind.Ql);
                }
                at += 13;
                return true;
            default:
                return Unknown(ref at, name);
        }
    }

    /// <summary>
    /// Ein unbekannter Befehl: melden und am nächsten bekannten <c>ESC</c>-Befehl wieder aufsetzen; false = keiner mehr
    /// (der Rest der Datei wird nicht gelesen).
    /// </summary>
    private bool Unknown(ref int at, string name)
    {
        int start = at;
        int next = -1;
        for (int i = at + 1; i + 1 < _data.Length; i++)
        {
            if (_data[i] != Esc) continue;
            if (_data[i + 1] == (byte)'@' || i + 2 < _data.Length && _data[i + 1] == (byte)'i' && "SaMAKdz!"u8.Contains(_data[i + 2]))
            {
                next = i;
                break;
            }
        }
        int skipped = (next < 0 ? _data.Length : next) - start;
        ReportAt(ImportOutcome.Missing, "unknown", start, name, name, Number(skipped));
        if (next < 0) return false;
        if (_page is not null && (_data[next + 1] == (byte)'@' || _data[next + 2] is (byte)'a' or (byte)'z'))
        {
            // Der Neubeginn einer Seite (ESC @, ESC i a, ESC i z) nach dem übersprungenen Teil: Dort lag auch der Druckbefehl
            // der laufenden Seite – sie wird geschlossen, statt die Zeilen der nächsten Seite anzuhängen
            if (_firstColor is not null) FlushColor(start);
            Report(ImportOutcome.Approximated, "noEnd", PageWhere(_page));
            Close();
        }
        at = next;
        return true;
    }

    /// <summary>Gibt es ab <paramref name="at"/> noch <paramref name="count"/> Bytes? Sonst gemeldet (Datei endet mitten im Befehl).</summary>
    private bool Need(int at, int count, string name)
    {
        if (at + (long)count <= _data.Length) return true;
        ReportAt(ImportOutcome.Missing, "truncated", at, name, name);
        if (_firstColor is not null) FlushColor(at);
        if (_page is not null) Close();
        return false;
    }

    /// <summary>
    /// Eine Rasterzeile der Sprache <paramref name="kind"/>: gepackt oder nicht nach dem Kompressionsmodus, oder schon
    /// entpackt (<paramref name="ready"/>).
    /// </summary>
    private void Line(BrotherRasterKind kind, ReadOnlySpan<byte> raw, int start, string name, byte[]? ready = null)
    {
        if (Kind == BrotherRasterKind.Unknown) SetKind(kind);
        if (kind != Kind)
        {
            // Rasterzeilen der anderen Sprache in derselben Datei: nicht lesbar zusammen
            ReportOnce(ImportOutcome.Missing, "mixed", start, name, name);
            return;
        }
        if (Page(start) is not { } page) return;
        int length = Kind == BrotherRasterKind.Ql ? QlLineBytes : PtLineBytes;
        int max = Kind == BrotherRasterKind.Ql ? MaxQlLines : MaxPtLines;
        if (page.Lines.Count >= max)
        {
            page.DroppedLines++;
            return;
        }
        if (!CountRasterBytes(length, start, name)) return;
        page.Lines.Add(ready ?? Decode(raw, length, start, name));
    }

    /// <summary>
    /// Eine Rasterzeile auf <paramref name="length"/> Bytes, gepackt oder nicht nach dem Kompressionsmodus. Ist sie länger
    /// als die Nadeln des Kopfes (z. B. 162 Bytes eines breiteren Modells), wird der Rest abgeschnitten und gemeldet.
    /// </summary>
    private byte[] Decode(ReadOnlySpan<byte> raw, int length, int start, string name)
    {
        byte[] line;
        int total;
        if (_compression == 2) line = Unpack(raw, length, out total);
        else
        {
            line = Fill(raw, length);
            total = raw.Length;
        }
        if (total > length) ReportOnce(ImportOutcome.Approximated, "line.long", start, name, Number(total), Number(length));
        return line;
    }

    /// <summary>QL §4 „w“: erste Farbe (Schwarz) und zweite Farbe (Rot) einer Zeile; beide werden schwarz.</summary>
    private void TwoColorLine(int color, ReadOnlySpan<byte> raw, int start)
    {
        if (Kind == BrotherRasterKind.Unknown) SetKind(BrotherRasterKind.Ql);
        if (Kind != BrotherRasterKind.Ql)
        {
            ReportOnce(ImportOutcome.Missing, "mixed", start, "w", "w");
            return;
        }
        var bits = Decode(raw, QlLineBytes, start, "w");
        if (color != 2)
        {
            // Erste Farbe; eine erste Farbe ohne zweite davor ist eine eigene Zeile
            if (_firstColor is not null) FlushColor(start);
            _firstColor = bits;
            return;
        }
        var line = _firstColor ?? new byte[QlLineBytes];
        for (int i = 0; i < line.Length; i++) line[i] |= bits[i];
        _firstColor = null;
        AddColorLine(line, start);
    }

    /// <summary>Eine erste Farbe ohne zweite als Zeile übernehmen.</summary>
    private void FlushColor(int start)
    {
        var line = _firstColor!;
        _firstColor = null;
        AddColorLine(line, start);
    }

    private void AddColorLine(byte[] line, int start)
    {
        if (Page(start) is { } page) page.TwoColor = true;
        Line(BrotherRasterKind.Ql, [], start, "w", line);
    }

    /// <summary>Die laufende Seite (eine neue beginnt mit der ersten Rasterzeile nach einem Druckbefehl).</summary>
    /// <remarks>Nach <see cref="MaxPages"/> Seiten: null, gemeldet, der Rest der Datei wird nicht gelesen.</remarks>
    private BrotherRasterPage? Page(int start)
    {
        if (_page is not null) return _page;
        if (_stop) return null;
        if (_pages.Count >= MaxPages)
        {
            Report(ImportOutcome.Missing, "limit.pages", null, Number(MaxPages));
            _stop = true;
            return null;
        }
        return _page = new BrotherRasterPage { Number = _pages.Count + 1, Offset = start };
    }

    /// <summary>Druckbefehl: die laufende Seite ist fertig (eine Seite ohne Rasterzeile zählt mit, wenn sie Steuerwerte hat).</summary>
    private void EndPage(int start)
    {
        if (_firstColor is not null) FlushColor(start);
        if (Page(start) is not { } page) return;
        page.Ended = true;
        Close();
    }

    private void Close()
    {
        // Wiederholte Hinweise der Seite zusammengefasst, solange die Seite noch läuft (Ort = Seite)
        FlushRepeats();
        var page = _page!;
        page.PrintInfo = _printInfo;
        page.Various = _various;
        page.CutEvery = _cutEvery;
        page.Expanded = _expanded;
        page.Margin = _margin;
        _pages.Add(page);
        _page = null;
    }

    /// <summary>PackBits entpacken auf genau <paramref name="length"/> Bytes (Überschuss abgeschnitten, Rest 0).</summary>
    internal static byte[] Unpack(ReadOnlySpan<byte> packed, int length) => Unpack(packed, length, out _);

    /// <summary>
    /// PackBits entpacken auf genau <paramref name="length"/> Bytes (Überschuss abgeschnitten, Rest 0);
    /// <paramref name="total"/> = Länge der ganzen entpackten Zeile.
    /// </summary>
    internal static byte[] Unpack(ReadOnlySpan<byte> packed, int length, out int total)
    {
        var line = new byte[length];
        int at = 0, o = 0;
        total = 0;
        while (at < packed.Length)
        {
            int n = (sbyte)packed[at++];
            if (n >= 0)
            {
                int count = Math.Min(n + 1, packed.Length - at);
                for (int i = 0; i < count && o < length; i++) line[o++] = packed[at + i];
                at += count;
                total += count;
            }
            else if (n != -128)
            {
                if (at >= packed.Length) break;
                byte value = packed[at++];
                for (int i = 0; i < 1 - n && o < length; i++) line[o++] = value;
                total += 1 - n;
            }
        }
        return line;
    }

    /// <summary>Unkomprimierte Zeile auf genau <paramref name="length"/> Bytes (Überschuss abgeschnitten, Rest 0).</summary>
    private static byte[] Fill(ReadOnlySpan<byte> raw, int length)
    {
        var line = new byte[length];
        raw[..Math.Min(raw.Length, length)].CopyTo(line);
        return line;
    }

    /// <summary>Ein Eintrag mit fertigem Ort (Seite oder keiner).</summary>
    private void Report(ImportOutcome outcome, string code, string? location, params string[] arguments) => _report.Add(outcome, code, location, null, arguments);

    /// <summary>Ein Eintrag an einem Befehl; der Ort wird nur formatiert, wenn der Bericht ihn noch aufnimmt.</summary>
    private void ReportAt(ImportOutcome outcome, string code, long offset, string command, params string[] arguments)
    {
        if (!_report.Accepts(code)) return;
        _report.Add(outcome, code, Where(offset, command), null, arguments);
    }

    /// <summary>
    /// Ein Hinweis, der sich je Zeile wiederholen kann (compression, rasterParameter, mixed, line.long): je Seite (bzw.
    /// außerhalb einer Seite) einmal gemeldet, danach nur gezählt; <see cref="FlushRepeats"/> schreibt die Anzahl.
    /// </summary>
    private void ReportOnce(ImportOutcome outcome, string code, long offset, string command, params string[] arguments)
    {
        foreach (var seen in _repeats)
        {
            if (seen.Code != code) continue;
            seen.More++;
            return;
        }
        _repeats.Add(new Repeat(code, outcome, command));
        ReportAt(outcome, code, offset, command, arguments);
    }

    /// <summary>Wie oft die je Seite einmal gemeldeten Hinweise noch vorkamen („repeated“: {0} = Anzahl, {1} = Befehl).</summary>
    private void FlushRepeats()
    {
        foreach (var seen in _repeats)
            if (seen.More > 0) Report(seen.Outcome, "repeated", _page is { } page ? PageWhere(page) : null, Number(seen.More), seen.Command);
        _repeats.Clear();
    }

    /// <summary>Stelle eines Befehls für den Bericht: Seite (falls eine läuft), Byte und Befehl.</summary>
    private string Where(long offset, string command) => _page is { } page
        ? string.Format(_culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_LocationPageCommand), _culture), page.Number, offset, command)
        : string.Format(_culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_LocationCommand), _culture), offset, command);

    private string PageWhere(BrotherRasterPage page) => string.Format(_culture, ImportFiles.Text(nameof(PrinterImportStrings.PrinterImport_Raster_LocationPage), _culture), page.Number);

    private string Number(long value) => value.ToString(_culture);

    private static string Hex(byte value) => value.ToString("X2", CultureInfo.InvariantCulture) + "h";

    /// <summary>Ein Befehlsbuchstabe lesbar (Steuerzeichen als Hexzahl).</summary>
    private static string Printable(byte value) => value is >= 0x21 and < 0x7F ? ((char)value).ToString() : Hex(value);
}
