// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Unabhängiger Prüf-Leser für DPL (Spezifikation 0.3 §4.7, §7 C7a). Geschrieben nur nach öffentlichen Unterlagen und nach
/// §4/§4.7 der Spezifikation; ohne Code von Plakette und ohne Blick in den Erzeuger:
/// <b>„E-Class DPL Programmer's Manual“, Datamax</b> (Seitenzahlen des Handbuchs im Kommentar je Befehl; die aktuelle
/// „DPL Command Reference“ von Honeywell war beim Bau nicht frei abrufbar), dazu „Programmer's Reference Manual for DGL,
/// a Datamax DPL Printer Protocol Interpreter“, Printronix 2016 (Abschnitt „Print Area“), und für das Bild das
/// öffentliche Windows-BMP-Format (BITMAPFILEHEADER, BITMAPINFOHEADER).
/// </summary>
/// <remarks>
/// <para>Ausgewertet: <c>&lt;SOH&gt;D</c>, <c>&lt;STX&gt;e</c>/<c>r</c>/<c>c</c>/<c>m</c>/<c>n</c>/<c>I</c>/<c>L</c> und
/// in der Etikettformatierung <c>D</c>, <c>H</c>, <c>Q</c>, <c>m</c>, <c>n</c>, <c>E</c> und Bild-Datensätze
/// (<c>b</c> = <c>Y</c>). Alles andere ist ein Problem.</para>
/// <para>Ursprung: links unten am Etikett, Zeilen zählen nach oben („Print Area“ im DGL-Handbuch; „The bottom left corner
/// of the object is the pivot point“, Record Structure). Ein Bild-Datensatz legt die linke untere Ecke des Bildes auf
/// (Spalte, Zeile). Einheiten: 1/100 Zoll, nach <c>m</c> 1/10 mm (m/n, S. 46; Tabelle 8-12) – umgerechnet mit dpi/100
/// bzw. den Punkten je mm aus Spezifikation §4.6 (8/12/24). Die Etikettengröße sendet DPL nicht; sie kommt aus
/// <see cref="LegacyReaderOptions"/>.</para>
/// <para>Bild <c>&lt;STX&gt;I</c> (S. 15): Format <c>B</c> = „.BMP 8-bit format (image flipped)“ – der Leser liest das BMP
/// wie jeder BMP-Leser (positive Höhe: unterste Zeile zuerst); <c>b</c> = „as received“ ergibt das Bild auf dem Kopf (DGL:
/// „the image will be printed upside-down“). Das Bit wählt den Eintrag der Farbtabelle; schwarz ist der Eintrag
/// (0, 0, 0). Die Auflösung im BMP-Kopf wertet das Handbuch nicht aus – sie steht nur als Hinweis da.</para>
/// </remarks>
internal static class DplReferenceReader
{
    private const byte Soh = 0x01, Stx = 0x02, Cr = 0x0D, Lf = 0x0A;

    /// <summary>Liest einen DPL-Auftrag.</summary>
    public static LegacyReferenceJob Read(byte[] data, LegacyReaderOptions options)
    {
        var job = new LegacyReferenceJob();
        var images = new Dictionary<string, bool[,]>(StringComparer.Ordinal);
        bool immediateOff = false, metric = false;
        LegacyMedia media = LegacyMedia.NotSent;
        int? continuous = null;
        int i = 0;
        while (i < data.Length)
        {
            byte b = data[i];
            if (b is Cr or Lf)
            {
                i++;
                continue;
            }
            if (b == Soh && i + 1 < data.Length)
            {
                // <SOH>D (S. 8): Immediate Commands abschalten – vor dem Laden von Bildern und Schriften
                if (data[i + 1] == (byte)'D') immediateOff = true;
                else job.Problems.Add("Unbekannter Immediate-Befehl <SOH>" + (char)data[i + 1]);
                i += 2;
                continue;
            }
            if (b != Stx || i + 1 >= data.Length)
            {
                job.Problems.Add("Byte außerhalb eines Befehls: " + LegacyBits.Show(data.AsSpan(i)));
                break;
            }
            char command = (char)data[i + 1];
            i += 2;
            switch (command)
            {
                case 'e':
                    // <STX>e (S. 14): Durchlichtsensor für Lücke/Stanzung
                    media = LegacyMedia.Gap;
                    break;
                case 'r':
                    // <STX>r (S. 19): Reflexsensor (Marke)
                    media = LegacyMedia.BlackMark;
                    break;
                case 'c':
                    // <STX>cnnnn (S. 13): Länge bei Endlosmaterial, 4 Ziffern in 1/100 Zoll bzw. 1/10 mm
                    continuous = Digits(data, ref i, 4, job, "<STX>c");
                    media = LegacyMedia.Continuous;
                    break;
                case 'm':
                    metric = true;
                    break;
                case 'n':
                    metric = false;
                    break;
                case 'I':
                    i = Image(data, i, job, images, immediateOff, options);
                    break;
                case 'L':
                    i = Format(data, i, job, options, images, ref metric, media, continuous);
                    break;
                default:
                    job.Problems.Add("Unbekannter oder vom Leser nicht ausgewerteter Befehl <STX>" + command);
                    break;
            }
        }
        if (job.Labels.Count == 0) job.Problems.Add("Kein Etikett (<STX>L … E)");
        if (media == LegacyMedia.NotSent) job.Notes.Add("Kein <STX>e/r/c: es gilt der Sensor des Druckers");
        return job;
    }

    private static int? Digits(byte[] data, ref int i, int count, LegacyReferenceJob job, string what)
    {
        if (i + count > data.Length)
        {
            job.Problems.Add(what + ": zu wenige Ziffern");
            i = data.Length;
            return null;
        }
        var value = LegacyBits.Number(Encoding.ASCII.GetString(data, i, count));
        if (value is null) job.Problems.Add(what + ": keine " + count.ToString(CultureInfo.InvariantCulture) + " Ziffern");
        i += count;
        return value;
    }

    /// <summary>
    /// <c>&lt;STX&gt;Iabfnn…n&lt;CR&gt;data</c> (S. 15): a Speichermodul, b optional „A“ = ASCII-Hex (fehlt: 8 Bit),
    /// f Format, Name bis 16 Zeichen, CR, dann die Bilddaten. „If any of the 8-bit input formats are to be used, it is
    /// necessary to disable the Immediate Command interpreter by executing an &lt;SOH&gt;D command“.
    /// </summary>
    private static int Image(byte[] data, int i, LegacyReferenceJob job, Dictionary<string, bool[,]> images, bool immediateOff, LegacyReaderOptions options)
    {
        int cr = Array.IndexOf(data, Cr, i);
        if (cr < 0 || cr - i < 2)
        {
            job.Problems.Add("<STX>I: Kopf ohne CR");
            return data.Length;
        }
        string head = Encoding.ASCII.GetString(data, i, cr - i);
        char module = head[0];
        bool ascii = head[1] == 'A' && head.Length >= 3 && head[2] is 'B' or 'b' or 'F' or 'I' or 'i' or 'P' or 'p' or 'R';
        char format = ascii ? head[2] : head[1];
        string name = head[(ascii ? 3 : 2)..];
        if (module is not ('A' or 'B' or 'C'))
            job.Notes.Add($"<STX>I: Speichermodul „{module}“ – das E-Class-Handbuch nennt A, B oder C (Anhang J); andere Geräte haben weitere Module");
        if (name.Length is 0 or > 16) job.Problems.Add($"<STX>I: Name „{name}“ hat nicht 1 … 16 Zeichen");
        if (ascii) job.Problems.Add("<STX>I: ASCII-Hex-Bilder wertet der Leser nicht aus");
        if (format is not ('B' or 'b'))
        {
            job.Problems.Add($"<STX>I: Format „{format}“ wertet der Leser nicht aus (nur BMP)");
            return data.Length;
        }
        // Ohne <SOH>D: nach dem E-Class-Handbuch ein Problem; mit der Lesart des DGL-Handbuchs (<SOH>D veraltet,
        // LegacyReaderOptions.DplSohRequired = false) nur ein Hinweis
        if (!ascii && !immediateOff)
        {
            const string Missing = "<STX>I mit 8-Bit-Daten ohne vorheriges <SOH>D (S. 15; S. 8: Bilddaten können Bytefolgen enthalten, die der Drucker als Immediate Command liest)";
            if (options.DplSohRequired) job.Problems.Add(Missing);
            else job.Notes.Add(Missing + " – mit der Lesart des DGL-Handbuchs (<SOH>D veraltet) nur ein Hinweis");
        }
        int start = cr + 1;
        var image = Bmp(data, start, job, out int size);
        if (image is null) return data.Length;
        if (format == 'b') image = FlipVertical(image);
        images[name] = image;
        if (ContainsSoh(data.AsSpan(start, size))) job.Notes.Add("Die Bilddaten enthalten das Byte 01h (SOH)");
        return start + size;
    }

    private static bool ContainsSoh(ReadOnlySpan<byte> bytes) => bytes.IndexOf(Soh) >= 0;

    /// <summary>
    /// Ein Windows-BMP mit 1 Bit je Punkt, unkomprimiert: Dateikopf „BM“, Dateigröße, Versatz der Bilddaten; Infokopf 40
    /// Bytes mit Breite, Höhe (positiv = unterste Zeile zuerst), 1 Ebene, 1 Bit, Kompression 0, Auflösung, Farbtabelle mit
    /// 2 Einträgen (B, G, R, 0); Zeilen auf 4 Byte aufgefüllt. Die Dateigröße im Kopf sagt, wie viele Bytes zum Bild gehören.
    /// </summary>
    private static bool[,]? Bmp(byte[] data, int start, LegacyReferenceJob job, out int size)
    {
        size = 0;
        var span = data.AsSpan(start);
        if (span.Length < 62 || span[0] != (byte)'B' || span[1] != (byte)'M')
        {
            job.Problems.Add("BMP: kein Dateikopf „BM“");
            return null;
        }
        size = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[2..]);
        int offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[10..]);
        int infoSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[14..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(span[18..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(span[22..]);
        int planes = BinaryPrimitives.ReadUInt16LittleEndian(span[26..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(span[28..]);
        int compression = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[30..]);
        int imageSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[34..]);
        int xppm = BinaryPrimitives.ReadInt32LittleEndian(span[38..]);
        int yppm = BinaryPrimitives.ReadInt32LittleEndian(span[42..]);
        int colours = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[46..]);
        if (infoSize != 40 || planes != 1 || bits != 1 || compression != 0 || width <= 0 || height <= 0)
        {
            job.Problems.Add($"BMP: erwartet Infokopf 40, 1 Ebene, 1 Bit, unkomprimiert, positive Maße – gelesen {infoSize}, {planes}, {bits}, {compression}, {width}×{height}");
            return null;
        }
        int stride = (width + 31) / 32 * 4;
        if (offset != 14 + 40 + 8) job.Problems.Add($"BMP: Bilddaten bei {offset} statt nach der Farbtabelle (62)");
        if (size != offset + stride * height) job.Problems.Add($"BMP: Dateigröße {size} passt nicht zu {width}×{height} (erwartet {offset + stride * height})");
        if (imageSize != 0 && imageSize != stride * height) job.Problems.Add($"BMP: Bildgröße {imageSize} statt {stride * height}");
        if (colours is not (0 or 2)) job.Problems.Add($"BMP: {colours} Farben in der Tabelle statt 2");
        if (span.Length < size || span.Length < offset + stride * height)
        {
            job.Problems.Add("BMP: Daten kürzer als angekündigt");
            return null;
        }
        var black = new bool[2];
        for (int c = 0; c < 2; c++)
        {
            var entry = span.Slice(54 + 4 * c, 3);
            bool isBlack = entry[0] == 0 && entry[1] == 0 && entry[2] == 0;
            bool isWhite = entry[0] == 0xFF && entry[1] == 0xFF && entry[2] == 0xFF;
            if (!isBlack && !isWhite) job.Problems.Add($"BMP: Farbe {c} ist weder schwarz noch weiß");
            black[c] = isBlack;
        }
        job.Notes.Add($"BMP-Auflösung {xppm} × {yppm} Punkte je Meter (≈ {Math.Round(xppm * 0.0254)} dpi) – das Handbuch sagt nicht, dass der Drucker sie auswertet");
        var image = new bool[height, width];
        for (int row = 0; row < height; row++)
        {
            // positive Höhe: die erste Zeile der Datei ist die unterste des Bildes
            var line = span.Slice(offset + row * stride, stride);
            int y = height - 1 - row;
            for (int x = 0; x < width; x++)
                image[y, x] = black[(line[x / 8] >> (7 - x % 8)) & 1];
        }
        return image;
    }

    private static bool[,] FlipVertical(bool[,] image)
    {
        int h = image.GetLength(0), w = image.GetLength(1);
        var result = new bool[h, w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                result[h - 1 - y, x] = image[y, x];
        return result;
    }

    /// <summary>
    /// <c>&lt;STX&gt;L</c> (S. 17): Etikettformatierung bis <c>E</c> (S. 42), jede Zeile mit CR. Ausgewertet: <c>Dwh</c>
    /// (S. 42, w 1–2, h 1–3, Standard D22), <c>Hnn</c> (S. 45, 00 … 30), <c>Qnnnnn</c> (S. 47), <c>m</c>/<c>n</c> (S. 46) und
    /// Bild-Datensätze (Tabelle 8-11, S. 66).
    /// </summary>
    private static int Format(byte[] data, int i, LegacyReferenceJob job, LegacyReaderOptions options, Dictionary<string, bool[,]> images,
        ref bool metric, LegacyMedia media, int? continuous)
    {
        if (i < data.Length && data[i] == Cr) i++;
        if (options.MediaWidthDots is not { } width || options.MediaLengthDots is not { } length)
        {
            job.Problems.Add("DPL sendet keine Etikettengröße – der Leser braucht sie in den Optionen");
            return data.Length;
        }
        var canvas = new LegacyCanvas(width, length, job.Problems);
        int dotWidth = 2, dotHeight = 2, quantity = 1;
        bool sawD = false;
        int? heat = null;
        while (i < data.Length)
        {
            int cr = Array.IndexOf(data, Cr, i);
            if (cr < 0)
            {
                job.Problems.Add("Etikettformatierung: Zeile ohne CR: " + LegacyBits.Show(data.AsSpan(i)));
                return data.Length;
            }
            string line = Encoding.ASCII.GetString(data, i, cr - i);
            i = cr + 1;
            if (line.Length == 0) continue;
            switch (line[0])
            {
                case 'E' when line.Length == 1:
                    if (!sawD) job.Problems.Add("Kein D: es gilt D22 (S. 42) – jeder Bildpunkt wird 2 × 2 Punkte groß");
                    if (heat is null) job.Notes.Add("Kein H: es gilt die Wärme des Druckers (Standard 10)");
                    job.Labels.Add(new LegacyReferenceLabel
                    {
                        Dots = canvas.Snapshot(),
                        Quantity = quantity,
                        Media = media,
                        Darkness = heat,
                        ContinuousLength = continuous,
                    });
                    return i;
                case 'D' when line.Length == 3:
                    sawD = true;
                    dotWidth = line[1] - '0';
                    dotHeight = line[2] - '0';
                    if (dotWidth is not (1 or 2) || dotHeight is not (1 or 2 or 3)) job.Problems.Add($"D: „{line}“ außerhalb w 1–2, h 1–3");
                    continue;
                case 'H':
                    heat = LegacyBits.Number(line[1..]);
                    if (line.Length != 3 || heat is null or > 30) job.Problems.Add($"H: „{line}“ – erwartet zwei Ziffern 00 … 30");
                    continue;
                case 'Q':
                    var q = LegacyBits.Number(line[1..]);
                    if (q is null || line.Length is < 2 or > 6 || q < 1) job.Problems.Add($"Q: „{line}“ – erwartet 1 … 5 Ziffern, mindestens 1");
                    else quantity = q.Value;
                    continue;
                case 'm' when line.Length == 1:
                    metric = true;
                    continue;
                case 'n' when line.Length == 1:
                    metric = false;
                    continue;
            }
            if (line.Length >= 15 && line[0] is >= '1' and <= '4' && line[1] == 'Y')
            {
                Record(line, job, options, images, canvas, metric, dotWidth, dotHeight);
                continue;
            }
            job.Problems.Add("Etikettformatierung: unbekannter oder vom Leser nicht ausgewerteter Befehl „" + (line.Length > 40 ? line[..40] + "…" : line) + "“");
        }
        job.Problems.Add("Etikettformatierung ohne E");
        return data.Length;
    }

    /// <summary>
    /// Bild-Datensatz (Tabelle 8-11, S. 66): a = 1 (Bilder nur in Drehung 1), b = Y, c/d Breiten-/Höhenfaktor 1 … 9, A … O,
    /// eee = 000, ffff Zeile, gggg Spalte (0000 … 9999), dann der Name des Bildes.
    /// </summary>
    private static void Record(string line, LegacyReferenceJob job, LegacyReaderOptions options, Dictionary<string, bool[,]> images, LegacyCanvas canvas,
        bool metric, int dotWidth, int dotHeight)
    {
        if (line[0] != '1') job.Problems.Add($"Bild-Datensatz „{line}“: Bilder nur in Drehung 1");
        int cw = Factor(line[2]), ch = Factor(line[3]);
        if (cw == 0 || ch == 0) job.Problems.Add($"Bild-Datensatz „{line}“: Faktor außerhalb 1 … 9, A … O");
        if (line[4..7] != "000") job.Problems.Add($"Bild-Datensatz „{line}“: eee muss 000 sein");
        var row = LegacyBits.Number(line[7..11]);
        var column = LegacyBits.Number(line[11..15]);
        string name = line[15..];
        if (row is null || column is null)
        {
            job.Problems.Add($"Bild-Datensatz „{line}“: Zeile/Spalte keine 4 Ziffern");
            return;
        }
        if (!images.TryGetValue(name, out var image))
        {
            job.Problems.Add($"Bild-Datensatz: Bild „{name}“ wurde nicht geladen");
            return;
        }
        int sx = dotWidth * Math.Max(1, cw), sy = dotHeight * Math.Max(1, ch);
        var scaled = new bool[image.GetLength(0) * sy, image.GetLength(1) * sx];
        for (int y = 0; y < scaled.GetLength(0); y++)
            for (int x = 0; x < scaled.GetLength(1); x++)
                scaled[y, x] = image[y / sy, x / sx];
        int left = Dots(column.Value, metric, options.Dpi);
        int bottom = Dots(row.Value, metric, options.Dpi);
        int top = canvas.Height - bottom - scaled.GetLength(0);
        canvas.Put(scaled, left, top, LegacyCanvas.Mode.Or, "Bild " + name);
    }

    private static int Factor(char c) => c switch
    {
        >= '1' and <= '9' => c - '0',
        >= 'A' and <= 'O' => c - 'A' + 10,
        _ => 0,
    };

    /// <summary>1/100 Zoll bzw. 1/10 mm in Punkten (Spezifikation §4.6: DPL rechnet mit 8/12/24 Punkten je mm).</summary>
    private static int Dots(int value, bool metric, int dpi)
    {
        if (!metric) return (int)Math.Round(value * dpi / 100.0, MidpointRounding.AwayFromZero);
        int perMm = dpi switch { 203 => 8, 300 => 12, 600 => 24, _ => (int)Math.Round(dpi / 25.4) };
        return (int)Math.Round(value * perMm / 10.0, MidpointRounding.AwayFromZero);
    }
}
