// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Rendering;

/// <summary>B5: Druckerschriften, Schriftliste, Schriftzuordnung, geladene Schriften, Inhaltsmaske, Bidi und Formung.</summary>
[Collection("Schriften")]
public sealed class TextFontsB5Tests
{
    [Fact]
    public void Bitmap_Schriften_haben_die_Matrizen_der_ZPL_Referenz()
    {
        Assert.Equal(new BitmapFontMatrix(9, 5, 1, 7), PrinterFonts.Matrix("A", 203));
        Assert.Equal(new BitmapFontMatrix(11, 7, 2, 11), PrinterFonts.Matrix("b", 203));
        Assert.Equal(new BitmapFontMatrix(18, 10, 2, 14), PrinterFonts.Matrix("D", 600));
        Assert.Equal(28, PrinterFonts.Matrix("E", 203)!.Height);
        Assert.Equal(42, PrinterFonts.Matrix("E", 300)!.Height);
        Assert.True(PrinterFonts.Matrix("E", 300)!.Estimated);
        Assert.Equal(new BitmapFontMatrix(21, 13, 6, 21), PrinterFonts.Matrix("H", 203));
        Assert.Equal(new BitmapFontMatrix(60, 40, 8, 48), PrinterFonts.Matrix("G", 203));
        Assert.Null(PrinterFonts.Matrix("0", 203));
    }

    [Theory]
    [InlineData(9, 9, 1)]
    [InlineData(14, 9, 2)]
    [InlineData(13, 9, 1)]
    [InlineData(1, 9, 1)]
    [InlineData(500, 9, 10)]
    public void Vergroesserung_rundet_auf_die_naechste_Rasterhoehe(int requested, int baseDots, int expected)
    {
        Assert.Equal(expected, PrinterFonts.Magnification(requested, baseDots));
    }

    [Fact]
    public void Druckerschriften_kennen_Namen_Arten_und_Rasterhoehen()
    {
        Assert.Equal(PrinterFontKind.Scalable, PrinterFonts.Find(null)!.Kind);
        Assert.Equal(PrinterFontKind.Bitmap, PrinterFonts.Find(" c ")!.Kind);
        Assert.Equal(PrinterFontKind.NotYetShown, PrinterFonts.Find("P")!.Kind);
        Assert.Equal(PrinterFontKind.NotYetShown, PrinterFonts.Find("GS")!.Kind);
        Assert.Equal(PrinterFontKind.Loaded, PrinterFonts.Find("e:arial.ttf")!.Kind);
        Assert.Equal("E:ARIAL.TTF", PrinterFonts.Find("e:arial.ttf")!.Name);
        Assert.Null(PrinterFonts.Find("X"));
        Assert.Null(PrinterFonts.Find("E:"));
        Assert.True(PrinterFonts.Find("B")!.UppercaseOnly);
        Assert.Equal([9, 18, 27, 36, 45, 54, 63, 72, 81, 90], PrinterFonts.RasterHeights("A", 203));
        Assert.Equal(10, PrinterFonts.RasterWidths("A", 203).Count);
        Assert.Empty(PrinterFonts.RasterHeights("0", 203));
    }

    [Theory]
    [InlineData("Grüße Ærø", PrinterFontKind.Bitmap, true)]
    [InlineData("€", PrinterFontKind.Scalable, true)]
    [InlineData("€", PrinterFontKind.Bitmap, false)]
    [InlineData("Łódź", PrinterFontKind.Scalable, false)]
    [InlineData("你好", PrinterFontKind.Scalable, false)]
    [InlineData("a\nb", PrinterFontKind.Scalable, true)]
    public void Zeichensatz_der_Druckerschriften_unter_CI28(string text, PrinterFontKind kind, bool native)
    {
        Assert.Equal(native, PrinterFonts.IsNativeText(text, kind));
    }

    [Fact]
    public void Schriftliste_hat_Druckerschriften_und_Systemschriften_mit_Filter()
    {
        var printerOnly = FontCatalog.Entries(printerFontsOnly: true, ["E:EIGENE.TTF"]);
        Assert.All(printerOnly, e => Assert.True(e.IsPrinterFont));
        Assert.Equal(["0", "A", "B", "C", "D", "E", "F", "G", "H"], printerOnly.Take(9).Select(e => e.Name));
        Assert.Contains(printerOnly, e => e.Name == "E:EIGENE.TTF");
        Assert.DoesNotContain(printerOnly, e => e.Name == "P");
        var all = FontCatalog.Entries(printerFontsOnly: false);
        Assert.Contains(all, e => !e.IsPrinterFont && e.Name == "Inter");
        Assert.True(all.Count > printerOnly.Count - 1);
        Assert.Equal(FontCatalog.SystemFamilies.Order(StringComparer.OrdinalIgnoreCase), FontCatalog.SystemFamilies);
    }

    [Theory]
    [InlineData("AD951", "**C - **/*/", "*", "ADC - 95/1/")]
    [InlineData("AD", "**-**", "*", "AD")]
    [InlineData("ABCDEF", "**-**", "*", "AB-CDEF")]
    [InlineData("12\n34", "#-#", "#", "1-2\n34")]
    [InlineData("12", "(##) *", "#", "(12) *")]
    [InlineData("", "**", "*", "")]
    public void Inhaltsmaske_ersetzt_Maskenzeichen_der_Reihe_nach(string data, string mask, string maskCharacter, string expected)
    {
        Assert.Equal(expected, ContentMask.Apply(mask, maskCharacter, data));
        Assert.Equal(data, ContentMask.Apply(null, data));
    }

    [Fact]
    public void Inhaltsmaske_wirkt_in_Vorschau_und_Druck()
    {
        var text = new TextItem { Id = "t", X = 1, Y = 1, Content = "{Nr}", Rules = new ContentRules { Mask = "**C - **/*/" } };
        var doc = new LabelDocument { Items = [text] };
        var data = new ResolvedLabel(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Nr"] = "AD951" });
        using var arrangement = LabelArrangement.Arrange(doc, data, RenderTarget.Print);
        Assert.Equal("ADC - 95/1/", Assert.Single(arrangement.Items).Content);
        Assert.Contains("^FDADC - 95/1/^FS", ZplWriter.Write(doc, data, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Inhaltsregeln_pruefen_auch_Texte()
    {
        // Zusammenführung B5/B6: erlaubte Zeichen und Längen gelten für Texte wie für Barcodes (eine Umsetzung)
        var text = new TextItem { Id = "t", X = 1, Y = 1, Content = "{Nr}", Rules = new ContentRules { Allowed = AllowedCharacters.Digits, MaxLength = 4 } };
        var doc = new LabelDocument { Items = [text] };
        ResolvedLabel Data(string value) => new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Nr"] = value });
        using (var ok = LabelArrangement.Arrange(doc, Data("1234"), RenderTarget.Print))
            Assert.Null(Assert.Single(ok.Items).Error);
        using (var tooLong = LabelArrangement.Arrange(doc, Data("12345"), RenderTarget.Print))
            Assert.Equal("Der Inhalt darf höchstens 4 Zeichen haben, nicht 5.", Assert.Single(tooLong.Items).Error);
        using (var letters = LabelArrangement.Arrange(doc, Data("12A"), RenderTarget.Print))
            Assert.Equal("Die Inhaltsregeln des Objekts erlauben „A“ nicht.", Assert.Single(letters.Items).Error);
    }

    [Fact]
    public void Bidi_ordnet_Laeufe_von_rechts_nach_links()
    {
        // Lateinisch – Hebräisch – Lateinisch in einem Absatz von links nach rechts
        var runs = Bidi.VisualRuns("ab אב cd", rightToLeft: false);
        Assert.Equal([0, 1, 0], runs.Select(r => r.Level & 1));
        Assert.Equal("אב", "ab אב cd".Substring(runs[1].Start, runs[1].Length));
        // Absatz von rechts nach links: das hebräische Zeichen steht rechts, „abc 12“ bleibt ein Lauf von links nach rechts (W7)
        string text = "א abc 12";
        var visual = Bidi.VisualRuns(text, rightToLeft: true).Select(r => text.Substring(r.Start, r.Length)).ToList();
        Assert.Equal("abc 12", visual[0]);
        Assert.Equal("א ", visual[^1]);
        // Hebräisch mit Zahl: die Zahl bleibt von links nach rechts, steht aber links vom Wort
        string number = "אב 123";
        var numberRuns = Bidi.VisualRuns(number, rightToLeft: true);
        Assert.Equal("123", number.Substring(numberRuns[0].Start, numberRuns[0].Length));
        Assert.Equal(2, numberRuns[0].Level);
        // Rein lateinisch ohne Richtung: ein Lauf
        Assert.Single(Bidi.VisualRuns("abc", false));
        Assert.True(Bidi.HasRightToLeft("x ا"));
        Assert.False(Bidi.HasRightToLeft("abc 123"));
        Assert.True(Bidi.NeedsShaping("नमस्ते"));
        Assert.True(Bidi.NeedsShaping("é"));
        Assert.False(Bidi.NeedsShaping("Grüße"));
    }

    [Fact]
    public void HarfBuzz_formt_kombinierende_Zeichen_mit_Inter()
    {
        using var font = new SKFont(EmbeddedFonts.InterRegular, 40);
        var shaped = TextShaper.Shape(font, "éx", rightToLeft: false);
        Assert.NotNull(shaped);
        Assert.True(shaped.Advance > 0);
        Assert.Equal(shaped.Glyphs.Length, shaped.Positions.Length);
        Assert.All(shaped.Glyphs, g => Assert.NotEqual((ushort)0, g));
    }

    [Fact]
    public void HarfBuzz_liefert_rechts_nach_links_in_sichtbarer_Reihenfolge()
    {
        var hebrew = EmbeddedFonts.Fallback(0x05D0, false, false);
        if (hebrew is null) return; // Ohne hebräische Systemschrift (manche Linux-Container) nichts zu prüfen
        using var font = new SKFont(hebrew, 40);
        var shaped = TextShaper.Shape(font, "אבג", rightToLeft: true);
        Assert.NotNull(shaped);
        // Die erste Glyphe von links ist das letzte Zeichen im Text
        Assert.Equal([2, 1, 0], shaped.Clusters);
    }

    [Fact]
    public void Rechts_nach_links_setzt_die_Grafikschrift_gespiegelt_in_der_Reihenfolge()
    {
        var hebrew = EmbeddedFonts.Fallback(0x05D0, false, false);
        if (hebrew is null) return;
        var item = new TextItem { Font = TextFont.Graphic, Content = "אבג 12", RightToLeft = true };
        using var block = TextBlock.Create(item, item.Content, 203);
        Assert.Null(block.Error);
        Assert.True(block.Width > 0);
        // Die Druckerschrift mit rechts nach links geht als Grafik (mit Formung)
        var printer = new TextItem { Content = "abc", RightToLeft = true };
        using var printerBlock = TextBlock.Create(printer, printer.Content, 203);
        Assert.False(printerBlock.Spec.Native);
    }

    [Fact]
    public void Schriftzuordnung_und_Ersatztabelle_wirken_auf_die_Grafikschrift()
    {
        try
        {
            FontMap.Use(new FontMapFile { Substitutions = { ["GibtEsNichtXyz"] = "Inter" } });
            EmbeddedFonts.Resolve("GibtEsNichtXyz", false, false, out _, out _, out bool substituted);
            Assert.True(substituted);
            EmbeddedFonts.Resolve("Inter", true, false, out _, out _, out bool none);
            Assert.False(none);
            var map = new FontMapFile { Mappings = [new FontMapping { Family = "Hausschrift", Bold = true, Target = "Inter" }] };
            Assert.Equal("Inter", FontMap.Map(map, "hausschrift", true, false)!.Target);
            Assert.Null(FontMap.Map(map, "hausschrift", false, false));
        }
        finally
        {
            FontMap.Use(new FontMapFile());
        }
    }

    [Fact]
    public void Schriftzuordnung_wird_aus_der_Datei_gelesen_und_geschrieben()
    {
        using var temp = new TempFolder();
        var path = temp.File(FontMap.FileName);
        Assert.Empty(FontMap.Load(path, out var none).Mappings);
        Assert.Null(none);
        FontMap.Save(path, new FontMapFile
        {
            Mappings = [new FontMapping { Family = "Arial", Width = "condensed", Target = "Arial Narrow", TargetWeight = 600 }],
            Substitutions = { ["Helvetica"] = "Arial" },
        });
        var loaded = FontMap.Load(path, out var problem);
        Assert.Null(problem);
        Assert.Equal("Arial Narrow", loaded.Mappings[0].Target);
        Assert.Equal(600, loaded.Mappings[0].TargetWeight);
        Assert.Equal("Arial", FontMap.Substitute(loaded, "helvetica"));
        File.WriteAllText(path, "{ kaputt");
        Assert.Empty(FontMap.Load(path, out problem).Mappings);
        Assert.NotNull(problem);
    }

    [Fact]
    public void Ersetzen_verboten_bricht_den_Druck_ab()
    {
        var doc = new LabelDocument { Items = [new TextItem { Id = "t", X = 1, Y = 1, Font = TextFont.Graphic, FontFamily = "GibtEsNichtXyz Sans", Content = "x" }] };
        Assert.Contains("^GFA", ZplWriter.Write(doc, ResolvedLabel.Empty, 1), StringComparison.Ordinal);
        doc.Setup.Print.AbortOnFontSubstitution = true;
        var ex = Assert.Throws<ZplException>(() => ZplWriter.Write(doc, ResolvedLabel.Empty, 1));
        Assert.Contains("GibtEsNichtXyz Sans", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Geladene_Schrift_mit_Datei_druckt_mit_A_at_und_ohne_Datei_ist_ein_Fehler()
    {
        using var temp = new TempFolder();
        string before = PrinterFontStore.Directory;
        try
        {
            PrinterFontStore.Directory = temp.Path;
            var item = new TextItem { Id = "t", X = 1, Y = 1, PrinterFont = "E:PLAKTEST.TTF", Content = "Abc" };
            var doc = new LabelDocument { Items = [item] };
            using (var missing = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print))
                Assert.Contains("E:PLAKTEST.TTF", Assert.Single(missing.Items).Error, StringComparison.Ordinal);

            PrinterFontStore.Save("e:plaktest.ttf", InterBytes());
            Assert.Contains("E:PLAKTEST.TTF", PrinterFontStore.Names());
            using (var found = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print))
                Assert.Null(Assert.Single(found.Items).Error);
            var zpl = ZplWriter.Write(doc, ResolvedLabel.Empty, 1);
            Assert.Contains("^A@N,32,32,E:PLAKTEST.TTF\n", zpl, StringComparison.Ordinal);
            Assert.Contains("^FDAbc^FS", zpl, StringComparison.Ordinal);
            // Zeichen, die die Schrift nicht hat, gehen als Grafik
            item.Content = "你好";
            Assert.Contains("^GFA", ZplWriter.Write(doc, ResolvedLabel.Empty, 1), StringComparison.Ordinal);
        }
        finally
        {
            PrinterFontStore.Directory = before;
        }
    }

    [Fact]
    public void Schrift_laden_erzeugt_DY_und_DU_mit_CW()
    {
        var data = InterBytes();
        string dy = PrinterFontDownload.Create(data, "E:INTER.TTF", FontDownloadCommand.DownloadObject);
        Assert.StartsWith($"~DYE:INTER,A,T,{data.Length},,0001000000", dy, StringComparison.Ordinal);
        Assert.EndsWith("\n", dy, StringComparison.Ordinal);
        Assert.Equal(data.Length * 2, dy.Split(",,")[1].TrimEnd('\n').Length);
        string du = PrinterFontDownload.Create(data, "r:inter.otf", FontDownloadCommand.Unbounded, alias: 'Q');
        Assert.StartsWith($"~DUR:INTER.OTF,{data.Length},", du, StringComparison.Ordinal);
        Assert.EndsWith("^XA\n^CWQ,R:INTER.OTF\n^XZ\n", du, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => PrinterFontDownload.Create(data, "ARIAL", FontDownloadCommand.Unbounded));
        Assert.Throws<ArgumentException>(() => PrinterFontDownload.Create([1, 2, 3], "E:X.TTF", FontDownloadCommand.Unbounded));
        Assert.Throws<ArgumentException>(() => PrinterFontDownload.Create(data, "E:X.OTF", FontDownloadCommand.DownloadObject));
        Assert.Throws<ArgumentException>(() => PrinterFontDownload.Create(data, "E:X.TTF", FontDownloadCommand.Unbounded, alias: '!'));
        Assert.Equal("E:NOTOSANSARABIC-R.TTF", PrinterFontDownload.SuggestName("NotoSansArabic-Regular.ttf"));
        Assert.Equal("B:FONT.OTF", PrinterFontDownload.SuggestName("äöü.otf", 'b'));
    }

    [Fact]
    public async Task Schrift_laden_sendet_an_eine_Datei_und_legt_die_Kopie_ab()
    {
        using var temp = new TempFolder();
        string before = PrinterFontStore.Directory;
        try
        {
            PrinterFontStore.Directory = temp.File("store");
            var data = InterBytes();
            string zpl = PrinterFontDownload.Create(data, "E:SEND.TTF", FontDownloadCommand.DownloadObject);
            var printer = new Plakette.Core.Printing.PrinterDefinition("p", "Datei", Plakette.Core.Printing.PrinterKind.File, temp.File("out.zpl"));
            var (ok, message) = await PrinterFontDownload.SendAsync(printer, zpl, "E:SEND.TTF", data, null, CancellationToken.None);
            Assert.True(ok, message);
            Assert.Equal(zpl, File.ReadAllText(temp.File("out.zpl")));
            Assert.True(File.Exists(Path.Combine(temp.File("store"), "SEND.TTF")));
        }
        finally
        {
            PrinterFontStore.Directory = before;
        }
    }

    /// <summary>Inter Regular aus Plakette.Core (eine echte TrueType-Datei für die Tests).</summary>
    internal static byte[] InterBytes()
    {
        using var stream = typeof(LabelRenderer).Assembly.GetManifestResourceStream("Plakette.Core.Rendering.Fonts.Inter-Regular.ttf")!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
