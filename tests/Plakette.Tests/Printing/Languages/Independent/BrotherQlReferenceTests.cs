// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.Independent;

/// <summary>
/// Spezifikation 0.3 §7 C3: der unabhängige Prüf-Leser für Brother QL-Raster – Handfälle mit von Hand gerechneten Bytes
/// (ohne Erzeuger) und die Querprüfung über alle gemeinsamen Fälle (<see cref="LanguageCases.BrotherQl"/>): Erzeuger
/// schreibt, Leser zeichnet, das Ergebnis entspricht Punkt für Punkt der Vorschau, beschnitten auf den Druckbereich des
/// Mediums; die Steuercodes stehen von Hand gerechnet im Test.
/// </summary>
public sealed class BrotherQlReferenceTests
{
    /// <summary>Invalidate (400 × 00h) und ESC @ (Referenz §2.1).</summary>
    private static readonly byte[] s_start = [.. new byte[400], 0x1B, 0x40];

    /// <summary>Rastermodus: ESC i a 01h.</summary>
    private const string RasterMode = "1B 69 61 01";

    /// <summary>
    /// 62 mm Endlosband, 150 Rasterzeilen (mit zweimal 35 Punkten Rand eine Seite von 220 Punkten, §2.3.2 (a)), erste Seite: ESC i z, n1 = 86h
    /// (Art, Breite, Wiederherstellung), n2 = 0Ah, n3 = 62 = 3Eh, n4 = 0, n5 … n8 = 150 = 96h 00 00 00, n9 = 0, n10 = 0.
    /// </summary>
    private const string Info62First = "1B 69 7A 86 0A 3E 00 96 00 00 00 00 00";

    /// <summary>Wie <see cref="Info62First"/>, weitere Seite (n9 = 1).</summary>
    private const string Info62Next = "1B 69 7A 86 0A 3E 00 96 00 00 00 01 00";

    /// <summary>Ohne Schnitt: ESC i M 00h, ESC i A 01h, ESC i K 00h; Rand 35 Punkte (3 mm, §2.3.3): ESC i d 23h 00h.</summary>
    private const string NoCutMargin35 = "1B 69 4D 00 1B 69 41 01 1B 69 4B 00 1B 69 64 23 00";

    /// <summary>Gestanzt ohne Schnitt: ESC i M 00h, ESC i A 01h, ESC i K 00h, Rand 0 (§2.3.3): ESC i d 00h 00h.</summary>
    private const string DieCutNoCut = "1B 69 4D 00 1B 69 41 01 1B 69 4B 00 1B 69 64 00 00";

    private static readonly FixedClock s_clock = new();

    // ---------------------------------------------------------------- Handfälle (ohne Erzeuger)

    [Fact]
    public void Handfall_8x2_Grafik_am_linken_oberen_Rand_des_Druckbereichs()
    {
        // 62 mm: 12 Nadeln rechter Rand, 696 Druckbereich. Punkt x des Etiketts ist Bit i = 12 + 695 − x = 707 − x
        // (erstes Byte = Seite des rechten Randes, höchstwertiges Bit zuerst). x 0 … 3 → Bits 707 … 704 = Byte 88,
        // Masken 10h 20h 40h 80h; x 4 … 7 → Bits 703 … 700 = Byte 87, Masken 01h 02h 04h 08h.
        // Zeile 0 „#.##...#“: x0 10h, x2 40h, x3 80h → Byte 88 = D0h; x7 08h → Byte 87 = 08h.
        // Zeile 1 „..##..##“: x2 40h, x3 80h → Byte 88 = C0h; x6 04h, x7 08h → Byte 87 = 0Ch.
        var bytes = Stream(
            s_start, Hex(RasterMode + Info62First + NoCutMargin35),
            Line((87, 0x08), (88, 0xD0)), Line((87, 0x0C), (88, 0xC0)), Lines(148), [0x1A]);
        var result = BrotherQlReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        Assert.Equal(400, result.InvalidateBytes);
        var page = Assert.Single(result.Pages);
        Assert.Equal(62, page.Medium!.WidthMm);
        Assert.Equal(35, page.Margin);
        var expected = new IndependentCanvas(696, 150);
        foreach (var (x, y) in Dots("#.##...#", "..##..##")) expected[x, y] = true;
        Assert.Null(page.Canvas!.Difference(expected));
        Assert.Empty(result.CutPositions());
    }

    [Fact]
    public void Handfall_Sonderbytes_in_den_Rasterdaten_sind_keine_Befehle()
    {
        // Zwei Seiten; auf der zweiten enthält Zeile 0 die Bytes 1Bh, 1Ah, 0Ch (ESC, Ende, Seitenvorschub) an den
        // Stellen 40, 41, 42. Bits: 1Bh = 0001 1011 → i 323, 324, 326, 327; 1Ah = 0001 1010 → i 331, 332, 334;
        // 0Ch = 0000 1100 → i 340, 341. Punkt x = 707 − i.
        var bytes = Stream(
            s_start,
            Hex(RasterMode + Info62First + NoCutMargin35), Lines(150), [0x0C],
            Hex(RasterMode + Info62Next + NoCutMargin35), Line((40, 0x1B), (41, 0x1A), (42, 0x0C)), Lines(149), [0x1A]);
        var result = BrotherQlReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        Assert.Equal(2, result.Pages.Count);
        Assert.Equal((byte?)0x0C, result.Pages[0].End);
        Assert.Equal((byte?)0x1A, result.Pages[1].End);
        Assert.Equal(0, result.Pages[0].Canvas!.BlackCount());
        var expected = new IndependentCanvas(696, 150);
        foreach (int x in new[] { 384, 383, 381, 380, 376, 375, 373, 367, 366 }) expected[x, 0] = true;
        Assert.Null(result.Pages[1].Canvas!.Difference(expected));
    }

    [Fact]
    public void Handfall_gestanztes_Etikett_29x90_mit_Punkten_an_beiden_Raendern()
    {
        // 29 × 90 mm: n1 8Eh (dazu Länge), n2 0Bh, n3 29 = 1Dh, n4 90 = 5Ah, 991 = 03DFh Zeilen, Rand 0 (§2.3.3).
        // Nadeln: 6 rechts, 306 Druckbereich → Bit i = 6 + 305 − x. x 0 → i 311 = Byte 38, Maske 01h; x 305 → i 6 = Byte 0, Maske 02h.
        var bytes = Stream(
            s_start, Hex(RasterMode + "1B 69 7A 8E 0B 1D 5A DF 03 00 00 00 00" + "1B 69 4D 00 1B 69 41 01 1B 69 4B 00 1B 69 64 00 00"),
            Line((0, 0x02), (38, 0x01)), Lines(990), [0x1A]);
        var result = BrotherQlReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        var page = Assert.Single(result.Pages);
        Assert.True(page.Medium!.DieCut);
        Assert.Equal(306, page.Canvas!.Width);
        Assert.Equal(991, page.Canvas.Height);
        Assert.True(page.Canvas[0, 0]);
        Assert.True(page.Canvas[305, 0]);
        Assert.Equal(2, page.Canvas.BlackCount());
    }

    [Fact]
    public void Handfall_Schnitte_werden_abgelesen()
    {
        // ESC i M 40h (Auto-Schnitt), ESC i A 02h (je 2 Seiten), ESC i K 08h (Schnitt am Ende); 3 Seiten → nach 2 und 3
        const string cut = "1B 69 4D 40 1B 69 41 02 1B 69 4B 08 1B 69 64 23 00";
        var bytes = Stream(
            s_start,
            Hex(RasterMode + Info62First + cut), Lines(150), [0x0C],
            Hex(RasterMode + Info62Next + cut), Lines(150), [0x0C],
            Hex(RasterMode + Info62Next + cut), Lines(150), [0x1A]);
        var result = BrotherQlReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        Assert.All(result.Pages, p => Assert.True(p.AutoCut));
        Assert.Equal(new[] { 2, 3 }, result.CutPositions());
    }

    [Theory]
    [InlineData("zero", "kennt den Befehl nicht")]
    [InlineData("compression", "keine Kompression")]
    [InlineData("margin-dot", "außerhalb des Druckbereichs")]
    [InlineData("end-0c", "0Ch statt 1Ah")]
    [InlineData("n9", "n9 = 0 statt 1")]
    [InlineData("count", "nennt 150 Rasterzeilen, gesendet 151")]
    [InlineData("short", "außerhalb von 150")]
    [InlineData("medium", "nicht in der Referenz")]
    [InlineData("highres", "hoher Auflösung")]
    [InlineData("invalidate", "Invalidate mit 399")]
    [InlineData("init-again", "ESC @ an Stelle")]
    [InlineData("after-end", "nach 1Ah")]
    [InlineData("cut-zero", "ESC i A 0")]
    [InlineData("die-cut-margin", "bei gestanztem Etikett")]
    [InlineData("die-cut-length", "statt der Länge des Druckbereichs 991")]
    [InlineData("no-raster-mode", "ESC i a (Rastermodus) fehlt")]
    [InlineData("control-after-raster", "nach den Rasterdaten")]
    [InlineData("line-length", "mit 89 statt 90 Byte")]
    [InlineData("no-lines", "Seite 0: keine Rasterzeilen")]
    [InlineData("no-lines-continuous", "Länge 70 Punkte außerhalb von 150")]
    [InlineData("no-lines-die-cut", "0 Rasterzeilen statt der Länge des Druckbereichs 991")]
    [InlineData("zero-first-die-cut", "990 Rasterzeilen statt der Länge des Druckbereichs 991")]
    public void Fehler_im_Datenstrom_sind_Probleme(string variant, string problem)
    {
        byte[] page = Hex(RasterMode + Info62First + NoCutMargin35);
        byte[] bytes = variant switch
        {
            "zero" => Stream(s_start, page, Lines(149), [(byte)'Z'], [0x1A]),
            "compression" => Stream(s_start, page, Hex("4D 02"), Lines(150), [0x1A]),
            // Byte 0, Bit 7 = Nadel des rechten Randes
            "margin-dot" => Stream(s_start, page, Line((0, 0x80)), Lines(149), [0x1A]),
            "end-0c" => Stream(s_start, page, Lines(150), [0x0C]),
            "n9" => Stream(s_start, page, Lines(150), [0x0C], page, Lines(150), [0x1A]),
            "count" => Stream(s_start, page, Lines(151), [0x1A]),
            // 79 Rasterzeilen und zweimal 35 Punkte Rand = 149 Punkte, einer zu wenig (§2.3.2 (a), §2.3.4)
            "short" => Stream(s_start, Hex(RasterMode + "1B 69 7A 86 0A 3E 00 4F 00 00 00 00 00" + NoCutMargin35), Lines(79), [0x1A]),
            "medium" => Stream(s_start, Hex(RasterMode + "1B 69 7A 86 0A 3F 00 96 00 00 00 00 00" + NoCutMargin35), Lines(150), [0x1A]),
            "highres" => Stream(s_start, Hex(RasterMode + Info62First + "1B 69 4B 40"), Lines(150), [0x1A]),
            "invalidate" => Stream(new byte[399], [0x1B, 0x40], page, Lines(150), [0x1A]),
            "init-again" => Stream(s_start, page, Hex("1B 40"), Lines(150), [0x1A]),
            "after-end" => Stream(s_start, page, Lines(150), [0x1A, 0x00]),
            "cut-zero" => Stream(s_start, page, Hex("1B 69 41 00"), Lines(150), [0x1A]),
            "die-cut-margin" => Stream(s_start, Hex(RasterMode + "1B 69 7A 8E 0B 1D 5A DF 03 00 00 00 00" + NoCutMargin35), Lines(991), [0x1A]),
            "die-cut-length" => Stream(s_start, Hex(RasterMode + "1B 69 7A 8E 0B 1D 5A DE 03 00 00 00 00" + "1B 69 4D 00 1B 69 64 00 00"), Lines(990), [0x1A]),
            "no-raster-mode" => Stream(s_start, Hex(Info62First + NoCutMargin35), Lines(150), [0x1A]),
            "control-after-raster" => Stream(s_start, page, Lines(1), Hex("1B 69 4D 00"), Lines(149), [0x1A]),
            "line-length" => Stream(s_start, page, [(byte)'g', 0x00, 89, .. new byte[89]], Lines(149), [0x1A]),
            // Seiten ohne Rasterzeilen (ESC i z nennt 0 Zeilen): das Medium wird trotzdem bestimmt und geprüft
            "no-lines" or "no-lines-continuous" => Stream(s_start, Hex(RasterMode + "1B 69 7A 86 0A 3E 00 00 00 00 00 00 00" + NoCutMargin35), [0x1A]),
            "no-lines-die-cut" => Stream(s_start, Hex(RasterMode + "1B 69 7A 8E 0B 1D 5A 00 00 00 00 00 00" + DieCutNoCut), [0x1A]),
            // Seite beginnt mit Z: das Medium gilt trotzdem ab der ersten Zeile (989 Zeilen g + 1 Z = 990 = 03DEh)
            "zero-first-die-cut" => Stream(s_start, Hex(RasterMode + "1B 69 7A 8E 0B 1D 5A DE 03 00 00 00 00" + DieCutNoCut), [(byte)'Z'], Lines(989), [0x1A]),
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };
        var result = BrotherQlReferenceReader.Read(bytes);
        Assert.Contains(result.Problems, p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void Seite_die_mit_Z_beginnt_bekommt_ihr_Medium()
    {
        // 62 mm endlos, Zeile 0 als Z (Problem), danach 149 Zeilen g: Medium und Fläche gelten trotzdem
        var bytes = Stream(s_start, Hex(RasterMode + Info62First + NoCutMargin35), [(byte)'Z'], Lines(149), [0x1A]);
        var result = BrotherQlReferenceReader.Read(bytes);

        Assert.Equal("Seite 0: Z (leere Rasterzeile) – der QL-800 kennt den Befehl nicht", Assert.Single(result.Problems));
        var page = Assert.Single(result.Pages);
        Assert.Equal(62, page.Medium!.WidthMm);
        Assert.Equal(696, page.Canvas!.Width);
        Assert.Equal(150, page.Canvas.Height);
    }

    [Fact]
    public void Medientabelle_ist_in_sich_stimmig()
    {
        foreach (var medium in BrotherQlReferenceReader.Media)
        {
            // Breite = Druckbreite + zweimal der Breitenversatz (§2.3.2), Nadeln zusammen 720 (§2.3.5)
            Assert.Equal(medium.WidthDots, medium.PrintWidthDots + 2 * medium.WidthOffsetDots);
            Assert.Equal(medium.PrintWidthDots, medium.PrintPins);
            if (medium.LeftPins is { } left) Assert.Equal(BrotherQlReferenceReader.TotalPins, left + medium.PrintPins + medium.RightPins!.Value);
            // Länge = Druckbereich + zweimal der Längenversatz; bei 62 × 60 und 62 × 75 mm nennt die Referenz einen Punkt
            // mehr (716 statt 645 + 70, 891 statt 820 + 70), so steht es in der Tabelle
            if (medium.DieCut)
                Assert.Equal(medium is { WidthMm: 62, LengthMm: 60 or 75 } ? 1 : 0, medium.LengthDots - medium.PrintLengthDots - 2 * medium.LengthOffsetDots);
        }
    }

    // ---------------------------------------------------------------- Querprüfung gegen den Erzeuger

    /// <summary>Kein Schnitt: kein Auto-Schnitt, kein Schnitt am Ende (vor <see cref="s_heads"/>, das ihn nutzt).</summary>
    private static readonly CutCodes NoCut = new(false, null, false);

    /// <summary>Die Namen der gemeinsamen Fälle von Brother QL-Raster.</summary>
    public static TheoryData<string> Cases => LanguageCases.Names("brotherQl");

    /// <summary>
    /// Von Hand gerechnete Steuercodes je Fall (Referenz §2.3, S. 32): n1 (endlos 86h, gestanzt 8Eh), n2, n3/n4 in mm,
    /// Rasterzeilen je Seite (endlos: Länge · 300 / 25,4 gerundet, abzüglich zweimal des Randes von 35 Punkten – gewählte
    /// Lesart von §2.3.2 (a), Kopf von <see cref="BrotherQlReferenceReader"/>; gestanzt: Länge des Druckbereichs laut Tabelle), Rand
    /// (endlos 35 Punkte = 3 mm, gestanzt 0), Seiten und Schnitte (nach der wievielten Seite), dazu die Schnittbefehle
    /// (S. 34/35, §7 C4): Auto-Schnitt (<c>ESC i M</c> Bit <c>40h</c>) mit <c>ESC i A</c> = n nur bei „alle n“,
    /// „Schnitt am Ende“ (<c>ESC i K</c> Bit <c>08h</c>) bei „am Ende des Auftrags“ und bei „alle n“ mit „nach dem letzten
    /// schneiden“, auch ohne Rest (gewählte Lesart des Koordinators beim Zusammenführen von C3).
    /// </summary>
    private static readonly Dictionary<string, Head> s_heads = new()
    {
        // 40 mm · 300 / 25,4 = 472,44 → 472, abzüglich 2 · 35 Punkte Rand = 402
        ["continuous62"] = new(0x86, 0x0A, 62, 0, 402, 35, 1, [], NoCut),
        // §2.3.2: Druckbereich 991 von 1061 Punkten
        ["diecut29x90"] = new(0x8E, 0x0B, 29, 90, 991, 0, 1, [], NoCut),
        // 30 mm → 354,33 → 354, abzüglich 70 = 284
        ["narrow12"] = new(0x86, 0x0A, 12, 0, 284, 35, 1, [], NoCut),
        // 29 mm → 342,52 → 343, abzüglich 70 = 273
        ["several"] = new(0x86, 0x0A, 62, 0, 273, 35, 3, [], NoCut),
        ["severalcounter"] = new(0x86, 0x0A, 62, 0, 273, 35, 3, [], NoCut),
        // 4 Seiten, Auto-Schnitt je 2 (ESC i M 40h, ESC i A 02h); „nach dem letzten schneiden“ (Standard) setzt den Schnitt am
        // Ende auch ohne Rest (ESC i K 08h) – gewählte Lesart des Koordinators beim Zusammenführen von C3, die Referenz sagt
        // nicht, ob der Auto-Schnitt die letzte Seite ohne dieses Bit schneidet (Hardware-Prüfpunkt)
        ["cuteveryn"] = new(0x86, 0x0A, 62, 0, 273, 35, 4, [2, 4], new(true, 2, true)),
        // 2 Seiten, kein Auto-Schnitt (ESC i M 00h), Schnitt am Ende (ESC i K 08h); „alle 2“ ergäbe dieselbe Schnittstelle
        ["cutendofjob"] = new(0x86, 0x0A, 62, 0, 273, 35, 2, [2], new(false, null, true)),
        ["rotate180"] = new(0x8E, 0x0B, 29, 90, 991, 0, 1, [], NoCut),
    };

    [Fact]
    public void Jeder_gemeinsame_Fall_hat_von_Hand_gerechnete_Steuercodes() =>
        Assert.Equal(LanguageCases.BrotherQl().Select(c => c.Name).Order(), s_heads.Keys.Order());

    [Theory]
    [MemberData(nameof(Cases))]
    public void Vorschau_der_Faelle_passt_zum_Medium(string name)
    {
        // Prüft die Gegenseite der Querprüfung schon vor dem Erzeuger: Punktraster dpi / 25,4, Medium nach Nennmaß
        var item = LanguageCases.Get("brotherQl", name);
        var setup = item.Document.Setup;
        var head = s_heads[name];
        var medium = BrotherQlReferenceReader.Find(head.MediaType == 0x0B, head.WidthMm, head.LengthMm)!;
        var engine = LabelDataEngine.ForJob(item.Job(), s_clock);
        var preview = ReferencePreview.Render(item.Document, engine.Resolve(0));
        // Breite der Vorschau = Breite des Mediums laut Tabelle (gestanzt höchstens ein Punkt mehr durch die Rundung)
        Assert.InRange(preview.Width - medium.WidthDots, 0, 1);
        if (!medium.DieCut) Assert.Equal(head.Lines + 2 * head.Margin, preview.Height);
        var expected = Expected(item.Document, setup, engine.Resolve(0), medium, head.Margin);
        Assert.Equal(medium.PrintPins, expected.Width);
        Assert.Equal(head.Lines, expected.Height);
        Assert.True(expected.BlackCount() > 0);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Schnittbefehle_der_Faelle_ergeben_die_Schnittstellen(string name)
    {
        // Prüft die von Hand gerechneten Schnittbefehle gegen die von Hand gerechneten Schnittstellen, schon vor dem
        // Erzeuger: ein Strom mit so vielen 62-mm-Seiten wie der Fall, jede mit den Schnittbefehlen des Falls
        var head = s_heads[name];
        var cut = $"1B 69 4D {(head.Cut.AutoCut ? 0x40 : 0):X2} 1B 69 41 {head.Cut.CutEvery ?? 1:X2} 1B 69 4B {(head.Cut.CutAtEnd ? 0x08 : 0):X2} 1B 69 64 23 00";
        var parts = new List<byte[]> { s_start };
        for (int i = 0; i < head.Pages; i++)
        {
            parts.Add(Hex(RasterMode + (i == 0 ? Info62First : Info62Next) + cut));
            parts.Add(Lines(150));
            parts.Add([i == head.Pages - 1 ? (byte)0x1A : (byte)0x0C]);
        }
        var result = BrotherQlReferenceReader.Read(Stream([.. parts]));

        Assert.Empty(result.Problems);
        Assert.Equal(head.Pages, result.Pages.Count);
        Assert.Equal(head.Cuts, result.CutPositions());
    }

    [LanguageImplementedTheory("brotherQl")]
    [MemberData(nameof(Cases))]
    public void Querpruefung_Leser_gegen_Vorschau(string name)
    {
        var item = LanguageCases.Get("brotherQl", name);
        var job = item.Job();
        var setup = item.Document.Setup;
        var bytes = PrinterLanguages.WriteJob(job, s_clock, PrinterLanguage.BrotherQl);
        var result = BrotherQlReferenceReader.Read(bytes);

        Assert.Empty(result.Problems);
        var head = s_heads[name];
        Assert.Equal(400, result.InvalidateBytes);
        Assert.True(result.Initialized);
        Assert.Equal(head.Pages, result.Pages.Count);
        Assert.Equal(item.Quantity * item.Copies, result.Pages.Count);
        Assert.Equal(head.Cuts, result.CutPositions());

        var engine = LabelDataEngine.ForJob(job, s_clock);
        foreach (var page in result.Pages)
        {
            Assert.Equal(head.Flags, page.ValidFlags);
            Assert.Equal(head.MediaType, page.MediaType);
            Assert.Equal(head.WidthMm, page.WidthMm);
            Assert.Equal(head.LengthMm, page.LengthMm);
            Assert.Equal(head.Lines, page.RasterCount);
            Assert.Equal(page.Index == 0 ? 0 : 1, page.StartingPage);
            Assert.Equal(head.Margin, page.Margin);
            // Schnittbefehle von Hand, nicht nur die Schnittstellen: „am Ende“ und „alle n“ fallen bei n = Seitenzahl zusammen
            Assert.Equal(head.Cut.AutoCut, page.AutoCut);
            if (head.Cut.AutoCut) Assert.Equal(head.Cut.CutEvery, page.CutEvery);
            // „Schnitt am Ende“ wirkt erst nach der letzten Seite (CutPositions); nur dort ist das Bit festgelegt
            if (page.Index == result.Pages.Count - 1) Assert.Equal(head.Cut.CutAtEnd, page.CutAtEnd);
            Assert.Equal((byte?)(page.Index == result.Pages.Count - 1 ? 0x1A : 0x0C), page.End);

            int label = engine.DependsOnIndex ? page.Index / item.Copies : 0;
            var expected = Expected(item.Document, setup, engine.Resolve(label), page.Medium!, page.Margin ?? 0);
            Assert.True(expected.BlackCount() > 0, "leere Vorschau");
            Assert.Null(page.Canvas!.Difference(expected));
        }
    }

    /// <summary>
    /// Die Vorschau in der Lage des Drucks, beschnitten auf den Druckbereich (§7 C4): Verschiebung und Drehung im Rahmen
    /// des Etiketts, wie es gestaltet ist (gerundete Größe der Vorschau, wie bei allen Druckersprachen; gewählte Lesart des
    /// Koordinators beim Zusammenführen von C3); dann ab Breiten- bzw. Längenversatz die Druckbreite und die Länge des
    /// Druckbereichs – gestanzt laut Tabelle, endlos die Vorschau ohne den Rand <paramref name="margin"/> aus
    /// <c>ESC i d</c> oben und unten (§2.3.2 (a), Kopf von <see cref="BrotherQlReferenceReader"/>).
    /// </summary>
    private static IndependentCanvas Expected(LabelDocument document, LabelSetup setup, ResolvedLabel data, BrotherQlReferenceMedium medium, int margin)
    {
        var preview = ReferencePreview.Render(document, data);
        var placed = ReferencePreview.Placed(preview, setup, preview.Width, preview.Height);
        return medium.DieCut
            ? placed.Cropped(medium.WidthOffsetDots, medium.LengthOffsetDots, medium.PrintPins, medium.PrintLengthDots)
            : placed.Cropped(medium.WidthOffsetDots, margin, medium.PrintPins, preview.Height - 2 * margin);
    }

    /// <summary>Steuercodes eines Falls.</summary>
    private sealed record Head(int Flags, int MediaType, int WidthMm, int LengthMm, long Lines, int Margin, int Pages, int[] Cuts, CutCodes Cut);

    /// <summary>
    /// Schnittbefehle einer Seite: Auto-Schnitt (<c>ESC i M</c> Bit <c>40h</c>), Seiten je Schnitt (<c>ESC i A</c>, nur mit
    /// Auto-Schnitt verglichen), Schnitt am Ende (<c>ESC i K</c> Bit <c>08h</c>, auf der letzten Seite verglichen).
    /// </summary>
    private sealed record CutCodes(bool AutoCut, int? CutEvery, bool CutAtEnd);

    // ---------------------------------------------------------------- Hilfen

    /// <summary>Eine Rasterzeile <c>g 00h 5Ah</c> mit 90 Byte, alle 0 außer den genannten.</summary>
    private static byte[] Line(params (int Index, byte Value)[] values)
    {
        var line = new byte[3 + BrotherQlReferenceReader.BytesPerLine];
        line[0] = (byte)'g';
        line[2] = BrotherQlReferenceReader.BytesPerLine;
        foreach (var (index, value) in values) line[3 + index] = value;
        return line;
    }

    /// <summary><paramref name="count"/> leere Rasterzeilen.</summary>
    private static byte[] Lines(int count) => [.. Enumerable.Range(0, count).SelectMany(_ => Line())];

    private static byte[] Stream(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    private static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

    /// <summary>Die schwarzen Punkte von Textzeilen (<c>#</c>) als (x, y).</summary>
    private static IEnumerable<(int X, int Y)> Dots(params string[] rows)
    {
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                if (rows[y][x] == '#') yield return (x, y);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 1, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
