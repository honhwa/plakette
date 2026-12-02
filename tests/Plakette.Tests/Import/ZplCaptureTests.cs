// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using Plakette.Core.Import.Zpl;

namespace Plakette.Tests.Import;

/// <summary>B12, IC-567/IC-626: Mitschnitt als Netzwerkdrucker und Brücke zum echten Drucker – gegen einen Simulator.</summary>
public sealed class ZplCaptureTests
{
    private static async Task SendAsync(int port, byte[] data)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await client.GetStream().WriteAsync(data);
        client.Client.Shutdown(SocketShutdown.Send);
    }

    [Fact]
    public async Task Auftrag_wird_bis_zum_Ende_der_Verbindung_gelesen()
    {
        using var capture = new ZplCapture(IPAddress.Loopback, 0);
        capture.Start();
        var receive = capture.ReceiveAsync(new CaptureOptions(), CancellationToken.None);
        await SendAsync(capture.Port, "^XA^FO1,1^A0N,30,30^FDMitschnitt^FS^XZ"u8.ToArray());
        var job = await receive.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("^XA^FO1,1^A0N,30,30^FDMitschnitt^FS^XZ", System.Text.Encoding.ASCII.GetString(job.Data));
        Assert.False(job.Truncated);
        Assert.False(job.Forwarded);
        Assert.StartsWith("127.0.0.1", job.Remote, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Offene_Verbindung_endet_nach_der_Ruhezeit()
    {
        using var capture = new ZplCapture(IPAddress.Loopback, 0);
        capture.Start();
        // Erst verbinden und senden, dann annehmen: Die Daten liegen schon bereit, wenn die Ruhezeit läuft. Sonst ist es ein
        // Wettlauf – unter Last (CI) kamen die Bytes erst nach den 300 ms, und der Mitschnitt endete leer. Der Absender
        // hält die Verbindung offen, bis der Mitschnitt fertig ist: Beendet hat sie also die Ruhezeit, nicht der Absender.
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, capture.Port);
        await client.GetStream().WriteAsync("^XA^XZ"u8.ToArray());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var job = await capture.ReceiveAsync(new CaptureOptions { IdleTimeout = TimeSpan.FromMilliseconds(300) }, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("^XA^XZ", System.Text.Encoding.ASCII.GetString(job.Data));
        Assert.False(job.Truncated);
        // Mindestens die Ruhezeit nach den Daten (die Verbindung blieb offen)
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(250), $"Mitschnitt endete vor der Ruhezeit: {watch.Elapsed}");
        Assert.True(client.Connected);
    }

    [Fact]
    public async Task Zu_grosser_Auftrag_wird_verworfen()
    {
        using var capture = new ZplCapture(IPAddress.Loopback, 0);
        capture.Start();
        var receive = capture.ReceiveAsync(new CaptureOptions { MaxBytes = 1000 }, CancellationToken.None);
        var send = SendAsync(capture.Port, new byte[5000]);
        var job = await receive.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(job.Truncated);
        Assert.True(job.Data.Length <= 1000);
        try { await send; } catch (IOException) { } catch (SocketException) { }
    }

    [Fact]
    public async Task Bruecke_leitet_den_Auftrag_unveraendert_weiter()
    {
        // Simulator des echten Druckers
        var printer = new TcpListener(IPAddress.Loopback, 0);
        printer.Start();
        try
        {
            int printerPort = ((IPEndPoint)printer.LocalEndpoint).Port;
            var printed = Task.Run(async () =>
            {
                using var client = await printer.AcceptTcpClientAsync();
                using var buffer = new MemoryStream();
                await client.GetStream().CopyToAsync(buffer);
                return buffer.ToArray();
            });
            using var capture = new ZplCapture(IPAddress.Loopback, 0);
            capture.Start();
            var receive = capture.ReceiveAsync(new CaptureOptions { Forward = "127.0.0.1:" + printerPort }, CancellationToken.None);
            var data = "^XA^FO1,1^A0N,30,30^FDBruecke^FS^XZ"u8.ToArray();
            await SendAsync(capture.Port, data);
            var job = await receive.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(job.Forwarded);
            Assert.Equal(data, await printed.WaitAsync(TimeSpan.FromSeconds(20)));
        }
        finally
        {
            printer.Stop();
        }
    }

    [Fact]
    public async Task Abbruch_beendet_das_Warten()
    {
        using var capture = new ZplCapture(IPAddress.Loopback, 0);
        capture.Start();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => capture.ReceiveAsync(new CaptureOptions(), cts.Token));
    }

    [Fact]
    public void Dateiname_eines_Mitschnitts()
    {
        Assert.Equal("capture-20261128-130405.zpl", ZplCapture.FileName(new DateTimeOffset(2026, 11, 28, 13, 4, 5, TimeSpan.Zero)));
        Assert.EndsWith(Path.Combine("Plakette", "Capture"), ZplCapture.DefaultFolder, StringComparison.Ordinal);
    }
}
