// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Unabhängiger Prüf-Leser für SBPL (Spezifikation 0.3 §4.7, §7 C7a). Geschrieben nur nach öffentlichen Unterlagen und nach
/// §4/§4.7 der Spezifikation; ohne Code von Plakette und ohne Blick in den Erzeuger: <b>„CL4NX/CL6NX Programming Reference“,
/// SATO</b> (Teil 1 SBPL Commands; Seitenzahlen des Handbuchs im Kommentar je Befehl). SATO stellt die Referenz nicht
/// frei ins Netz; gelesen wurde die öffentliche Kopie auf manualslib.com. Frei bei SATO: <b>„CL4NX/CL6NX Operator
/// Manual“</b> und <b>„CL4NX Plus/CL6NX Plus Operator Manual“</b> (Online-Ausgabe auf manual.sato-global.com, Seite
/// [Speed] im Menü [Settings] › [Printing]) für die Geschwindigkeiten je Modell und Auflösung.
/// </summary>
/// <remarks>
/// <para>Ausgewertet: <c>&lt;A&gt;</c>, <c>&lt;Z&gt;</c>, <c>&lt;A1&gt;</c>, <c>&lt;#E&gt;</c>, <c>&lt;CS&gt;</c>,
/// <c>&lt;H&gt;</c>, <c>&lt;V&gt;</c>, <c>&lt;FW&gt;</c> (gerade Linie), <c>&lt;G&gt;</c>, <c>&lt;Q&gt;</c>; jeder Befehl
/// beginnt mit ESC (1Bh). Alles andere ist ein Problem.</para>
/// <para>Positionen in Punkten „from its start point“ (H, S. 34; V, S. 36), gültig ab 1. <b>Lesart:</b> Der Wert ist der
/// Abstand vom Startpunkt (Punkt 0 = Startpunkt); ob der Drucker ab 0 oder ab 1 zählt, sagt die Referenz nicht. Eine
/// gerade Linie (FW, S. 46) beginnt an (H, V) und wächst nach rechts bzw. unten. Position 0 und Linienbreite 01 sind nur
/// mit <see cref="LegacyReaderOptions.SbplStartPointZero"/> bzw. <see cref="LegacyReaderOptions.SbplLineWidthOne"/> kein
/// Problem (Lesart der Ausgabe von Plakette, festgehalten von C7b, weil SATO die Referenz nicht frei anbietet).</para>
/// <para>Grafik (G, S. 323–324): <c>&lt;G&gt;abbbccc</c> – a = H (je Byte zwei Hex-Zeichen) oder B (Binär); bbb Bytes je
/// Zeile; ccc Höhe in Einheiten zu 8 Punkten („graphic data size is crosswise byte × lengthwise byte × 8“); Bit 1 =
/// schwarz, höchstwertiges Bit links, Zeilen von oben (Beispiel: FF 81 … 81 FF ergibt „□“).</para>
/// <para>Bereiche, die die Referenz je Modell angibt (Etikettengröße, Grafik, Geschwindigkeit), prüft der Leser mit den
/// Grenzen des CL4NX bei 203/305/609 dpi. <c>&lt;CS&gt;</c> (S. 327–328): CL4NX 2 … 10 Zoll/s bei 203 dpi, 2 … 8 bei
/// 305 dpi, 2 … 6 bei 609 dpi (ebenso die freie Bedienungsanleitung, Seite [Speed]); ein Wert außerhalb ist ein
/// Befehlsfehler, „print speed will not be changed“ – der Leser meldet das Problem und behält den vorherigen Wert (ohne
/// vorheriges <c>&lt;CS&gt;</c>: nicht gesendet, es gilt die Einstellung des Druckers). Der CL4NX Plus erlaubt laut seiner
/// Bedienungsanleitung (Seite [Speed]) 2 … 14 Zoll/s bei 203 und 305 dpi und 2 … 6 bei 609 dpi; diese Grenzen gelten nur
/// mit <see cref="LegacyReaderOptions.SbplModel"/> = <see cref="LegacySbplModel.Cl4nxPlus"/> (Wahl des Modells:
/// Koordinator bzw. C7b).</para>
/// </remarks>
internal static class SbplReferenceReader
{
    private const byte Esc = 0x1B;

    /// <summary>Liest einen SBPL-Auftrag.</summary>
    public static LegacyReferenceJob Read(byte[] data, LegacyReaderOptions options)
    {
        var job = new LegacyReferenceJob();
        Item? item = null;
        int i = 0;
        while (i < data.Length)
        {
            if (data[i] != Esc)
            {
                job.Problems.Add("Byte außerhalb eines Befehls: " + LegacyBits.Show(data.AsSpan(i)));
                break;
            }
            i++;
            string name = Name(data, i);
            i += name.Length;
            if (name == "G")
            {
                i = Graphic(data, i, job, item, options);
                continue;
            }
            int next = Array.IndexOf(data, Esc, i);
            if (next < 0) next = data.Length;
            string parameter = Encoding.ASCII.GetString(data, i, next - i);
            i = next;
            if (name == "A")
            {
                // <A> (S. 27): Beginn eines Etiketts; setzt die Befehle auf ihre Anfangswerte
                if (item is not null) job.Problems.Add("<A> ohne vorheriges <Z>");
                if (parameter.Length > 0) job.Problems.Add("<A> mit Parameter „" + parameter + "“");
                item = new Item(job, options);
                continue;
            }
            if (item is null)
            {
                job.Problems.Add($"<{name}> außerhalb von <A> … <Z>");
                continue;
            }
            if (name == "Z")
            {
                // <Z> (S. 28): Ende des Etiketts, Druck
                if (parameter.Length > 0) job.Problems.Add("<Z> mit Parameter „" + parameter + "“");
                item.Finish();
                item = null;
                continue;
            }
            item.Command(name, parameter);
        }
        if (item is not null) job.Problems.Add("<A> ohne <Z>: es wird nichts gedruckt (S. 27)");
        if (job.Labels.Count == 0) job.Problems.Add("Kein Etikett (<A> … <Z>)");
        return job;
    }

    /// <summary>Der Name eines Befehls: zwei Zeichen für A1, A3, #E, CS, FW, sonst ein Zeichen.</summary>
    private static string Name(byte[] data, int i)
    {
        if (i >= data.Length) return "";
        if (i + 1 < data.Length)
        {
            string two = Encoding.ASCII.GetString(data, i, 2);
            if (two is "A1" or "A3" or "#E" or "CS" or "FW") return two;
        }
        return ((char)data[i]).ToString();
    }

    private static int Graphic(byte[] data, int i, LegacyReferenceJob job, Item? item, LegacyReaderOptions options)
    {
        if (i + 7 > data.Length)
        {
            job.Problems.Add("<G>: Kopf unvollständig");
            return data.Length;
        }
        char kind = (char)data[i];
        var across = LegacyBits.Number(Encoding.ASCII.GetString(data, i + 1, 3));
        var down = LegacyBits.Number(Encoding.ASCII.GetString(data, i + 4, 3));
        i += 7;
        if (kind is not ('H' or 'B') || across is null || down is null)
        {
            job.Problems.Add("<G>: erwartet H oder B und zweimal drei Ziffern");
            return data.Length;
        }
        int rows = down.Value * 8;
        int bytes = across.Value * rows;
        int length = kind == 'H' ? 2 * bytes : bytes;
        if (i + length > data.Length)
        {
            job.Problems.Add($"<G>: {length} Datenzeichen angekündigt, nur {data.Length - i} vorhanden");
            return data.Length;
        }
        byte[]? raw = kind == 'H' ? LegacyBits.Hex(Encoding.ASCII.GetString(data, i, length), upperOnly: false) : data.AsSpan(i, length).ToArray();
        i += length;
        if (raw is null)
        {
            job.Problems.Add("<G>H: Daten sind kein Hex");
            return i;
        }
        if (i < data.Length && data[i] != Esc) job.Problems.Add("<G>: nach den Daten folgt kein Befehl: " + LegacyBits.Show(data.AsSpan(i)));
        var (maxAcross, maxDown) = options.Dpi switch { 203 => (104, 400), 300 => (156, 600), _ => (312, 999) };
        if (across < 1 || across > maxAcross || down < 1 || down > maxDown)
            job.Problems.Add($"<G>: {across} × {down} außerhalb 1 … {maxAcross} × 1 … {maxDown} (CL4NX, S. 324)");
        if (item is null) job.Problems.Add("<G> außerhalb von <A> … <Z>");
        else item.Graphic(LegacyBits.Image(raw, across.Value, rows, blackBit: true));
        return i;
    }

    private sealed class Item(LegacyReferenceJob job, LegacyReaderOptions options)
    {
        private int? _width, _height, _darkness, _speed;
        private int _h, _v, _quantity = 1;
        private bool _hSet, _vSet;
        private LegacyCanvas? _canvas;

        /// <summary>Grenzen des CL4NX je Auflösung: Breite in Punkten (A1, H) und Länge in Punkten (A1, V).</summary>
        private (int Width, int Length) Limits => options.Dpi switch
        {
            203 => (832, 20000),
            300 => (1248, 18000),
            _ => (2496, 9600),
        };

        /// <summary>
        /// Höchste Geschwindigkeit je Modell und Auflösung in Zoll/s (<c>&lt;CS&gt;</c>, S. 328; Bedienungsanleitungen
        /// CL4NX/CL6NX und CL4NX Plus/CL6NX Plus, Seite [Speed]).
        /// </summary>
        private int MaxSpeed => (options.SbplModel, options.Dpi) switch
        {
            (LegacySbplModel.Cl4nxPlus, 203 or 300) => 14,
            (_, 203) => 10,
            (_, 300) => 8,
            _ => 6,
        };

        private string ModelName => options.SbplModel == LegacySbplModel.Cl4nxPlus ? "CL4NX Plus" : "CL4NX";

        public void Command(string name, string parameter)
        {
            switch (name)
            {
                case "A1":
                    MediaSize(parameter);
                    return;
                case "#E":
                    // <#E>ab (S. 331): a Stufe 1 … 5, b optional A … F
                    if (parameter.Length is < 1 or > 2 || LegacyBits.Number(parameter[..1]) is not { } level || level is < 1 or > 5
                        || (parameter.Length == 2 && parameter[1] is < 'A' or > 'F'))
                        job.Problems.Add("<#E>: „" + parameter + "“ – erwartet Stufe 1 … 5 und optional A … F");
                    else _darkness = level;
                    return;
                case "CS":
                    // <CS>aa (S. 327–328): Geschwindigkeit in Zoll/s; gültig je Modell und Auflösung laut Tabelle, außerhalb
                    // „command error will occur and print speed will not be changed“ – dann bleibt der vorherige Wert
                    if (LegacyBits.Number(parameter) is not { } speed || parameter.Length > 2)
                        job.Problems.Add("<CS>: „" + parameter + "“ – erwartet eine oder zwei Ziffern");
                    else if (speed < 2 || speed > MaxSpeed)
                        job.Problems.Add($"<CS>: {speed} außerhalb 2 … {MaxSpeed} Zoll/s ({ModelName} bei {options.Dpi} dpi, S. 327–328: Befehlsfehler, Geschwindigkeit unverändert)");
                    else _speed = speed;
                    job.Notes.Add($"<CS>: geprüft mit den Grenzen des {ModelName}; andere Modelle haben andere Bereiche (S. 328; Bedienungsanleitungen, Seite [Speed])");
                    return;
                case "H":
                    _h = Position(parameter, "H", Limits.Width);
                    _hSet = true;
                    return;
                case "V":
                    _v = Position(parameter, "V", Limits.Length);
                    _vSet = true;
                    return;
                case "FW":
                    Line(parameter);
                    return;
                case "Q":
                    // <Q>aaaaaa (S. 29): 1 … 999 999
                    if (LegacyBits.Number(parameter) is not { } q || q < 1 || q > 999_999 || parameter.Length > 6)
                        job.Problems.Add("<Q>: „" + parameter + "“ außerhalb 1 … 999999");
                    else _quantity = q;
                    return;
            }
            job.Problems.Add($"Unbekannter oder vom Leser nicht ausgewerteter Befehl <{name}>" + (parameter.Length > 0 ? " „" + (parameter.Length > 30 ? parameter[..30] + "…" : parameter) + "“" : ""));
        }

        /// <summary>
        /// <c>&lt;A1&gt;aaaabbbb</c> (S. 333): Höhe und Breite des Etiketts in Punkten; auch <c>&lt;A1&gt;VaaaaaHbbbb</c>.
        /// </summary>
        private void MediaSize(string parameter)
        {
            string height, width;
            if (parameter.Length == 8)
            {
                height = parameter[..4];
                width = parameter[4..];
            }
            else if (parameter.StartsWith('V') && parameter.Length == 11 && parameter[6] == 'H')
            {
                height = parameter[1..6];
                width = parameter[7..];
            }
            else
            {
                job.Problems.Add("<A1>: „" + parameter + "“ – erwartet aaaabbbb oder VaaaaaHbbbb");
                return;
            }
            _height = LegacyBits.Number(height);
            _width = LegacyBits.Number(width);
            if (_height is null || _width is null || _height < 1 || _height > Limits.Length || _width < 1 || _width > Limits.Width)
            {
                job.Problems.Add($"<A1>: Höhe {height}, Breite {width} außerhalb 1 … {Limits.Length} bzw. 1 … {Limits.Width}");
                return;
            }
            _canvas = new LegacyCanvas(_width.Value, _height.Value, job.Problems);
        }

        private int Position(string parameter, string what, int max)
        {
            var value = LegacyBits.Number(parameter);
            if (value is null || parameter.Length > 5)
            {
                job.Problems.Add($"<{what}>: „{parameter}“ ist keine Position");
                return 0;
            }
            if (value == 0 && options.SbplStartPointZero)
                job.Notes.Add($"<{what}>0: Startpunkt selbst (Lesart LegacyReaderOptions.SbplStartPointZero; Referenz: ab 1)");
            else if (value < 1 || value > max) job.Problems.Add($"<{what}>: {value} außerhalb 1 … {max} (S. {(what == "H" ? 34 : 36)})");
            return value.Value;
        }

        private LegacyCanvas? Canvas(string what)
        {
            if (_canvas is null) job.Problems.Add($"<{what}> ohne <A1> (Etikettengröße unbekannt)");
            if (!_hSet || !_vSet) job.Notes.Add($"<{what}> ohne <H>/<V>: es gilt der Anfangswert");
            return _canvas;
        }

        /// <summary><c>&lt;FW&gt;aabccccc</c> (S. 46): Linienbreite aa 02 … 99 Punkte, Richtung H oder V, Länge.</summary>
        private void Line(string parameter)
        {
            if (parameter.Length < 4 || parameter[2] is not ('H' or 'V') || LegacyBits.Number(parameter[..2]) is not { } width
                || LegacyBits.Number(parameter[3..]) is not { } length || parameter.Length > 8)
            {
                job.Problems.Add("<FW>: „" + parameter + "“ – erwartet aaHccccc oder aaVccccc (Gitterlinien wertet der Leser nicht aus)");
                return;
            }
            if (width == 1 && options.SbplLineWidthOne)
                job.Notes.Add($"<FW>{parameter}: Linienbreite 1 (Lesart LegacyReaderOptions.SbplLineWidthOne; Referenz: 02 … 99)");
            else if (width is < 2 or > 99) job.Problems.Add($"<FW>{parameter}: Linienbreite {width} außerhalb 02 … 99 (S. 46)");
            if (Canvas("FW") is not { } canvas) return;
            if (parameter[2] == 'H') canvas.Fill(_h, _v, length, width, true, "<FW>" + parameter);
            else canvas.Fill(_h, _v, width, length, true, "<FW>" + parameter);
        }

        public void Graphic(bool[,] image)
        {
            if (Canvas("G") is { } canvas) canvas.Put(image, _h, _v, LegacyCanvas.Mode.Or, $"<G> bei H{_h} V{_v}");
        }

        public void Finish()
        {
            if (_canvas is null)
            {
                job.Problems.Add("Etikett ohne <A1>");
                return;
            }
            if (_darkness is null) job.Notes.Add("Kein <#E>: es gilt die Schwärzung des Druckers");
            if (_speed is null) job.Notes.Add("Kein <CS>: es gilt die Geschwindigkeit des Druckers");
            job.Notes.Add("SBPL-Auftrag ohne Sensorart: es gilt die Einstellung des Druckers");
            job.Labels.Add(new LegacyReferenceLabel
            {
                Dots = _canvas.Snapshot(),
                Quantity = _quantity,
                Media = LegacyMedia.NotSent,
                Darkness = _darkness,
                Speed = _speed,
            });
        }
    }
}
