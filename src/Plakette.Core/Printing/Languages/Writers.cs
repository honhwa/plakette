// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// EPL2 (öffentliche Programmieranleitung der Sprache): <c>N</c> leert den Bildspeicher, <c>q</c> Breite, <c>Q</c> Länge und
/// Lücke bzw. Schwarzmarke, <c>D</c> Schwärzung 0 … 15, <c>S</c> Geschwindigkeit, <c>LO</c> schwarzer Balken, <c>GW</c>
/// Grafik (binär, Bit 0 = schwarz), <c>P</c> Druckmenge. Befehle enden mit LF.
/// Quelle: „EPL Programming Guide“, Zebra, 14245L-003 Rev. A (12/16/13). <c>Q</c> (S. 139): Bei Schwarzmarke ist der
/// Versatz p3 „Required for black line mode operation“ – Plakette sendet 0 (Marke an der Etikettkante, wie ZPL
/// <c>^MNM</c> ohne Versatz). Das ist eine Lesart: Die Anleitung sagt zu p3 „Use only positive offset values“ und nennt 0
/// nicht ausdrücklich, ihre Beispiele schreiben den Versatz auch ohne Komma als „+p3“ hinter p2. Ob der Drucker
/// <c>,0</c> annimmt, ist am Gerät zu prüfen (Hardware-Prüfplan §14.6; Rückfall <c>+0</c> oder ein kleiner positiver
/// Versatz).
/// </summary>
internal sealed class Epl2Writer(LabelDocument document) : LanguageWriter(document)
{
    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Epl2;

    /// <inheritdoc/>
    protected override int MaxCopiesPerBlock => 65_535;

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        var setup = frame.Setup;
        int gap = Units.ToDots(LanguageDefaults.GapMm, frame.Dpi);
        // Leere Zeile zuerst: beendet einen halb empfangenen Befehl des vorigen Auftrags
        output.Ascii("\nN\n");
        output.Line($"q{frame.Width}\n");
        output.Ascii(setup.Media switch
        {
            MediaType.Continuous => FormattableString.Invariant($"Q{frame.Height},0\n"),
            MediaType.BlackMark => FormattableString.Invariant($"Q{frame.Height},B{gap},0\n"),
            _ => FormattableString.Invariant($"Q{frame.Height},{gap}\n"),
        });
        if (setup.Darkness is { } darkness) output.Line($"D{LanguageDefaults.Scale(darkness, 30, 15)}\n");
        if (setup.SpeedIps is { } speed) output.Line($"S{Math.Clamp(speed, 1, 6)}\n");
        foreach (var element in elements)
        {
            switch (element)
            {
                case BarElement bar:
                    output.Line($"LO{bar.X},{bar.Y},{bar.Width},{bar.Height}\n");
                    break;
                case GraphicElement graphic:
                    output.Line($"GW{graphic.X},{graphic.Y},{graphic.Bitmap.RowBytes},{graphic.Bitmap.Height},");
                    output.Append(graphic.Bitmap.InvertedBits());
                    output.Ascii("\n");
                    break;
            }
        }
        output.Line($"P{copies}\n");
    }
}

/// <summary>
/// CPCL (öffentliche Programmieranleitung der Sprache): Kopf <c>! 0 200 200 {Höhe} {Menge}</c>, <c>PAGE-WIDTH</c>,
/// <c>CONTRAST</c> 0 … 2, <c>SPEED</c> 0 … 5, <c>LINE</c> als Balken (Strichstärke nach rechts bzw. unten),
/// <c>EG</c> Grafik (Hex, Bit 1 = schwarz), <c>GAP-SENSE</c>/<c>BAR-SENSE</c> und <c>FORM</c> für Einzeletiketten,
/// <c>JOURNAL</c> für Endlosmaterial, <c>PRINT</c>. Befehle enden mit CR LF.
/// </summary>
/// <remarks>
/// Quelle: „CPCL Programming Guide for Link-OS-Enabled Printers“, Zebra, P1073699-001 Rev. A. Abschnitte:
/// 6.1 Label Session Details (Auflösung „100 or 200“, „any value except 100 is interpreted as 200“ – 200 ist die volle
/// Auflösung des Druckkopfs; „a single blank dot line at the top most row of the label, which cannot be drawn to by most
/// commands“), 6.11 EXPANDED-GRAPHICS („The Y coordinate in this function is reduced by one. This allows print on the
/// very first dot row“), 6.17 LINE (Dicke: „a value of 0 yields a thickness of 1 dot“; Anfangs- und Endpunkt gehören zur
/// Linie – Beleg ist BOX 6.5, aber nur für X: „Box from 30,30 to 149,150“ ergibt „120x120 dot output box“, in Y jedoch
/// nur, weil BOX „the Y coordinate used will be one less dot than the value specified“ nimmt. Ob LINE dieselbe
/// Kompatibilitätsregel für das Ende in Y hat, sagt 6.17 nicht; dann wäre jeder senkrechte Balken einen Punkt zu kurz und
/// EndY wäre wie bei BOX um eins höher zu senden – offen, Hardware-Prüfplan §14.1), 6.20 PAGE-WIDTH („rounded to the
/// nearest multiple of 8“), 9.4 CONTRAST (Tabelle: 0/1/2 = <c>~SD</c> 10/20/30, 3 wie 2), 9.6 FORM, 9.9 JOURNAL (gilt nur für
/// die eine Sitzung; druckt über Marken und Lücken hinweg bis zur Länge der Sitzung), 9.23 SPEED.
/// </remarks>
internal sealed class CpclWriter(LabelDocument document) : LanguageWriter(document)
{
    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Cpcl;

    /// <inheritdoc/>
    protected override int MaxCopiesPerBlock => 1_024;

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        var setup = frame.Setup;
        // 6.1: 200 = volle Auflösung (jeder Wert außer 100 gilt als 200); die Höhe zählt in Punkten des Druckkopfs
        output.Line($"! 0 200 200 {frame.Height} {copies}\r\n");
        // 6.20: der Drucker rundet auf das nächste Vielfache von 8 – aufgerundet, damit die rechte Kante nicht wegfällt;
        // die Spalten jenseits des Etiketts bleiben weiß
        output.Line($"PAGE-WIDTH {(frame.Width + 7) / 8 * 8}\r\n");
        if (setup.Darkness is { } darkness) output.Line($"CONTRAST {Contrast(darkness)}\r\n");
        if (setup.SpeedIps is { } speed) output.Line($"SPEED {Math.Clamp(speed - 1, 0, 5)}\r\n");
        foreach (var element in elements)
        {
            switch (element)
            {
                case BarElement bar:
                    Bar(output, bar.X, bar.Y, bar.Width, bar.Height);
                    break;
                case GraphicElement graphic:
                    // 6.11: Y wird um eins verringert – gesendet wird die Zeile + 1
                    output.Line($"EG {graphic.Bitmap.RowBytes} {graphic.Bitmap.Height} {graphic.X} {graphic.Y + 1} ");
                    output.Ascii(Convert.ToHexString(graphic.Bitmap.Bits));
                    output.Ascii("\r\n");
                    break;
            }
        }
        switch (setup.Media)
        {
            case MediaType.Gap:
                output.Ascii("GAP-SENSE\r\nFORM\r\n");
                break;
            case MediaType.BlackMark:
                output.Ascii("BAR-SENSE\r\nFORM\r\n");
                break;
            default:
                // Endlos: JOURNAL (9.9) nur für diese Sitzung, ohne FORM – es gibt keine Marke, nach der zu suchen wäre (9.6)
                output.Ascii("JOURNAL\r\n");
                break;
        }
        output.Ascii("PRINT\r\n");
    }

    /// <summary>
    /// Ein Balken: Zeile 0 erreicht <c>LINE</c> nicht (6.1), sie geht als einzeilige Grafik über <c>EG</c> (6.11); der Rest
    /// als <c>LINE</c> mit Endpunkt einschließlich und Dicke − 1 (6.17), Dicke nach unten bzw. rechts.
    /// </summary>
    private static void Bar(LanguageOutput output, int x, int y, int width, int height)
    {
        if (y == 0)
        {
            var row = new MonoBitmap(width, 1);
            row.Fill(0, 0, width, 1);
            output.Line($"EG {row.RowBytes} 1 {x} 1 ");
            output.Ascii(Convert.ToHexString(row.Bits));
            output.Ascii("\r\n");
            y = 1;
            height--;
            if (height == 0) return;
        }
        if (width >= height) output.Line($"LINE {x} {y} {x + width - 1} {y} {height - 1}\r\n");
        else output.Line($"LINE {x} {y} {x} {y + height - 1} {width - 1}\r\n");
    }

    /// <summary>Schwärzung 0 … 30 (Skala von <c>~SD</c>) als nächster Wert der Tabelle in 9.4: 0 = 10, 1 = 20, 2 = 30.</summary>
    internal static int Contrast(int darkness) =>
        Math.Clamp((int)Math.Round((darkness - 10) / 10.0, MidpointRounding.AwayFromZero), 0, 2);
}

/// <summary>
/// TSPL/TSPL2 (öffentliche Programmieranleitung der Sprache): <c>SIZE</c> und <c>GAP</c>/<c>BLINE</c> in mm,
/// <c>SPEED</c>, <c>DENSITY</c> 0 … 15, <c>CLS</c>, <c>BAR</c> als Balken, <c>BITMAP</c> im Modus ODER (binär, Bit 0 =
/// schwarz), <c>PRINT 1,{Kopien}</c>. Befehle enden mit CR LF.
/// Quelle: „TSPL/TSPL2 Programming Manual“, TSC Auto ID Technology, 31-0000001-00 (© 2025), Object Position Calculation
/// (S. XI: 8/12/24 Punkte je mm; „Only integer portion will be used“) und SIZE (S. 1). Die Größe geht deshalb als
/// mm-Wert, dessen ganzzahliger Punktanteil genau die Punkte des Etiketts ergibt (20,3 × 10,1 mm bei 203 dpi: 162 × 81
/// Punkte → <c>SIZE 20.3 mm,10.13 mm</c>; <c>10.1 mm</c> ergäbe nur 80 Zeilen); trifft das gestaltete Maß schon, bleibt
/// es wie in 0.2. Die Einheit <c>dot</c> gibt es erst ab Firmware V6.27 EZ. Bei 300 dpi rechnet die Anleitung
/// widersprüchlich: Anmerkung 1 nennt 12 Punkte je mm, das Beispiel in Anmerkung 2 rechnet mit 11,8 („2 mm = 23.6
/// dots“). Plakette nimmt 12 je mm (wie das Punktraster, Spezifikation 0.3 §4.6); offen, Hardware-Prüfplan §14.8.
/// </summary>
internal sealed class TsplWriter(LabelDocument document) : LanguageWriter(document)
{
    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Tspl;

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        var setup = frame.Setup;
        double perMm = frame.Pitch.DotsPerMm;
        output.Ascii("SIZE " + Size(frame.Width, perMm, setup.WidthMm) + " mm," + Size(frame.Height, perMm, setup.HeightMm) + " mm\r\n");
        output.Ascii(setup.Media switch
        {
            MediaType.Continuous => "GAP 0 mm,0 mm\r\n",
            MediaType.BlackMark => "BLINE " + Mm(LanguageDefaults.GapMm) + " mm,0 mm\r\n",
            _ => "GAP " + Mm(LanguageDefaults.GapMm) + " mm,0 mm\r\n",
        });
        if (setup.SpeedIps is { } speed) output.Line($"SPEED {speed}\r\n");
        if (setup.Darkness is { } darkness) output.Line($"DENSITY {LanguageDefaults.Scale(darkness, 30, 15)}\r\n");
        output.Ascii("DIRECTION 0\r\nREFERENCE 0,0\r\nCLS\r\n");
        foreach (var element in elements)
        {
            switch (element)
            {
                case BarElement bar:
                    output.Line($"BAR {bar.X},{bar.Y},{bar.Width},{bar.Height}\r\n");
                    break;
                case GraphicElement graphic:
                    output.Line($"BITMAP {graphic.X},{graphic.Y},{graphic.Bitmap.RowBytes},{graphic.Bitmap.Height},1,");
                    output.Append(graphic.Bitmap.InvertedBits());
                    output.Ascii("\r\n");
                    break;
            }
        }
        output.Line($"PRINT 1,{copies}\r\n");
    }

    private static string Mm(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Der mm-Wert für <c>SIZE</c>: das gestaltete Maß <paramref name="designedMm"/> wie in 0.2 (zwei Nachkommastellen),
    /// wenn es in Punkten zwischen <paramref name="dots"/> und <paramref name="dots"/> + ½ liegt, sonst der kürzeste Wert
    /// (höchstens vier Nachkommastellen) in diesem Bereich. Sein ganzzahliger Anteil (Object Position Calculation,
    /// Anmerkung 2) ist genau <paramref name="dots"/>, und auch ein Drucker, der rundet statt abschneidet, käme auf dieselbe
    /// Zahl.
    /// </summary>
    internal static string Size(int dots, double dotsPerMm, double designedMm)
    {
        decimal perMm = (decimal)dotsPerMm, exact = dots / perMm;
        string designed = Mm(designedMm);
        if (decimal.TryParse(designed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal given)
            && given * perMm >= dots && given * perMm - dots < 0.5m)
            return designed;
        decimal value = exact;
        for (int places = 0; places <= 4; places++)
        {
            decimal scale = places switch { 0 => 1m, 1 => 10m, 2 => 100m, 3 => 1_000m, _ => 10_000m };
            value = Math.Ceiling(exact * scale) / scale;
            if (value * perMm - dots < 0.5m) break;
        }
        return value.ToString("0.####", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// DPL (öffentliche Programmieranleitung der Sprache): Das Etikett geht als ein Bild – Grafiken müssen in dieser Sprache
/// erst in den Drucker geladen werden (<c>&lt;STX&gt;I</c>, Windows-BMP 1 Bit), dann druckt ein Etikettformat
/// (<c>&lt;STX&gt;L</c>, <c>D11</c>, <c>H</c> Schwärzung, Bildfeld <c>1Y11000…</c> an Zeile 0, Spalte 0, <c>Q</c> Menge,
/// <c>E</c>) es aus. Sensor über <c>&lt;STX&gt;e</c> (Lücke) bzw. <c>&lt;STX&gt;r</c> (Schwarzmarke), Endlosmaterial über
/// <c>&lt;STX&gt;c</c> mit der Länge in 1/100 Zoll. Befehle enden mit CR. Die Geschwindigkeit wird nicht gesendet.
/// Quellen: „E-Class DPL Programmer's Manual“, Datamax (<c>&lt;STX&gt;I</c> S. 15, Datensätze S. 60–61) und „Programmer's
/// Reference Manual for DGL, a Datamax DPL Printer Protocol Interpreter“, Printronix (2016). Honeywells aktuelle „DPL
/// Command Reference“ ist nicht frei abrufbar; <c>&lt;SOH&gt;D</c> vor dem Laden (nur E-Class S. 8 und 15, im
/// DGL-Handbuch veraltet) wird deshalb weiter nicht gesendet – offen im Hardware-Prüfplan §14.
/// </summary>
internal sealed class DplWriter(LabelDocument document) : LanguageWriter(document)
{
    private const char Stx = '\u0002';

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Dpl;

    /// <inheritdoc/>
    protected override int MaxCopiesPerBlock => 9_999;

    /// <inheritdoc/>
    protected override bool AlwaysWholeLabel => true;

    /// <inheritdoc/>
    protected override bool CropWholeLabel => false;

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        var setup = frame.Setup;
        string name = FormattableString.Invariant($"PLK{BlockCount % 1000:000}");
        output.Ascii(setup.Media switch
        {
            MediaType.Continuous => Stx + FormattableString.Invariant($"c{Math.Min(9999, (int)Math.Round(setup.HeightMm / 0.254, MidpointRounding.AwayFromZero)):0000}\r"),
            MediaType.BlackMark => Stx + "r\r",
            _ => Stx + "e\r",
        });
        // Das Bild hat immer die Größe des Etiketts und liegt an Zeile 0, Spalte 0: So deckt es das Etikett, gleich ob der
        // Ursprung links oben oder links unten liegt. Verschiebung und Drehung liefern eine beschnittene Grafik an ihrer
        // Lage – sie kommt an dieser Lage in das volle Bild (bis 0.2 ging sie ohne ihre Lage an 0,0).
        var image = new MonoBitmap(frame.Width, frame.Height);
        foreach (var graphic in elements.OfType<GraphicElement>()) image.Or(graphic.Bitmap, graphic.X, graphic.Y);
        output.Ascii(Stx + "IDB" + name + "\r");
        // BMP-Kopf mit fest 7992 Punkten je Meter (wie 0.2, für jede Auflösung; Spezifikation 0.3 §4.6)
        output.Append(BitmapFormats.Bmp(image, BitmapFormats.DplPixelsPerMeter));
        output.Ascii(Stx + "L\r");
        output.Ascii("D11\r");
        if (setup.Darkness is { } darkness) output.Line($"H{Math.Clamp(darkness, 0, 30):00}\r");
        output.Ascii("1Y1100000000000" + name + "\r");
        output.Line($"Q{copies:0000}\r");
        output.Ascii("E\r");
    }
}

/// <summary>
/// SBPL (öffentliche Programmieranleitung der Sprache): <c>&lt;ESC&gt;A</c> … <c>&lt;ESC&gt;Z</c>, Größe
/// <c>&lt;ESC&gt;A1</c> (Höhe, Breite in Punkten), Schwärzung <c>&lt;ESC&gt;#E</c> 1 … 5, Geschwindigkeit
/// <c>&lt;ESC&gt;CS</c>, Lage <c>&lt;ESC&gt;H</c>/<c>&lt;ESC&gt;V</c>, Linien <c>&lt;ESC&gt;FW</c> (Stärke bis 99 Punkte),
/// Grafik <c>&lt;ESC&gt;GH</c> (Hex, Bit 1 = schwarz, Größe in Einheiten zu 8 Punkten), Menge <c>&lt;ESC&gt;Q</c>.
/// Die SBPL-Referenz gibt SATO nur auf Anfrage heraus. Frei verfügbar sind die Bedienungsanleitungen „CL4NX/CL6NX
/// Operator Manual“ und „CL4NX Plus/CL6NX Plus Operator Manual“ (manual.sato-global.com, Seite [Speed]); danach liegt die
/// Geschwindigkeit bei 203/305 dpi zwischen 2 und 10 bzw. 8 (CL4NX) oder 14 (CL4NX Plus) Zoll/s, bei 609 dpi zwischen 2
/// und 6. Lage ab 0, Linienstärke 1 und Geschwindigkeiten über der Grenze des CL4NX bleiben wie in 0.2 (anders gelesen
/// nur in einer Fremdkopie der Referenz bzw. abhängig vom Modell; Hardware-Prüfplan §14).
/// </summary>
internal sealed class SbplWriter(LabelDocument document) : LanguageWriter(document)
{
    private const string Esc = "\u001B";

    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Sbpl;

    /// <inheritdoc/>
    protected override int MaxCopiesPerBlock => 999_999;

    /// <inheritdoc/>
    protected override bool CanBar(int width, int height) => Math.Min(width, height) <= 99 && Math.Max(width, height) <= 9999;

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        var setup = frame.Setup;
        output.Ascii(Esc + "A");
        output.Ascii(Esc + FormattableString.Invariant($"A1{Math.Min(9999, frame.Height):0000}{Math.Min(9999, frame.Width):0000}"));
        if (setup.Darkness is { } darkness) output.Ascii(Esc + FormattableString.Invariant($"#E{1 + LanguageDefaults.Scale(darkness, 30, 4)}"));
        if (setup.SpeedIps is { } speed) output.Ascii(Esc + FormattableString.Invariant($"CS{Speed(speed, frame.Dpi)}"));
        foreach (var element in elements)
        {
            output.Ascii(Esc + FormattableString.Invariant($"H{element.X:0000}") + Esc + FormattableString.Invariant($"V{element.Y:0000}"));
            switch (element)
            {
                case BarElement bar when bar.Height <= bar.Width && bar.Height <= 99:
                    output.Ascii(Esc + FormattableString.Invariant($"FW{bar.Height:00}H{bar.Width:0000}"));
                    break;
                case BarElement bar:
                    output.Ascii(Esc + FormattableString.Invariant($"FW{bar.Width:00}V{bar.Height:0000}"));
                    break;
                case GraphicElement graphic:
                {
                    var padded = graphic.Bitmap.PadHeight(8);
                    output.Ascii(Esc + FormattableString.Invariant($"GH{padded.RowBytes:000}{padded.Height / 8:000}"));
                    output.Ascii(Convert.ToHexString(padded.Bits));
                    break;
                }
            }
        }
        output.Ascii(Esc + FormattableString.Invariant($"Q{copies:000000}"));
        output.Ascii(Esc + "Z");
    }

    /// <summary>
    /// <c>&lt;CS&gt;</c> in Zoll/s, begrenzt auf den Bereich der Bedienungsanleitungen (Seite [Speed]): 2 … 14 bei 203 und
    /// 300 dpi (CL4NX Plus; der CL4NX endet bei 10 bzw. 8), 2 … 6 bei 600 dpi (beide Modelle). Außerhalb wäre der Befehl
    /// ein Fehler, und die Geschwindigkeit bliebe unverändert.
    /// </summary>
    internal static int Speed(int speedIps, int dpi) => Math.Clamp(speedIps, 2, dpi >= 600 ? 6 : 14);
}

/// <summary>
/// ZPL im Grafikmodus (<see cref="PrinterBinding.WholeLabelAsGraphic"/>, Ersatz für den „Windows-Modus“): derselbe Kopf wie
/// der ZPL-Erzeuger (<c>~SD</c>, <c>^XA</c>, <c>^CI28</c>, <c>^PW</c>, <c>^LL</c>, <c>^MN</c>, <c>^PO</c>, <c>^PR</c>), das
/// ganze Etikett als ein <c>^GFA</c>, dann <c>^PQ</c> und <c>^XZ</c>. Verschiebung und Drehung stecken schon im Bild.
/// </summary>
internal sealed class ZplGraphicWriter(LabelDocument document) : LanguageWriter(document)
{
    /// <inheritdoc/>
    public override PrinterLanguage Language => PrinterLanguage.Zpl;

    /// <inheritdoc/>
    protected override bool AlwaysWholeLabel => true;

    /// <inheritdoc/>
    protected override void WriteBlock(LanguageOutput output, LabelFrame frame, IReadOnlyList<LabelElement> elements, int copies, BlockContext block)
    {
        var setup = frame.Setup;
        var sb = new StringBuilder();
        if (setup.Darkness is { } darkness) sb.Append(CultureInfo.InvariantCulture, $"~SD{darkness:00}\n");
        sb.Append("^XA\n^CI28\n");
        sb.Append(CultureInfo.InvariantCulture, $"^PW{frame.Width}\n^LL{frame.Height}\n^LH0,0\n");
        sb.Append(setup.Media switch
        {
            MediaType.Continuous => "^MNN\n",
            MediaType.BlackMark => "^MNM\n",
            _ => "^MNY\n",
        });
        sb.Append("^PON\n");
        if (setup.SpeedIps is { } speed) sb.Append(CultureInfo.InvariantCulture, $"^PR{speed}\n");
        output.Ascii(sb.ToString());
        foreach (var graphic in elements.OfType<GraphicElement>())
        {
            int total = graphic.Bitmap.Bits.Length;
            output.Line($"^FO{graphic.X},{graphic.Y}\n^GFA,{total},{total},{graphic.Bitmap.RowBytes},");
            output.Ascii(Convert.ToHexString(graphic.Bitmap.Bits));
            output.Ascii("^FS\n");
        }
        output.Line($"^PQ{copies},0,1,Y\n^XZ\n");
    }
}

/// <summary>Werte, die das Modell nicht kennt, die aber einige Sprachen verlangen.</summary>
internal static class LanguageDefaults
{
    /// <summary>Angenommene Lücke bzw. Schwarzmarke in mm (die Drucker messen sie beim Kalibrieren ohnehin selbst).</summary>
    public const double GapMm = 3;

    /// <summary>Bildet <paramref name="value"/> aus 0 … <paramref name="from"/> gerundet auf 0 … <paramref name="to"/> ab.</summary>
    public static int Scale(int value, int from, int to) =>
        (int)Math.Round(Math.Clamp(value, 0, from) * (double)to / from, MidpointRounding.AwayFromZero);
}
