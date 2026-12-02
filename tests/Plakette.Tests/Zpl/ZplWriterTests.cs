// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Zpl;

/// <summary>ZPL-Erzeugung (Spezifikation §7): Golden Files für Einrichtung, Objekte, Drehungen, Barcodes, Escapes und Aufträge.</summary>
public sealed class ZplWriterTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 27, 9, 30, 0, TimeSpan.FromHours(1)));

    private static readonly Rotation[] AllRotations = [Rotation.R0, Rotation.R90, Rotation.R180, Rotation.R270];

    private static LabelDocument Doc(int dpi, params LabelItem[] items)
    {
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = 100, HeightMm = 50 } };
        doc.Items.AddRange(items);
        return doc;
    }

    private static string Write(LabelDocument doc, int copies = 1) => ZplWriter.Write(doc, ResolvedLabel.Empty, copies);

    private static PrintJob Job(LabelDocument doc, int quantity, int copies, IReadOnlyDictionary<string, string>? prompts = null,
        IReadOnlyDictionary<string, long>? starts = null) =>
        new(doc, quantity, copies, prompts ?? new Dictionary<string, string>(), starts ?? new Dictionary<string, long>());

    private static T At<T>(T item, double x, double y, Rotation rotation = Rotation.R0, string? id = null) where T : LabelItem
    {
        item.X = x;
        item.Y = y;
        item.Rotation = rotation;
        item.Id = id ?? "a" + ((int)(x * 10 + y)).ToString("x7", CultureInfo.InvariantCulture);
        item.Name = typeof(T).Name;
        return item;
    }

    // ---------- Einrichtung ----------

    [Fact]
    public void Golden_Einrichtung_Standard()
    {
        GoldenFiles.AssertMatches("setup_default", Write(Doc(203)));
    }

    [Fact]
    public void Golden_Einrichtung_mit_allen_Werten()
    {
        var doc = Doc(300);
        doc.Setup.Media = MediaType.Continuous;
        doc.Setup.Darkness = 7;
        doc.Setup.SpeedIps = 4;
        doc.Setup.Rotate180 = true;
        doc.Setup.OffsetXMm = 2;
        doc.Setup.OffsetYMm = 1.5;
        GoldenFiles.AssertMatches("setup_full", Write(doc, 3));
    }

    [Fact]
    public void Golden_Einrichtung_Schwarzmarke_600_dpi()
    {
        var doc = Doc(600);
        doc.Setup.WidthMm = 101.6;
        doc.Setup.HeightMm = 152.4;
        doc.Setup.Media = MediaType.BlackMark;
        doc.Setup.Darkness = 30;
        doc.Setup.SpeedIps = 14;
        GoldenFiles.AssertMatches("setup_blackmark_600", Write(doc));
    }

    [Fact]
    public void Kopf_in_der_Reihenfolge_der_Spezifikation()
    {
        var doc = Doc(203);
        doc.Setup.Darkness = 5;
        doc.Setup.SpeedIps = 3;
        var lines = Write(doc, 2).Split('\n');
        Assert.Equal(["~SD05", "^XA", "^CI28", "^PW800", "^LL400", "^LH0,0", "^MNY", "^PON", "^PR3", "^PQ2,0,1,Y", "^XZ", ""], lines);
    }

    [Theory]
    [InlineData(203)]
    [InlineData(300)]
    [InlineData(600)]
    public void Golden_Einheiten_je_Aufloesung(int dpi)
    {
        // Ungerade mm-Werte: Rundung nur über Units.ToDots
        var doc = Doc(dpi,
            At(new TextItem { Content = "dpi", FontHeightMm = 3.3, FontWidthMm = 2.7 }, 1.25, 2.5),
            At(new RectangleItem { WidthMm = 12.7, HeightMm = 6.35, ThicknessMm = 0.3 }, 10.1, 20.05),
            At(new BarcodeItem { Content = "UNITS", HeightMm = 7.5, ModuleWidthDots = 3 }, 40.04, 5.5));
        doc.Setup.WidthMm = 57;
        doc.Setup.HeightMm = 32;
        doc.Setup.OffsetXMm = 0.5;
        doc.Setup.OffsetYMm = 0.25;
        GoldenFiles.AssertMatches($"units_{dpi}", Write(doc));
    }

    // ---------- Objekte und Drehungen ----------

    [Fact]
    public void Golden_Text_Druckerschrift()
    {
        var items = new List<LabelItem>();
        for (int i = 0; i < 4; i++)
            items.Add(At(new TextItem { Content = "Plakette " + i }, 5 + 20 * i, 5, AllRotations[i]));
        items.Add(At(new TextItem { Content = "Breit", FontHeightMm = 5, FontWidthMm = 8 }, 5, 30));
        var inverted = At(new TextItem { Content = "Invertiert" }, 50, 30);
        inverted.Inverted = true;
        items.Add(inverted);
        GoldenFiles.AssertMatches("text_printer", Write(Doc(203, [.. items])));
    }

    [Fact]
    public void Golden_Text_mit_Box_und_Ausrichtung()
    {
        var items = new List<LabelItem>();
        var aligns = new[] { TextAlign.Left, TextAlign.Center, TextAlign.Right, TextAlign.Justify };
        for (int i = 0; i < 4; i++)
            items.Add(At(new TextItem { Content = "Zeile eins\nZeile zwei\r\nZeile drei", BoxWidthMm = 30, MaxLines = 3, Alignment = aligns[i] }, 2 + 24 * i, 2, AllRotations[i]));
        GoldenFiles.AssertMatches("text_box", Write(Doc(203, [.. items])));
    }

    [Theory]
    // ^A0 kennt Höhe und Breite erst ab 10 Punkten: 1 mm bei 203 dpi = 8 Punkte → Grafik wie die Vorschau
    [InlineData(203, 1.0, null, null)]
    [InlineData(203, 4.0, 1.0, null)]
    [InlineData(203, 1.18, null, null)]
    [InlineData(203, 1.2, null, "^A0N,10,10")]
    [InlineData(300, 1.0, null, "^A0N,12,12")]
    [InlineData(203, 4.0, 1.25, "^A0N,32,10")]
    public void Zu_kleine_Druckerschrift_geht_als_Grafik(int dpi, double height, double? width, string? command)
    {
        var zpl = Write(Doc(dpi, At(new TextItem { Content = "klein", FontHeightMm = height, FontWidthMm = width }, 1, 1)));
        if (command is null)
        {
            Assert.DoesNotContain("^A0", zpl, StringComparison.Ordinal);
            Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(command + "\n", zpl, StringComparison.Ordinal);
            Assert.DoesNotContain("^GFA,", zpl, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Text_ohne_Box_ist_einzeilig()
    {
        var zpl = Write(Doc(203, At(new TextItem { Content = "a\nb\r\nc\rd" }, 1, 1)));
        Assert.Contains("^FDa b c d^FS\n", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^FB", zpl, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Hex-Daten der Grafikschrift hängen von der Glyphen-Rasterung des Systems ab (DirectWrite unter Windows,
    /// FreeType unter Linux/macOS); das Golden File gilt deshalb nur unter Windows. Plattformneutral prüft
    /// <see cref="Text_Grafikschrift_ist_das_Bild_des_Renderers"/>.
    /// </summary>
    [WindowsFact]
    public void Golden_Text_Grafikschrift()
    {
        var items = new List<LabelItem>();
        for (int i = 0; i < 4; i++)
            items.Add(At(new TextItem { Content = "Ab", Font = TextFont.Graphic, FontHeightMm = 3 }, 5 + 15 * i, 5, AllRotations[i]));
        var bold = At(new TextItem { Content = "Fett", Font = TextFont.Graphic, Bold = true, FontHeightMm = 3 }, 5, 25);
        bold.Inverted = true;
        items.Add(bold);
        GoldenFiles.AssertMatches("text_graphic", Write(Doc(203, [.. items])));
    }

    [Fact]
    public void Text_Grafikschrift_ist_das_Bild_des_Renderers()
    {
        foreach (var rotation in AllRotations)
        {
            var text = At(new TextItem { Content = "Ab", Font = TextFont.Graphic, FontHeightMm = 3 }, 5, 5, rotation);
            text.Inverted = rotation == Rotation.R90;
            var lines = Write(Doc(203, text)).Split('\n');
            var bounds = Plakette.Core.Rendering.LabelLayout.Measure(text, "Ab", 203).Bounds;
            int index = Array.IndexOf(lines, $"^FO{bounds.X},{bounds.Y}");
            Assert.True(index >= 0);
            if (text.Inverted) Assert.Equal("^FR", lines[++index]);
            using var bitmap = Plakette.Core.Rendering.LabelRenderer.RenderItem(text, "Ab", 203);
            var bits = Plakette.Core.Rendering.MonochromeImage.FromBitmap(bitmap, 128, false);
            Assert.Equal((bounds.Width + 7) / 8, bits.WidthBytes);
            Assert.Equal(bounds.Height, bits.Height);
            int total = bits.Bytes.Length;
            Assert.Equal($"^GFA,{total},{total},{bits.WidthBytes},{Convert.ToHexString(bits.Bytes)}^FS", lines[index + 1]);
        }
    }

    [Fact]
    public void Golden_Linie()
    {
        var items = AllRotations.Select((r, i) => (LabelItem)At(new LineItem { LengthMm = 20, ThicknessMm = 0.5 }, 5 + 22 * i, 5, r)).ToList();
        GoldenFiles.AssertMatches("line", Write(Doc(203, [.. items])));
    }

    [Fact]
    public void Golden_Rechteck()
    {
        var items = AllRotations.Select((r, i) => (LabelItem)At(new RectangleItem { WidthMm = 20, HeightMm = 10, ThicknessMm = 0.5 }, 5 + 22 * i, 5, r)).ToList();
        items.Add(At(new RectangleItem { WidthMm = 15, HeightMm = 8, Filled = true }, 5, 25));
        items.Add(At(new RectangleItem { WidthMm = 15, HeightMm = 8, ThicknessMm = 1, Rounding = 4 }, 25, 25));
        var inverted = At(new RectangleItem { WidthMm = 30, HeightMm = 10, Filled = true }, 45, 25);
        inverted.Inverted = true;
        items.Add(inverted);
        GoldenFiles.AssertMatches("rectangle", Write(Doc(203, [.. items])));
    }

    [Fact]
    public void Golden_Ellipse_und_Kreis()
    {
        var items = AllRotations.Select((r, i) => (LabelItem)At(new EllipseItem { WidthMm = 20, HeightMm = 10, ThicknessMm = 0.5 }, 5 + 22 * i, 5, r)).ToList();
        items.Add(At(new EllipseItem { WidthMm = 10, HeightMm = 10, ThicknessMm = 0.5 }, 5, 25));
        items.Add(At(new EllipseItem { WidthMm = 10, HeightMm = 10, Filled = true }, 20, 25));
        items.Add(At(new EllipseItem { WidthMm = 16, HeightMm = 8, Filled = true }, 35, 25));
        GoldenFiles.AssertMatches("ellipse", Write(Doc(203, [.. items])));
    }

    [Fact]
    public void Golden_Bild()
    {
        string png = TestPng(16, 12);
        double width = Units.ToMm(16, 203), height = Units.ToMm(12, 203);
        var items = AllRotations.Select((r, i) => (LabelItem)At(new ImageItem { ImageBase64 = png, WidthMm = width, HeightMm = height, Dither = false }, 5 + 10 * i, 5, r)).ToList();
        var inverted = At(new ImageItem { ImageBase64 = png, WidthMm = width, HeightMm = height, Dither = false }, 5, 20);
        inverted.Inverted = true;
        items.Add(inverted);
        GoldenFiles.AssertMatches("image", Write(Doc(203, [.. items])));
    }

    [Fact]
    public void Bild_als_GFA_mit_Bytezahlen()
    {
        string png = TestPng(16, 12);
        var zpl = Write(Doc(203, At(new ImageItem { ImageBase64 = png, WidthMm = Units.ToMm(16, 203), HeightMm = Units.ToMm(12, 203), Dither = false }, 1, 1)));
        // 16 Punkte = 2 Bytes je Zeile, 12 Zeilen = 24 Bytes = 48 Hex-Zeichen in Großbuchstaben
        var line = zpl.Split('\n').Single(l => l.StartsWith("^GFA,", StringComparison.Ordinal));
        Assert.Matches("^\\^GFA,24,24,2,[0-9A-F]{48}\\^FS$", line);
    }

    [Fact]
    public void Fehlerhaftes_Bild_wird_gemeldet()
    {
        var doc = Doc(203, At(new ImageItem { ImageBase64 = "" }, 1, 1, id: "bild0001"));
        var ex = Assert.Throws<ZplException>(() => Write(doc));
        Assert.Equal("bild0001", Assert.Single(ex.Errors).ItemId);
        Assert.Contains(DesignerStrings.Render_ImageMissing, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Kleines PNG: Schachbrett aus 4×4-Feldern, links oben schwarz.</summary>
    private static string TestPng(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bitmap.SetPixel(x, y, (x / 4 + y / 4) % 2 == 0 ? SKColors.Black : SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    // ---------- Barcodes ----------

    public static TheoryData<Symbology, string> Symbologies() => new()
    {
        { Symbology.Code128, "PLK-12345" },
        { Symbology.Gs1_128, "(01)09501101530003(10)AB12" },
        { Symbology.Code39, "ABC-123" },
        { Symbology.Code93, "CODE93" },
        { Symbology.Ean13, "590123412345" },
        { Symbology.Ean8, "96385074" },
        { Symbology.UpcA, "03600029145" },
        { Symbology.UpcE, "0123457" },
        { Symbology.Interleaved2of5, "1234567" },
        { Symbology.Codabar, "A40156B" },
        { Symbology.QrCode, "https://example.org/plakette" },
        { Symbology.DataMatrix, "Plakette 0.1" },
        { Symbology.Gs1DataMatrix, "(01)09501101530003(10)AB12(17)250101" },
        { Symbology.Pdf417, "Plakette PDF417" },
        { Symbology.Aztec, "Plakette Aztec" },
    };

    [Theory]
    [MemberData(nameof(Symbologies))]
    public void Golden_Barcode_je_Symbologie(Symbology symbology, string content)
    {
        var barcode = At(new BarcodeItem
        {
            Symbology = symbology,
            Content = content,
            ModuleWidthDots = 2,
            HeightMm = 10,
            CheckDigit = symbology is Symbology.Code39 or Symbology.Interleaved2of5,
            Ratio = 2.5,
            QrErrorCorrection = QrErrorCorrection.Q,
        }, 5, 5);
        GoldenFiles.AssertMatches("barcode_" + symbology.ToString().ToLowerInvariant(), Write(Doc(203, barcode)));
    }

    [Fact]
    public void Golden_Barcode_Drehungen_und_Klarschrift()
    {
        var positions = new[] { HumanReadablePosition.Below, HumanReadablePosition.Above, HumanReadablePosition.None, HumanReadablePosition.Below };
        var items = AllRotations.Select((r, i) => (LabelItem)At(new BarcodeItem { Content = "ROT" + i, HumanReadable = positions[i], HeightMm = 8 }, 2 + 24 * i, 2, r)).ToList();
        items.AddRange(AllRotations.Select((r, i) => (LabelItem)At(new BarcodeItem { Symbology = Symbology.DataMatrix, Content = "DM" + i, ModuleWidthDots = 3 }, 2 + 24 * i, 30, r)));
        var inverted = At(new BarcodeItem { Symbology = Symbology.Ean8, Content = "9638507" }, 80, 30);
        inverted.Inverted = true;
        items.Add(inverted);
        GoldenFiles.AssertMatches("barcode_rotations", Write(Doc(203, [.. items])));
    }

    [Fact]
    public void Ungueltiger_Barcode_wird_nicht_gedruckt()
    {
        var doc = Doc(203, At(new BarcodeItem { Symbology = Symbology.Ean13, Content = "12345", Name = "EAN" }, 1, 1, id: "ean00001"));
        var ex = Assert.Throws<ZplException>(() => Write(doc));
        var error = Assert.Single(ex.Errors);
        Assert.Equal("ean00001", error.ItemId);
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, DesignerStrings.Barcode_Ean13_Length, 5), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UpcE_sendet_die_zehn_Ziffern_des_UPC_A()
    {
        // 0 + 123457 → UPC-A 0 12345 00007: Hersteller 12345, Artikel 00007
        var zpl = Write(Doc(203, At(new BarcodeItem { Symbology = Symbology.UpcE, Content = "123457" }, 1, 1)));
        Assert.Contains("^FD1234500007^FS", zpl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("(01)09501101530003", "_10109501101530003")]
    [InlineData("(01)09501101530003(10)AB12(17)250101", "_10109501101530003" + "10AB12_1" + "17250101")]
    [InlineData("(10)AB(21)XY", "_110AB_121XY")]
    [InlineData("(17)250101(10)AB", "_117250101" + "10AB")]
    public void GS1_fuer_Data_Matrix_mit_FNC1(string content, string expected)
    {
        Assert.Equal(expected, ZplWriter.Gs1ForDataMatrix(content));
    }

    [Theory]
    [InlineData("(01)09501101530003", "(01)09501101530003")]
    [InlineData("(01)09501101530003(10)AB12", "(01)09501101530003(10)AB12")]
    [InlineData("(10)AB12(17)250101", "(10)AB12>8(17)250101")]
    [InlineData("(21)X(10)Y(17)250101", "(21)X>8(10)Y>8(17)250101")]
    [InlineData("(17)250101(10)AB(01)09501101530003", "(17)250101(10)AB>8(01)09501101530003")]
    public void GS1_128_mit_FNC1_nach_Datenbezeichnern_ohne_feste_Laenge(string content, string expected)
    {
        Assert.Equal(expected, ZplWriter.Gs1For128(content));
    }

    [Fact]
    public void Golden_GS1_128_mit_Trenner()
    {
        // (10) hat keine vorbestimmte Länge: ohne >8 läse der Scanner „AB1217250101“ als Charge
        var zpl = Write(Doc(203, At(new BarcodeItem { Symbology = Symbology.Gs1_128, Content = "(10)AB12(17)250101", HeightMm = 10 }, 5, 5)));
        // Modus N mit den Zeichen der Vorschau: Start C, FNC1, 10, Code B, „AB“, Code C, 12, FNC1 (Trenner), 17 …
        Assert.Contains("^FD>;>810>6AB>512>817250101^FS", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("barcode_gs1_128_separator", zpl);
    }

    [Theory]
    [InlineData("CODE93", true)]
    [InlineData("0-9 A.Z $/+%", true)]
    [InlineData("Ab", false)]
    [InlineData("A(B)", false)]
    [InlineData("A&B", false)]
    [InlineData("A'B", false)]
    [InlineData("A*B", false)]
    public void Code_93_direkter_Zeichensatz(string content, bool native)
    {
        Assert.Equal(native, ZplWriter.IsCode93Native(content));
    }

    [Fact]
    public void Golden_Code_93_mit_vollem_ASCII_als_Grafik()
    {
        // ^BA liest & ' ( ) als Umschaltzeichen und kodiert Kleinbuchstaben nicht direkt; ohne Klarschrift ist die
        // Grafik nur aus Strichen und damit auf jedem System gleich
        var zpl = Write(Doc(203, At(new BarcodeItem { Symbology = Symbology.Code93, Content = "Ab(c)&d'x", HeightMm = 5, HumanReadable = HumanReadablePosition.None }, 5, 5)));
        Assert.DoesNotContain("^BA", zpl, StringComparison.Ordinal);
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("barcode_code93_full_ascii", zpl);
    }

    [Fact]
    public void PDF417_Form_aus_der_Matrix()
    {
        var result = Plakette.Core.Barcodes.BarcodeEncoder.Encode(Symbology.Pdf417, "A", new Plakette.Core.Barcodes.BarcodeOptions());
        var shape = ZplWriter.Pdf417Shape(result.Modules!);
        Assert.Equal(17 * shape.Columns + 69, result.Columns);
        Assert.Equal(shape.Rows * shape.RowModules, result.Rows);
        Assert.InRange(shape.Security, 2, 6);
    }

    [Fact]
    public void QR_Code_mit_BY_Hoehe_10_und_um_10_Punkte_hoeherem_Ursprung()
    {
        // ^BQ setzt das Symbol um die ^BY-Höhe tiefer: mit 10 und Ursprung y − 10 liegt es an der Stelle der Vorschau
        var qr = At(new BarcodeItem { Symbology = Symbology.QrCode, Content = "QR", ModuleWidthDots = 3 }, 5, 5);
        var lines = Write(Doc(203, qr)).Split('\n');
        int y = Units.ToDots(5, 203);
        int index = Array.IndexOf(lines, $"^FO{Units.ToDots(5, 203)},{y - ZplWriter.QrOriginOffset}");
        Assert.True(index >= 0);
        Assert.Equal("^BY3,3.0,10", lines[index + 1]);
        Assert.Equal("^BQN,2,3", lines[index + 2]);
    }

    public static TheoryData<Symbology, string, double, Rotation> GraphicBarcodes() => new()
    {
        // ^BQ kennt nur N
        { Symbology.QrCode, "QR", 5, Rotation.R90 },
        { Symbology.QrCode, "QR", 5, Rotation.R180 },
        { Symbology.QrCode, "QR", 5, Rotation.R270 },
        // Ursprung läge über dem Etikett (y − 10 < 0)
        { Symbology.QrCode, "QR", 1, Rotation.R0 },
        // Nicht-ASCII: Vorschau mit ECI, Druckerbefehl ohne
        { Symbology.QrCode, "Grüße", 5, Rotation.R0 },
        { Symbology.DataMatrix, "Grüße", 5, Rotation.R0 },
        { Symbology.Pdf417, "Grüße", 5, Rotation.R0 },
        { Symbology.Aztec, "你好", 5, Rotation.R90 },
        // Escape-Zeichen von ^BX in den Daten
        { Symbology.DataMatrix, "A~B", 5, Rotation.R0 },
        { Symbology.Gs1DataMatrix, "(10)A_B", 5, Rotation.R90 },
        // Code 93 mit Zeichen, die ^BA nicht direkt kodiert
        { Symbology.Code93, "Ab(c)&d'x", 5, Rotation.R180 },
        // UPC-E mit Zahlensystem 1 kennt ^B9 nicht
        { Symbology.UpcE, "1123457", 5, Rotation.R0 },
        { Symbology.UpcE, "11234579", 5, Rotation.R270 },
    };

    [Theory]
    [MemberData(nameof(GraphicBarcodes))]
    public void Barcode_den_der_Drucker_anders_zeigte_geht_als_Grafik(Symbology symbology, string content, double y, Rotation rotation)
    {
        var item = At(new BarcodeItem { Symbology = symbology, Content = content, ModuleWidthDots = 2 }, 5, y, rotation);
        var zpl = Write(Doc(203, item));
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^BY", zpl, StringComparison.Ordinal);
        // Ursprung = umschließendes Rechteck wie in der Vorschau, Grafik in dessen Größe
        var layout = Plakette.Core.Rendering.LabelLayout.Measure(item, content, 203);
        Assert.Contains($"^FO{layout.Bounds.X},{layout.Bounds.Y}\n", zpl, StringComparison.Ordinal);
        var gfa = zpl.Split('\n').Single(l => l.StartsWith("^GFA,", StringComparison.Ordinal)).Split(',');
        Assert.Equal((layout.Bounds.Width + 7) / 8, int.Parse(gfa[3], CultureInfo.InvariantCulture));
        Assert.Equal((layout.Bounds.Width + 7) / 8 * layout.Bounds.Height, int.Parse(gfa[1], CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(Symbology.DataMatrix, "^BXN")]
    [InlineData(Symbology.Pdf417, "^B7N")]
    [InlineData(Symbology.Aztec, "^BON")]
    public void Zweidimensional_mit_ASCII_bleibt_Druckerbefehl(Symbology symbology, string command)
    {
        var zpl = Write(Doc(203, At(new BarcodeItem { Symbology = symbology, Content = "ASCII 123" }, 5, 5)));
        Assert.Contains(command, zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^GFA", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Golden_Klarschrift_oberhalb_in_allen_Drehungen()
    {
        var items = AllRotations.Select((r, i) => (LabelItem)At(new BarcodeItem { Content = "UP" + i, HumanReadable = HumanReadablePosition.Above, HeightMm = 8 }, 2 + 24 * i, 2, r)).ToList();
        items.Add(At(new BarcodeItem { Symbology = Symbology.Ean13, Content = "590123412345", HumanReadable = HumanReadablePosition.Above }, 2, 30));
        var zpl = Write(Doc(203, [.. items]));
        // Der Drucker setzt die Klarschrift oberhalb vor den Ursprung: N → y + Klarschrifthöhe, B → x + Klarschrifthöhe
        int text = Plakette.Core.Rendering.BarcodeDrawing.HumanReadableHeight(2);
        for (int i = 0; i < 4; i++)
        {
            var bounds = Plakette.Core.Rendering.LabelLayout.Measure(items[i], "UP" + i, 203).Bounds;
            var (x, y) = AllRotations[i] switch
            {
                Rotation.R0 => (bounds.X, bounds.Y + text),
                Rotation.R270 => (bounds.X + text, bounds.Y),
                _ => (bounds.X, bounds.Y),
            };
            Assert.Contains($"^FO{x},{y}\n^BY2,3.0,", zpl, StringComparison.Ordinal);
        }
        Assert.Contains("^BEN,", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("barcode_above", zpl);
    }

    [Fact]
    public void Golden_Klarschrift_unterhalb_gedreht()
    {
        var items = new List<LabelItem>
        {
            At(new BarcodeItem { Content = "R90", HeightMm = 8 }, 2, 2, Rotation.R90),
            At(new BarcodeItem { Content = "R180", HeightMm = 8 }, 20, 2, Rotation.R180),
            At(new BarcodeItem { Symbology = Symbology.Ean13, Content = "590123412345", HeightMm = 8 }, 2, 25, Rotation.R90),
            At(new BarcodeItem { Symbology = Symbology.Ean13, Content = "590123412345", HeightMm = 8 }, 30, 25, Rotation.R180),
        };
        GoldenFiles.AssertMatches("barcode_below_rotated", Write(Doc(203, [.. items])));
    }

    public static TheoryData<Rotation, HumanReadablePosition> RotationsAndPositions()
    {
        var data = new TheoryData<Rotation, HumanReadablePosition>();
        foreach (var rotation in AllRotations)
            foreach (var position in new[] { HumanReadablePosition.Below, HumanReadablePosition.Above, HumanReadablePosition.None })
                data.Add(rotation, position);
        return data;
    }

    [Theory]
    [MemberData(nameof(RotationsAndPositions))]
    public void Ursprung_1D_ist_Rechteck_plus_Klarschrift_vor_den_Strichen(Rotation rotation, HumanReadablePosition position)
    {
        // B6: Die Striche gehen ohne Klarschrift des Druckers an ihre Stelle in der Vorschau (BarcodeLayout, gedreht wie
        // der Renderer); die Klarschrift ist ein eigenes ^A0-Feld. Bei N oberhalb liegt der Ursprung um ihre Höhe tiefer,
        // bei R unterhalb um sie weiter rechts – wie in 0.1.
        foreach (var (symbology, content) in new[] { (Symbology.Code128, "PLK"), (Symbology.Ean13, "590123412345"), (Symbology.Code39, "AB-1") })
        {
            var item = At(new BarcodeItem { Symbology = symbology, Content = content, HumanReadable = position, ModuleWidthDots = 3, HeightMm = 6 }, 10, 10, rotation);
            var bounds = Plakette.Core.Rendering.LabelLayout.Measure(item, content, 203).Bounds;
            using var drawing = Plakette.Core.Rendering.BarcodeDrawing.Create(item, content, 203);
            var layout = drawing.Layout!;
            int w = layout.Width, h = layout.Height;
            var (x, y) = rotation switch
            {
                Rotation.R90 => (bounds.X + h - (layout.BarsY + layout.BarHeight), bounds.Y + layout.BarsX),
                Rotation.R180 => (bounds.X + w - (layout.BarsX + layout.BarsWidth), bounds.Y + h - (layout.BarsY + layout.BarHeight)),
                Rotation.R270 => (bounds.X + layout.BarsY, bounds.Y + w - (layout.BarsX + layout.BarsWidth)),
                _ => (bounds.X + layout.BarsX, bounds.Y + layout.BarsY),
            };
            var zpl = Write(Doc(203, item));
            Assert.Contains($"^FO{x},{y}\n^BY3,", zpl, StringComparison.Ordinal);
            int text = position == HumanReadablePosition.None ? 0 : Plakette.Core.Rendering.BarcodeDrawing.HumanReadableHeight(3);
            if (symbology == Symbology.Code128 && position == HumanReadablePosition.Above && rotation == Rotation.R0) Assert.Equal(bounds.Y + text, y);
            if (symbology == Symbology.Code128 && position == HumanReadablePosition.Below && rotation == Rotation.R90) Assert.Equal(bounds.X + text, x);
            Assert.Equal(position == HumanReadablePosition.None ? 0 : symbology == Symbology.Ean13 && position == HumanReadablePosition.Below ? 3 : 1, CountOf(zpl, "^A0"));
        }
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.Ordinal)) count++;
        return count;
    }

    [Theory]
    [InlineData(Rotation.R0, 1)]
    [InlineData(Rotation.R90, 1)]
    [InlineData(Rotation.R180, 1)]
    [InlineData(Rotation.R270, 1)]
    [InlineData(Rotation.R0, 3)]
    [InlineData(Rotation.R90, 3)]
    [InlineData(Rotation.R180, 3)]
    [InlineData(Rotation.R270, 3)]
    public void Ursprung_Box_ist_erste_Zeile_wie_Vorschau(Rotation rotation, int maxLines)
    {
        // Der Drucker legt das umschließende Rechteck des gedrehten Feldblocks (MaxLines Zeilen) an ^FO, die erste Zeile
        // bei R an dessen rechten, bei I an dessen unteren Rand – wie die Vorschau: kein Versatz (ZPL-006)
        var item = At(new TextItem { Content = "eins", BoxWidthMm = 30, MaxLines = maxLines, FontHeightMm = 4 }, 10, 10, rotation);
        var bounds = Plakette.Core.Rendering.LabelLayout.Measure(item, "eins", 203).Bounds;
        var zpl = Write(Doc(203, item));
        Assert.Contains($"^FO{bounds.X},{bounds.Y}\n^A0", zpl, StringComparison.Ordinal);
        // Das Rechteck der Vorschau umfasst genau MaxLines Zeilen in Leserichtung
        int across = rotation is Rotation.R90 or Rotation.R270 ? bounds.Width : bounds.Height;
        Assert.Equal(maxLines * Units.ToDots(4, 203), across);
    }

    [Theory]
    [InlineData("a\\&b")]
    [InlineData("a\\(b")]
    [InlineData("a\\\\b")]
    [InlineData("a\\\nb")]
    [InlineData("a\\\r\nb")]
    public void Backslash_vor_Steuerfolge_in_Box_geht_als_Grafik(string content)
    {
        // ^FB liest \&, \( und \\ auch nach ^FH als Steuerfolgen: Der Text geht als Bild der Vorschau
        var item = At(new TextItem { Content = content, BoxWidthMm = 30, MaxLines = 3 }, 1, 1, id: "box00001");
        var zpl = Write(Doc(203, item));
        Assert.DoesNotContain("^A0", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^FB", zpl, StringComparison.Ordinal);
        var bounds = Plakette.Core.Rendering.LabelLayout.Measure(item, content, 203).Bounds;
        Assert.Contains($"^FO{bounds.X},{bounds.Y}\n^GFA,", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Box_sendet_nur_die_Zeilen_der_Vorschau()
    {
        // ^FB druckte Zeilen über MaxLines hinaus auf die letzte Zeile; die Vorschau lässt sie weg
        var zpl = Write(Doc(203, At(new TextItem { Content = "eins\nzwei\r\ndrei\nvier", BoxWidthMm = 40, MaxLines = 2 }, 1, 1)));
        Assert.Contains("^FB320,2,0,L,0\n^FH_\n^FDeins\\&zwei^FS\n", zpl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Ein langer Text mit vielen Wörtern, der nicht in zwei Zeilen passt", 25, 2)]
    [InlineData("Absatz eins ist lang genug für einen Umbruch\nAbsatz zwei\nAbsatz drei", 30, 3)]
    [InlineData("Donaudampfschifffahrtsgesellschaftskapitänsmütze und mehr", 12, 2)]
    [InlineData("a  b   c    d     e      f       g", 4, 2)]
    public void Box_mit_Ueberlauf_sendet_den_sichtbaren_Teil(string content, double boxMm, int maxLines)
    {
        var item = At(new TextItem { Content = content, BoxWidthMm = boxMm, MaxLines = maxLines }, 1, 1);
        using var block = Plakette.Core.Rendering.TextBlock.Create(item, content, 203);
        var kept = Assert.IsType<string>(block.KeptContent);
        Assert.True(kept.Length < content.Length);
        Assert.StartsWith(kept, content, StringComparison.Ordinal);
        // Die gesetzten Zeilen ergeben genau den gesendeten Teil (bis auf die Umbruchstellen)
        Assert.Equal(string.Concat(block.Lines).Replace(" ", "", StringComparison.Ordinal),
            kept.Replace(" ", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal));
        var zpl = Write(Doc(203, item));
        // Gesendet werden die Zeilen der Vorschau, getrennt mit \& (der Drucker bricht an denselben Stellen um, B5)
        Assert.Contains("^FD" + string.Join("\\&", block.Lines.Select(l => ZplWriter.Escape(l, '_'))) + "^FS\n", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Box_ohne_Ueberlauf_sendet_alles()
    {
        var item = At(new TextItem { Content = "kurz\n", BoxWidthMm = 40, MaxLines = 2 }, 1, 1);
        using var block = Plakette.Core.Rendering.TextBlock.Create(item, item.Content, 203);
        Assert.Null(block.KeptContent);
        Assert.Contains("^FDkurz\\&^FS", Write(Doc(203, item)), StringComparison.Ordinal);
        // Eine leere Zeile über MaxLines entfällt ebenfalls
        var one = At(new TextItem { Content = "kurz\n", BoxWidthMm = 40, MaxLines = 1 }, 1, 10);
        Assert.Contains("^FDkurz^FS", Write(Doc(203, one)), StringComparison.Ordinal);
    }

    [Fact]
    public void Linie_kuerzer_als_ihr_Strich()
    {
        // ^GB hebt Breite/Höhe unter dem Strich auf den Strich an: Strich = kleinere Kante
        var zpl = Write(Doc(203,
            At(new LineItem { LengthMm = 0.1, ThicknessMm = 5 }, 1, 1),
            At(new LineItem { LengthMm = 0.1, ThicknessMm = 5 }, 10, 1, Rotation.R90)));
        Assert.Contains("^FO8,8\n^GB1,40,1,B,0\n^FS\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^FO80,8\n^GB40,1,1,B,0\n^FS\n", zpl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(20, 20, 0.1, false)]
    [InlineData(20, 10, 0.1, false)]
    [InlineData(0.2, 10, 0.5, true)]
    [InlineData(600, 20, 0.5, false)]
    public void Ellipse_ausserhalb_der_Wertebereiche_geht_als_Grafik(double width, double height, double thickness, bool filled)
    {
        var item = At(new EllipseItem { WidthMm = width, HeightMm = height, ThicknessMm = thickness, Filled = filled }, 1, 1);
        var zpl = Write(Doc(203, item));
        Assert.DoesNotContain("^GE", zpl, StringComparison.Ordinal);
        Assert.DoesNotContain("^GC", zpl, StringComparison.Ordinal);
        var bounds = Plakette.Core.Rendering.LabelLayout.Measure(item, "", 203).Bounds;
        Assert.Contains($"^FO{bounds.X},{bounds.Y}\n^GFA,", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Ellipse_mit_Strich_2_bleibt_Druckerbefehl()
    {
        var zpl = Write(Doc(203, At(new EllipseItem { WidthMm = 10, HeightMm = 10, ThicknessMm = 0.25 }, 1, 1)));
        Assert.Contains("^GC80,2,B", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Backslash_ohne_Box_wird_gedruckt_in_der_Box_als_Grafik()
    {
        // ^FB liest auch einen einzelnen Backslash als Steuerfolge (ZPL-012): in der Box als Grafik, ohne Box als Text
        var zpl = Write(Doc(203,
            At(new TextItem { Content = "C:\\Daten\\x\\", BoxWidthMm = 30, MaxLines = 2 }, 1, 1),
            At(new TextItem { Content = "a\\&b\\(c\\\\d" }, 1, 10)));
        Assert.DoesNotContain("Daten", zpl, StringComparison.Ordinal);
        Assert.Contains("^FO8,8\n^GFA,", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDa\\5C&b\\5C(c\\5C\\5Cd^FS", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Grafikbefehle_mit_Zeilenende_vor_FS()
    {
        var zpl = Write(Doc(203, At(new LineItem(), 1, 1), At(new EllipseItem(), 10, 10), At(new EllipseItem { WidthMm = 10, HeightMm = 5 }, 40, 10)));
        foreach (var line in zpl.Split('\n'))
        {
            if (line.StartsWith("^G", StringComparison.Ordinal)) Assert.DoesNotContain("^FS", line, StringComparison.Ordinal);
        }
        Assert.Equal(3, Count(zpl, "\n^FS\n"));
    }

    // ---------- Escapes ----------

    [Fact]
    public void Golden_Escapes_und_UTF8()
    {
        var doc = Doc(203,
            At(new TextItem { Content = "A^B~C\\D" }, 1, 1),
            At(new TextItem { Content = "Grüße – Ærø ÿ €" }, 1, 10),
            At(new TextItem { Content = "Box ^~_x\nzwei", BoxWidthMm = 40, MaxLines = 2 }, 1, 20),
            At(new BarcodeItem { Content = "TAB\tA^B" }, 1, 30));
        var zpl = Write(doc);
        Assert.Contains("^FDA\\5EB\\7EC\\5CD^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDGrüße – Ærø ÿ €^FS", zpl, StringComparison.Ordinal);
        // Feldblock unter ^FH_: der Unterstrich selbst als _5F, \& bleibt für ^FB (ZPL-003)
        Assert.Contains("^FH_\n^FDBox _5E_7E_5Fx\\&zwei^FS", zpl, StringComparison.Ordinal);
        // Code 128 im Modus N mit Start A (Tabulator): Codesatz A als Ziffernpaare der Symbolwerte (ZPL-001);
        // die Klarschrift zeigt den Tabulator als Leerzeichen
        Assert.Contains("^FD>952333473336234^FS", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDTAB A_5EB^FS", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("escapes", zpl);
    }

    [Theory]
    [InlineData("^", "\\5E")]
    [InlineData("~", "\\7E")]
    [InlineData("\\", "\\5C")]
    [InlineData("\u0001\u001F\u007F", "\\01\\1F\\7F")]
    [InlineData("äöü€", "äöü€")]
    public void Escape_einzelner_Zeichen(string input, string expected)
    {
        Assert.Equal(expected, ZplWriter.Escape(input));
    }

    [Fact]
    public void Einzelnes_Ersatzzeichen_wird_UFFFD()
    {
        // Nicht über InlineData: Attribute speichern Texte als UTF-8 und verlieren das einzelne Ersatzzeichen
        Assert.Equal("�x😀", ZplWriter.Escape(new string(['\uD800', 'x', '\uD83D', '\uDE00'])));
    }

    // ---------- Aufträge ----------

    [Fact]
    public void Golden_Auftrag_ohne_Zaehler_ein_Block()
    {
        var doc = Doc(203, At(new TextItem { Content = "Charge {Charge} vom {Datum}" }, 2, 2));
        doc.Variables.Add(new PromptVariable { Name = "Charge", DefaultValue = "X" });
        doc.Variables.Add(new DateTimeVariable { Name = "Datum", Format = "yyyy-MM-dd" });
        var zpl = ZplWriter.WriteJob(Job(doc, 3, 4, new Dictionary<string, string> { ["charge"] = "L-17" }), Clock);
        Assert.Equal(1, Count(zpl, "^XA"));
        Assert.Contains("^PQ12,0,1,Y", zpl, StringComparison.Ordinal);
        Assert.Contains("^FDCharge L-17 vom 2026-11-27^FS", zpl, StringComparison.Ordinal);
        GoldenFiles.AssertMatches("job_without_counter", zpl);
    }

    [Fact]
    public void Golden_Auftrag_mit_Zaehler_je_Etikett_ein_Block()
    {
        var doc = Doc(203,
            At(new TextItem { Content = "Nr. {Nr}" }, 2, 2),
            At(new BarcodeItem { Content = "S{Nr}" }, 2, 10),
            At(new LineItem(), 2, 40));
        doc.Variables.Add(new CounterVariable { Name = "Nr", Start = 8, Step = 1, RepeatEach = 2, Digits = 3, PromptForStart = true });
        var zpl = ZplWriter.WriteJob(Job(doc, 5, 2, starts: new Dictionary<string, long> { ["Nr"] = 9 }), Clock);
        // RepeatEach 2: 009, 009, 010, 010, 011 – gleiche Etiketten hintereinander als ein Block (B10, DA-236)
        Assert.Equal(3, Count(zpl, "^XA"));
        Assert.Equal(2, Count(zpl, "^PQ4,0,1,Y"));
        Assert.Equal(1, Count(zpl, "^PQ2,0,1,Y"));
        Assert.Equal(["009", "010", "011"], zpl.Split('\n').Where(l => l.StartsWith("^FDNr. ", StringComparison.Ordinal)).Select(l => l[7..^3]).ToArray());
        GoldenFiles.AssertMatches("job_counter", zpl);
    }

    [Fact]
    public void Zaehler_ohne_Verwendung_ergibt_einen_Block()
    {
        var doc = Doc(203, At(new TextItem { Content = "fest" }, 2, 2));
        doc.Variables.Add(new CounterVariable { Name = "Nr" });
        var zpl = ZplWriter.WriteJob(Job(doc, 7, 3), Clock);
        Assert.Equal(1, Count(zpl, "^XA"));
        Assert.Contains("^PQ21,0,1,Y", zpl, StringComparison.Ordinal);
    }

    [Fact]
    public void Datenfehler_werden_nicht_verschluckt()
    {
        var doc = Doc(203, At(new TextItem { Content = "{Pflicht} {Unbekannt}" }, 2, 2, id: "text0001"));
        doc.Variables.Add(new PromptVariable { Name = "Pflicht", Required = true });
        var ex = Assert.Throws<ZplException>(() => ZplWriter.WriteJob(Job(doc, 1, 1), Clock));
        Assert.Equal(2, ex.Errors.Count);
        Assert.Equal("Pflicht", ex.Errors[0].VariableName);
        Assert.Equal("text0001", ex.Errors[1].ItemId);
        Assert.Contains(ex.Errors[0].Message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Zaehlerueberlauf_wird_fuer_die_Menge_geprueft()
    {
        var doc = Doc(203, At(new TextItem { Content = "{Nr}" }, 2, 2));
        doc.Variables.Add(new CounterVariable { Name = "Nr", Start = long.MaxValue - 1, Step = 1 });
        // Zwei Etiketten passen (…806, …807), beim dritten liefe der Zähler über
        var zpl = ZplWriter.WriteJob(Job(doc, 2, 1), Clock);
        Assert.Contains("^FD9223372036854775807^FS", zpl, StringComparison.Ordinal);
        var ex = Assert.Throws<ZplException>(() => ZplWriter.WriteJob(Job(doc, 3, 1), Clock));
        Assert.Equal("Nr", Assert.Single(ex.Errors).VariableName);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100_000, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 1000)]
    public void Menge_und_Kopien_ausserhalb_des_Bereichs(int quantity, int copies)
    {
        var ex = Assert.Throws<ZplException>(() => ZplWriter.WriteJob(Job(Doc(203), quantity, copies), Clock));
        var error = Assert.Single(ex.Errors);
        Assert.Null(error.ItemId);
        Assert.Null(error.VariableName);
    }

    [Fact]
    public void Kopien_von_Write_werden_geprueft()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Write(Doc(203), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Write(Doc(203), ZplWriter.MaxPrintQuantity + 1));
        Assert.Contains("^PQ99999999,0,1,Y", Write(Doc(203), ZplWriter.MaxPrintQuantity), StringComparison.Ordinal);
    }

    [Fact]
    public void Zu_grosser_Auftrag_wird_gemeldet_statt_erzeugt()
    {
        var doc = Doc(203, At(new TextItem { Content = "Nr. {Nr}" }, 2, 2));
        doc.Variables.Add(new CounterVariable { Name = "Nr" });
        var job = Job(doc, 100, 1);
        var engine = new LabelDataEngine(doc, job.PromptValues, job.CounterStarts, Clock);
        var all = ZplWriter.WriteJobBytes(job, engine, ZplWriter.MaxJobBytes, CancellationToken.None);
        Assert.Equal(new System.Text.UTF8Encoding(false).GetBytes(ZplWriter.WriteJob(job, Clock)), all);

        // Genau die Länge passt, ein Byte weniger nicht
        Assert.Equal(all, ZplWriter.WriteJobBytes(job, engine, all.Length, CancellationToken.None));
        var ex = Assert.Throws<ZplException>(() => ZplWriter.WriteJobBytes(job, engine, all.Length - 1, CancellationToken.None));
        var error = Assert.Single(ex.Errors);
        Assert.Null(error.ItemId);
        Assert.Null(error.VariableName);
    }

    [Fact]
    public void Abbruch_beim_Erzeugen_wirft()
    {
        var doc = Doc(203, At(new TextItem { Content = "Nr. {Nr}" }, 2, 2));
        doc.Variables.Add(new CounterVariable { Name = "Nr" });
        var job = Job(doc, 10, 1);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var engine = new LabelDataEngine(doc, job.PromptValues, job.CounterStarts, Clock);
        Assert.ThrowsAny<OperationCanceledException>(() => ZplWriter.WriteJobBytes(job, engine, ZplWriter.MaxJobBytes, cts.Token));
    }

    [Fact]
    public void Die_Uhr_wird_einmal_gelesen()
    {
        var clock = new CountingClock();
        var doc = Doc(203, At(new TextItem { Content = "{Nr} {D}" }, 2, 2));
        doc.Variables.Add(new CounterVariable { Name = "Nr" });
        doc.Variables.Add(new DateTimeVariable { Name = "D", Format = "HH:mm:ss.fff" });
        ZplWriter.WriteJob(Job(doc, 4, 1), clock);
        Assert.Equal(1, clock.Reads);
    }

    // ---------- Prüfungen und Determinismus ----------

    [Fact]
    public void Gleiche_Eingabe_ergibt_gleiche_Ausgabe()
    {
        LabelDocument Make() => Doc(300,
            At(new TextItem { Content = "Gleich" }, 1, 1, Rotation.R90),
            At(new TextItem { Content = "Grafik", Font = TextFont.Graphic }, 10, 10),
            At(new BarcodeItem { Symbology = Symbology.QrCode, Content = "gleich" }, 30, 5),
            At(new EllipseItem(), 50, 20));
        var first = Write(Make());
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        try
        {
            Assert.Equal(first, Write(Make()));
        }
        finally
        {
            CultureInfo.CurrentCulture = TestCulture.German;
        }
        Assert.DoesNotContain('\r', first);
        Assert.EndsWith("^XZ\n", first, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-0.5, 1)]
    [InlineData(1, -0.5)]
    [InlineData(5000, 1)]
    public void Objekt_ausserhalb_des_Bereichs_von_FO_wird_gemeldet(double x, double y)
    {
        var doc = Doc(203, At(new LineItem(), x, y, id: "linie001"));
        var ex = Assert.Throws<ZplException>(() => Write(doc));
        Assert.Equal("linie001", Assert.Single(ex.Errors).ItemId);
    }

    [Fact]
    public void Ungueltige_Einrichtung_wird_gemeldet()
    {
        var doc = Doc(250);
        doc.Setup.Darkness = 31;
        doc.Setup.SpeedIps = 0;
        doc.Setup.OffsetXMm = -1;
        doc.Setup.WidthMm = double.NaN;
        doc.Setup.Media = (MediaType)9;
        var ex = Assert.Throws<ZplException>(() => Write(doc));
        Assert.Equal(6, ex.Errors.Count);
        Assert.All(ex.Errors, e => Assert.Null(e.ItemId));
    }

    [Fact]
    public void Platzhalterfehler_im_Objekt_wird_gemeldet()
    {
        var doc = Doc(203, At(new TextItem { Content = "{offen" }, 1, 1, id: "text0002"));
        var ex = Assert.Throws<ZplException>(() => Write(doc));
        Assert.Equal("text0002", Assert.Single(ex.Errors).ItemId);
    }

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    private sealed class CountingClock : IClock
    {
        public int Reads { get; private set; }

        public DateTimeOffset Now
        {
            get
            {
                Reads++;
                return new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            }
        }
    }
}
