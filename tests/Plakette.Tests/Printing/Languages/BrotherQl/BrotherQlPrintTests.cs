// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherQl;

/// <summary>
/// Spezifikation 0.3 §7 C4 Abnahme 5: Rohdruck über einen Netz-Simulator auf 127.0.0.1 und über eine Test-Plattform
/// (Systemwarteschlange) liefert dieselben Bytes wie der Erzeuger; Druck in Datei schreibt sie als <c>.bin</c>. Nie an echte
/// Drucker; Brother QL hat keine Statusabfrage, der Simulator bekommt nur den Auftrag.
/// </summary>
public sealed class BrotherQlPrintTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    private static LanguageCase Case() => LanguageCases.Get("brotherQl", "diecut29x90");

    private static PrintJob Job() => Case().Job() with { Quantity = 2 };

    [Fact]
    public async Task Netz_Simulator_und_Systemwarteschlange_bekommen_dieselben_Bytes()
    {
        var expected = PrinterLanguages.WriteJob(Job(), Clock, PrinterLanguage.BrotherQl);

        // Netz: eigener Empfänger auf 127.0.0.1; die Statusabfrage bleibt an (Brother QL hat keine), es kommt nur der Auftrag
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        byte[] network;
        try
        {
            var received = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var buffer = new MemoryStream();
                await client.GetStream().CopyToAsync(buffer);
                return buffer.ToArray();
            });
            var printer = new PrinterDefinition("ql", "QL-820NWB", PrinterKind.Network, $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}")
            {
                Language = PrinterLanguage.BrotherQl,
                Dpi = 300,
            };
            var result = await new PrintService(Clock).PrintAsync(Job(), printer, CancellationToken.None);
            Assert.True(result.Success, result.Message);
            network = await received.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(2, result.LabelCount);
            Assert.False(listener.Pending());
        }
        finally
        {
            listener.Stop();
        }
        Assert.Equal(expected, network);

        // System: Test-Plattform statt einer echten Warteschlange
        var platform = new QueuePlatform();
        var system = new PrinterDefinition("s", "Brother QL-800", PrinterKind.System, "Brother QL-800") { Language = PrinterLanguage.BrotherQl, Dpi = 300 };
        var queued = await new PrintService(Clock, () => platform).PrintAsync(Job(), system, CancellationToken.None);
        Assert.True(queued.Success, queued.Message);
        Assert.Equal("Brother QL-800", platform.Queue);
        Assert.Equal(expected, platform.Data);
    }

    [Fact]
    public async Task Etikett_mit_Bindung_geht_auch_ueber_einen_ZPL_Drucker_als_QL_Raster()
    {
        // Ein Drucker mit Standardsprache übernimmt die Sprache des Etiketts (§4.2 Resolve)
        var platform = new QueuePlatform();
        var printer = new PrinterDefinition("s", "Etikett", PrinterKind.System, "Q");
        var result = await new PrintService(Clock, () => platform).PrintAsync(Job(), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal(PrinterLanguages.WriteJob(Job(), Clock, PrinterLanguage.BrotherQl), platform.Data);
    }

    [Fact]
    public async Task Druck_in_Datei_schreibt_die_Bytes_als_bin()
    {
        using var temp = new TempFolder();
        var path = temp.File("etikett.bin");
        var printer = new PrinterDefinition("f", "Datei", PrinterKind.File, path) { Language = PrinterLanguage.BrotherQl, Dpi = 300 };
        var result = await new PrintService(Clock).PrintAsync(Job(), printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal(PrinterLanguages.WriteJob(Job(), Clock, PrinterLanguage.BrotherQl), File.ReadAllBytes(path));
        Assert.Equal(".bin", PrinterLanguages.Extension(PrinterLanguage.BrotherQl));
    }

    [Fact]
    public async Task Fehler_im_Rand_sendet_nichts()
    {
        var doc = C4Documents.Ql(62, 29, MediaType.Continuous);
        doc.Items.Add(new RectangleItem { Id = "rand", X = 0, Y = 0, WidthMm = 3, HeightMm = 3, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        var platform = new QueuePlatform();
        var printer = new PrinterDefinition("s", "QL", PrinterKind.System, "Q") { Language = PrinterLanguage.BrotherQl, Dpi = 300 };
        var result = await new PrintService(Clock, () => platform).PrintAsync(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), printer, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Null(platform.Data);
    }

    [Fact]
    public async Task Testetikett_der_Seite_Drucker_geht_auf_einem_QL_Drucker()
    {
        // Spezifikation §9.3, §7 C4: 50 × 25 mm gibt es für Brother QL nicht – Vorgabe ist das 62-mm-Endlosband (50 mm lang)
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("f", "QL-820NWB", PrinterKind.File, temp.File("test.bin")) { Language = PrinterLanguage.BrotherQl, Dpi = 203 };
        var job = Plakette.UI.Printers.TestLabel.Job(printer, now);
        var setup = job.Document.Setup;
        Assert.Equal((62.0, 50.0, 300, MediaType.Continuous), (setup.WidthMm, setup.HeightMm, setup.Dpi, setup.Media));
        Assert.Empty(BrotherQlMedia.Problems(setup));
        Assert.Empty(PrintSupport.Unsupported(job.Document, PrinterLanguage.BrotherQl));
        // Rahmen und Inhalt liegen ganz im Druckbereich: der Erzeuger lehnt nichts ab, eine Seite
        var expected = PrinterLanguages.WriteJob(job, Clock, PrinterLanguage.BrotherQl);
        Assert.Single(QlJob.Parse(expected).Pages);
        var result = await new PrintService(Clock).PrintAsync(job, printer, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        Assert.Equal(expected, File.ReadAllBytes(printer.Address!));

        // Ein ZPL-Drucker bekommt das Testetikett wie bisher
        var zpl = Plakette.UI.Printers.TestLabel.Create(printer with { Language = PrinterLanguage.Zpl }, now).Setup;
        Assert.Equal((50.0, 25.0, 203, MediaType.Gap), (zpl.WidthMm, zpl.HeightMm, zpl.Dpi, zpl.Media));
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
