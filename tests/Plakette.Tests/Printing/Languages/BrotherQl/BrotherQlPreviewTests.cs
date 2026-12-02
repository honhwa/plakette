// SPDX-License-Identifier: MIT
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Pages;
using SkiaSharp;

namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>
/// Spezifikation 0.3 §7 C4 („die Vorschau für Ziel Druck dieser Sprache wird gleich beschnitten“): Die Vorschau zeigt den nicht
/// druckbaren Rand grau, genau außerhalb des Druckbereichs des Erzeugers (auch gedreht und verschoben); die Seite Drucken
/// meldet Schwarzes im Rand und Formate ohne Medium schon vor dem Druck und sperrt „Drucken“.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class BrotherQlPreviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));

    /// <summary>Die Vorschau im Maßstab 1, im Punktraster von Brother QL.</summary>
    private static SKBitmap Preview(LabelDocument doc) =>
        LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { DotsPerMm = BrotherQlLanguage.Info.DotsPerMm });

    private static bool IsWhite(SKColor color) => color == SKColors.White;

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 0.5)]
    public void Vorschau_ist_grau_genau_ausserhalb_des_Druckbereichs(bool rotate, double offsetX, double offsetY)
    {
        var doc = C4Documents.Ql(29, 90, MediaType.Gap);
        doc.Items.Clear();
        doc.Setup.Rotate180 = rotate;
        doc.Setup.OffsetXMm = offsetX;
        doc.Setup.OffsetYMm = offsetY;
        var window = BrotherQlPreview.Window(doc.Setup)!.Value;
        using var bitmap = Preview(doc);
        BrotherQlPreview.MarkMargin(bitmap, doc, PrinterLanguage.BrotherQl, 1);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                bool inside = x >= window.Left && x < window.Right && y >= window.Top && y < window.Bottom;
                Assert.True(inside == IsWhite(bitmap.GetPixel(x, y)), $"Punkt {x}/{y}");
            }
        }

        // Ein Rechteck, das den Druckbereich der Vorschau genau füllt, wird gedruckt; einen Punkt weiter links ist es ein Fehler
        var job = new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
        double perMm = BrotherQlLanguage.Info.DotsPerMm(300);
        void Fill(int left) => doc.Items.Add(new RectangleItem
        {
            Id = "bereich", X = left / perMm, Y = window.Top / perMm, WidthMm = (window.Right - window.Left) / perMm,
            HeightMm = (window.Bottom - window.Top) / perMm, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid,
        });
        Fill(window.Left);
        var page = Assert.Single(QlJob.Parse(PrinterLanguages.WriteJob(job, new FixedClock(Now), PrinterLanguage.BrotherQl)).Pages);
        Assert.All(page.Raster, line => Assert.Contains(line, b => b != 0));
        doc.Items.Clear();
        Fill(window.Left - 1);
        Assert.Throws<Plakette.Core.Zpl.ZplException>(() => PrinterLanguages.WriteJob(job, new FixedClock(Now), PrinterLanguage.BrotherQl));
    }

    [Fact]
    public void Andere_Sprachen_und_Formate_ohne_Medium_bleiben_unveraendert()
    {
        var doc = C4Documents.Ql(29, 90, MediaType.Gap);
        using var bitmap = Preview(doc);
        var before = bitmap.Bytes;
        BrotherQlPreview.MarkMargin(bitmap, doc, PrinterLanguage.Zpl, 1);
        doc.Setup.HeightMm = 45;
        BrotherQlPreview.MarkMargin(bitmap, doc, PrinterLanguage.BrotherQl, 1);
        Assert.Equal(before, bitmap.Bytes);
        Assert.Null(BrotherQlPreview.Window(doc.Setup));
        doc.Setup.Media = MediaType.BlackMark;
        Assert.Null(BrotherQlPreview.Window(doc.Setup));
    }

    [Fact]
    public void Seite_Drucken_meldet_den_Rand_vor_dem_Druck_und_sperrt_Drucken()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("ql", "QL-820NWB", PrinterKind.File, temp.File("ql.bin")) { Language = PrinterLanguage.BrotherQl, Dpi = 300 };
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = "ql" });
            var doc = C4Documents.Ql(62, 29, MediaType.Continuous);
            state.ReplaceDocument(doc, edited: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Equal("ql", page.SelectedPrinter?.Id);
                Assert.Empty(page.GeneralErrors);
                Assert.True(page.PrintButton.IsEnabled);
                Assert.NotNull(page.PreviewImage.Source);

                // Ein Objekt im Rand: Fehler mit der Stelle, „Drucken“ gesperrt
                var changed = C4Documents.Ql(62, 29, MediaType.Continuous);
                changed.Items.Add(new RectangleItem { Id = "rand", X = 0.5, Y = 10, WidthMm = 0.5, HeightMm = 0.5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
                state.ReplaceDocument(changed, edited: false);
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                var pattern = Plakette.Core.Resources.QlRasterStrings.QlRaster_Error_Margin;
                Assert.Contains(page.GeneralErrors, e => e.StartsWith(pattern[..pattern.IndexOf("{0}", StringComparison.Ordinal)], StringComparison.Ordinal));
                Assert.False(page.PrintButton.IsEnabled);

                // Ein Format ohne Medium steht ebenso vor dem Druck da
                var format = C4Documents.Ql(62, 29, MediaType.Continuous);
                format.Setup.Media = MediaType.Gap;
                format.Setup.HeightMm = 45;
                state.ReplaceDocument(format, edited: false);
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Contains(page.GeneralErrors, e => e.Contains("setup.heightMm", StringComparison.Ordinal));
                Assert.False(page.PrintButton.IsEnabled);
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }
}
