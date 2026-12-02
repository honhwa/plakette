// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing;

/// <summary>
/// Druckdienst (Spezifikation §8): Netzwerk nur gegen einen eigenen <see cref="TcpListener"/> auf 127.0.0.1, Datei in
/// einen eigenen Temp-Ordner, System nur über eine Test-Plattform – nie an echte Drucker.
/// </summary>
public sealed class PrintServiceTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero));

    private static LabelDocument Doc(string content = "Hallo {Nr}")
    {
        var doc = new LabelDocument { Setup = { WidthMm = 50, HeightMm = 25 } };
        doc.Items.Add(new TextItem { Content = content, X = 2, Y = 2 });
        doc.Variables.Add(new CounterVariable { Name = "Nr" });
        return doc;
    }

    private static PrintJob Job(LabelDocument doc, int quantity = 3, int copies = 2) =>
        new(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>());

    private static byte[] Expected(PrintJob job) => new UTF8Encoding(false).GetBytes(ZplWriter.WriteJob(job, Clock));

    // ---------- Netzwerk ----------

    [Fact]
    public async Task Netzwerk_sendet_das_ZPL_an_den_eigenen_Listener()
    {
        var job = Job(Doc("Grüße {Nr}"));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var received = ReceiveAllAsync(listener);
            var printer = new PrinterDefinition("p1", "Lager", PrinterKind.Network, $"127.0.0.1:{Port(listener)}");
            // Der eigene Listener beantwortet keine Statusabfrage (~HS): ohne sie, damit er genau den Auftrag bekommt
            var result = await new PrintService(Clock) { CheckStatus = false }.PrintAsync(job, printer, CancellationToken.None);
            var bytes = await received.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(result.Success, result.Message);
            Assert.Equal(Expected(job), bytes);
            Assert.Equal(bytes.Length, result.ByteCount);
            Assert.Equal(6, result.LabelCount);
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_Sent, 6, "Lager"), result.Message);
            Assert.NotEqual(0xEF, bytes[0]);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Datenfehler_sendet_nichts()
    {
        var doc = Doc("{Pflicht}");
        doc.Variables.Add(new PromptVariable { Name = "Pflicht", Required = true });
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var accept = listener.AcceptTcpClientAsync();
            var printer = new PrinterDefinition("p1", "Lager", PrinterKind.Network, $"127.0.0.1:{Port(listener)}");
            var result = await new PrintService(Clock).PrintAsync(Job(doc), printer, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(0, result.ByteCount);
            Assert.Equal(0, result.LabelCount);
            Assert.Contains(string.Format(CultureInfo.CurrentCulture, Strings.Data_Prompt_Required, "Pflicht"), result.Message, StringComparison.Ordinal);
            await Task.Delay(300);
            Assert.False(accept.IsCompleted, "Bei Datenfehlern darf keine Verbindung entstehen");
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Ungueltiger_Barcode_sendet_nichts()
    {
        var doc = new LabelDocument();
        doc.Items.Add(new BarcodeItem { Symbology = Symbology.Ean8, Content = "123", Name = "EAN" });
        using var folder = new TempFolder();
        var path = folder.File("aus.zpl");
        var result = await new PrintService(Clock).PrintAsync(Job(doc), new PrinterDefinition("f", "Datei", PrinterKind.File, path), CancellationToken.None);
        Assert.False(result.Success);
        Assert.StartsWith(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_NotPrinted, ""), result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Ungueltige_Netzwerkadresse_ergibt_Meldung()
    {
        var printer = new PrinterDefinition("p1", "Kaputt", PrinterKind.Network, "192.168.1.300");
        var result = await new PrintService(Clock).PrintAsync(Job(Doc()), printer, CancellationToken.None);
        Assert.False(result.Success);
        Assert.StartsWith(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_Failed, "Kaputt", ""), result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Abgelehnte_Verbindung_ergibt_Meldung()
    {
        // Freien Port belegen und wieder freigeben: Dort hört niemand zu
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = Port(listener);
        listener.Stop();
        var result = await new PrintService(Clock).PrintAsync(Job(Doc()), new PrinterDefinition("p", "Weg", PrinterKind.Network, $"127.0.0.1:{port}"), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Equal(0, result.ByteCount);
    }

    // ---------- Datei ----------

    [Fact]
    public async Task Datei_enthaelt_das_ZPL_ohne_BOM()
    {
        using var folder = new TempFolder();
        var path = folder.File("etikett.zpl");
        var job = Job(Doc("Ä {Nr}"), quantity: 2, copies: 1);
        var result = await new PrintService(Clock).PrintAsync(job, new PrinterDefinition("f", "Datei", PrinterKind.File, path), CancellationToken.None);

        Assert.True(result.Success, result.Message);
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(Expected(job), bytes);
        Assert.Equal(bytes.Length, result.ByteCount);
        Assert.Equal(2, result.LabelCount);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_Saved, 2, path), result.Message);
    }

    [Fact]
    public async Task Fehlender_Ordner_ergibt_Meldung()
    {
        using var folder = new TempFolder();
        var path = folder.File("fehlt", "etikett.zpl");
        var result = await new PrintService(Clock).PrintAsync(Job(Doc()), new PrinterDefinition("f", "Datei", PrinterKind.File, path), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_File_FolderMissing, Path.GetDirectoryName(path)), result.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    // ---------- System ----------

    [Fact]
    public async Task System_sendet_ueber_die_Plattform()
    {
        var platform = new FakePlatform();
        var job = Job(Doc());
        var result = await new PrintService(Clock, () => platform).PrintAsync(job, new PrinterDefinition("s", "Büro", PrinterKind.System, "ZPL-Queue"), CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal("ZPL-Queue", platform.Provider.Queue);
        Assert.Equal(PrintStrings.Print_Service_JobName, platform.Provider.JobName);
        Assert.Equal(Expected(job), platform.Provider.Data);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_Sent, 6, "Büro"), result.Message);
    }

    [Fact]
    public async Task System_ohne_Warteschlange_sendet_nichts()
    {
        var platform = new FakePlatform();
        var result = await new PrintService(Clock, () => platform).PrintAsync(Job(Doc()), new PrinterDefinition("s", "Büro", PrinterKind.System, "  "), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains(PrintStrings.Print_Service_NoQueue, result.Message, StringComparison.Ordinal);
        Assert.Null(platform.Provider.Data);
    }

    [Fact]
    public async Task Fehler_der_Plattform_steht_im_Ergebnis()
    {
        var platform = new FakePlatform { Provider = { Failure = new NotSupportedException("keine Warteschlangen") } };
        var result = await new PrintService(Clock, () => platform).PrintAsync(Job(Doc()), new PrinterDefinition("s", "Büro", PrinterKind.System, "Q"), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_Failed, "Büro", "keine Warteschlangen"), result.Message);
    }

    [Fact]
    public async Task Unbekannte_Druckerart_ergibt_Meldung()
    {
        var result = await new PrintService(Clock).PrintAsync(Job(Doc()), new PrinterDefinition("x", "X", (PrinterKind)42, "x"), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains(PrintStrings.Print_Service_KindUnknown, result.Message, StringComparison.Ordinal);
    }

    // ---------- Abbruch ----------

    [Fact]
    public async Task Abbruch_vor_dem_Start_wirft()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var folder = new TempFolder();
        var path = folder.File("nie.zpl");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new PrintService(Clock).PrintAsync(Job(Doc()), new PrinterDefinition("f", "Datei", PrinterKind.File, path), cts.Token));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Abbruch_waehrend_des_Sendens_wirft()
    {
        var platform = new FakePlatform { Provider = { WaitForCancel = true } };
        using var cts = new CancellationTokenSource();
        var task = new PrintService(Clock, () => platform).PrintAsync(Job(Doc()), new PrinterDefinition("s", "Büro", PrinterKind.System, "Q"), cts.Token);
        await platform.Provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task Fremder_Abbruch_ohne_eigenes_Token_ist_ein_Fehler()
    {
        var platform = new FakePlatform { Provider = { Failure = new TaskCanceledException("Zeit abgelaufen") } };
        var result = await new PrintService(Clock, () => platform).PrintAsync(Job(Doc()), new PrinterDefinition("s", "Büro", PrinterKind.System, "Q"), CancellationToken.None);
        Assert.False(result.Success);
        // Der englische Text von .NET („Zeit abgelaufen“ hier) gehört nicht ins Ergebnis, nur ein übersetzter
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_Failed, "Büro",
            string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_Unexpected, nameof(TaskCanceledException))), result.Message);
    }

    [Fact]
    public async Task Unerwarteter_Fehler_der_Plattform_wird_uebersetzt()
    {
        var platform = new FakePlatform { Provider = { Failure = new InvalidOperationException("internal text") } };
        var result = await new PrintService(Clock, () => platform).PrintAsync(Job(Doc()), new PrinterDefinition("s", "Büro", PrinterKind.System, "Q"), CancellationToken.None);
        Assert.False(result.Success);
        Assert.DoesNotContain("internal text", result.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Abbruch_waehrend_des_Erzeugens_wirft_und_sendet_nichts()
    {
        // Zähler im Barcode, ein Block je Etikett. Das Erzeugen hält vor dem dritten Block an, bis der Test abgebrochen
        // hat – ohne Zeitabhängigkeit. Liefe das Erzeugen im Aufrufer, käme PrintAsync erst nach dem Warten zurück.
        var doc = Doc();
        doc.Items.Add(new BarcodeItem { Content = "S{Nr}", X = 2, Y = 10 });
        var platform = new FakePlatform();
        using var cts = new CancellationTokenSource();
        using var reached = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var blocks = new List<int>();
        var service = new PrintService(Clock, () => platform)
        {
            BeforeBlock = i =>
            {
                lock (blocks) blocks.Add(i);
                if (i != 2) return;
                reached.Set();
                release.Wait(TimeSpan.FromSeconds(30));
            },
        };
        var task = service.PrintAsync(Job(doc, 10, 1), new PrinterDefinition("s", "Büro", PrinterKind.System, "Q"), cts.Token);
        Assert.False(task.IsCompleted, "PrintAsync blockierte den Aufrufer");
        Assert.True(reached.Wait(TimeSpan.FromSeconds(30)));
        cts.Cancel();
        release.Set();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(30)));
        lock (blocks) Assert.Equal([0, 1, 2], blocks);
        Assert.False(platform.Provider.Started.Task.IsCompleted, "Nach dem Abbruch darf nichts gesendet werden");
    }

    // ---------- Größe ----------

    [Fact]
    public async Task Zu_grosser_Auftrag_ergibt_Meldung_ohne_Senden()
    {
        using var folder = new TempFolder();
        var path = folder.File("gross.zpl");
        var service = new PrintService(Clock) { MaxJobBytes = 2000 };
        var result = await service.PrintAsync(Job(Doc(), quantity: 100, copies: 1), new PrinterDefinition("f", "Datei", PrinterKind.File, path), CancellationToken.None);
        Assert.False(result.Success);
        Assert.Equal(0, result.ByteCount);
        Assert.StartsWith(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Service_NotPrinted, ""), result.Message, StringComparison.Ordinal);
        var tooLarge = PrintStrings.Print_Zpl_JobTooLarge;
        Assert.Contains(tooLarge[..tooLarge.IndexOf("{0}", StringComparison.Ordinal)], result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    // ---------- Hilfen ----------

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private static Task<byte[]> ReceiveAllAsync(TcpListener listener) => Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var buffer = new MemoryStream();
        await client.GetStream().CopyToAsync(buffer);
        return buffer.ToArray();
    });

    private sealed class FakePlatform : IPlatform
    {
        public string Name => "Test";

        public FakePrinters Provider { get; } = new();

        IPrinterProvider IPlatform.Printers => Provider;
    }

    private sealed class FakePrinters : IPrinterProvider
    {
        public Exception? Failure { get; set; }

        public bool WaitForCancel { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Queue { get; private set; }

        public string? JobName { get; private set; }

        public byte[]? Data { get; private set; }

        public bool IsSupported => true;

        public string? UnsupportedReason => null;

        public string? DefaultPrinterName => null;

        public IReadOnlyList<SystemPrinter> List() => [];

        public async Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
        {
            Started.TrySetResult();
            if (Failure is not null) throw Failure;
            if (WaitForCancel) await Task.Delay(Timeout.Infinite, ct);
            Queue = queueName;
            JobName = jobName;
            Data = data;
        }
    }
}
