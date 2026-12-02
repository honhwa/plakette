// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Zpl;
using static Plakette.Tests.Zpl.Independent.ZplReferenceReader;

namespace Plakette.Tests.Zpl.Independent;

/// <summary>
/// Prüft das gesendete ZPL mit dem unabhängigen Leser <see cref="ZplReferenceReader"/> (ZPL-007): Für jede Barcode-Art,
/// die als Druckerelement geht, muss der Drucker laut Referenz genau den gewollten Inhalt kodieren; Feldblöcke müssen
/// die Zeilen der Vorschau ergeben, Druckerzähler von Etikett zu Etikett zählen. Die erwarteten Nachrichten stehen von
/// Hand in den Fällen (aus den Normen), nicht aus Plakettes Kodierern.
/// </summary>
public sealed class IndependentZplTests
{
    private const char Gs = '\u001D';
    private const char Rs = '\u001E';

    private static string Write(params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 120, HeightMm = 80 } };
        doc.Items.AddRange(items);
        return ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
    }

    private static BarcodeItem Barcode(Symbology symbology, string content) =>
        new() { Symbology = symbology, Content = content, X = 5, Y = 5, HeightMm = 10, ModuleWidthDots = 2, Id = "bc" };

    /// <summary>Die Barcodefelder des einzigen Formats; jedes ohne Problem laut Referenz.</summary>
    private static List<ZplReferenceField> BarcodeFields(string zpl)
    {
        var format = Assert.Single(Read(zpl));
        Assert.True(format.Utf8, "^CI28 fehlt");
        foreach (var field in format.Fields) Assert.True(field.Problems.Count == 0, string.Join("; ", field.Problems) + "\n" + zpl);
        return format.Fields.Where(f => f.Barcode is not null).ToList();
    }

    private static string Message(string zpl) => string.Concat(BarcodeFields(zpl).Select(f => f.Message ?? "<keine Nachricht>"));

    private static string Fnc(string s) => s.Replace("<FNC1>", Fnc1.ToString(), StringComparison.Ordinal);

    /// <summary>Fälle: Name, Typ, Inhalt im Modell, erwartete Nachricht des Lesers (FNC1 als &lt;FNC1&gt;).</summary>
    public static TheoryData<string, Symbology, string, string> Cases()
    {
        var gtin = "0952123454321";
        return new()
        {
            // Code 128: Codesatz A als Ziffernpaare (ZPL-001), „>“ als >0 (ZPL-002), Steuerzeichen, ^ und ~
            { "code128_auto", Symbology.Code128, "PLAKETTE-0815", "PLAKETTE-0815" },
            { "code128a", Symbology.Code128A, "ABC123", "ABC123" },
            { "code128a_ctrl", Symbology.Code128A, "AB\tCD\r\n", "AB\tCD\r\n" },
            { "code128_ctrl_gt", Symbology.Code128, "AB\tCD>x", "AB\tCD>x" },
            { "code128_gt_digits", Symbology.Code128, "AB>12", "AB>12" },
            { "code128_caret_tilde_del", Symbology.Code128B, "a^b~c\u007Fd>e", "a^b~c\u007Fd>e" },
            { "code128_lower_then_ctrl", Symbology.Code128, "abc\u0004def", "abc\u0004def" },
            { "code128_ctrl_then_lower", Symbology.Code128, "\u0001\u0002abcdef", "\u0001\u0002abcdef" },
            { "code128_digits_mixed", Symbology.Code128, "AB123456CD7", "AB123456CD7" },
            { "code128b", Symbology.Code128B, "Plakette 128", "Plakette 128" },
            { "code128c", Symbology.Code128C, "123456", "123456" },
            { "code128_fnc1", Symbology.Code128, SpecialCharacters.Fnc1 + "0109521234543213", "<FNC1>0109521234543213" },
            { "gs1_128", Symbology.Gs1_128, "(01)09521234543213(10)ABC", "<FNC1>0109521234543213" + "10ABC" },
            { "gs1_128_separator", Symbology.Gs1_128, "(10)ABC(01)09521234543213", "<FNC1>10ABC<FNC1>0109521234543213" },
            { "ean14", Symbology.Ean14, gtin, "<FNC1>01" + gtin + ZplReferenceBarcodes.GtinCheck(gtin) },
            { "sscc18", Symbology.Sscc18, "00401234560000001", "<FNC1>00" + "00401234560000001" + ZplReferenceBarcodes.GtinCheck("00401234560000001") },
            // Code 39, Code 93
            { "code39", Symbology.Code39, "PLAKETTE-39", "PLAKETTE-39" },
            { "code93", Symbology.Code93, "PLAKETTE 93", "PLAKETTE 93" },
            // EAN/UPC (Prüfziffer rechnet der Drucker) und Zusatzcodes
            { "ean13", Symbology.Ean13, "590123412345", "5901234123457" },
            { "ean13_full", Symbology.Ean13, "5901234123457", "5901234123457" },
            { "ean8", Symbology.Ean8, "9638507", "96385074" },
            { "upca", Symbology.UpcA, "03600029145", "036000291452" },
            { "upce", Symbology.UpcE, "0123456", "0" + "123456" + ZplReferenceBarcodes.GtinCheck("0" + "12345" + "00006") },
            { "bookland", Symbology.Bookland, "978030640615", "9780306406157" },
            { "ean13_plus2", Symbology.Ean13Plus2, "590123412345712", "590123412345712" },
            { "ean13_plus5", Symbology.Ean13Plus5, "590123412345752495", "590123412345752495" },
            { "ean8_plus2", Symbology.Ean8Plus2, "9638507412", "9638507412" },
            { "upca_plus5", Symbology.UpcAPlus5, "03600029145252495", "036000291452" + "52495" },
            // 2 aus 5, Codabar, MSI, Plessey
            { "itf", Symbology.Interleaved2of5, "12345678", "12345678" },
            { "itf14", Symbology.Itf14, "1234567890123", "12345678901231" },
            { "itf16", Symbology.Itf16, "123456789012345", "123456789012345" + ZplReferenceBarcodes.GtinCheck("123456789012345") },
            { "codabar", Symbology.Codabar, "A40156B", "A40156B" },
            { "msi", Symbology.Msi, "1234567", "1234567" },
            { "plessey", Symbology.Plessey, "12AB", "12AB" },
            // 2D
            { "qr", Symbology.QrCode, "PLAKETTE QR 0815", "PLAKETTE QR 0815" },
            { "qr_digital_link", Symbology.Gs1DigitalLinkQr, "(01)09521234543213(10)ABC", "https://id.gs1.org/01/09521234543213/10/ABC" },
            { "datamatrix", Symbology.DataMatrix, "PLAKETTE DM", "PLAKETTE DM" },
            { "datamatrix_fnc1", Symbology.DataMatrix, SpecialCharacters.Fnc1 + "0109521234543213", "<FNC1>0109521234543213" },
            { "gs1_datamatrix", Symbology.Gs1DataMatrix, "(10)ABC(01)09521234543213", "<FNC1>10ABC<FNC1>0109521234543213" },
            { "datamatrix_digital_link", Symbology.Gs1DigitalLinkDataMatrix, "(01)09521234543213", "https://id.gs1.org/01/09521234543213" },
            { "pdf417", Symbology.Pdf417, "PLAKETTE PDF417", "PLAKETTE PDF417" },
            { "micropdf417", Symbology.MicroPdf417, "PLAKETTE", "PLAKETTE" },
            { "aztec", Symbology.Aztec, "PLAKETTE AZTEC", "PLAKETTE AZTEC" },
            { "maxicode4", Symbology.MaxiCode, "PLAKETTE MAXICODE", "PLAKETTE MAXICODE" },
        };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Drucker_kodiert_den_gewollten_Inhalt(string name, Symbology symbology, string content, string expected)
    {
        var item = Barcode(symbology, content);
        Assert.True(ZplWriter.NativeSupport(item, content, 203) is null, name + ": kein Druckerelement");
        string zpl = Write(item);
        Assert.Equal(Fnc(expected), Message(zpl));
    }

    [Fact]
    public void Code_128_Zeichen_des_Druckers_gleich_der_Vorschau()
    {
        // Gleiche Symbolwerte = gleiche Breite und gleiche Codesätze wie die Vorschau
        foreach (var (symbology, content) in new[] { (Symbology.Code128A, "ABC123"), (Symbology.Code128, "AB\tCD>x"), (Symbology.Code128, "a^b~c"), (Symbology.Gs1_128, "(10)ABC(01)09521234543213") })
        {
            var item = Barcode(symbology, content);
            using var drawing = Plakette.Core.Rendering.BarcodeDrawing.Create(item, content, 203);
            var preview = drawing.Result.Symbol!.Code128Symbols!;
            var field = Assert.Single(BarcodeFields(Write(item)));
            Assert.Equal(preview, field.Code128Values);
        }
    }

    [Theory]
    [InlineData(">:AB>473CD", "AB\tCD")]
    [InlineData(">9333435171819", "ABC123")]
    [InlineData(">:AB>0CD><EF>=GH", "AB>CD^EF~GH")]
    [InlineData(">;1234>6AB>7>4c33", "1234ABcA")]
    public void Code_128_manuell_wie_ZPL(string content, string expected)
    {
        var item = Barcode(Symbology.Code128, content);
        item.Code128Mode = Code128Mode.Manual;
        Assert.Equal(expected, Message(Write(item)));
    }

    [Fact]
    public void Code_39_Full_ASCII_und_Pruefziffer()
    {
        var full = Barcode(Symbology.Code39FullAscii, "Ab-c");
        Assert.Equal("Ab-c", ZplReferenceBarcodes.Code39FullAscii(Message(Write(full))));
        var check = Barcode(Symbology.Code39, "CODE39");
        check.CheckDigit = true;
        // Modulo 43 von „CODE39“: C12 O24 D13 E14 3 9 = 75 → 75 mod 43 = 32 = „W“
        Assert.Equal("CODE39W", Message(Write(check)));
    }

    [Fact]
    public void Code_32_als_Basis_32()
    {
        // 12345678 + Prüfziffer 8 (ungerade Stellen 16, gerade verdoppelt 22) = 123456788, zur Basis 32 ohne Vokale
        string message = Message(Write(Barcode(Symbology.Code32, "12345678")));
        const string digits = "0123456789BCDFGHJKLMNPQRSTUVWXYZ";
        long value = message.Aggregate(0L, (v, c) => v * 32 + digits.IndexOf(c, StringComparison.Ordinal));
        Assert.Equal(123456788, value);
    }

    [Fact]
    public void MSI_mit_Pruefziffer_Modulo_10()
    {
        var item = Barcode(Symbology.Msi, "1234567");
        item.CheckDigit = true;
        Assert.Equal("12345674", Message(Write(item)));
    }

    [Fact]
    public void Postdienste_und_DataBar_nur_auf_Wunsch_als_Druckerelement()
    {
        var postnet = Barcode(Symbology.Postnet, "12345");
        postnet.PrintMode = PrintElementMode.AlwaysElement;
        Assert.StartsWith("12345", Message(Write(postnet)), StringComparison.Ordinal);
        var databar = Barcode(Symbology.Gs1DataBar, "0952123454321");
        databar.PrintMode = PrintElementMode.AlwaysElement;
        Assert.Contains("0952123454321", Message(Write(databar)), StringComparison.Ordinal);
    }

    [Fact]
    public void MaxiCode_Modus_3_Postleitzahl_auf_sechs_Zeichen()
    {
        // ZPL-004: hpm aaabbbcccccc – fünf Zeichen werden mit einem Leerzeichen aufgefüllt, sonst verbrauchte der Drucker
        // das „[“ des Kopfes als sechstes Zeichen
        string content = "[)>" + Rs + "01" + Gs + "96" + "76131" + Gs + "276" + Gs + "066" + Gs + "1Z12345678" + Gs + "UPSN" + Rs + "\u0004";
        var item = Barcode(Symbology.MaxiCode, content);
        item.MaxiCodeMode = 3;
        string zpl = Write(item);
        Assert.Contains("^FD06627676131 [)>", zpl, StringComparison.Ordinal);
        Assert.Equal("[)>" + Rs + "01" + Gs + "96" + "76131 " + Gs + "276" + Gs + "066" + Gs + "1Z12345678" + Gs + "UPSN" + Rs + "\u0004", Message(zpl));
    }

    [Fact]
    public void MaxiCode_Modus_2_mit_neun_Ziffern_als_Druckerelement_sonst_Grafik()
    {
        string Content(string postal) => "[)>" + Rs + "01" + Gs + "96" + postal + Gs + "840" + Gs + "001" + Gs + "1Z00004951" + Gs + "UPSN" + Rs + "\u0004";
        var nine = Barcode(Symbology.MaxiCode, Content("152382802"));
        nine.MaxiCodeMode = 2;
        Assert.Equal(Content("152382802"), Message(Write(nine)));
        // Fünf Ziffern: ^BD verlangt neun („0000“ ohne Erweiterung) – das wäre eine andere Postleitzahl als in der Vorschau
        var five = Barcode(Symbology.MaxiCode, Content("15238"));
        five.MaxiCodeMode = 2;
        Assert.Equal("content", ZplWriter.NativeSupport(five, five.Content, 203));
        Assert.Contains("^GFA", Write(five), StringComparison.Ordinal);
    }

    [Fact]
    public void Jede_Barcode_Art_die_als_Druckerelement_geht_ist_abgedeckt()
    {
        // Wer eine Symbologie neu als Druckerelement freischaltet, muss sie hier mit einem Fall prüfen
        var covered = Cases().Select(c => (Symbology)c[1]).ToHashSet();
        covered.UnionWith([Symbology.Code39FullAscii, Symbology.Code32, Symbology.MaxiCode, Symbology.Postnet, Symbology.Planet,
            Symbology.Gs1DataBar, Symbology.Gs1DataBarExpandedStacked,
            // wie EAN-14 bzw. SSCC-18 über ^BC mit FNC1 (dieselben Wege im Writer)
            Symbology.Dun14, Symbology.UpcCaseCode, Symbology.Sscc,
            // wie EAN-13/EAN-8/UPC-A/UPC-E mit Zusatzcode (^BS)
            Symbology.Ean8Plus5, Symbology.UpcAPlus2, Symbology.UpcEPlus2, Symbology.UpcEPlus5, Symbology.Code39TriOptic]);
        foreach (var symbology in Enum.GetValues<Symbology>())
        {
            if (covered.Contains(symbology)) continue;
            foreach (string sample in new[] { "12345678", "PLAKETTE", "0123456789012" })
                Assert.True(ZplWriter.NativeSupport(Barcode(symbology, sample), sample, 203) is not null, symbology + " geht als Druckerelement, ist aber nicht geprüft");
        }
    }

    // ================= Feldblock und Klarschrift =================

    [Theory]
    [InlineData(Rotation.R0)]
    [InlineData(Rotation.R90)]
    [InlineData(Rotation.R180)]
    [InlineData(Rotation.R270)]
    public void Feldblock_bricht_an_den_Zeilen_der_Vorschau_um(Rotation rotation)
    {
        // ZPL-003: \& unter ^FH\ verbrauchte ^FH; jetzt ergibt jede Zeile der Vorschau eine Zeile am Drucker
        var item = new TextItem { Content = "Zeile eins\nZeile_zwei & ^drei~", BoxWidthMm = 60, MaxLines = 3, FontHeightMm = 4, X = 10, Y = 10, Rotation = rotation, Id = "t" };
        var format = Assert.Single(Read(Write(item)));
        var field = Assert.Single(format.Fields, f => f.FieldBlock is not null);
        Assert.Empty(field.Problems);
        Assert.Equal(["Zeile eins", "Zeile_zwei & ^drei~"], field.Lines);
    }

    [Fact]
    public void Feldblock_mit_Backslash_geht_als_Grafik()
    {
        // ZPL-012: ^FB liest jeden Backslash als Steuerfolge, \\ ergibt laut Referenz nur unter ^CI13 einen Backslash
        var item = new TextItem { Content = "C:\\Etiketten\\neu", BoxWidthMm = 60, MaxLines = 2, FontHeightMm = 4, X = 10, Y = 10, Id = "t" };
        var format = Assert.Single(Read(Write(item)));
        Assert.DoesNotContain(format.Fields, f => f.FieldBlock is not null);
        Assert.Contains(format.Fields, f => f.Graphic);
    }

    [Fact]
    public void Klarschrift_mit_Unterstrich_und_Barcode_mit_Backslash()
    {
        var item = Barcode(Symbology.Code128, "AB_CD");
        var format = Assert.Single(Read(Write(item)));
        var text = Assert.Single(format.Fields, f => f.FieldBlock is not null);
        Assert.Empty(text.Problems);
        Assert.Equal(["AB_CD"], text.Lines);
        // Ohne Klarschrift geht ein Backslash im Code 128 als Druckerelement (^FH\ maskiert ihn), mit ihr als Grafik
        var slash = Barcode(Symbology.Code128, "A\\B");
        slash.HumanReadable = HumanReadablePosition.None;
        Assert.Equal("A\\B", Message(Write(slash)));
        var slashText = Barcode(Symbology.Code128, "A\\B");
        Assert.Equal("content", ZplWriter.NativeSupport(slashText, slashText.Content, 203));
    }

    // ================= Druckerzähler =================

    [Fact]
    public void Druckerzaehler_mit_Praefix_und_Suffix_zaehlt_von_Etikett_zu_Etikett()
    {
        // ZPL-005: die Schrittweite steht rechtsbündig unter der Maske; unter den Stellen des Suffixes stehen Nullen
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 80, HeightMm = 30 }, Variables = [new CounterVariable { Name = "Nr", Start = 41, Digits = 6, Prefix = "A-", Suffix = "-Z", PrinterCounter = PrinterResourceUse.Always }] };
        doc.Items.Add(new TextItem { Content = "{Nr}", X = 5, Y = 5, FontHeightMm = 4, Id = "c" });
        string zpl = ZplWriter.WriteJob(new Plakette.Core.Printing.PrintJob(doc, 3, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock());
        var format = Assert.Single(Read(zpl));
        var field = Assert.Single(format.Fields, f => f.SerialMask is not null);
        Assert.Equal(["A-000041-Z", "A-000042-Z", "A-000043-Z"], SerialValues(field, format.Quantity));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    }
}
