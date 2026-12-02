// SPDX-License-Identifier: MIT
using Plakette.Core.Barcodes;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using SkiaSharp;

namespace Plakette.Tests.Barcodes;

/// <summary>
/// Rundlauf (Spezifikation §11): Etikett mit Barcode rendern (<see cref="LabelRenderer"/>) → mit dem Leser von
/// zxing-cpp lesen → gleicher Inhalt. Für jede der 15 Symbologien, bei 203 und 300 dpi und in allen vier Drehungen.
/// </summary>
public sealed class BarcodeRoundTripTests
{
    /// <summary>Inhalt je Typ und was der Leser (HRI-Schreibweise) daraus liest.</summary>
    private static readonly Dictionary<Symbology, (string Content, string Expected)> s_samples = new()
    {
        [Symbology.Code128] = ("Plakette-128 abc", "Plakette-128 abc"),
        [Symbology.Gs1_128] = ("(01)09521234543213(10)ABC123", "(01)09521234543213(10)ABC123"),
        [Symbology.Code39] = ("PLAKETTE-39 $/+%", "PLAKETTE-39 $/+%"),
        [Symbology.Code93] = ("Plakette 93", "Plakette 93"),
        [Symbology.Ean13] = ("590123412345", "5901234123457"),
        [Symbology.Ean8] = ("9638507", "96385074"),
        [Symbology.UpcA] = ("03600029145", "036000291452"),
        [Symbology.UpcE] = ("0123456", "0012345000065"),
        [Symbology.Interleaved2of5] = ("12345678", "12345678"),
        [Symbology.Codabar] = ("A40156B", "A40156B"),
        [Symbology.QrCode] = ("Plakette – QR äöü 你好", "Plakette – QR äöü 你好"),
        [Symbology.DataMatrix] = ("Plakette DataMatrix 123", "Plakette DataMatrix 123"),
        [Symbology.Gs1DataMatrix] = ("(01)09521234543213(17)261231(10)ABC", "(01)09521234543213(17)261231(10)ABC"),
        [Symbology.Pdf417] = ("Plakette PDF417", "Plakette PDF417"),
        [Symbology.Aztec] = ("Plakette Aztec", "Plakette Aztec"),
    };

    public static TheoryData<Symbology, int, Rotation> AllCases()
    {
        var data = new TheoryData<Symbology, int, Rotation>();
        foreach (var symbology in s_samples.Keys)
            foreach (var dpi in new[] { 203, 300 })
                foreach (var rotation in Enum.GetValues<Rotation>())
                    data.Add(symbology, dpi, rotation);
        return data;
    }

    [Fact]
    public void Alle_15_Symbologien_von_0_1_haben_ein_Beispiel_und_werden_kodiert()
    {
        // Die übrigen Typen der Formatversion 2 prüft SymbologyRoundTripTests (B6)
        Assert.Equal(15, s_samples.Count);
        Assert.All(s_samples.Keys, s => Assert.True(BarcodeEncoder.IsSupported(s), s.ToString()));
    }

    [Theory]
    [MemberData(nameof(AllCases))]
    public void Gerenderter_Barcode_wird_mit_gleichem_Inhalt_gelesen(Symbology symbology, int dpi, Rotation rotation)
    {
        var (content, expected) = s_samples[symbology];
        var item = new BarcodeItem
        {
            Symbology = symbology,
            Content = content,
            ModuleWidthDots = dpi >= 300 ? 3 : 2,
            HeightMm = 12,
            Rotation = rotation,
        };
        using var bitmap = RenderAlone(item, dpi);
        var read = BarcodeTestReader.Read(bitmap, symbology);
        Assert.True(read.Count == 1, $"{symbology} @ {dpi} dpi, {rotation}: {read.Count} Codes gelesen");
        Assert.Equal(expected, Normalize(symbology, read[0].Text));
        if (symbology is Symbology.Gs1_128 or Symbology.Gs1DataMatrix) Assert.Equal(ZXingCpp.ContentType.GS1, read[0].ContentType);
    }

    [Theory]
    [InlineData(Symbology.Code39, "CODE 39", "CODE 39R")]
    [InlineData(Symbology.Interleaved2of5, "1234567", "12345670")]
    public void Mit_Pruefziffer_liest_der_Leser_die_ergaenzte_Ziffer(Symbology symbology, string content, string expected)
    {
        var item = new BarcodeItem { Symbology = symbology, Content = content, CheckDigit = true, ModuleWidthDots = 2, X = 0, Y = 0 };
        using var bitmap = RenderAlone(item, 203);
        var read = BarcodeTestReader.Read(bitmap, symbology);
        Assert.Single(read);
        Assert.Equal(expected, read[0].Text);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(2.5)]
    [InlineData(3.0)]
    public void Verhaeltnis_aendert_die_Breite_und_bleibt_lesbar(double ratio)
    {
        foreach (var symbology in new[] { Symbology.Code39, Symbology.Interleaved2of5, Symbology.Codabar })
        {
            var item = new BarcodeItem { Symbology = symbology, Content = s_samples[symbology].Content, Ratio = ratio, ModuleWidthDots = 2 };
            using var bitmap = RenderAlone(item, 203);
            var read = BarcodeTestReader.Read(bitmap, symbology);
            Assert.Single(read);
            Assert.Equal(s_samples[symbology].Expected, read[0].Text);
        }
        var narrow = LabelLayout.Measure(new BarcodeItem { Symbology = Symbology.Code39, Content = "ABC", Ratio = 2.0 }, "ABC", 203);
        var wide = LabelLayout.Measure(new BarcodeItem { Symbology = Symbology.Code39, Content = "ABC", Ratio = 3.0 }, "ABC", 203);
        Assert.True(wide.Bounds.Width > narrow.Bounds.Width);
    }

    [Fact]
    public void Invertierter_Barcode_auf_schwarzer_Flaeche_ist_hell_auf_dunkel_lesbar()
    {
        var barcode = new BarcodeItem { Symbology = Symbology.QrCode, Content = "invertiert", ModuleWidthDots = 4, X = 10, Y = 10, Inverted = true };
        var layout = LabelLayout.Measure(barcode, barcode.Content, 203);
        var background = new RectangleItem
        {
            X = 5, Y = 5, Filled = true,
            WidthMm = Units.ToMm(layout.Bounds.Width, 203) + 10, HeightMm = Units.ToMm(layout.Bounds.Height, 203) + 10,
        };
        var doc = new LabelDocument { Setup = { WidthMm = background.WidthMm + 10, HeightMm = background.HeightMm + 10, Dpi = 203 } };
        doc.Items.Add(background);
        doc.Items.Add(barcode);
        using var bitmap = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions());
        Assert.Empty(BarcodeTestReader.Read(bitmap, Symbology.QrCode));
        var read = BarcodeTestReader.Read(bitmap, Symbology.QrCode, tryInvert: true);
        Assert.Single(read);
        Assert.Equal("invertiert", read[0].Text);
    }

    [Fact]
    public void Platzhalter_werden_vor_dem_Kodieren_ersetzt()
    {
        var item = new BarcodeItem { Symbology = Symbology.Code128, Content = "SN-{Nummer}", X = 5, Y = 5 };
        var layout = LabelLayout.Measure(item, "SN-0042", 203);
        var doc = new LabelDocument { Setup = { WidthMm = Units.ToMm(layout.Bounds.Right, 203) + 5, HeightMm = 30 } };
        doc.Items.Add(item);
        using var bitmap = LabelRenderer.Render(doc, new ResolvedLabel(new Dictionary<string, string> { ["nummer"] = "0042" }), new RenderOptions());
        var read = BarcodeTestReader.Read(bitmap, Symbology.Code128);
        Assert.Single(read);
        Assert.Equal("SN-0042", read[0].Text);
    }

    /// <summary>UPC-A liest zxing-cpp in der 13-stelligen EAN-Schreibweise (führende 0).</summary>
    private static string Normalize(Symbology symbology, string text) =>
        symbology == Symbology.UpcA && text.Length == 13 && text[0] == '0' ? text[1..] : text;

    /// <summary>Etikett nur mit diesem Barcode, mit ausreichend Ruhezone (mindestens 10 Module bzw. 5 mm) rundum.</summary>
    internal static SKBitmap RenderAlone(BarcodeItem item, int dpi)
    {
        var probe = LabelLayout.Measure(item, item.Content, dpi);
        Assert.Null(probe.Error);
        double margin = Math.Max(5, Units.ToMm(10 * item.ModuleWidthDots, dpi));
        item.X = margin;
        item.Y = margin;
        var doc = new LabelDocument
        {
            Setup =
            {
                Dpi = dpi,
                WidthMm = Units.ToMm(probe.Bounds.Width, dpi) + 2 * margin + 1,
                HeightMm = Units.ToMm(probe.Bounds.Height, dpi) + 2 * margin + 1,
            },
        };
        doc.Items.Add(item);
        return LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions());
    }
}
