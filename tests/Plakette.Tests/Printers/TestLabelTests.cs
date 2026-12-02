// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;
using Plakette.UI.Printers;

namespace Plakette.Tests.Printers;

/// <summary>Das feste Testetikett: im dpi des Druckers, alles auf dem Etikett, Druck in eine Datei im Temp-Ordner.</summary>
public sealed class TestLabelTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 14, 5, 0, TimeSpan.FromHours(1));

    [Theory]
    [InlineData(203, 2)]
    [InlineData(300, 3)]
    [InlineData(600, 6)]
    public void Testetikett_hat_das_dpi_des_Druckers_und_alles_liegt_auf_dem_Etikett(int dpi, int module)
    {
        var printer = new PrinterDefinition("t", "Lager {Halle} 2", PrinterKind.File, "x.zpl", dpi);
        var doc = TestLabel.Create(printer, Now);

        Assert.Equal(dpi, doc.Setup.Dpi);
        Assert.Equal(50, doc.Setup.WidthMm);
        Assert.Equal(25, doc.Setup.HeightMm);
        Assert.Empty(doc.Variables);
        var barcode = Assert.Single(doc.Items.OfType<BarcodeItem>());
        Assert.Equal(Symbology.Code128, barcode.Symbology);
        Assert.Equal(module, barcode.ModuleWidthDots);
        Assert.Equal("TEST-" + dpi, barcode.Content);
        Assert.Single(doc.Items.OfType<RectangleItem>());

        var texts = doc.Items.OfType<TextItem>().ToArray();
        Assert.Equal(3, texts.Length);
        Assert.All(texts, t => Assert.Equal(TextFont.Graphic, t.Font));
        var resolved = texts.Select(t => LabelRenderer.ResolveContent(t, ResolvedLabel.Empty, out _)).ToArray();
        Assert.Equal("Plakette-Testetikett", resolved[0]);
        // Klammern im Namen sind Text, kein Platzhalter
        Assert.Equal("Lager {Halle} 2", resolved[1]);
        Assert.Equal($"{dpi} dpi · 27.11.2026 14:05", resolved[2]);

        int width = Units.ToDots(50, dpi), height = Units.ToDots(25, dpi);
        var bounds = new List<DotRect>();
        foreach (var item in doc.Items)
        {
            var content = LabelRenderer.ResolveContent(item, ResolvedLabel.Empty, out var error);
            Assert.Null(error);
            var layout = LabelLayout.Measure(item, content, dpi);
            Assert.Null(layout.Error);
            Assert.True(layout.Bounds.X >= 0 && layout.Bounds.Y >= 0 && layout.Bounds.Right <= width && layout.Bounds.Bottom <= height,
                $"{item.GetType().Name} {layout.Bounds} außerhalb {width}×{height}");
            if (item is not RectangleItem) bounds.Add(layout.Bounds);
        }
        // Text und Barcode übereinander, ohne sich zu überdecken, und innerhalb des Rahmens (1 mm Rand)
        for (int i = 1; i < bounds.Count; i++) Assert.True(bounds[i].Y >= bounds[i - 1].Bottom, $"Objekt {i} überdeckt Objekt {i - 1}");
        int frame = Units.ToDots(TestLabel.FrameMm + TestLabel.FrameThicknessMm, dpi);
        Assert.All(bounds, b => Assert.True(b.X >= frame && b.Right <= width - frame && b.Bottom <= height - frame, b.ToString()));

        // Barcode waagrecht mittig und links wie rechts mindestens die Ruhezone von 10 Modulen bis zum Rahmen
        var bars = bounds[^1];
        Assert.InRange(bars.X - (width - bars.Right), -1, 1);
        Assert.True(bars.X - frame >= 10 * module, $"links nur {bars.X - frame} Punkte bis zum Rahmen");
        Assert.True(width - frame - bars.Right >= 10 * module, $"rechts nur {width - frame - bars.Right} Punkte bis zum Rahmen");
    }

    [Fact]
    public async Task Testetikett_an_Datei_Drucker_im_Temp_Ordner()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("t", "Datei 300", PrinterKind.File, temp.File("test.zpl"), 300);
        var job = TestLabel.Job(printer, Now);
        var result = await new PrintService(new FixedClock(Now)).PrintAsync(job, printer, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(1, result.LabelCount);
        var zpl = File.ReadAllText(temp.File("test.zpl"), Encoding.UTF8);
        Assert.Equal(ZplWriter.WriteJob(job, new FixedClock(Now)), zpl);
        Assert.Contains("^PW600\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^LL300\n", zpl, StringComparison.Ordinal);
        Assert.Contains("^BY3,", zpl, StringComparison.Ordinal);
        Assert.Contains("^BC", zpl, StringComparison.Ordinal);
        Assert.Contains("TEST-300", zpl, StringComparison.Ordinal);
        Assert.Contains("^GFA,", zpl, StringComparison.Ordinal);
        Assert.Contains("^PQ1,0,1,Y", zpl, StringComparison.Ordinal);
        Assert.EndsWith("^XZ\n", zpl, StringComparison.Ordinal);
    }
}
