// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages.Raster;
using Plakette.Core.Rendering;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.Printing.Languages;

/// <summary>B17: Rasterdruck an Systemdrucker und in PDF – Bögen mit Seitenlayout, Vorschau = Druck, doppelseitig.</summary>
public sealed class RasterPrintingTests
{
    private static readonly IClock Clock = new FixedClock();

    private static LabelDocument Doc(double width = 50, double height = 30)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = width, HeightMm = height } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Raster };
        doc.Items.Add(new RectangleItem { Id = "r", X = 2, Y = 2, WidthMm = width - 4, HeightMm = height - 4, ThicknessMm = 0.5, Color = "#C00000" });
        doc.Items.Add(new TextItem { Id = "t", X = 5, Y = 5, Content = "{N}", FontHeightMm = 4 });
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        return doc;
    }

    private static PrintJob Job(LabelDocument doc, int quantity, int copies = 1) =>
        new(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>());

    [Fact]
    public void Bogen_A4_mit_Raendern_und_Reihenfolge()
    {
        var setup = new LabelSetup { WidthMm = 70, HeightMm = 37 };
        setup.Paper.Kind = PaperKind.Sheet;
        setup.Paper.FormatName = "A4";
        setup.Layout.Columns = 3;
        setup.Layout.Rows = 8;
        setup.Layout.MarginTopMm = 0.5;
        var plan = SheetComposer.Plan(setup);
        Assert.Equal((210.0, 297.0), (plan.PageWidthMm, plan.PageHeightMm));
        Assert.Equal("A4", plan.PaperName);
        Assert.Equal(24, plan.Cells.Count);
        Assert.Equal(new SheetCell(0, 0.5), plan.Cells[0]);
        Assert.Equal(new SheetCell(70, 0.5), plan.Cells[1]);
        Assert.Equal(new SheetCell(0, 37.5), plan.Cells[3]);

        setup.Layout.Order = LayoutOrder.Vertical;
        setup.Layout.StartCorner = LayoutCorner.BottomRight;
        plan = SheetComposer.Plan(setup);
        Assert.Equal(new SheetCell(140, 0.5 + 7 * 37), plan.Cells[0]);
        Assert.Equal(new SheetCell(140, 0.5 + 6 * 37), plan.Cells[1]);
    }

    [Fact]
    public void Querformat_und_eigene_Groesse()
    {
        var setup = new LabelSetup { WidthMm = 50, HeightMm = 30 };
        setup.Paper.Kind = PaperKind.Sheet;
        setup.Paper.WidthMm = 100;
        setup.Paper.HeightMm = 150;
        setup.Paper.Orientation = PaperOrientation.Landscape;
        var plan = SheetComposer.Plan(setup);
        Assert.Equal((150.0, 100.0), (plan.PageWidthMm, plan.PageHeightMm));
        Assert.Null(plan.PaperName);
    }

    [Fact]
    public void Layout_das_nicht_auf_den_Bogen_passt_ist_ein_Fehler()
    {
        var setup = new LabelSetup { WidthMm = 80, HeightMm = 30 };
        setup.Paper.Kind = PaperKind.Sheet;
        setup.Paper.FormatName = "A5";
        setup.Layout.Columns = 3;
        Assert.Throws<InvalidOperationException>(() => SheetComposer.Plan(setup));
    }

    [Fact]
    public void Rolle_ist_so_gross_wie_das_Layout()
    {
        var setup = new LabelSetup { WidthMm = 30, HeightMm = 20 };
        setup.Layout.Columns = 2;
        setup.Layout.HorizontalGapMm = 3;
        setup.Layout.MarginLeftMm = 1;
        var plan = SheetComposer.Plan(setup);
        Assert.False(plan.IsSheet);
        Assert.Equal((64.0, 20.0), (plan.PageWidthMm, plan.PageHeightMm));
    }

    [Fact]
    public void Seiten_zeigen_genau_die_Vorschau_an_ihren_Plaetzen()
    {
        var doc = Doc();
        doc.Setup.Paper.Kind = PaperKind.Sheet;
        doc.Setup.Paper.WidthMm = 110;
        doc.Setup.Paper.HeightMm = 70;
        doc.Setup.Layout.Columns = 2;
        doc.Setup.Layout.Rows = 2;
        doc.Setup.Layout.HorizontalGapMm = 2;
        doc.Setup.Layout.VerticalGapMm = 2;
        doc.Setup.Layout.MarginLeftMm = 3;
        doc.Setup.Layout.MarginTopMm = 3;
        var job = Job(doc, 5);
        var engine = LabelDataEngine.ForJob(job, Clock);
        var raster = RasterPrinting.Prepare(job, engine, "Test", CancellationToken.None);
        Assert.Equal(2, raster.PageCount);
        var plan = SheetComposer.Plan(doc.Setup);
        int index = 0;
        foreach (var page in raster.Pages)
        {
            Assert.Equal(Units.ToDots(110, 203), page.Width);
            for (int cell = 0; cell < plan.Cells.Count && index < 5; cell++, index++)
            {
                using var expected = LabelRenderer.Render(doc, engine.Resolve(index), new RenderOptions());
                int x = Units.ToDots(plan.Cells[cell].X, 203), y = Units.ToDots(plan.Cells[cell].Y, 203);
                Assert.True(SameArea(page, expected, x, y), $"Etikett {index + 1} weicht von der Vorschau ab");
            }
        }
        Assert.Equal(5, index);
    }

    [Fact]
    public void Doppelseitig_folgt_jeder_Seite_ihre_Rueckseite()
    {
        var doc = Doc();
        doc.Setup.Print.Duplex = DuplexMode.Duplex;
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "back", Side = PageSide.Back, Items = [new RectangleItem { Id = "x", X = 0, Y = 0, WidthMm = 10, HeightMm = 10, FillStyle = FillStyle.Solid }] });
        Assert.Empty(PrintSupport.Unsupported(doc, PrinterLanguage.Raster));
        var job = Job(doc, 2);
        var raster = RasterPrinting.Prepare(job, LabelDataEngine.ForJob(job, Clock), "Test", CancellationToken.None);
        Assert.True(raster.Duplex);
        Assert.Equal(4, raster.PageCount);
        var dark = raster.Pages.Select(p => p.GetPixel(2, 2).Red < 128).ToList();
        Assert.Equal([false, true, false, true], dark);
    }

    [Fact]
    public void PDF_hat_eine_Seite_je_Bild_und_die_Groesse_des_Papiers()
    {
        var doc = Doc(100, 50);
        var job = Job(doc, 3);
        var raster = RasterPrinting.Prepare(job, LabelDataEngine.ForJob(job, Clock), "Test", CancellationToken.None);
        var pdf = Encoding.Latin1.GetString(RasterPdf.Write(raster));
        Assert.StartsWith("%PDF", pdf, StringComparison.Ordinal);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type /Page\b").Count);
        var box = System.Text.RegularExpressions.Regex.Match(pdf, @"/MediaBox\s*\[([^\]]*)\]");
        Assert.True(box.Success);
        var numbers = box.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.InRange(numbers[2], 283, 284);
        Assert.InRange(numbers[3], 141, 142);
    }

    [Fact]
    public async Task Raster_in_eine_Datei_schreibt_ein_PDF()
    {
        using var temp = new TempFolder();
        var path = temp.File("etikett.pdf");
        var result = await new PrintService(Clock).PrintAsync(Job(Doc(), 2), new PrinterDefinition("f", "PDF", PrinterKind.File, path), CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Raster_an_einen_Systemdrucker_geht_ueber_die_Plattform()
    {
        var platform = new RasterPlatform();
        var service = new PrintService(Clock, () => platform);
        var printer = new PrinterDefinition("s", "Laser", PrinterKind.System, "Laser") { Language = PrinterLanguage.Raster };
        var doc = Doc();
        doc.Setup.Printer = null;
        var result = await service.PrintAsync(Job(doc, 3), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal("Laser", platform.Queue);
        Assert.Equal(3, platform.Pages);
    }

    [Fact]
    public async Task Raster_an_einen_Netzwerkdrucker_ist_ein_Fehler()
    {
        var result = await new PrintService(Clock).PrintAsync(Job(Doc(), 1), new PrinterDefinition("n", "Netz", PrinterKind.Network, "127.0.0.1:9"), CancellationToken.None);
        Assert.False(result.Success);
    }

    private static bool SameArea(SKBitmap page, SKBitmap label, int left, int top)
    {
        for (int y = 0; y < label.Height; y += 3)
            for (int x = 0; x < label.Width; x += 3)
                if (page.GetPixel(left + x, top + y) != label.GetPixel(x, y)) return false;
        return true;
    }

    private sealed class RasterPlatform : IPlatform
    {
        private readonly Queues _printers = new();

        public string Name => "Test";

        public IPrinterProvider Printers => _printers;

        public string? Queue => _printers.Queue;

        public int Pages => _printers.Pages;

        private sealed class Queues : IPrinterProvider, IRasterPrinterProvider
        {
            public string? Queue { get; private set; }

            public int Pages { get; private set; }

            public bool IsSupported => true;

            public string? UnsupportedReason => null;

            public string? DefaultPrinterName => null;

            public IReadOnlyList<SystemPrinter> List() => [];

            public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct) => throw new NotSupportedException();

            public Task PrintRasterAsync(string queueName, RasterDocument document, CancellationToken ct)
            {
                Queue = queueName;
                foreach (var page in document.Pages) Pages++;
                return Task.CompletedTask;
            }
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
