// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Spezifikation 0.3 §7 C3: der unabhängige Prüf-Leser für cab JScript – Handfälle mit von Hand gerechneten Bytes (ohne
/// Erzeuger) und die Querprüfung über alle gemeinsamen Fälle (<see cref="LanguageCases.Jscript"/>): Erzeuger schreibt,
/// Leser zeichnet, das Ergebnis entspricht Punkt für Punkt der Vorschau; die Kopfwerte stehen von Hand gerechnet im Test.
/// </summary>
public sealed partial class JscriptReferenceTests
{
    private const byte Esc = 0x1B;

    /// <summary>
    /// Von Hand gebautes 1-Bit-BMP, 8 × 2 Pixel, 300 dpi (Microsoft „Bitmap Storage“): Dateikopf (14 Byte, Größe 70 = 46h,
    /// Bilddaten ab 62 = 3Eh), Infokopf (40 Byte, 8 × 2, 1 Ebene, 1 Bit, unkomprimiert, 8 Byte Bilddaten,
    /// 11811 = 2E23h Pixel je Meter = 300 dpi, 2 Farben), Farbtabelle (Index 0 schwarz, Index 1 weiß), dann die Zeilen von
    /// unten nach oben, je 4 Byte: unten AAh = 1010 1010 → „.#.#.#.#“, oben 36h = 0011 0110 → „##..#..#“ (Bit 0 = schwarz).
    /// </summary>
    private static readonly byte[] s_bmp8x2 = Hex(
        "42 4D 46 00 00 00 00 00 00 00 3E 00 00 00" +
        "28 00 00 00 08 00 00 00 02 00 00 00 01 00 01 00 00 00 00 00 08 00 00 00 23 2E 00 00 23 2E 00 00 02 00 00 00 00 00 00 00" +
        "00 00 00 00 FF FF FF 00" +
        "AA 00 00 00 36 00 00 00");

    /// <summary>
    /// Wie <see cref="s_bmp8x2"/>, die untere Zeile ist 1Bh = 0001 1011 → „###..#..“; im Rahmen <c>ESC .</c> steht sie
    /// verdoppelt als 1B 1B (Handbuch 2.1, 2.3).
    /// </summary>
    private static readonly byte[] s_bmpEscFramed = Hex(
        "42 4D 46 00 00 00 00 00 00 00 3E 00 00 00" +
        "28 00 00 00 08 00 00 00 02 00 00 00 01 00 01 00 00 00 00 00 08 00 00 00 23 2E 00 00 23 2E 00 00 02 00 00 00 00 00 00 00" +
        "00 00 00 00 FF FF FF 00" +
        "1B 1B 00 00 00 36 00 00 00");

    private static readonly FixedClock s_clock = new();

    // ---------------------------------------------------------------- Handfälle (ohne Erzeuger)

    [Fact]
    public void Handfall_8x2_Grafik_landet_an_der_gesetzten_Stelle()
    {
        // 300 dpi: wd 1,0160 mm = 12 Punkte, ho 0,3387 mm = 4 Punkte, I bei 0,0847 mm = 1 Punkt (je · 300 / 25,4, gerundet)
        var bytes = Join(
            "m m\r\nd BMP;HAND1\r\n", Frame(s_bmp8x2), "\r\n",
            "J\r\nS l1;0,0,0.3387,3.3387,1.0160\r\nI 0.0847,0.0847,0;HAND1\r\nA 1\r\ne IMG;HAND1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);

        Assert.Empty(result.Problems);
        var job = Assert.Single(result.Jobs);
        Assert.Equal("l1", job.SensorType);
        Assert.Equal(1, job.Amount);
        Assert.Empty(result.LoadedAtEnd);
        Assert.Equal(0, result.EscapedEscapes);
        var expected = IndependentCanvas.FromRows(
            "............",
            ".##..#..#...",
            "..#.#.#.#...",
            "............");
        Assert.Null(job.Canvas!.Difference(expected));
    }

    [Fact]
    public void Handfall_1Bh_in_den_Bilddaten_wird_entdoppelt()
    {
        var bytes = Join(
            "m m\r\nd BMP;ESC1\r\n", Frame(s_bmpEscFramed), "\r\n",
            "J\r\nS e;0,0,0.1693,0.1693,0.6773\r\nI 0,0,0;ESC1\r\nA 1\r\ne IMG;ESC1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);

        Assert.Empty(result.Problems);
        Assert.Equal(1, result.EscapedEscapes);
        // 8 × 2 Punkte: 0,6773 mm · 300 / 25,4 = 8,0, 0,1693 mm = 2,0
        var expected = IndependentCanvas.FromRows("##..#..#", "###..#..");
        Assert.Null(Assert.Single(result.Jobs).Canvas!.Difference(expected));
    }

    [Fact]
    public void Handfall_Kopfwerte_werden_abgelesen()
    {
        var bytes = Ascii("m m\r\nJ\r\nH 102,7\r\nS l1;0,0,20.0000,23.0000,40.0000\r\nC 4\r\nC e\r\nP\r\nA 5\r\n");
        var result = JscriptReferenceReader.Read(bytes, 203);

        Assert.Empty(result.Problems);
        var job = Assert.Single(result.Jobs);
        Assert.Equal(102, job.Speed);
        Assert.Equal(7, job.Heat);
        Assert.Equal(4, job.CutEvery);
        Assert.True(job.CutAtEnd);
        Assert.True(job.PeelOff);
        Assert.Equal(new long[] { 4, 5 }, job.CutPositions());
        // 203 dpi: 40 mm · 203 / 25,4 = 319,69 → 320, 20 mm → 159,84 → 160
        Assert.Equal(320, job.Canvas!.Width);
        Assert.Equal(160, job.Canvas.Height);
    }

    [Fact]
    public void Millimeter_werden_mit_echten_dpi_umgerechnet()
    {
        // §4.6: 100 mm bei 300 dpi = 1181 Punkte (nicht 1200 wie bei 12 Punkten je mm), 50 mm = 590,55 → 591
        var result = JscriptReferenceReader.Read(Ascii("m m\r\nJ\r\nS l1;0,0,50.0000,53.0000,100.0000\r\nA 1\r\n"), 300);
        Assert.Empty(result.Problems);
        var canvas = Assert.Single(result.Jobs).Canvas!;
        Assert.Equal(1181, canvas.Width);
        Assert.Equal(591, canvas.Height);
    }

    [Fact]
    public void Druckoptionen_drehen_spiegeln_und_invertieren_das_Etikett()
    {
        var bytes = Join(
            "m m\r\nd BMP;HAND1\r\n", Frame(s_bmp8x2), "\r\n",
            "J\r\nS l1;0,0,0.1693,3.1693,0.6773\r\nO R\r\nI 0,0,0;HAND1\r\nA 1\r\ne IMG;HAND1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);

        Assert.Empty(result.Problems);
        var expected = IndependentCanvas.FromRows("#.#.#.#.", "#..#..##");
        Assert.Null(Assert.Single(result.Jobs).Canvas!.Difference(expected));
    }

    [Theory]
    [InlineData("m m\r\nS l1;0,0,10,13,10\r\nA 1\r\n", "außerhalb eines Auftrags")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\n", "ohne A")]
    [InlineData("m m\r\nJ\r\nH ,5\r\nS l1;0,0,10,13,10\r\nA 1\r\n", "H ohne Geschwindigkeit")]
    [InlineData("m m\r\nJ\r\nH 100,25\r\nS l1;0,0,10,13,10\r\nA 1\r\n", "außerhalb von −20")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nC e\r\nA 1\r\nJ\r\nS l1;0,0,10,13,10\r\nA 1\r\n", "C e außerhalb des letzten Auftrags")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nC 0\r\nA 1\r\n", "außerhalb von 1 … 9999")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nI 0,0,0;GHOST\r\nA 1\r\n", "nie geladen")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nT 1,1,0,3,2;X\r\nA 1\r\n", "nicht nachgebildet")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nA\r\n", "A ohne Zahl")]
    [InlineData("J\r\nS l1;0,0,10,13,10\r\nA 1\r\n", "ohne vorheriges m")]
    [InlineData("m m\r\nJ\r\nS 0,0,10,13,10\r\nA 1\r\n", "ohne Sensorart")]
    [InlineData("m m\nJ\r\nS l1;0,0,10,13,10\r\nA 1\r\n", "nicht CR LF")]
    [InlineData("m m\r\nJ\r\nO R\r\nS l1;0,0,10,13,10\r\nA 1\r\n", "nicht direkt nach S")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,9,10\r\nA 1\r\n", "kleiner als die Höhe")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nA 1\r\ne IMG;NONE\r\n", "nicht geladen")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nA 1\r\nf\r\n", "nicht nachgebildet")]
    [InlineData("m m\r\nJ\r\nS l1;0,0,10,13,10\r\ne IMG;*\r\nA 1\r\n", "bevor der Auftrag mit A endet")]
    public void Fehler_im_Datenstrom_sind_Probleme(string stream, string problem)
    {
        var result = JscriptReferenceReader.Read(Ascii(stream), 300);
        Assert.Contains(result.Problems, p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void Bild_vor_A_geloescht_ist_ein_Problem()
    {
        // Spezifikation 0.3 §7 C2: gelöscht wird erst nach A – zwischen I und A gelöscht ist ein Problem
        var bytes = Join(
            "m m\r\nd BMP;HAND1\r\n", Frame(s_bmp8x2), "\r\n",
            "J\r\nS l1;0,0,0.1693,3.1693,0.6773\r\nI 0,0,0;HAND1\r\ne IMG;HAND1\r\nA 1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);
        Assert.Contains(result.Problems, p => p.Contains("Bild „HAND1“ gelöscht, bevor der Auftrag mit A endet", StringComparison.Ordinal));
    }

    [Fact]
    public void Bild_innerhalb_eines_Auftrags_geladen_ist_ein_Problem()
    {
        // Spezifikation 0.3 §7 C2: d BMP mit Rahmen steht vor J, nicht zwischen J und A
        var bytes = Join(
            "m m\r\nJ\r\nS l1;0,0,0.1693,3.1693,0.6773\r\nd BMP;HAND1\r\n", Frame(s_bmp8x2), "\r\n",
            "I 0,0,0;HAND1\r\nA 1\r\ne IMG;HAND1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);
        Assert.Equal("Zeile 4: Bild „HAND1“ innerhalb eines Auftrags geladen (Spezifikation 0.3 §7 C2: vor dem Auftrag)", Assert.Single(result.Problems));
        // der Rahmen wird trotzdem gelesen und das Bild gesetzt (8 × 2 Punkte, 8 davon schwarz)
        Assert.Equal(8, Assert.Single(result.Jobs).Canvas!.BlackCount());
    }

    [Fact]
    public void Druckoption_T_ohne_Versatz_ist_bekannt()
    {
        // Handbuch 4.12: beim Abreißmodus T ist der Versatz wahlweise
        var result = JscriptReferenceReader.Read(Ascii("m m\r\nJ\r\nS l1;0,0,10,13,10\r\nO T\r\nO T-1.5\r\nA 1\r\n"), 300);
        Assert.Empty(result.Problems);
        Assert.Equal(["T", "T-1.5"], Assert.Single(result.Jobs).Options);
    }

    [Fact]
    public void Bildname_ueber_acht_Zeichen_ist_ein_Problem()
    {
        var bytes = Join("m m\r\nd BMP;NINECHARS\r\n", Frame(s_bmp8x2), "\r\nJ\r\nS l1;0,0,1,4,1\r\nI 0,0,0;NINECHARS\r\nA 1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);
        Assert.Contains(result.Problems, p => p.Contains("länger als 8", StringComparison.Ordinal));
    }

    [Fact]
    public void Bild_ueber_den_Rand_des_Etiketts_ist_ein_Problem()
    {
        // 8 Punkte breites Bild auf einem 6 Punkte breiten Etikett (0,5080 mm bei 300 dpi)
        var bytes = Join("m m\r\nd BMP;HAND1\r\n", Frame(s_bmp8x2), "\r\nJ\r\nS l1;0,0,0.1693,3.1693,0.5080\r\nI 0,0,0;HAND1\r\nA 1\r\ne IMG;HAND1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);
        Assert.Contains(result.Problems, p => p.Contains("reicht über das Etikett", StringComparison.Ordinal));
    }

    [Fact]
    public void Einzelnes_1Bh_im_Bildrahmen_ist_ein_Problem()
    {
        // die untere Zeile 1Bh nicht verdoppelt: wäre für den Drucker der Befehl ESC 00h
        var framed = s_bmpEscFramed.Where((_, i) => i != 62).ToArray();
        var bytes = Join("m m\r\nd BMP;ESC1\r\n", Frame(framed), "\r\nJ\r\nS e;0,0,0.1693,0.1693,0.6773\r\nI 0,0,0;ESC1\r\nA 1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);
        Assert.Contains(result.Problems, p => p.Contains("nicht verdoppelt", StringComparison.Ordinal));
    }

    [Fact]
    public void Fehlendes_Zeilenende_nach_dem_Bildrahmen_ist_ein_Problem()
    {
        var bytes = Join("m m\r\nd BMP;HAND1\r\n", Frame(s_bmp8x2), "J\r\nS l1;0,0,0.1693,3.1693,0.6773\r\nI 0,0,0;HAND1\r\nA 1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 300);
        Assert.Contains(result.Problems, p => p.Contains("fehlt CR LF", StringComparison.Ordinal));
    }

    [Fact]
    public void Bild_in_fremder_Aufloesung_ist_ein_Problem()
    {
        // das BMP sagt 300 dpi (11811 Pixel/m), der Drucker hat 203 dpi (7992 Pixel/m)
        var bytes = Join("m m\r\nd BMP;HAND1\r\n", Frame(s_bmp8x2), "\r\nJ\r\nS l1;0,0,1,4,2\r\nI 0,0,0;HAND1\r\nA 1\r\ne IMG;HAND1\r\n");
        var result = JscriptReferenceReader.Read(bytes, 203);
        Assert.Contains(result.Problems, p => p.Contains("statt 7992", StringComparison.Ordinal));
    }

    [Fact]
    public void Bmp_Leser_meldet_Zeilen_von_oben_und_Kompression()
    {
        var topDown = (byte[])s_bmp8x2.Clone();
        topDown[22] = 0xFE; // Höhe −2
        topDown[23] = topDown[24] = topDown[25] = 0xFF;
        var problems = new List<string>();
        var image = IndependentBmp.Read(topDown, problems);
        Assert.True(image!.TopDown);
        Assert.Contains(problems, p => p.Contains("oben nach unten", StringComparison.Ordinal));
        // die erste gespeicherte Zeile ist jetzt die obere
        Assert.Null(image.Pixels.Difference(IndependentCanvas.FromRows(".#.#.#.#", "##..#..#")));

        var compressed = (byte[])s_bmp8x2.Clone();
        compressed[30] = 1;
        problems.Clear();
        Assert.Null(IndependentBmp.Read(compressed, problems));
        Assert.Contains(problems, p => p.Contains("Kompression", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- Querprüfung gegen den Erzeuger

    /// <summary>Die Namen der gemeinsamen Fälle von cab JScript.</summary>
    public static TheoryData<string> Cases => LanguageCases.Names("jscript");

    /// <summary>
    /// Von Hand gerechnete Kopfwerte je Fall (Spezifikation 0.3 §4.7 Nr. 4, §7 C2): Sensor (Handbuch 4.15: <c>l1</c> Lücke,
    /// <c>e</c> endlos, <c>l0</c>/<c>l2</c> Reflexmarke), Breite × Höhe in Punkten (mm · dpi / 25,4), Lücke dy − ho in mm
    /// (Plakette: 3 mm, endlos 0), Geschwindigkeit in mm/s (Zoll/s · 25,4, gerundet), Wärme (Schwärzung − 15) · 4 / 3
    /// gerundet, Spenden, Mengen je Auftrag, Schnitte (nach dem wievielten Etikett des ganzen Stroms) und die gesendeten
    /// Zeilen <c>C</c> je Auftrag (Handbuch 4.3; §7 C2: <c>C n</c> nur bei genau einem Block, <c>C e</c> nur im letzten Block
    /// und bei <c>everyN</c> nur mit <c>cutAfterLast</c> und Rest).
    /// </summary>
    private static readonly Dictionary<string, Head> s_heads = new()
    {
        // 203 dpi, 40 × 20 mm: 319,69 → 320, 159,84 → 160; 4 Zoll/s = 101,6 → 102 mm/s; (20 − 15) · 4 / 3 = 6,67 → 7
        ["sample"] = new(["l1"], 320, 160, 3, 102, 7, false, [2], [], [[]]),
        // 300 dpi, 40 × 20 mm: 472,44 → 472, 236,22 → 236
        ["continuous"] = new(["e"], 472, 236, 0, 102, 7, false, [1], [], [[]]),
        ["blackmark"] = new(["l0", "l2"], 472, 236, 3, 102, 7, false, [1], [], [[]]),
        ["dpi300"] = new(["l1"], 472, 236, 3, 102, 7, false, [1], [], [[]]),
        // 600 dpi, 30 × 15 mm: 708,66 → 709, 354,33 → 354
        ["dpi600"] = new(["l1"], 709, 354, 3, 102, 7, false, [1], [], [[]]),
        ["rotate180"] = new(["l1"], 472, 236, 3, 102, 7, false, [1], [], [[]]),
        // 203 dpi, 30 × 15 mm: 239,76 → 240, 119,88 → 120; 10 989 Etiketten in Blöcken zu höchstens 9 999, Schnitt am Ende
        ["manycopies"] = new(["l1"], 240, 120, 3, 102, 7, false, [9999, 990], [10989], [[], ["e"]]),
        // 6 Etiketten, je 2 geschnitten, ohne Rest → nur C 2, kein C e
        ["cuteveryn"] = new(["l1"], 240, 120, 3, 102, 7, false, [6], [2, 4, 6], [["2"]]),
        // 5 Etiketten, je 4 geschnitten, Rest 1 → zusätzlich am Ende
        ["cuteverynrest"] = new(["l1"], 240, 120, 3, 102, 7, false, [5], [4, 5], [["4", "e"]]),
        // Zähler: ein Auftrag je Etikett, ohne Geschwindigkeit und Schwärzung, Schnitt nur am Ende des Stroms
        ["cutendcounter"] = new(["l1"], 240, 120, 3, null, null, false, [1, 1, 1], [3], [[], [], ["e"]]),
        ["peeloff"] = new(["l1"], 472, 236, 3, 102, 7, true, [1], [], [[]]),
        // 300 dpi, 283 Punkte breit (283 · 25,4 / 300 mm), 12 mm hoch = 141,73 → 142
        ["escbytes"] = new(["l1"], 283, 142, 3, 102, 7, false, [1], [], [[]]),
        // ohne Schwärzung: H nur mit Geschwindigkeit
        ["speed"] = new(["l1"], 472, 236, 3, 102, null, false, [1], [], [[]]),
        // 3 Zoll/s = 76,2 → 76 mm/s; (21 − 15) · 4 / 3 = 8
        ["speeddarkness"] = new(["l1"], 472, 236, 3, 76, 8, false, [1], [], [[]]),
        ["graphicmode"] = new(["l1"], 472, 236, 3, 102, 7, false, [1], [], [[]]),
    };

    [Fact]
    public void Jeder_gemeinsame_Fall_hat_von_Hand_gerechnete_Kopfwerte() =>
        Assert.Equal(LanguageCases.Jscript().Select(c => c.Name).Order(), s_heads.Keys.Order());

    [Theory]
    [MemberData(nameof(Cases))]
    public void Vorschau_der_Faelle_hat_die_von_Hand_gerechnete_Groesse(string name)
    {
        // Prüft die Gegenseite der Querprüfung schon vor dem Erzeuger: Punktraster dpi / 25,4 aus dem Sprachkatalog
        var item = LanguageCases.Get("jscript", name);
        var engine = LabelDataEngine.ForJob(item.Job(), s_clock);
        var preview = ReferencePreview.Render(item.Document, engine.Resolve(0));
        var head = s_heads[name];
        Assert.Equal(head.Width, preview.Width);
        Assert.Equal(head.Height, preview.Height);
        Assert.True(ReferencePreview.Placed(preview, item.Document.Setup, head.Width, head.Height).BlackCount() > 0);
    }

    [LanguageImplementedTheory("jscript")]
    [MemberData(nameof(Cases))]
    public void Querpruefung_Leser_gegen_Vorschau(string name)
    {
        var item = LanguageCases.Get("jscript", name);
        var job = item.Job();
        var setup = item.Document.Setup;
        var bytes = PrinterLanguages.WriteJob(job, s_clock, PrinterLanguage.Jscript);
        var result = JscriptReferenceReader.Read(bytes, setup.Dpi);

        Assert.Empty(result.Problems);
        Assert.Equal("m", result.Unit);
        Assert.Empty(result.LoadedAtEnd);
        var head = s_heads[name];
        Assert.Equal(head.Amounts, result.Jobs.Select(j => j.Amount ?? 0));
        // die gesendeten Zeilen C je Auftrag, nicht nur die Schnittstellen (ein doppeltes C n + C e fiele dort weg); ohne
        // ihre Reihenfolge, denn §7 C2 und Handbuch 4.3 legen keine Reihenfolge zwischen C n und dem zusätzlichen C e fest
        Assert.Equal(
            head.CutLines.Select(c => c.Order(StringComparer.Ordinal).ToArray()),
            result.Jobs.Select(j => j.Cuts.Order(StringComparer.Ordinal).ToArray()));
        Assert.Equal((long)item.Quantity * item.Copies, result.TotalAmount);

        // Erwartete Vorschau je Auftrag: mit Zähler ein Etikett je Kopiensatz, sonst immer das erste
        var engine = LabelDataEngine.ForJob(job, s_clock);
        long printed = 0;
        var cuts = new List<long>();
        foreach (var block in result.Jobs)
        {
            Assert.Contains(block.SensorType ?? "", head.Sensors);
            Assert.Equal(head.Width, block.Canvas!.Width);
            Assert.Equal(head.Height, block.Canvas.Height);
            // §7 C2: Maße in mm mit genau vier Nachkommastellen; ho auf einen halben Punkt genau die Etikettenhöhe
            Assert.All(block.SizeParameters.Skip(2).Take(3), p => Assert.Matches(FourDecimals(), p));
            Assert.InRange(Math.Abs(block.HeightMm!.Value - setup.HeightMm), 0, 12.7 / setup.Dpi);
            Assert.InRange(Math.Abs(block.WidthMm!.Value - setup.WidthMm), 0, 12.7 / setup.Dpi);
            Assert.InRange(Math.Abs(block.PitchMm!.Value - block.HeightMm.Value - head.GapMm), 0, 0.00015);
            Assert.Equal(head.Speed, block.Speed);
            Assert.Equal(head.Heat, block.Heat);
            // Druckart wird nie gesendet (§7 C2), O in 0.3 auch nicht
            Assert.Empty(block.HeatOptions);
            Assert.Empty(block.Options);
            Assert.Equal(head.PeelOff, block.PeelOff);
            Assert.Single(block.Placements);

            int label = engine.DependsOnIndex ? (int)(printed / item.Copies) : 0;
            var expected = ReferencePreview.Placed(ReferencePreview.Render(item.Document, engine.Resolve(label)), setup, head.Width, head.Height);
            Assert.True(expected.BlackCount() > 0, "leere Vorschau");
            Assert.Null(block.Canvas.Difference(expected));

            cuts.AddRange(block.CutPositions().Select(p => printed + p));
            printed += block.Amount ?? 0;
        }
        Assert.Equal(head.Cuts, cuts);
        if (name == "escbytes")
        {
            // §4.7 Nr. 5: die Breite 283 = 011Bh steht im BMP-Kopf, das 1Bh kommt verdoppelt
            Assert.True(result.EscapedEscapes > 0);
            Assert.Equal(283, result.Loaded[0].Image.Width);
        }
    }

    /// <summary>Kopfwerte eines Falls.</summary>
    private sealed record Head(
        string[] Sensors, int Width, int Height, double GapMm, double? Speed, int? Heat, bool PeelOff, long[] Amounts, long[] Cuts, string[][] CutLines);

    [GeneratedRegex(@"^\d+\.\d{4}$")]
    private static partial Regex FourDecimals();

    // ---------------------------------------------------------------- Hilfen

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    /// <summary>Bilddaten im Rahmen <c>ESC .</c> … <c>ESC .</c>; <paramref name="framed"/> ist schon entdoppelt geschrieben.</summary>
    private static byte[] Frame(byte[] framed) => [Esc, (byte)'.', .. framed, Esc, (byte)'.'];

    private static byte[] Join(params object[] parts)
    {
        var bytes = new List<byte>();
        foreach (var part in parts) bytes.AddRange(part is string text ? Ascii(text) : (byte[])part);
        return [.. bytes];
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 1, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
