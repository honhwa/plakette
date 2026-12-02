// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Printer;
using Plakette.Core.Model;

namespace Plakette.Core.Import.Tspl;

/// <summary>
/// Liest TSPL/TSPL2 wie ein Drucker, ohne zu drucken: <c>CLS</c> leert den Bildspeicher, jedes <c>PRINT</c> druckt ihn als
/// Etikett. Texte in den eingebauten Schriften, Textblöcke, 1D-Barcodes, QR, Data Matrix, PDF417, Aztec, MaxiCode, Balken,
/// Rahmen, Kreise, Ellipsen, schräge Linien, invertierte und gelöschte Bereiche, Grafiken (<c>BITMAP</c>) und Zähler
/// (<c>SET COUNTER</c>, <c>@n</c>).
/// Quelle: „TSPL/TSPL2 Programming Manual“, TSC Auto ID Technology, 31-0000001-00 (© 2025), Abschnitte Setup and System
/// Commands (SIZE, GAP, BLINE, SPEED, DENSITY, DIRECTION, REFERENCE, CODEPAGE, CLS), Label Formatting Commands (BAR,
/// BARCODE, BITMAP, BOX, CIRCLE, DIAGONAL, ELLIPSE, ERASE, REVERSE, TEXT, BLOCK, QRCODE, DMATRIX, PDF417, AZTEC, MAXICODE,
/// PRINT) und Object Position Calculation (S. XI: 8/12/24 Punkte je mm).
/// </summary>
internal sealed class TsplInterpreter
{
    /// <summary>Zellen der eingebauten Schriften „1“–„8“ in Punkten (Breite × Höhe) bei 203 dpi (TEXT, Tabelle der Schriften).</summary>
    private static readonly Dictionary<string, (int Width, int Height)> s_fonts = new(StringComparer.Ordinal)
    {
        ["1"] = (8, 12),
        ["2"] = (12, 20),
        ["3"] = (16, 24),
        ["4"] = (24, 32),
        ["5"] = (32, 48),
        ["6"] = (14, 19),
        ["7"] = (21, 27),
        ["8"] = (14, 25),
    };

    /// <summary>Barcodearten von <c>BARCODE</c> (Tabelle „code type“) → Plakette, mit Prüfziffer bzw. angenähert.</summary>
    private static readonly Dictionary<string, (Symbology Symbology, bool CheckDigit, bool Approximated)> s_barcodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["128"] = (Symbology.Code128, false, false),
        ["128M"] = (Symbology.Code128, false, true),
        ["EAN128"] = (Symbology.Gs1_128, false, false),
        ["25"] = (Symbology.Interleaved2of5, false, false),
        ["25C"] = (Symbology.Interleaved2of5, true, false),
        ["39"] = (Symbology.Code39FullAscii, false, false),
        ["39C"] = (Symbology.Code39FullAscii, true, false),
        ["39S"] = (Symbology.Code39, false, false),
        ["93"] = (Symbology.Code93, false, false),
        ["EAN13"] = (Symbology.Ean13, false, false),
        ["EAN13+2"] = (Symbology.Ean13Plus2, false, false),
        ["EAN13+5"] = (Symbology.Ean13Plus5, false, false),
        ["EAN8"] = (Symbology.Ean8, false, false),
        ["EAN8+2"] = (Symbology.Ean8Plus2, false, false),
        ["EAN8+5"] = (Symbology.Ean8Plus5, false, false),
        ["CODA"] = (Symbology.Codabar, false, false),
        ["POST"] = (Symbology.Postnet, false, false),
        ["UPCA"] = (Symbology.UpcA, false, false),
        ["UPCA+2"] = (Symbology.UpcAPlus2, false, false),
        ["UPCA+5"] = (Symbology.UpcAPlus5, false, false),
        ["UPCE"] = (Symbology.UpcE, false, false),
        ["UPCE+2"] = (Symbology.UpcEPlus2, false, false),
        ["UPCE+5"] = (Symbology.UpcEPlus5, false, false),
        ["MSI"] = (Symbology.Msi, false, false),
        ["MSIC"] = (Symbology.Msi, true, false),
        ["PLESSEY"] = (Symbology.Plessey, false, false),
        ["ITF14"] = (Symbology.Itf14, false, false),
        ["EAN14"] = (Symbology.Ean14, false, false),
        ["PLANET"] = (Symbology.Planet, false, false),
        ["LOGMARS"] = (Symbology.Code39, false, true),
    };

    /// <summary>Größter Faktor bzw. größte Punktgröße einer Schrift (Schutz vor Überlauf; weit über der Anleitung).</summary>
    private const double MaxMultiplier = 1000;

    /// <summary>Anführungszeichen im Inhalt (TEXT: <c>\["]</c>) und sein Ersatz beim Zerlegen.</summary>
    private const string QuoteEscape = "\\[\"]", Quote = "\u0001";

    private readonly PrinterDataReader _reader;
    private readonly PrinterLabelBuilder _b;
    private readonly LabelBuffer _buffer = new();
    private readonly PrinterSetupState _setup = new();
    private readonly Dictionary<string, CounterVariable> _counters = new(StringComparer.OrdinalIgnoreCase);
    private Encoding _encoding;
    private bool _encodingGiven;
    private bool _nonAscii;

    // Objekte im Bildspeicher, die schon gedruckt wurden (der Speicher bleibt bis CLS)
    private int _printed;

    public TsplInterpreter(byte[] data, PrinterLabelBuilder builder)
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
            int skip = 0;
            while (skip < peek.Length && peek[skip] is (byte)' ' or (byte)'\t') skip++;
            if (StartsWithWord(peek[skip..], "BITMAP"u8))
            {
                _reader.ReadBytes(skip);
                Bitmap();
                continue;
            }
            if (StartsWithWord(peek[skip..], "DOWNLOAD"u8))
            {
                _reader.ReadBytes(skip);
                Download();
                continue;
            }
            string line = _reader.ReadLine().Trim();
            if (line.Length == 0) continue;
            Handle(line);
        }
        if (_buffer.Items.Count > _printed) _b.Add(ImportOutcome.Missing, "notPrinted", null, null, PrinterLabelBuilder.Number(_buffer.Items.Count - _printed));
        if (_nonAscii && !_encodingGiven) _b.Once(ImportOutcome.Approximated, "encoding", null, "437");
        return _b.Finish(sourceName);
    }

    private static bool StartsWithWord(ReadOnlySpan<byte> line, ReadOnlySpan<byte> word)
    {
        if (line.Length <= word.Length) return false;
        for (int i = 0; i < word.Length; i++)
            if ((line[i] & 0xDF) != word[i]) return false;
        return line[word.Length] is (byte)' ' or (byte)'\t';
    }

    private string Here(string command) => _b.Location(_reader.Line, command);

    private void Handle(string line)
    {
        int space = line.IndexOfAny([' ', '\t']);
        string word = space < 0 ? line : line[..space];
        // \["] (Anführungszeichen im Inhalt) vorab durch ein Steuerzeichen ersetzt, damit es die Parameter nicht trennt
        string rest = space < 0 ? "" : line[(space + 1)..].Trim().Replace(QuoteEscape, Quote, StringComparison.Ordinal);
        string command = word.ToUpperInvariant();
        string location = Here(word);
        if (command == "REM" || line.StartsWith('\''))
        {
            _buffer.Comments.Append(command == "REM" ? rest : line[1..].Trim()).Append('\n');
            _b.Once(ImportOutcome.Taken, "comment", location);
            return;
        }
        if (line.StartsWith('@') && line.Contains('=', StringComparison.Ordinal))
        {
            CounterValue(line, location);
            return;
        }
        var p = PrinterDataReader.SplitParameters(rest, ',', '\0');
        switch (command)
        {
            case "SIZE":
                Size(p, location);
                return;
            case "GAP":
            case "BLINE":
                Gap(command, p, location);
                return;
            case "SPEED":
                if (p.Count > 0 && PrinterDataReader.Number(p[0]) is { } speed and > 0)
                {
                    _setup.SpeedIps = (int)Math.Round(speed, MidpointRounding.AwayFromZero);
                    _b.Add(speed == Math.Floor(speed) ? ImportOutcome.Taken : ImportOutcome.Approximated, "setup", location, null, word);
                }
                else Syntax(location);
                return;
            case "DENSITY":
                if (PrinterDataReader.Int(p, 0) is { } density and >= 0 and <= 15)
                {
                    // DENSITY 0 … 15 auf die Skala 0 … 30 der Schwärzung (wie der Erzeuger, umgekehrt)
                    _setup.Darkness = density * 2;
                    _b.Add(ImportOutcome.Taken, "setup", location, null, word);
                }
                else Syntax(location);
                return;
            case "DIRECTION":
            {
                int direction = PrinterDataReader.Int(p, 0) ?? 0;
                _setup.Rotate180 = direction == 1;
                if (direction == 1) _b.Add(ImportOutcome.Approximated, "setup.rotate", location, null, "DIRECTION 1");
                if (PrinterDataReader.Int(p, 1) is 1) _b.Add(ImportOutcome.Missing, "ignored", location, null, "DIRECTION …,1");
                return;
            }
            case "REFERENCE":
                if (PrinterDataReader.Int(p, 0) is { } rx && PrinterDataReader.Int(p, 1) is { } ry)
                {
                    _setup.HomeX = Math.Max(0, rx);
                    _setup.HomeY = Math.Max(0, ry);
                    if (rx != 0 || ry != 0) _b.Add(ImportOutcome.Taken, "setup.offset", location, null, word);
                }
                else Syntax(location);
                return;
            case "CODEPAGE":
                CodePage(rest, location);
                return;
            case "CLS":
                _buffer.ClearImage();
                _printed = 0;
                return;
            case "TEXT":
                Text(p, location);
                return;
            case "BLOCK":
                Block(p, location);
                return;
            case "BARCODE":
                Barcode(p, location);
                return;
            case "QRCODE":
                Qr(p, location);
                return;
            case "DMATRIX":
                Matrix(p, location);
                return;
            case "PDF417":
            case "AZTEC":
            case "MAXICODE":
                Other2D(command, p, location);
                return;
            case "BAR":
                if (Ints(p, 4) is { } bar) _b.Bar(_buffer, bar[0], bar[1], bar[2], bar[3], false, location);
                else Syntax(location);
                return;
            case "ERASE":
                if (Ints(p, 4) is { } erase) _b.Bar(_buffer, erase[0], erase[1], erase[2], erase[3], true, location);
                else Syntax(location);
                return;
            case "REVERSE":
                if (Ints(p, 4) is { } reverse) _b.Inverse(_buffer, reverse[0], reverse[1], reverse[2], reverse[3], location);
                else Syntax(location);
                return;
            case "BOX":
                // BOX x,y,x_end,y_end,Stärke[,Radius]: Außenmaß bis zur Endecke (Lesart, siehe limitations.md)
                if (Ints(p, 5) is { } box)
                {
                    int radius = PrinterDataReader.Int(p, 5) ?? 0;
                    int w = box[2] - box[0], h = box[3] - box[1];
                    int rounding = radius > 0 && Math.Min(w, h) > 0 ? (int)Math.Round(radius * 16.0 / Math.Min(w, h)) : 0;
                    if (rounding > 0) _b.Add(ImportOutcome.Approximated, "box", location);
                    _b.Box(_buffer, box[0], box[1], w, h, box[4], rounding, location);
                }
                else Syntax(location);
                return;
            case "CIRCLE":
                if (Ints(p, 4) is { } circle) _b.Ellipse(_buffer, circle[0], circle[1], circle[2], circle[2], circle[3], location);
                else Syntax(location);
                return;
            case "ELLIPSE":
                if (Ints(p, 5) is { } ellipse) _b.Ellipse(_buffer, ellipse[0], ellipse[1], ellipse[2], ellipse[3], ellipse[4], location);
                else Syntax(location);
                return;
            case "DIAGONAL":
                if (Ints(p, 5) is { } d) _b.Diagonal(_buffer, d[0], d[1], d[2], d[3], d[4], location);
                else Syntax(location);
                return;
            case "PRINT":
            {
                long sets = Math.Max(1, PrinterDataReader.Int(p, 0) ?? 1), copies = Math.Max(1, PrinterDataReader.Int(p, 1) ?? 1);
                if (PrinterDataReader.Int(p, 0) is -1) _b.Add(ImportOutcome.Approximated, "quantity", location, null, "-1");
                _b.Emit(_buffer, _setup, location, sets, copies);
                _printed = _buffer.Items.Count;
                return;
            }
            case "SET":
                if (p.Count > 0 && rest.StartsWith("COUNTER", StringComparison.OrdinalIgnoreCase)) Counter(rest, location);
                else _b.Add(ImportOutcome.Missing, "ignored", location, null, PrinterLabelBuilder.Shorten(line, 24));
                return;
            case "PUTBMP":
            case "PUTPCX":
            case "PUTPNG":
                _b.Add(ImportOutcome.Missing, "graphic.stored", location, null, p.Count > 2 ? p[2].Trim().Trim('"') : word);
                return;
            case "EOP":
                return;
            case "OFFSET":
            case "SHIFT":
            case "LIMITFEED":
            case "GAPDETECT":
            case "BLINEDETECT":
            case "AUTODETECT":
            case "HOME":
            case "FORMFEED":
            case "FEED":
            case "BACKFEED":
            case "BACKUP":
            case "CUT":
            case "SOUND":
            case "DELAY":
            case "KILL":
            case "MOVE":
            case "RUN":
            case "EOJ":
            case "SELFTEST":
            case "INITIALPRINTER":
                _b.Add(ImportOutcome.Missing, "ignored", location, null, word);
                return;
        }
        if (line.Contains('=', StringComparison.Ordinal) || command is "IF" or "FOR" or "NEXT" or "GOTO" or "GOSUB" or "RETURN" or "END" or "INPUT" or "OPEN" or "CLOSE" or "READ" or "WRITE")
        {
            _b.Add(ImportOutcome.Missing, "expression", location, null, PrinterLabelBuilder.Shorten(line, 24));
            return;
        }
        _b.Add(ImportOutcome.Missing, "unknown", location, null, PrinterLabelBuilder.Shorten(line, 24));
    }

    // ================= Einrichtung =================

    /// <summary>SIZE m[,n]: Breite und Länge – ohne Einheit in Zoll, mit „mm“ in Millimetern, mit „dot“ in Punkten.</summary>
    private void Size(List<string> p, string location)
    {
        if (p.Count == 0 || Length(p[0]) is not { } width)
        {
            Syntax(location);
            return;
        }
        Apply(width, mm => _setup.WidthMm = mm, dots => _setup.WidthDots = dots);
        if (p.Count > 1 && Length(p[1]) is { } height) Apply(height, mm => _setup.HeightMm = mm, dots => _setup.HeightDots = dots);
        _b.Add(ImportOutcome.Taken, "setup", location, null, "SIZE");
    }

    private void Apply((double Value, string Unit) length, Action<double> mm, Action<int> dots)
    {
        switch (length.Unit)
        {
            case "dot":
                dots((int)Math.Round(length.Value));
                break;
            case "mm":
                mm(length.Value);
                break;
            default:
                mm(length.Value * 25.4);
                break;
        }
    }

    /// <summary>GAP m,n bzw. BLINE m,n: Lücke bzw. Schwarzmarke m (0 = Endlosmaterial), Versatz n.</summary>
    private void Gap(string command, List<string> p, string location)
    {
        if (p.Count == 0 || Length(p[0]) is not { } gap)
        {
            Syntax(location);
            return;
        }
        _setup.Media = gap.Value == 0 ? MediaType.Continuous : command == "BLINE" ? MediaType.BlackMark : MediaType.Gap;
        _b.Add(ImportOutcome.Taken, "setup", location, null, command);
        if (p.Count > 1 && Length(p[1]) is { Value: not 0 }) _b.Add(ImportOutcome.Approximated, "ignored", location, null, command + " …," + p[1].Trim());
    }

    /// <summary>Länge mit Einheit („40 mm“, „4“ = Zoll, „800 dot“).</summary>
    private static (double Value, string Unit)? Length(string text)
    {
        text = text.Trim();
        string unit = "inch";
        if (text.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
        {
            unit = "mm";
            text = text[..^2];
        }
        else if (text.EndsWith("dot", StringComparison.OrdinalIgnoreCase))
        {
            unit = "dot";
            text = text[..^3];
        }
        return PrinterDataReader.Number(text) is { } value and >= 0 ? (value, unit) : null;
    }

    /// <summary>
    /// CODEPAGE n: Zeichensatz der Texte – Nummern der DOS- und Windows-Codepages (437, 850, 1250 … 1258, 932, 936, 949,
    /// 950 …), die ISO-Zeichensätze <c>8859-1</c> … <c>8859-15</c> und <c>UTF-8</c> (Tabelle zu CODEPAGE). Die 7-Bit-Namen
    /// (USA, BRI, GER …) bleiben angenähert.
    /// </summary>
    private void CodePage(string rest, string location)
    {
        string name = rest.Trim().Trim('"');
        int? codePage = null;
        if (name.Replace("-", "", StringComparison.Ordinal).Equals("UTF8", StringComparison.OrdinalIgnoreCase)) codePage = 65001;
        else if (name.StartsWith("8859-", StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int iso) && iso is >= 1 and <= 16)
            codePage = 28590 + iso; // ISO 8859-n hat in .NET die Codepage 28590 + n
        else if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0) codePage = number;
        if (codePage is { } page && PrinterLabelBuilder.EncodingFor(page) is { } encoding)
        {
            _encoding = encoding;
            _encodingGiven = true;
            _b.Add(ImportOutcome.Taken, "setup", location, null, "CODEPAGE");
            return;
        }
        _b.Add(ImportOutcome.Approximated, "encoding", location, null, name);
    }

    // ================= Objekte =================

    /// <summary>TEXT x,y,"Schrift",Drehung,x-Faktor,y-Faktor,[Ausrichtung,]"Inhalt".</summary>
    private void Text(List<string> p, string location)
    {
        if (p.Count < 7 || Ints(p, 2) is not { } v)
        {
            Syntax(location);
            return;
        }
        int alignment = p.Count >= 8 ? PrinterDataReader.Int(p, 6) ?? 0 : 0;
        var (content, sample) = Content(string.Join(",", p.Skip(p.Count >= 8 ? 7 : 6)), location);
        var (cellW, cellH, fontName) = Font(p[2], PrinterDataReader.Number(p[4]) ?? 1, PrinterDataReader.Number(p[5]) ?? 1);
        int quarter = Quarter(PrinterDataReader.Int(p, 3) ?? 0, location);
        var item = _b.Text(_buffer, content, sample, v[0], v[1], quarter, cellW, cellH, false, location, fontName);
        if (item is not null && alignment is 2 or 3) Align(item, v[0], alignment, quarter, location);
    }

    /// <summary>Ausrichtung 2 (Mitte) bzw. 3 (rechts): x ist die Mitte bzw. das rechte Ende des ungedrehten Textes.</summary>
    private void Align(LabelItem item, int x, int alignment, int quarter, string location)
    {
        if (quarter != 0)
        {
            _b.Once(ImportOutcome.Approximated, "text.align", location, alignment.ToString(CultureInfo.InvariantCulture));
            return;
        }
        int width = _b.Dots(Width(item));
        item.X = _b.Mm(alignment == 2 ? x - width / 2 : x - width);
    }

    private double Width(LabelItem item)
    {
        using var drawing = Rendering.LabelLayout.Prepare(item, Rendering.LabelRenderer.ResolveContent(item, new ResolvedLabel(_buffer.Samples), out _), _b.Dpi);
        return _b.Mm(drawing.Width);
    }

    /// <summary>BLOCK x,y,Breite,Höhe,"Schrift",Drehung,x-Faktor,y-Faktor,[Abstand,][Ausrichtung,][Anpassen,]"Inhalt": Textblock mit Umbruch.</summary>
    private void Block(List<string> p, string location)
    {
        if (p.Count < 9 || Ints(p, 4) is not { } v)
        {
            Syntax(location);
            return;
        }
        int dataIndex = p.FindIndex(8, s => s.TrimStart().StartsWith('"') || s.TrimStart().StartsWith('@'));
        if (dataIndex < 0) dataIndex = p.Count - 1;
        var (content, sample) = Content(string.Join(",", p.Skip(dataIndex)), location);
        (content, sample) = _b.LimitField(content, sample, location);
        var (_, cellH, fontName) = Font(p[4], PrinterDataReader.Number(p[6]) ?? 1, PrinterDataReader.Number(p[7]) ?? 1);
        int quarter = Quarter(PrinterDataReader.Int(p, 5) ?? 0, location);
        int alignment = dataIndex > 9 ? PrinterDataReader.Int(p, 9) ?? 0 : 0;
        var item = new TextBoxItem
        {
            Font = TextFont.Printer,
            Content = content,
            FontHeightMm = Math.Clamp(_b.Mm(cellH), TextItemBase.MinFontMm, TextItemBase.MaxFontMm),
            WidthMm = _b.Mm(Math.Max(1, v[2])),
            HeightMm = _b.Mm(Math.Max(1, v[3])),
            IgnoreOverflow = true,
            Alignment = alignment switch
            {
                2 => TextAlign.Center,
                3 => TextAlign.Right,
                _ => TextAlign.Left,
            },
            Angle = quarter * 90,
        };
        if (fontName is not null) _b.Once(ImportOutcome.Approximated, "text.font", location, fontName);
        var (x, y, w, h) = PrinterLabelBuilder.Rotated(v[0], v[1], v[2], v[3], quarter);
        item.X = _b.Mm(x);
        item.Y = _b.Mm(y);
        _b.AddItem(_buffer, item, x + w, y + h, location, "block", PrinterLabelBuilder.Shorten(sample));
    }

    /// <summary>Zelle einer Schrift: „1“–„8“ aus der Tabelle (× Faktoren), „0“ bzw. eine TTF-Schrift mit Faktoren in Punkt (1/72 Zoll).</summary>
    private (int Width, int Height, string? FontName) Font(string raw, double xMul, double yMul)
    {
        string font = raw.Trim().Trim('"');
        // Faktoren laut Anleitung 1 … 10 bzw. Punktgrößen; begrenzt, damit die Zelle nicht überläuft
        xMul = Math.Clamp(xMul, 1, MaxMultiplier);
        yMul = Math.Clamp(yMul, 1, MaxMultiplier);
        if (s_fonts.TryGetValue(font, out var cell))
        {
            double scale = _b.Dpi / 203.0;
            return ((int)Math.Round(cell.Width * scale * Math.Max(1, xMul)), (int)Math.Round(cell.Height * scale * Math.Max(1, yMul)), "TSPL " + font);
        }
        // Skalierbare Schrift: Höhe in Punkt; die Breite in Punkt bestimmt die Zeichenbreite nur ungefähr
        int height = (int)Math.Round(Math.Max(1, yMul) * _b.Dpi / 72.0);
        return (0, height, "TSPL " + font);
    }

    /// <summary>Drehung 0/90/180/270 (im Uhrzeigersinn) als Vierteldrehungen; andere Winkel angenähert.</summary>
    private int Quarter(int degrees, string location)
    {
        if (degrees is 0 or 90 or 180 or 270) return degrees / 90;
        _b.Add(ImportOutcome.Approximated, "syntax.part", location, null, degrees.ToString(CultureInfo.InvariantCulture));
        return (int)Math.Round(degrees / 90.0) & 3;
    }

    /// <summary>BARCODE x,y,"Art",Höhe,Klartext,Drehung,schmal,breit,[Ausrichtung,]"Inhalt".</summary>
    private void Barcode(List<string> p, string location)
    {
        if (p.Count < 9 || Ints(p, 2) is not { } v)
        {
            Syntax(location);
            return;
        }
        string type = p[2].Trim().Trim('"');
        if (!s_barcodes.TryGetValue(type, out var kind))
        {
            _b.Add(ImportOutcome.Missing, "barcode.unsupported", location, null, "BARCODE " + type);
            return;
        }
        int height = PrinterDataReader.Int(p, 3) ?? 50, readable = PrinterDataReader.Int(p, 4) ?? 0;
        int narrow = PrinterDataReader.Int(p, 6) ?? 2, wide = PrinterDataReader.Int(p, 7) ?? narrow * 2;
        var (content, sample) = Content(string.Join(",", p.Skip(p.Count >= 10 ? 9 : 8)), location);
        var item = new BarcodeItem
        {
            Symbology = kind.Symbology,
            Content = content,
            CheckDigit = kind.CheckDigit,
            ModuleWidthDots = Math.Clamp(narrow, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots),
            HeightMm = _b.Mm(Math.Max(1, height)),
            HumanReadable = readable is >= 1 and <= 3 ? HumanReadablePosition.Below : HumanReadablePosition.None,
            HumanReadableAlignment = readable switch
            {
                1 => HumanReadableAlign.Left,
                3 => HumanReadableAlign.Right,
                _ => HumanReadableAlign.Center,
            },
        };
        if (narrow > 0 && wide != narrow)
        {
            double ratio = (double)wide / narrow;
            item.Ratio = Math.Clamp(ratio, BarcodeItem.MinRatio, BarcodeItem.MaxRatio);
            if (Math.Abs(ratio - item.Ratio) > 1e-9) _b.Add(ImportOutcome.Approximated, "barcode.ratio", location, null, ratio.ToString("0.##", CultureInfo.InvariantCulture));
        }
        if (kind.Approximated || narrow != item.ModuleWidthDots) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, type);
        _b.Barcode(_buffer, item, sample, v[0], v[1], Quarter(PrinterDataReader.Int(p, 5) ?? 0, location), location, kind.Symbology.ToString());
    }

    /// <summary>QRCODE x,y,Fehlerkorrektur,Zellbreite,Modus,Drehung,[Modell,][Maske,]"Inhalt".</summary>
    private void Qr(List<string> p, string location)
    {
        if (p.Count < 7 || Ints(p, 2) is not { } v)
        {
            Syntax(location);
            return;
        }
        int dataIndex = DataIndex(p, 6);
        var (content, sample) = Content(string.Join(",", p.Skip(dataIndex)), location);
        if (p[4].Trim().Equals("M", StringComparison.OrdinalIgnoreCase))
        {
            // Manuell: der Inhalt besteht aus Abschnitten mit Zeichenmodus – nur bei festem Text sicher zu lesen
            if (content == PrinterLabelBuilder.Literal(sample) && ManualQr(sample) is { } manual)
            {
                sample = manual.Text;
                content = PrinterLabelBuilder.Literal(manual.Text);
                if (manual.Approximated) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "QRCODE M");
            }
            else _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "QRCODE M");
        }
        int cell = PrinterDataReader.Int(p, 3) ?? 4;
        var item = new BarcodeItem
        {
            Symbology = Symbology.QrCode,
            Content = content,
            HumanReadable = HumanReadablePosition.None,
            ModuleWidthDots = Math.Clamp(cell, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots),
            QrErrorCorrection = p[2].Trim().ToUpperInvariant() switch
            {
                "L" => QrErrorCorrection.L,
                "Q" => QrErrorCorrection.Q,
                "H" => QrErrorCorrection.H,
                _ => QrErrorCorrection.M,
            },
        };
        if (cell != item.ModuleWidthDots) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "QRCODE");
        _b.Barcode(_buffer, item, sample, v[0], v[1], Quarter(PrinterDataReader.Int(p, 5) ?? 0, location), location, "QR");
    }

    /// <summary>
    /// Inhalt eines QR-Codes im manuellen Modus: Abschnitte <c>A…</c> (alphanumerisch), <c>N…</c> (Ziffern), <c>K…</c> (Kanji)
    /// und <c>Bnnnn…</c> (genau nnnn Bytes), getrennt durch <c>!</c>; das Ergebnis ist der Inhalt ohne Kennungen.
    /// Quelle: „TSPL Programming Guide“ ZD100/ZD230/ZD888, Zebra, P1139068-01EN Rev A, QRCODE (Manual mode example:
    /// „N123456!ATHE …“, „B0012Product name“, „!“ = Wechsel des Modus). null = nicht zu lesen; Approximated = Kanji dabei.
    /// </summary>
    internal static (string Text, bool Approximated)? ManualQr(string data)
    {
        var text = new StringBuilder();
        bool approximated = false;
        int i = 0;
        while (i < data.Length)
        {
            char mode = char.ToUpperInvariant(data[i++]);
            switch (mode)
            {
                case 'A' or 'N' or 'K':
                {
                    int end = data.IndexOf('!', i);
                    if (end < 0) end = data.Length;
                    text.Append(data, i, end - i);
                    // Kanji: die Bytes stehen im Zeichensatz der Datei, nicht in Shift-JIS gelesen
                    approximated |= mode == 'K';
                    i = end;
                    break;
                }
                case 'B':
                {
                    if (i + 4 > data.Length || !int.TryParse(data.AsSpan(i, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                        || i + 4 + count > data.Length)
                        return null;
                    text.Append(data, i + 4, count);
                    i += 4 + count;
                    break;
                }
                default:
                    return null;
            }
            if (i < data.Length)
            {
                if (data[i] != '!') return null;
                i++;
            }
        }
        return (text.ToString(), approximated);
    }

    /// <summary>DMATRIX x,y,Breite,Höhe,[xm,Zeilen,Spalten,]"Inhalt" – <c>x</c> mit Zahl = Modulgröße.</summary>
    private void Matrix(List<string> p, string location)
    {
        if (p.Count < 5 || Ints(p, 2) is not { } v)
        {
            Syntax(location);
            return;
        }
        int dataIndex = DataIndex(p, 4);
        var (content, sample) = Content(string.Join(",", p.Skip(dataIndex)), location);
        var item = new BarcodeItem { Symbology = Symbology.DataMatrix, Content = content, HumanReadable = HumanReadablePosition.None };
        bool sized = false;
        foreach (var option in p.Skip(4).Take(dataIndex - 4).Select(o => o.Trim()))
        {
            if (option.Length > 1 && option[0] is 'x' or 'X' && int.TryParse(option[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int module))
            {
                item.ModuleWidthDots = Math.Clamp(module, BarcodeItem.MinModuleDots, BarcodeItem.MaxModuleDots);
                sized = module == item.ModuleWidthDots;
            }
        }
        if (!sized) _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, "DMATRIX");
        _b.Barcode(_buffer, item, sample, v[0], v[1], 0, location, "DataMatrix");
    }

    /// <summary>PDF417, AZTEC, MAXICODE: Art und Inhalt; die Größe bleibt beim Standard (angenähert).</summary>
    private void Other2D(string command, List<string> p, string location)
    {
        if (p.Count < 3 || Ints(p, 2) is not { } v)
        {
            Syntax(location);
            return;
        }
        var (content, sample) = Content(string.Join(",", p.Skip(DataIndex(p, 2))), location);
        var symbology = command switch
        {
            "PDF417" => Symbology.Pdf417,
            "AZTEC" => Symbology.Aztec,
            _ => Symbology.MaxiCode,
        };
        var item = new BarcodeItem { Symbology = symbology, Content = content, HumanReadable = HumanReadablePosition.None };
        int quarter = command == "PDF417" ? Quarter(PrinterDataReader.Int(p, 4) ?? 0, location) : command == "AZTEC" ? Quarter(PrinterDataReader.Int(p, 2) ?? 0, location) : 0;
        _b.Add(ImportOutcome.Approximated, "barcode.approximated", location, null, command);
        _b.Barcode(_buffer, item, sample, v[0], v[1], quarter, location, symbology.ToString());
    }

    /// <summary>Stelle des Inhalts: der erste Parameter ab <paramref name="from"/> in Anführungszeichen, sonst der letzte.</summary>
    private static int DataIndex(List<string> p, int from)
    {
        int index = p.FindIndex(Math.Min(from, p.Count - 1), s => s.TrimStart().StartsWith('"'));
        return index < 0 ? p.Count - 1 : index;
    }

    /// <summary>BITMAP x,y,Breite in Bytes,Höhe,Modus,Daten (binär, ein gelöschtes Bit ist schwarz); Modus 0 überschreibt, 1 ODER, 2 XOR.</summary>
    private void Bitmap()
    {
        string location = Here("BITMAP");
        string? header = _reader.ReadUntil((byte)',', 5);
        var p = header is null ? [] : PrinterDataReader.SplitParameters(header.Length > 6 ? header[6..] : "", ',', '\0');
        if (header is null || Ints(p, 5) is not { } v || v[2] <= 0 || v[3] <= 0)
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
        // Modus 0 (überschreiben) löscht auch, was unter den weißen Punkten liegt; Plakettes Bild deckt nur mit schwarzen Punkten
        if (v[4] == 0 && _buffer.Items.Count > 0) _b.Add(ImportOutcome.Approximated, "graphic.mode", location, null, "0", "OVERWRITE");
        if (v[4] == 2) _b.Add(ImportOutcome.Approximated, "graphic.mode", location, null, "2", "XOR");
        _b.Image(_buffer, bitmap, v[0], v[1], false, location);
    }

    /// <summary>
    /// DOWNLOAD [n,]"Datei",Größe,Daten legt eine Datei im Drucker ab (übersprungen); DOWNLOAD [n,]"Datei.BAS" beginnt ein
    /// Programm. n ist der Speicherort ohne Anführungszeichen (z. B. F = Flash, E = Erweiterung). Quelle: DOWNLOAD im
    /// TSPL/TSPL2 Programming Manual bzw. im „TSPL Programming Guide“ ZD100/ZD230/ZD888, P1139068-01EN Rev A.
    /// </summary>
    private void Download()
    {
        string location = Here("DOWNLOAD");
        string line = Encoding.Latin1.GetString(_reader.PeekLine());
        var p = PrinterDataReader.SplitParameters(line.Length > 9 ? line[9..] : "", ',', '\0');
        // Ein erster Parameter ohne Anführungszeichen ist der Speicherort
        int first = p.Count > 1 && !p[0].TrimStart().StartsWith('"') ? 1 : 0;
        string name = p.Count > first ? p[first].Trim().Trim('"') : "";
        if (p.Count >= first + 3 && PrinterDataReader.Int(p, first + 1) is { } size and >= 0)
        {
            // Kopf bis zum Komma nach der Größe (Kommas im Dateinamen zählen nicht), dann genau „Größe“ Bytes
            _reader.ReadBytes(9 + p.Take(first + 2).Sum(part => part.Length + 1));
            _reader.ReadBytes(size);
            _reader.SkipRestOfLine();
            _b.Add(ImportOutcome.Missing, "file", location, null, name);
            return;
        }
        _reader.SkipRestOfLine();
        // Ein Programm: seine Befehle werden gelesen wie die übrigen; Variablen und Schleifen nicht ausgeführt
        _b.Add(ImportOutcome.Approximated, "program", location, null, name);
    }

    // ================= Zähler und Inhalte =================

    /// <summary>SET COUNTER @n Schritt: Zähler n.</summary>
    private void Counter(string rest, string location)
    {
        var words = rest.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3 || !words[1].StartsWith('@')
            || !long.TryParse(words[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long step) || step == 0)
        {
            Syntax(location);
            return;
        }
        var counter = CounterFor(words[1]);
        counter.Step = step;
        _b.Add(ImportOutcome.Taken, "counter", location, null, counter.Name);
    }

    /// <summary>@n = "Wert": Startwert des Zählers (führende Nullen bestimmen die Stellen).</summary>
    private void CounterValue(string line, string location)
    {
        int equals = line.IndexOf('=', StringComparison.Ordinal);
        string name = line[..equals].Trim();
        string value = line[(equals + 1)..].Trim().Trim('"');
        var counter = CounterFor(name);
        if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long start))
        {
            counter.Start = start;
            counter.Digits = value.Length > 1 && value[0] == '0' ? Math.Min(value.Length, CounterVariable.MaxDigits) : 0;
            _buffer.Samples[counter.Name] = value;
        }
        else
        {
            counter.StartText = value;
            counter.Mode = CounterMode.Smart;
            _buffer.Samples[counter.Name] = value;
            _b.Add(ImportOutcome.Approximated, "counter", location, null, counter.Name);
        }
    }

    private CounterVariable CounterFor(string reference)
    {
        if (_counters.TryGetValue(reference, out var existing)) return existing;
        var counter = new CounterVariable { Name = "Counter" + reference.TrimStart('@') };
        _counters[reference] = counter;
        _buffer.Variables.Add(counter);
        _buffer.Samples[counter.Name] = "1";
        return counter;
    }

    /// <summary>
    /// Inhalt eines Feldes: Texte in Anführungszeichen (<c>\["]</c> = Anführungszeichen), Zähler <c>@n</c>, verbunden mit
    /// <c>+</c>. Andere Ausdrücke (Variablen, Funktionen) bleiben als Text stehen (angenähert).
    /// </summary>
    private (string Content, string Sample) Content(string raw, string location)
    {
        var content = new StringBuilder();
        var sample = new StringBuilder();
        foreach (var part in SplitPlus(raw.Trim()))
        {
            string piece = part.Trim();
            if (piece.Length >= 2 && piece[0] == '"' && piece[^1] == '"')
            {
                string text = PrinterLabelBuilder.Decode(piece[1..^1].Replace(Quote, "\"", StringComparison.Ordinal), _encoding);
                if (text.Any(c => c > 0x7F)) _nonAscii = true;
                content.Append(PrinterLabelBuilder.Literal(text));
                sample.Append(text);
            }
            else if (piece.StartsWith('@') && piece.Length > 1 && piece[1..].All(char.IsAsciiDigit))
            {
                var counter = CounterFor(piece);
                content.Append(Template.Placeholder(counter.Name));
                sample.Append(_buffer.Samples.TryGetValue(counter.Name, out var value) ? value : "1");
            }
            else if (piece.Length > 0)
            {
                _b.Add(ImportOutcome.Approximated, "expression", location, null, PrinterLabelBuilder.Shorten(piece, 24));
                content.Append(PrinterLabelBuilder.Literal(piece));
                sample.Append(piece);
            }
        }
        return (content.ToString(), sample.ToString());
    }

    /// <summary>Teilt an „+“ außerhalb von Anführungszeichen.</summary>
    private static List<string> SplitPlus(string text)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"') quoted = !quoted;
            if (c == '+' && !quoted)
            {
                parts.Add(current.ToString());
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        parts.Add(current.ToString());
        return parts;
    }

    // ================= Hilfen =================

    private void Syntax(string location) => _b.Add(ImportOutcome.Missing, "syntax", location);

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
}
