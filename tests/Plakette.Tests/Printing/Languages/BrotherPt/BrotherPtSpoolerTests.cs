// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.TestSupport;
#if PLAKETTE_WINDOWS
using Plakette.Core.Printing.Languages.Raster;
using Plakette.Core.Resources;
using Plakette.Platform.Windows;
using SkiaSharp;
#endif

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C16a („P-touch über die Windows-Warteschlange zuverlässig“): kein <c>ESC i ! 01h</c> mehr (Nr. 1),
/// ein Auftrag mit genau dem Rahmen der Druckdaten des Handbuchs (Nr. 3) und die klare Meldung, wenn der Windows-Druckdienst
/// nicht läuft, statt des rohen RPC-Fehlers 1722 (Nr. 2). Alles über die Test-Plattform bzw. eine eingeschleuste
/// Zustandsabfrage des Druckdienstes – nie an einen echten Drucker, der Druckdienst wird nie angefasst.
/// </summary>
public sealed class BrotherPtSpoolerTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    private static PrinterDefinition Queue(string name = "Brother PT-P710BT") =>
        new("pt", name, PrinterKind.System, name) { Language = PrinterLanguage.BrotherPt, ProfileId = "brother-pt-p710bt" };

    [Theory]
    [MemberData(nameof(C14Documents.Names), MemberType = typeof(C14Documents))]
    public void Jede_Seite_laesst_die_Statusmeldungen_an(string name)
    {
        // §4 „ESC i !“: 0 = Notify (Standard), 1 = Do not notify – C16a sendet nie mehr 01h, sondern ausdrücklich 00h
        var result = BrotherPtReferenceReader.Read(BrotherPtWriterTests.Bytes(C14Documents.Get(name)));
        Assert.Empty(result.Problems);
        Assert.NotEmpty(result.Pages);
        Assert.All(result.Pages, page => Assert.Equal(0, page.Notification));
        Assert.Equal(0, BrotherPtWriter.StatusNotification);
    }

    [Fact]
    public void Auftrag_hat_den_Rahmen_der_Druckdaten_ohne_Statusabfrage()
    {
        // §2.1 und §2.2.3: genau einmal 100 × 00h und ESC @ am Anfang, je Seite ESC i a 01h und ESC i ! als erste
        // Befehle, 0Ch zwischen den Seiten, 1Ah nur am Ende. Keine Statusabfrage ESC i S (deren Antwort liest über die
        // Warteschlange niemand) und keine Auftragskennung des Treibers – der Leser meldete jeden anderen Befehl.
        var bytes = BrotherPtWriterTests.Bytes(C14Documents.Get("several"));
        Assert.Equal(new byte[BrotherPtWriter.InvalidateBytes], bytes[..BrotherPtWriter.InvalidateBytes]);
        Assert.Equal([0x1B, 0x40, 0x1B, 0x69, 0x61, 0x01, 0x1B, 0x69, 0x21, 0x00],
            bytes[BrotherPtWriter.InvalidateBytes..(BrotherPtWriter.InvalidateBytes + 10)]);
        Assert.Equal(0x1A, bytes[^1]);
        var result = BrotherPtReferenceReader.Read(bytes);
        Assert.Empty(result.Problems);
        Assert.Equal(BrotherPtWriter.InvalidateBytes, result.InvalidateBytes);
        Assert.Equal([(byte?)0x0C, (byte?)0x0C, (byte?)0x1A], result.Pages.Select(p => p.End));
    }

    [Fact]
    public async Task Gescheitertes_Senden_wird_nicht_wiederholt_und_die_Meldung_kommt_unveraendert_an()
    {
        // Ein Plattformfehler (hier: wie der Druckdienst ohne Dienst) geht übersetzt ins Ergebnis; Plakette sendet nicht
        // noch einmal – ein zweiter Auftrag würde nach dem Neustart des Dienstes zusätzlich gedruckt
        var platform = new FailingPlatform("Druckdienst läuft nicht (Test)");
        var result = await new PrintService(Clock, () => platform).PrintAsync(C14Documents.Get("tape12").Job(), Queue(), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("Druckdienst läuft nicht (Test)", result.Message, StringComparison.Ordinal);
        Assert.Equal(1, platform.Calls);
        Assert.Equal(0, result.LabelCount);
    }

#if PLAKETTE_WINDOWS
    [Fact]
    public async Task Ohne_laufenden_Druckdienst_wird_nichts_gesendet_und_die_Meldung_sagt_was_zu_tun_ist()
    {
        // Die Abfrage meldet „läuft nicht“: SendRawAsync wirft vor jedem Spooler-Aufruf (die Warteschlange gibt es nicht –
        // schon OpenPrinter hätte eine andere Meldung ergeben)
        var printers = new WindowsPrinters(() => SpoolerState.NotRunning);
        var queue = "Plakette-gibt-es-nicht-" + Guid.NewGuid().ToString("N");
        var ex = await Assert.ThrowsAsync<IOException>(() => printers.SendRawAsync(queue, [0x1B, 0x40], "Test", CancellationToken.None));
        Assert.Equal(SpoolerService.NotRunningMessage(), ex.Message);
        Assert.Contains(SpoolerService.SpoolFolder(), ex.Message, StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine("spool", "PRINTERS"), SpoolerService.SpoolFolder(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("1722", ex.Message, StringComparison.Ordinal);

        // Rasterdruck über den Treiber genauso
        var raster = new RasterDocument { JobName = "Test", PageWidthMm = 50, PageHeightMm = 12, Dpi = 180, PageCount = 1, Pages = Array.Empty<SKBitmap>() };
        ex = await Assert.ThrowsAsync<IOException>(() => printers.PrintRasterAsync(queue, raster, CancellationToken.None));
        Assert.Equal(SpoolerService.NotRunningMessage(), ex.Message);
    }

    [Fact]
    public async Task Druckdienst_aus_ueber_den_Druckdienst_von_Plakette_meldet_klar_und_sendet_nichts()
    {
        // Test-Plattform mit der Windows-Anbindung, deren Abfrage „läuft nicht“ meldet: der P-touch-Auftrag scheitert mit
        // der Meldung in der Sprache der Oberfläche statt „Der RPC-Server ist nicht verfügbar (1722)“
        var platform = new WindowsTestPlatform(new WindowsPrinters(() => SpoolerState.NotRunning));
        var result = await new PrintService(Clock, () => platform).PrintAsync(C14Documents.Get("tape12").Job(),
            Queue("Plakette-gibt-es-nicht-" + Guid.NewGuid().ToString("N")), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains(SpoolerService.NotRunningMessage(), result.Message, StringComparison.Ordinal);
        Assert.Equal(0, result.LabelCount);
    }

    [Theory]
    [InlineData(1722, true)]
    [InlineData(1726, true)]
    [InlineData(1727, true)]
    [InlineData(1753, true)]
    [InlineData(5, false)]
    [InlineData(1801, false)]
    [InlineData(0, false)]
    public void RPC_Fehler_des_Druckdienstes_werden_zur_klaren_Meldung(int error, bool serviceDown)
    {
        // Stürzt der Dienst während des Sendens ab, scheitern OpenPrinter, StartDocPrinter, WritePrinter oder EndDocPrinter
        // mit einem RPC-Fehler: dieselbe Meldung wie vorher geprüft, nicht der rohe Systemtext
        Assert.Equal(serviceDown, SpoolerService.IsServiceDown(error));
        var ex = WindowsPrinters.Win32Error(PrinterStrings.Spooler_WriteFailed, "Q", error);
        if (serviceDown) Assert.Equal(SpoolerService.NotRunningMessage(), ex.Message);
        else
        {
            // Andere Fehler wie bisher: übersetzte Meldung mit Warteschlange und Fehlercode
            Assert.NotEqual(SpoolerService.NotRunningMessage(), ex.Message);
            Assert.Contains(error.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Meldung_in_allen_Sprachen_mit_dem_Ordner_der_offenen_Auftraege()
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in new[] { "en", "de", "es", "fr", "zh-Hans" })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                var message = SpoolerService.NotRunningMessage();
                Assert.Contains(SpoolerService.SpoolFolder(), message, StringComparison.Ordinal);
                Assert.DoesNotContain("{", message, StringComparison.Ordinal);
            }
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("de");
            Assert.StartsWith("Der Windows-Druckdienst (Druckwarteschlange) läuft nicht – er ist vermutlich abgestürzt.", SpoolerService.NotRunningMessage(), StringComparison.Ordinal);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Zustand_des_Druckdienstes_wird_nur_gelesen_und_wirft_nie()
    {
        // Nur SERVICE_QUERY_STATUS: auf jedem Rechner ein definierter Wert, ohne den Dienst zu starten oder zu beenden
        Assert.True(Enum.IsDefined(SpoolerService.Query()));
    }

    /// <summary>Eine Test-Plattform mit der Windows-Anbindung (eingeschleuste Abfrage des Druckdienstes).</summary>
    private sealed class WindowsTestPlatform(WindowsPrinters printers) : IPlatform
    {
        public string Name => "Test";

        public IPrinterProvider Printers => printers;
    }
#endif

    /// <summary>Eine Test-Plattform, deren Warteschlange jedes Senden mit einer Meldung ablehnt und die Versuche zählt.</summary>
    private sealed class FailingPlatform(string message) : IPlatform, IPrinterProvider
    {
        public int Calls { get; private set; }

        public string Name => "Test";

        public IPrinterProvider Printers => this;

        public bool IsSupported => true;

        public string? UnsupportedReason => null;

        public string? DefaultPrinterName => null;

        public IReadOnlyList<SystemPrinter> List() => [];

        public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
        {
            Calls++;
            return Task.FromException(new IOException(message));
        }
    }
}
