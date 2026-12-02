// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;

namespace Plakette.Core.Import.Dpl;

/// <summary>
/// Liest DPL-Befehle wie ein Drucker, ohne zu drucken. Quellen: „E-Class DPL Programmer's Manual“, Datamax (Kapitel 8
/// „Generating Label Formats“, Tabellen 8-3 bis 8-12, S. 60–66) und „Programmer's Reference Manual for DGL, a Datamax DPL
/// Printer Protocol Interpreter“, Printronix 2016 (Kapitel 2 „Fully Supported Commands“, Kapitel 3 „Print Area“, „Fonts“,
/// „Barcode Symbologies“, „Images“). Systembefehle beginnen mit &lt;STX&gt;, Sofortbefehle mit &lt;SOH&gt;; zwischen
/// <c>&lt;STX&gt;L</c> und <c>E</c> (bzw. <c>X</c>, <c>s</c>) stehen Zeilen der Etikettformatierung, jede mit CR.
/// </summary>
/// <remarks>
/// Ursprung ist links unten, Zeilen zählen nach oben (DGL „Print Area“); ein Datensatz legt die linke untere Ecke des
/// ungedrehten Objekts auf (Zeile, Spalte). Maße in 1/100 Zoll, nach <c>m</c> in 1/10 mm. Die Etikettengröße nennt DPL
/// nicht (außer der Länge bei Endlosmaterial, <c>&lt;STX&gt;c</c>); sie wird aus dem Inhalt bestimmt. Punkte (Schriften,
/// Barcode-Elemente, Bilder) gelten im Punktraster der Sprache (<see cref="Units.DotsPerMm(int)"/>).
/// </remarks>
internal sealed class DplInterpreter(PrinterCodeSession session)
{
    private const byte Soh = 0x01, Stx = 0x02, Cr = 0x0D, Lf = 0x0A;

    /// <summary>Residente Bitmap-Schriften 0 … 8 bei 203 dpi: Höhe, Breite der Zelle in Punkten (DGL-Handbuch „Fonts“, S. 35).</summary>
    private static readonly (int Height, int Width)[] s_fonts = [(7, 5), (13, 7), (18, 10), (27, 14), (36, 18), (52, 18), (64, 32), (32, 15), (28, 15)];

    private readonly PrinterCodeSession _s = session;
    private readonly byte[] _data = session.Data;
    private readonly Dictionary<string, MonoBitmap> _images = new(StringComparer.Ordinal);
    private int _line = 1;

    // Zustand des Druckers über Etiketten hinweg
    private bool _metric;
    private MediaType? _media;
    private double? _continuousMm;

    // Zustand eines Etiketts
    private sealed record Placed(LabelItem Item, double RowMm, double UpMm, double DownMm, double RightMm, bool TopLeft, double HeightMm);
    private readonly List<Placed> _placed = [];
    private LabelDefinition? _label;
    private int _labelNumber, _labelLine;
    private int _dotWidth = 2, _dotHeight = 2, _quantity = 1, _countBy = 1, _cutEvery;
    private double _rowOffsetMm, _columnOffsetMm;
    private int? _heat;
    private (Placed Placed, string Data)? _lastField;
    private bool _sawDotSize;

    public LabelDocument Run(CancellationToken cancellationToken)
    {
        _s.DetectEncoding(_data);
        int i = 0;
        while (i < _data.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte b = _data[i];
            if (b is Cr or Lf or 0x20 or 0x09 or 0x00)
            {
                if (b == Cr || (b == Lf && (i == 0 || _data[i - 1] != Cr))) _line++;
                i++;
                continue;
            }
            if (b == Soh && i + 1 < _data.Length)
            {
                // Sofortbefehle (DGL Kapitel 3, „SOH …“): Status, Pause, Abbruch – kein Inhalt fürs Etikett
                _s.Add(ImportOutcome.Missing, "printer", _s.Location(_line, "<SOH>" + (char)_data[i + 1]), null, "<SOH>" + (char)_data[i + 1]);
                i += 2;
                continue;
            }
            if (b != Stx || i + 1 >= _data.Length)
            {
                int next = NextControl(i);
                _s.Add(ImportOutcome.Missing, "stray", _s.Location(_line, "…"), null, PrinterCodeSession.Number(next - i));
                i = next;
                continue;
            }
            char command = (char)_data[i + 1];
            i = System(command, i + 2);
        }
        if (_label is not null)
        {
            _s.Add(ImportOutcome.Approximated, "format.unterminated", _s.Location(_labelLine, "<STX>L"));
            EndLabel();
        }
        return _s.Finish();
    }

    private int NextControl(int i)
    {
        int k = i;
        while (k < _data.Length && _data[k] is not (Stx or Soh)) k++;
        return Math.Max(k, i + 1);
    }

    /// <summary>Ende der Zeile (CR, LF oder &lt;STX&gt;) ab <paramref name="i"/>.</summary>
    private int LineEnd(int i)
    {
        int k = i;
        while (k < _data.Length && _data[k] is not (Cr or Lf or Stx)) k++;
        return k;
    }

    private string Ascii(int from, int to) => Encoding.Latin1.GetString(_data, from, Math.Max(0, to - from));

    private int SkipNewline(int i)
    {
        if (i < _data.Length && _data[i] == Cr) i++;
        if (i < _data.Length && _data[i] == Lf) i++;
        _line++;
        return i;
    }

    // ================= Systembefehle =================

    private int System(char command, int i)
    {
        int end = LineEnd(i);
        string parameter = Ascii(i, end);
        string display = "<STX>" + command;
        string location = _s.Location(_line, display + parameter);
        switch (command)
        {
            case 'L':
            {
                // <STX>L: Etikettformatierung bis E, X oder s (DGL Kapitel 2); ein Rest derselben Zeile ist die erste Formatzeile
                int labelLine = _line;
                return Format(end < _data.Length && _data[end] != Stx ? SkipNewline(end) : end, labelLine, parameter.Trim());
            }
            case 'I':
                return Image(i, end, location);
            case 'e':
                _media = MediaType.Gap;
                _s.Add(ImportOutcome.Taken, "setup.media", location, null, display);
                break;
            case 'r':
                _media = MediaType.BlackMark;
                _s.Add(ImportOutcome.Taken, "setup.media", location, null, display);
                break;
            case 'c':
                // <STX>cnnnn: Länge bei Endlosmaterial in 1/100 Zoll bzw. 1/10 mm (DGL Kapitel 2; E-Class S. 13)
                if (Int(parameter) is { } length and > 0)
                {
                    _media = MediaType.Continuous;
                    _continuousMm = FileMm(length);
                    _s.Add(ImportOutcome.Taken, "setup.media", location, null, display + parameter);
                }
                else _s.Add(ImportOutcome.Missing, "unknown", location, null, display + parameter);
                break;
            case 'm':
                _metric = true;
                _s.Once(ImportOutcome.Taken, "setup.units", location, display);
                break;
            case 'n':
                _metric = false;
                break;
            default:
                // Übrige Systembefehle (Speicher, Uhr, Einstellungen, Abfragen) betreffen den Drucker, nicht das Etikett
                _s.Add(ImportOutcome.Missing, command is >= 'A' and <= 'Z' or >= 'a' and <= 'z' ? "printer" : "unknown", location, null, display);
                break;
        }
        return end < _data.Length && _data[end] != Stx ? SkipNewline(end) : end;
    }

    /// <summary>
    /// <c>&lt;STX&gt;Iabfnn…n&lt;CR&gt;</c> + Daten (E-Class S. 15; DGL „Images“): a Speichermodul, b optional „A“ = ASCII-Hex,
    /// f Format (<c>B</c> BMP „image will be flipped“ = richtig herum, <c>b</c> BMP wie empfangen = auf dem Kopf, <c>P</c>/<c>p</c>
    /// PCX ebenso), Name bis 16 Zeichen. Gelesen werden BMP und 1-Bit-PCX in 8 Bit; andere Formate stehen im Bericht.
    /// </summary>
    private int Image(int i, int end, string location)
    {
        string head = Ascii(i, end);
        int dataStart = end < _data.Length && _data[end] == Cr ? end + 1 : end;
        if (head.Length < 3)
        {
            _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "<STX>I");
            return dataStart;
        }
        bool hex = head[1] == 'A' && head.Length >= 4;
        char format = hex ? head[2] : head[1];
        string name = head[(hex ? 3 : 2)..];
        if (hex || format is not ('B' or 'b' or 'P' or 'p'))
        {
            _s.Add(ImportOutcome.Missing, "graphic.format", location, null, "<STX>I" + head[..Math.Min(3, head.Length)]);
            return SkipImageData(dataStart);
        }
        int length;
        if (format is 'B' or 'b')
        {
            if (PrinterCodeImages.BmpLength(_data.AsSpan(dataStart)) is not { } bmp)
            {
                _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "<STX>I" + format);
                return SkipImageData(dataStart);
            }
            length = Math.Min(bmp, _data.Length - dataStart);
        }
        else length = PcxLength(dataStart);
        var result = PrinterCodeImages.Decode(_data.AsSpan(dataStart, length).ToArray(), PrinterCodeSession.MaxDecodedBytes - _s.DecodedBytes,
            out var bitmap, out long used, out int width, out int height);
        _s.DecodedBytes += used;
        int next = dataStart + length;
        switch (result)
        {
            case ImageDecode.Ok:
                if (format is 'b' or 'p') bitmap = PrinterCodeImages.FlipVertical(bitmap!);
                _images[name] = bitmap!;
                _s.Add(ImportOutcome.Taken, "graphic.stored", location, null, name, PrinterCodeSession.Number(width), PrinterCodeSession.Number(height));
                break;
            case ImageDecode.TooLarge:
                _s.Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, PrinterCodeSession.Number(width), PrinterCodeSession.Number(height));
                break;
            case ImageDecode.Unsupported:
                _s.Add(ImportOutcome.Missing, "graphic.format", location, null, "<STX>I" + format);
                break;
            default:
                _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "<STX>I" + format);
                break;
        }
        return next;
    }

    /// <summary>Überspringt Bilddaten unbekannter Länge bis zum nächsten &lt;STX&gt; am Zeilenanfang.</summary>
    private int SkipImageData(int i)
    {
        for (int k = i; k + 1 < _data.Length; k++)
            if (_data[k] == Stx && (k == 0 || _data[k - 1] is Cr or Lf)) return k;
        return _data.Length;
    }

    /// <summary>Länge der PCX-Daten: bis zum nächsten &lt;STX&gt;L bzw. &lt;STX&gt;I nach einem Zeilenende (PCX nennt seine Länge nicht).</summary>
    private int PcxLength(int start)
    {
        int end = SkipImageData(start);
        return end - start;
    }

    // ================= Etikettformatierung =================

    /// <summary>
    /// Liest die Formatierung ab <paramref name="i"/>; <paramref name="labelLine"/> ist die Zeile von <c>&lt;STX&gt;L</c>,
    /// <paramref name="first"/> ein Rest dieser Zeile (wird wie eine eigene Formatzeile gelesen, nie still verworfen).
    /// </summary>
    private int Format(int i, int labelLine, string first)
    {
        StartLabel(labelLine);
        if (first.Length > 0 && FormatCommand(first, _s.Location(_labelNumber, labelLine, first), i, ref i)) return i;
        while (i < _data.Length)
        {
            int end = LineEnd(i);
            string line = Ascii(i, end);
            int lineNumber = _line;
            int next = end < _data.Length && _data[end] != Stx ? SkipNewline(end) : end;
            string location = _s.Location(_labelNumber, lineNumber, line);
            if (end == i && end < _data.Length && _data[end] == Stx)
            {
                // Ein Systembefehl mitten in der Formatierung: Etikett ohne Ende
                _s.Add(ImportOutcome.Approximated, "format.unterminated", _s.Location(_labelLine, "<STX>L"));
                EndLabel();
                return end;
            }
            i = next;
            if (line.Length == 0) continue;
            if (FormatCommand(line, location, end, ref i)) return i;
        }
        return i;
    }

    /// <summary>Eine Zeile der Formatierung; true, wenn das Etikett damit endet.</summary>
    private bool FormatCommand(string line, string location, int end, ref int i)
    {
        char c = line[0];
        if (line.Length >= 15 && c is >= '1' and <= '4')
        {
            Record(line, location);
            return false;
        }
        switch (c)
        {
            case 'E' when line.Length == 1:
            case 'X' when line.Length == 1:
                // E druckt, X beendet ohne Druck (DGL Kapitel 2) – beides ergibt das Etikett
                EndLabel();
                return true;
            case 's':
                // Format im Drucker ablegen (DGL Kapitel 2): das Etikett selbst wird übernommen
                _s.Add(ImportOutcome.Approximated, "printer", location, null, "s");
                EndLabel();
                return true;
            case 'D' when line.Length == 3 && line[1] is >= '1' and <= '9' && line[2] is >= '1' and <= '9':
                // D: Punktgröße (DGL „Dot Size“): Schriften ganz, Barcodes nur waagrecht, Bilder nicht
                _dotWidth = line[1] - '0';
                _dotHeight = line[2] - '0';
                _sawDotSize = true;
                return false;
            case 'H' when Int(line[1..]) is { } heat:
                _heat = Math.Clamp(heat, 0, 30);
                return false;
            case 'Q' when Int(line[1..]) is { } quantity and > 0:
                _quantity = quantity;
                return false;
            case 'm' when line.Length == 1:
                _metric = true;
                _s.Once(ImportOutcome.Taken, "setup.units", location, "m");
                return false;
            case 'n' when line.Length == 1:
                _metric = false;
                return false;
            case 'C' when Int(line[1..]) is { } column:
                _columnOffsetMm = FileMm(column);
                _s.Add(ImportOutcome.Approximated, "setup.offset", location, null, line);
                return false;
            case 'R' when Int(line[1..]) is { } row:
                _rowOffsetMm = FileMm(row);
                _s.Add(ImportOutcome.Approximated, "setup.offset", location, null, line);
                return false;
            case 'c' or ':' when Int(line[1..]) is { } cut and > 0:
                // c / : – nach n Etiketten schneiden (DGL Kapitel 2)
                _cutEvery = cut;
                _s.Add(ImportOutcome.Taken, "setup.cutter", location, null, PrinterCodeSession.Number(_cutEvery));
                return false;
            case '^' when Int(line[1..]) is { } countBy and > 0:
                _countBy = countBy;
                return false;
            case '+' or '-' or '>' or '<' when line.Length > 1:
                Increment(line, location);
                return false;
        }
        // Druckgeschwindigkeit P/S, Formatattribut A, Schriftattribute F, Zeilenende T, Schrägstrich-Null z, Zeichensatz y,
        // Ersatzfeld U, globales Register G, Spiegeln M, Barcode-Vergrößerung B, gespeichertes Format r
        string code = c is 'P' or 'S' or 'A' or 'F' or 'T' or 'z' or 'y' or 'U' or 'G' or 'M' or 'B' or 'r' or 'p' or 'f' or 'e' or 'W' or 'Z' ? "printer" : "unknown";
        _s.Add(code == "printer" ? ImportOutcome.Approximated : ImportOutcome.Missing, code, location, null, PrinterCodeSession.Shorten(line, 20));
        return false;
    }

    private void StartLabel(int line)
    {
        _label = PrinterCodeSession.NewLabel(PrinterLanguage.Dpl, _s.Dpi);
        _labelNumber++;
        _labelLine = line;
        _placed.Clear();
        _dotWidth = _dotHeight = 2;
        _sawDotSize = false;
        _quantity = 1;
        _countBy = 1;
        _cutEvery = 0;
        _heat = null;
        _rowOffsetMm = _columnOffsetMm = 0;
        _lastField = null;
    }

    private void EndLabel()
    {
        var label = _label!;
        _label = null;
        string location = _s.Location(_labelNumber, _labelLine, "<STX>L");
        if (_placed.Count == 0)
        {
            _labelNumber--;
            return;
        }
        _s.AssumedDpi();
        // Höhe: Länge bei Endlosmaterial, sonst die obere Kante des Inhalts; DPL kann Punkte nicht genau in 1/100 Zoll
        // ausdrücken – liegt der Inhalt bis 0,3 mm daneben, gilt er
        double content = _placed.Max(p => p.RowMm + p.UpMm);
        double reach = _placed.Max(p => p.Item.X + p.RightMm);
        bool estimated = _continuousMm is null;
        double height = _continuousMm is { } length && Math.Abs(length - content) > 0.3 ? Math.Max(length, content) : content;
        foreach (var p in _placed) p.Item.Y = p.TopLeft ? height - p.RowMm - p.HeightMm : height - p.RowMm;
        var setup = label.Setup;
        _s.Size(setup, reach, height, estimated, location);
        if (_media is { } media) setup.Media = media;
        if (_heat is { } heat)
        {
            setup.Darkness = heat;
            _s.Add(ImportOutcome.Taken, "setup.darkness", location, null, PrinterCodeSession.Number(heat), PrinterCodeSession.Number(heat));
        }
        if (_cutEvery > 0)
        {
            setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = _cutEvery };
            setup.PrintMode = PrintMode.Cutter;
        }
        _s.AddLabel(label, _labelNumber, _quantity, location);
    }

    // ================= Datensätze =================

    /// <summary>
    /// Ein Datensatz (E-Class Tabelle 8-3, S. 60): a Drehung (1 … 4), b Schrift (0 … 9), Barcode (Buchstabe bzw. <c>Wna</c>),
    /// <c>X</c> Linie/Rahmen oder <c>Y</c> Bild; c, d Breiten-/Höhenfaktor bzw. breites/schmales Element bzw. Modul;
    /// eee Größe bzw. Barcodehöhe; ffff Zeile, gggg Spalte; dann die Daten.
    /// </summary>
    private void Record(string line, string location)
    {
        int rotation = line[0] - '0';
        char type = line[1];
        int at = 2;
        string? wide = null;
        if (type == 'W' && line.Length >= 17 && line[2] is >= '1' and <= '9')
        {
            wide = line.Substring(1, 3);
            at = 4;
        }
        if (line.Length < at + 13)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, PrinterCodeSession.Shorten(line, 20));
            return;
        }
        int c = Factor(line[at]), d = Factor(line[at + 1]);
        string size = line.Substring(at + 2, 3);
        if (Int(line.Substring(at + 5, 4)) is not { } row || Int(line.Substring(at + 9, 4)) is not { } column)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, PrinterCodeSession.Shorten(line, 20));
            return;
        }
        string data = line[(at + 13)..];
        double rowMm = FileMm(row) + _rowOffsetMm, columnMm = FileMm(column) + _columnOffsetMm;
        if (wide is not null)
        {
            Barcode(wide, rotation, c, d, size, rowMm, columnMm, data, location);
            return;
        }
        switch (type)
        {
            case >= '0' and <= '8':
                BitmapText(type - '0', rotation, c, d, rowMm, columnMm, data, location);
                return;
            case '9':
                ScalableText(rotation, c, d, size, rowMm, columnMm, data, location);
                return;
            case 'X':
                LineOrBox(rotation, rowMm, columnMm, data, location);
                return;
            case 'Y':
                ImageRecord(rotation, c, d, rowMm, columnMm, data, location);
                return;
            case >= 'A' and <= 'Z' or >= 'a' and <= 'z':
                Barcode(type.ToString(), rotation, c, d, size, rowMm, columnMm, data, location);
                return;
        }
        _s.Add(ImportOutcome.Missing, "unknown", location, null, PrinterCodeSession.Shorten(line, 20));
    }

    /// <summary>Faktor 1 … 9, A … O (= 10 … 24; E-Class Tabelle 8-4); 0 bei ungültigem Zeichen.</summary>
    private static int Factor(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'Z' => c - 'A' + 10,
        >= 'a' and <= 'z' => c - 'a' + 10,
        _ => 0,
    };

    /// <summary>
    /// Legt ein Objekt mit seiner Drehung ab: Drehpunkt ist die linke untere Ecke des ungedrehten Objekts (E-Class
    /// „Record Structure“), gedreht in Schritten zu 90° gegen den Uhrzeigersinn (Lesart, Hardware-Prüfplan). Plakette
    /// zählt im Uhrzeigersinn und legt das umschließende Rechteck mit dem Ankerpunkt an die Lage.
    /// </summary>
    private Placed? Place(LabelItem item, int rotation, double rowMm, double columnMm, double widthMm, double heightMm, string location,
        ImportOutcome outcome, string code, params string[] arguments)
    {
        item.X = columnMm;
        var (angle, anchor, up, down, right) = rotation switch
        {
            2 => (270.0, AnchorPoint.BottomRight, widthMm, 0.0, 0.0),
            3 => (180.0, AnchorPoint.TopRight, 0.0, heightMm, 0.0),
            4 => (90.0, AnchorPoint.TopLeft, 0.0, widthMm, heightMm),
            _ => (0.0, AnchorPoint.BottomLeft, heightMm, 0.0, widthMm),
        };
        item.Angle = angle;
        item.Anchor = anchor;
        if (rotation != 1) _s.Add(ImportOutcome.Approximated, "text.rotated", location, null, PrinterCodeSession.Number((rotation - 1) * 90));
        if (!_s.AddItem(_label!, item, location, outcome, code, arguments)) return null;
        var placed = new Placed(item, rowMm, up, down, right, false, heightMm);
        _placed.Add(placed);
        return placed;
    }

    /// <summary>Ein Objekt ohne Drehung mit bekannter Größe, oben links verankert (genau auf Punkte).</summary>
    private bool PlaceTopLeft(LabelItem item, double rowMm, double columnMm, double widthMm, double heightMm, string location, ImportOutcome outcome,
        string code, params string[] arguments)
    {
        item.X = columnMm;
        if (!_s.AddItem(_label!, item, location, outcome, code, arguments)) return false;
        _placed.Add(new Placed(item, rowMm, heightMm, 0, widthMm, true, heightMm));
        return true;
    }

    /// <summary>
    /// Residente Bitmap-Schriften 0 … 8 (DGL „Fonts“, S. 35): Zellhöhe und -breite × Faktor c (Breite) bzw. d (Höhe) × Punktgröße
    /// <c>D</c>; Schriften wachsen mit der Auflösung wie in der Tabelle (300 dpi ≈ 1,5-fach).
    /// </summary>
    private void BitmapText(int font, int rotation, int c, int d, double rowMm, double columnMm, string data, string location)
    {
        var (h, w) = s_fonts[font];
        double scale = _s.Dpi / 203.0;
        double heightDots = h * scale * Math.Max(1, d) * _dotHeight, widthDots = w * scale * Math.Max(1, c) * _dotWidth;
        if (!_sawDotSize) _s.Once(ImportOutcome.Approximated, "text.font", location, "D22");
        AddText(data, rotation, rowMm, columnMm, DotMm(heightDots), DotMm(widthDots), location, font.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Schrift 9 (E-Class Tabelle 8-8, S. 65; DGL „Fonts“): eee wählt die Schrift (<c>A04</c> … <c>A72</c> geglättet in Punkt,
    /// <c>Snn</c>/<c>Unn</c>/<c>unn</c> skalierbar); bei skalierbaren Schriften folgen Höhe hhhh und Breite iiii – „P“ und
    /// drei Ziffern in Punkt oder vier Ziffern in Punkten.
    /// </summary>
    private void ScalableText(int rotation, int c, int d, string size, double rowMm, double columnMm, string data, string location)
    {
        double heightMm;
        if (size[0] is 'A' && Int(size[1..]) is { } points) heightMm = Points(points) * Math.Max(1, d);
        else if (data.Length >= 8 && Size(data[..4]) is { } sh && Size(data[4..8]) is not null)
        {
            // Die Breite einer skalierbaren Schrift ergibt sich in Plakette aus der Höhe (angenähert)
            heightMm = sh;
            data = data[8..];
        }
        else
        {
            heightMm = Points(10);
            _s.Add(ImportOutcome.Approximated, "text.font", location, null, "9" + size);
        }
        AddText(data, rotation, rowMm, columnMm, heightMm, null, location, "9" + size);
    }

    /// <summary>Höhe bzw. Breite einer skalierbaren Schrift: „Pnnn“ in Punkt (1/72 Zoll) oder vier Ziffern in Punkten.</summary>
    private double? Size(string text)
    {
        if (text[0] is 'P' or 'p' && Int(text[1..]) is { } points) return Points(points);
        return Int(text) is { } dots ? Units.ToMm(dots, _s.Dpi) : null;
    }

    private static double Points(double points) => points * Units.MmPerInch / 72;

    private void AddText(string data, int rotation, double rowMm, double columnMm, double heightMm, double? widthMm, string location, string font)
    {
        string text = _s.Decode(Encoding.Latin1.GetBytes(data.Length > PrinterCodeSession.MaxFieldData ? data[..PrinterCodeSession.MaxFieldData] : data));
        var item = PrinterCodeSession.Text(text, 0, 0, heightMm, widthMm);
        double estimate = text.Length * (widthMm ?? heightMm * 0.6);
        var placed = Place(item, rotation, rowMm, columnMm, estimate, heightMm, location, ImportOutcome.Approximated, "text", PrinterCodeSession.Shorten(text, 40));
        if (placed is null) return;
        _s.Once(ImportOutcome.Approximated, "text.font", location, font);
        _lastField = (placed, text);
    }

    /// <summary>
    /// Barcodes (E-Class Tabelle 8-10; DGL „Barcode Symbologies“): Großbuchstabe mit Klarschrift, Kleinbuchstabe ohne; c breites,
    /// d schmales Element in Punkten (bei Modul-Codes beide das Modul); eee Höhe in 1/100 Zoll bzw. 1/10 mm. Die Punktbreite
    /// <c>D</c> verbreitert Barcodes waagrecht (DGL „Dot Size“).
    /// </summary>
    private void Barcode(string id, int rotation, int c, int d, string size, double rowMm, double columnMm, string data, string location)
    {
        bool upper = id.Length == 1 ? char.IsUpper(id[0]) : char.IsUpper(id[2]);
        string key = id.Length == 1 ? id.ToUpperInvariant() : "W1" + id[2];
        bool approximated = false;
        Symbology? symbology = key switch
        {
            "A" => Symbology.Code39,
            "B" => Symbology.UpcA,
            "C" => Symbology.UpcE,
            "D" => Symbology.Interleaved2of5,
            "E" => Symbology.Code128,
            "F" => Symbology.Ean13,
            "G" => Symbology.Ean8,
            "H" => Symbology.Code39,
            "I" => Symbology.Codabar,
            "J" or "L" => Symbology.Interleaved2of5,
            "K" => Symbology.Plessey,
            "O" => Symbology.Code93,
            "P" => Symbology.Postnet,
            "Q" or "R" or "S" => Symbology.Gs1_128,
            "U" => Symbology.MaxiCode,
            "Z" => Symbology.Pdf417,
            "W1c" or "W1C" => Symbology.DataMatrix,
            "W1d" or "W1D" => Symbology.QrCode,
            "W1f" or "W1F" => Symbology.Aztec,
            "W1z" or "W1Z" => Symbology.MicroPdf417,
            "W1k" or "W1K" => Symbology.Gs1DataBar,
            _ => null,
        };
        if (symbology is null)
        {
            _s.Add(ImportOutcome.Missing, "barcode.unsupported", location, null, id);
            return;
        }
        // H = Code 39 mit Prüfziffer Modulo 43, J/L = I 2/5 mit Prüfziffer (L mit Tragebalken), R/S Sonderformen von UCC/EAN-128
        if (key is "H" or "R" or "S" or "U" or "Z" or "W1z" or "W1Z" or "W1k" or "W1K" or "P") approximated = true;
        bool twoD = symbology is Symbology.DataMatrix or Symbology.QrCode or Symbology.Aztec or Symbology.MaxiCode or Symbology.Pdf417 or Symbology.MicroPdf417;
        int narrow = Math.Max(1, (twoD ? Math.Max(c, d) : d) * (twoD ? 1 : _dotWidth));
        double ratio = !twoD && d > 0 && c > d ? Math.Clamp((double)c / d, 2, 3) : 3;
        double heightMm = Int(size) is { } h and > 0 ? FileMm(h) : 12.7;
        string content = _s.Decode(Encoding.Latin1.GetBytes(data));
        var item = new BarcodeItem
        {
            Symbology = symbology.Value,
            Content = PrinterCodeSession.Literal(content),
            ModuleWidthDots = Math.Clamp(narrow, 1, 99),
            Ratio = ratio,
            HeightMm = Math.Clamp(heightMm, 0.1, LabelValidator.MaxBarcodeHeightMm),
            HumanReadable = upper && !twoD ? HumanReadablePosition.Below : HumanReadablePosition.None,
            CheckDigit = key is "H" or "J" or "L",
            BearerBar = key == "L" ? BearerBar.Frame : BearerBar.None,
        };
        double estimate = twoD ? DotMm(narrow * 30.0) : DotMm(narrow * 11.0 * (content.Length + 3));
        double height = twoD ? estimate : item.HeightMm;
        var placed = Place(item, rotation, rowMm, columnMm, estimate, height, location, approximated ? ImportOutcome.Approximated : ImportOutcome.Taken,
            "barcode", symbology.Value.ToString(), PrinterCodeSession.Shorten(content, 40));
        if (placed is not null) _lastField = (placed, content);
    }

    /// <summary>
    /// Linie und Rahmen (E-Class Tabelle 8-12, S. 66): <c>Lhhhvvv</c> bzw. <c>lhhhhvvvv</c> (Breite, Höhe einer gefüllten Linie)
    /// und <c>Bhhhvvvtttsss</c> bzw. <c>bhhhhvvvvttttssss</c> (Breite, Höhe, Stärke oben/unten, Stärke der Seiten).
    /// </summary>
    private void LineOrBox(int rotation, double rowMm, double columnMm, string data, string location)
    {
        string kind = data.Length > 0 ? data[..1] : "";
        string digits = data.Length > 1 ? data[1..] : "";
        bool box = kind is "B" or "b";
        int width = box ? digits.Length / 4 : digits.Length / 2;
        if (kind is not ("L" or "l" or "B" or "b") || width is not (3 or 4) || digits.Length != width * (box ? 4 : 2) || !digits.All(char.IsAsciiDigit))
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "X" + PrinterCodeSession.Shorten(data, 20));
            return;
        }
        int Value(int n) => int.Parse(digits.AsSpan(n * width, width), NumberStyles.None, CultureInfo.InvariantCulture);
        double w = FileMm(Value(0)), h = FileMm(Value(1));
        if (rotation != 1) _s.Add(ImportOutcome.Approximated, "text.rotated", location, null, PrinterCodeSession.Number((rotation - 1) * 90));
        if (!box)
        {
            var line = new LineItem { LengthMm = Math.Max(w, h), ThicknessMm = Math.Max(0.05, Math.Min(w, h)), Angle = h > w ? 90 : 0 };
            PlaceTopLeft(line, rowMm, columnMm, w, h, location, ImportOutcome.Taken, "line", _s.Mm2(line.LengthMm), _s.Mm2(line.ThicknessMm));
            return;
        }
        double top = FileMm(Value(2)), side = FileMm(Value(3));
        var rectangle = new RectangleItem { WidthMm = w, HeightMm = h, ThicknessMm = Math.Max(0.05, Math.Max(top, side)) };
        PlaceTopLeft(rectangle, rowMm, columnMm, w, h, location, Math.Abs(top - side) < 1e-9 ? ImportOutcome.Taken : ImportOutcome.Approximated, "box",
            _s.Mm2(w), _s.Mm2(h));
    }

    /// <summary>
    /// Bild-Datensatz (E-Class Tabelle 8-11, S. 66): nur Drehung 1, c/d Vergrößerung (1 … 9, A … O), dann der Name eines mit
    /// <c>&lt;STX&gt;I</c> geladenen Bildes. Die Punktgröße <c>D</c> gilt für Bilder nicht (DGL „Dot Size“).
    /// </summary>
    private void ImageRecord(int rotation, int c, int d, double rowMm, double columnMm, string name, string location)
    {
        if (!_images.TryGetValue(name, out var bitmap))
        {
            _s.Add(ImportOutcome.Missing, "graphic.missing", location, null, name);
            return;
        }
        int mx = Math.Max(1, c), my = Math.Max(1, d);
        double w = DotMm(bitmap.Width * mx), h = DotMm(bitmap.Height * my);
        if (rotation != 1) _s.Add(ImportOutcome.Approximated, "text.rotated", location, null, PrinterCodeSession.Number((rotation - 1) * 90));
        var item = _s.Image(bitmap, 0, 0, w, h, name);
        PlaceTopLeft(item, rowMm, columnMm, w, h, location, ImportOutcome.Taken, "graphic", PrinterCodeSession.Number(bitmap.Width * mx),
            PrinterCodeSession.Number(bitmap.Height * my));
    }

    /// <summary>
    /// <c>+n</c>/<c>-n</c> (numerisch) bzw. <c>&gt;n</c>/<c>&lt;n</c> (alphanumerisch) nach einem Feld: das Feld zählt je Etikett
    /// um n (DGL Kapitel 2); <c>^n</c> davor: gleich bleibende Etiketten je Schritt.
    /// </summary>
    private void Increment(string line, string location)
    {
        if (_lastField is not { } last || Int(line[1..]) is not { } step)
        {
            _s.Add(ImportOutcome.Missing, "counter.approximated", location, null, line);
            return;
        }
        _lastField = null;
        if (line[0] is '>' or '<' || !last.Data.Any(char.IsAsciiDigit))
        {
            _s.Add(ImportOutcome.Approximated, "counter.approximated", location, null, line);
            return;
        }
        string placeholder = _s.Counter(_label!, last.Data, line[0] == '-' ? -step : step, _countBy, location);
        switch (last.Placed.Item)
        {
            case TextItem text:
                text.Content = placeholder;
                break;
            case BarcodeItem barcode:
                barcode.Content = placeholder;
                break;
        }
    }

    // ================= Zahlen =================

    private static int? Int(string text)
    {
        text = text.Trim();
        return text.Length is > 0 and <= 9 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : null;
    }

    /// <summary>Maß der Datei in mm: 1/100 Zoll bzw. nach <c>m</c> 1/10 mm (DGL Kapitel 2, „m Set Metric Mode“).</summary>
    private double FileMm(int value) => _metric ? value / 10.0 : value * Units.MmPerInch / 100;

    /// <summary>Punkte in mm im Punktraster der Sprache.</summary>
    private double DotMm(double dots) => Units.ToMm(dots, _s.Dpi);
}
