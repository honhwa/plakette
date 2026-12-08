// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;
using Plakette.Core.Rendering;

namespace Plakette.Core.Import.Zpl;

// Felder: Ursprung, Schrift, Daten, Variablen und Text
internal sealed partial class ZplInterpreter
{
    /// <summary>Befehle eines Feldes; true = behandelt.</summary>
    private bool FieldCommand(ZplCommand command)
    {
        string name = command.Name;
        var p = command.Split();
        switch (name)
        {
            case "FO" or "FT":
            {
                // Ein neuer Ursprung beendet ein Feld mit Inhalt, dem das ^FS fehlt
                if (_field is { } open && (open.Data is not null || open.Graphic is not null || open.Barcode is not null)) EndField(command.Line);
                var field = OpenField(command);
                field.X = Coordinate(p, 0) ?? 0;
                field.Y = Coordinate(p, 1) ?? 0;
                field.Typeset = name == "FT";
                field.Justify = (int)(ZplGraphics.Number(p.Length > 2 ? p[2] : null) ?? 0);
                return true;
            }
            case "A":
            {
                var field = OpenField(command);
                string text = command.Parameters;
                if (text.Length == 0) return true;
                if (text[0] == '@')
                {
                    // ^A@o,h,w,d:o.x – geladene Schrift
                    var q = text[1..].Split(command.Delimiter);
                    field.FontOrientation = Orientation(q, 0);
                    field.FontHeight = Coordinate(q, 1);
                    field.FontWidth = Coordinate(q, 2);
                    field.FontFile = q.Length > 3 ? StoredName(q[3], ".TTF") : null;
                    field.Font = '@';
                    return true;
                }
                field.Font = char.ToUpperInvariant(text[0]);
                var rest = text[1..].Split(command.Delimiter);
                field.FontOrientation = Orientation(rest, 0);
                field.FontHeight = Coordinate(rest, 1);
                field.FontWidth = Coordinate(rest, 2);
                return true;
            }
            case "FB":
                OpenField(command).FieldBlock = p;
                return true;
            case "TB":
                OpenField(command).TextBlock = p;
                return true;
            case "FD" or "FV":
            {
                var field = OpenField(command);
                string data = command.Parameters;
                if (data.Length > MaxFieldData)
                {
                    Add(ImportOutcome.Missing, "field.truncated", Location(command.Line, command.Display), null, Number(MaxFieldData));
                    data = data[..MaxFieldData];
                }
                field.Data = data;
                return true;
            }
            case "FH":
                OpenField(command).HexIndicator = command.Parameters.Length > 0 && !char.IsWhiteSpace(command.Parameters[0]) ? command.Parameters[0] : '_';
                return true;
            case "FR":
                OpenField(command).Reverse = true;
                return true;
            case "FN":
            {
                var field = OpenField(command);
                string text = command.Parameters;
                int quote = text.IndexOf('"', StringComparison.Ordinal);
                string number = quote >= 0 ? text[..quote] : text;
                field.FieldNumber = (int)Math.Clamp(ZplGraphics.Number(number) ?? 0, 0, 9999);
                if (quote >= 0)
                {
                    int close = text.IndexOf('"', quote + 1);
                    field.FieldPrompt = ZplText.Plain(close > quote ? text[(quote + 1)..close] : text[(quote + 1)..], _printer.Encoding);
                }
                return true;
            }
            case "SN":
                OpenField(command).Serial = p;
                return true;
            case "SF":
                OpenField(command).SerialMask = p;
                return true;
            case "FP":
                OpenField(command).FieldParameter = p;
                return true;
            case "FS":
                if (_field is not null) EndField(command.Line);
                return true;
            case "GB" or "GC" or "GE" or "GD" or "GF" or "GS" or "XG" or "IM":
                OpenField(command).Graphic = command;
                return true;
            case "RF":
                OpenField(command).Rfid = command;
                return true;
            case "RS" or "RW" or "RB" or "RZ" or "RR" or "RL":
                RfidSetting(command);
                return true;
        }
        if (name.Length == 2 && name[0] == 'B' && name != "BY")
        {
            OpenField(command).Barcode = command;
            return true;
        }
        return false;
    }

    private Field OpenField(ZplCommand command) => _field ??= new Field(command.Line) { FirstCommand = command.Display };

    /// <summary>Ende eines Feldes: daraus wird ein Objekt (oder ein Wert eines Abrufs).</summary>
    private void EndField(int line)
    {
        var field = _field!;
        _field = null;
        var f = _format!;
        f.SetupHomeX ??= _printer.HomeX;
        f.SetupHomeY ??= _printer.HomeY;
        if (field.Rfid is not null)
        {
            RfidField(field);
            return;
        }
        if (field.Graphic is not null)
        {
            GraphicField(field);
            return;
        }
        if (field.Barcode is not null)
        {
            BarcodeField(field);
            return;
        }
        // Abruf (^XF): ^FN mit Daten ohne Ursprung ist ein Wert für das gespeicherte Format
        if (field.FieldNumber is { } number && field.X is null && f.RecallName is not null)
        {
            f.RecallValues[number] = Decode(field);
            return;
        }
        if (field.Data is not null || field.FieldNumber is not null || field.Serial is not null) TextField(field);
    }

    // ================= Inhalt =================

    /// <summary>Daten des Feldes als Text (^FH und ^CI aufgelöst).</summary>
    private string Decode(Field field) => ZplText.Decode(field.Data ?? "", field.HexIndicator, _printer.Encoding);

    /// <summary>
    /// Inhalt für das Modell: fester Text maskiert (<c>{</c> <c>}</c> <c>&lt;</c>), <c>^FN</c> als Variable <c>{FNn}</c>,
    /// <c>^SN</c>/<c>^SF</c> als Zähler. <paramref name="sample"/> ist der Wert für die Vorschau beim Messen.
    /// </summary>
    private string Content(Field field, string decoded, out string sample)
    {
        var f = _format!;
        sample = decoded;
        if (field.FieldNumber is { } number)
        {
            var variable = FieldVariable(f, number, field.FieldPrompt, decoded, field.Line);
            sample = variable.DefaultValue;
            return Template.Placeholder(variable.Name);
        }
        if (field.Serial is { } serial) return SerialCounter(f, field, serial, out sample);
        if (field.SerialMask is { } mask && SerialMaskCounter(f, field, decoded, mask, out sample) is { } masked) return masked;
        if (field.Clock) Add(ImportOutcome.Missing, "clock", Location(field.Line, "^FC"));
        return Literal(decoded);
    }

    /// <summary>Fester Text für einen Inhalt mit Platzhaltern: <c>{</c>, <c>}</c> doppelt, <c>&lt;</c> als <c>&lt;&lt;</c> (Sonderzeichen-Syntax).</summary>
    internal static string Literal(string text) => Template.Escape(text).Replace("<", "<<", StringComparison.Ordinal);

    private PromptVariable FieldVariable(FormatBlock f, int number, string? prompt, string value, int line)
    {
        if (f.FieldVariables.TryGetValue(number, out var existing))
        {
            if (existing.DefaultValue.Length == 0 && value.Length > 0) existing.DefaultValue = value;
            f.Samples[existing.Name] = existing.DefaultValue;
            return existing;
        }
        // 1.5: Name aus dem Kopf einer Vorlage von Plakette; dieselbe Variable in mehreren Feldern bleibt eine Variable
        string name = f.FieldNames.TryGetValue(number, out var mapped) ? mapped : VariableName(number);
        var known = f.Label.Variables.FirstOrDefault(v => v is not null && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (known is PromptVariable shared && f.FieldVariables.ContainsValue(shared))
        {
            if (shared.DefaultValue.Length == 0 && value.Length > 0) shared.DefaultValue = value;
            f.FieldVariables[number] = shared;
            f.Samples[shared.Name] = shared.DefaultValue;
            Add(ImportOutcome.Taken, "variable", LabelLocation(f, line, "^FN"), null, Number(number), shared.Name);
            return shared;
        }
        if (known is not null) name = VariableName(number);
        var variable = new PromptVariable { Name = name, Prompt = prompt ?? "", DefaultValue = value };
        f.Label.Variables.Add(variable);
        f.FieldVariables[number] = variable;
        f.Samples[variable.Name] = value;
        Add(ImportOutcome.Taken, "variable", LabelLocation(f, line, "^FN"), null, Number(number), variable.Name);
        return variable;
    }

    /// <summary><c>^SNv,n,z</c>: Zähler mit Startwert (Ziffern am Ende, Text davor als Präfix), Schritt und führenden Nullen.</summary>
    private string SerialCounter(FormatBlock f, Field field, string[] p, out string sample)
    {
        string start = p.Length > 0 && p[0].Trim().Length > 0 ? ZplText.Plain(p[0].Trim(), _printer.Encoding) : "1";
        int digitsStart = start.Length;
        while (digitsStart > 0 && char.IsAsciiDigit(start[digitsStart - 1])) digitsStart--;
        string prefix = start[..digitsStart], digits = start[digitsStart..];
        long step = 1;
        if (p.Length > 1 && long.TryParse(p[1].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long s)) step = s;
        bool zeros = Upper(p, 2) == 'Y';
        var counter = new CounterVariable
        {
            Name = "SN" + (++f.Serials).ToString(CultureInfo.InvariantCulture),
            Start = digits.Length > 0 && long.TryParse(digits.Length > 18 ? digits[^18..] : digits, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : 1,
            Step = step == 0 ? 1 : step,
            Digits = zeros ? digits.Length : 0,
            Prefix = prefix.Length > 0 ? prefix : null,
        };
        f.Label.Variables.Add(counter);
        sample = start;
        f.Samples[counter.Name] = sample;
        Add(ImportOutcome.Taken, "serial", Location(field.Line, "^SN"), null, counter.Name);
        return Template.Placeholder(counter.Name);
    }

    /// <summary>
    /// <c>^SFa,b</c>: Maske über den Felddaten; mit festem Text (<c>%</c>) vorn und Dezimalstellen (<c>D</c>/<c>d</c>)
    /// am Ende ein Zähler, sonst bleibt der Text (angenähert).
    /// </summary>
    private string? SerialMaskCounter(FormatBlock f, Field field, string decoded, string[] p, out string sample)
    {
        sample = decoded;
        string mask = p.Length > 0 ? p[0].Trim() : "";
        int firstDigit = mask.IndexOfAny(['D', 'd']);
        int lastDigit = mask.LastIndexOfAny(['D', 'd']);
        // Feste Zeichen („%“) vor und nach den Dezimalstellen; die Maske steht rechtsbündig über den Daten
        bool simple = mask.Length > 0 && mask.Length <= decoded.Length && firstDigit >= 0
            && mask[..firstDigit].All(c => c == '%') && mask[firstDigit..(lastDigit + 1)].All(c => c is 'D' or 'd')
            && mask[(lastDigit + 1)..].All(c => c == '%');
        int offset = decoded.Length - mask.Length;
        int trailing = simple ? mask.Length - lastDigit - 1 : 0;
        string numeric = simple ? decoded[(offset + firstDigit)..(decoded.Length - trailing)] : "";
        // Die Schrittweite steht ebenfalls rechtsbündig unter der Maske: nur die Stellen unter „D“ zählen
        string increment = p.Length > 1 ? p[1].Trim() : "1";
        if (simple && trailing > 0)
        {
            string under = increment.Length > trailing ? increment[..^trailing] : "";
            simple = increment[^Math.Min(trailing, increment.Length)..].All(c => c is '0' or '%');
            increment = under.Length > 0 ? under : "0";
        }
        if (!simple || !numeric.All(char.IsAsciiDigit) || numeric.Length is 0 or > 18)
        {
            Add(ImportOutcome.Approximated, "serial.mask", Location(field.Line, "^SF"), null, mask);
            return null;
        }
        long step = 1;
        if (long.TryParse(increment.TrimStart('0').PadLeft(1, '0'), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long s) && s != 0) step = s;
        else if (trailing > 0)
        {
            // Schrittweite nur unter festen Zeichen: der Drucker zählt nicht
            Add(ImportOutcome.Approximated, "serial.mask", Location(field.Line, "^SF"), null, mask);
            return null;
        }
        var counter = new CounterVariable
        {
            Name = "SN" + (++f.Serials).ToString(CultureInfo.InvariantCulture),
            Start = long.Parse(numeric, NumberStyles.None, CultureInfo.InvariantCulture),
            Step = step,
            Digits = numeric.Length,
            Prefix = offset + firstDigit > 0 ? decoded[..(offset + firstDigit)] : null,
            Suffix = trailing > 0 ? decoded[^trailing..] : null,
        };
        f.Label.Variables.Add(counter);
        f.Samples[counter.Name] = decoded;
        Add(ImportOutcome.Taken, "serial", Location(field.Line, "^SF"), null, counter.Name);
        return Template.Placeholder(counter.Name);
    }

    /// <summary>Inhalt mit den Beispielwerten der Variablen (zum Messen).</summary>
    private ResolvedLabel Samples() => new(new Dictionary<string, string>(_format!.Samples, StringComparer.OrdinalIgnoreCase));

    // ================= Text =================

    private void TextField(Field field)
    {
        var f = _format!;
        string decoded = Decode(field);
        char o = field.FontOrientation ?? _printer.FieldOrientation;
        string location = Location(field.Line, field.FirstCommand ?? "^FD");
        var (printerFont, height, width) = ResolveFont(field, location);

        TextItemBase item;
        if (field.TextBlock is { } tb)
        {
            // ^TBo,w,h: Textblock mit festem Rahmen, abgeschnitten
            var box = new TextBoxItem
            {
                WidthMm = Mm(Math.Max(1, Coordinate(tb, 1) ?? Dots(40))),
                HeightMm = Mm(Math.Max(1, Coordinate(tb, 2) ?? Dots(20))),
                IgnoreOverflow = true,
            };
            if (Orientation(tb, 0) is { } tbo) o = tbo;
            item = box;
        }
        else item = new TextItem();
        item.Font = TextFont.Printer;
        item.PrinterFont = printerFont;
        item.FontHeightMm = FontMm(height, location);
        bool bitmap = printerFont is { Length: 1 } letter && letter[0] is >= 'A' and <= 'H';
        if (bitmap) item.FontWidthMm = width is { } bw ? FontMm(bw, location) : null;
        else item.FontWidthMm = width is { } sw && sw != height ? FontMm(sw, location) : null;
        item.Angle = Angle(o);
        item.Inverted = field.Reverse || _printer.Reverse;

        bool block = false;
        if (field.FieldBlock is { } fb && item is TextItem text)
        {
            block = true;
            text.BoxWidthMm = Mm(Math.Max(1, Coordinate(fb, 0) ?? 0));
            text.MaxLines = (int)Math.Clamp(ZplGraphics.Number(fb.Length > 1 ? fb[1] : null) ?? 1, 1, TextItem.MaxLinesLimit);
            if ((ZplGraphics.Number(fb.Length > 1 ? fb[1] : null) ?? 1) > TextItem.MaxLinesLimit)
                Add(ImportOutcome.Approximated, "text.lines", location, null, Number(TextItem.MaxLinesLimit));
            text.LineSpacingMm = Signed(fb, 2) is { } spacing ? Mm(spacing) : 0;
            text.Alignment = Upper(fb, 3) switch
            {
                'C' => TextAlign.Center,
                'R' => TextAlign.Right,
                'J' => TextAlign.Justify,
                _ => TextAlign.Left,
            };
            if (Signed(fb, 4) is { } indent and not 0) Add(ImportOutcome.Approximated, "text.indent", location, null, Number(indent));
            // Mit „\“ als Kennzeichen von ^FH steht vor jeder Folge von ^FB (\&, \\) ein Kennzeichen ohne Hex-Ziffern: was
            // der Drucker daraus macht, lässt die Referenz offen (ein Emulator verbraucht den Backslash, ZPL-003)
            if (field.HexIndicator == '\\' && (field.Data ?? "").Contains('\\', StringComparison.Ordinal) && HasNonHexEscape(field.Data!))
                Add(ImportOutcome.Approximated, "text.hexBlock", location);
            decoded = BlockText(decoded);
        }
        if (field.FieldParameter is { } fp)
        {
            int gap = Coordinate(fp, 1) ?? 0;
            switch (Upper(fp, 0))
            {
                case 'V':
                    item.Stacked = true;
                    break;
                case 'R':
                    item.RightToLeft = true;
                    Add(ImportOutcome.Approximated, "text.reverse", location);
                    break;
            }
            if (gap > 0) item.CharacterSpacingMm = Mm(gap);
        }
        item.Content = Content(field, decoded, out string sample);
        if (block && field.FieldNumber is null && field.Serial is null) sample = decoded;

        // Lage: Ursprung wie der Drucker, umgerechnet auf die obere linke Ecke des Modells
        var (x, y) = Origin(field);
        using (var drawing = LabelLayout.Prepare(item, LabelRenderer.ResolveContent(item, Samples(), out _), _dpi))
        {
            var bounds = LabelLayout.BoundsOf(item, drawing, _dpi);
            int w = bounds.Width, h = bounds.Height;
            if (drawing is TextDrawing textDrawing)
            {
                var tblock = textDrawing.Block;
                // Wie ZplWriter: der Drucker legt den ganzen gedrehten Feldblock an ^FO (ZPL-006); nur ein Rahmen, der höher
                // ist als die Zeilen des Blocks, verschiebt den Ursprung
                if (tblock.Spec.Wraps && !field.Typeset)
                {
                    int lines = Math.Clamp(tblock.BlockLines, 1, 9999);
                    int shift = Math.Max(0, tblock.Height - ((lines - 1) * tblock.Pitch + tblock.LineHeight));
                    if (o == 'R') x -= shift;
                    else if (o == 'I') y -= shift;
                }
                if (field.Typeset)
                {
                    (x, y) = FromBaseline(x, y, o, tblock.Width, tblock.LineHeight, Baseline(tblock.Spec));
                    Add(ImportOutcome.Approximated, "text.typeset", location);
                }
            }
            if (field.Justify == 1) x -= w;
            item.X = Mm(x);
            item.Y = Mm(y);
            Extend(f, x + w, y + h);
        }
        AddItem(item, location, "text", Shorten(sample, 40));
    }

    /// <summary>Ursprung des Feldes in Punkten, bezogen auf den Ursprung (<c>^LH</c>) der Einrichtung.</summary>
    private (int X, int Y) Origin(Field field)
    {
        var f = _format!;
        int x = (field.X ?? 0) + _printer.HomeX - (f.SetupHomeX ?? _printer.HomeX);
        int y = (field.Y ?? 0) + _printer.HomeY - (f.SetupHomeY ?? _printer.HomeY);
        return (x, y);
    }

    /// <summary>
    /// <c>^FT</c>: Ursprung auf der Grundlinie am Anfang des Textes (gedreht mit dem Feld) → obere linke Ecke des
    /// umschließenden Rechtecks. <paramref name="ascent"/> = Grundlinie unter der Oberkante, <paramref name="height"/> =
    /// Zeilenhöhe, <paramref name="width"/> = Breite, alles ungedreht.
    /// </summary>
    private static (int X, int Y) FromBaseline(int x, int y, char o, int width, int height, int ascent)
    {
        int descent = height - ascent;
        return o switch
        {
            'R' => (x - descent, y),
            'I' => (x - width, y - descent),
            'B' => (x - ascent, y - width),
            _ => (x, y - ascent),
        };
    }

    /// <summary>Grundlinie unter der Oberkante der ersten Zeile in Punkten.</summary>
    private static int Baseline(TextSpec spec)
    {
        if (spec.Matrix is { } matrix) return (int)Math.Round(matrix.Baseline * (double)spec.Height / matrix.Height, MidpointRounding.AwayFromZero);
        var perEm = EmbeddedFonts.LatinExtentPerEm(EmbeddedFonts.InterBold, false);
        double total = perEm.Bottom - perEm.Top;
        return total > 0 ? (int)Math.Round(spec.Height * -perEm.Top / total, MidpointRounding.AwayFromZero) : spec.Height;
    }

    /// <summary>Ob in rohen Felddaten ein Backslash steht, dem keine zwei Hex-Ziffern folgen (unter <c>^FH\</c> undefiniert).</summary>
    private static bool HasNonHexEscape(string raw)
    {
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\\') continue;
            if (i + 2 < raw.Length && Uri.IsHexDigit(raw[i + 1]) && Uri.IsHexDigit(raw[i + 2]))
            {
                i += 2;
                continue;
            }
            return true;
        }
        return false;
    }

    /// <summary>Steuerfolgen von <c>^FB</c>: <c>\&amp;</c> = neue Zeile, <c>\\</c> = Backslash, <c>\(</c> = weiches Trennzeichen (entfällt).</summary>
    private static string BlockText(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal)) return text;
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                char next = text[i + 1];
                if (next == '&')
                {
                    sb.Append('\n');
                    i++;
                    continue;
                }
                if (next == '\\')
                {
                    sb.Append('\\');
                    i++;
                    continue;
                }
                if (next == '(')
                {
                    i++;
                    if (i + 1 < text.Length && text[i + 1] == '*') i++;
                    continue;
                }
            }
            sb.Append(text[i]);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Schrift eines Textfeldes: <c>0</c> und <c>A</c>–<c>H</c> genau, eine mit <c>^CW</c> zugeordnete bzw. mit
    /// <c>^A@</c> genannte geladene Schrift als Verweis, alle anderen Buchstaben und Ziffern angenähert als <c>0</c> (IC-624).
    /// </summary>
    private (string? PrinterFont, int Height, int? Width) ResolveFont(Field field, string location)
    {
        char font = field.Font ?? _printer.DefaultFont;
        int height = field.FontHeight is { } h and > 0 ? h : _printer.DefaultFontHeight;
        int? width = field.FontWidth is { } w and > 0 ? w : field.Font is null ? _printer.DefaultFontWidth : null;
        string? name = null;
        if (font == '@' || _printer.FontAliases.ContainsKey(font))
        {
            string file = font == '@' ? field.FontFile ?? "" : _printer.FontAliases[font];
            if (PrinterFonts.IsLoadedName(file))
            {
                name = PrinterFonts.Normalize(file);
                Add(ImportOutcome.Approximated, "text.loadedFont", location, null, name);
            }
            else
            {
                Add(ImportOutcome.Approximated, "text.font", location, null, file);
            }
        }
        else if (font is >= 'A' and <= 'H') name = font.ToString();
        else if (font != '0') Add(ImportOutcome.Approximated, "text.font", location, null, font.ToString());
        if (name is null && width is null && field.FontHeight is not null) width = height;
        return (name, height, width);
    }

    /// <summary>Schriftgröße in mm; außerhalb von 1 … 100 mm begrenzt (angenähert).</summary>
    private double FontMm(int dots, string location)
    {
        double mm = Mm(dots);
        if (mm >= TextItemBase.MinFontMm && mm <= TextItemBase.MaxFontMm) return mm;
        double clamped = Math.Clamp(mm, TextItemBase.MinFontMm, TextItemBase.MaxFontMm);
        Add(ImportOutcome.Approximated, "text.fontSize", location, null, Number(dots), Mm2(clamped));
        return clamped;
    }

    // ================= Objekte =================

    /// <summary>Hängt ein Objekt an (mit Grenzen) und trägt es in den Bericht ein.</summary>
    private void AddItem(LabelItem item, string location, string code, params string[] arguments)
    {
        var f = _format!;
        if (f.Items.Count >= MaxItemsPerLabel || _itemsTotal >= MaxItemsTotal)
        {
            Once(ImportOutcome.Missing, "limit.items", location, Number(f.Items.Count >= MaxItemsPerLabel ? MaxItemsPerLabel : MaxItemsTotal));
            return;
        }
        f.Items.Add(item);
        _itemsTotal++;
        Add(ImportOutcome.Taken, code, location, item.Id, arguments);
    }

    /// <summary>Merkt die rechte untere Ecke (für die geschätzte Etikettgröße ohne <c>^PW</c>/<c>^LL</c>).</summary>
    private static void Extend(FormatBlock f, int right, int bottom)
    {
        f.MaxRight = Math.Max(f.MaxRight, right);
        f.MaxBottom = Math.Max(f.MaxBottom, bottom);
    }
}
