// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.Jscript;

/// <summary>
/// Spezifikation 0.3 §7 C2 Abnahme 2: der Erzeuger für cab JScript – Golden Files aus den gemeinsamen Fällen
/// (<see cref="LanguageCases"/>), Aufbau des Auftrags, von Hand aus dem Handbuch gerechnete Kopfwerte, Verdopplung von
/// <c>ESC</c>, Schneiden und die Fehlerfälle. Quelle der Erwartungen: cab „JScript Programming Manual“, Ausgabe 07/2026.
/// </summary>
public sealed class JscriptWriterTests
{
    private const string Esc = "\u001B";

    public static TheoryData<string> Cases() => LanguageCases.Names("jscript");

    private static byte[] Bytes(PrintJob job) => PrinterLanguages.WriteJob(job, new C2Documents.FixedClock(), PrinterLanguage.Jscript);

    internal static byte[] Bytes(LanguageCase item) => Bytes(item.Job());

    private static string Text(LanguageCase item) => Encoding.Latin1.GetString(Bytes(item));

    /// <summary>Die Befehlszeilen ohne Bilddaten (alles zwischen den beiden <c>ESC .</c> ersetzt durch „&lt;BMP&gt;“).</summary>
    private static List<string> Commands(string text)
    {
        // Bilddaten: ESC . … ESC . – ein verdoppeltes ESC gehört zu den Daten
        var withoutImages = Regex.Replace(text, Esc + @"\.(?:[^\u001B]|\u001B\u001B)*" + Esc + @"\.", "<BMP>", RegexOptions.Singleline);
        return [.. withoutImages.Split("\r\n").Where(l => l.Length > 0)];
    }

    // Rasterbild mit Text: bitgenau nur unter Windows (TextRaster, docs/development.md „Golden files“)
    [TextRasterGoldenTheory]
    [MemberData(nameof(Cases))]
    public void Golden_File_je_gemeinsamem_Fall(string name)
    {
        var item = LanguageCases.Get("jscript", name);
        LanguageGolden.AssertMatches("c2_jscript_" + name, Bytes(item));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Jede_Zeile_endet_mit_CR_LF_und_der_Block_hat_die_Reihenfolge_des_Vertrags(string name)
    {
        var text = Text(LanguageCases.Get("jscript", name));
        Assert.EndsWith("\r\n", text, StringComparison.Ordinal);
        // außerhalb der Bilddaten nur CR LF als Zeilenende
        var withoutImages = Regex.Replace(text, Esc + @"\.(?:[^\u001B]|\u001B\u001B)*" + Esc + @"\.", "<BMP>", RegexOptions.Singleline);
        Assert.DoesNotMatch(new Regex("(?<!\r)\n|\r(?!\n)"), withoutImages);
        Assert.Contains("<BMP>\r\n", withoutImages, StringComparison.Ordinal);

        // je Block: d BMP · <BMP> · m m · J · [H] · S · [C …] · [P] · I · A · e IMG
        var order = new[] { "d", "<BMP>", "m", "J", "H", "S", "C", "P", "I", "A", "e" };
        var commands = Commands(text);
        Assert.StartsWith("d BMP;", commands[0], StringComparison.Ordinal);
        int last = 0;
        for (int i = 1; i < commands.Count; i++)
        {
            string head = commands[i] == "<BMP>" ? "<BMP>" : commands[i].Split(' ')[0];
            int position = Array.IndexOf(order, head);
            Assert.True(position >= 0, $"{name}: unbekannter Befehl {commands[i]}");
            if (head == "d")
            {
                Assert.Equal("e", order[last]);
                last = 0;
                continue;
            }
            Assert.True(position >= last, $"{name}: {commands[i]} nach {order[last]}");
            Assert.True(position > last || head == "C", $"{name}: {commands[i]} doppelt");
            last = position;
        }
        Assert.Equal("e", order[last]);
    }

    [Fact]
    public void Kopfwerte_von_Hand_gerechnet()
    {
        // 300 dpi, Punktraster 300/25,4: 40 mm → 472,44 → 472 Punkte → 472·25,4/300 = 39,9627 mm;
        // 20 mm → 236,22 → 236 Punkte → 19,9813 mm; Lücke 3 mm → 22,9813 mm
        var dpi300 = Commands(Text(LanguageCases.Get("jscript", "dpi300")));
        Assert.Contains("S l1;0,0,19.9813,22.9813,39.9627", dpi300);
        // 4 Zoll/s · 25,4 = 101,6 → 102 mm/s; Schwärzung 20 → (20 − 15) · 4/3 = 6,67 → 7
        Assert.Contains("H 102,7", dpi300);
        Assert.Contains("A 1", dpi300);
        Assert.Contains("I 0,0,0;PLK00000", dpi300);
        Assert.Equal(["d BMP;PLK00000", "<BMP>", "m m", "J", "H 102,7", "S l1;0,0,19.9813,22.9813,39.9627", "I 0,0,0;PLK00000", "A 1", "e IMG;PLK00000"], dpi300);

        // 600 dpi: 30 mm → 708,66 → 709 Punkte → 30,0143 mm; 15 mm → 354,33 → 354 → 14,9860 mm; + 3 = 17,9860
        Assert.Contains("S l1;0,0,14.9860,17.9860,30.0143", Commands(Text(LanguageCases.Get("jscript", "dpi600"))));
        // Muster bei 203 dpi: 40 mm → 319,69 → 320 Punkte → 40,0394 mm; 20 mm → 159,84 → 160 → 20,0197; + 3 = 23,0197; 2 Kopien
        var sample = Commands(Text(LanguageCases.Get("jscript", "sample")));
        Assert.Contains("S l1;0,0,20.0197,23.0197,40.0394", sample);
        Assert.Contains("A 2", sample);
        // Endlos: Abstand = Höhe; Schwarzmarke über den Reflexsensor unten (l2)
        Assert.Contains("S e;0,0,19.9813,19.9813,39.9627", Commands(Text(LanguageCases.Get("jscript", "continuous"))));
        Assert.Contains("S l2;0,0,19.9813,22.9813,39.9627", Commands(Text(LanguageCases.Get("jscript", "blackmark"))));
        // Nur Geschwindigkeit: keine Wärme; 3 Zoll/s → 76,2 → 76 mm/s, Schwärzung 21 → 8
        Assert.Contains("H 102", Commands(Text(LanguageCases.Get("jscript", "speed"))));
        Assert.Contains("H 76,8", Commands(Text(LanguageCases.Get("jscript", "speeddarkness"))));
        // Spenden
        Assert.Contains("P", Commands(Text(LanguageCases.Get("jscript", "peeloff"))));
    }

    [Theory]
    [InlineData(0, -20)]
    [InlineData(1, -19)]
    [InlineData(14, -1)]
    [InlineData(15, 0)]
    [InlineData(16, 1)]
    [InlineData(17, 3)]
    [InlineData(20, 7)]
    [InlineData(21, 8)]
    [InlineData(30, 20)]
    [InlineData(99, 20)]
    [InlineData(-5, -20)]
    public void Waerme_aus_der_Schwaerzung(int darkness, int heat) => Assert.Equal(heat, JscriptWriter.Heat(darkness));

    [Theory]
    [InlineData(1, 25)]
    [InlineData(2, 51)]
    [InlineData(4, 102)]
    [InlineData(6, 152)]
    [InlineData(12, 305)]
    [InlineData(14, 356)]
    public void Geschwindigkeit_in_ganzen_mm_je_Sekunde(int ips, int mmPerSecond) => Assert.Equal(mmPerSecond, JscriptWriter.SpeedMmPerSecond(ips));

    [Fact]
    public void Bildnamen_haben_hoechstens_acht_Zeichen()
    {
        Assert.Equal("PLK00000", JscriptWriter.ImageName(0));
        Assert.Equal("PLK00042", JscriptWriter.ImageName(42));
        Assert.Equal("PLK99999", JscriptWriter.ImageName(99_999));
        Assert.Equal("PLK00000", JscriptWriter.ImageName(100_000));
        Assert.Equal("PLK23456", JscriptWriter.ImageName(123_456));
        Assert.All(new[] { 0, 7, 99_999, int.MaxValue }, i => Assert.Equal(8, JscriptWriter.ImageName(i).Length));
    }

    [Fact]
    public void ESC_in_Bilddaten_wird_verdoppelt()
    {
        Assert.Equal([0x01, 0x1B, 0x1B, 0x02], JscriptWriter.Escaped([0x01, 0x1B, 0x02]));
        Assert.Equal([0x1B, 0x1B, 0x1B, 0x1B], JscriptWriter.Escaped([0x1B, 0x1B]));
        Assert.Equal([0x41], JscriptWriter.Escaped([0x41]));

        // 283 Punkte breit: die Breite 0x011B steht im BMP-Kopf (Bytes 18 … 21: 1B 01 00 00)
        var item = LanguageCases.Get("jscript", "escbytes");
        var bytes = Bytes(item);
        var (bmp, _) = Image(bytes, 0);
        Assert.Equal(283, BitConverter.ToInt32(bmp, 18));
        string text = Encoding.Latin1.GetString(bytes);
        int start = text.IndexOf(Esc + ".", StringComparison.Ordinal) + 2;
        Assert.Equal("BM", text.Substring(start, 2));
        // gesendet: 1B 1B 01 00 00 an der Stelle der Breite
        Assert.Equal("\u001B\u001B\u0001\0\0", text.Substring(start + 18, 5));
    }

    [Fact]
    public void Handfall_kleines_Etikett_Byte_fuer_Byte()
    {
        // 5 × 5 mm bei 203 dpi, Punktraster 203/25,4 = 7,9921 je mm: 5 mm → 39,96 → 40 Punkte → 40·25,4/203 = 5,0049 mm.
        // Ohne Objekte ein weißes Bild: BMP 62 Byte Kopf, 40 Zeilen zu 5 Byte, aufgefüllt auf 8 → 320 Byte, zusammen 382.
        // Punkte je Meter: round(203 / 0,0254) = 7992 (0x1F38).
        var doc = C2Documents.Empty(203, 5, 5);
        var bytes = Bytes(C2Documents.Job(doc, 1, 3));
        Assert.Equal(SmallLabel(_ => { }, copies: 3), bytes);
    }

    [Fact]
    public void Handfall_8x2_Grafik_oben_links_Byte_fuer_Byte()
    {
        // Wie der weiße Handfall, nur ein Rechteck 8 × 1 Punkte oben links: Die oberste Bildzeile steht im BMP zuletzt
        // (Zeilen von unten nach oben), also Zeile 39 ab Byte 62 + 39 · 8 = 374. Ihr erstes Byte enthält die Punkte 0 … 7,
        // schwarz = Farbe 0 → 00h; die Bytes 1 … 4 bleiben FFh. Die zweite Zeile von oben (Zeile 38, ab Byte 366) bleibt
        // ganz weiß: FF FF FF FF FF.
        var bytes = Bytes(C2Documents.Job(C2Documents.TopLeftBar(), 1, 1));
        Assert.Equal(SmallLabel(bmp => bmp[374] = 0x00, copies: 1), bytes);
        var (image, _) = Image(bytes, 0);
        Assert.Equal([0x00, 0xFF, 0xFF, 0xFF, 0xFF], image[374..379]);
        Assert.Equal([0xFF, 0xFF, 0xFF, 0xFF, 0xFF], image[366..371]);
    }

    /// <summary>
    /// Die von Hand gerechneten Bytes eines Auftrags mit einem Etikett 5 × 5 mm bei 203 dpi (40 × 40 Punkte): zuerst ein
    /// weißes Bild, das <paramref name="draw"/> noch ändern kann, dann die Befehle mit <c>A</c> = <paramref name="copies"/>.
    /// </summary>
    private static byte[] SmallLabel(Action<byte[]> draw, int copies)
    {
        var expected = new List<byte>();
        expected.AddRange(Encoding.ASCII.GetBytes("d BMP;PLK00000\r\n\u001B."));
        var bmp = new byte[382];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        bmp[2] = 0x7E; bmp[3] = 0x01;           // Dateigröße 382
        bmp[10] = 62;                           // Beginn der Bilddaten
        bmp[14] = 40;                           // Größe des Informationskopfs
        bmp[18] = 40;                           // Breite
        bmp[22] = 40;                           // Höhe (positiv: Zeilen von unten nach oben)
        bmp[26] = 1;                            // Ebenen
        bmp[28] = 1;                            // Bit je Punkt
        bmp[34] = 0x40; bmp[35] = 0x01;         // Größe der Bilddaten 320
        bmp[38] = 0x38; bmp[39] = 0x1F;         // 7992 Punkte je Meter waagrecht
        bmp[42] = 0x38; bmp[43] = 0x1F;         // und senkrecht
        bmp[46] = 2;                            // zwei Farben
        bmp[58] = bmp[59] = bmp[60] = 0xFF;     // Farbe 1 weiß (Farbe 0 schwarz)
        for (int row = 0; row < 40; row++)
            for (int i = 0; i < 5; i++) bmp[62 + row * 8 + i] = 0xFF; // weiß, Auffüllung 0
        draw(bmp);
        expected.AddRange(bmp);
        expected.AddRange(Encoding.ASCII.GetBytes("\u001B.\r\nm m\r\nJ\r\nS l1;0,0,5.0049,8.0049,5.0049\r\nI 0,0,0;PLK00000\r\nA "
            + copies.ToString(CultureInfo.InvariantCulture) + "\r\ne IMG;PLK00000\r\n"));
        return [.. expected];
    }

    [Fact]
    public void Kopien_ueber_9999_gehen_in_mehreren_Bloecken_und_C_e_nur_im_letzten()
    {
        // 11 × 999 = 10 989 Etiketten ohne Zähler: Blöcke zu 9 999 und 990
        var commands = Commands(Text(LanguageCases.Get("jscript", "manycopies")));
        Assert.Equal(["A 9999", "A 990"], commands.Where(l => l.StartsWith("A ", StringComparison.Ordinal)));
        Assert.Equal(["d BMP;PLK00000", "d BMP;PLK00001"], commands.Where(l => l.StartsWith("d ", StringComparison.Ordinal)));
        Assert.Single(commands, "C e");
        Assert.True(commands.IndexOf("C e") > commands.IndexOf("A 9999"));
        Assert.Equal(JscriptWriter.MaxCopies, PrinterLanguages.CreateWriter(LanguageCases.Get("jscript", "manycopies").Document, PrinterLanguage.Jscript).CopiesPerBlock);
    }

    [Fact]
    public void Schnitt_am_Ende_mit_Zaehler_nur_im_letzten_Block()
    {
        var commands = Commands(Text(LanguageCases.Get("jscript", "cutendcounter")));
        Assert.Equal(3, commands.Count(l => l == "A 1"));
        Assert.Equal(["PLK00000", "PLK00001", "PLK00002"], commands.Where(l => l.StartsWith("I ", StringComparison.Ordinal)).Select(l => l[^8..]));
        Assert.Single(commands, "C e");
        Assert.Equal(commands.IndexOf("I 0,0,0;PLK00002") - 1, commands.IndexOf("C e"));
    }

    [Fact]
    public void Schneiden_nach_je_n_in_einem_Block()
    {
        // 3 × 2 = 6 Etiketten, alle 2: kein Rest, also kein C e
        var everyN = Commands(Text(LanguageCases.Get("jscript", "cuteveryn")));
        Assert.Contains("C 2", everyN);
        Assert.DoesNotContain("C e", everyN);
        Assert.Contains("A 6", everyN);
        // 5 Etiketten, alle 4, mit Schnitt nach dem letzten: C 4 und C e
        var rest = Commands(Text(LanguageCases.Get("jscript", "cuteverynrest")));
        Assert.Equal(rest.IndexOf("C 4") + 1, rest.IndexOf("C e"));
        Assert.Contains("A 5", rest);
        // ohne „nach dem letzten“ kein C e
        var item = LanguageCases.Get("jscript", "cuteverynrest");
        item.Document.Setup.Cutter!.CutAfterLast = false;
        Assert.DoesNotContain("C e", Commands(Text(item)));
        // Druckmodus Schneiden ohne Einstellungen: nach jedem Etikett
        Assert.Contains("C 1", Commands(Encoding.Latin1.GetString(Bytes(C2Documents.Job(C2Documents.CutterPrintMode(), 2, 1)))));
    }

    [Fact]
    public void Schneiden_nach_je_n_ueber_mehrere_Bloecke_ist_noch_nicht_gedruckt()
    {
        foreach (var job in new[] { C2Documents.EveryNWithCounter(), C2Documents.EveryNManyCopies() })
        {
            var ex = Assert.Throws<ZplException>(() => Bytes(job));
            var error = Assert.Single(ex.Errors);
            Assert.Contains("setup.cutter.count", error.Message, StringComparison.Ordinal);
            Assert.Contains(string.Format(CultureInfo.CurrentCulture, JscriptStrings.Jscript_CutCountOneBlock, JscriptWriter.MaxCopies.ToString("N0", CultureInfo.CurrentCulture)), error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Schwaerzung_ohne_Geschwindigkeit_ist_noch_nicht_gedruckt()
    {
        var doc = C2Documents.DarknessWithoutSpeed();
        Assert.Contains("setup.darkness", PrintSupport.Unsupported(doc, PrinterLanguage.Jscript));
        var ex = Assert.Throws<ZplException>(() => Bytes(C2Documents.Job(doc, 1, 1)));
        var error = Assert.Single(ex.Errors);
        Assert.Contains("setup.darkness", error.Message, StringComparison.Ordinal);
        Assert.Contains(JscriptStrings.Jscript_DarknessNeedsSpeed, error.Message, StringComparison.Ordinal);

        // Mit einem weiteren Fehler bleiben beide, die Schwärzung nur einmal
        doc.Setup.Dpi = 150;
        var both = Assert.Throws<ZplException>(() => Bytes(C2Documents.Job(doc, 1, 1)));
        Assert.Equal(2, both.Errors.Count);
        Assert.Single(both.Errors, e => e.Message.Contains("setup.darkness", StringComparison.Ordinal));
    }

    [Fact]
    public void Nicht_umsetzbare_Werte_sind_noch_nicht_gedruckt()
    {
        void Refused(LabelDocument doc, string path)
        {
            Assert.Contains(path, PrintSupport.Unsupported(doc, PrinterLanguage.Jscript));
            var ex = Assert.Throws<ZplException>(() => Bytes(C2Documents.Job(doc, 1, 1)));
            Assert.Contains(ex.Errors, e => e.Message.Contains(path, StringComparison.Ordinal));
        }

        Refused(C2Documents.CutterWithCondition(), "setup.cutter.condition");
        var change = C2Documents.Empty(203, 20, 10);
        change.Setup.Cutter = new CutterSettings { Mode = CutMode.OnVariableChange };
        Refused(change, "setup.cutter.mode");
        var quantity = C2Documents.Empty(203, 20, 10);
        quantity.Setup.Cutter = new CutterSettings { Mode = CutMode.VariableQuantity };
        Refused(quantity, "setup.cutter.mode");
        var tooMany = C2Documents.Empty(203, 20, 10);
        tooMany.Setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 10_000 };
        Refused(tooMany, "setup.cutter.count");
        foreach (var mode in new[] { PrintMode.DelayedCut, PrintMode.Rewind, PrintMode.Applicator, PrintMode.Kiosk })
        {
            var doc = C2Documents.Empty(203, 20, 10);
            doc.Setup.PrintMode = mode;
            Refused(doc, "setup.printMode");
        }
        // Schneidwerk mit Druckmodus Spenden passt nicht zusammen (wie beim ZPL-Erzeuger)
        var peelAndCut = C2Documents.Empty(203, 20, 10);
        peelAndCut.Setup.PrintMode = PrintMode.PeelOff;
        peelAndCut.Setup.Cutter = new CutterSettings { Mode = CutMode.EndOfJob };
        Refused(peelAndCut, "setup.printMode");
        // Was die Sprache nicht umsetzt, bleibt „noch nicht gedruckt“ (z. B. variable Länge, eigene ZPL)
        var variable = C2Documents.Empty(203, 20, 10);
        variable.Setup.VariableLength = new VariableLengthSettings();
        Assert.Contains("setup.variableLength", PrintSupport.Unsupported(variable, PrinterLanguage.Jscript));

        // Erlaubt: Abreißen, Spenden, Schneiden; Schnitt am Ende und nach je n
        foreach (var mode in new PrintMode?[] { null, PrintMode.TearOff, PrintMode.PeelOff, PrintMode.Cutter })
        {
            var doc = C2Documents.Empty(203, 20, 10);
            doc.Setup.PrintMode = mode;
            Assert.Empty(PrintSupport.Unsupported(doc, PrinterLanguage.Jscript));
        }
    }

    [Fact]
    public void Auftragseinstellungen_und_unbegrenzte_Menge_gibt_es_nicht()
    {
        var job = new PrintJob(C2Documents.CutterPrintMode(), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>())
        {
            Settings = new Plakette.Core.Printing.Jobs.JobSettings { Sets = 2 },
        };
        Assert.Throws<ZplException>(() => Bytes(job));
        var info = PrinterLanguageCatalog.Find(PrinterLanguage.Jscript)!;
        Assert.False(info.Capabilities.UnlimitedPrint);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Bild_im_Auftrag_ist_genau_die_Vorschau(string name)
    {
        // Selbstprüfung (die unabhängige Querprüfung macht C3): je Block das BMP aus den Bytes = Vorschau im Punktraster dpi/25,4
        var item = LanguageCases.Get("jscript", name);
        var bytes = Bytes(item);
        var doc = item.Document;
        var job = item.Job();
        var engine = LabelDataEngine.ForJob(job, new C2Documents.FixedClock());
        int blocks = Encoding.Latin1.GetString(bytes).Split("d BMP;").Length - 1;
        int offset = 0;
        for (int block = 0; block < blocks; block++)
        {
            var (bmp, next) = Image(bytes, offset);
            offset = next;
            int index = engine.DependsOnIndex ? block : 0;
            Assert.Equal(Preview(doc, engine.Resolve(index)), Decode(bmp));
        }
    }

    /// <summary>Das n-te geladene Bild (entdoppelt) und die Stelle nach seinem Ende.</summary>
    private static (byte[] Bmp, int Next) Image(byte[] bytes, int from)
    {
        int start = IndexOf(bytes, [0x1B, (byte)'.'], from) + 2;
        var data = new List<byte>();
        int i = start;
        while (true)
        {
            if (bytes[i] == 0x1B && bytes[i + 1] == 0x1B)
            {
                data.Add(0x1B);
                i += 2;
            }
            else if (bytes[i] == 0x1B && bytes[i + 1] == (byte)'.')
            {
                break;
            }
            else
            {
                data.Add(bytes[i++]);
            }
        }
        return ([.. data], i + 2);
    }

    private static int IndexOf(byte[] bytes, byte[] pattern, int from)
    {
        for (int i = from; i <= bytes.Length - pattern.Length; i++)
            if (bytes.AsSpan(i, pattern.Length).SequenceEqual(pattern)) return i;
        throw new InvalidOperationException("nicht gefunden");
    }

    /// <summary>Das BMP als Punkte (true = schwarz, Farbe 0) Zeile für Zeile von oben.</summary>
    private static string Decode(byte[] bmp)
    {
        int width = BitConverter.ToInt32(bmp, 18), height = BitConverter.ToInt32(bmp, 22), offset = BitConverter.ToInt32(bmp, 10);
        int stride = ((width + 7) / 8 + 3) / 4 * 4;
        var sb = new StringBuilder(width * height + height);
        for (int y = 0; y < height; y++)
        {
            int row = offset + (height - 1 - y) * stride;
            for (int x = 0; x < width; x++) sb.Append((bmp[row + x / 8] & (0x80 >> (x % 8))) == 0 ? '#' : '.');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Die Vorschau im Punktraster von cab JScript, in der Lage des Drucks (Verschiebung, Drehung).</summary>
    private static string Preview(LabelDocument doc, ResolvedLabel data)
    {
        var pitch = PrinterLanguageCatalog.Pitch(PrinterLanguage.Jscript, doc.Setup.Dpi);
        using var bitmap = LabelRenderer.Render(doc, data, new RenderOptions { DotsPerMm = JscriptLanguage.DotsPerMm });
        var mono = MonoBitmap.From(bitmap);
        int w = Units.ToDots(doc.Setup.WidthMm, pitch), h = Units.ToDots(doc.Setup.HeightMm, pitch);
        int ox = Units.ToDots(doc.Setup.OffsetXMm, pitch), oy = Units.ToDots(doc.Setup.OffsetYMm, pitch);
        var placed = new MonoBitmap(w, h);
        placed.Or(mono, ox, oy);
        if (doc.Setup.Rotate180) placed = placed.Rotate180();
        var sb = new StringBuilder(w * h + h);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) sb.Append(placed.Get(x, y) ? '#' : '.');
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
