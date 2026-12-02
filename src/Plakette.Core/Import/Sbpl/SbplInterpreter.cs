// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Import.PrinterCode;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;

namespace Plakette.Core.Import.Sbpl;

/// <summary>
/// Liest SBPL-Befehle wie ein Drucker, ohne zu drucken. Quelle aller Angaben: „CX208/212 Desktop Printer Programming
/// Guide“, SATO America, PN 9001092 Rev. A (2001), Seitenzahlen am Befehl. SATO bietet die Anleitung nicht selbst zum
/// Herunterladen an (die SBPL-Referenz gibt es nur auf Anfrage); gelesen wurde die öffentliche Kopie auf Fremdseiten
/// (manualsonline.com, gespiegelt bei archive.org; ebenso bei manualslib.com) – Abweichung von der Quelle der Erzeuger
/// (C7a: „CL4NX/CL6NX Programming Reference“, ebenfalls nur als Fremdkopie) in der Abnahmeliste C18b. Jeder Befehl beginnt mit ESC (S. 1, „The SATO Programming Language“); ein
/// Etikett steht zwischen <c>ESC A</c> und <c>ESC Z</c> (S. 69). Lagen sind Punkte ab dem Bezugspunkt oben links
/// (<c>H</c>/<c>V</c>, S. 54 „Print Position“), umgerechnet mit dem Punktraster der Sprache (<see cref="Units.DotsPerMm(int)"/>).
/// </summary>
internal sealed class SbplInterpreter(PrinterCodeSession session)
{
    private const byte Esc = 0x1B;

    // Längste Namen zuerst: ein Name ist der längste Eintrag, mit dem die Bytes nach ESC beginnen
    private static readonly string[] s_names =
    [
        "EX0", "A1", "A3", "AR", "PS", "PR", "PI", "PY", "CS", "CI", "#E", "XU", "XS", "XM", "XB", "XL", "OA", "OB", "WB", "WL", "WD",
        "BD", "BT", "BW", "BK", "BV", "BP", "BJ", "FW", "GB", "GH", "GP", "GR", "GI",
        "A", "Z", "H", "V", "L", "P", "%", "N", "R", "E", "F", "Q", "C", "U", "S", "M", "B", "D", "(", "&", "/", "*", "~", "0", "T", "K", "@", "J",
    ];

    /// <summary>Schriften: Breite × Höhe der Punktmatrix bei 203 dpi (S. 34–36).</summary>
    private static readonly Dictionary<string, (int Width, int Height)> s_fonts = new(StringComparer.Ordinal)
    {
        ["U"] = (5, 9), ["S"] = (8, 15), ["M"] = (13, 20), ["XU"] = (5, 9), ["XS"] = (17, 17), ["XM"] = (24, 24),
        ["OA"] = (15, 22), ["OB"] = (20, 24), ["WB"] = (18, 30), ["WL"] = (28, 52), ["XB"] = (48, 48), ["XL"] = (48, 48),
    };

    private readonly PrinterCodeSession _s = session;
    private readonly byte[] _data = session.Data;
    private int _command;

    // Zustand des Druckers über Etiketten hinweg
    private int? _mediaWidth, _mediaHeight, _darkness, _speed;
    private MediaType? _media;
    private int? _cutEvery;

    // Zustand des Etiketts
    private LabelDefinition? _label;
    private int _labelNumber, _labelCommand;
    private int _h, _v, _expandX = 1, _expandY = 1, _pitch = 2, _rotation, _lineFeed, _quantity = 1;
    private bool _proportional;
    private (int Repeat, long Step, int Digits, int Free)? _sequence;
    private (int Symbol, int NarrowSpace, int WideSpace, int NarrowBar, int WideBar)? _variableRatio;
    private double _right, _bottom;

    public LabelDocument Run(CancellationToken cancellationToken)
    {
        _s.DetectEncoding(_data);
        int i = 0;
        while (i < _data.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_data[i] != Esc)
            {
                int next = Array.IndexOf(_data, Esc, i);
                int end = next < 0 ? _data.Length : next;
                if (!IsBlank(_data.AsSpan(i, end - i)))
                    _s.Add(ImportOutcome.Missing, "stray", _s.Location(_command, "…"), null, PrinterCodeSession.Number(end - i));
                i = end;
                continue;
            }
            i++;
            _command++;
            string name = Name(i);
            i += name.Length;
            i = Handle(name, i);
        }
        if (_label is not null)
        {
            _s.Add(ImportOutcome.Approximated, "format.unterminated", _s.Location(_labelCommand, "ESC A"));
            EndLabel();
        }
        return _s.Finish();
    }

    private static bool IsBlank(ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
            if (b is not (0x00 or 0x02 or 0x03 or 0x09 or 0x0A or 0x0D or 0x20)) return false;
        return true;
    }

    private string Name(int i)
    {
        foreach (var name in s_names)
        {
            if (i + name.Length > _data.Length) continue;
            bool match = true;
            for (int k = 0; k < name.Length && match; k++) match = _data[i + k] == name[k];
            if (match) return name;
        }
        return i < _data.Length && _data[i] is >= 0x20 and < 0x7F ? ((char)_data[i]).ToString() : "";
    }

    /// <summary>Die Parameter bis zum nächsten ESC (bzw. Dateiende).</summary>
    private int Parameter(int i, out string text)
    {
        int next = Array.IndexOf(_data, Esc, i);
        int end = next < 0 ? _data.Length : next;
        text = Encoding.Latin1.GetString(_data, i, end - i);
        return end;
    }

    private int Handle(string name, int i)
    {
        string where = "ESC " + name;
        switch (name)
        {
            case "A":
            {
                int end = Parameter(i, out var rest);
                if (_label is not null)
                {
                    _s.Add(ImportOutcome.Approximated, "format.unterminated", _s.Location(_labelCommand, "ESC A"));
                    EndLabel();
                }
                StartLabel();
                if (rest.Trim(' ', '\r', '\n').Length == 0 && rest.Contains(' ', StringComparison.Ordinal))
                    _s.Add(ImportOutcome.Missing, "printer", Here(where + " "), null, where + " ");
                return end;
            }
            case "Z":
            {
                int end = Parameter(i, out _);
                if (_label is null) return end;
                EndLabel();
                return end;
            }
        }

        int stop = Parameter(i, out var p);
        string value = p.TrimEnd('\r', '\n', '\u0003');
        string location = Here(where);
        switch (name)
        {
            case "A1":
                MediaSize(value, location);
                return stop;
            case "H":
                if (Int(value) is { } h) _h = h;
                return stop;
            case "V":
                if (Int(value) is { } v) _v = v;
                return stop;
            case "L":
                // S. 23 „Character Expansion“: aa waagrecht, bb senkrecht (01 … 12)
                if (value.Length >= 4 && Int(value[..2]) is { } ex && Int(value[2..4]) is { } ey)
                {
                    _expandX = Math.Clamp(ex, 1, 36);
                    _expandY = Math.Clamp(ey, 1, 36);
                }
                else if (value.Length >= 3 && Int(value[..1]) is { } ex1 && Int(value[1..]) is { } ey1)
                {
                    _expandX = Math.Clamp(ex1, 1, 36);
                    _expandY = Math.Clamp(ey1, 1, 36);
                }
                return stop;
            case "P":
                // S. 26 „Character Pitch“: Punkte zwischen den Zeichen (00 … 99)
                if (Int(value) is { } pitch) _pitch = Math.Clamp(pitch, 0, 99);
                return stop;
            case "PS":
                _proportional = true;
                return stop;
            case "PR":
                _proportional = false;
                return stop;
            case "%":
                // S. 63 „Rotate, Fixed Base Reference Point“: 0 normal, 1 90° gegen den Uhrzeigersinn, 2 180°, 3 270°
                if (Int(value) is { } r and >= 0 and <= 3) _rotation = r;
                return stop;
            case "N":
                _rotation = 0;
                return stop;
            case "R":
                // S. 65 „Rotate, Moving Base Reference Point“: Lesart wie %1, Bezugspunkt wandert nicht mit (angenähert)
                _rotation = 1;
                _s.Once(ImportOutcome.Approximated, "text.rotated", location, where);
                return stop;
            case "E":
                // S. 47 „Line Feed“: Punkte zwischen den Zeilen; Zeilen enden mit CR
                if (Int(value) is { } lf) _lineFeed = lf;
                return stop;
            case "F":
                Sequence(value, location);
                return stop;
            case "Q":
                // S. 56 „Print Quantity“: 1 … 65535 (CL-Drucker bis 999999)
                if (Int(value) is { } q and > 0) _quantity = q;
                return stop;
            case "#E":
                // S. 51 „Print Darkness“: 1 … 5 → Schwärzung 0 … 30 (Umkehrung des Erzeugers, angenähert)
                if (Int(value) is { } d and >= 1 and <= 9)
                {
                    _darkness = (int)Math.Round(Math.Clamp(d - 1, 0, 4) * 30 / 4.0, MidpointRounding.AwayFromZero);
                    _s.Add(ImportOutcome.Approximated, "setup.darkness", location, null, PrinterCodeSession.Number(d), PrinterCodeSession.Number(_darkness.Value));
                }
                return stop;
            case "CS":
                // S. 57 „Print Speed“: Zoll je Sekunde
                if (Int(value) is { } cs and > 0)
                {
                    _speed = cs;
                    _s.Add(ImportOutcome.Taken, "setup.speed", location, null, PrinterCodeSession.Number(cs));
                }
                return stop;
            case "CI":
                // S. 30 „Continuous Forms Printing“: CI0 schaltet den Sensor ab – Endlosmaterial
                if (value == "0")
                {
                    _media = MediaType.Continuous;
                    _s.Add(ImportOutcome.Taken, "setup.media", location, null, where + value);
                }
                else _s.Add(ImportOutcome.Missing, "printer", location, null, where + value);
                return stop;
            case "~":
                // S. 33 „Cutter Command“: nach aaaa Etiketten schneiden
                if (Int(value) is { } cut and > 0)
                {
                    _cutEvery = cut;
                    _s.Add(ImportOutcome.Taken, "setup.cutter", location, null, PrinterCodeSession.Number(cut));
                }
                return stop;
            case "FW":
                Lines(value, location);
                return stop;
            case "(":
                Reverse(value, location);
                return stop;
            case "GH":
            case "GB":
                return Graphic(name, i, location);
            case "GP":
                return Pcx(i, location);
            case "B":
            case "BD":
            case "D":
                Barcode(name, value, location);
                return stop;
            case "BT":
                VariableRatio(value, location);
                return stop;
            case "BW":
                VariableRatioBarcode(value, location);
                return stop;
            case "BK":
                return Pdf417(i, location);
            case "BV":
                Maxicode(value, location);
                return stop;
            case "BP":
                Postnet(value, location);
                return stop;
        }
        if (s_fonts.ContainsKey(name))
        {
            TextField(name, i, stop, location);
            return stop;
        }
        // Druckerbefehle ohne Inhalt fürs Etikett (Speicher, Formulare, eigene Zeichen, Pause …)
        string code = name is "EX0" or "AR" or "A3" or "*" or "@" or "J" or "C" or "&" or "/" or "0" or "T" or "K" or "WD" or "GR" or "GI"
            or "PI" or "PY" or "BJ" ? "printer" : "unknown";
        _s.Add(ImportOutcome.Missing, code, location, null, name.Length == 0 ? "ESC" : where);
        return stop;
    }

    private string Here(string command) => _label is null ? _s.Location(_command, command) : _s.Location(_labelNumber, _command, command);

    private static int? Int(string text)
    {
        text = text.Trim();
        return text.Length is > 0 and <= 9 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : null;
    }

    private double Mm(double dots) => dots / Units.DotsPerMm(_s.Dpi);

    private void Extend(double right, double bottom)
    {
        _right = Math.Max(_right, right);
        _bottom = Math.Max(_bottom, bottom);
    }

    // ================= Etikett =================

    private void StartLabel()
    {
        _label = PrinterCodeSession.NewLabel(PrinterLanguage.Sbpl, _s.Dpi);
        _labelNumber++;
        _labelCommand = _command;
        _h = _v = 0;
        _expandX = _expandY = 1;
        _pitch = 2;
        _rotation = 0;
        _lineFeed = 0;
        _quantity = 1;
        _proportional = false;
        _sequence = null;
        _variableRatio = null;
        _right = _bottom = 0;
    }

    private void EndLabel()
    {
        var label = _label!;
        _label = null;
        string location = _s.Location(_labelNumber, _labelCommand, "ESC A");
        if (label.MainPage.Items.Count == 0)
        {
            // Nur Einstellungen (S. 51, 57: eigene Datenströme): gelten für die folgenden Etiketten
            _labelNumber--;
            return;
        }
        var setup = label.Setup;
        _s.AssumedDpi();
        bool estimated = _mediaWidth is null || _mediaHeight is null;
        double width = _mediaWidth is { } w and > 0 ? Mm(w) : Mm(_right);
        double height = _mediaHeight is { } h and > 0 ? Mm(h) : Mm(_bottom);
        _s.Size(setup, width, height, estimated, location);
        if (_media is { } media) setup.Media = media;
        if (_darkness is { } darkness) setup.Darkness = Math.Clamp(darkness, 0, LabelValidator.MaxDarkness);
        if (_speed is { } speed) setup.SpeedIps = Math.Clamp(speed, LabelValidator.MinSpeedIps, LabelValidator.MaxSpeedIps);
        if (_cutEvery is { } every)
        {
            setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = every };
            setup.PrintMode = PrintMode.Cutter;
        }
        _s.AddLabel(label, _labelNumber, _quantity, location);
    }

    private bool InLabel(string location, string command)
    {
        if (_label is not null) return true;
        _s.Add(ImportOutcome.Missing, "unknown", location, null, command);
        return false;
    }

    /// <summary>S. 48 „Media Size“: <c>A1aaaabbbb</c> – aaaa senkrecht, bbbb waagrecht in Punkten (gilt bis zur nächsten Angabe).</summary>
    private void MediaSize(string value, string location)
    {
        string digits = new([.. value.Where(char.IsAsciiDigit)]);
        if (value.Contains('V', StringComparison.Ordinal) && value.Contains('H', StringComparison.Ordinal))
        {
            // Schreibweise einiger Modelle: A1V…H…
            int v = value.IndexOf('V', StringComparison.Ordinal), h = value.IndexOf('H', StringComparison.Ordinal);
            string vText = v < h ? value[(v + 1)..h] : value[(v + 1)..];
            string hText = h < v ? value[(h + 1)..v] : value[(h + 1)..];
            _mediaHeight = Int(vText);
            _mediaWidth = Int(hText);
        }
        else if (digits.Length == 8 && digits.Length == value.Trim().Length)
        {
            _mediaHeight = Int(digits[..4]);
            _mediaWidth = Int(digits[4..]);
        }
        else
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC A1" + value);
            return;
        }
        _s.Add(ImportOutcome.Taken, "setup.media", location, null, "ESC A1" + value);
    }

    /// <summary>
    /// S. 67 „Sequential Numbering“: <c>Faaaabcccc[,dd[,ee]]</c> – aaaa gleiche Werte je Schritt, b „+“/„-“, cccc Schritt,
    /// dd zählende Stellen (Standard 8), ee feste Stellen rechts. Gilt für das nächste Feld.
    /// </summary>
    private void Sequence(string value, string location)
    {
        var parts = value.Split(',');
        string head = parts[0];
        int sign = head.IndexOfAny(['+', '-']);
        if (sign <= 0 || Int(head[..sign]) is not { } repeat || Int(head[(sign + 1)..]) is not { } step)
        {
            _s.Add(ImportOutcome.Missing, "counter.approximated", location, null, "ESC F" + value);
            return;
        }
        int digits = parts.Length > 1 && Int(parts[1]) is { } d ? d : 8;
        int free = parts.Length > 2 && Int(parts[2]) is { } f ? f : 0;
        _sequence = (repeat, head[sign] == '-' ? -step : step, digits, free);
    }

    /// <summary>Inhalt eines Feldes: wörtlich oder – nach <c>ESC F</c> – ein Zähler.</summary>
    private string Content(string data, string location)
    {
        if (_sequence is not { } sequence) return PrinterCodeSession.Literal(data);
        _sequence = null;
        if (!data.Any(char.IsAsciiDigit))
        {
            _s.Add(ImportOutcome.Approximated, "counter.approximated", location, null, data);
            return PrinterCodeSession.Literal(data);
        }
        if (sequence.Digits < data.Length - sequence.Free) _s.Add(ImportOutcome.Approximated, "counter.approximated", location, null, data);
        return _s.Counter(_label!, data, sequence.Step, sequence.Repeat, location, sequence.Free);
    }

    // ================= Text =================

    /// <summary>
    /// Schriften U, S, M, XU, XS, XM, OA, OB (S. 34) und WB, WL, XB, XL (S. 36, mit einer Ziffer 0/1 vor den Daten): die
    /// Daten bis zum nächsten ESC. Größe = Punktmatrix × Vergrößerung <c>L</c>; OA/OB wachsen mit der Auflösung (S. 35,
    /// Anmerkung 6). Mit <c>ESC E</c> trennt CR die Zeilen.
    /// </summary>
    private void TextField(string font, int start, int stop, string location)
    {
        if (!InLabel(location, "ESC " + font)) return;
        int from = start;
        if (font is "WB" or "WL" or "XB" or "XL" && from < stop && _data[from] is (byte)'0' or (byte)'1') from++;
        var raw = _data.AsSpan(from, stop - from);
        var (fontWidth, fontHeight) = s_fonts[font];
        double scale = font is "OA" or "OB" ? _s.Dpi / 203.0 : 1;
        double heightDots = fontHeight * scale * _expandY, widthDots = fontWidth * scale * _expandX;
        string text = _s.Decode(raw.Length > PrinterCodeSession.MaxFieldData ? raw[..PrinterCodeSession.MaxFieldData] : raw);
        if (raw.Length > PrinterCodeSession.MaxFieldData) _s.Add(ImportOutcome.Missing, "field.truncated", location, null, PrinterCodeSession.Number(PrinterCodeSession.MaxFieldData));
        string[] lines = _lineFeed > 0 ? Encoding.Latin1.GetString(raw).Split('\r') : [text];
        int y = _v;
        for (int n = 0; n < lines.Length; n++)
        {
            string line = _lineFeed > 0 ? _s.Decode(Encoding.Latin1.GetBytes(lines[n])).Trim('\n', ' ') : lines[n].TrimEnd();
            if (_lineFeed > 0 && line.Length == 0) continue;
            var item = PrinterCodeSession.Text("", Mm(_h), Mm(y), Mm(heightDots), Mm(widthDots));
            item.Content = Content(line, location);
            item.CharacterSpacingMm = Mm(_pitch);
            Rotate(item, location);
            if (!_s.AddItem(_label!, item, location, ImportOutcome.Approximated, "text", PrinterCodeSession.Shorten(line, 40))) return;
            _s.Once(ImportOutcome.Approximated, "text.font", location, font);
            Extend(_h + line.Length * (widthDots + _pitch), y + heightDots);
            y += (int)Math.Round(heightDots) + _lineFeed;
        }
        if (_proportional) _s.Once(ImportOutcome.Approximated, "text.font", location, "PS");
    }

    /// <summary>Drehung des Feldes (S. 63: gegen den Uhrzeigersinn; Plakette zählt im Uhrzeigersinn).</summary>
    private void Rotate(LabelItem item, string location)
    {
        if (_rotation == 0) return;
        item.Angle = (360 - 90 * _rotation) % 360;
        _s.Add(ImportOutcome.Approximated, "text.rotated", location, null, PrinterCodeSession.Number(90 * _rotation));
    }

    // ================= Barcodes =================

    /// <summary>
    /// S. 11–14 „Bar Codes“: <c>Babbcccd</c> (1:3), <c>BDabbcccd</c> (2:5), <c>Dabbcccd</c> (1:2); a Art, bb schmales Element
    /// in Punkten, ccc Höhe in Punkten, d nur bei UCC-128 (Klarschrift 0/1 oben/2 unten). Klarschrift druckt SATO sonst nicht,
    /// außer <c>BD</c> bei UPC/EAN (S. 14, Anmerkung 1).
    /// </summary>
    private void Barcode(string command, string value, string location)
    {
        if (!InLabel(location, "ESC " + command)) return;
        if (value.Length < 6 || Int(value.Substring(1, 2)) is not { } narrow || Int(value.Substring(3, 3)) is not { } height)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC " + command + PrinterCodeSession.Shorten(value, 12));
            return;
        }
        char symbol = value[0];
        string data = value[6..];
        var hr = HumanReadablePosition.None;
        if (symbol == 'I' && data.Length > 0 && data[0] is '0' or '1' or '2')
        {
            hr = data[0] switch { '1' => HumanReadablePosition.Above, '2' => HumanReadablePosition.Below, _ => HumanReadablePosition.None };
            data = data[1..];
        }
        if (command == "BD" && symbol is '3' or '4' or 'E') hr = HumanReadablePosition.Below;
        double ratio = command switch { "BD" => 2.5, "D" => 2.0, _ => 3.0 };
        PlaceBarcode(symbol, data, narrow, ratio, height, hr, location, "ESC " + command + symbol);
    }

    private void PlaceBarcode(char symbol, string data, int narrow, double ratio, int height, HumanReadablePosition hr, string location, string command)
    {
        bool approximated = false;
        Symbology? symbology = symbol switch
        {
            '0' => Symbology.Codabar,
            '1' => Symbology.Code39,
            '2' => Symbology.Interleaved2of5,
            '3' => data.Length == 11 ? Symbology.UpcA : Symbology.Ean13,
            '4' => Symbology.Ean8,
            'A' => Symbology.Msi,
            'C' => Symbology.Code93,
            'E' => Symbology.UpcE,
            'F' => Symbology.Bookland,
            'G' => Symbology.Code128,
            'I' => Symbology.Gs1_128,
            _ => null,
        };
        if (symbology is null)
        {
            _s.Add(ImportOutcome.Missing, "barcode.unsupported", location, null, command);
            return;
        }
        if (symbol == 'C' && data.Length >= 2 && Int(data[..2]) is { } count && count == data.Length - 2) data = data[2..];
        if (symbol == 'G' && data.Contains('>', StringComparison.Ordinal))
        {
            // Code 128: „>“ + Buchstabe wählt Zeichensatz bzw. Startzeichen (S. 12, Beispiel mit „>G“, „>B“, „>C“) – Plakette wählt selbst
            var sb = new StringBuilder();
            for (int k = 0; k < data.Length; k++)
            {
                if (data[k] == '>' && k + 1 < data.Length) k++;
                else sb.Append(data[k]);
            }
            data = sb.ToString();
            approximated = true;
        }
        if (symbol is '1' or '0' && data.Length >= 2 && data[0] == data[^1] && data[0] is '*' or 'A' or 'B' or 'C' or 'D')
        {
            // Code 39 und Codabar: Start-/Stoppzeichen stehen in den Daten (S. 12, Beispiel „*CODE 39*“)
            data = data[1..^1];
        }
        var item = new BarcodeItem
        {
            X = Mm(_h),
            Y = Mm(_v),
            Symbology = symbology.Value,
            Content = Content(_s.Decode(Encoding.Latin1.GetBytes(data)), location),
            ModuleWidthDots = Math.Clamp(narrow, 1, 99),
            Ratio = ratio,
            HeightMm = Math.Clamp(Mm(Math.Max(1, height)), 0.1, LabelValidator.MaxBarcodeHeightMm),
            HumanReadable = hr,
        };
        Rotate(item, location);
        if (!_s.AddItem(_label!, item, location, approximated ? ImportOutcome.Approximated : ImportOutcome.Taken, "barcode",
            symbology.Value.ToString(), PrinterCodeSession.Shorten(data, 40))) return;
        Extend(_h + narrow * (data.Length + 4) * 11, _v + height);
    }

    /// <summary>S. 17 „Bar Codes, Variable Ratio“: <c>BTabbccddee</c> – a Art (0 Codabar, 1 Code 39, 2 I 2/5), Punkte der Elemente.</summary>
    private void VariableRatio(string value, string location)
    {
        if (value.Length >= 9 && Int(value[..1]) is { } symbol and <= 2 && Int(value.Substring(1, 2)) is { } ns && Int(value.Substring(3, 2)) is { } ws
            && Int(value.Substring(5, 2)) is { } nb && Int(value.Substring(7, 2)) is { } wb)
            _variableRatio = (symbol, ns, ws, nb, wb);
        else _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC BT" + PrinterCodeSession.Shorten(value, 12));
    }

    /// <summary>S. 16 „Bar Codes, Expansion“: <c>BWaabbb</c> – Vergrößerung aa, Höhe bbb in Punkten, dann die Daten.</summary>
    private void VariableRatioBarcode(string value, string location)
    {
        if (!InLabel(location, "ESC BW")) return;
        if (_variableRatio is not { } vr || value.Length < 5 || Int(value[..2]) is not { } factor || Int(value.Substring(2, 3)) is not { } height)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC BW" + PrinterCodeSession.Shorten(value, 12));
            return;
        }
        _variableRatio = null;
        int narrow = Math.Max(1, vr.NarrowBar * Math.Max(1, factor));
        double ratio = vr.NarrowBar > 0 ? Math.Clamp((double)vr.WideBar / vr.NarrowBar, 2, 3) : 3;
        if (vr.NarrowSpace != vr.NarrowBar || vr.WideSpace != vr.WideBar) _s.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "ESC BT");
        PlaceBarcode((char)('0' + vr.Symbol), value[5..], narrow, ratio, height, HumanReadablePosition.None, location, "ESC BW");
    }

    /// <summary>
    /// S. 85 „PDF417“: <c>BKaabbcddeeffff</c> + Daten – aa Modul, bb Zeilenhöhe in Punkten, c Sicherheitsstufe, dd Codewörter
    /// je Zeile, ee Zeilen, ffff Zahl der Zeichen (die Daten dürfen Steuerzeichen enthalten).
    /// </summary>
    private int Pdf417(int i, string location)
    {
        if (i + 13 > _data.Length || !InLabel(location, "ESC BK")) return Parameter(i, out _);
        string head = Encoding.Latin1.GetString(_data, i, 13);
        if (Int(head[..2]) is not { } module || Int(head.Substring(2, 2)) is not { } pitch || Int(head.Substring(4, 1)) is not { } security
            || Int(head.Substring(5, 2)) is not { } columns || Int(head.Substring(7, 2)) is not { } rows || Int(head.Substring(9, 4)) is not { } count)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC BK" + head);
            return Parameter(i, out _);
        }
        int start = i + 13, length = Math.Min(count, _data.Length - start);
        string data = _s.Decode(_data.AsSpan(start, length));
        var item = new BarcodeItem
        {
            X = Mm(_h),
            Y = Mm(_v),
            Symbology = Symbology.Pdf417,
            Content = PrinterCodeSession.Literal(data),
            ModuleWidthDots = Math.Clamp(module, 1, 99),
            HeightMm = Math.Clamp(Mm(pitch), 0.1, LabelValidator.MaxBarcodeHeightMm),
            Pdf417Security = Math.Clamp(security, 0, 8),
            Pdf417Columns = columns,
            Pdf417Rows = rows,
            Pdf417RowHeightFactor = module > 0 ? Math.Clamp((double)pitch / module, 1, 10) : null,
            HumanReadable = HumanReadablePosition.None,
        };
        if (_s.AddItem(_label!, item, location, ImportOutcome.Approximated, "barcode", nameof(Symbology.Pdf417), PrinterCodeSession.Shorten(data, 40)))
            Extend(_h + module * 17 * Math.Max(4, columns + 4), _v + pitch * Math.Max(3, rows));
        int end = start + length;
        return end < _data.Length && _data[end] != Esc ? Parameter(end, out _) : end;
    }

    /// <summary>S. 83 „Maxicode“: <c>BVa,b,c,Postleitzahl,Land,Dienst,Daten</c> bis ESC – angenähert als MaxiCode mit den ganzen Daten.</summary>
    private void Maxicode(string value, string location)
    {
        if (!InLabel(location, "ESC BV")) return;
        var item = new BarcodeItem
        {
            X = Mm(_h),
            Y = Mm(_v),
            Symbology = Symbology.MaxiCode,
            Content = PrinterCodeSession.Literal(_s.Decode(Encoding.Latin1.GetBytes(value))),
            HumanReadable = HumanReadablePosition.None,
        };
        if (_s.AddItem(_label!, item, location, ImportOutcome.Approximated, "barcode", nameof(Symbology.MaxiCode), PrinterCodeSession.Shorten(value, 40)))
            Extend(_h + Units.ToDots(28, _s.Dpi), _v + Units.ToDots(27, _s.Dpi));
    }

    /// <summary>S. 50 „Postnet“: <c>BP</c> + 5, 6, 9 oder 11 Ziffern.</summary>
    private void Postnet(string value, string location)
    {
        if (!InLabel(location, "ESC BP")) return;
        var item = new BarcodeItem
        {
            X = Mm(_h),
            Y = Mm(_v),
            Symbology = Symbology.Postnet,
            Content = PrinterCodeSession.Literal(value.Trim()),
            HumanReadable = HumanReadablePosition.None,
        };
        if (_s.AddItem(_label!, item, location, ImportOutcome.Approximated, "barcode", nameof(Symbology.Postnet), value.Trim()))
            Extend(_h + value.Length * Units.ToDots(3.2, _s.Dpi), _v + Units.ToDots(3.2, _s.Dpi));
    }

    // ================= Linien, Flächen, Bilder =================

    /// <summary>
    /// S. 45 „Lines and Boxes“: Linie <c>FWaabcccc</c> (aa Stärke, b H/V, cccc Länge), Rahmen <c>FWaabbVccccHdddd</c>
    /// (aa Stärke der waagrechten, bb der senkrechten Seiten, cccc Höhe, dddd Breite; die Reihenfolge V/H wie im Beispiel
    /// auch umgekehrt).
    /// </summary>
    private void Lines(string value, string location)
    {
        if (!InLabel(location, "ESC FW")) return;
        if (value.Length >= 4 && Int(value[..2]) is { } stroke && value[2] is 'H' or 'V' && Int(value[3..]) is { } length)
        {
            var line = new LineItem
            {
                X = Mm(_h),
                Y = Mm(_v),
                LengthMm = Mm(Math.Max(1, length)),
                ThicknessMm = Mm(Math.Max(1, stroke)),
            };
            if (value[2] == 'V')
            {
                // Senkrecht: Strich nach unten, sein umschließendes Rechteck oben links an H/V
                line.Angle = 90;
                Extend(_h + stroke, _v + length);
            }
            else Extend(_h + length, _v + stroke);
            _s.AddItem(_label!, line, location, ImportOutcome.Taken, "line", _s.Mm2(line.LengthMm), _s.Mm2(line.ThicknessMm));
            return;
        }
        int v = value.IndexOf('V', StringComparison.Ordinal), h = value.IndexOf('H', StringComparison.Ordinal);
        if (value.Length >= 6 && v >= 4 && h >= 4 && Int(value[..2]) is { } top && Int(value.Substring(2, 2)) is { } side
            && Int(v < h ? value[(v + 1)..h] : value[(v + 1)..]) is { } boxHeight && Int(h < v ? value[(h + 1)..v] : value[(h + 1)..]) is { } boxWidth)
        {
            var box = new RectangleItem
            {
                X = Mm(_h),
                Y = Mm(_v),
                WidthMm = Mm(Math.Max(1, boxWidth)),
                HeightMm = Mm(Math.Max(1, boxHeight)),
                ThicknessMm = Mm(Math.Max(1, Math.Max(top, side))),
            };
            Extend(_h + boxWidth, _v + boxHeight);
            _s.AddItem(_label!, box, location, top == side ? ImportOutcome.Taken : ImportOutcome.Approximated, "box",
                _s.Mm2(box.WidthMm), _s.Mm2(box.HeightMm));
            return;
        }
        _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC FW" + PrinterCodeSession.Shorten(value, 16));
    }

    /// <summary>S. 61 „Reverse Image“: <c>(aaaa,bbbb</c> – Breite und Höhe der umgekehrten Fläche ab H/V.</summary>
    private void Reverse(string value, string location)
    {
        if (!InLabel(location, "ESC (")) return;
        var parts = value.Split(',');
        if (parts.Length != 2 || Int(parts[0]) is not { } width || Int(parts[1]) is not { } height || width <= 0 || height <= 0)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC (" + PrinterCodeSession.Shorten(value, 16));
            return;
        }
        var item = new InverseItem { X = Mm(_h), Y = Mm(_v), WidthMm = Mm(width), HeightMm = Mm(height) };
        Extend(_h + width, _v + height);
        _s.AddItem(_label!, item, location, ImportOutcome.Taken, "inverse", _s.Mm2(item.WidthMm), _s.Mm2(item.HeightMm));
    }

    /// <summary>
    /// S. 41–42 „Graphics, Custom“: <c>Gabbbccc</c> + Daten – a = H (Hex) oder B (binär), bbb Blöcke zu 8 Punkten waagrecht
    /// (= Bytes je Zeile), ccc Blöcke zu 8 Punkten senkrecht; Bit 1 = schwarz, höchstwertiges Bit links, Zeilen von oben.
    /// </summary>
    private int Graphic(string name, int i, string location)
    {
        bool hex = name == "GH";
        if (i + 6 > _data.Length || Int(Encoding.ASCII.GetString(_data, i, 3)) is not { } columns || Int(Encoding.ASCII.GetString(_data, i + 3, 3)) is not { } blocks
            || columns == 0 || blocks == 0)
        {
            _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "ESC " + name);
            return Parameter(Math.Min(i, _data.Length), out _);
        }
        int rows = blocks * 8;
        long bytes = (long)columns * rows;
        int start = i + 6;
        if (bytes * 8 > PrinterCodeImages.MaxPixels || _s.DecodedBytes + bytes > PrinterCodeSession.MaxDecodedBytes)
        {
            _s.Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, PrinterCodeSession.Number(columns * 8), PrinterCodeSession.Number(rows));
            return hex ? Parameter(start, out _) : Math.Min(_data.Length, start + (int)Math.Min(bytes, int.MaxValue));
        }
        byte[] bits = new byte[bytes];
        int end;
        if (hex)
        {
            end = Parameter(start, out var raw);
            // Zeilenumbrüche, Leerzeichen und Tabulatoren zwischen den Hexziffern überliest der Import (umbrochene Dateien)
            string text = new([.. raw.Where(ch => ch is not (' ' or '\t' or '\r' or '\n'))]);
            int k = 0;
            for (int n = 0; n + 1 < text.Length && k < bits.Length; n += 2)
            {
                if (!byte.TryParse(text.AsSpan(n, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bits[k]))
                {
                    _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "ESC " + name);
                    return end;
                }
                k++;
            }
            if (k < bits.Length) _s.Add(ImportOutcome.Approximated, "graphic.invalid", location, null, "ESC " + name);
        }
        else
        {
            int available = (int)Math.Min(bytes, _data.Length - start);
            _data.AsSpan(start, available).CopyTo(bits);
            end = start + available;
            if (available < bytes) _s.Add(ImportOutcome.Approximated, "graphic.invalid", location, null, "ESC " + name);
        }
        _s.DecodedBytes += bytes;
        if (_label is null)
        {
            _s.Add(ImportOutcome.Missing, "unknown", location, null, "ESC " + name);
            return end;
        }
        var bitmap = PrinterCodeImages.FromRows(bits, columns, rows);
        PlaceImage(bitmap, location, "graphic", PrinterCodeSession.Number(bitmap.Width), PrinterCodeSession.Number(bitmap.Height));
        return end;
    }

    /// <summary>S. 43 „Graphics, PCX“: <c>GPaaaaa,</c> + aaaaa Bytes PCX-Daten.</summary>
    private int Pcx(int i, string location)
    {
        int comma = Array.IndexOf(_data, (byte)',', i, Math.Min(8, _data.Length - i));
        if (comma < 0 || Int(Encoding.ASCII.GetString(_data, i, comma - i)) is not { } count)
        {
            _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, "ESC GP");
            return Parameter(i, out _);
        }
        int start = comma + 1, length = Math.Min(count, _data.Length - start);
        var result = PrinterCodeImages.Decode(_data.AsSpan(start, length).ToArray(), PrinterCodeSession.MaxDecodedBytes - _s.DecodedBytes,
            out var bitmap, out long used, out int width, out int height);
        _s.DecodedBytes += used;
        int end = start + length;
        if (!Image(result, bitmap, width, height, location, "ESC GP") || !InLabel(location, "ESC GP")) return end;
        PlaceImage(bitmap!, location, "graphic", PrinterCodeSession.Number(width), PrinterCodeSession.Number(height));
        return end;
    }

    private bool Image(ImageDecode result, MonoBitmap? bitmap, int width, int height, string location, string command)
    {
        switch (result)
        {
            case ImageDecode.Ok when bitmap is not null:
                return true;
            case ImageDecode.TooLarge:
                _s.Add(ImportOutcome.Missing, "graphic.tooLarge", location, null, PrinterCodeSession.Number(width), PrinterCodeSession.Number(height));
                return false;
            case ImageDecode.Unsupported:
                _s.Add(ImportOutcome.Missing, "graphic.format", location, null, command);
                return false;
            default:
                _s.Add(ImportOutcome.Missing, "graphic.invalid", location, null, command);
                return false;
        }
    }

    /// <summary>Ein Bild an H/V; Grafiken drehen nicht mit (S. 42, Anmerkung 3).</summary>
    private void PlaceImage(MonoBitmap bitmap, string location, string code, params string[] arguments)
    {
        var item = _s.Image(bitmap, Mm(_h), Mm(_v), Mm(bitmap.Width), Mm(bitmap.Height), null);
        if (_s.AddItem(_label!, item, location, ImportOutcome.Taken, code, arguments)) Extend(_h + bitmap.Width, _v + bitmap.Height);
    }
}
