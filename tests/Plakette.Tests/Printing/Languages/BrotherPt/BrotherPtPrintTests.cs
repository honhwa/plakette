// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14 Abnahme 5: Rohdruck über die Test-Plattform (Windows-Warteschlange wie <c>USB001</c>) liefert
/// dieselben Bytes wie der Erzeuger; Druck in Datei schreibt sie als <c>.bin</c>; ein Fehler im Rand sendet nichts; das
/// Testetikett der Seite Drucker passt auf 12-mm-Band. Nie an echte Drucker – der Benutzer testet selbst.
/// </summary>
public sealed class BrotherPtPrintTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    private static PrintJob Job() => C14Documents.Get("several").Job();

    private static PrinterDefinition Queue(string name = "Brother PT-P710BT") =>
        new("pt", name, PrinterKind.System, name) { Language = PrinterLanguage.BrotherPt, ProfileId = "brother-pt-p710bt" };

    [Fact]
    public async Task Systemwarteschlange_bekommt_genau_die_Bytes_des_Erzeugers()
    {
        var expected = PrinterLanguages.WriteJob(Job(), Clock, PrinterLanguage.BrotherPt);
        var platform = new QueuePlatform();
        var result = await new PrintService(Clock, () => platform).PrintAsync(Job(), Queue(), CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal(3, result.LabelCount);
        Assert.Equal("Brother PT-P710BT", platform.Queue);
        Assert.Equal(expected, platform.Data);
        Assert.Empty(BrotherPtReferenceReader.Read(platform.Data!).Problems);
    }

    [Fact]
    public async Task Etikett_mit_Bindung_geht_auch_ueber_einen_Drucker_mit_Standardsprache_als_P_touch_Raster()
    {
        var platform = new QueuePlatform();
        var printer = new PrinterDefinition("s", "Etikett", PrinterKind.System, "Q");
        var result = await new PrintService(Clock, () => platform).PrintAsync(Job(), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal(PrinterLanguages.WriteJob(Job(), Clock, PrinterLanguage.BrotherPt), platform.Data);
    }

    [Fact]
    public async Task Druck_in_Datei_schreibt_die_Bytes_als_bin()
    {
        using var temp = new TempFolder();
        var path = temp.File("etikett.bin");
        var printer = new PrinterDefinition("f", "Datei", PrinterKind.File, path) { Language = PrinterLanguage.BrotherPt };
        var result = await new PrintService(Clock).PrintAsync(Job(), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal(PrinterLanguages.WriteJob(Job(), Clock, PrinterLanguage.BrotherPt), File.ReadAllBytes(path));
        Assert.Equal(".bin", PrinterLanguages.Extension(PrinterLanguage.BrotherPt));
    }

    [Fact]
    public async Task Fehler_im_Rand_sendet_nichts()
    {
        var doc = C14Documents.Pt(50, 12);
        doc.Items.Add(new RectangleItem { Id = "rand", X = 0, Y = 0, WidthMm = 1, HeightMm = 1, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        var platform = new QueuePlatform();
        var result = await new PrintService(Clock, () => platform).PrintAsync(
            new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Queue(), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Null(platform.Data);
    }

    [Fact]
    public async Task Testetikett_der_Seite_Drucker_geht_auf_12_mm_Band()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
        var printer = Queue() with { Dpi = 203 };
        var job = Plakette.UI.Printers.TestLabel.Job(printer, now);
        var setup = job.Document.Setup;
        Assert.Equal((64.0, 12.0, 203, MediaType.Continuous), (setup.WidthMm, setup.HeightMm, setup.Dpi, setup.Media));
        Assert.Empty(BrotherPtMedia.Problems(setup));
        Assert.Empty(PrintSupport.Unsupported(job.Document, PrinterLanguage.BrotherPt));
        // Rahmen und Inhalt liegen ganz im Druckbereich: der Erzeuger lehnt nichts ab, eine Seite, der Leser findet nichts
        var expected = PrinterLanguages.WriteJob(job, Clock, PrinterLanguage.BrotherPt);
        var read = BrotherPtReferenceReader.Read(expected);
        Assert.Empty(read.Problems);
        var page = Assert.Single(read.Pages);
        Assert.Equal(12, page.WidthMm);
        Assert.True(page.Canvas!.BlackCount() > 0);
        var platform = new QueuePlatform();
        var result = await new PrintService(Clock, () => platform).PrintAsync(job, printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal(expected, platform.Data);

        // Ein ZPL-Drucker bekommt das Testetikett wie bisher
        var zpl = Plakette.UI.Printers.TestLabel.Create(printer with { Language = PrinterLanguage.Zpl }, now).Setup;
        Assert.Equal((50.0, 25.0, MediaType.Gap), (zpl.WidthMm, zpl.HeightMm, zpl.Media));
    }

    [Theory]
    [InlineData(6.0, 64.0)]
    [InlineData(9.0, 64.0)]
    [InlineData(12.0, 64.0)]
    [InlineData(18.0, 100.0)]
    [InlineData(24.0, 100.0)]
    public void Testetikett_passt_auf_jedes_waehlbare_Band(double tape, double length)
    {
        // Prüfbefund C14 Runde 1: das Band des Testetiketts ist auf der Druckerkarte wählbar; Rahmen und Texte liegen auf
        // jedem Band ganz im Druckbereich (der Erzeuger lehnt nichts ab, der unabhängige Leser findet nichts)
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
        var printer = Queue() with { Dpi = 300 };
        var job = Plakette.UI.Printers.TestLabel.Job(printer, now, tape);
        var setup = job.Document.Setup;
        Assert.Equal((length, tape, 300, MediaType.Continuous), (setup.WidthMm, setup.HeightMm, setup.Dpi, setup.Media));
        Assert.Empty(BrotherPtMedia.Problems(setup));
        // Auf jedem Band mindestens „Plakette · ICT Baden“ (breite Bänder: Fußzeile, Logo, QR-Code und Code 128)
        Assert.Contains(job.Document.Items.OfType<TextItem>(), t => t.Content.Contains(Plakette.Core.Printing.TestLabels.TestLabelBrand.ShortName, StringComparison.Ordinal)
            || t.Content == Plakette.Core.Resources.PrinterStrings.Printers_TestLabel_Footer);
        if (tape >= 18) Assert.Contains(job.Document.Items, i => i is BarcodeItem { Symbology: Symbology.QrCode });
        var read = BrotherPtReferenceReader.Read(PrinterLanguages.WriteJob(job, Clock, PrinterLanguage.BrotherPt));
        Assert.Empty(read.Problems);
        var page = Assert.Single(read.Pages);
        Assert.Equal((int)tape, page.WidthMm);
        Assert.True(page.Canvas!.BlackCount() > 0);
    }

    [Fact]
    public void Testetikett_zeigt_jede_Zeile_ganz_in_allen_Sprachen_und_auf_jedem_Band()
    {
        // Restbefund C14: auf breitem Band werden die Zeilen größer; eine lange Übersetzung (z. B. Spanisch) darf dabei
        // kein Wort still verlieren – die Zeile wird kleiner, bis sie passt
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
        var printer = Queue() with { Dpi = 203 };
        var pitch = BrotherPtLanguage.Info.Pitch(203);
        var previousUi = System.Globalization.CultureInfo.CurrentUICulture;
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                foreach (double tape in new[] { 6.0, 9.0, 12.0, 18.0, 24.0 })
                {
                    var document = Plakette.UI.Printers.TestLabel.Create(printer, now, tape);
                    var texts = document.Items.OfType<TextItem>().ToList();
                    Assert.Contains(texts, t => t.Content.Contains(Plakette.Core.Printing.TestLabels.TestLabelBrand.ShortName, StringComparison.Ordinal)
                        || t.Content == Plakette.Core.Resources.PrinterStrings.Printers_TestLabel_Footer);
                    foreach (var text in texts)
                    {
                        var block = TextBlock.Create(text, text.Content, pitch);
                        Assert.False(block.Overflowed || block.BrokeWord, $"{culture}, {tape} mm: {text.Content}");
                        Assert.Equal(text.Content, string.Join(' ', block.Lines));
                    }
                }
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previousUi;
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Testetikett_ohne_oder_mit_unbekanntem_Band_ist_auf_12_mm()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
        foreach (double? tape in new double?[] { null, 3.5, 15, 100 })
            Assert.Equal(12.0, Plakette.UI.Printers.TestLabel.Create(Queue(), now, tape).Setup.HeightMm);
        // Andere Sprachen beachten das Band nicht
        Assert.Equal(25.0, Plakette.UI.Printers.TestLabel.Create(Queue() with { Language = PrinterLanguage.Zpl }, now, 24).Setup.HeightMm);
    }

    /// <summary>Eine Plattform mit einer Test-Warteschlange, die die gesendeten Bytes merkt.</summary>
    private sealed class QueuePlatform : IPlatform, IPrinterProvider
    {
        public string Name => "Test";

        public IPrinterProvider Printers => this;

        public string? Queue { get; private set; }

        public byte[]? Data { get; private set; }

        public bool IsSupported => true;

        public string? UnsupportedReason => null;

        public string? DefaultPrinterName => null;

        public IReadOnlyList<SystemPrinter> List() => [];

        public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
        {
            Queue = queueName;
            Data = data;
            return Task.CompletedTask;
        }
    }
}
