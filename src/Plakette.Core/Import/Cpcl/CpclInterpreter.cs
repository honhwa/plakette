// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Printer;
using Plakette.Core.Model;

namespace Plakette.Core.Import.Cpcl;

/// <summary>
/// Liest CPCL wie ein Drucker, ohne zu drucken: Jede Etikett-Sitzung (<c>! 0 200 200 Höhe Menge</c> bis <c>PRINT</c>) wird ein
/// Etikett. Texte in den eingebauten Schriften, 1D-Barcodes, QR und PDF417, Linien, Rahmen, invertierte Bereiche und
/// Grafiken (<c>EG</c> hex, <c>CG</c> binär); <c>COUNT</c> macht aus der Zahl am Ende des vorigen Feldes einen Zähler.
/// Quelle: „CPCL Programming Guide for Link-OS-Enabled Printers“, Zebra, P1073699-001 Rev. A – 6.1 Label Session Details,
/// 6.2 Units (IN-DOTS, IN-INCHES, IN-CENTIMETERS, IN-MILLIMETERS), 6.3/6.4 TEXT und Schriften, 6.5 BOX, 6.8 BARCODE
/// (Arten und Verhältnisse), 6.9 BARCODE-TEXT, 6.10 2D-Barcodes (QR, PDF-417), 6.11 EXPANDED-/COMPRESSED-GRAPHICS,
/// 6.14 INVERSE-LINE, 6.17 LINE, 6.18 SETMAG, 6.19 Justification (CENTER, LEFT, RIGHT), 6.20 PAGE-WIDTH, 6.21 COUNT,
/// 9.4 CONTRAST, 9.6 FORM, 9.8 GAP-SENSE/BAR-SENSE, 9.9 JOURNAL, 9.23 SPEED.
/// </summary>
internal sealed class CpclInterpreter
{
    /// <summary>
    /// Höhe der eingebauten Schriften (Schrift/Größe → Punkte bei 203 dpi), Tabelle der Schriften in 6.3. Andere Auflösungen
    /// werden umgerechnet; die Zeichenbreite nennt die Tabelle nicht (die Breite bleibt angenähert).
    /// </summary>
    private static readonly Dictionary<(int Font, int Size), int> s_fontHeights = new()
    {
        [(0, 0)] = 9, [(0, 1)] = 9, [(0, 2)] = 18, [(0, 3)] = 18, [(0, 4)] = 18, [(0, 5)] = 18, [(0, 6)] = 27,
        [(1, 0)] = 48, [(2, 0)] = 12,
        [(4, 0)] = 47, [(4, 1)] = 94, [(4, 2)] = 45, [(4, 3)] = 90, [(4, 4)] = 180, [(4, 5)] = 270, [(4, 6)] = 360, [(4, 7)] = 450,
        [(5, 0)] = 24, [(5, 1)] = 48, [(5, 2)] = 46, [(5, 3)] = 92,
        [(6, 0)] = 27, [(7, 0)] = 24, [(7, 1)] = 48,
    };

    /// <summary>Barcodearten von <c>BARCODE</c> (6.8) → Plakette, mit Prüfziffer bzw. angenähert.</summary>
    private static readonly Dictionary<string, (Symbology Symbology, bool CheckDigit, bool Approximated)> s_barcodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UPCA"] = (Symbology.UpcA, false, false),
        ["UPCA2"] = (Symbology.UpcAPlus2, false, false),
        ["UPCA5"] = (Symbology.UpcAPlus5, false, false),
        ["UPCE"] = (Symbology.UpcE, false, false),
        ["UPCE2"] = (Symbology.UpcEPlus2, false, false),
        ["UPCE5"] = (Symbology.UpcEPlus5, false, false),
        ["EAN13"] = (Symbology.Ean13, false, false),
        ["EAN132"] = (Symbology.Ean13Plus2, false, false),
        ["EAN135"] = (Symbology.Ean13Plus5, false, false),
        ["EAN8"] = (Symbology.Ean8, false, false),
        ["EAN82"] = (Symbology.Ean8Plus2, false, false),
        ["EAN85"] = (Symbology.Ean8Plus5, false, false),
        ["39"] = (Symbology.Code39, false, false),
        ["39C"] = (Symbology.Code39, true, false),
        ["F39"] = (Symbology.Code39FullAscii, false, false),
        ["F39C"] = (Symbology.Code39FullAscii, true, false),
        ["93"] = (Symbology.Code93, false, false),
        ["I2OF5"] = (Symbology.Interleaved2of5, false, false),
        ["I2OF5C"] = (Symbology.Interleaved2of5, true, false),
        ["I2OF5G"] = (Symbology.Interleaved2of5, true, true),
        ["128"] = (Symbology.Code128, false, false),
        ["UCCEAN128"] = (Symbology.Gs1_128, false, false),
        ["CODABAR"] = (Symbology.Codabar, false, false),
        ["CODABAR16"] = (Symbology.Codabar, true, true),
        ["MSI"] = (Symbology.Msi, false, false),
        ["MSI10"] = (Symbology.Msi, true, false),
        ["MSI1010"] = (Symbology.Msi, true, true),
        ["MSI1110"] = (Symbology.Msi, true, true),
        ["POSTNET"] = (Symbology.Postnet, false, false),
    };

    private enum Justify
    {
        Left,
        Center,
        Right,
    }

    private readonly PrinterDataReader _reader;
    private readonly PrinterLabelBuilder _b;
    private LabelBuffer _buffer = new();
    private PrinterSetupState _setup = new();
    private int _sessionLine;
    private bool _inSession;
    private long _quantity = 1;
    private int _unitScale = 1;
    private double _unitDots = 1;
    private int _magW, _magH;
    private Justify _justify = Justify.Left;
    private double? _justifyRange;
    private bool _humanReadable;
    private LabelItem? _lastField;
    private int _counters;
    private Encoding _encoding;
    private bool _encodingGiven;
    private bool _nonAscii;

    public CpclInterpreter(byte[] data, PrinterLabelBuilder builder)
    {
        _reader = new PrinterDataReader(data);
        _b = builder;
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
            if (_inSession && (peek.StartsWith("CG "u8) || peek.StartsWith("COMPRESSED-GRAPHICS "u8)))
            {
                CompressedGraphic();
                continue;
            }
            string line = _reader.ReadLine();
            if (line.Trim().Length == 0) continue;
            Handle(line.Trim());
        }
        if (_inSession)
        {
            _b.Add(ImportOutcome.Approximated, "session.unterminated", _b.Location(_sessionLine, "!"));
            EndSession(_b.Location(_sessionLine, "!"));
        }
        if (_nonAscii && !_encodingGiven) _b.Once(ImportOutcome.Approximated, "encoding", null, "437");
        return _b.Finish(sourceName);
    }

    private string Here(string command) => _b.Location(_reader.Line, command);

    private void Handle(string line)
    {
        var tokens = Tokens(line);
        string command = tokens[0].ToUpperInvariant();
        string location = Here(tokens[0]);
        if (command.StartsWith(';'))
        {
            _buffer.Comments.Append(line.TrimStart(';').Trim()).Append('\n');
            _b.Once(ImportOutcome.Taken, "comment", location);
            return;
        }
        if (command == "!")
        {
            Session(tokens, line, location);
            return;
        }
        if (!_inSession)
        {
            _b.Add(ImportOutcome.Missing, "outsideSession", location, null, PrinterLabelBuilder.Shorten(line, 24));
            return;
        }
        switch (command)
        {
            case "TEXT" or "T":
                Text(line, 5, 0, location);
                return;
            case "TEXT90" or "T90" or "VTEXT" or "VT":
                Text(line, 5, 3, location);
                return;
            case "TEXT180" or "T180":
                Text(line, 5, 2, location);
                return;
            case "TEXT270" or "T270":
                Text(line, 5, 1, location);
                return;
            case "BARCODE" or "B":
                Barcode(line, tokens, 0, location);
                return;
            case "VBARCODE" or "VB":
                Barcode(line, tokens, 3, location);
                return;
            case "BARCODE-TEXT" or "BT":
                _humanReadable = !(tokens.Count > 1 && tokens[1].Equals("OFF", StringComparison.OrdinalIgnoreCase));
                if (_humanReadable && tokens.Count > 1) _b.Once(ImportOutcome.Approximated, "barcode.approximated", location, "BT");
                return;
            case "BOX":
                Box(tokens, location);
                return;
            case "LINE" or "L":
                Line(tokens, location, inverse: false);
                return;
            case "INVERSE-LINE" or "IL":
                Line(tokens, location, inverse: true);
                return;
            case "EXPANDED-GRAPHICS" or "EG":
                ExpandedGraphic(tokens, location);
                return;
            case "PAGE-WIDTH" or "PW":
                if (Value(tokens, 1) is { } width and > 0)
                {
                    _setup.WidthDots = Dots(width);
                    _b.Add(ImportOutcome.Taken, "setup", location, null, tokens[0]);
                }
                else Syntax(location);
                return;
            case "CONTRAST":
                if (Int(tokens, 1) is { } contrast and >= 0 and <= 3)
                {
                    // 9.4: 0/1/2/3 entsprechen der Schwärzung 10/20/30/30
                    _setup.Darkness = Math.Min(contrast, 2) * 10 + 10;
                    _b.Add(ImportOutcome.Taken, "setup", location, null, tokens[0]);
                }
                else Syntax(location);
                return;
            case "TONE":
                _b.Add(ImportOutcome.Approximated, "setup.darkness", location, null, PrinterLabelBuilder.Shorten(line, 24));
                return;
            case "SPEED":
                if (Int(tokens, 1) is { } speed and >= 0 and <= 5)
                {
                    // 9.23: Stufen 0 … 5, wie der Erzeuger als Zoll/s − 1 gelesen (die Geschwindigkeit je Stufe hängt vom Gerät ab)
                    _setup.SpeedIps = speed + 1;
                    _b.Add(ImportOutcome.Approximated, "setup.speed", location, null, tokens[0] + " " + tokens[1]);
                }
                else Syntax(location);
                return;
            case "GAP-SENSE":
                _setup.Media = MediaType.Gap;
                _b.Add(ImportOutcome.Taken, "setup", location, null, tokens[0]);
                return;
            case "BAR-SENSE":
                _setup.Media = MediaType.BlackMark;
                _b.Add(ImportOutcome.Taken, "setup", location, null, tokens[0]);
                return;
            case "JOURNAL":
                _setup.Media = MediaType.Continuous;
                _b.Add(ImportOutcome.Taken, "setup", location, null, tokens[0]);
                return;
            case "FORM":
                _setup.Media ??= MediaType.Gap;
                return;
            case "PRINT":
                EndSession(location);
                return;
            case "SETMAG":
                _magW = Int(tokens, 1) ?? 0;
                _magH = Int(tokens, 2) ?? 0;
                return;
            case "CENTER":
                SetJustify(Justify.Center, tokens, location);
                return;
            case "RIGHT":
                SetJustify(Justify.Right, tokens, location);
                return;
            case "LEFT":
                SetJustify(Justify.Left, tokens, location);
                return;
            case "IN-DOTS":
                Units(1, tokens[0], location);
                return;
            case "IN-INCHES":
                Units(_b.Dpi, tokens[0], location);
                return;
            case "IN-CENTIMETERS":
                Units(_b.Dpi / 2.54, tokens[0], location);
                return;
            case "IN-MILLIMETERS":
                Units(_b.Dpi / 25.4, tokens[0], location);
                return;
            case "COUNT":
                Count(tokens, location);
                return;
            case "ENCODING":
                if (tokens.Count > 1 && tokens[1].Replace("-", "", StringComparison.Ordinal).Equals("UTF8", StringComparison.OrdinalIgnoreCase))
                {
                    _encoding = new UTF8Encoding(false, false);
                    _encodingGiven = true;
                    _b.Add(ImportOutcome.Taken, "setup", location, null, tokens[0]);
                }
                else _b.Add(ImportOutcome.Approximated, "encoding", location, null, PrinterLabelBuilder.Shorten(line, 24));
                return;
            case "CONCAT" or "VCONCAT" or "MULTILINE" or "ML" or "SCALE-TEXT" or "ST" or "SCALE-TO-FIT" or "STF" or "PCX" or "COUNTRY" or "SETBOLD"
                or "SETSP" or "UNDERLINE" or "ROTATE":
                _b.Add(ImportOutcome.Missing, "block", location, null, tokens[0]);
                return;
            case "ENDCONCAT" or "ENDML" or "ENDQR" or "ENDPDF":
                return;
            case "PREFEED" or "POSTFEED" or "PRESENT-AT" or "PACE" or "NO-PACE" or "WAIT" or "BEEP" or "TIMEOUT" or "ON-OUT-OF-PAPER" or "ON-FEED"
                or "SETFF" or "LABEL" or "MCR" or "TENSION" or "UTILITIES" or "END" or "ABORT" or "POSTTENSION" or "PRETENSION":
                _b.Add(ImportOutcome.Missing, "ignored", location, null, tokens[0]);
                return;
        }
        _b.Add(ImportOutcome.Missing, "unknown", location, null, PrinterLabelBuilder.Shorten(line, 24));
    }

    // ================= Sitzung =================

    /// <summary>
    /// 6.1: <c>! &lt;Versatz&gt; &lt;waagerechte Auflösung&gt; &lt;senkrechte Auflösung&gt; &lt;Höhe&gt; &lt;Menge&gt;</c>. 200 = volle
    /// Auflösung (jeder Wert außer 100), 100 = halbe: dann zählt jede Einheit zwei Punkte. <c>! U1 …</c> und
    /// <c>! UTILITIES</c> sind Druckerverwaltung.
    /// </summary>
    private void Session(List<string> tokens, string line, string location)
    {
        if (!CpclImporter.SessionHeader().IsMatch(line))
        {
            _b.Add(ImportOutcome.Missing, "utility", location, null, PrinterLabelBuilder.Shorten(line, 24));
            return;
        }
        if (_inSession)
        {
            _b.Add(ImportOutcome.Approximated, "session.unterminated", _b.Location(_sessionLine, "!"));
            EndSession(location);
        }
        _inSession = true;
        _sessionLine = _reader.Line;
        _buffer = new LabelBuffer();
        _setup = new PrinterSetupState();
        _lastField = null;
        _unitDots = 1;
        _magW = _magH = 0;
        _justify = Justify.Left;
        _justifyRange = null;
        _humanReadable = false;
        _unitScale = Int(tokens, 2) == 100 ? 2 : 1;
        if (_unitScale != 1) _b.Add(ImportOutcome.Approximated, "units", location, null, "100");
        double offset = Value(tokens, 1) ?? 0;
        _setup.HomeX = Dots(offset);
        _setup.HeightDots = Dots(Value(tokens, 4) ?? 0);
        _quantity = Math.Max(1, Int(tokens, 5) ?? 1);
        _b.Add(ImportOutcome.Taken, "session", location);
        if (offset != 0) _b.Add(ImportOutcome.Taken, "setup.offset", location, null, "!");
    }

    private void EndSession(string location)
    {
        _inSession = false;
        _b.Emit(_buffer, _setup, location, _quantity);
    }

    private void Units(double dotsPerUnit, string name, string location)
    {
        _unitDots = dotsPerUnit;
        if (_unitDots != 1) _b.Add(ImportOutcome.Taken, "units", location, null, name);
    }

    private void SetJustify(Justify justify, List<string> tokens, string location)
    {
        _justify = justify;
        _justifyRange = Value(tokens, 1) is { } range ? Dots(range) : null;
        if (justify != Justify.Left) _b.Once(ImportOutcome.Approximated, "text.align", location, tokens[0]);
    }

    // ================= Objekte =================

    /// <summary>6.3: <c>TEXT Schrift Größe x y Daten</c>; Drehung über den Befehlsnamen (gegen den Uhrzeigersinn).</summary>
    private void Text(string line, int dataIndex, int quarterTurns, string location)
    {
        var tokens = Tokens(line, dataIndex, out string data);
        if (tokens.Count < dataIndex || Value(tokens, 3) is not { } x || Value(tokens, 4) is not { } y)
        {
            Syntax(location);
            return;
        }
        int size = Int(tokens, 2) ?? 0;
        int height;
        string fontName = tokens[1];
        if (int.TryParse(tokens[1], NumberStyles.None, CultureInfo.InvariantCulture, out int font) && s_fontHeights.TryGetValue((font, size), out int known))
            height = known;
        else
        {
            // Geladene bzw. unbekannte Schrift: Größe als Punkthöhe, sonst eine mittlere Schrift
            height = size > 0 ? Math.Min(size, PrinterLabelBuilder.MaxCoordinate) : 24;
            fontName += " (?)";
        }
        height = (int)Math.Round(height * _b.Dpi / 203.0);
        // 6.18: SETMAG 1 … 16; größere Werte begrenzt (Schutz vor Überlauf)
        if (_magH > 0) height = (int)Math.Min((long)height * Math.Min(_magH, 16), PrinterLabelBuilder.MaxCoordinate);
        if (_magW > 0 && _magW != Math.Max(1, _magH)) _b.Once(ImportOutcome.Approximated, "text.fontSize", location, "SETMAG", PrinterLabelBuilder.Number(_magW));
        string text = PrinterLabelBuilder.Decode(data, _encoding);
        if (text.Any(c => c > 0x7F)) _nonAscii = true;
        int dx = Dots(x), dy = Dots(y);
        var item = _b.Text(_buffer, PrinterLabelBuilder.Literal(text), text, dx, dy, quarterTurns, 0, height, false, location, "CPCL " + fontName + "/" + size.ToString(CultureInfo.InvariantCulture));
        if (item is null) return;
        Place(item, dx, quarterTurns);
        _lastField = item;
    }

    /// <summary>6.19: CENTER bzw. RIGHT verschieben ungedrehte Felder im Bereich bis <c>range</c> (ohne Angabe die Seitenbreite).</summary>
    private void Place(LabelItem item, int x, int quarterTurns)
    {
        if (_justify == Justify.Left || quarterTurns != 0) return;
        int range = (int)Math.Round(_justifyRange ?? _setup.WidthDots ?? 0);
        if (range <= 0) return;
        using var drawing = Rendering.LabelLayout.Prepare(item, Rendering.LabelRenderer.ResolveContent(item, new ResolvedLabel(_buffer.Samples), out _), _b.Dpi);
        int width = drawing.Width;
        int left = _justify == Justify.Center ? x + (range - x - width) / 2 : range - width;
        item.X = _b.Mm(Math.Max(0, left));
    }

    /// <summary>
    /// 6.8: <c>BARCODE Art Breite Verhältnis Höhe x y Daten</c>; 6.10: <c>BARCODE QR x y [M n] [U n]</c> bzw.
    /// <c>BARCODE PDF-417 x y [XD n] [YD n] [C n] [S n]</c>, Daten in den folgenden Zeilen bis <c>ENDQR</c>/<c>ENDPDF</c>.
    /// </summary>
    private void Barcode(string line, List<string> tokens, int quarterTurns, string location)
    {
        if (tokens.Count < 2)
        {
            Syntax(location);
            return;
        }
        string type = tokens[1].ToUpperInvariant();
        if (type == "QR")
        {
            Qr(tokens, quarterTurns, location);
            return;
        }
        if (type == "PDF-417")
        {
            Pdf417(tokens, quarterTurns, location);
            return;
        }
        var t = Tokens(line, 7, out string data);
        if (t.Count < 7 || Int(t, 2) is not { } width || Int(t, 3) is not { } ratio || Value(t, 4) is not { } height
            || Value(t, 5) is not { } x || Value(t, 6) is not { } y)
        {
            Syntax(location);
            return;
        }
        if (!s_barcodes.TryGetValue(type, out var kind))
        {
            _b.Add(ImportOutcome.Missing, "barcode.unsupported", location, null, tokens[0] + " " + tokens[1]);
            return;
        }
        string text = PrinterLabelBuilder.Decode(data, _encoding);
        var item = new BarcodeItem
        {
            Symbology = kind.Symbology,
            Content = PrinterLabelBuilder.Literal(text),
            CheckDigit = kind.CheckDigit,
            ModuleWidthDots = Math.Clamp(width * _unitScale, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots),
            HeightMm = _b.Mm(Math.Max(1, Dots(height))),
            HumanReadable = _humanReadable ? HumanReadablePosition.Below : HumanReadablePosition.None,
        };
        // 6.8: Verhältnis 0–4 = 1.5:1, 2.0:1, 2.5:1, 3.0:1, 3.5:1; 20–30 = 2.0:1 … 3.0:1
        double? wide = ratio switch
        {
            >= 0 and <= 4 => 1.5 + ratio * 0.5,
            >= 20 and <= 30 => ratio / 10.0,
            _ => null,
        };
        if (wide is { } r)
        {
            item.Ratio = Math.Clamp(r, BarcodeItem.MinRatio, BarcodeItem.MaxRatio);
            if (Math.Abs(r - item.Ratio) > 1e-9) _b.Add(ImportOutcome.Approximated, "barcode.ratio", location, null, r.ToString("0.0", CultureInfo.InvariantCulture));
        }
        else _b.Add(ImportOutcome.Approximated, "barcode.ratio", location, null, ratio.ToString(CultureInfo.InvariantCulture));
        if (kind.Approximated || width * _unitScale != item.ModuleWidthDots) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, tokens[1]);
        int dx = Dots(x), dy = Dots(y);
        var added = _b.Barcode(_buffer, item, text, dx, dy, quarterTurns, location, kind.Symbology.ToString());
        if (added is null) return;
        Place(added, dx, quarterTurns);
        _lastField = added;
    }

    private void Qr(List<string> tokens, int quarterTurns, string location)
    {
        if (Value(tokens, 2) is not { } x || Value(tokens, 3) is not { } y)
        {
            Syntax(location);
            return;
        }
        int unit = 6;
        for (int i = 4; i + 1 < tokens.Count; i += 2)
            if (tokens[i].Equals("U", StringComparison.OrdinalIgnoreCase) && int.TryParse(tokens[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int u)) unit = u;
        string data = Block("ENDQR");
        var item = new BarcodeItem { Symbology = Symbology.QrCode, HumanReadable = HumanReadablePosition.None };
        if (QrData(data) is { } parsed)
        {
            item.QrErrorCorrection = parsed.Level;
            data = parsed.Data;
            if (parsed.Approximated) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "QR");
        }
        else _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "QR");
        string text = PrinterLabelBuilder.Decode(data, _encoding);
        item.Content = PrinterLabelBuilder.Literal(text);
        item.ModuleWidthDots = Math.Clamp(unit, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
        if (unit != item.ModuleWidthDots) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "U " + unit.ToString(CultureInfo.InvariantCulture));
        _b.Barcode(_buffer, item, text, Dots(x), Dots(y), quarterTurns, location, "QR");
    }

    /// <summary>
    /// 6.10: Datenzeile eines QR-Codes „&lt;Fehlerkorrektur H/Q/M/L&gt;[Maske 0–8]&lt;Eingabe A/M&gt;,&lt;Daten&gt;“. Bei A (automatisch)
    /// sind die Daten der Inhalt; bei M (manuell) folgen durch Kommas getrennte Abschnitte mit Zeichenmodus: <c>N…</c>
    /// (Ziffern), <c>A…</c> (alphanumerisch), <c>K…</c> (Kanji) und <c>Bnnnn…</c> mit genau nnnn Bytes (die Kommas
    /// enthalten dürfen). null = Kopf nicht lesbar; Approximated = ein Abschnitt war nicht sicher zu lesen (Rest als Text).
    /// </summary>
    internal static (QrErrorCorrection Level, string Data, bool Approximated)? QrData(string data)
    {
        if (data.Length < 3) return null;
        QrErrorCorrection? level = char.ToUpperInvariant(data[0]) switch
        {
            'H' => QrErrorCorrection.H,
            'Q' => QrErrorCorrection.Q,
            'M' => QrErrorCorrection.M,
            'L' => QrErrorCorrection.L,
            _ => null,
        };
        if (level is null) return null;
        int i = 1;
        if (data[i] is >= '0' and <= '8') i++;
        if (i + 1 >= data.Length || data[i + 1] != ',') return null;
        char input = char.ToUpperInvariant(data[i]);
        string rest = data[(i + 2)..];
        if (input == 'A') return (level.Value, rest, false);
        if (input != 'M') return null;
        var text = new StringBuilder(rest.Length);
        bool approximated = false;
        int p = 0;
        while (p < rest.Length)
        {
            char mode = char.ToUpperInvariant(rest[p]);
            if (mode is 'N' or 'A' or 'K')
            {
                int end = rest.IndexOf(',', p + 1);
                if (end < 0) end = rest.Length;
                text.Append(rest, p + 1, end - p - 1);
                p = end + 1;
                // Kanji: die Bytes werden im Zeichensatz der Datei gelesen, nicht als Shift-JIS
                approximated |= mode == 'K';
                continue;
            }
            if (mode == 'B' && p + 5 <= rest.Length && int.TryParse(rest.AsSpan(p + 1, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                && p + 5 + count <= rest.Length)
            {
                text.Append(rest, p + 5, count);
                p += 5 + count;
                if (p < rest.Length && rest[p] == ',') p++;
                continue;
            }
            // Unbekannter Abschnitt: der Rest bleibt als Text
            return (level.Value, text.Append(rest, p, rest.Length - p).ToString(), true);
        }
        return (level.Value, text.ToString(), approximated);
    }

    private void Pdf417(List<string> tokens, int quarterTurns, string location)
    {
        if (Value(tokens, 2) is not { } x || Value(tokens, 3) is not { } y)
        {
            Syntax(location);
            return;
        }
        int module = 2;
        int columns = 0;
        for (int i = 4; i + 1 < tokens.Count; i += 2)
        {
            if (!int.TryParse(tokens[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value)) continue;
            if (tokens[i].Equals("XD", StringComparison.OrdinalIgnoreCase)) module = value;
            else if (tokens[i].Equals("C", StringComparison.OrdinalIgnoreCase)) columns = value;
        }
        string text = PrinterLabelBuilder.Decode(Block("ENDPDF"), _encoding);
        var item = new BarcodeItem
        {
            Symbology = Symbology.Pdf417,
            Content = PrinterLabelBuilder.Literal(text),
            ModuleWidthDots = Math.Clamp(module, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots),
            Pdf417Columns = Math.Clamp(columns, 0, 30),
            HumanReadable = HumanReadablePosition.None,
        };
        _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "PDF-417");
        _b.Barcode(_buffer, item, text, Dots(x), Dots(y), quarterTurns, location, "PDF417");
    }

    /// <summary>Datenzeilen eines 2D-Codes bis zur Endezeile (verbraucht sie).</summary>
    private string Block(string end)
    {
        var lines = new List<string>();
        while (_reader.More)
        {
            _reader.BeginLine();
            string line = _reader.ReadLine();
            if (line.Trim().Equals(end, StringComparison.OrdinalIgnoreCase)) break;
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    /// <summary>6.5: <c>BOX x0 y0 x1 y1 Breite</c> – x1 gehört zum Rahmen, in Y liegt alles einen Punkt höher als angegeben.</summary>
    private void Box(List<string> tokens, string location)
    {
        if (Values(tokens, 5) is not { } v)
        {
            Syntax(location);
            return;
        }
        int x0 = Dots(v[0]), y0 = Dots(v[1]), x1 = Dots(v[2]), y1 = Dots(v[3]);
        _b.Box(_buffer, Math.Min(x0, x1), Math.Max(0, Math.Min(y0, y1) - _unitScale), (int)Math.Abs((long)x1 - x0) + _unitScale,
            (int)Math.Abs((long)y1 - y0) + _unitScale, Math.Max(1, Dots(v[4])), 0, location);
    }

    /// <summary>
    /// 6.17: <c>LINE x0 y0 x1 y1 Breite</c> – Anfangs- und Endpunkt gehören zur Linie, die Dicke ist Wert + 1 Punkte und wächst
    /// nach unten bzw. rechts (dieselbe Lesart wie der Erzeuger). 6.14: <c>INVERSE-LINE</c> invertiert denselben Bereich.
    /// </summary>
    private void Line(List<string> tokens, string location, bool inverse)
    {
        if (Values(tokens, 5) is not { } v)
        {
            Syntax(location);
            return;
        }
        int x0 = Dots(v[0]), y0 = Dots(v[1]), x1 = Dots(v[2]), y1 = Dots(v[3]);
        int thickness = Dots(v[4]) + _unitScale;
        if (x0 != x1 && y0 != y1)
        {
            if (inverse) _b.Add(ImportOutcome.Missing, "inverse", location);
            else _b.Diagonal(_buffer, x0, y0, x1, y1, thickness, location);
            return;
        }
        int x = Math.Min(x0, x1), y = Math.Min(y0, y1);
        int w = y0 == y1 ? (int)Math.Abs((long)x1 - x0) + _unitScale : thickness;
        int h = y0 == y1 ? thickness : (int)Math.Abs((long)y1 - y0) + _unitScale;
        if (inverse) _b.Inverse(_buffer, x, y, w, h, location);
        else _b.Bar(_buffer, x, y, w, h, false, location);
    }

    /// <summary>6.11: <c>EG Bytes Höhe x y Hexdaten</c> – Bit 1 = schwarz; die Zeile y wird um eins verringert.</summary>
    private void ExpandedGraphic(List<string> tokens, string location)
    {
        if (Int(tokens, 1) is not { } rowBytes || Int(tokens, 2) is not { } height || Value(tokens, 3) is not { } x || Value(tokens, 4) is not { } y
            || rowBytes <= 0 || height <= 0)
        {
            Syntax(location);
            return;
        }
        string hex = tokens.Count > 5 ? string.Concat(tokens.Skip(5)) : "";
        var data = new byte[Math.Min((long)rowBytes * height, hex.Length / 2)];
        for (int i = 0; i < data.Length; i++)
        {
            if (!byte.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out data[i]))
            {
                _b.Add(ImportOutcome.Missing, "graphic.invalid", location);
                return;
            }
        }
        Graphic(data, rowBytes, height, Dots(x), Dots(y) - 1, location);
    }

    /// <summary>6.11: <c>CG Bytes Höhe x y</c> und danach die Daten binär (Bit 1 = schwarz).</summary>
    private void CompressedGraphic()
    {
        string location = Here("CG");
        string? header = _reader.ReadUntil((byte)' ', 5);
        var tokens = header is null ? [] : Tokens(header);
        if (Int(tokens, 1) is not { } rowBytes || Int(tokens, 2) is not { } height || Value(tokens, 3) is not { } x || Value(tokens, 4) is not { } y
            || rowBytes <= 0 || height <= 0)
        {
            _reader.SkipRestOfLine();
            Syntax(location);
            return;
        }
        if ((long)rowBytes * height > _reader.Remaining)
        {
            // Mehr Daten angekündigt, als die Datei hat: nicht den Rest der Datei als Grafik verschlucken
            _reader.SkipRestOfLine();
            _b.Add(ImportOutcome.Missing, "graphic.invalid", location);
            return;
        }
        byte[] data = _reader.ReadBytes((long)rowBytes * height);
        _reader.SkipRestOfLine();
        Graphic(data, rowBytes, height, Dots(x), Dots(y) - 1, location);
    }

    private void Graphic(byte[] data, int rowBytes, int height, int x, int y, string location)
    {
        if (data.Length < (long)rowBytes * height) _b.Add(ImportOutcome.Approximated, "graphic.invalid", location);
        if (!_b.ReserveGraphic(rowBytes * 8L, height, location)) return;
        var bitmap = PrinterBitmap.FromRows(data, rowBytes, height, oneIsBlack: true);
        _b.Image(_buffer, bitmap, x, Math.Max(0, y), false, location);
    }

    /// <summary>6.21: <c>COUNT n</c> – die Zahl am Ende des vorigen Textes bzw. Barcodes zählt je Etikett um n weiter.</summary>
    private void Count(List<string> tokens, string location)
    {
        if (Int(tokens, 1) is not { } step || step == 0 || _lastField is null)
        {
            Syntax(location);
            return;
        }
        string content = _lastField switch
        {
            TextItem text => text.Content,
            BarcodeItem barcode => barcode.Content,
            _ => "",
        };
        int digits = 0;
        while (digits < content.Length && char.IsAsciiDigit(content[^(digits + 1)])) digits++;
        if (digits == 0 || digits > 18)
        {
            _b.Add(ImportOutcome.Approximated, "counter", location, null, tokens[0]);
            return;
        }
        string name = "COUNT" + (++_counters).ToString(CultureInfo.InvariantCulture);
        string number = content[^digits..];
        var counter = new CounterVariable
        {
            Name = name,
            Start = long.Parse(number, NumberStyles.None, CultureInfo.InvariantCulture),
            Step = step,
            Digits = number.Length > 1 && number[0] == '0' ? number.Length : 0,
        };
        _buffer.Variables.Add(counter);
        _buffer.Samples[name] = number;
        string replaced = content[..^digits] + Template.Placeholder(name);
        if (_lastField is TextItem t) t.Content = replaced;
        else if (_lastField is BarcodeItem b) b.Content = replaced;
        _b.Add(ImportOutcome.Taken, "counter", location, null, name);
    }

    // ================= Hilfen =================

    /// <summary>
    /// Wert in Punkten nach Einheit (6.2) und halber Auflösung: Die halbe Auflösung zählt nur für Punkte (<c>IN-DOTS</c>);
    /// Zoll, Zentimeter und Millimeter sind physische Maße und gelten unabhängig davon. Begrenzt auf
    /// <see cref="PrinterLabelBuilder.MaxCoordinate"/> (Werte werden vorher mit <see cref="Value"/> geprüft).
    /// </summary>
    private int Dots(double value) =>
        (int)Math.Clamp(Math.Round(value * Scale, MidpointRounding.AwayFromZero), -PrinterLabelBuilder.MaxCoordinate, PrinterLabelBuilder.MaxCoordinate);

    /// <summary>Punkte je Einheit der Datei.</summary>
    private double Scale => _unitDots == 1 ? _unitScale : _unitDots;

    private void Syntax(string location) => _b.Add(ImportOutcome.Missing, "syntax", location);

    private static List<string> Tokens(string line) => [.. line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>Die ersten <paramref name="count"/> Wörter und der Rest der Zeile (Daten, mit Leerzeichen) danach.</summary>
    private static List<string> Tokens(string line, int count, out string rest)
    {
        var result = new List<string>();
        int i = 0;
        while (result.Count < count && i < line.Length)
        {
            while (i < line.Length && line[i] is ' ' or '\t') i++;
            int start = i;
            while (i < line.Length && line[i] is not (' ' or '\t')) i++;
            if (i > start) result.Add(line[start..i]);
        }
        if (i < line.Length && line[i] is ' ' or '\t') i++;
        rest = i < line.Length ? line[i..] : "";
        return result;
    }

    private static int? Int(List<string> tokens, int index) => PrinterDataReader.Int(tokens, index);

    private static double? Number(List<string> tokens, int index) => index < tokens.Count ? PrinterDataReader.Number(tokens[index]) : null;

    /// <summary>Lage oder Größe in der Einheit der Datei; Werte, die weit außerhalb jedes Etiketts liegen, gelten als Fehler.</summary>
    private double? Value(List<string> tokens, int index) =>
        Number(tokens, index) is { } value && PrinterLabelBuilder.InRange(value * Scale) ? value : null;

    private double[]? Values(List<string> tokens, int count)
    {
        if (tokens.Count < count + 1) return null;
        var values = new double[count];
        for (int i = 0; i < count; i++)
        {
            if (Value(tokens, i + 1) is not { } value) return null;
            values[i] = value;
        }
        return values;
    }
}
