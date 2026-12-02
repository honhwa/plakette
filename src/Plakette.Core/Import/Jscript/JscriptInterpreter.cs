// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;

namespace Plakette.Core.Import.Jscript;

/// <summary>
/// Liest cab-JScript-Zeilen wie ein Drucker, ohne zu drucken. Quelle: cab „JScript Programming Manual“, Ausgabe 07/2026,
/// Firmware 5.48; die Abschnitte stehen an den Befehlen. Jede Zeile endet mit CR LF (1.3), Bilddaten stehen binär zwischen
/// <c>ESC .</c> (2.3, <c>ESC</c> darin verdoppelt nach 2.1), zwischen <c>ESC :</c> und <c>ESC end-of-data</c> (2.4/2.9)
/// oder in Base64. Die Zeilennummern im Bericht zählen jedes Zeilenende (LF bzw. einzelnes CR) einmal, wie ein Texteditor. Maße in mm (3.9 <c>m m</c>) bzw. Zoll
/// (<c>m i</c>); Punkte (Bilder, Barcode-Module) im Punktraster <c>dpi / 25,4</c> (Spezifikation §4.6).
/// </summary>
internal sealed class JscriptInterpreter(PrinterCodeSession session)
{
    private const byte Esc = 0x1B, Cr = 0x0D, Lf = 0x0A;

    /// <summary>Bitmap-Schriften −1 … −5: Zellbreite, -höhe in Punkten (4.16; OCR-A/-B angenähert wie −2).</summary>
    private static readonly Dictionary<int, (int Width, int Height)> s_bitmapFonts = new()
    {
        [-1] = (12, 12), [-2] = (16, 16), [-3] = (16, 32), [-4] = (16, 24), [-5] = (16, 24),
    };

    private readonly PrinterCodeSession _s = session;
    private readonly byte[] _data = session.Data;
    private readonly Dictionary<string, MonoBitmap> _images = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Nummer der Zeile, in der der Leser gerade steht (ab 1; erhöht bei LF bzw. einem einzelnen CR).</summary>
    private int _line = 1;
    private bool _dpiFromFile;

    // Zustand über Etiketten hinweg
    private double _unit = 1;

    // Zustand eines Etiketts
    private LabelDefinition? _label;
    private int _labelNumber, _labelLine;
    private double? _widthMm, _heightMm, _gapMm, _offsetXMm, _offsetYMm;
    private MediaType? _media;
    private double _globalX, _globalY, _right, _bottom;
    private int _quantity;
    private bool _cutEnd, _peel, _rotate180;
    private int _cutEvery;
    private int? _speed, _darkness;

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
                if (b == Lf || (b == Cr && (i + 1 >= _data.Length || _data[i + 1] != Lf))) _line++;
                i++;
                continue;
            }
            if (b == Esc)
            {
                // 2. ESC-Befehle (Status, Abbruch, Pause …): betreffen den Drucker, nicht das Etikett
                if (i + 1 < _data.Length) _s.Add(ImportOutcome.Missing, "printer", _s.Location(_line, "ESC " + (char)_data[i + 1]), null, "ESC " + (char)_data[i + 1]);
                i += 2;
                continue;
            }
            int end = i;
            while (end < _data.Length && _data[end] is not (Cr or Lf or Esc)) end++;
            var raw = _data.AsSpan(i, end - i);
            i = end;
            if (raw.Length > PrinterCodeSession.MaxFieldData)
            {
                _s.Add(ImportOutcome.Missing, "field.truncated", _s.Location(_line, "…"), null, PrinterCodeSession.Number(PrinterCodeSession.MaxFieldData));
                raw = raw[..PrinterCodeSession.MaxFieldData];
            }
            string line = _s.Decode(raw).Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            i = Command(line, i);
        }
        if (_label is not null)
        {
            _s.Add(ImportOutcome.Approximated, "format.unterminated", _s.Location(_labelLine, "J"));
            EndLabel(_s.Location(_labelLine, "J"));
        }
        return _s.Finish();
    }

    private string Here(string line) => _label is null ? _s.Location(_line, line) : _s.Location(_labelNumber, _line, line);

    private int Command(string line, int i)
    {
        string location = Here(line);
        char c = line[0];
        string rest = line.Length > 1 ? line[1..].Trim() : "";
        switch (c)
        {
            case 'd' when line.Length > 1 && line[1] is ' ' or 'B' or 'P' or 'G' or 'T' or 'I' or 'M' or 'A' or 'b' or 'p' or 'g' or 't' or 'i' or 'm' or 'a':
                return Download(rest, i, location);
            case 'm':
                // 3.9: m m = Millimeter, m i = Zoll
                if (rest is "m" or "i")
                {
                    _unit = rest == "i" ? Units.MmPerInch : 1;
                    _s.Once(ImportOutcome.Taken, "setup.units", location, line);
                }
                else _s.Add(ImportOutcome.Missing, "unknown", location, null, line);
                return i;
            case 'J' when line.Length == 1 || line[1] == ' ':
                if (_label is not null)
                {
                    _s.Add(ImportOutcome.Approximated, "format.unterminated", _s.Location(_labelNumber, _labelLine, "J"));
                    EndLabel(_s.Location(_labelNumber, _labelLine, "J"));
                }
                StartLabel();
                return i;
            case 'S' when rest.Contains(',', StringComparison.Ordinal):
                LabelSize(rest, location);
                return i;
            case 'H' when rest.Length > 0 && char.IsAsciiDigit(rest[0]):
                Heat(rest, location);
                return i;
            case 'O':
                Options(rest, location);
                return i;
            case 'C' when rest.Length > 0:
                Cut(rest, location);
                return i;
            case 'P' when rest.Length == 0 || double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out _):
                // 4.13: Spenden (Peel-Off)
                Ensure();
                _peel = true;
                _s.Add(ImportOutcome.Taken, "setup.printMode", location, null, "P");
                return i;
            case 'D' when rest.Contains(',', StringComparison.Ordinal):
                // 4.4: globale Verschiebung aller folgenden Objekte
                var offset = Numbers(rest);
                if (offset.Count >= 2 && offset[0] is { } gx && offset[1] is { } gy)
                {
                    _globalX = gx * _unit;
                    _globalY = gy * _unit;
                    _s.Add(ImportOutcome.Approximated, "setup.offset", location, null, line);
                }
                return i;
            case 'A' when AmountParts(rest, out var count, out var amountOptions):
                Amount(count, amountOptions, location);
                return i;
            case 'T' when Field(line, out _, out _, out _):
                Text(line, location);
                return i;
            case 'B' when Field(line, out _, out _, out _):
                Barcode(line, location);
                return i;
            case 'G' when Field(line, out _, out _, out _):
                Graphic(line, location);
                return i;
            case 'I' when Field(line, out _, out _, out _):
                Image(line, location);
                return i;
            case 'e':
                // 3.4: Daten löschen – im Drucker, nicht im Etikett
                _s.Once(ImportOutcome.Missing, "printer", location, "e");
                return i;
            case 'W' or 'R' or 'E' or 'F' or 'M' or 'X':
                // 4.17 Rich-Text, 4.14 Ersetzen, 4.5 Erweiterungen, 4.6 Schriftnummer, 4.11 Speicherkarte, 4.18 Signale
                _s.Add(ImportOutcome.Missing, c is 'W' ? "unknown" : "printer", location, null, PrinterCodeSession.Shorten(line, 30));
                return i;
            case 'a' or 'c' or 'f' or 'i' or 'j' or 'l' or 'p' or 'q' or 'r' or 's' or 't' or 'v' or 'x' or 'z':
                // 3. Sofortbefehle (Selbsttest, Abfragen, Zurücksetzen …)
                _s.Add(ImportOutcome.Missing, "printer", location, null, PrinterCodeSession.Shorten(line, 30));
                return i;
        }
        _s.Add(ImportOutcome.Missing, "unknown", location, null, PrinterCodeSession.Shorten(line, 30));
        return i;
    }

    // ================= Etikett =================

    private void StartLabel()
    {
        _label = PrinterCodeSession.NewLabel(PrinterLanguage.Jscript, _s.Dpi);
        _labelNumber++;
        _labelLine = _line;
        _widthMm = _heightMm = _gapMm = _offsetXMm = _offsetYMm = null;
        _media = null;
        _globalX = _globalY = _right = _bottom = 0;
        _quantity = 1;
        _cutEnd = _peel = _rotate180 = false;
        _cutEvery = 0;
        _speed = _darkness = null;
    }

    /// <summary>Ein Feld ohne vorheriges <c>J</c> beginnt ein Etikett.</summary>
    private void Ensure()
    {
        if (_label is null) StartLabel();
    }

    /// <summary>
    /// 4.1 <c>A [n] [[option]] …</c>: optionale Menge, danach Optionen in eckigen Klammern (<c>[NOPRINT]</c>, <c>[?]</c>,
    /// <c>[R]</c>, <c>[$DBF]</c>, <c>[Variable]</c>, <c>[PREVIEW:y]</c>, <c>[SAVE]</c> …). false, wenn der Rest nicht so aussieht.
    /// </summary>
    private static bool AmountParts(string rest, out int? count, out List<string> options)
    {
        count = null;
        options = [];
        int k = 0;
        while (k < rest.Length && char.IsAsciiDigit(rest[k])) k++;
        if (k > 0)
        {
            if (!int.TryParse(rest.AsSpan(0, k), NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return false;
            count = value;
        }
        while (true)
        {
            while (k < rest.Length && rest[k] is ' ' or '\t') k++;
            if (k >= rest.Length) return true;
            if (rest[k] != '[') return false;
            int close = rest.IndexOf(']', k + 1);
            if (close < 0) return false;
            options.Add(rest[(k + 1)..close].Trim());
            k = close + 1;
        }
    }

    /// <summary>
    /// 4.1 <c>A</c>: Menge; schließt das Etikett ab. Ohne Zahl: bis zum Abbruch am Drucker (angenähert: 1). Optionen
    /// (Menge am Drucker abfragen, nicht drucken, Datenbank, Vorschau …) gelten am Drucker und stehen im Bericht.
    /// </summary>
    private void Amount(int? count, List<string> options, string location)
    {
        if (_label is null)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "A");
            return;
        }
        if (count is { } value) _quantity = Math.Max(1, value);
        else _s.Add(ImportOutcome.Approximated, "quantity", location, null, "A");
        foreach (var option in options) _s.Add(ImportOutcome.Missing, "printer", location, null, "A [" + option + "]");
        EndLabel(_s.Location(_labelNumber, _labelLine, "J"));
    }

    private void EndLabel(string location)
    {
        var label = _label!;
        _label = null;
        if (label.MainPage.Items.Count == 0 && _widthMm is null)
        {
            _labelNumber--;
            return;
        }
        var setup = label.Setup;
        setup.Dpi = _s.Dpi;
        if (!_dpiFromFile) _s.AssumedDpi();
        bool estimated = _widthMm is null || _heightMm is null;
        _s.Size(setup, _widthMm ?? _right, _heightMm ?? _bottom, estimated, location);
        if (_media is { } media) setup.Media = media;
        if (_offsetXMm is { } ox) setup.OffsetXMm = Math.Clamp(ox, 0, LabelValidator.MaxOffsetMm);
        if (_offsetYMm is { } oy) setup.OffsetYMm = Math.Clamp(oy, 0, LabelValidator.MaxOffsetMm);
        if (_speed is { } speed) setup.SpeedIps = speed;
        if (_darkness is { } darkness) setup.Darkness = darkness;
        setup.Rotate180 = _rotate180;
        if (_cutEvery > 0) setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = _cutEvery, CutAfterLast = _cutEnd };
        else if (_cutEnd) setup.Cutter = new CutterSettings { Mode = CutMode.EndOfJob };
        if (setup.Cutter is not null) setup.PrintMode = PrintMode.Cutter;
        else if (_peel) setup.PrintMode = PrintMode.PeelOff;
        // Bilder liegen in Punkten: erst jetzt steht die Auflösung (aus dem ersten Bild) sicher fest
        _s.AddLabel(label, _labelNumber, _quantity, location);
    }

    /// <summary>
    /// 4.15 <c>S [ptype;]xo,yo,ho,dy,wd[,dx][,col][;name]</c>: Sensor (<c>e</c> endlos, <c>l1</c> Lücke, <c>l0</c>/<c>l2</c>
    /// Reflexmarke oben/unten), Verschiebung, Höhe, Höhe plus Lücke, Breite; dx/col für mehrere Etiketten nebeneinander.
    /// </summary>
    private void LabelSize(string rest, string location)
    {
        Ensure();
        var parts = rest.Split(';');
        int at = 0;
        string? sensor = null;
        if (!parts[0].Contains(',', StringComparison.Ordinal))
        {
            sensor = parts[0].Trim().Trim('[', ']');
            at = 1;
        }
        var numbers = at < parts.Length ? Numbers(parts[at]) : [];
        if (numbers.Count < 5 || numbers.Take(5).Any(n => n is null))
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "S " + rest);
            return;
        }
        _offsetXMm = numbers[0]!.Value * _unit;
        _offsetYMm = numbers[1]!.Value * _unit;
        _heightMm = numbers[2]!.Value * _unit;
        _gapMm = (numbers[3]!.Value - numbers[2]!.Value) * _unit;
        _widthMm = numbers[4]!.Value * _unit;
        _media = sensor switch
        {
            "e" => MediaType.Continuous,
            "l0" or "l2" => MediaType.BlackMark,
            null => null,
            _ => MediaType.Gap,
        };
        _s.Add(ImportOutcome.Taken, "setup.media", location, null, "S " + rest);
        if (_offsetXMm < 0 || _offsetYMm < 0) _s.Add(ImportOutcome.Approximated, "setup.offset", location, null, "S " + rest);
        if (numbers.Count > 6 && numbers[6] is > 1) _s.Add(ImportOutcome.Missing, "unknown", location, null, "S …,col");
    }

    /// <summary>
    /// 4.8 <c>H speed[,heat][,…]</c>: Geschwindigkeit in mm/s (bzw. Zoll/s), Wärme −20 … +20 – Umkehrung des Erzeugers:
    /// Zoll/s = mm/s / 25,4, Schwärzung = Wärme · 3/4 + 15. Druckart, Farbband, Papiersparen und Rückzug gelten am Drucker.
    /// </summary>
    private void Heat(string rest, string location)
    {
        Ensure();
        var parts = rest.Split(',');
        if (Number(parts[0]) is { } speed)
        {
            double ips = _unit == 1 ? speed / Units.MmPerInch : speed;
            _speed = (int)Math.Clamp(Math.Round(ips, MidpointRounding.AwayFromZero), LabelValidator.MinSpeedIps, LabelValidator.MaxSpeedIps);
            _s.Add(ImportOutcome.Approximated, "setup.speed", location, null, PrinterCodeSession.Number(_speed.Value));
        }
        if (parts.Length > 1 && Number(parts[1].Split(':')[0]) is { } heat)
        {
            _darkness = (int)Math.Clamp(Math.Round(heat * 3 / 4 + 15, MidpointRounding.AwayFromZero), 0, LabelValidator.MaxDarkness);
            _s.Add(ImportOutcome.Approximated, "setup.darkness", location, null, parts[1].Trim(), PrinterCodeSession.Number(_darkness.Value));
        }
        if (parts.Length > 2) _s.Add(ImportOutcome.Missing, "printer", location, null, "H …," + string.Join(",", parts[2..]));
    }

    /// <summary>4.12 <c>O</c>: Druckoptionen; <c>R</c> = um 180° gedreht übernommen, die übrigen (Spiegeln, Negativ, Applikator …) nicht.</summary>
    private void Options(string rest, string location)
    {
        Ensure();
        foreach (var raw in rest.Split(','))
        {
            string option = raw.Trim();
            if (option.Length == 0) continue;
            if (option == "R")
            {
                _rotate180 = true;
                _s.Add(ImportOutcome.Taken, "setup.rotate180", location, null, "O R");
            }
            else _s.Add(ImportOutcome.Missing, "printer", location, null, "O " + option);
        }
    }

    /// <summary>4.3 <c>C</c>: <c>C e</c> schneidet am Ende des Auftrags, <c>C n</c> nach je n Etiketten; beides zusammen: nach je n und am Ende.</summary>
    private void Cut(string rest, string location)
    {
        Ensure();
        if (rest == "e") _cutEnd = true;
        else if (int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out int every) && every > 0) _cutEvery = every;
        else
        {
            _s.Add(ImportOutcome.Missing, "printer", location, null, "C " + rest);
            return;
        }
        _s.Add(ImportOutcome.Taken, "setup.cutter", location, null, "C " + rest);
    }

    // ================= Felder =================

    /// <summary>Kopf eines Feldes <c>X[:name;]x,y,r…</c>: Name, Parameter vor dem Datenteil und der Datenteil nach dem ersten „;“.</summary>
    private static bool Field(string line, out string? name, out string parameters, out string data)
    {
        name = null;
        string body = line[1..].TrimStart();
        if (body.StartsWith(':'))
        {
            int semi = body.IndexOf(';', StringComparison.Ordinal);
            if (semi < 0)
            {
                parameters = data = "";
                return false;
            }
            name = body[1..semi];
            body = body[(semi + 1)..];
        }
        int split = body.IndexOf(';', StringComparison.Ordinal);
        parameters = split < 0 ? body : body[..split];
        data = split < 0 ? "" : body[(split + 1)..];
        var numbers = Numbers(parameters);
        return numbers.Count >= 3 && numbers[0] is not null && numbers[1] is not null && numbers[2] is not null;
    }

    /// <summary>
    /// 4.16 <c>T[:name;]x,y,r,font,size[,effects];text</c>: Lage am Anfang der Grundlinie (angenähert: Oberkante = y − 0,8 · Höhe),
    /// Drehung in Grad, Schrift (−1 … −5 Bitmap mit Vergrößerung <c>xn,yn</c>; sonst Vektor mit Höhe in Maßeinheit oder
    /// <c>pt n</c>), Effekte (b fett, i/s kursiv, u unterstrichen, n invertiert).
    /// </summary>
    private void Text(string line, string location)
    {
        Ensure();
        Field(line, out var name, out var parameters, out var data);
        var tokens = parameters.Split(',').Select(t => t.Trim()).ToArray();
        double x = Number(tokens[0])!.Value * _unit + _globalX, y = Number(tokens[1])!.Value * _unit + _globalY, r = Number(tokens[2])!.Value;
        int font = tokens.Length > 3 && int.TryParse(tokens[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int f) ? f : 3;
        int at = 4;
        double heightMm;
        double? widthMm = null;
        if (s_bitmapFonts.TryGetValue(font, out var cell))
        {
            int mx = 1, my = 1;
            if (at < tokens.Length && tokens[at].StartsWith('x') && int.TryParse(tokens[at][1..], NumberStyles.None, CultureInfo.InvariantCulture, out int vx))
            {
                mx = Math.Clamp(vx, 1, 10);
                at++;
            }
            if (at < tokens.Length && tokens[at].StartsWith('y') && int.TryParse(tokens[at][1..], NumberStyles.None, CultureInfo.InvariantCulture, out int vy))
            {
                my = Math.Clamp(vy, 1, 10);
                at++;
            }
            heightMm = DotMm(cell.Height * my);
            widthMm = DotMm(cell.Width * mx);
        }
        else
        {
            string size = at < tokens.Length ? tokens[at] : "";
            at++;
            heightMm = size.StartsWith("pt", StringComparison.OrdinalIgnoreCase) && Number(size[2..]) is { } points ? points * Units.MmPerInch / 72
                : Number(size) is { } units ? units * _unit : 3;
        }
        var item = PrinterCodeSession.Text("", x, y - heightMm * 0.8, heightMm, widthMm);
        item.Content = Content(data, location);
        if (name is not null) item.Name = name;
        for (; at < tokens.Length; at++)
        {
            switch (tokens[at])
            {
                case "b": item.Bold = true; break;
                case "i" or "s": item.Italic = true; break;
                case "u": item.Underline = true; break;
                case "n": item.Inverted = true; break;
                case "": break;
                default: _s.Add(ImportOutcome.Approximated, "text.font", location, null, tokens[at]); break;
            }
        }
        if (font == 5) item.Bold = true;
        Rotate(item, r, location);
        if (!_s.AddItem(_label!, item, location, ImportOutcome.Approximated, "text", PrinterCodeSession.Shorten(data, 40))) return;
        _s.Once(ImportOutcome.Approximated, "text.font", location, font.ToString(CultureInfo.InvariantCulture));
        Extend(x + data.Length * (widthMm ?? heightMm * 0.6), y + heightMm * 0.3);
    }

    /// <summary>Datenteil eines Feldes; Sonderfelder in eckigen Klammern (Kapitel 5) bleiben als Text stehen (gemeldet).</summary>
    private string Content(string data, string location)
    {
        if (data.Contains('[', StringComparison.Ordinal) && data.Contains(']', StringComparison.Ordinal))
            _s.Add(ImportOutcome.Approximated, "text.functions", location, null, PrinterCodeSession.Shorten(data, 40));
        return PrinterCodeSession.Literal(data);
    }

    /// <summary>Drehung in Grad; als Lesart im Uhrzeigersinn wie Plakette (das Handbuch nennt die Richtung nicht, Hardware-Prüfplan).</summary>
    private void Rotate(LabelItem item, double degrees, string location)
    {
        double angle = Model.ItemGeometry.NormalizeAngle(degrees);
        if (angle == 0) return;
        item.Angle = angle;
        _s.Add(ImportOutcome.Approximated, "text.rotated", location, null, angle.ToString("0.##", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 4.2 <c>B[:name;]x,y,r,type[+options],size[,fx];data</c>: Lage oben links, Art (4.2.2; Großbuchstaben mit, Kleinbuchstaben
    /// ohne Klarschrift; alte Kurzzeichen), Größe <c>Höhe,schmales Element[,Verhältnis]</c> bzw. <c>SCx</c> (EAN/UPC) bzw. die
    /// Modulgröße bei 2D-Codes.
    /// </summary>
    private void Barcode(string line, string location)
    {
        Ensure();
        Field(line, out var name, out var parameters, out var data);
        var tokens = parameters.Split(',').Select(t => t.Trim()).ToArray();
        double x = Number(tokens[0])!.Value * _unit + _globalX, y = Number(tokens[1])!.Value * _unit + _globalY, r = Number(tokens[2])!.Value;
        string typeToken = tokens.Length > 3 ? tokens[3] : "";
        string[] typeParts = typeToken.Split('+');
        string type = typeParts[0].Trim();
        bool upper = type.Any(char.IsLetter) && char.IsUpper(type.First(char.IsLetter));
        var (symbology, approximated) = Symbol(type);
        if (symbology is null)
        {
            _s.Add(ImportOutcome.Missing, "barcode.unsupported", location, null, type);
            return;
        }
        bool twoD = symbology is Symbology.DataMatrix or Symbology.Gs1DataMatrix or Symbology.QrCode or Symbology.Gs1QrCode or Symbology.MicroQrCode
            or Symbology.Aztec or Symbology.MaxiCode or Symbology.Pdf417 or Symbology.MicroPdf417 or Symbology.CodablockF;
        var item = new BarcodeItem
        {
            X = x,
            Y = y,
            Symbology = symbology.Value,
            Content = Content(data, location),
            HumanReadable = upper && !twoD ? HumanReadablePosition.Below : HumanReadablePosition.None,
        };
        if (name is not null) item.Name = name;
        foreach (var option in typeParts.Skip(1).Select(o => o.Trim().ToUpperInvariant()))
        {
            if (option.StartsWith("MOD", StringComparison.Ordinal)) item.CheckDigit = true;
            else if (option.StartsWith("EL", StringComparison.Ordinal) && symbology is Symbology.QrCode && option.Length == 3
                && Enum.TryParse<QrErrorCorrection>(option[2..], out var level)) item.QrErrorCorrection = level;
            else if (option.Length > 0) _s.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "+" + option);
        }
        double heightMm;
        if (twoD)
        {
            double module = tokens.Length > 4 && Number(tokens[4]) is { } dot ? dot * _unit : 0.5;
            item.ModuleWidthDots = Math.Clamp((int)Math.Round(module * _s.Dpi / Units.MmPerInch, MidpointRounding.AwayFromZero), 1, 99);
            heightMm = module * 25;
        }
        else if (tokens.Length > 4 && tokens[4].StartsWith("SC", StringComparison.OrdinalIgnoreCase))
        {
            // Standardgröße SCx der EAN/UPC: angenähert mit dem Nennmodul 0,33 mm und der Nennhöhe 22,85 mm
            item.ModuleWidthDots = Math.Max(1, (int)Math.Round(0.33 * _s.Dpi / Units.MmPerInch, MidpointRounding.AwayFromZero));
            item.HeightMm = 22.85;
            heightMm = item.HeightMm;
            approximated = true;
        }
        else
        {
            double height = tokens.Length > 4 && Number(tokens[4]) is { } h ? h * _unit : 10;
            double narrow = tokens.Length > 5 && Number(tokens[5]) is { } n ? n * _unit : 0.3;
            item.HeightMm = Math.Clamp(height, 0.1, LabelValidator.MaxBarcodeHeightMm);
            item.ModuleWidthDots = Math.Clamp((int)Math.Round(narrow * _s.Dpi / Units.MmPerInch, MidpointRounding.AwayFromZero), 1, 99);
            if (tokens.Length > 6 && Number(tokens[6]) is { } ratio) item.Ratio = Math.Clamp(ratio, 2, 3);
            heightMm = item.HeightMm;
        }
        Rotate(item, r, location);
        if (!_s.AddItem(_label!, item, location, approximated ? ImportOutcome.Approximated : ImportOutcome.Taken, "barcode", symbology.Value.ToString(),
            PrinterCodeSession.Shorten(data, 40))) return;
        Extend(x + DotMm(item.ModuleWidthDots * 11.0 * (data.Length + 3)), y + heightMm);
    }

    /// <summary>
    /// Art eines Barcodes nach dem Namen (4.2.2 Übersicht, Typnamen in 4.2.3–4.2.45; Bindestriche, Leerzeichen und
    /// Groß-/Kleinschreibung egal) bzw. dem alten Kurzzeichen der Übersicht (z. B. C = UPC-E0, Y = UPC-E).
    /// </summary>
    private static (Symbology? Symbology, bool Approximated) Symbol(string type)
    {
        string key = new([.. type.ToUpperInvariant().Where(char.IsLetterOrDigit)]);
        return key switch
        {
            "CODE128" or "E" => (Symbology.Code128, false),
            "CODE39" or "A" => (Symbology.Code39, false),
            "CODE93" or "O" => (Symbology.Code93, false),
            "EAN13" or "JAN13" or "F" => (Symbology.Ean13, false),
            "EAN8" or "JAN8" or "G" => (Symbology.Ean8, false),
            "UPCA" or "B" => (Symbology.UpcA, false),
            "UPCE" or "UPCE0" or "C" or "Y" => (Symbology.UpcE, false),
            "2OF5INTERLEAVED" or "INTERLEAVED2OF5" or "2OF5I" or "D" => (Symbology.Interleaved2of5, false),
            "ITF14" or "SCC14" => (Symbology.Itf14, false),
            "CODABAR" or "I" => (Symbology.Codabar, false),
            "GS1128" or "EAN128" or "UCC128" or "Q" => (Symbology.Gs1_128, false),
            "EAN18" or "NVE" or "SSCC18" => (Symbology.Sscc18, false),
            "DATAMATRIX" or "W" => (Symbology.DataMatrix, false),
            "GS1DATAMATRIX" or "EANDATAMATRIX" => (Symbology.Gs1DataMatrix, false),
            "QRCODE" => (Symbology.QrCode, false),
            "GS1QRCODE" => (Symbology.Gs1QrCode, false),
            "MICROQR" or "MICROQRCODE" => (Symbology.MicroQrCode, false),
            "PDF417" or "Z" => (Symbology.Pdf417, false),
            "MICROPDF" or "MICROPDF417" => (Symbology.MicroPdf417, false),
            "AZTEC" => (Symbology.Aztec, false),
            "MAXICODE" or "U" => (Symbology.MaxiCode, true),
            "MSI" or "K" => (Symbology.Msi, false),
            "PLESSEY" or "X" => (Symbology.Plessey, false),
            "POSTNET" or "P" => (Symbology.Postnet, false),
            "CODABLOCKF" => (Symbology.CodablockF, true),
            "HIBC" or "H" or "PZN" => (Symbology.Code39, true),
            // 4.2.20–4.2.26: GS1 DataBar heißt im Befehl noch RSS…; Varianten (STACKED, TRUNCATED …) kommen als +Option
            "RSS14" or "RSSEXPANDED" or "RSSLIMITED" or "GS1OMNI" => (Symbology.Gs1DataBar, true),
            _ when key.StartsWith("GS1DATABAR", StringComparison.Ordinal) => (Symbology.Gs1DataBar, true),
            _ => (null, false),
        };
    }

    /// <summary>
    /// 4.7 <c>G[:name;]x,y,r;ge:settings[options]</c>: Linie <c>L:Länge,Breite[,Anfang[,Ende]]</c> (Anfangspunkt = Mitte des
    /// Linienanfangs, 4.7.2), Rechteck <c>R:Breite,Höhe[,ht[,vt]]</c> (oben links außen; ohne Stärken gefüllt, 4.7.3), Kreis bzw.
    /// Ellipse <c>C:r1[,r2[,Stärke]]</c> (Mittelpunkt; ohne Stärke gefüllt, 4.7.1). Optionen in eckigen Klammern (Strichart,
    /// Füllmuster, Verlauf) nicht übernommen.
    /// </summary>
    private void Graphic(string line, string location)
    {
        Ensure();
        Field(line, out var name, out var parameters, out var data);
        var head = Numbers(parameters);
        double x = head[0]!.Value * _unit + _globalX, y = head[1]!.Value * _unit + _globalY, r = head[2]!.Value;
        int bracket = data.IndexOf('[', StringComparison.Ordinal);
        if (bracket >= 0)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, PrinterCodeSession.Shorten(data[bracket..], 30));
            data = data[..bracket];
        }
        int colon = data.IndexOf(':', StringComparison.Ordinal);
        string kind = colon > 0 ? data[..colon].Trim().ToUpperInvariant() : "";
        var values = colon > 0 ? Numbers(data[(colon + 1)..]) : [];
        double V(int n) => n < values.Count && values[n] is { } v ? v * _unit : double.NaN;
        LabelItem item;
        string code;
        var outcome = ImportOutcome.Taken;
        double angle = Model.ItemGeometry.NormalizeAngle(r), rad = angle * Math.PI / 180, cos = Math.Cos(rad), sin = Math.Sin(rad);
        switch (kind)
        {
            case "L" when values.Count >= 2 && V(0) > 0 && V(1) > 0:
            {
                double length = V(0), width = V(1);
                // Ecken des Strichs um den Anfangspunkt (Mitte des Linienanfangs) gedreht → umschließendes Rechteck
                double nx = -sin * width / 2, ny = cos * width / 2, ex = x + length * cos, ey = y + length * sin;
                double[] xs = [x + nx, x - nx, ex + nx, ex - nx], ys = [y + ny, y - ny, ey + ny, ey - ny];
                item = new LineItem { X = xs.Min(), Y = ys.Min(), LengthMm = length, ThicknessMm = width, Angle = angle };
                if (values.Count > 2) outcome = ImportOutcome.Approximated;
                Extend(xs.Max(), ys.Max());
                code = "line";
                break;
            }
            case "R" when values.Count >= 2 && V(0) > 0 && V(1) > 0:
            {
                double width = V(0), height = V(1);
                double[] cx = [0, width, width, 0], cy = [0, 0, height, height];
                double[] xs = [.. cx.Select((px, k) => x + px * cos - cy[k] * sin)], ys = [.. cx.Select((px, k) => y + px * sin + cy[k] * cos)];
                var rectangle = new RectangleItem { X = xs.Min(), Y = ys.Min(), WidthMm = width, HeightMm = height, Angle = angle };
                if (values.Count >= 3 && V(2) > 0)
                {
                    rectangle.ThicknessMm = Math.Max(V(2), values.Count >= 4 && V(3) > 0 ? V(3) : 0);
                    if (values.Count >= 4 && Math.Abs(V(2) - V(3)) > 1e-9) outcome = ImportOutcome.Approximated;
                }
                else
                {
                    rectangle.FillStyle = FillStyle.Solid;
                    rectangle.OutlineStyle = LineStyle.None;
                }
                item = rectangle;
                Extend(xs.Max(), ys.Max());
                code = "box";
                break;
            }
            case "C" when values.Count >= 1 && V(0) > 0:
            {
                double rx = V(0), ry = values.Count >= 2 && V(1) > 0 ? V(1) : rx;
                var ellipse = new EllipseItem { X = x - rx, Y = y - ry, WidthMm = 2 * rx, HeightMm = 2 * ry, Angle = angle };
                if (values.Count >= 3 && V(2) > 0) ellipse.ThicknessMm = V(2);
                else
                {
                    ellipse.FillStyle = FillStyle.Solid;
                    ellipse.OutlineStyle = LineStyle.None;
                }
                item = ellipse;
                Extend(x + rx, y + ry);
                code = "circle";
                break;
            }
            default:
                _s.Add(ImportOutcome.Missing, "unknown", location, null, PrinterCodeSession.Shorten(line, 30));
                return;
        }
        if (name is not null) item.Name = name;
        if (angle != 0) _s.Add(ImportOutcome.Approximated, "text.rotated", location, null, angle.ToString("0.##", CultureInfo.InvariantCulture));
        var (first, second) = item switch
        {
            LineItem l => (l.LengthMm, l.ThicknessMm),
            RectangleItem rr => (rr.WidthMm, rr.HeightMm),
            _ => (((EllipseItem)item).WidthMm, ((EllipseItem)item).HeightMm),
        };
        _s.AddItem(_label!, item, location, outcome, code, _s.Mm2(first), _s.Mm2(second));
    }

    /// <summary>
    /// 4.9 <c>I[:name;]x,y,r[,mx,my][,a];Bild</c>: das mit <c>d</c> geladene Bild oben links an (x, y), vergrößert um mx/my
    /// (1 … 10), gedreht in Schritten zu 90°.
    /// </summary>
    private void Image(string line, string location)
    {
        Ensure();
        Field(line, out var name, out var parameters, out var data);
        var head = Numbers(parameters);
        double x = head[0]!.Value * _unit + _globalX, y = head[1]!.Value * _unit + _globalY, r = head[2]!.Value;
        int mx = head.Count > 3 && head[3] is { } a ? Math.Clamp((int)a, 1, 10) : 1, my = head.Count > 4 && head[4] is { } b ? Math.Clamp((int)b, 1, 10) : 1;
        string imageName = data.Trim();
        if (!_images.TryGetValue(imageName, out var bitmap))
        {
            _s.Add(ImportOutcome.Missing, "graphic.missing", location, null, imageName);
            return;
        }
        double w = DotMm(bitmap.Width * mx), h = DotMm(bitmap.Height * my);
        var item = _s.Image(bitmap, x, y, w, h, imageName);
        if (name is not null) item.Name = name;
        Rotate(item, r, location);
        if (_s.AddItem(_label!, item, location, ImportOutcome.Taken, "graphic", PrinterCodeSession.Number(bitmap.Width * mx), PrinterCodeSession.Number(bitmap.Height * my)))
            Extend(x + w, y + h);
    }

    // ================= Bilder laden =================

    /// <summary>
    /// 3.3 <c>d TYPE;name[SAVE] …</c> CR LF, dann die Daten: zwischen <c>ESC .</c> (verdoppeltes ESC = ein ESC, 2.1/2.3), in
    /// Base64 zwischen <c>&lt;BASE64&gt;</c> und <c>&lt;/BASE64&gt;</c>, oder unverändert zwischen <c>ESC :</c> und
    /// <c>ESC end-of-data</c> (2.4/2.9). Gelesen werden BMP, PNG, GIF und 1-Bit-PCX; aus dem Kopf des ersten BMP kommt die
    /// Auflösung (sie gewinnt gegen die Einstellung, gemeldet).
    /// </summary>
    private int Download(string rest, int i, string location)
    {
        int semi = rest.IndexOf(';', StringComparison.Ordinal);
        string type = semi > 0 ? rest[..semi].Trim().ToUpperInvariant() : rest.Trim().ToUpperInvariant();
        string name = semi > 0 ? rest[(semi + 1)..].Trim() : "";
        int space = name.IndexOfAny([' ', '[']);
        if (space > 0) name = name[..space];
        // Zeilenende nach dem Kopf
        int headEnd = i;
        if (i < _data.Length && _data[i] == Cr) i++;
        if (i < _data.Length && _data[i] == Lf) i++;
        if (i > headEnd) _line++;
        int dataStart = i;
        byte[]? bytes = null;
        if (i + 1 < _data.Length && _data[i] == Esc && _data[i + 1] == (byte)'.')
        {
            var buffer = new MemoryStream();
            int k = i + 2;
            bool closed = false;
            while (k < _data.Length)
            {
                if (_data[k] == Esc && k + 1 < _data.Length && _data[k + 1] == Esc)
                {
                    buffer.WriteByte(Esc);
                    k += 2;
                    continue;
                }
                if (_data[k] == Esc && k + 1 < _data.Length && _data[k + 1] == (byte)'.')
                {
                    k += 2;
                    closed = true;
                    break;
                }
                buffer.WriteByte(_data[k++]);
            }
            if (!closed) _s.Add(ImportOutcome.Approximated, "graphic.invalid", location, null, "ESC .");
            bytes = buffer.ToArray();
            i = k;
        }
        else if (StartsWith(i, "<BASE64>"))
        {
            int end = IndexOf(i, "</BASE64>");
            string encoded = Encoding.ASCII.GetString(_data, i + 8, (end < 0 ? _data.Length : end) - i - 8);
            try
            {
                bytes = Convert.FromBase64String(new string([.. encoded.Where(ch => !char.IsWhiteSpace(ch))]));
            }
            catch (FormatException)
            {
                _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "<BASE64>");
            }
            i = end < 0 ? _data.Length : end + 9;
        }
        else if (i + 1 < _data.Length && _data[i] == Esc && _data[i + 1] == (byte)':')
        {
            // 2.4/2.9: Daten unverändert (ohne ESC-Verdopplung) bis ESC end-of-data; ohne Ende gilt der Rest der Datei als Daten
            int end = IndexOf(i + 2, EndOfData);
            if (end < 0) _s.Add(ImportOutcome.Approximated, "graphic.invalid", location, null, "ESC :");
            int stop = end < 0 ? _data.Length : end;
            bytes = _data.AsSpan(i + 2, stop - i - 2).ToArray();
            i = end < 0 ? _data.Length : end + EndOfData.Length;
        }
        else
        {
            // 3.3 kennt nur ESC ., ESC : und Base64: was folgt, sind wieder Befehle
            _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "d " + type);
            return i;
        }
        // Zeilen wie in einem Texteditor: auch Zeilenenden in den Bilddaten zählen
        CountLines(dataStart, i);
        if (bytes is null) return i;
        if (type is not ("BMP" or "PNG" or "GIF" or "PCX"))
        {
            _s.Add(ImportOutcome.Missing, "graphic.format", location, null, "d " + type);
            return i;
        }
        if (type == "BMP" && !_dpiFromFile && bytes.Length >= 46)
        {
            // BMP-Kopf, Feld biXPelsPerMeter: 203/300/600 dpi = 7992/11811/23622 Punkte je Meter (± 2 %). Die Datei gewinnt
            // gegen die Einstellung (Spezifikation §7 C18: „aus der Datei, wenn die Sprache sie nennt“).
            int ppm = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(38));
            foreach (int dpi in Units.SupportedDpi)
            {
                if (Math.Abs(ppm * 0.0254 - dpi) <= dpi * 0.02)
                {
                    if (_s.DpiGiven && dpi != _s.Dpi)
                        _s.Add(ImportOutcome.Approximated, "setup.dpiSetting", location, null, PrinterCodeSession.Number(dpi), PrinterCodeSession.Number(_s.Dpi));
                    else _s.Add(ImportOutcome.Taken, "setup.dpiFile", location, null, PrinterCodeSession.Number(dpi));
                    _s.Dpi = dpi;
                    _dpiFromFile = true;
                    break;
                }
            }
        }
        var result = PrinterCodeImages.Decode(bytes, PrinterCodeSession.MaxDecodedBytes - _s.DecodedBytes, out var bitmap, out long used, out int width, out int height);
        _s.DecodedBytes += used;
        switch (result)
        {
            case ImageDecode.Ok:
                _images[name] = bitmap!;
                _s.Add(ImportOutcome.Taken, "graphic.stored", location, null, name, PrinterCodeSession.Number(width), PrinterCodeSession.Number(height));
                break;
            case ImageDecode.TooLarge:
                _s.Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, PrinterCodeSession.Number(width), PrinterCodeSession.Number(height));
                break;
            case ImageDecode.Unsupported:
                _s.Add(ImportOutcome.Missing, "graphic.format", location, null, "d " + type);
                break;
            default:
                _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "d " + type);
                break;
        }
        return i;
    }

    private bool StartsWith(int i, string text)
    {
        if (i + text.Length > _data.Length) return false;
        for (int k = 0; k < text.Length; k++)
            if (char.ToUpperInvariant((char)_data[i + k]) != char.ToUpperInvariant(text[k])) return false;
        return true;
    }

    /// <summary>Ende der unveränderten Binärdaten nach <c>ESC :</c> (2.9 „ESC end-of-data“).</summary>
    private const string EndOfData = "\u001Bend-of-data";

    /// <summary>Zählt die Zeilenenden (LF bzw. einzelnes CR) in einem übersprungenen Textbereich mit.</summary>
    private void CountLines(int from, int to)
    {
        for (int k = from; k < to && k < _data.Length; k++)
            if (_data[k] == Lf || (_data[k] == Cr && (k + 1 >= _data.Length || _data[k + 1] != Lf))) _line++;
    }

    private int IndexOf(int from, string text)
    {
        var needle = Encoding.ASCII.GetBytes(text);
        int at = _data.AsSpan(Math.Min(from, _data.Length)).IndexOf(needle);
        return at < 0 ? -1 : from + at;
    }

    // ================= Zahlen =================

    private static double? Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    private static List<double?> Numbers(string text) => [.. text.Split(',').Select(Number)];

    /// <summary>Punkte in mm im Punktraster <c>dpi / 25,4</c>.</summary>
    private double DotMm(double dots) => dots * Units.MmPerInch / _s.Dpi;

    private void Extend(double right, double bottom)
    {
        _right = Math.Max(_right, right);
        _bottom = Math.Max(_bottom, bottom);
    }
}
