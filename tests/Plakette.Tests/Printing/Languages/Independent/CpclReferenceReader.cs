// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Unabhängiger Prüf-Leser für CPCL (Spezifikation 0.3 §4.7, §7 C7a). Geschrieben nur nach dem öffentlichen Handbuch
/// <b>„CPCL Programming Guide for Link-OS-Enabled Printers“, Zebra, P1073699-001 Rev. A</b> – Abschnitte im Kommentar je
/// Befehl – und nach §4/§4.7 der Spezifikation; ohne Code von Plakette und ohne Blick in den Erzeuger.
/// </summary>
/// <remarks>
/// <para>Ausgewertet: Kopfzeile der Etikett-Sitzung (6.1), <c>PAGE-WIDTH</c>/<c>PW</c> (6.20), <c>LINE</c>/<c>L</c>
/// (6.17, nur gerade Linien), <c>EXPANDED-GRAPHICS</c>/<c>EG</c> (6.11), <c>CONTRAST</c> (9.4), <c>SPEED</c> (9.23),
/// <c>GAP-SENSE</c> (9.8), <c>BAR-SENSE</c> (9.3), <c>JOURNAL</c> (9.9), <c>FORM</c> (9.6), <c>PRINT</c>/<c>END</c>
/// (6.25). Alles andere ist ein Problem. Jede Zeile endet mit CR LF.</para>
/// <para>Einheit: Punkte (IN-DOTS ist Standard jeder Sitzung, 6.1). Ursprung links oben.</para>
/// <para><b>Lesarten:</b> (1) Die oberste Punktzeile einer Sitzung ist leer und für die meisten Befehle nicht erreichbar
/// (6.1); <c>EG</c> zieht von Y eins ab und erreicht so Zeile 0 (6.11). Der Leser nimmt die Koordinaten wörtlich: Zeile y
/// ist Zeile y des Etiketts, <c>LINE</c> darf Zeile 0 nicht berühren, <c>EG</c> zeichnet ab Zeile y − 1. (2) Die
/// Dicke einer Linie ist Wert + 1 Punkte („a value of 0 yields a thickness of 1 dot“, 6.17); Anfangs- und Endpunkt zählen
/// mit („you can never create an invisible line“). (3) Die Daten von <c>EG</c>: Bit 1 = schwarz, höchstwertiges Bit
/// links, Zeilen ohne Trenner hintereinander (Beispiel EXPANDED-GRAPHICS.LBL in 6.11); schwarze Punkte werden gesetzt,
/// weiße lassen die Fläche, wie sie ist.</para>
/// </remarks>
internal static class CpclReferenceReader
{
    /// <summary>Liest einen CPCL-Auftrag (eine oder mehrere Etikett-Sitzungen).</summary>
    public static LegacyReferenceJob Read(byte[] data, LegacyReaderOptions options)
    {
        var job = new LegacyReferenceJob();
        Session? session = null;
        foreach (string line in Lines(data, job))
        {
            if (session is null)
            {
                if (line.Length == 0) continue;
                if (!line.StartsWith("! ", StringComparison.Ordinal) || line.Length < 3 || !char.IsAsciiDigit(line[2]))
                {
                    job.Problems.Add("Zeile außerhalb einer Etikett-Sitzung: „" + Short(line) + "“");
                    continue;
                }
                session = new Session(job, options, line);
                continue;
            }
            if (session.Command(line)) session = null;
        }
        if (session is not null) job.Problems.Add("Sitzung ohne PRINT/END (6.25: „Every CPCL label session must be terminated with a PRINT command“)");
        if (job.Labels.Count == 0) job.Problems.Add("Keine Etikett-Sitzung mit PRINT");
        return job;
    }

    /// <summary>Die Zeilen; jede muss mit CR LF enden (Syntax jedes Befehls, z. B. 6.1).</summary>
    private static IEnumerable<string> Lines(byte[] data, LegacyReferenceJob job)
    {
        int i = 0;
        while (i < data.Length)
        {
            int cr = Array.IndexOf(data, (byte)'\r', i);
            int lf = Array.IndexOf(data, (byte)'\n', i);
            if (cr < 0 || lf != cr + 1 || (lf >= 0 && lf < cr))
            {
                job.Problems.Add("Zeile endet nicht mit CR LF: " + LegacyBits.Show(data.AsSpan(i)));
                yield break;
            }
            yield return Encoding.ASCII.GetString(data, i, cr - i);
            i = lf + 1;
        }
    }

    private static string Short(string line) => line.Length > 40 ? line[..40] + "…" : line;

    private sealed class Session
    {
        private readonly LegacyReferenceJob _job;
        private readonly int _offset, _height, _quantity;
        private LegacyCanvas? _canvas;
        private bool _drawn, _sawWidth, _feedToMark;
        private int? _contrast, _speed;
        private LegacyMedia _media = LegacyMedia.NotSent;

        /// <summary>
        /// 6.1 Label Session Details: <c>! [Offset] [Horizontal Res.] [Vertical Res.] [Height] [Quantity]</c>. Offset 0 …
        /// 65535; Auflösungen „100 or 200“ („any value except 100 is interpreted as 200“); Höhe 0 … 65535; Menge 0 … 1024
        /// („If the Quantity exceeds 1024 … the label operation is aborted“).
        /// </summary>
        public Session(LegacyReferenceJob job, LegacyReaderOptions options, string header)
        {
            _job = job;
            var parts = header[2..].Split(' ');
            var values = parts.Select(LegacyBits.Number).ToList();
            if (parts.Length != 5 || values.Any(v => v is null))
            {
                job.Problems.Add("Kopfzeile nicht lesbar (6.1): „" + header + "“");
                values = [0, 200, 200, 0, 1];
            }
            _offset = Range(values[0]!.Value, "Offset", 0, 65535);
            foreach (int res in new[] { values[1]!.Value, values[2]!.Value })
                if (res is not (100 or 200)) job.Problems.Add($"Kopfzeile: Auflösung {res} – gültig sind 100 oder 200 (6.1; jeder andere Wert gilt als 200)");
            if (values[1] == 100 || values[2] == 100) job.Problems.Add("Kopfzeile: halbe Auflösung 100 wertet der Leser nicht aus");
            _height = Range(values[3]!.Value, "Höhe", 0, 65535);
            _quantity = Range(values[4]!.Value, "Menge", 0, 1024);
            if (_quantity == 0) job.Problems.Add("Kopfzeile: Menge 0 druckt nichts");
            _ = options;
        }

        private int Range(int value, string what, int min, int max)
        {
            if (value < min || value > max) _job.Problems.Add($"Kopfzeile: {what} {value} außerhalb {min} … {max} (6.1)");
            return value;
        }

        /// <summary>Wertet eine Zeile aus; true = die Sitzung ist zu Ende.</summary>
        public bool Command(string line)
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            string name = space < 0 ? line : line[..space];
            string rest = space < 0 ? "" : line[(space + 1)..];
            switch (name)
            {
                case "PAGE-WIDTH":
                case "PW":
                    PageWidth(rest);
                    return false;
                case "LINE":
                case "L":
                    Line(rest);
                    return false;
                case "EXPANDED-GRAPHICS":
                case "EG":
                    Graphic(rest);
                    return false;
                case "CONTRAST":
                    // 9.4: 0 … 3 (2 und 3 gleich); wirkt nur, wenn TONE 0 ist
                    _contrast = Number(rest, "CONTRAST", 0, 3);
                    _job.Notes.Add("CONTRAST wirkt nur, solange TONE bzw. print.tone 0 ist (9.4)");
                    return false;
                case "SPEED":
                    // 9.23: Skala 0 … 5 ohne feste Zuordnung zu Zoll/s; wird dauerhaft gespeichert
                    _speed = Number(rest, "SPEED", 0, 5);
                    _job.Notes.Add("SPEED ist eine Stufe 0 … 5 ohne feste Zoll/s und bleibt im Drucker gespeichert (9.23)");
                    return false;
                case "GAP-SENSE":
                    _media = LegacyMedia.Gap;
                    if (rest.Length > 0) Number(rest, "GAP-SENSE", 0, 255);
                    return false;
                case "BAR-SENSE":
                    _media = LegacyMedia.BlackMark;
                    if (rest.Length > 0) Number(rest, "BAR-SENSE", 0, 255);
                    return false;
                case "JOURNAL":
                    _media = LegacyMedia.Continuous;
                    return false;
                case "FORM":
                    // 9.6: nach dem Druck „attempt to synchronize to a mark or gap“, gesucht wird bis zur Strecke aus SETFF;
                    // gilt nur für diese Sitzung, gleich wo der Befehl steht. Auf Endlosmaterial gibt es keine Marke, der
                    // Drucker schiebt also nach jedem Etikett leer vor – ob FORM gewollt ist, prüft der Test
                    _feedToMark = true;
                    if (rest.Length > 0) _job.Problems.Add("FORM mit Parameter „" + rest + "“ (9.6: ohne Parameter)");
                    return false;
                case "PRINT":
                case "END":
                    Print();
                    return true;
            }
            _job.Problems.Add("Unbekannter oder vom Leser nicht ausgewerteter Befehl: „" + Short(line) + "“");
            return false;
        }

        /// <summary>
        /// 6.20 PAGE-WIDTH: Breite in Einheiten, „rounded to the nearest multiple of 8“; vor jedem Befehl, der etwas zeichnet.
        /// </summary>
        private void PageWidth(string rest)
        {
            if (Number(rest, "PAGE-WIDTH", 0, 65535) is not { } width) return;
            if (_drawn) _job.Problems.Add("PAGE-WIDTH nach dem ersten Zeichenbefehl (6.20)");
            if (width % 8 != 0) _job.Problems.Add($"PAGE-WIDTH {width} ist kein Vielfaches von 8 – der Drucker rundet auf {(width + 4) / 8 * 8} (6.20)");
            width = (width + 4) / 8 * 8;
            _sawWidth = true;
            _canvas = new LegacyCanvas(width, _height, _job.Problems);
        }

        private LegacyCanvas? Canvas(string what)
        {
            _drawn = true;
            if (_canvas is null)
            {
                _job.Problems.Add(what + ": kein PAGE-WIDTH in dieser Sitzung (6.20: Wert der letzten Sitzung bzw. 0)");
                return null;
            }
            return _canvas;
        }

        /// <summary>
        /// 6.17 LINE: <c>LINE [X] [Y] [EndX] [EndY] [Thickness]</c>. Gerade Linien wachsen in der Dicke vom geraden Rand weg nach
        /// unten bzw. rechts; Dicke = Wert + 1 Punkte.
        /// </summary>
        private void Line(string rest)
        {
            var values = rest.Split(' ').Select(LegacyBits.Number).ToList();
            if (values.Count != 5 || values.Any(v => v is null))
            {
                _job.Problems.Add("LINE: erwartet fünf Zahlen: „" + rest + "“");
                return;
            }
            if (Canvas("LINE") is not { } canvas) return;
            int x0 = values[0]!.Value + _offset, y0 = values[1]!.Value, x1 = values[2]!.Value + _offset, y1 = values[3]!.Value, t = values[4]!.Value;
            int x, y, w, h;
            if (y0 == y1)
            {
                x = Math.Min(x0, x1);
                w = Math.Abs(x1 - x0) + 1;
                y = y0;
                h = t + 1;
            }
            else if (x0 == x1)
            {
                y = Math.Min(y0, y1);
                h = Math.Abs(y1 - y0) + 1;
                x = x0;
                w = t + 1;
            }
            else
            {
                _job.Problems.Add("LINE: schräge Linie wertet der Leser nicht aus: „" + rest + "“");
                return;
            }
            if (y == 0) _job.Problems.Add("LINE berührt Zeile 0 – die oberste Punktzeile einer Sitzung ist leer und für LINE nicht erreichbar (6.1)");
            canvas.Fill(x, Math.Max(1, y), w, h - (y == 0 ? 1 : 0), true, "LINE " + rest);
        }

        /// <summary>
        /// 6.11 EXPANDED-GRAPHICS: <c>EG [ByteWidth] [Height] [X] [Y] [Data]</c>; ByteWidth 0 … 999, Höhe in Punkten, Daten
        /// als Hex in Großbuchstaben, genau ByteWidth × Height Bytes; „The Y coordinate in this function is reduced by one“.
        /// </summary>
        private void Graphic(string rest)
        {
            var parts = rest.Split(' ');
            if (parts.Length != 5 || parts.Take(4).Any(p => LegacyBits.Number(p) is null))
            {
                _job.Problems.Add("EG: erwartet vier Zahlen und Daten: „" + Short(rest) + "“");
                return;
            }
            int widthBytes = LegacyBits.Number(parts[0])!.Value, rows = LegacyBits.Number(parts[1])!.Value;
            int x = LegacyBits.Number(parts[2])!.Value + _offset, y = LegacyBits.Number(parts[3])!.Value;
            if (widthBytes > 999) _job.Problems.Add($"EG: Breite {widthBytes} Bytes außerhalb 0 … 999");
            var bytes = LegacyBits.Hex(parts[4], upperOnly: true);
            if (bytes is null || bytes.Length != widthBytes * rows)
            {
                _job.Problems.Add($"EG: Daten sind nicht genau {widthBytes * rows} Bytes Hex in Großbuchstaben");
                return;
            }
            if (Canvas("EG") is not { } canvas) return;
            canvas.Put(LegacyBits.Image(bytes, widthBytes, rows, blackBit: true), x, y - 1, LegacyCanvas.Mode.Or, "EG " + parts[0] + " " + parts[1] + " " + parts[2] + " " + parts[3]);
        }

        private int? Number(string text, string what, int min, int max)
        {
            var value = LegacyBits.Number(text);
            if (value is null) _job.Problems.Add(what + ": keine Zahl: „" + text + "“");
            else if (value < min || value > max) _job.Problems.Add($"{what}: {value} außerhalb {min} … {max}");
            return value;
        }

        private void Print()
        {
            if (!_sawWidth) _job.Problems.Add("Sitzung ohne PAGE-WIDTH (6.20)");
            if (_canvas is null) return;
            if (_contrast is null) _job.Notes.Add("Kein CONTRAST: es gilt der Wert des Druckers (6.1)");
            _job.Labels.Add(new LegacyReferenceLabel
            {
                Dots = _canvas.Snapshot(),
                Quantity = _quantity,
                Media = _media,
                Darkness = _contrast,
                Speed = _speed,
                FeedToMark = _feedToMark,
            });
        }
    }
}
