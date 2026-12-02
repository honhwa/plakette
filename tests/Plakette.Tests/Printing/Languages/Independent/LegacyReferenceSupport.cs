// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>Wie die Sprache das Etikettenmaterial erkennt (Lücke, Marke, endlos), soweit die Bytes es sagen.</summary>
internal enum LegacyMedia
{
    /// <summary>Die Bytes sagen nichts über das Material; es gilt die Einstellung des Druckers.</summary>
    NotSent,

    /// <summary>Lücke bzw. Stanzung (Durchlichtsensor).</summary>
    Gap,

    /// <summary>Schwarze Marke auf der Rückseite (Reflexsensor).</summary>
    BlackMark,

    /// <summary>Endlosmaterial.</summary>
    Continuous,
}

/// <summary>Das SATO-Modell, dessen Bereiche der SBPL-Leser prüft (die Referenz nennt Bereiche je Modell).</summary>
internal enum LegacySbplModel
{
    /// <summary>CL4NX: <c>&lt;CS&gt;</c> 2 … 10 / 2 … 8 / 2 … 6 Zoll/s bei 203/305/609 dpi.</summary>
    Cl4nx,

    /// <summary>CL4NX Plus: <c>&lt;CS&gt;</c> 2 … 14 / 2 … 14 / 2 … 6 Zoll/s bei 203/305/609 dpi.</summary>
    Cl4nxPlus,
}

/// <summary>
/// Was ein Prüf-Leser über die Druckumgebung wissen muss, das die Bytes nicht enthalten: die Auflösung des Druckkopfs, –
/// nur für Sprachen, die keine Etikettengröße senden (DPL) – die Größe des eingelegten Etiketts in Punkten, und die
/// Lesart in den Punkten, die die Quellen offenlassen (Modell bei SBPL, <c>&lt;SOH&gt;D</c> bei DPL). Die Vorgaben sind
/// die strenge Lesart; eine andere wählt nur der Koordinator bzw. C7b (Spezifikation 0.3 §7 C7b: „die Querprüfung hält die
/// Lesart fest“).
/// </summary>
/// <param name="Dpi">Auflösung des Druckkopfs (203, 300 oder 600).</param>
/// <param name="MediaWidthDots">Breite des Etiketts in Punkten, wenn die Sprache sie nicht sendet.</param>
/// <param name="MediaLengthDots">Länge des Etiketts in Punkten, wenn die Sprache sie nicht sendet.</param>
/// <param name="SbplModel">Modell, dessen Bereiche der SBPL-Leser prüft (Vorgabe CL4NX).</param>
/// <param name="DplSohRequired">
/// true (Vorgabe): ein 8-Bit-Bild ohne vorheriges <c>&lt;SOH&gt;D</c> ist ein Problem (E-Class, S. 15); false: nur ein
/// Hinweis (das DGL-Handbuch nennt <c>&lt;SOH&gt;D</c> veraltet).
/// </param>
/// <param name="SbplStartPointZero">
/// false (Vorgabe): <c>&lt;H&gt;</c>/<c>&lt;V&gt;</c> 0 liegen unter dem Bereich ab 1 (Referenz S. 34/36, Fremdkopie) und
/// sind ein Problem; true: 0 ist der Startpunkt selbst, nur ein Hinweis (Ausgabe von Plakette, von SATO nicht frei belegt;
/// C7b, Hardware-Prüfplan §14).
/// </param>
/// <param name="SbplLineWidthOne">
/// false (Vorgabe): <c>&lt;FW&gt;</c> mit Linienbreite 01 liegt unter dem Bereich 02 … 99 (S. 46, Fremdkopie) und ist ein
/// Problem; true: Breite 1 zeichnet einen Punkt, nur ein Hinweis (wie <paramref name="SbplStartPointZero"/>).
/// </param>
internal sealed record LegacyReaderOptions(int Dpi, int? MediaWidthDots = null, int? MediaLengthDots = null,
    LegacySbplModel SbplModel = LegacySbplModel.Cl4nx, bool DplSohRequired = true, bool SbplStartPointZero = false,
    bool SbplLineWidthOne = false);

/// <summary>
/// Ein gedrucktes Format: das Punktbild, wie es die Sprache laut Handbuch zeichnet, und die Kopfwerte als rohe Werte der
/// Sprache (keine Umrechnung in Plakette-Einheiten – die rechnet der Test von Hand).
/// </summary>
internal sealed class LegacyReferenceLabel
{
    /// <summary>Das Punktbild [y, x]; <c>true</c> = schwarz. Zeile 0 ist die Zeile am Ursprung der Sprache.</summary>
    public required bool[,] Dots { get; init; }

    /// <summary>Breite in Punkten.</summary>
    public int Width => Dots.GetLength(1);

    /// <summary>Länge in Punkten.</summary>
    public int Height => Dots.GetLength(0);

    /// <summary>Zahl der Etiketten, die dieses Format ergibt (Sätze × Kopien).</summary>
    public int Quantity { get; set; }

    /// <summary>Materialart laut Bytes.</summary>
    public LegacyMedia Media { get; set; }

    /// <summary>Lücke bzw. Höhe der Marke in Punkten (bei TSPL umgerechnet, Rohwert in <see cref="GapText"/>); null = nicht gesendet.</summary>
    public int? GapDots { get; set; }

    /// <summary>Lücke bzw. Marke so, wie die Sprache sie schreibt (z. B. „3 mm“), für Sprachen mit Maßeinheiten.</summary>
    public string? GapText { get; set; }

    /// <summary>Schwärzung bzw. Wärme als roher Wert der Sprache; null = nicht gesendet.</summary>
    public int? Darkness { get; set; }

    /// <summary>Geschwindigkeit als roher Wert der Sprache; null = nicht gesendet (bei TSPL auch: halbe Stufe, siehe <see cref="SpeedIps"/>).</summary>
    public int? Speed { get; set; }

    /// <summary>
    /// Geschwindigkeit in Zoll/s mit Nachkommastellen für Sprachen mit halben Stufen (TSPL <c>SPEED 1.5</c>, S. 13);
    /// null = nicht gesendet oder Sprache ohne halbe Stufen.
    /// </summary>
    public decimal? SpeedIps { get; set; }

    /// <summary>Länge bei Endlosmaterial als roher Wert der Sprache (DPL <c>&lt;STX&gt;c</c>); null = nicht gesendet.</summary>
    public int? ContinuousLength { get; set; }

    /// <summary>
    /// Nach dem Druck bis zur nächsten Lücke bzw. Marke vorschieben (CPCL <c>FORM</c>, 9.6: sucht bis zur Strecke aus
    /// <c>SETFF</c>); false = nicht gesendet.
    /// </summary>
    public bool FeedToMark { get; set; }
}

/// <summary>Ergebnis eines Prüf-Lesers: die gedruckten Formate, Verstöße gegen das Handbuch und Annahmen.</summary>
internal sealed class LegacyReferenceJob
{
    /// <summary>Die Formate in der Reihenfolge des Drucks.</summary>
    public List<LegacyReferenceLabel> Labels { get; } = [];

    /// <summary>
    /// Was das Handbuch verbietet, offen lässt oder nicht beschreibt (unbekannte Befehle, Bereichsüberschreitungen, fehlende
    /// Pflichtbefehle) – Plakette darf so etwas nicht senden. Die Tests verlangen eine leere Liste.
    /// </summary>
    public List<string> Problems { get; } = [];

    /// <summary>
    /// Annahmen, die keine Fehler sind: Werte, die die Bytes nicht setzen und für die die Einstellung des Druckers gilt
    /// (z. B. Druckrichtung, Sensor). Sie stehen in der Abnahmeliste, die Tests prüfen sie nicht. Jeder Hinweis steht nur
    /// einmal da.
    /// </summary>
    public SortedSet<string> Notes { get; } = new(StringComparer.Ordinal);

    /// <summary>Probleme und Hinweise lesbar für Testmeldungen.</summary>
    public override string ToString() =>
        "Probleme: " + (Problems.Count == 0 ? "keine" : string.Join(" | ", Problems)) + "; Hinweise: " + (Notes.Count == 0 ? "keine" : string.Join(" | ", Notes));
}

/// <summary>
/// Eigene Zeichenfläche der Prüf-Leser (Spezifikation 0.3 §4.7 Nr. 2): ein <c>bool[,]</c> mit Bereichsprüfung. Was außerhalb
/// liegt, wird nicht gezeichnet, sondern als Problem gemeldet (die Sprachen schneiden laut Handbuch ab oder sagen nichts).
/// </summary>
internal sealed class LegacyCanvas
{
    private readonly List<string> _problems;

    /// <summary>Eine weiße Fläche <paramref name="width"/> × <paramref name="height"/>.</summary>
    public LegacyCanvas(int width, int height, List<string> problems)
    {
        Dots = new bool[Math.Max(0, height), Math.Max(0, width)];
        _problems = problems;
    }

    /// <summary>Das Punktbild [y, x].</summary>
    public bool[,] Dots { get; private set; }

    /// <summary>Breite in Punkten.</summary>
    public int Width => Dots.GetLength(1);

    /// <summary>Höhe in Punkten.</summary>
    public int Height => Dots.GetLength(0);

    /// <summary>
    /// Füllt das Rechteck (<paramref name="x"/>, <paramref name="y"/>, <paramref name="width"/> × <paramref name="height"/>)
    /// mit <paramref name="value"/>; ein Teil außerhalb der Fläche ist ein Problem mit <paramref name="what"/>.
    /// </summary>
    public void Fill(int x, int y, int width, int height, bool value, string what)
    {
        if (width <= 0 || height <= 0) return;
        if (x < 0 || y < 0 || (long)x + width > Width || (long)y + height > Height)
            _problems.Add($"{what}: ({x},{y}) {width}×{height} liegt außerhalb des Etiketts {Width}×{Height}");
        for (int yy = Math.Max(0, y); yy < Math.Min(Height, (long)y + height); yy++)
            for (int xx = Math.Max(0, x); xx < Math.Min(Width, (long)x + width); xx++)
                Dots[yy, xx] = value;
    }

    /// <summary>Wie ein Bildpunkt auf die Fläche wirkt.</summary>
    public enum Mode
    {
        /// <summary>Schwarz und Weiß des Bildes ersetzen die Fläche.</summary>
        Overwrite,

        /// <summary>Nur schwarze Punkte des Bildes werden gesetzt.</summary>
        Or,

        /// <summary>Schwarze Punkte des Bildes kehren die Fläche um.</summary>
        Xor,
    }

    /// <summary>
    /// Legt das Bild <paramref name="image"/> ([y, x], <c>true</c> = schwarz) mit der linken oberen Ecke auf
    /// (<paramref name="x"/>, <paramref name="y"/>). Schwarze Punkte außerhalb der Fläche sind ein Problem; weiße Ränder
    /// außerhalb (z. B. aufgefüllte Bytes) nicht.
    /// </summary>
    public void Put(bool[,] image, int x, int y, Mode mode, string what)
    {
        int outside = 0;
        for (int iy = 0; iy < image.GetLength(0); iy++)
            for (int ix = 0; ix < image.GetLength(1); ix++)
            {
                int cx = x + ix, cy = y + iy;
                bool black = image[iy, ix];
                bool inside = cx >= 0 && cy >= 0 && cx < Width && cy < Height;
                if (!inside)
                {
                    if (black) outside++;
                    continue;
                }
                Dots[cy, cx] = mode switch
                {
                    Mode.Overwrite => black,
                    Mode.Or => Dots[cy, cx] | black,
                    _ => Dots[cy, cx] ^ black,
                };
            }
        if (outside > 0) _problems.Add($"{what}: {outside} schwarze Punkte außerhalb des Etiketts {Width}×{Height}");
    }

    /// <summary>Dreht die Fläche um 180°.</summary>
    public void Rotate180() => Dots = LegacyBits.Rotate180(Dots);

    /// <summary>Eine Kopie des Punktbilds.</summary>
    public bool[,] Snapshot() => (bool[,])Dots.Clone();
}

/// <summary>Kleine Hilfen der Prüf-Leser für Bits, Zahlen und lesbare Ausschnitte – ohne Code von Plakette.</summary>
internal static class LegacyBits
{
    /// <summary>
    /// Ein Bild aus Bytes, Zeile für Zeile von oben, je Zeile <paramref name="bytesPerRow"/> Bytes, höchstwertiges Bit links;
    /// <paramref name="blackBit"/> sagt, welcher Bitwert schwarz druckt.
    /// </summary>
    public static bool[,] Image(ReadOnlySpan<byte> data, int bytesPerRow, int rows, bool blackBit)
    {
        var image = new bool[rows, bytesPerRow * 8];
        for (int y = 0; y < rows; y++)
            for (int b = 0; b < bytesPerRow; b++)
            {
                byte value = data[y * bytesPerRow + b];
                for (int bit = 0; bit < 8; bit++)
                    image[y, b * 8 + bit] = ((value >> (7 - bit)) & 1) == 1 == blackBit;
            }
        return image;
    }

    /// <summary>Das Bild um 180° gedreht.</summary>
    public static bool[,] Rotate180(bool[,] image)
    {
        int h = image.GetLength(0), w = image.GetLength(1);
        var result = new bool[h, w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                result[h - 1 - y, w - 1 - x] = image[y, x];
        return result;
    }

    /// <summary>Zerlegt Hex-Ziffern in Bytes; ungerade Länge oder fremde Zeichen ergeben null.</summary>
    public static byte[]? Hex(string text, bool upperOnly)
    {
        if (text.Length % 2 != 0) return null;
        var bytes = new byte[text.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
        {
            int hi = Digit(text[2 * i], upperOnly), lo = Digit(text[2 * i + 1], upperOnly);
            if (hi < 0 || lo < 0) return null;
            bytes[i] = (byte)(hi * 16 + lo);
        }
        return bytes;
    }

    private static int Digit(char c, bool upperOnly) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' when !upperOnly => c - 'a' + 10,
        _ => -1,
    };

    /// <summary>
    /// Eine ganze Zahl ohne Vorzeichen aus Ziffern (führende Nullen erlaubt); sonst null. Leerzeichen sind keine Ziffern:
    /// Wo das Handbuch keine Leerzeichen vorsieht (etwa SBPL <c>&lt;CS&gt; 4</c>, CPCL <c>CONTRAST  1</c>), ist ein
    /// Leerzeichen in einem Zahlenfeld ein Problem (§4.7 Nr. 3). Wo ein Handbuch Leerzeichen erlaubt oder überliest – TSPL:
    /// „Space – ASCII 32, characters will be ignored in the command line“ (Document Conventions) –, entfernt sie der
    /// Aufrufer selbst.
    /// </summary>
    public static int? Number(string text)
    {
        if (text.Length == 0 || text.Length > 9 || !text.All(char.IsAsciiDigit)) return null;
        return int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    /// <summary>Ein kurzer lesbarer Ausschnitt für Meldungen (Steuerzeichen als \xNN).</summary>
    public static string Show(ReadOnlySpan<byte> bytes, int max = 40)
    {
        var sb = new StringBuilder();
        foreach (byte b in bytes[..Math.Min(bytes.Length, max)])
            sb.Append(b is >= 0x20 and < 0x7F ? ((char)b).ToString() : "\\x" + b.ToString("X2", CultureInfo.InvariantCulture));
        if (bytes.Length > max) sb.Append('…');
        return sb.ToString();
    }

    /// <summary>Die Zahl schwarzer Punkte.</summary>
    public static int CountBlack(bool[,] dots)
    {
        int n = 0;
        foreach (bool d in dots) if (d) n++;
        return n;
    }
}
