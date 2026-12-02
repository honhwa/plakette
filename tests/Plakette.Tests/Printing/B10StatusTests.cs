// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Core.Printing.Jobs;

namespace Plakette.Tests.Printing;

/// <summary>B10: Druckerstatus (~HS, ~HQES) gegen einen simulierten Drucker, Druckwerte-Dateien.</summary>
public sealed class B10StatusTests
{
    private const string Stx = "\u0002", Etx = "\u0003";

    private static string HostStatus(string paperOut = "0", string pause = "0", string headUp = "0", string remaining = "00000000") =>
        Stx + $"030,{paperOut},{pause},1245,000,0,0,0,000,0,0,0" + Etx + "\r\n"
        + Stx + $"001,0,{headUp},0,0,2,4,0,{remaining},1,000" + Etx + "\r\n"
        + Stx + "1234,0" + Etx + "\r\n";

    [Fact]
    public void Host_Status_wird_gelesen()
    {
        var ready = PrinterStatus.ParseHostStatus(HostStatus());
        Assert.Equal(PrinterState.Ready, ready.State);
        Assert.Equal('T', ready.PrintMode);
        Assert.Equal(1245, ready.LabelLengthDots);
        Assert.Equal("bereit", ready.Summary);

        var problem = PrinterStatus.ParseHostStatus(HostStatus(paperOut: "1", headUp: "1"));
        Assert.Equal(PrinterState.Error, problem.State);
        Assert.Equal(["Material aus", "Druckkopf offen"], problem.Problems);

        Assert.Contains("12", PrinterStatus.ParseHostStatus(HostStatus(remaining: "00000012")).Summary, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => PrinterStatus.ParseHostStatus("Unsinn"));
    }

    [Fact]
    public void Erweiterter_Status_ergaenzt_Fehler_und_Warnungen()
    {
        var status = PrinterStatus.ParseHostStatus(HostStatus()).WithExtended(
            Stx + "\r\n\r\n  PRINTER STATUS\r\n   ERRORS:         1 00000000 00000008\r\n   WARNINGS:       1 00000000 00000002\r\n" + Etx);
        Assert.True(status.CutterFault);
        Assert.Equal(PrinterState.Error, status.State);
        Assert.Contains("Druckkopf reinigen", status.Problems);
        var warning = PrinterStatus.ParseHostStatus(HostStatus()).WithExtended("WARNINGS: 1 00000000 00000008\r\nERRORS: 0 00000000 00000000");
        Assert.Equal(PrinterState.Warning, warning.State);
    }

    [Fact]
    public async Task Simulierter_Drucker_beantwortet_HS_und_HQES()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[256];
            var received = new StringBuilder();
            while (!received.ToString().Contains("~HQES", StringComparison.Ordinal))
            {
                int read = await stream.ReadAsync(buffer);
                if (read == 0) break;
                string chunk = Encoding.ASCII.GetString(buffer, 0, read);
                received.Append(chunk);
                if (chunk.Contains("~HS", StringComparison.Ordinal) && !chunk.Contains("~HQES", StringComparison.Ordinal))
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(HostStatus(pause: "1")));
            }
            await stream.WriteAsync(Encoding.ASCII.GetBytes(Stx + "ERRORS: 1 00000000 00000000\r\nWARNINGS: 1 00000000 00000001\r\n" + Etx));
            return received.ToString();
        });

        var status = await PrinterStatusQuery.QueryAsync($"127.0.0.1:{port}", TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.True(status.Paused);
        Assert.Equal(PrinterState.Error, status.State);
        Assert.Contains("Material muss kalibriert werden", status.Problems);
        Assert.StartsWith("~HS", await server, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ohne_Antwort_ist_der_Zustand_unbekannt()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var silent = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await Task.Delay(1500);
        });
        var status = await PrinterStatusQuery.QueryAsync($"127.0.0.1:{port}", TimeSpan.FromMilliseconds(300), CancellationToken.None);
        Assert.Equal(PrinterState.Unknown, status.State);
        await silent;
        await Assert.ThrowsAsync<IOException>(() => PrinterStatusQuery.QueryAsync("1.2.3.4.5", CancellationToken.None));
    }

    [Fact]
    public void Druckwerte_als_Zeilen_und_XML()
    {
        // Zusammenführung B10/B13: eine Umsetzung der Druckwerte (Export/PrintValues)
        static IReadOnlyDictionary<string, string> Parse(string text) =>
            Plakette.Core.Export.PrintValues.Parse(System.Text.Encoding.UTF8.GetBytes(text), "x.values").Values
                .ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        var lines = Parse("# Kommentar\r\nName=Meier\nNr= 12 \n");
        Assert.Equal("Meier", lines["name"]);
        Assert.Equal(" 12 ", lines["Nr"]);
        var xml = Parse("<?xml version=\"1.0\"?><Variables><Variable Name=\"A\">1</Variable><Variable><Name>B</Name><Value>2</Value></Variable></Variables>");
        Assert.Equal(("1", "2"), (xml["A"], xml["B"]));
        Assert.Throws<Plakette.Core.Export.PrintValueException>(() => Parse("ohne Gleichheitszeichen"));
        Assert.Throws<Plakette.Core.Export.PrintValueException>(() => Parse("<a><b></a>"));
        Assert.Throws<Plakette.Core.Export.PrintValueException>(() => Parse("<!DOCTYPE x [<!ENTITY e \"x\">]><x/>"));
        Assert.Equal("A=1\nB=x y\n", Plakette.Core.Export.PrintValues.ToLines([new("A", "1"), new("B", "x\ny")]));
    }
}
