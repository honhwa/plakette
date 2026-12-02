// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Unabhängiger Prüf-Leser für EPL2 (Spezifikation 0.3 §4.7, §7 C7a). Geschrieben nur nach dem öffentlichen Handbuch
/// <b>„EPL Programming Guide“, Zebra, 14245L-003 Rev. A (12/16/13)</b> – Abschnitte im Kommentar je Befehl – und nach
/// §4/§4.7 der Spezifikation; ohne Code von Plakette und ohne Blick in den Erzeuger.
/// </summary>
/// <remarks>
/// <para>Ausgewertet: Leerzeile vor <c>N</c>, <c>N</c>, <c>q</c>, <c>Q</c>, <c>D</c>, <c>S</c>, <c>Z</c>, <c>LO</c>,
/// <c>LW</c>, <c>LE</c>, <c>GW</c>, <c>P</c>. Alles andere ist ein Problem.</para>
/// <para><b>Gewählte Lesart (Handbuch schweigt):</b> In den Daten von <c>GW</c> druckt ein Bit <c>0</c> schwarz, ein Bit
/// <c>1</c> weiß; höchstwertiges Bit links, Zeilen von oben (GW, S. 110 nennt nur Breite in Bytes × Zeilen). Das steht in
/// der Abnahmeliste C7a und gehört in den Hardware-Prüfplan.</para>
/// <para>Ursprung und Lage: Punkt (0, 0) links oben, x nach rechts, y nach unten („Placing Elements in the Print Image“,
/// S. 27). <c>ZT</c> (Standard) druckt den oberen Rand des Bildspeichers zuerst, <c>ZB</c> von unten (Z, S. 170) – der Leser
/// dreht das Bild bei <c>ZB</c> um 180°, damit Zeile 0 immer die zuerst gedruckte ist.</para>
/// </remarks>
internal static class Epl2ReferenceReader
{
    /// <summary>Liest einen EPL2-Auftrag.</summary>
    public static LegacyReferenceJob Read(byte[] data, LegacyReaderOptions options)
    {
        var job = new LegacyReferenceJob();
        var state = new State(job, options);
        int i = 0;
        bool sawBlankLine = false, sawN = false;
        while (i < data.Length)
        {
            // „Each command line must be terminated with a Line Feed (LF) … The Carriage Return (CR) character is ignored“
            // (Command Editor, S. 23)
            if (data[i] == (byte)'\n')
            {
                if (!sawN) sawBlankLine = true;
                i++;
                continue;
            }
            if (data[i] == (byte)'\r')
            {
                i++;
                continue;
            }
            if (StartsWith(data, i, "GW"))
            {
                i = ReadGraphic(data, i, state);
                continue;
            }
            int end = Array.IndexOf(data, (byte)'\n', i);
            if (end < 0)
            {
                job.Problems.Add("Befehlszeile ohne abschließendes LF: " + LegacyBits.Show(data.AsSpan(i)));
                end = data.Length;
            }
            string line = Encoding.ASCII.GetString(data, i, end - i).Replace("\r", "", StringComparison.Ordinal);
            if (line.StartsWith('N') && line.Length == 1)
            {
                // N, S. 122: „Always send a Line Feed (LF) prior to the N command“
                if (!sawBlankLine && !sawN) job.Problems.Add("Kein LF vor dem ersten N (N, S. 122)");
                sawN = true;
            }
            state.Command(line);
            i = end + 1;
        }
        state.Finish();
        return job;
    }

    private static bool StartsWith(byte[] data, int i, string text) =>
        i + text.Length <= data.Length && Encoding.ASCII.GetString(data, i, text.Length) == text;

    /// <summary>
    /// GW, S. 110: <c>GWp1,p2,p3,p4,DATA</c> – p1/p2 Lage in Punkten, p3 Breite in Bytes (8 Punkte je Byte), p4 Länge in
    /// Punkten; DATA sind p3 × p4 Rohbytes ohne Dateiformat. Danach endet die Befehlszeile mit LF.
    /// </summary>
    private static int ReadGraphic(byte[] data, int i, State state)
    {
        int start = i;
        i += 2;
        var numbers = new List<string>();
        var current = new StringBuilder();
        while (i < data.Length && numbers.Count < 4)
        {
            char c = (char)data[i++];
            if (c == ',')
            {
                numbers.Add(current.ToString());
                current.Clear();
            }
            else if (c is '\n') break;
            else current.Append(c);
        }
        var values = numbers.Select(LegacyBits.Number).ToList();
        if (numbers.Count < 4 || values.Any(v => v is null))
        {
            state.Job.Problems.Add("GW: Kopf nicht lesbar: " + LegacyBits.Show(data.AsSpan(start)));
            int lf = Array.IndexOf(data, (byte)'\n', i);
            return lf < 0 ? data.Length : lf + 1;
        }
        int x = values[0]!.Value, y = values[1]!.Value, widthBytes = values[2]!.Value, rows = values[3]!.Value;
        long size = (long)widthBytes * rows;
        if (i + size > data.Length)
        {
            state.Job.Problems.Add($"GW: {size} Datenbytes angekündigt, nur {data.Length - i} vorhanden");
            return data.Length;
        }
        var image = LegacyBits.Image(data.AsSpan(i, (int)size), widthBytes, rows, blackBit: false);
        i += (int)size;
        if (i < data.Length && data[i] == (byte)'\r') i++;
        if (i >= data.Length || data[i] != (byte)'\n') state.Job.Problems.Add("GW: nach den Daten fehlt das LF der Befehlszeile (S. 23)");
        else i++;
        state.Graphic(x, y, image);
        return i;
    }

    private sealed class State(LegacyReferenceJob job, LegacyReaderOptions options)
    {
        public LegacyReferenceJob Job { get; } = job;
        private int? _width, _length;
        private LegacyMedia _media = LegacyMedia.NotSent;
        private int? _gap, _darkness, _speed;
        private bool _bottom, _sawZ;
        private LegacyCanvas? _canvas;

        public void Command(string line)
        {
            if (line.Length == 0) return;
            switch (line[0])
            {
                case 'N' when line.Length == 1:
                    // N, S. 122: leert den Bildspeicher
                    NewCanvas();
                    return;
                case 'q':
                    // q, S. 137: Breite des bedruckbaren Bereichs in Punkten; formatiert den Bildspeicher neu
                    _width = Require(line[1..], "q", 1, 65535);
                    NewCanvas();
                    return;
                case 'Q':
                    FormLength(line[1..]);
                    NewCanvas();
                    return;
                case 'D':
                    // D (Density), S. 88: 0 … 15
                    _darkness = Require(line[1..], "D", 0, 15);
                    return;
                case 'S':
                    // S (Speed Select), S. 144: Wert je Modell aus der Tabelle; über alle Modelle 0 … 6
                    _speed = Require(line[1..], "S", 0, 6);
                    return;
                case 'Z':
                    // Z (Print Direction), S. 170: T oder B, Standard T
                    _sawZ = true;
                    if (line == "ZT") _bottom = false;
                    else if (line == "ZB") _bottom = true;
                    else Job.Problems.Add("Z: unbekannte Richtung „" + line + "“");
                    return;
                case 'P':
                    Print(line[1..]);
                    return;
            }
            if (line.StartsWith("LO", StringComparison.Ordinal) || line.StartsWith("LW", StringComparison.Ordinal) || line.StartsWith("LE", StringComparison.Ordinal))
            {
                Line(line[..2], line[2..]);
                return;
            }
            Job.Problems.Add("Unbekannter oder vom Leser nicht ausgewerteter Befehl: „" + Short(line) + "“");
        }

        /// <summary>
        /// Q (Set Form Length), S. 139: <c>Qp1,p2,[±p3]</c>. p1 Länge in Punkten (0 … 65535); p2 Lücke in Punkten (16 … 240
        /// bei 203 dpi, 18 … 240 bei 300 dpi), „B“ + Dicke = Schwarzmarke, 0 = Endlos; p3 Versatz – „Required for black
        /// line mode operation“. Die Beispiele schreiben den Versatz auch direkt als „+p3“ hinter p2.
        /// </summary>
        private void FormLength(string text)
        {
            var parts = text.Split(',');
            if (parts.Length is < 2 or > 3)
            {
                Job.Problems.Add("Q: erwartet p1,p2[,±p3]: „Q" + text + "“");
                return;
            }
            _length = Require(parts[0], "Q p1", 0, 65535);
            string p2 = parts[1];
            string? p3 = parts.Length == 3 ? parts[2] : null;
            int sign = p2.IndexOfAny(['+', '-']);
            if (sign > 0)
            {
                p3 = p2[sign..];
                p2 = p2[..sign];
            }
            if (p2.StartsWith('B'))
            {
                _media = LegacyMedia.BlackMark;
                _gap = Require(p2[1..], "Q p2 (Schwarzmarke)", GapMin, 240);
                if (p3 is null) Job.Problems.Add("Q: Schwarzmarke ohne Versatz p3 („Required for black line mode operation“, Q, S. 139)");
            }
            else if (p2 == "0")
            {
                _media = LegacyMedia.Continuous;
                _gap = 0;
            }
            else
            {
                _media = LegacyMedia.Gap;
                _gap = Require(p2, "Q p2 (Lücke)", GapMin, 240);
            }
            if (p3 is not null && LegacyBits.Number(p3.TrimStart('+', '-')) is null) Job.Problems.Add("Q: Versatz p3 nicht lesbar: „" + p3 + "“");
        }

        private int GapMin => options.Dpi <= 203 ? 16 : 18;

        private void NewCanvas()
        {
            // q, Q, N formatieren bzw. leeren den Bildspeicher (GW, S. 110: „Commands that size (Q and q) or clear (N and
            // M) the image buffer will also remove graphic image data“)
            _canvas = _width is { } w && _length is { } l ? new LegacyCanvas(w, l, Job.Problems) : null;
        }

        private LegacyCanvas? Canvas(string what)
        {
            if (_canvas is null) Job.Problems.Add(what + ": Bildspeicher ohne q und Q (Breite oder Länge unbekannt)");
            return _canvas;
        }

        /// <summary>
        /// LO (Line Draw Black, S. 118), LW (Line Draw White), LE (Line Draw Exclusive OR): <c>p1,p2,p3,p4</c> = x, y,
        /// waagrechte Länge, senkrechte Länge in Punkten.
        /// </summary>
        private void Line(string name, string text)
        {
            var parts = text.Split(',');
            var values = parts.Select(LegacyBits.Number).ToList();
            if (parts.Length != 4 || values.Any(v => v is null))
            {
                Job.Problems.Add(name + ": erwartet vier Zahlen: „" + name + text + "“");
                return;
            }
            if (Canvas(name) is not { } canvas) return;
            int x = values[0]!.Value, y = values[1]!.Value, w = values[2]!.Value, h = values[3]!.Value;
            if (name == "LE")
            {
                var block = new bool[h, w];
                for (int yy = 0; yy < h; yy++) for (int xx = 0; xx < w; xx++) block[yy, xx] = true;
                canvas.Put(block, x, y, LegacyCanvas.Mode.Xor, name);
            }
            else canvas.Fill(x, y, w, h, name == "LO", name);
        }

        public void Graphic(int x, int y, bool[,] image)
        {
            // GW schreibt die Daten direkt in den Bildspeicher – Weiß ersetzt also auch (Lesart: überschreiben)
            if (Canvas("GW") is { } canvas) canvas.Put(image, x, y, LegacyCanvas.Mode.Overwrite, "GW");
        }

        /// <summary>P (Print), S. 135: <c>Pp1[,p2]</c>, p1 Zahl der Sätze 1 … 65535, p2 Kopien je Etikett 1 … 65535.</summary>
        private void Print(string text)
        {
            var parts = text.Split(',');
            if (parts.Length is < 1 or > 2)
            {
                Job.Problems.Add("P: erwartet p1[,p2]: „P" + text + "“");
                return;
            }
            int sets = Require(parts[0], "P p1", 1, 65535) ?? 1;
            int copies = parts.Length == 2 ? Require(parts[1], "P p2", 1, 65535) ?? 1 : 1;
            if (Canvas("P") is not { } canvas) return;
            var dots = canvas.Snapshot();
            if (_bottom) dots = LegacyBits.Rotate180(dots);
            Job.Labels.Add(new LegacyReferenceLabel
            {
                Dots = dots,
                Quantity = sets * copies,
                Media = _media,
                GapDots = _gap,
                Darkness = _darkness,
                Speed = _speed,
            });
        }

        public void Finish()
        {
            if (Job.Labels.Count == 0) Job.Problems.Add("Kein P: es wird nichts gedruckt (P, S. 135)");
            if (!_sawZ) Job.Notes.Add("Kein Z: es gilt die im Drucker gespeicherte Druckrichtung (Standard T, Z, S. 170)");
            if (_darkness is null) Job.Notes.Add("Kein D: es gilt die Schwärzung des Druckers");
            if (_speed is null) Job.Notes.Add("Kein S: es gilt die Geschwindigkeit des Druckers");
        }

        private int? Require(string text, string what, int min, int max)
        {
            var value = LegacyBits.Number(text);
            if (value is null) Job.Problems.Add(what + ": keine Zahl: „" + text + "“");
            else if (value < min || value > max) Job.Problems.Add($"{what}: {value} außerhalb {min} … {max}");
            return value;
        }

        private static string Short(string line) => line.Length > 40 ? line[..40] + "…" : line;
    }
}
