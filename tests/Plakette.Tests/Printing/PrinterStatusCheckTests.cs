// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing;

/// <summary>
/// UX-007: Netzwerkdrucker werden vor und nach dem Senden nach ihrem Zustand gefragt; ein Fehler (Papier aus, Kopf offen,
/// Pause) verhindert das Senden, ein unbestätigter Druck steht im Protokoll als „gesendet“, nicht als „gedruckt“. UX-034:
/// eine abgelehnte Verbindung heißt so.
/// </summary>
public sealed class PrinterStatusCheckTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));

    private static PrintJob Job()
    {
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        doc.Items.Add(new TextItem { Name = "Zeile", Content = "HALLO", X = 2, Y = 2 });
        return new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
    }

    private static PrinterStatus Error => new() { PaperOut = true, HeadOpen = true };

    [Fact]
    public async Task Drucker_mit_Fehler_bekommt_nichts_und_der_Druck_scheitert()
    {
        int queries = 0;
        var service = new PrintService(Clock)
        {
            CheckStatus = true,
            StatusQuery = (_, _, _, _) => { queries++; return Task.FromResult(Error); },
        };
        // Kein Empfänger auf dem Port: würde gesendet, käme ein Verbindungsfehler statt der Druckermeldung
        var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, "127.0.0.1:1");
        var result = await service.PrintAsync(Job(), printer, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(1, queries);
        Assert.Contains(Error.Summary, result.Message, StringComparison.Ordinal);
        Assert.Equal(0, result.ByteCount);
    }

    [Fact]
    public async Task Ohne_Statusantwort_wird_gesendet_aber_nicht_bestaetigt()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var accept = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var buffer = new MemoryStream();
                await client.GetStream().CopyToAsync(buffer);
                return buffer.ToArray();
            });
            var service = new PrintService(Clock) { CheckStatus = true, StatusQuery = (_, _, _, _) => Task.FromResult(PrinterStatus.NoAnswer) };
            var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
            var result = await service.PrintAsync(Job(), printer, CancellationToken.None);
            var bytes = await accept.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(result.Success, result.Message);
            Assert.NotEmpty(bytes);
            Assert.Equal(PrinterState.Unknown, result.PrinterState);
            Assert.Contains(Core.Resources.PrintStrings.Print_Service_StatusUnknown, result.Message, StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Fehler_nach_dem_Senden_wird_gemeldet()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var accept = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                await client.GetStream().CopyToAsync(Stream.Null);
            });
            int calls = 0;
            var service = new PrintService(Clock)
            {
                CheckStatus = true,
                StatusQuery = (_, _, _, _) => Task.FromResult(++calls == 1 ? new PrinterStatus() : Error),
            };
            var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
            var result = await service.PrintAsync(Job(), printer, CancellationToken.None);
            await accept.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(result.Success);
            Assert.Equal(2, calls);
            Assert.Equal(PrinterState.Error, result.PrinterState);
            Assert.Contains(Error.Summary, result.Message, StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Abgelehnte_Verbindung_heisst_so()
    {
        // Ein freier Port, auf dem niemand lauscht
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var status = await PrinterStatusQuery.QueryAsync($"127.0.0.1:{port}", TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(PrinterState.Unknown, status.State);
        Assert.True(status.Refused);
        Assert.Contains(Core.Resources.JobStrings.Job_Status_Refused, status.Problems);
    }

    [Fact]
    public void Unbestaetigter_Druck_steht_als_gesendet_im_Protokoll()
    {
        using var temp = new TempFolder();
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = temp.Path }, Clock, "anna", "PC1");
        var job = Job();
        var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, "127.0.0.1:9100");
        monitor.Record(job, printer, new PrintResult(true, "ok", 1, 10) { PrinterState = PrinterState.Unknown }, [1, 2, 3]);
        monitor.Record(job, printer, new PrintResult(true, "ok", 1, 10) { PrinterState = PrinterState.Ready }, [1, 2, 3]);
        var kinds = monitor.Log.Read().Select(e => e.Kind).ToList();
        Assert.Equal([ProductionEventKind.Sent, ProductionEventKind.Printed], kinds);
    }

    // ================= Zusammenführung fix-sec/fix-ux: ein Druckweg für alle Sendewege =================

    /// <summary>Empfängt eine Verbindung bis zum Ende (Rohdaten der Sendewege).</summary>
    private static (TcpListener Listener, Task<byte[]> Received, string Address) Receiver()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var received = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var buffer = new MemoryStream();
            await client.GetStream().CopyToAsync(buffer);
            return buffer.ToArray();
        });
        return (listener, received, $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
    }

    [Fact]
    public async Task Rohdaten_an_einen_Drucker_mit_Fehler_werden_auf_keinem_Sendeweg_gesendet()
    {
        int queries = 0;
        var route = new PrintRoute { CheckStatus = true, StatusQuery = (_, _, _, _) => { queries++; return Task.FromResult(Error); } };
        // Kein Empfänger auf dem Port: würde gesendet, käme ein Verbindungsfehler statt der Druckermeldung
        var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, "127.0.0.1:1");

        var raw = await PrintGate.SendAsync(printer, [1, 2, 3], 1, route, CancellationToken.None);
        Assert.False(raw.Success);
        Assert.Contains(Error.Summary, raw.Message, StringComparison.Ordinal);
        var deliver = await Assert.ThrowsAsync<IOException>(() => PrintGate.DeliverAsync(printer, [1, 2, 3], route, CancellationToken.None));
        Assert.Contains(Error.Summary, deliver.Message, StringComparison.Ordinal);
        Assert.Equal(2, queries);
    }

    [Fact]
    public async Task Einstellung_schaltet_die_Statusabfrage_auf_dem_gemeinsamen_Druckweg()
    {
        int queries = 0;
        Task<PrinterStatus> Query(string address, Plakette.Core.Devices.Status.IPrinterStatusProtocol protocol, TimeSpan timeout, CancellationToken ct)
        {
            queries++;
            return Task.FromResult(new PrinterStatus());
        }
        foreach (var (settings, language, expected) in new (Core.Settings.PlaketteSettings, PrinterLanguage, int)[]
        {
            (new() { CheckPrinterStatus = false }, PrinterLanguage.Zpl, 0),
            // vor und nach dem Senden
            (new(), PrinterLanguage.Zpl, 2),
            // ~HS ist ZPL: andere Druckersprachen werden nicht gefragt
            (new(), PrinterLanguage.Epl2, 0),
        })
        {
            queries = 0;
            var (listener, received, address) = Receiver();
            try
            {
                var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, address) { Language = language };
                var result = await PrintGate.SendAsync(printer, [1, 2, 3], 1, new PrintRoute { Settings = settings, StatusQuery = Query }, CancellationToken.None);
                Assert.True(result.Success, result.Message);
                Assert.Equal([1, 2, 3], await received.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Equal(expected, queries);
                Assert.Equal(expected == 0 ? null : PrinterState.Ready, result.PrinterState);
            }
            finally
            {
                listener.Stop();
            }
        }
    }

    [Fact]
    public async Task Druckergruppe_nimmt_bei_einem_Drucker_mit_Fehler_das_naechste_Mitglied()
    {
        var (listener, received, address) = Receiver();
        try
        {
            var broken = new PrinterDefinition("a", "Defekt", PrinterKind.Network, "127.0.0.1:1");
            var good = new PrinterDefinition("b", "Bereit", PrinterKind.Network, address);
            var group = new PrinterDefinition("g", "Gruppe", PrinterKind.Group, "") { Members = ["a", "b"] };
            var route = new PrintRoute
            {
                CheckStatus = true,
                Directory = () => [broken, good, group],
                StatusQuery = (target, _, _, _) => Task.FromResult(target == broken.Address ? Error : new PrinterStatus()),
            };
            var result = await PrintGate.SendAsync(group, [7, 8], 1, route, CancellationToken.None);
            Assert.True(result.Success, result.Message);
            Assert.Equal([7, 8], await received.WaitAsync(TimeSpan.FromSeconds(30)));
        }
        finally
        {
            listener.Stop();
        }
    }

    internal static (TcpListener Listener, Task<byte[]> Received, string Address) StartReceiver() => Receiver();
}

/// <summary>
/// Zusammenführung fix-sec/fix-ux: auch Rohdaten (Formularaktion „Daten an Drucker senden“, Hotfolder ohne Vorlage) ohne
/// Statusantwort stehen als „Gesendet (nicht bestätigt)“ im Druckprotokoll (setzt den globalen Produktionsmonitor).
/// </summary>
[Collection(Production.ProductionCollection.Name)]
public sealed class PrinterStatusProductionTests : IDisposable
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    [Fact]
    public async Task Rohdaten_ohne_Statusantwort_stehen_als_gesendet_im_Protokoll()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.Path }, Clock, "anna", "PC1");
        ProductionMonitor.Use(monitor);
        var (listener, received, address) = PrinterStatusCheckTests.StartReceiver();
        try
        {
            var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, address);
            var route = new PrintRoute { CheckStatus = true, StatusQuery = (_, _, _, _) => Task.FromResult(PrinterStatus.NoAnswer) };
            var result = await PrintGate.SendWithProductionAsync(printer, [[1, 2, 3]], [], route, ProductionSource.App, CancellationToken.None);
            Assert.True(result.Success, result.Message);
            Assert.Equal(PrinterState.Unknown, result.PrinterState);
            Assert.Contains(Core.Resources.PrintStrings.Print_Service_StatusUnknown, result.Message, StringComparison.Ordinal);
            await received.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal([ProductionEventKind.Sent], monitor.Log.Read().Select(e => e.Kind).ToList());
        }
        finally
        {
            listener.Stop();
        }
    }
}
