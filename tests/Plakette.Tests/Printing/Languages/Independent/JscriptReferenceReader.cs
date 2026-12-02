// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>Ein Bild, das ein Auftrag mit <c>I</c> auf das Etikett setzt.</summary>
/// <param name="Name">Name des Bildes.</param>
/// <param name="X">Waagerechte Lage in Punkten (mit dem Nullpunkt aus <c>S</c>).</param>
/// <param name="Y">Senkrechte Lage in Punkten.</param>
internal sealed record JscriptReferencePlacement(string Name, int X, int Y);

/// <summary>Ein Auftrag (<c>J</c> … <c>A</c>) mit allem, was der Leser daraus abliest.</summary>
internal sealed class JscriptReferenceJob
{
    /// <summary>Nummer des Auftrags im Datenstrom, ab 0.</summary>
    public int Index { get; init; }

    /// <summary>Sensorart aus <c>S</c> (<c>e</c>, <c>l0</c>, <c>l1</c>, <c>l2</c> …); null = nicht angegeben.</summary>
    public string? SensorType { get; set; }

    /// <summary>Die Parameter von <c>S</c> nach der Sensorart, wie gesendet (für die Prüfung der Schreibweise).</summary>
    public IReadOnlyList<string> SizeParameters { get; set; } = [];

    /// <summary>Waagerechter Nullpunkt <c>xo</c> in mm.</summary>
    public double OriginXMm { get; set; }

    /// <summary>Senkrechter Nullpunkt <c>yo</c> in mm.</summary>
    public double OriginYMm { get; set; }

    /// <summary>Etikettenhöhe <c>ho</c> in mm.</summary>
    public double? HeightMm { get; set; }

    /// <summary>Abstand von Etikettenanfang zu Etikettenanfang <c>dy</c> (Höhe plus Lücke) in mm.</summary>
    public double? PitchMm { get; set; }

    /// <summary>Etikettenbreite <c>wd</c> in mm.</summary>
    public double? WidthMm { get; set; }

    /// <summary>Druckgeschwindigkeit aus <c>H</c> (mm/s); null = kein <c>H</c>.</summary>
    public double? Speed { get; set; }

    /// <summary>Wärme aus <c>H</c> (−20 … +20); null = nicht angegeben.</summary>
    public int? Heat { get; set; }

    /// <summary>Weitere Angaben von <c>H</c> (z. B. Druckart), wie gesendet.</summary>
    public List<string> HeatOptions { get; } = [];

    /// <summary>Schnitt nach je so vielen Etiketten (<c>C n</c>); null = keiner.</summary>
    public int? CutEvery { get; set; }

    /// <summary>Schnitt am Ende des Auftrags (<c>C e</c>)?</summary>
    public bool CutAtEnd { get; set; }

    /// <summary>Alle Zeilen <c>C</c> des Auftrags (Parameter wie gesendet).</summary>
    public List<string> Cuts { get; } = [];

    /// <summary>Spenden (<c>P</c>)?</summary>
    public bool PeelOff { get; set; }

    /// <summary>Druckoptionen aus <c>O</c>, wie gesendet.</summary>
    public List<string> Options { get; } = [];

    /// <summary>Menge aus <c>A</c>; null = fehlt oder ohne Zahl.</summary>
    public long? Amount { get; set; }

    /// <summary>Gesetzte Bilder.</summary>
    public List<JscriptReferencePlacement> Placements { get; } = [];

    /// <summary>Das gezeichnete Etikett (nach <c>O</c>); null = ohne <c>S</c>.</summary>
    public IndependentCanvas? Canvas { get; set; }

    /// <summary>Etiketten, nach denen in diesem Auftrag geschnitten wird (1-basiert, nur innerhalb des Auftrags).</summary>
    public IReadOnlyList<long> CutPositions()
    {
        var cuts = new SortedSet<long>();
        long amount = Amount ?? 0;
        if (CutEvery is { } every && every > 0)
            for (long n = every; n <= amount; n += every) cuts.Add(n);
        if (CutAtEnd && amount > 0) cuts.Add(amount);
        return [.. cuts];
    }
}

/// <summary>Was der Leser aus einem Datenstrom abliest.</summary>
internal sealed class JscriptReference
{
    /// <summary>Probleme: unbekannte Befehle, fehlende Pflichtbefehle, Zweifelsfälle, Bereichsüberschreitungen.</summary>
    public List<string> Problems { get; } = [];

    /// <summary>Die Aufträge in der Reihenfolge des Stroms.</summary>
    public List<JscriptReferenceJob> Jobs { get; } = [];

    /// <summary>Maßeinheit aus <c>m</c> (<c>m</c> = mm, <c>i</c> = Zoll); null = nicht gesetzt.</summary>
    public string? Unit { get; set; }

    /// <summary>Alle mit <c>d</c> geladenen Bilder (Name, Bild), in der Reihenfolge des Ladens.</summary>
    public List<(string Name, IndependentBmpImage Image)> Loaded { get; } = [];

    /// <summary>Zahl der verdoppelten <c>1Bh</c> in den Bilddaten (<c>ESC ESC</c>).</summary>
    public int EscapedEscapes { get; set; }

    /// <summary>Bilder, die am Ende des Stroms noch im Speicher des Druckers liegen (nicht mit <c>e</c> gelöscht).</summary>
    public List<string> LoadedAtEnd { get; } = [];

    /// <summary>Summe aller Mengen.</summary>
    public long TotalAmount => Jobs.Sum(j => j.Amount ?? 0);
}

/// <summary>
/// Unabhängiger Prüf-Leser für cab JScript (Spezifikation 0.3 §4.7, §7 C3). Geschrieben allein nach dem öffentlichen
/// „JScript Programming Manual“ von cab, Ausgabe 07/2026, Firmware 5.48, und §4/§7 der Spezifikation 0.3; die Abschnitte
/// stehen an den Stellen im Code. Aus dem Handbuch ist kein Text und kein Beispiel übernommen (cab untersagt die
/// Vervielfältigung), nur die Regeln in eigenen Worten. Nutzt keinen Code von Plakette – weder Erzeuger noch
/// <c>MonoBitmap</c>, <c>BitmapFormats</c>, <c>Units</c> oder <c>LanguageDefaults</c>.
/// </summary>
/// <remarks>
/// Der Leser zerlegt den Strom in Zeilen und Befehle, lädt die Bilder (<c>d BMP</c> mit <c>ESC .</c>-Rahmen) mit dem
/// eigenen <see cref="IndependentBmp"/>, zeichnet je Auftrag die mit <c>I</c> gesetzten Bilder auf eine eigene
/// <see cref="IndependentCanvas"/> in der Größe aus <c>S</c> und wendet <c>O</c> (gespiegelt, negativ, gedreht) an.
/// mm → Punkte: <c>n = mm · dpi / 25,4</c>, kaufmännisch gerundet (Spezifikation 0.3 §4.6: cab-Köpfe haben echte dpi);
/// das Handbuch rechnet intern in mm (Abschnitt 3.9) und nennt keine eigene Rundung, die Querprüfung hält diese Lesart fest.
/// Was der Leser nicht nachbildet (Texte, Barcodes, Grafikfelder, weitere Bildformate), ist ein Problem, nie still
/// übergangen. Zusätzlich zum Handbuch gelten die Regeln von Spezifikation 0.3 §7 C2 (ASCII, Zeilenende CR LF, Bilddaten
/// binär); Abweichungen davon sind ebenfalls Probleme.
/// </remarks>
internal static partial class JscriptReferenceReader
{
    private const byte Esc = 0x1B;
    private const byte Cr = 0x0D;
    private const byte Lf = 0x0A;

    /// <summary>Höchstlänge eines Bildnamens (Handbuch 3.3, Parameter <c>name</c>).</summary>
    private const int MaxNameLength = 8;

    /// <summary>Liest den Datenstrom <paramref name="data"/> für einen Drucker mit <paramref name="dpi"/> Punkten je Zoll.</summary>
    public static JscriptReference Read(byte[] data, int dpi)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfLessThan(dpi, 1);
        var state = new State(data, dpi);
        state.Run();
        return state.Result;
    }

    /// <summary>Ein Zahlparameter: Ziffern mit höchstens einem Dezimalpunkt, Vorzeichen erlaubt (Handbuch 1.3).</summary>
    [GeneratedRegex(@"^[+-]?(\d+(\.\d*)?|\.\d+)$")]
    private static partial Regex NumberPattern();

    /// <summary>Weitere Angaben von <c>H</c> laut Handbuch 4.8 (Druckart, Farbband, Papiersparen, Rückzug).</summary>
    [GeneratedRegex(@"^(T|D|TI|TO|T[IO]:[IO]|I|O|I:[IO]|O:[IO]|P(\d+(\.\d+)?)?|R[01]|S[01]|B\d+)$")]
    private static partial Regex HeatOptionPattern();

    /// <summary>Druckoptionen von <c>O</c> laut Handbuch 4.12 (bei <c>T</c> ist der Versatz wahlweise).</summary>
    [GeneratedRegex(@"^(A[0-4]=\d+|B|C\d+(\.\d+)?|D|E|F|H[+-]?\d+(\.\d+)?|J|L[+-]?\d+(\.\d+)?|M|N|P|R|S\d*|T([+-]?\d+(\.\d+)?)?|U|W[ni][+-]?\d*(\.\d+)?|X)$")]
    private static partial Regex OptionPattern();

    private sealed class State(byte[] data, int dpi)
    {
        private readonly Dictionary<string, IndependentBmpImage> _memory = new(StringComparer.OrdinalIgnoreCase);
        private int _pos;
        private int _line;
        private JscriptReferenceJob? _job;
        private string? _previous; // vorheriger Befehl im Auftrag (Buchstabe)

        public JscriptReference Result { get; } = new();

        public void Run()
        {
            while (_pos < data.Length)
            {
                if (data[_pos] == Esc)
                {
                    // Handbuch Kapitel 2: ESC-Befehle wirken sofort; Plakette sendet sie außerhalb eines Bildrahmens nie
                    string name = _pos + 1 < data.Length ? Printable(data[_pos + 1]) : "(Ende)";
                    Problem($"ESC-Befehl „ESC {name}“ außerhalb eines Bildrahmens");
                    _pos += Math.Min(2, data.Length - _pos);
                    continue;
                }
                var line = ReadLine();
                if (line is null) break;
                Command(line);
            }
            Finish();
        }

        /// <summary>Eine Zeile bis CR LF (ohne das Zeilenende); null am Ende der Daten.</summary>
        private string? ReadLine()
        {
            _line++;
            int start = _pos;
            int end = start;
            while (end < data.Length && data[end] != Cr && data[end] != Lf && data[end] != Esc) end++;
            var text = new StringBuilder(end - start);
            bool ascii = true;
            for (int i = start; i < end; i++)
            {
                byte b = data[i];
                if (b is < 0x20 and not 0x09 || b > 0x7E) ascii = false;
                text.Append((char)b);
            }
            if (!ascii) Problem($"Zeile {_line}: Zeichen außerhalb von ASCII („{Shorten(text.ToString())}“)");
            if (end >= data.Length)
            {
                if (end > start) Problem($"Zeile {_line}: Zeilenende fehlt („{Shorten(text.ToString())}“)");
                _pos = end;
                return end > start ? text.ToString() : null;
            }
            if (data[end] == Esc)
            {
                // Handbuch 1.3: Befehle gelten erst mit dem Zeilenende
                Problem($"Zeile {_line}: ESC mitten in der Zeile („{Shorten(text.ToString())}“)");
                _pos = end;
                return text.ToString();
            }
            if (data[end] == Cr && end + 1 < data.Length && data[end + 1] == Lf) _pos = end + 2;
            else
            {
                // Handbuch 1.3 nimmt auch CR oder LF allein; Spezifikation 0.3 §7 C2 verlangt CR LF
                Problem($"Zeile {_line}: Zeilenende nicht CR LF („{Shorten(text.ToString())}“)");
                _pos = end + 1;
            }
            return text.ToString();
        }

        private void Command(string line)
        {
            string text = line.Trim(' ', '\t');
            if (text.Length == 0) return;
            // Handbuch 6.1: Kommentarzeile
            if (text[0] == ';') return;
            char letter = text[0];
            string rest = text[1..].Trim(' ', '\t');
            switch (letter)
            {
                case 'm': Unit(rest); return;
                case 'd': Download(rest); return;
                case 'e': Erase(rest); return;
                case 'J': JobStart(); return;
            }
            if (char.IsLower(letter))
            {
                Problem($"Zeile {_line}: Befehl „{letter}“ wird nicht nachgebildet („{Shorten(text)}“)");
                return;
            }
            if (_job is null)
            {
                // Handbuch 1.4/4.10: Etikettenbefehle stehen in einem Auftrag, der mit J beginnt
                Problem($"Zeile {_line}: „{Shorten(text)}“ außerhalb eines Auftrags (J fehlt)");
                return;
            }
            switch (letter)
            {
                case 'S': Size(rest); break;
                case 'H': Heat(rest); break;
                case 'O': Options(rest); break;
                case 'C': Cut(rest); break;
                case 'P': Peel(rest); break;
                case 'I': Image(rest); break;
                case 'A': Amount(rest); return;
                default:
                    Problem($"Zeile {_line}: Befehl „{letter}“ wird nicht nachgebildet („{Shorten(text)}“)");
                    break;
            }
            _previous = letter.ToString();
        }

        /// <summary>Handbuch 3.9: <c>m</c> mit <c>m</c> (mm) oder <c>i</c> (Zoll); gilt nicht innerhalb eines Etiketts.</summary>
        private void Unit(string rest)
        {
            if (rest is not ("m" or "i"))
            {
                Problem($"Zeile {_line}: Maßeinheit „{rest}“ unbekannt");
                return;
            }
            if (_job is not null) Problem($"Zeile {_line}: Maßeinheit innerhalb eines Auftrags geändert");
            Result.Unit = rest;
        }

        /// <summary>
        /// Handbuch 3.3, erste Methode: <c>d BMP;name</c>, Zeilenende, dann die Bilddaten zwischen zwei <c>ESC .</c>, jedes
        /// <c>1Bh</c> darin verdoppelt (2.1, 2.3), danach ein Zeilenende. Spezifikation 0.3 §7 C2: geladen wird vor dem
        /// Auftrag, nie zwischen <c>J</c> und <c>A</c>.
        /// </summary>
        private void Download(string rest)
        {
            int semicolon = rest.IndexOf(';', StringComparison.Ordinal);
            string type = semicolon < 0 ? rest : rest[..semicolon].Trim();
            string name = semicolon < 0 ? "" : rest[(semicolon + 1)..].Trim();
            if (!type.Equals("BMP", StringComparison.Ordinal))
                Problem($"Zeile {_line}: Bildformat „{type}“ wird nicht nachgebildet");
            if (name.Contains('[', StringComparison.Ordinal))
                Problem($"Zeile {_line}: Zusätze beim Laden („{name}“) werden nicht nachgebildet");
            if (name.Length == 0) Problem($"Zeile {_line}: Bildname fehlt");
            if (name.Length > MaxNameLength) Problem($"Zeile {_line}: Bildname „{name}“ länger als {MaxNameLength} Zeichen");
            if (_job is not null) Problem($"Zeile {_line}: Bild „{name}“ innerhalb eines Auftrags geladen (Spezifikation 0.3 §7 C2: vor dem Auftrag)");

            // ESC . muss direkt folgen (die anderen Methoden ESC : bzw. Base64 bildet der Leser nicht nach)
            if (_pos + 1 >= data.Length || data[_pos] != Esc || data[_pos + 1] != (byte)'.')
            {
                Problem($"Zeile {_line}: nach „d {type};{name}“ folgt kein Bildrahmen ESC .");
                return;
            }
            _pos += 2;
            var bytes = new List<byte>();
            bool closed = false;
            while (_pos < data.Length)
            {
                byte b = data[_pos];
                if (b != Esc)
                {
                    bytes.Add(b);
                    _pos++;
                    continue;
                }
                if (_pos + 1 >= data.Length) break;
                byte next = data[_pos + 1];
                _pos += 2;
                if (next == Esc)
                {
                    bytes.Add(Esc);
                    Result.EscapedEscapes++;
                }
                else if (next == (byte)'.')
                {
                    closed = true;
                    break;
                }
                else
                {
                    // Ein einzelnes ESC im Bild wäre ein ESC-Befehl (2.1, 2.3)
                    Problem($"Bild „{name}“: einzelnes 1Bh vor {Printable(next)} in den Bilddaten (nicht verdoppelt)");
                    bytes.Add(Esc);
                    bytes.Add(next);
                }
            }
            if (!closed)
            {
                Problem($"Bild „{name}“: schließendes ESC . fehlt");
                _pos = data.Length;
                return;
            }
            // Handbuch 3.3: nach dem schließenden ESC . ein Zeilenende; Spezifikation 0.3 §7 C2: CR LF
            if (_pos + 1 < data.Length && data[_pos] == Cr && data[_pos + 1] == Lf) _pos += 2;
            else Problem($"Bild „{name}“: nach dem schließenden ESC . fehlt CR LF");

            var image = IndependentBmp.Read(bytes.ToArray(), Result.Problems);
            if (image is null) return;
            // Handbuch 3.3/4.9: Bilder in der Auflösung des Druckers drucken 1:1; eine andere Auflösung im Kopf ist ein
            // Zweifelsfall (ob und wie der Drucker skaliert, klärt das Handbuch nicht)
            int ppm = (int)Math.Round(dpi / 0.0254, MidpointRounding.AwayFromZero);
            if (image.PixelsPerMeterX != ppm || image.PixelsPerMeterY != ppm)
                Problem($"Bild „{name}“: Auflösung {image.PixelsPerMeterX} × {image.PixelsPerMeterY} Pixel/m statt {ppm} ({dpi} dpi)");
            _memory[name] = image;
            Result.Loaded.Add((name, image));
        }

        /// <summary>
        /// Handbuch 3.4: <c>e Typ;Name</c> löscht ein Bild (<c>*</c> = alle); der Name ohne Groß-/Kleinschreibung. Wann der
        /// Befehl wirkt, klärt das Handbuch nicht (Spezifikation 0.3 §7 C2); geprüft wird nur die Reihenfolge der Spezifikation:
        /// gelöscht wird erst nach <c>A</c>.
        /// </summary>
        private void Erase(string rest)
        {
            int semicolon = rest.IndexOf(';', StringComparison.Ordinal);
            string type = semicolon < 0 ? rest : rest[..semicolon].Trim();
            string name = semicolon < 0 ? "" : rest[(semicolon + 1)..].Trim();
            if (_job is not null) Problem($"Zeile {_line}: Bild „{name}“ gelöscht, bevor der Auftrag mit A endet (Spezifikation 0.3 §7 C2: nach A)");
            if (type is not ("IMG" or "BMP"))
            {
                Problem($"Zeile {_line}: Löschen von „{type}“ wird nicht nachgebildet");
                return;
            }
            if (name == "*")
            {
                _memory.Clear();
                return;
            }
            if (!_memory.Remove(name)) Problem($"Zeile {_line}: Bild „{name}“ gelöscht, aber nicht geladen");
        }

        /// <summary>Handbuch 4.10: <c>J</c> beginnt einen Auftrag.</summary>
        private void JobStart()
        {
            if (_job is not null) Problem($"Zeile {_line}: neuer Auftrag, der vorige endet ohne A");
            if (Result.Unit is null) Problem($"Zeile {_line}: Auftrag ohne vorheriges m (Maßeinheit hängt sonst vom Drucker ab)");
            _job = new JscriptReferenceJob { Index = Result.Jobs.Count };
            Result.Jobs.Add(_job);
            _previous = "J";
        }

        /// <summary>
        /// Handbuch 4.15 (Etikettengröße): wahlweise die Sensorart, dann waagerechter und senkrechter Nullpunkt, Höhe, Höhe
        /// plus Lücke und Breite; danach wahlweise Spalten und ein Anzeigename.
        /// Sensorarten: <c>e</c> endlos, <c>l1</c> Lücke, <c>l0</c>/<c>l2</c> Reflexmarke oben bzw. unten, dazu die
        /// Farb- und externen Sensoren.
        /// </summary>
        private void Size(string rest)
        {
            var job = _job!;
            if (job.HeightMm is not null) Problem($"Zeile {_line}: zweites S im Auftrag");
            var tokens = rest.Split(new[] { ';', ',' }, StringSplitOptions.TrimEntries);
            int first = 0;
            if (tokens.Length > 0 && !IsNumber(tokens[0]))
            {
                job.SensorType = tokens[0];
                first = 1;
                if (tokens[0] is not ("e" or "l0" or "l1" or "l2" or "c" or "m" or "y" or "k" or "x0" or "x1"))
                    Problem($"Zeile {_line}: Sensorart „{tokens[0]}“ unbekannt");
            }
            else Problem($"Zeile {_line}: S ohne Sensorart (es gilt die Einstellung am Drucker)");
            var numbers = tokens.Skip(first).ToList();
            // ein Name am Ende (Text für die Anzeige) zählt nicht zu den Maßen
            if (numbers.Count > 5 && !IsNumber(numbers[^1])) numbers.RemoveAt(numbers.Count - 1);
            if (numbers.Count < 5 || numbers.Take(5).Any(t => !IsNumber(t)))
            {
                Problem($"Zeile {_line}: S braucht xo, yo, ho, dy, wd („{rest}“)");
                return;
            }
            if (numbers.Count > 5) Problem($"Zeile {_line}: mehrere Etiketten nebeneinander (dx, col) werden nicht nachgebildet");
            job.SizeParameters = numbers;
            job.OriginXMm = Mm(numbers[0]);
            job.OriginYMm = Mm(numbers[1]);
            job.HeightMm = Mm(numbers[2]);
            job.PitchMm = Mm(numbers[3]);
            job.WidthMm = Mm(numbers[4]);
            if (job.HeightMm <= 0 || job.WidthMm <= 0) Problem($"Zeile {_line}: Etikett ohne Fläche");
            // dy ist Höhe plus Lücke, also nie kleiner als die Höhe
            if (job.PitchMm < job.HeightMm) Problem($"Zeile {_line}: dy ({job.PitchMm}) kleiner als die Höhe ({job.HeightMm})");
            job.Canvas = new IndependentCanvas(Math.Max(0, Dots(job.WidthMm.Value)), Math.Max(0, Dots(job.HeightMm.Value)));
        }

        /// <summary>
        /// Handbuch 4.8 (Wärme und Geschwindigkeit): zuerst die Geschwindigkeit (Pflicht), dann wahlweise die Wärme −20 … +20
        /// und weitere Angaben.
        /// </summary>
        private void Heat(string rest)
        {
            var job = _job!;
            var tokens = rest.Split(',', StringSplitOptions.TrimEntries);
            if (tokens.Length == 0 || !IsNumber(tokens[0]))
            {
                Problem($"Zeile {_line}: H ohne Geschwindigkeit („{rest}“)");
                return;
            }
            job.Speed = Number(tokens[0]);
            if (job.Speed <= 0) Problem($"Zeile {_line}: Geschwindigkeit {tokens[0]} nicht positiv");
            int next = 1;
            if (tokens.Length > 1 && (IsNumber(tokens[1]) || (tokens[1].Contains(':', StringComparison.Ordinal) && IsNumber(tokens[1].Split(':')[0]))))
            {
                string heat = tokens[1];
                if (heat.Contains(':', StringComparison.Ordinal)) Problem($"Zeile {_line}: Wärme für zwei Köpfe („{heat}“) wird nicht nachgebildet");
                else if (!int.TryParse(heat, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) || value is < -20 or > 20)
                    Problem($"Zeile {_line}: Wärme „{heat}“ außerhalb von −20 … +20 oder keine ganze Zahl");
                else job.Heat = value;
                next = 2;
            }
            foreach (string option in tokens.Skip(next))
            {
                if (!HeatOptionPattern().IsMatch(option)) Problem($"Zeile {_line}: Angabe „{option}“ von H unbekannt");
                job.HeatOptions.Add(option);
            }
        }

        /// <summary>
        /// Handbuch 4.12: Druckoptionen, direkt nach <c>S</c>. Nachgebildet sind <c>M</c> (gespiegelt), <c>N</c> (negativ)
        /// und <c>R</c> (um 180° gedreht); die übrigen ändern das Bild nicht und werden nur festgehalten.
        /// </summary>
        private void Options(string rest)
        {
            var job = _job!;
            if (_previous is not ("S" or "O")) Problem($"Zeile {_line}: O steht nicht direkt nach S");
            foreach (string option in rest.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (!OptionPattern().IsMatch(option)) Problem($"Zeile {_line}: Druckoption „{option}“ unbekannt");
                job.Options.Add(option);
            }
        }

        /// <summary>
        /// Handbuch 4.3: <c>C n</c> (Schnitt nach je n Etiketten, 1 … 9999), <c>C e</c> (am Ende des Auftrags), <c>C s</c>,
        /// <c>C p</c>, <c>C sp</c>; optional Versatz. Steht nach <c>S</c>.
        /// </summary>
        private void Cut(string rest)
        {
            var job = _job!;
            if (job.HeightMm is null) Problem($"Zeile {_line}: C vor S");
            var tokens = rest.Split(',', StringSplitOptions.TrimEntries);
            string param = tokens.Length > 0 ? tokens[0] : "";
            job.Cuts.Add(rest);
            if (int.TryParse(param, NumberStyles.None, CultureInfo.InvariantCulture, out int every))
            {
                if (every is < 1 or > 9999) Problem($"Zeile {_line}: Schnitt nach {every} Etiketten außerhalb von 1 … 9999");
                else if (job.CutEvery is not null) Problem($"Zeile {_line}: zweites C n im Auftrag");
                else job.CutEvery = every;
            }
            else if (param == "e") job.CutAtEnd = true;
            else if (param is not ("s" or "p" or "sp")) Problem($"Zeile {_line}: Schnitt „{param}“ unbekannt");
            foreach (string displacement in tokens.Skip(1))
                if (!IsNumber(displacement)) Problem($"Zeile {_line}: Versatz „{displacement}“ von C ist keine Zahl");
        }

        /// <summary>Handbuch 4.13: <c>P [Versatz]</c> – Spenden, nach <c>S</c>.</summary>
        private void Peel(string rest)
        {
            var job = _job!;
            if (job.HeightMm is null) Problem($"Zeile {_line}: P vor S");
            if (rest.Length > 0 && !IsNumber(rest)) Problem($"Zeile {_line}: Versatz „{rest}“ von P ist keine Zahl");
            job.PeelOff = true;
        }

        /// <summary>
        /// Handbuch 4.9 (Bildfeld): wahlweise ein Feldname, dann Lage x und y, Drehung, wahlweise Vergrößerung und Zusätze,
        /// zuletzt nach einem Semikolon der Bildname; setzt ein geladenes Bild mit der linken oberen Ecke an
        /// (x, y). Nachgebildet: Drehung 0 und ganzzahlige Vergrößerung 1 … 10.
        /// </summary>
        private void Image(string rest)
        {
            var job = _job!;
            string body = rest;
            if (body.StartsWith(':'))
            {
                int fieldEnd = body.IndexOf(';', StringComparison.Ordinal);
                body = fieldEnd < 0 ? "" : body[(fieldEnd + 1)..];
            }
            int nameStart = body.LastIndexOf(';');
            if (nameStart < 0)
            {
                Problem($"Zeile {_line}: I ohne Bildname („{rest}“)");
                return;
            }
            string name = body[(nameStart + 1)..].Trim();
            var tokens = body[..nameStart].Split(',', StringSplitOptions.TrimEntries);
            if (tokens.Length < 3 || !IsNumber(tokens[0]) || !IsNumber(tokens[1]) || !IsNumber(tokens[2]))
            {
                Problem($"Zeile {_line}: I braucht x, y und Drehung („{rest}“)");
                return;
            }
            if (Number(tokens[2]) != 0) Problem($"Zeile {_line}: Drehung {tokens[2]} des Bildes wird nicht nachgebildet");
            int scaleX = 1, scaleY = 1;
            if (tokens.Length > 3) scaleX = Magnification(tokens[3]);
            if (tokens.Length > 4) scaleY = Magnification(tokens[4]);
            if (tokens.Length > 5) Problem($"Zeile {_line}: Zusätze von I („{string.Join(',', tokens.Skip(5))}“) werden nicht nachgebildet");
            if (name.Length > MaxNameLength) Problem($"Zeile {_line}: Bildname „{name}“ länger als {MaxNameLength} Zeichen");
            if (job.Canvas is null)
            {
                Problem($"Zeile {_line}: I vor S");
                return;
            }
            int x = Dots(job.OriginXMm + Mm(tokens[0]));
            int y = Dots(job.OriginYMm + Mm(tokens[1]));
            job.Placements.Add(new JscriptReferencePlacement(name, x, y));
            if (!_memory.TryGetValue(name, out var image))
            {
                Problem($"Zeile {_line}: Bild „{name}“ gesetzt, aber nie geladen (bzw. schon gelöscht)");
                return;
            }
            var canvas = job.Canvas;
            int right = x + image.Width * scaleX, bottom = y + image.Height * scaleY;
            if (x < 0 || y < 0 || right > canvas.Width || bottom > canvas.Height)
                Problem($"Bild „{name}“ ({x}, {y}) … ({right}, {bottom}) reicht über das Etikett {canvas.Width} × {canvas.Height} (wd/ho) hinaus");
            for (int py = 0; py < image.Height; py++)
                for (int px = 0; px < image.Width; px++)
                {
                    if (!image.Pixels[px, py]) continue;
                    for (int sy = 0; sy < scaleY; sy++)
                        for (int sx = 0; sx < scaleX; sx++)
                            canvas[x + px * scaleX + sx, y + py * scaleY + sy] = true;
                }
        }

        /// <summary>
        /// Handbuch 4.1: <c>A n</c> beendet die Beschreibung und druckt n Etiketten. <c>A</c> ohne Zahl druckt ohne Ende,
        /// die übrigen Formen (<c>[NOPRINT]</c>, <c>[?]</c> …) drucken nicht bzw. fragen – beides kommt in 0.3 nicht vor.
        /// </summary>
        private void Amount(string rest)
        {
            var job = _job!;
            if (rest.Length == 0) Problem($"Zeile {_line}: A ohne Zahl (ohne Ende drucken)");
            else if (!long.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out long amount) || amount < 1)
                Problem($"Zeile {_line}: Menge „{rest}“ wird nicht nachgebildet");
            else job.Amount = amount;
            if (job.HeightMm is null) Problem($"Zeile {_line}: Auftrag ohne S");
            if (job.Canvas is { } canvas)
            {
                // Handbuch 4.12: N negativ, M gespiegelt, R um 180° gedreht – wirken auf das ganze Etikett
                if (job.Options.Contains("N")) canvas = canvas.Inverted();
                if (job.Options.Contains("M")) canvas = canvas.Mirrored();
                if (job.Options.Contains("R")) canvas = canvas.Rotated180();
                job.Canvas = canvas;
            }
            _job = null;
            _previous = null;
        }

        private void Finish()
        {
            if (_job is not null) Problem("Datenende: Auftrag ohne A");
            if (Result.Jobs.Count == 0) Problem("Datenende: kein Auftrag (J … A)");
            // Handbuch 4.3: C e schneidet am Ende des Auftrags; nach Spezifikation 0.3 §7 C2 nur im letzten Auftrag des Stroms
            foreach (var job in Result.Jobs.Take(Result.Jobs.Count - 1).Where(j => j.CutAtEnd))
                Problem($"Auftrag {job.Index}: C e außerhalb des letzten Auftrags");
            Result.LoadedAtEnd.AddRange(_memory.Keys.Order(StringComparer.Ordinal));
        }

        private int Magnification(string token)
        {
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value is >= 1 and <= 10) return value;
            Problem($"Zeile {_line}: Vergrößerung „{token}“ außerhalb von 1 … 10");
            return 1;
        }

        /// <summary>Ein Maß in mm (bei <c>m i</c> aus Zoll umgerechnet).</summary>
        private double Mm(string token) => Number(token) * (Result.Unit == "i" ? 25.4 : 1);

        /// <summary>mm → Punkte nach Spezifikation 0.3 §4.6 für cab: <c>mm · dpi / 25,4</c>, kaufmännisch gerundet.</summary>
        private int Dots(double mm) => (int)Math.Round(mm * dpi / 25.4, MidpointRounding.AwayFromZero);

        private void Problem(string text) => Result.Problems.Add(text);
    }

    private static bool IsNumber(string token) => NumberPattern().IsMatch(token);

    private static double Number(string token) => double.Parse(token, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static string Printable(byte b) => b is >= 0x21 and <= 0x7E ? ((char)b).ToString() : $"{b:X2}h";

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..60] + "…";
}
