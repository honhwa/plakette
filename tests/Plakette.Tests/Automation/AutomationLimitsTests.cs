// SPDX-License-Identifier: MIT
using Plakette.Core.Automation;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Automation;

/// <summary>C8 Abnahme 6: die Grenzen aus §6.5, jeweils an der Grenze und eins darüber.</summary>
public sealed class AutomationLimitsTests
{
    [Fact]
    public void Grenzen_haben_die_Werte_aus_dem_Vertrag()
    {
        Assert.Equal(4 * 1024 * 1024, AutomationLimits.MaxInputBytes);
        Assert.Equal(32L * 1024 * 1024, AutomationLimits.MaxFileBytes);
        Assert.Equal(200, AutomationLimits.MaxOperations);
        Assert.Equal(40_000, AutomationLimits.MaxTextChars);
        Assert.Equal(200_000, AutomationLimits.MaxLargeTextChars);
        Assert.Equal(1568, AutomationLimits.MaxImagePixels);
        Assert.Equal(1_000_000, AutomationLimits.MaxPngBytes);
        Assert.Equal(200_000, AutomationLimits.MaxPrinterCodeChars);
        Assert.Equal(16, AutomationLimits.MaxDocuments);
        Assert.Equal(8 * 1024 * 1024, AutomationLimits.MaxLiveMessageBytes);
    }

    [Fact]
    public void Eingabe_an_der_Grenze_und_darueber()
    {
        AutomationLimits.CheckInput(AutomationLimits.MaxInputBytes);
        Assert.Equal(AutomationCodes.Size, Assert.Throws<AutomationException>(() => AutomationLimits.CheckInput(AutomationLimits.MaxInputBytes + 1L)).Code);
    }

    [Fact]
    public void Operationen_an_der_Grenze_und_darueber()
    {
        AutomationLimits.CheckOperations(AutomationLimits.MaxOperations);
        Assert.Equal(AutomationCodes.Size, Assert.Throws<AutomationException>(() => AutomationLimits.CheckOperations(AutomationLimits.MaxOperations + 1)).Code);
    }

    [Fact]
    public void Datei_an_der_Grenze_und_darueber()
    {
        AutomationLimits.CheckFile("a.plakette", AutomationLimits.MaxFileBytes);
        Assert.Equal(AutomationCodes.PathDenied, Assert.Throws<AutomationException>(() => AutomationLimits.CheckFile("a.plakette", AutomationLimits.MaxFileBytes + 1)).Code);
    }

    [Fact]
    public void Live_Nachricht_an_der_Grenze_und_darueber()
    {
        AutomationLimits.CheckLiveMessage(AutomationLimits.MaxLiveMessageBytes);
        var ex = Assert.Throws<AutomationException>(() => AutomationLimits.CheckLiveMessage(AutomationLimits.MaxLiveMessageBytes + 1L));
        Assert.Equal(AutomationCodes.Size, ex.Code);
        Assert.Contains((AutomationLimits.MaxLiveMessageBytes + 1L).ToString(System.Globalization.CultureInfo.CurrentCulture), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Png_an_der_Grenze_und_darueber()
    {
        Assert.True(AutomationLimits.FitsPng(AutomationLimits.MaxPngBytes));
        Assert.False(AutomationLimits.FitsPng(AutomationLimits.MaxPngBytes + 1));
    }

    [Fact]
    public void Druckercode_an_der_Grenze_und_darueber()
    {
        AutomationLimits.CheckPrinterCode(AutomationLimits.MaxPrinterCodeChars);
        Assert.Equal(AutomationCodes.Size, Assert.Throws<AutomationException>(() => AutomationLimits.CheckPrinterCode(AutomationLimits.MaxPrinterCodeChars + 1)).Code);
    }

    [Theory]
    [InlineData(AutomationLimits.MaxTextChars, 1)]
    [InlineData(AutomationLimits.MaxTextChars + 1, 2)]
    [InlineData(AutomationLimits.MaxLargeTextChars, 5)]
    [InlineData(AutomationLimits.MaxLargeTextChars + 1, 6)]
    public void Text_kommt_seitenweise_mit_Cursor(int length, int pages)
    {
        var text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + i % 26)));
        var parts = new List<string>();
        string? cursor = null;
        do
        {
            var page = AutomationLimits.Page(text, cursor);
            Assert.True(page.Text.Length <= AutomationLimits.MaxTextChars);
            Assert.Equal(length, page.TotalChars);
            parts.Add(page.Text);
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        Assert.Equal(pages, parts.Count);
        Assert.Equal(text, string.Concat(parts));
        Assert.Null(AutomationLimits.Page(text, null, AutomationLimits.MaxLargeTextChars + 1).NextCursor);
    }

    [Fact]
    public void Seiten_teilen_kein_Ersatzpaar_und_lehnen_falsche_Cursor_ab()
    {
        var text = new string('a', 9) + "😀" + "bc";
        var first = AutomationLimits.Page(text, null, 10);
        Assert.Equal(9, first.Text.Length);
        var second = AutomationLimits.Page(text, first.NextCursor, 10);
        Assert.StartsWith("😀", second.Text, StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => AutomationLimits.Page(text, "kaputt"));
        Assert.Throws<ArgumentException>(() => AutomationLimits.Page("kurz", first.NextCursor));
    }

    [Fact]
    public void Bild_an_der_Grenze_und_darueber()
    {
        // 100 × 50 mm bei 600 dpi: 2400 × 1200 Punkte – die längste Kante wird auf die Grenze verkleinert
        var document = C8Documents.Simple();
        document.Setup.WidthMm = 100;
        document.Setup.HeightMm = 50;
        document.Setup.Dpi = 600;
        var policy = new AutomationPolicy(new PlaketteSettings());

        foreach (var (requested, expected) in new[] { (AutomationLimits.MaxImagePixels, 1568), (AutomationLimits.MaxImagePixels + 1, 1568), (800, 800) })
        {
            var result = AutomationPreview.Render(document, new AutomationPreviewRequest { MaxPixels = requested }, policy, new Core.Data.FixedClock(DateTimeOffset.UnixEpoch));
            Assert.Equal(expected, Math.Max(result.Width, result.Height));
            Assert.True(result.Png.Length <= AutomationLimits.MaxPngBytes);
            using var decoded = SKBitmap.Decode(result.Png);
            Assert.Equal(result.Width, decoded.Width);
        }
    }

    [Fact]
    public void Grosses_unruhiges_Bild_bleibt_unter_einem_MB()
    {
        // Ein Rauschbild füllt das ganze Etikett: als PNG kaum zu packen
        var random = new Random(8);
        var bytes = new byte[600 * 600];
        random.NextBytes(bytes);
        using var noise = new SKBitmap(600, 600, SKColorType.Gray8, SKAlphaType.Opaque);
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, noise.GetPixels(), bytes.Length);
        using var png = SKImage.FromBitmap(noise).Encode(SKEncodedImageFormat.Png, 100);
        var document = new LabelDocument();
        document.Setup.WidthMm = 200;
        document.Setup.HeightMm = 200;
        document.Setup.Dpi = 600;
        var assetId = LabelAssets.Add(document, png.ToArray(), "image/png", "rauschen.png");
        document.Items.Add(new ImageItem { AssetId = assetId, WidthMm = 200, HeightMm = 200 });

        var result = AutomationPreview.Render(document, new AutomationPreviewRequest(), new AutomationPolicy(new PlaketteSettings()));

        Assert.True(result.Png.Length <= AutomationLimits.MaxPngBytes, result.Png.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(Math.Max(result.Width, result.Height) <= AutomationLimits.MaxImagePixels);
    }
}
