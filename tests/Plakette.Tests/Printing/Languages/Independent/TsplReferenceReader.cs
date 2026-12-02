// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Unabhängiger Prüf-Leser für TSPL/TSPL2 (Spezifikation 0.3 §4.7, §7 C7a). Geschrieben nur nach dem öffentlichen Handbuch
/// <b>„TSPL/TSPL2 Programming Manual“, TSC Auto ID Technology, Dokument 31-0000001-00 (© 2025)</b> – Abschnitte im
/// Kommentar je Befehl – und nach §4/§4.7 der Spezifikation; ohne Code von Plakette und ohne Blick in den Erzeuger.
/// </summary>
/// <remarks>
/// <para>Ausgewertet: <c>SIZE</c>, <c>GAP</c>, <c>BLINE</c>, <c>SPEED</c>, <c>DENSITY</c>, <c>DIRECTION</c>,
/// <c>REFERENCE</c>, <c>CLS</c>, <c>BAR</c>, <c>BITMAP</c>, <c>PRINT</c>. Alles andere ist ein Problem. Jede Befehlszeile
/// endet mit CR LF („Document Conventions“: „CR, LF … denotes end of command line“). Leerzeichen zwischen den Parametern
/// überliest der Drucker („Document Conventions“: „Space – ASCII 32, characters will be ignored in the command line“);
/// so schreibt das Handbuch selbst etwa <c>REFERENCE x, y</c> (S. 18). Ein Leerzeichen <b>innerhalb</b> einer Zahl
/// (<c>BAR 1 0,…</c>) zeigt das Handbuch nirgends: der Leser liest die Zahl wie der Drucker ohne das Leerzeichen, meldet
/// es aber als Zweifelsfall in <c>Problems</c>. Nur in Maßen muss zwischen Zahl und „mm“ bzw. „dot“ ein Leerzeichen
/// stehen (Notizen zu GAP und BLINE). Die Maßeinheit „dot“ (<c>SIZE m dot,n dot</c>, <c>GAP m dot,n dot</c>,
/// <c>BLINE m dot,n dot</c>) gibt es laut Handbuch erst ab Firmware V6.27 EZ (S. 1, S. 3, S. 9): der Leser rechnet sie,
/// meldet sie aber einmal je Befehl als Zweifelsfall in <c>Problems</c>, wie m über 1 Zoll bei GAP/BLINE (erst ab
/// V6.21 EZ). <c>SIZE m</c> ohne Länge ist erst ab Firmware V8.13 bzw. A2.10 erlaubt (S. 1); die Länge kommt dann vom
/// Drucker, der Leser kann nicht zeichnen und meldet das als Zweifelsfall.</para>
/// <para>Maße: mm → Punkte mit 8 (203 dpi), 12 (300 dpi) bzw. 24 (600 dpi) Punkten je mm, „Only integer portion will be
/// used“ („Object Position Calculation“, S. XI; Notizen zu SIZE und GAP). Ursprung (0, 0) bei <c>DIRECTION 0</c> an der
/// Ecke des Etiketts, die zuerst aus dem Drucker kommt (Abbildung S. XI); <c>DIRECTION 1</c> legt ihn an die
/// gegenüberliegende Ecke (S. XII) – der Leser dreht das Bild dann um 180°, damit Zeile 0 immer die zuerst gedruckte
/// ist.</para>
/// <para><c>BITMAP</c>: Bit 0 = schwarz, höchstwertiges Bit links, Zeilen von oben – so ergibt das Beispiel zu BITMAP
/// (S. 67–69: drei Zeilen „00 00“ oben, Ergebnis ein schwarzer Pfeil) das gezeigte Bild.</para>
/// </remarks>
internal static class TsplReferenceReader
{
    /// <summary>Liest einen TSPL-Auftrag.</summary>
    public static LegacyReferenceJob Read(byte[] data, LegacyReaderOptions options)
    {
        var job = new LegacyReferenceJob();
        var state = new State(job, options);
        int i = 0;
        while (i < data.Length)
        {
            if (StartsWith(data, i, "BITMAP "))
            {
                i = Bitmap(data, i, state);
                continue;
            }
            int cr = Array.IndexOf(data, (byte)'\r', i);
            if (cr < 0 || cr + 1 >= data.Length || data[cr + 1] != (byte)'\n')
            {
                job.Problems.Add("Befehlszeile endet nicht mit CR LF: " + LegacyBits.Show(data.AsSpan(i)));
                break;
            }
            state.Command(Encoding.ASCII.GetString(data, i, cr - i));
            i = cr + 2;
        }
        state.Finish();
        return job;
    }

    private static bool StartsWith(byte[] data, int i, string text) =>
        i + text.Length <= data.Length && Encoding.ASCII.GetString(data, i, text.Length) == text;

    /// <summary>Ein Zahlenfeld ohne Leerzeichen – der Drucker überliest sie („Document Conventions“).</summary>
    private static string Digits(string text) => text.Replace(" ", "", StringComparison.Ordinal);

    /// <summary>
    /// Meldet ein Leerzeichen innerhalb einer Zahl als Zweifelsfall; Leerzeichen am Anfang und Ende eines Felds und das
    /// Leerzeichen vor „mm“ bzw. „dot“ sind Schreibweise des Handbuchs.
    /// </summary>
    private static void CheckInnerSpaces(IEnumerable<string> fields, string what, List<string> problems)
    {
        foreach (string field in fields)
        {
            string number = field.Trim();
            if (number.EndsWith(" mm", StringComparison.Ordinal)) number = number[..^3].TrimEnd();
            else if (number.EndsWith(" dot", StringComparison.Ordinal)) number = number[..^4].TrimEnd();
            if (number.Contains(' ', StringComparison.Ordinal))
                problems.Add($"{what}: Leerzeichen innerhalb der Zahl „{field.Trim()}“ – der Drucker überliest es („Document Conventions“), das Handbuch zeigt Leerzeichen nur zwischen den Parametern");
        }
    }

    /// <summary>
    /// BITMAP (S. 67): <c>BITMAP X,Y,width,height,mode,bitmap data</c> – width in Bytes, height in Punkten, mode 0 OVERWRITE,
    /// 1 OR, 2 XOR; danach genau width × height Datenbytes und CR LF.
    /// </summary>
    private static int Bitmap(byte[] data, int i, State state)
    {
        int start = i;
        i += "BITMAP ".Length;
        var numbers = new List<string>();
        var current = new StringBuilder();
        while (i < data.Length && numbers.Count < 5)
        {
            char c = (char)data[i++];
            if (c == ',')
            {
                numbers.Add(current.ToString());
                current.Clear();
            }
            else if (c is '\r' or '\n') break;
            else current.Append(c);
        }
        var values = numbers.Select(Digits).Select(LegacyBits.Number).ToList();
        if (numbers.Count < 5 || values.Any(v => v is null))
        {
            state.Job.Problems.Add("BITMAP: Kopf nicht lesbar: " + LegacyBits.Show(data.AsSpan(start)));
            return data.Length;
        }
        CheckInnerSpaces(numbers, "BITMAP", state.Job.Problems);
        int x = values[0]!.Value, y = values[1]!.Value, widthBytes = values[2]!.Value, rows = values[3]!.Value, mode = values[4]!.Value;
        long size = (long)widthBytes * rows;
        if (i + size > data.Length)
        {
            state.Job.Problems.Add($"BITMAP: {size} Datenbytes angekündigt, nur {data.Length - i} vorhanden");
            return data.Length;
        }
        var image = LegacyBits.Image(data.AsSpan(i, (int)size), widthBytes, rows, blackBit: false);
        i += (int)size;
        if (i + 1 >= data.Length || data[i] != (byte)'\r' || data[i + 1] != (byte)'\n') state.Job.Problems.Add("BITMAP: nach den Daten fehlt CR LF");
        else i += 2;
        state.Bitmap(x, y, image, mode);
        return i;
    }

    private sealed class State(LegacyReferenceJob job, LegacyReaderOptions options)
    {
        public LegacyReferenceJob Job { get; } = job;
        private int? _width, _length, _gap, _darkness, _speed;
        private decimal? _speedIps;
        private string? _gapText;
        // Länge aus SIZE und Versatz bzw. Vorschub aus GAP/BLINE in mm, ungerundet – für „n ≤ label length“ (S. 3, S. 9)
        private double? _lengthMm, _offsetMm;
        private string? _offsetName, _offsetText, _lengthText;
        private LegacyMedia _media = LegacyMedia.NotSent;
        private int _direction = -1, _refX, _refY;
        private LegacyCanvas? _canvas;

        /// <summary>Punkte je mm laut Handbuch (Notizen zu SIZE, GAP, BAR); andere Auflösungen nennt es nicht.</summary>
        private int DotsPerMm => options.Dpi switch
        {
            203 => 8,
            300 => 12,
            600 => 24,
            _ => 0,
        };

        public void Command(string line)
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            string name = space < 0 ? line : line[..space];
            string rest = space < 0 ? "" : line[(space + 1)..];
            var args = rest.Split(',');
            if (name is "SIZE" or "GAP" or "BLINE" or "SPEED" or "DENSITY" or "DIRECTION" or "REFERENCE" or "BAR" or "PRINT")
                CheckInnerSpaces(args, name, Job.Problems);
            if (name is "SIZE" or "GAP" or "BLINE") CheckDotUnit(name, args);
            switch (name)
            {
                case "SIZE":
                    // SIZE (S. 1): „SIZE m mm,n mm“ – Breite, Länge; „SIZE m“ ohne Länge erst ab Firmware V8.13 bzw. A2.10
                    if (args.Length == 1 && args[0].Trim().Length > 0)
                    {
                        Job.Problems.Add("SIZE ohne Länge: „" + line + "“ – erst ab Firmware V8.13 bzw. A2.10 erlaubt, die Länge kommt dann vom Drucker; der Leser kann so nicht zeichnen (S. 1; Zweifelsfall, Firmware offen)");
                        // Die Breite trotzdem lesen, damit eine unlesbare Breite als solche gemeldet wird (Wert ungenutzt)
                        Measure(args[0], "SIZE Breite");
                    }
                    else if (args.Length != 2) Job.Problems.Add("SIZE: erwartet Breite und Länge: „" + line + "“");
                    else
                    {
                        _width = Measure(args[0], "SIZE Breite");
                        _length = Measure(args[1], "SIZE Länge");
                        _lengthMm = Extent(args[1]);
                        _lengthText = args[1].Trim();
                    }
                    return;
                case "GAP":
                case "BLINE":
                    // GAP (S. 3) und BLINE (S. 9): m = Lücke bzw. Höhe der Marke 0 … 1 Zoll bzw. 0 … 25,4 mm; die Zeile
                    // „0 ≤ m ≤ 5 (inch), 0 ≤ m ≤ 127 (mm) / since V6.21 EZ and later firmware“ erweitert m nur auf
                    // neuerer Firmware. n = Versatz der Lücke (GAP: „n ≤ label length“) bzw. zusätzlicher Vorschub
                    // (BLINE: „0 ≤ n ≤ label length“) – geprüft beim PRINT gegen die Länge aus SIZE, weil GAP/BLINE
                    // auch vor SIZE stehen darf. „0,0“ = Endlos.
                    if (args.Length != 2) Job.Problems.Add(name + ": erwartet zwei Maße: „" + line + "“");
                    else
                    {
                        string offsetName = name == "GAP" ? "GAP Versatz" : "BLINE Vorschub";
                        int? m = Measure(args[0], name), n = Measure(args[1], offsetName);
                        _gapText = args[0].Trim();
                        _gap = m;
                        bool continuous = m == 0 && n == 0;
                        _media = continuous ? LegacyMedia.Continuous : name == "GAP" ? LegacyMedia.Gap : LegacyMedia.BlackMark;
                        if (Extent(args[0]) is { } mm)
                        {
                            if (mm > 127 + 1e-9)
                                Job.Problems.Add($"{name}: „{args[0].Trim()}“ außerhalb 0 … 5 Zoll bzw. 0 … 127 mm (auch mit Firmware V6.21 EZ und neuer)");
                            else if (mm > 25.4 + 1e-9)
                                Job.Problems.Add($"{name}: „{args[0].Trim()}“ über 1 Zoll bzw. 25,4 mm – bis 5 Zoll bzw. 127 mm erst ab Firmware V6.21 EZ (Zweifelsfall, Firmware offen)");
                        }
                        _offsetMm = Extent(args[1]);
                        _offsetName = offsetName;
                        _offsetText = args[1].Trim();
                    }
                    return;
                case "SPEED":
                    Speed(rest);
                    return;
                case "DENSITY":
                    // DENSITY (S. 16): 0 … 15
                    _darkness = Number(rest, "DENSITY", 0, 15);
                    return;
                case "DIRECTION":
                    // DIRECTION (S. 17): „DIRECTION n[,m]“ – n = 0 oder 1, m = 0 normal, 1 Spiegelbild
                    if (args.Length > 2)
                    {
                        Job.Problems.Add("DIRECTION: erwartet n[,m]: „" + line + "“");
                        return;
                    }
                    if (Number(args[0], "DIRECTION n", 0, 1) is not { } dir) return;
                    _direction = dir;
                    if (args.Length == 2 && Number(args[1], "DIRECTION m", 0, 1) == 1) Job.Problems.Add("DIRECTION: Spiegelbild wertet der Leser nicht aus");
                    return;
                case "REFERENCE":
                    // REFERENCE (S. 18): „REFERENCE x, y“ – Ursprung in Punkten; das Leerzeichen nach dem Komma überliest
                    // der Drucker (Number entfernt es)
                    if (args.Length != 2) Job.Problems.Add("REFERENCE: erwartet x,y");
                    else
                    {
                        _refX = Number(args[0], "REFERENCE x", 0, 65535) ?? 0;
                        _refY = Number(args[1], "REFERENCE y", 0, 65535) ?? 0;
                    }
                    return;
                case "CLS":
                    // CLS (S. 26): leert den Bildspeicher; SIZE muss vorher stehen
                    if (_width is { } w && _length is { } l) _canvas = new LegacyCanvas(w, l, Job.Problems);
                    else Job.Problems.Add("CLS ohne vorheriges SIZE");
                    return;
                case "BAR":
                    Bar(args, line);
                    return;
                case "PRINT":
                    Print(args, line);
                    return;
            }
            Job.Problems.Add("Unbekannter oder vom Leser nicht ausgewerteter Befehl: „" + (line.Length > 40 ? line[..40] + "…" : line) + "“");
        }

        /// <summary>
        /// Meldet die Maßeinheit „dot“ in SIZE (S. 1), GAP (S. 3) bzw. BLINE (S. 9) einmal je Befehl als Zweifelsfall: laut
        /// Handbuch „supported since V6.27 EZ and later firmware“.
        /// </summary>
        private void CheckDotUnit(string name, string[] args)
        {
            if (!args.Any(a => a.Trim().EndsWith(" dot", StringComparison.Ordinal))) return;
            string page = name switch
            {
                "SIZE" => "S. 1",
                "GAP" => "S. 3",
                _ => "S. 9",
            };
            Job.Problems.Add($"{name}: Maß in dot erst ab Firmware V6.27 EZ ({page}; Zweifelsfall, Firmware offen)");
        }

        /// <summary>
        /// SPEED (S. 13): Zoll je Sekunde laut Tabelle der Modelle – 1, 1.5, 2, 2.5, 3, 3.5 und die ganzen Zahlen 4 … 18;
        /// alles andere ist ein Problem.
        /// </summary>
        private void Speed(string text)
        {
            if (!decimal.TryParse(Digits(text), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal ips))
            {
                Job.Problems.Add("SPEED: keine Zahl: „" + text + "“");
                return;
            }
            bool whole = ips == decimal.Truncate(ips);
            bool listed = whole ? ips is >= 1 and <= 18 : ips is 1.5m or 2.5m or 3.5m;
            if (!listed) Job.Problems.Add($"SPEED: {ips.ToString(CultureInfo.InvariantCulture)} steht nicht in der Tabelle S. 13 (1, 1.5, 2, 2.5, 3, 3.5, 4 … 18)");
            _speedIps = ips;
            _speed = whole && ips <= int.MaxValue ? (int)ips : null;
        }

        /// <summary>BAR (S. 52): <c>BAR x,y,width,height</c> in Punkten, schwarz.</summary>
        private void Bar(string[] args, string line)
        {
            var values = args.Select(Digits).Select(LegacyBits.Number).ToList();
            if (args.Length != 4 || values.Any(v => v is null))
            {
                Job.Problems.Add("BAR: erwartet vier Zahlen: „" + line + "“");
                return;
            }
            if (Canvas("BAR") is { } canvas) canvas.Fill(values[0]!.Value + _refX, values[1]!.Value + _refY, values[2]!.Value, values[3]!.Value, true, line);
        }

        public void Bitmap(int x, int y, bool[,] image, int mode)
        {
            var how = mode switch
            {
                0 => LegacyCanvas.Mode.Overwrite,
                1 => LegacyCanvas.Mode.Or,
                2 => LegacyCanvas.Mode.Xor,
                _ => (LegacyCanvas.Mode?)null,
            };
            if (how is null)
            {
                Job.Problems.Add($"BITMAP: Modus {mode} außerhalb 0 … 2");
                return;
            }
            if (Canvas("BITMAP") is { } canvas) canvas.Put(image, x + _refX, y + _refY, how.Value, $"BITMAP {x},{y}");
        }

        private LegacyCanvas? Canvas(string what)
        {
            if (_canvas is null) Job.Problems.Add(what + ": Bildspeicher nicht mit CLS geleert bzw. kein SIZE");
            return _canvas;
        }

        /// <summary>PRINT (S. 31): <c>PRINT m[,n]</c> – m Sätze, n Kopien, je 1 … 999 999 999.</summary>
        private void Print(string[] args, string line)
        {
            if (args.Length is < 1 or > 2)
            {
                Job.Problems.Add("PRINT: erwartet m[,n]: „" + line + "“");
                return;
            }
            int sets = Number(args[0], "PRINT m", 1, 999_999_999) ?? 1;
            int copies = args.Length == 2 ? Number(args[1], "PRINT n", 1, 999_999_999) ?? 1 : 1;
            long quantity = (long)sets * copies;
            if (quantity > int.MaxValue)
            {
                Job.Problems.Add($"PRINT: {sets} × {copies} = {quantity} Etiketten – mehr, als der Leser zählt ({int.MaxValue})");
                quantity = int.MaxValue;
            }
            if (_offsetMm is { } offset && _lengthMm is { } length && offset > length + 1e-9)
            {
                string problem = _offsetName == "GAP Versatz"
                    ? $"GAP Versatz: „{_offsetText}“ größer als die Etikettenlänge „{_lengthText}“ (S. 3: n ≤ label length)"
                    : $"BLINE Vorschub: „{_offsetText}“ größer als die Etikettenlänge „{_lengthText}“ (S. 9: 0 ≤ n ≤ label length)";
                if (!Job.Problems.Contains(problem)) Job.Problems.Add(problem);
            }
            if (Canvas("PRINT") is not { } canvas) return;
            var dots = canvas.Snapshot();
            if (_direction == 1) dots = LegacyBits.Rotate180(dots);
            Job.Labels.Add(new LegacyReferenceLabel
            {
                Dots = dots,
                Quantity = (int)quantity,
                Media = _media,
                GapDots = _gap,
                GapText = _gapText,
                Darkness = _darkness,
                Speed = _speed,
                SpeedIps = _speedIps,
            });
        }

        public void Finish()
        {
            if (Job.Labels.Count == 0) Job.Problems.Add("Kein PRINT: es wird nichts gedruckt");
            if (_direction < 0) Job.Notes.Add("Kein DIRECTION: es gilt die im Drucker gespeicherte Richtung (S. 17)");
            if (_media == LegacyMedia.NotSent) Job.Notes.Add("Weder GAP noch BLINE: es gilt die Einstellung des Druckers");
            if (_darkness is null) Job.Notes.Add("Kein DENSITY: es gilt die Schwärzung des Druckers (Standard 8)");
            if (_speedIps is null) Job.Notes.Add("Kein SPEED: es gilt die Geschwindigkeit des Druckers");
        }

        /// <summary>Ein Maß „m mm“, „m dot“ oder „m“ (Zoll) in Punkten, nur der ganzzahlige Teil.</summary>
        private int? Measure(string text, string what)
        {
            text = text.Trim();
            if (DotsPerMm == 0)
            {
                Job.Problems.Add($"{what}: Auflösung {options.Dpi} dpi nennt das Handbuch nicht");
                return null;
            }
            if (text.EndsWith(" dot", StringComparison.Ordinal))
            {
                int? count = LegacyBits.Number(Digits(text[..^4]));
                if (count is null) Job.Problems.Add($"{what}: Maß nicht lesbar: „{text}“");
                return count;
            }
            double? value = text.EndsWith(" mm", StringComparison.Ordinal) ? Millimetres(text) : Decimal(text) * 25.4;
            if (value is null)
            {
                Job.Problems.Add($"{what}: Maß nicht lesbar: „{text}“");
                return null;
            }
            double dots = value.Value * DotsPerMm;
            return (int)Math.Floor(dots + 1e-9);
        }

        private static double? Millimetres(string text)
        {
            text = text.Trim();
            return text.EndsWith(" mm", StringComparison.Ordinal) ? Decimal(text[..^3]) : null;
        }

        /// <summary>Ein Maß „m mm“, „m dot“ oder „m“ (Zoll) in mm, ungerundet – für die Bereiche von GAP und BLINE.</summary>
        private double? Extent(string text)
        {
            text = text.Trim();
            if (text.EndsWith(" dot", StringComparison.Ordinal))
                return DotsPerMm == 0 || LegacyBits.Number(Digits(text[..^4])) is not { } dots ? null : (double)dots / DotsPerMm;
            return text.EndsWith(" mm", StringComparison.Ordinal) ? Millimetres(text) : Decimal(text) * 25.4;
        }

        private static double? Decimal(string text) =>
            double.TryParse(Digits(text), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v) ? v : null;

        /// <summary>Eine ganze Zahl im Bereich; Leerzeichen überliest der Drucker („Document Conventions“).</summary>
        private int? Number(string text, string what, int min, int max)
        {
            var value = LegacyBits.Number(Digits(text));
            if (value is null) Job.Problems.Add(what + ": keine Zahl: „" + text + "“");
            else if (value < min || value > max) Job.Problems.Add($"{what}: {value} außerhalb {min} … {max}");
            return value;
        }
    }
}
