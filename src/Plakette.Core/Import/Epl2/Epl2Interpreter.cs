// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Printer;
using Plakette.Core.Model;

namespace Plakette.Core.Import.Epl2;

/// <summary>
/// Liest EPL2 wie ein Drucker, ohne zu drucken: Zeile für Zeile, <c>N</c> leert den Bildspeicher, jedes <c>P</c> druckt ihn
/// als Etikett. Gespeicherte Formulare (<c>FS</c> … <c>FE</c>) werden mit <c>FR</c> und den Werten nach <c>?</c> zu einem
/// Etikett; nie abgerufene Formulare sind selbst ein Etikett mit ihren Variablen.
/// Quelle aller Befehle: „EPL Programming Guide“, Zebra, 14245L-003 Rev. A (12/16/13), Befehlsreferenz (Abschnitt je Befehl:
/// A, B, b, C, D, FE, FK, FR, FS, GG, GM, GW, I, LE, LO, LS, LW, N, P, q, Q, R, S, V, X, ZB, ZT, ?).
/// </summary>
internal sealed class Epl2Interpreter
{
    /// <summary>
    /// Zellen der eingebauten Schriften 1–5 in Punkten (Breite × Höhe) bei 203 und 300 dpi (Befehl <c>A</c>, Tabelle der
    /// Schriften). 600 dpi nennt die Anleitung nicht – angenommen wird das Doppelte von 300 dpi.
    /// </summary>
    private static readonly Dictionary<char, (int W203, int H203, int W300, int H300)> s_fonts = new()
    {
        ['1'] = (8, 12, 12, 20),
        ['2'] = (10, 16, 16, 28),
        ['3'] = (12, 20, 20, 36),
        ['4'] = (14, 24, 24, 44),
        ['5'] = (32, 48, 48, 80),
    };

    /// <summary>Größte Vergrößerung einer Schrift (Anleitung: 1 … 9; Schutz vor Überlauf).</summary>
    private const int MaxMultiplier = 100;

    /// <summary>Barcodearten von <c>B</c> (Parameter p4) → Plakette, mit Prüfziffer bzw. angenähert.</summary>
    private static readonly Dictionary<string, (Symbology Symbology, bool CheckDigit, bool Approximated)> s_barcodes = new(StringComparer.Ordinal)
    {
        ["0"] = (Symbology.Sscc, false, true),
        ["1"] = (Symbology.Code128, false, false),
        ["1A"] = (Symbology.Code128A, false, false),
        ["1B"] = (Symbology.Code128B, false, false),
        ["1C"] = (Symbology.Code128C, false, false),
        ["1E"] = (Symbology.Gs1_128, false, false),
        ["2"] = (Symbology.Interleaved2of5, false, false),
        ["2C"] = (Symbology.Interleaved2of5, true, false),
        ["2D"] = (Symbology.Interleaved2of5, true, false),
        ["2U"] = (Symbology.Interleaved2of5, false, true),
        ["3"] = (Symbology.Code39, false, false),
        ["3C"] = (Symbology.Code39, true, false),
        ["9"] = (Symbology.Code93, false, false),
        ["E30"] = (Symbology.Ean13, false, false),
        ["E32"] = (Symbology.Ean13Plus2, false, false),
        ["E35"] = (Symbology.Ean13Plus5, false, false),
        ["E80"] = (Symbology.Ean8, false, false),
        ["E82"] = (Symbology.Ean8Plus2, false, false),
        ["E85"] = (Symbology.Ean8Plus5, false, false),
        ["K"] = (Symbology.Codabar, false, false),
        ["P"] = (Symbology.Postnet, false, false),
        ["PL"] = (Symbology.Planet, false, false),
        ["UA0"] = (Symbology.UpcA, false, false),
        ["UA2"] = (Symbology.UpcAPlus2, false, false),
        ["UA5"] = (Symbology.UpcAPlus5, false, false),
        ["UE0"] = (Symbology.UpcE, false, false),
        ["UE2"] = (Symbology.UpcEPlus2, false, false),
        ["UE5"] = (Symbology.UpcEPlus5, false, false),
        ["L"] = (Symbology.Plessey, true, true),
        ["M"] = (Symbology.Msi, true, true),
        ["R14"] = (Symbology.Gs1DataBar, false, true),
    };

    /// <summary>Barcodearten mit festem Verhältnis (p6 wird nicht ausgewertet).</summary>
    private static readonly HashSet<string> s_fixedRatio = new(StringComparer.Ordinal)
    {
        "0", "1", "1A", "1B", "1C", "1E", "9", "E30", "E32", "E35", "E80", "E82", "E85", "P", "PL", "UA0", "UA2", "UA5", "UE0", "UE2", "UE5", "R14",
    };

    /// <summary>Ein gespeichertes Formular.</summary>
    private sealed class StoredForm(string name, LabelBuffer buffer, PrinterSetupState setup, int line)
    {
        public string Name { get; } = name;
        public LabelBuffer Buffer { get; } = buffer;
        public PrinterSetupState Setup { get; } = setup;
        public int Line { get; } = line;
        public long Quantity = 1, Copies = 1;
        public bool Recalled;
    }

    private readonly PrinterDataReader _reader;
    private readonly PrinterLabelBuilder _b;
    private readonly Dictionary<string, StoredForm> _forms = new(StringComparer.Ordinal);
    private readonly List<string> _formOrder = [];
    private PrinterSetupState _setup = new();
    private LabelBuffer _buffer = new();
    private Encoding _encoding;
    private bool _encodingGiven;
    private bool _nonAscii;

    // Formular in Arbeit (FS … FE): Puffer und Einrichtung des Druckers sind gesichert
    private StoredForm? _storing;
    private (LabelBuffer Buffer, PrinterSetupState Setup)? _saved;

    // Abgerufenes Formular, das noch druckt (bis P, N, FR oder Dateiende)
    private StoredForm? _recalled;
    private int _valuesExpected;
    private int _valuesTaken;

    public Epl2Interpreter(byte[] data, PrinterLabelBuilder builder)
    {
        _reader = new PrinterDataReader(data);
        _b = builder;
        // I: ohne Angabe gilt der 8-Bit-Zeichensatz DOS 437
        _encoding = PrinterLabelBuilder.EncodingFor(437) ?? Encoding.Latin1;
    }

    /// <summary>Liest alle Befehle und gibt das Dokument zurück (noch nicht normalisiert).</summary>
    public LabelDocument Run(string sourceName, CancellationToken cancellationToken)
    {
        while (_reader.More)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _reader.BeginLine();
            var peek = _reader.PeekLine();
            if (_valuesExpected > _valuesTaken)
            {
                TakeValue(_reader.ReadLine());
                continue;
            }
            if (peek.StartsWith("GW"u8))
            {
                Graphic();
                continue;
            }
            if (peek.StartsWith("GM"u8))
            {
                StoreGraphic();
                continue;
            }
            if (peek.StartsWith("ES"u8))
            {
                StoreFont();
                continue;
            }
            string line = _reader.ReadLine();
            if (line.Trim().Length == 0) continue;
            Handle(line);
        }
        if (_storing is not null)
        {
            _b.Add(ImportOutcome.Approximated, "form.unterminated", _b.Location(_storing.Line, "FS"), null, _storing.Name);
            EndForm();
        }
        FlushRecalled();
        foreach (var name in _formOrder)
        {
            var form = _forms[name];
            if (form.Recalled) continue;
            // Nie abgerufen: das Formular selbst als Etikett, seine Variablen fragt Plakette beim Druck ab
            _b.Add(ImportOutcome.Approximated, "form.stored", _b.Location(form.Line, "FS"), null, form.Name);
            _b.Emit(form.Buffer, form.Setup, _b.Location(form.Line, "FS"), form.Quantity, form.Copies, form.Name);
        }
        if (_nonAscii && !_encodingGiven) _b.Once(ImportOutcome.Approximated, "encoding", null, "437");
        return _b.Finish(sourceName);
    }

    private string Here(string command) => _b.Location(_reader.Line, command);

    private void Handle(string line)
    {
        string location = Here(Head(line));
        if (line.StartsWith(';'))
        {
            _buffer.Comments.Append(line[1..].Trim()).Append('\n');
            _b.Once(ImportOutcome.Taken, "comment", location);
            return;
        }
        // Zweibuchstabige Befehle vor den einbuchstabigen (LO vor L …)
        switch (line.Length >= 2 ? line[..2] : line)
        {
            case "LO":
            case "LW":
            case "LE":
                Line(line[..2], Params(line[2..]), location);
                return;
            case "LS":
            {
                var p = Params(line[2..]);
                if (Ints(p, 5) is not { } v)
                {
                    Syntax(location);
                    return;
                }
                _b.Diagonal(_buffer, v[0], v[1], v[3], v[4], v[2], location);
                return;
            }
            case "FS":
                StartForm(Quoted(line[2..]), location);
                return;
            case "FE":
                if (_storing is null) _b.Add(ImportOutcome.Missing, "ignored", location, null, "FE");
                else EndForm();
                return;
            case "FR":
                Recall(Quoted(line[2..]), location);
                return;
            case "FK":
            case "FI":
            case "GK":
            case "GI":
            case "UN":
            case "US":
            case "UE":
            case "UP":
            case "UQ":
            case "UI":
            case "UM":
            case "UA":
            case "UB":
            case "UG":
            case "EI":
            case "EK":
            case "OD":
            case "OT":
            case "ON":
            case "OE":
            case "OB":
            case "OC":
            case "OP":
            case "JF":
            case "JB":
            case "JC":
            case "TS":
            case "xa":
            case "^@":
            case "^e":
            case "^d":
                // Druckerverwaltung und -optionen: betrifft kein Etikett
                _b.Add(ImportOutcome.Missing, "ignored", location, null, Head(line));
                return;
            case "TD":
            case "TT":
                _b.Add(ImportOutcome.Approximated, "expression", location, null, Head(line));
                return;
            case "ZT":
                _setup.Rotate180 = false;
                _b.Add(ImportOutcome.Taken, "setup", location, null, "ZT");
                return;
            case "ZB":
                // ZB: Ausdruck vom Ende des Bildspeichers, d. h. um 180° gedreht
                _setup.Rotate180 = true;
                _b.Add(ImportOutcome.Approximated, "setup.rotate", location, null, "ZB");
                return;
            case "GG":
                _b.Add(ImportOutcome.Missing, "graphic.stored", location, null, Quoted(line[2..]));
                return;
        }
        char command = line[0];
        string rest = line[1..];
        switch (command)
        {
            case 'N':
                FlushRecalled();
                _buffer.ClearImage();
                return;
            case 'q':
                if (Int(rest) is { } width and > 0)
                {
                    _setup.WidthDots = width;
                    _b.Add(ImportOutcome.Taken, "setup", location, null, "q");
                }
                else Syntax(location);
                return;
            case 'Q':
                LabelLength(Params(rest), location);
                return;
            case 'D':
                if (Int(rest) is { } density and >= 0 and <= 15)
                {
                    // D 0 … 15 auf die Skala 0 … 30 der Schwärzung (wie der Erzeuger, umgekehrt)
                    _setup.Darkness = density * 2;
                    _b.Add(ImportOutcome.Taken, "setup", location, null, "D");
                }
                else Syntax(location);
                return;
            case 'S':
                if (Int(rest) is { } speed and > 0)
                {
                    // Die Werte von S hängen vom Modell ab (Anleitung: Tabelle je Drucker); übernommen als Zoll/s wie der Erzeuger
                    _setup.SpeedIps = speed;
                    _b.Add(ImportOutcome.Approximated, "setup.speed", location, null, "S" + speed.ToString(CultureInfo.InvariantCulture));
                }
                else Syntax(location);
                return;
            case 'R':
                if (Ints(Params(rest), 2) is { } r)
                {
                    _setup.HomeX = Math.Max(0, r[0]);
                    _setup.HomeY = Math.Max(0, r[1]);
                    _b.Add(ImportOutcome.Taken, "setup.offset", location, null, "R");
                }
                else Syntax(location);
                return;
            case 'I':
                CharacterSet(Params(rest), location);
                return;
            case 'A':
                Text(Params(rest), location);
                return;
            case 'B':
                Barcode(Params(rest), location);
                return;
            case 'b':
                Barcode2D(Params(rest), location);
                return;
            case 'X':
            {
                if (Ints(Params(rest), 5) is not { } v)
                {
                    Syntax(location);
                    return;
                }
                // X p1,p2,p3,p4,p5: Ecke links oben, Strichstärke, Ecke rechts unten (Außenmaß; Lesart, siehe limitations.md)
                _b.Box(_buffer, v[0], v[1], v[3] - v[0], v[4] - v[1], v[2], 0, location);
                return;
            }
            case 'P':
                Print(Params(rest), location);
                return;
            case 'V':
                DeclareVariable(line, location);
                return;
            case 'C':
                DeclareCounter(line, location);
                return;
            case '?':
                if (_recalled is null) _b.Add(ImportOutcome.Missing, "ignored", location, null, "?");
                else _valuesExpected = _recalled.Buffer.Variables.Count;
                return;
            case 'O':
            case 'M':
            case 'U':
            case 'Y':
            case 'r':
                _b.Add(ImportOutcome.Missing, "ignored", location, null, Head(line));
                return;
        }
        _b.Add(ImportOutcome.Missing, "unknown", location, null, PrinterLabelBuilder.Shorten(line, 24));
    }

    // ================= Einrichtung =================

    /// <summary>Q p1,p2[,p3]: Länge; p2 = Lücke (0 = Endlos) bzw. „B…“ = Schwarzmarke; p3 = Versatz der Marke.</summary>
    private void LabelLength(List<string> p, string location)
    {
        if (PrinterDataReader.Int(p, 0) is not { } length || length <= 0 || p.Count < 2)
        {
            Syntax(location);
            return;
        }
        _setup.HeightDots = length;
        string gap = p[1].Trim();
        if (gap.StartsWith('B') || gap.StartsWith('b')) _setup.Media = MediaType.BlackMark;
        else if (int.TryParse(gap, NumberStyles.None, CultureInfo.InvariantCulture, out int g)) _setup.Media = g == 0 ? MediaType.Continuous : MediaType.Gap;
        else
        {
            _b.Add(ImportOutcome.Approximated, "setup.media", location, null, "Q" + gap);
            return;
        }
        _b.Add(ImportOutcome.Taken, "setup", location, null, "Q");
        if (p.Count > 2 && PrinterDataReader.Int(p, 2) is { } offset and not 0)
            _b.Add(ImportOutcome.Approximated, "ignored", location, null, "Q …," + offset.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>I8,p2,p3: Zeichensatz (p2: Codepage), p3 Ländercode (wird nicht ausgewertet).</summary>
    private void CharacterSet(List<string> p, string location)
    {
        string page = p.Count > 1 ? p[1].Trim() : "";
        int? codePage = page switch
        {
            "0" => 437,
            "1" => 850,
            "2" => 852,
            "3" => 860,
            "4" => 863,
            "5" => 865,
            "6" => 857,
            "7" => 861,
            "8" => 862,
            "9" => 855,
            "10" => 866,
            "11" => 737,
            "12" => 851,
            "13" => 869,
            "A" => 1252,
            "B" => 1250,
            "C" => 1251,
            "D" => 1253,
            "E" => 1254,
            "F" => 1255,
            _ => null,
        };
        if (p.Count == 0 || p[0].Trim() != "8" || codePage is null || PrinterLabelBuilder.EncodingFor(codePage.Value) is not { } encoding)
        {
            _b.Add(ImportOutcome.Approximated, "encoding", location, null, "I" + string.Join(",", p));
            return;
        }
        _encoding = encoding;
        _encodingGiven = true;
        _b.Add(ImportOutcome.Taken, "setup", location, null, "I");
    }

    // ================= Objekte =================

    /// <summary>A p1,p2,p3,p4,p5,p6,p7,DATA: Lage, Drehung (0–3 im Uhrzeigersinn), Schrift, Vergrößerung waagerecht/senkrecht, N/R.</summary>
    private void Text(List<string> p, string location)
    {
        if (p.Count < 8 || Ints(p, 3) is not { } v)
        {
            Syntax(location);
            return;
        }
        string font = p[3].Trim();
        // Vergrößerung begrenzt, damit Zellbreite und -höhe nicht überlaufen
        int h = Math.Clamp(PrinterDataReader.Int(p, 4) ?? 1, 1, MaxMultiplier), vm = Math.Clamp(PrinterDataReader.Int(p, 5) ?? 1, 1, MaxMultiplier);
        bool reverse = p[6].Trim() is "R" or "r";
        var (content, sample) = Data(string.Join(",", p.Skip(7)), location);
        var (cellW, cellH) = FontCell(font);
        string? approximated = font.Length == 1 && s_fonts.ContainsKey(font[0]) ? "EPL2 " + font : "EPL2 " + font + " (?)";
        _b.Text(_buffer, content, sample, v[0], v[1], v[2], cellW * h, cellH * vm, reverse, location, approximated);
    }

    /// <summary>Zelle einer Schrift bei der Auflösung der Datei; unbekannte (geladene) Schriften wie Schrift 3.</summary>
    private (int Width, int Height) FontCell(string font)
    {
        var cell = font.Length == 1 && s_fonts.TryGetValue(font[0], out var known) ? known : s_fonts['3'];
        return _b.Dpi switch
        {
            >= 600 => (cell.W300 * 2, cell.H300 * 2),
            >= 300 => (cell.W300, cell.H300),
            _ => (cell.W203, cell.H203),
        };
    }

    /// <summary>B p1,p2,p3,p4,p5,p6,p7,p8,DATA: Lage, Drehung, Art, schmaler und breiter Strich, Höhe, Klartext B/N.</summary>
    private void Barcode(List<string> p, string location)
    {
        if (p.Count < 9 || Ints(p, 3) is not { } v)
        {
            Syntax(location);
            return;
        }
        string type = p[3].Trim();
        if (!s_barcodes.TryGetValue(type, out var kind))
        {
            _b.Add(ImportOutcome.Missing, "barcode.unsupported", location, null, "B…," + type);
            return;
        }
        int narrow = PrinterDataReader.Int(p, 4) ?? 2, wide = PrinterDataReader.Int(p, 5) ?? narrow * 3, height = PrinterDataReader.Int(p, 6) ?? 50;
        var (content, sample) = Data(string.Join(",", p.Skip(8)), location);
        var item = new BarcodeItem
        {
            Symbology = kind.Symbology,
            Content = content,
            CheckDigit = kind.CheckDigit,
            ModuleWidthDots = Math.Clamp(narrow, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots),
            HeightMm = _b.Mm(Math.Max(1, height)),
            HumanReadable = p[7].Trim() is "B" or "b" ? HumanReadablePosition.Below : HumanReadablePosition.None,
        };
        if (narrow != item.ModuleWidthDots) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "p5=" + narrow.ToString(CultureInfo.InvariantCulture));
        if (!s_fixedRatio.Contains(type) && narrow > 0)
        {
            double ratio = (double)wide / narrow;
            item.Ratio = Math.Clamp(ratio, BarcodeItem.MinRatio, BarcodeItem.MaxRatio);
            if (Math.Abs(ratio - item.Ratio) > 1e-9) _b.Add(ImportOutcome.Approximated, "barcode.ratio", location, null, ratio.ToString("0.##", CultureInfo.InvariantCulture));
        }
        if (kind.Approximated) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "B…," + type);
        _b.Barcode(_buffer, item, sample, v[0], v[1], v[2], location, kind.Symbology.ToString());
    }

    /// <summary>
    /// b p1,p2,Art,Optionen…,"DATA": 2D-Codes – Q (QR), D (Data Matrix), P (PDF417), A (Aztec), M (MaxiCode). Ausgewertet
    /// werden bei QR die Optionen s (Modulgröße) und e (Fehlerkorrektur), bei Data Matrix h (Modulgröße); Größen der übrigen
    /// Codes sind angenähert.
    /// </summary>
    private void Barcode2D(List<string> p, string location)
    {
        if (p.Count < 4 || Ints(p, 2) is not { } v)
        {
            Syntax(location);
            return;
        }
        string type = p[2].Trim();
        Symbology? symbology = type switch
        {
            "Q" => Symbology.QrCode,
            "D" => Symbology.DataMatrix,
            "P" => Symbology.Pdf417,
            "A" => Symbology.Aztec,
            "M" => Symbology.MaxiCode,
            _ => null,
        };
        if (symbology is null)
        {
            _b.Add(ImportOutcome.Missing, "barcode.unsupported", location, null, "b…," + type);
            return;
        }
        int dataIndex = p.FindIndex(3, s => s.TrimStart().StartsWith('"'));
        if (dataIndex < 0)
        {
            Syntax(location);
            return;
        }
        var (content, sample) = Data(string.Join(",", p.Skip(dataIndex)), location);
        var item = new BarcodeItem { Symbology = symbology.Value, Content = content, HumanReadable = HumanReadablePosition.None };
        bool sized = false;
        foreach (var option in p.Skip(3).Take(dataIndex - 3).Select(o => o.Trim()).Where(o => o.Length > 1))
        {
            char key = option[0];
            string value = option[1..];
            if (symbology == Symbology.QrCode && key == 's' && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int scale))
            {
                item.ModuleWidthDots = Math.Clamp(scale, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
                sized = scale == item.ModuleWidthDots;
            }
            else if (symbology == Symbology.QrCode && key == 'e')
            {
                item.QrErrorCorrection = value.ToUpperInvariant() switch
                {
                    "L" => QrErrorCorrection.L,
                    "Q" => QrErrorCorrection.Q,
                    "H" => QrErrorCorrection.H,
                    _ => QrErrorCorrection.M,
                };
            }
            else if (symbology == Symbology.DataMatrix && key == 'h' && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int cell))
            {
                item.ModuleWidthDots = Math.Clamp(cell, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
                sized = cell == item.ModuleWidthDots;
            }
        }
        if (!sized) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "b…," + type);
        _b.Barcode(_buffer, item, sample, v[0], v[1], 0, location, symbology.Value.ToString());
    }

    /// <summary>LO/LW/LE p1,p2,p3,p4: Balken schwarz, weiß (löscht) bzw. XOR.</summary>
    private void Line(string command, List<string> p, string location)
    {
        if (Ints(p, 4) is not { } v)
        {
            Syntax(location);
            return;
        }
        if (command == "LE") _b.Inverse(_buffer, v[0], v[1], v[2], v[3], location);
        else _b.Bar(_buffer, v[0], v[1], v[2], v[3], command == "LW", location);
    }

    /// <summary>GW p1,p2,p3,p4,DATA: Grafik binär, p3 Bytes je Zeile, p4 Zeilen, ein gelöschtes Bit ist schwarz.</summary>
    private void Graphic()
    {
        string location = Here("GW");
        _reader.ReadBytes(2);
        string? header = _reader.ReadUntil((byte)',', 4);
        if (header is null || Ints(Params(header), 4) is not { } v || v[2] <= 0 || v[3] <= 0)
        {
            _reader.SkipRestOfLine();
            Syntax(location);
            return;
        }
        long bytes = (long)v[2] * v[3];
        if (bytes > _reader.Remaining)
        {
            // Mehr Daten angekündigt, als die Datei hat: nicht den Rest der Datei als Grafik verschlucken
            _reader.SkipRestOfLine();
            _b.Add(ImportOutcome.Missing, "graphic.invalid", location);
            return;
        }
        byte[] data = _reader.ReadBytes(bytes);
        _reader.SkipRestOfLine();
        if (!_b.ReserveGraphic(v[2] * 8L, v[3], location)) return;
        var bitmap = PrinterBitmap.FromRows(data, v[2], v[3], oneIsBlack: false);
        _b.Image(_buffer, bitmap, v[0], v[1], false, location);
    }

    /// <summary>GM"name"p1: legt eine PCX-Grafik im Drucker ab (p1 Bytes folgen) – nicht übernommen, die Daten werden übersprungen.</summary>
    private void StoreGraphic()
    {
        string location = Here("GM");
        string head = _reader.PeekLine().Length > 0 ? Encoding.Latin1.GetString(_reader.PeekLine()) : "";
        int close = head.IndexOf('"', 3);
        if (head.Length > 3 && head[2] == '"' && close > 0)
        {
            _reader.ReadBytes(close + 1);
            string sizeText = _reader.ReadLine();
            string name = head[3..close];
            if (int.TryParse(sizeText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size > 0)
            {
                // Die Daten beginnen nach dem Zeilenende des Befehls
                _reader.ReadBytes(size);
            }
            _b.Add(ImportOutcome.Missing, "graphic.stored", location, null, name);
            return;
        }
        _reader.SkipRestOfLine();
        Syntax(location);
    }

    /// <summary>
    /// ES"Name"p1p2p3 und je Zeichen a b c DATA: legt eine Schrift im Drucker ab – nicht übernommen, die Binärdaten werden
    /// übersprungen. p1 = Zahl der Zeichen, p2 = Drehung (02 = beide Lagen: jedes Zeichen zweimal), p3 = Höhe in Punkten;
    /// a = Stelle im Zeichensatz, b = Abstand zum nächsten Zeichen, c = Breite in Punkten; je Byte ein Wert. DATA = p3 Zeilen
    /// zu je c Punkten, auf ganze Bytes aufgerundet (Lesart, siehe limitations.md).
    /// Quelle: „EPL2 Programmer's Manual“, Zebra, 980352-001 Rev. A, ES – Store Soft Font (S. 3-35 … 3-37).
    /// </summary>
    private void StoreFont()
    {
        string location = Here("ES");
        var line = _reader.PeekLine();
        int close = line.Length > 3 && line[2] == '"' ? line[3..].IndexOf((byte)'"') + 3 : -1;
        if (close < 3)
        {
            _reader.SkipRestOfLine();
            Syntax(location);
            return;
        }
        string name = Encoding.Latin1.GetString(line[3..close]);
        _reader.ReadBytes(close + 1);
        byte[] head = _reader.ReadBytes(3);
        bool complete = head.Length == 3;
        if (complete)
        {
            int characters = head[0] * (head[1] == 2 ? 2 : 1), height = head[2];
            for (int i = 0; i < characters && complete; i++)
            {
                byte[] character = _reader.ReadBytes(3);
                long bytes = (long)height * (((character.Length == 3 ? character[2] : 0) + 7) / 8);
                complete = character.Length == 3 && bytes <= _reader.Remaining;
                if (complete) _reader.ReadBytes(bytes);
            }
        }
        // Danach beginnt der nächste Befehl auf einer neuen Zeile
        _reader.SkipRestOfLine();
        if (complete) _b.Add(ImportOutcome.Missing, "ignored", location, null, "ES\"" + name + "\"");
        else _b.Add(ImportOutcome.Missing, "syntax", location);
    }

    // ================= Variablen, Zähler, Formulare =================

    /// <summary>Vnn,p1,p2,"Frage": Variable nn mit Länge und Ausrichtung.</summary>
    private void DeclareVariable(string line, string location)
    {
        var p = Params(line);
        string name = p[0].Trim();
        if (name.Length != 3 || !char.IsAsciiDigit(name[1]) || !char.IsAsciiDigit(name[2]))
        {
            Syntax(location);
            return;
        }
        var variable = new PromptVariable { Name = name, Prompt = p.Count > 3 ? Unquote(string.Join(",", p.Skip(3))) : "" };
        Target.Variables.RemoveAll(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        Target.Variables.Add(variable);
        Target.Samples[name] = new string('X', Math.Clamp(PrinterDataReader.Int(p, 1) ?? 1, 1, 10));
        _b.Add(ImportOutcome.Taken, "variable", location, null, name);
    }

    /// <summary>Cn,p1,p2,p3,"Frage": Zähler n mit Stellen, Ausrichtung und Schritt (z. B. +1).</summary>
    private void DeclareCounter(string line, string location)
    {
        var p = Params(line);
        string name = p[0].Trim();
        if (name.Length != 2 || !char.IsAsciiDigit(name[1]) || p.Count < 4
            || !int.TryParse(p[3].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int step) || step == 0)
        {
            Syntax(location);
            return;
        }
        int digits = Math.Clamp(PrinterDataReader.Int(p, 1) ?? 1, 1, CounterVariable.MaxDigits);
        var counter = new CounterVariable
        {
            Name = name,
            Step = step,
            Start = 1,
            PromptForStart = true,
            Description = p.Count > 4 ? Unquote(string.Join(",", p.Skip(4))) : "",
        };
        Target.Variables.RemoveAll(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        Target.Variables.Add(counter);
        Target.Samples[name] = "1".PadLeft(digits, '0');
        // Der Startwert kommt erst beim Druck (nach ?); ohne Wert gilt 1
        _b.Add(ImportOutcome.Approximated, "counter", location, null, name);
    }

    /// <summary>Der Puffer, in den Befehle gerade schreiben (beim Speichern eines Formulars dessen Puffer).</summary>
    private LabelBuffer Target => _buffer;

    private void StartForm(string name, string location)
    {
        FlushRecalled();
        if (_storing is not null) EndForm();
        _saved = (_buffer, _setup);
        _buffer = new LabelBuffer();
        _setup = _setup.Copy();
        _storing = new StoredForm(name, _buffer, _setup, _reader.Line);
        _b.Add(ImportOutcome.Taken, "form", location, null, name);
    }

    private void EndForm()
    {
        var form = _storing!;
        _storing = null;
        if (!_forms.ContainsKey(form.Name)) _formOrder.Add(form.Name);
        _forms[form.Name] = form;
        (_buffer, _setup) = _saved!.Value;
        _saved = null;
    }

    private void Recall(string name, string location)
    {
        FlushRecalled();
        if (!_forms.TryGetValue(name, out var form))
        {
            _b.Add(ImportOutcome.Missing, "form.missing", location, null, name);
            return;
        }
        form.Recalled = true;
        _recalled = form;
        _buffer = _b.CopyBuffer(form.Buffer);
        _setup = form.Setup.Copy();
        _valuesExpected = 0;
        _valuesTaken = 0;
        _b.Add(ImportOutcome.Taken, "form", location, null, name);
    }

    /// <summary>Ein Wert nach <c>?</c>: in der Reihenfolge der Variablen und Zähler des Formulars.</summary>
    private void TakeValue(string value)
    {
        var variable = _buffer.Variables[_valuesTaken++];
        string text = PrinterLabelBuilder.Decode(value, _encoding);
        switch (variable)
        {
            case PromptVariable prompt:
                prompt.DefaultValue = text;
                _buffer.Samples[prompt.Name] = text;
                break;
            case CounterVariable counter when long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long start):
                counter.Start = start;
                counter.PromptForStart = false;
                if (text.Trim().StartsWith('0') && text.Trim().Length > 1) counter.Digits = Math.Min(text.Trim().Length, CounterVariable.MaxDigits);
                _buffer.Samples[counter.Name] = text.Trim();
                break;
            default:
                _b.Add(ImportOutcome.Approximated, "form.value", Here("?"), null, variable.Name);
                break;
        }
        if (_valuesTaken == _valuesExpected) _b.Add(ImportOutcome.Taken, "form.values", Here("?"), null, PrinterLabelBuilder.Number(_valuesTaken));
    }

    /// <summary>Ein abgerufenes Formular ohne eigenes P druckt mit der Menge aus dem Formular.</summary>
    private void FlushRecalled()
    {
        if (_recalled is not { } form) return;
        _recalled = null;
        _valuesExpected = 0;
        _b.Emit(_buffer, _setup, _b.Location(_reader.Line, "FR"), form.Quantity, form.Copies, form.Name);
        _buffer = new LabelBuffer();
    }

    /// <summary>P p1[,p2]: druckt den Bildspeicher p1-mal (Sätze) mit je p2 Kopien.</summary>
    private void Print(List<string> p, string location)
    {
        long quantity = Math.Max(1, PrinterDataReader.Int(p, 0) ?? 1), copies = Math.Max(1, PrinterDataReader.Int(p, 1) ?? 1);
        if (_storing is { } form)
        {
            form.Quantity = quantity;
            form.Copies = copies;
            return;
        }
        string? name = _recalled?.Name;
        _recalled = null;
        _valuesExpected = 0;
        _b.Emit(_buffer, _setup, location, quantity, copies, name);
    }

    // ================= Daten =================

    /// <summary>
    /// Daten eines Feldes: Texte in Anführungszeichen (<c>\"</c> = Anführungszeichen, <c>\\</c> = Backslash), Variablen
    /// <c>Vnn</c> und Zähler <c>Cn</c>, auch hintereinander. Ergebnis: Inhalt mit Platzhaltern und ein Beispielwert.
    /// </summary>
    private (string Content, string Sample) Data(string raw, string location)
    {
        var content = new StringBuilder();
        var sample = new StringBuilder();
        int i = 0;
        while (i < raw.Length)
        {
            char c = raw[i];
            if (c is ' ' or '\t')
            {
                i++;
                continue;
            }
            if (c == '"')
            {
                var literal = new StringBuilder();
                i++;
                while (i < raw.Length && raw[i] != '"')
                {
                    if (raw[i] == '\\' && i + 1 < raw.Length) i++;
                    literal.Append(raw[i++]);
                }
                i++;
                string text = PrinterLabelBuilder.Decode(literal.ToString(), _encoding);
                if (text.Any(ch => ch > 0x7F)) _nonAscii = true;
                content.Append(PrinterLabelBuilder.Literal(text));
                sample.Append(text);
                continue;
            }
            if (c == 'V' && i + 2 < raw.Length && char.IsAsciiDigit(raw[i + 1]) && char.IsAsciiDigit(raw[i + 2]))
            {
                Reference(raw.Substring(i, 3), content, sample, location, counter: false);
                i += 3;
                continue;
            }
            if (c == 'C' && i + 1 < raw.Length && char.IsAsciiDigit(raw[i + 1]))
            {
                Reference(raw.Substring(i, 2), content, sample, location, counter: true);
                i += 2;
                continue;
            }
            if (c == 'T' && i + 1 < raw.Length && raw[i + 1] is 'T' or 'D')
            {
                // Uhrzeit bzw. Datum des Druckers (Formate aus TT/TD) – nicht übernommen
                _b.Add(ImportOutcome.Approximated, "expression", location, null, raw.Substring(i, 2));
                i += 2;
                continue;
            }
            _b.Add(ImportOutcome.Approximated, "syntax.part", location, null, PrinterLabelBuilder.Shorten(raw[i..], 24));
            string rest = PrinterLabelBuilder.Decode(raw[i..], _encoding);
            content.Append(PrinterLabelBuilder.Literal(rest));
            sample.Append(rest);
            break;
        }
        return (content.ToString(), sample.ToString());
    }

    private void Reference(string name, StringBuilder content, StringBuilder sample, string location, bool counter)
    {
        if (!_buffer.Variables.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            // Ohne Erklärung (V bzw. C) eine Variable mit Abfrage
            Variable variable = counter ? new CounterVariable { Name = name, PromptForStart = true } : new PromptVariable { Name = name };
            _buffer.Variables.Add(variable);
            _buffer.Samples[name] = counter ? "1" : "X";
            _b.Add(ImportOutcome.Approximated, counter ? "counter" : "variable", location, null, name);
        }
        content.Append(Template.Placeholder(name));
        sample.Append(_buffer.Samples.TryGetValue(name, out var value) ? value : "");
    }

    // ================= Hilfen =================

    private void Syntax(string location) => _b.Add(ImportOutcome.Missing, "syntax", location);

    private static List<string> Params(string text) => PrinterDataReader.SplitParameters(text);

    private static int? Int(string text) => PrinterDataReader.Int([text], 0);

    private static int[]? Ints(List<string> p, int count)
    {
        if (p.Count < count) return null;
        var values = new int[count];
        for (int i = 0; i < count; i++)
        {
            // Werte weit außerhalb jedes Etiketts sind ein Fehler der Datei (Schutz vor Überlauf beim Rechnen)
            if (PrinterDataReader.Int(p, i) is not { } value || !PrinterLabelBuilder.InRange(value)) return null;
            values[i] = value;
        }
        return values;
    }

    /// <summary>Name in Anführungszeichen (z. B. <c>"FORM1"</c>); ohne Anführungszeichen der Text selbst.</summary>
    private static string Quoted(string text) => Unquote(text.Trim());

    private static string Unquote(string text)
    {
        text = text.Trim();
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') text = text[1..^1];
        return text.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
    }

    /// <summary>Befehlsname für den Bericht (Buchstaben am Anfang, höchstens zwei).</summary>
    private static string Head(string line)
    {
        int n = 0;
        while (n < line.Length && n < 2 && (char.IsAsciiLetter(line[n]) || line[n] is '^' or '?' or ';')) n++;
        return n == 0 ? PrinterLabelBuilder.Shorten(line, 8) : line[..n];
    }
}
