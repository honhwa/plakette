// SPDX-License-Identifier: MIT
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Devices.Status;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;

namespace Plakette.Tests.Printing;

/// <summary>
/// Spezifikation 0.3 §4.5, §7 C1 Abnahme 8: Statusabfrage hinter <see cref="IPrinterStatusProtocol"/> – ZPL wie in 0.2, ein
/// Testprotokoll mit fester Antwortlänge über den gemeinsamen Druckweg, unlesbare Antworten und Befunde der Sprache,
/// Profile ohne Abfrage. Nur Simulatoren auf 127.0.0.1.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class StatusProtocolTests
{
    /// <summary>Ein Protokoll wie bei cab JScript beschrieben, aber erfunden: Anfrage „?“, Antwort genau 3 Zeichen „OK-“ bzw. „OKx“.</summary>
    private sealed class FixedProtocol : IPrinterStatusProtocol
    {
        public ReadOnlyMemory<byte> Request => "?"u8.ToArray();
        public TimeSpan MinInterval => TimeSpan.FromMilliseconds(500);
        public int? ExpectedLength(ReadOnlySpan<byte> received) => 3;

        public PrinterStatus Parse(ReadOnlySpan<byte> response)
        {
            var text = Encoding.ASCII.GetString(response);
            if (text.Length != 3 || !text.StartsWith("OK", StringComparison.Ordinal)) return PrinterStatus.Unreadable(text);
            return text[2] == '-' ? new PrinterStatus { Raw = text } : new PrinterStatus { Raw = text, ErrorCode = text[2..], LanguageProblems = ["Fehler " + text[2]] };
        }
    }

    [Fact]
    public void ZPL_Protokoll_beschreibt_HS_ohne_neue_Felder()
    {
        var zpl = ZplStatusProtocol.Instance;
        Assert.Equal("~HS\r\n", Encoding.ASCII.GetString(zpl.Request.Span));
        Assert.Equal(TimeSpan.Zero, zpl.MinInterval);
        const string answer = "\u0002030,0,0,1245,000,0,0,0,000,0,0,0\u0003\r\n\u0002000,0,0,0,0,2,4,0,00000000,1,000\u0003\r\n\u00021234,0\u0003\r\n";
        var bytes = Encoding.ASCII.GetBytes(answer);
        Assert.Null(zpl.ExpectedLength(bytes.AsSpan(0, 20)));
        Assert.Equal(bytes.Length - 2, zpl.ExpectedLength(bytes));
        var status = zpl.Parse(bytes);
        Assert.Equal(PrinterState.Ready, status.State);
        Assert.Null(status.Raw);
        Assert.Null(status.ErrorCode);
        Assert.Empty(status.LanguageProblems);
        Assert.Equal(PrinterState.Unknown, zpl.Parse("kaputt"u8).State);
    }

    [Fact]
    public void Unlesbar_und_Befunde_der_Sprache()
    {
        var unreadable = PrinterStatus.Unreadable("N\u001B");
        Assert.True(unreadable.Answered);
        Assert.Equal(PrinterState.Unknown, unreadable.State);
        Assert.Equal("N\\x1B", unreadable.Raw);
        Assert.Contains("N\\x1B", unreadable.Summary, StringComparison.Ordinal);

        var problem = new PrinterStatus { ErrorCode = "x", LanguageProblems = ["Papier leer"] };
        Assert.Equal(PrinterState.Error, problem.State);
        Assert.Contains("Papier leer", problem.Problems);
        Assert.Contains("Papier leer", problem.Summary, StringComparison.Ordinal);
        Assert.Equal(PrinterState.Ready, new PrinterStatus().State);
    }

    [Fact]
    public async Task Testprotokoll_mit_fester_Antwortlaenge_ueber_den_Simulator()
    {
        var protocol = new FixedProtocol();
        Assert.Equal(PrinterState.Ready, (await Simulate(protocol, "OK-")).State);
        var error = await Simulate(protocol, "OKp");
        Assert.Equal((PrinterState.Error, "p"), (error.State, error.ErrorCode));
        // Antwort zu kurz (Verbindung zu): unlesbar mit Rohtext, kein Absturz
        var shortAnswer = await Simulate(protocol, "O");
        Assert.Equal(PrinterState.Unknown, shortAnswer.State);
        Assert.True(shortAnswer.Answered);
        Assert.Equal("O", shortAnswer.Raw);
        // Keine Antwort
        Assert.False((await Simulate(protocol, "")).Answered);
    }

    [Fact]
    public async Task Gemeinsamer_Druckweg_fragt_mit_dem_Protokoll_der_Sprache_vor_und_nach_dem_Senden()
    {
        var (listener, received, address) = Receiver();
        try
        {
            var protocols = new List<IPrinterStatusProtocol>();
            var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, address);
            var result = await PrintGate.SendAsync(printer, [1, 2, 3], 1, new PrintRoute
            {
                CheckStatus = true,
                StatusQuery = (_, protocol, _, _) =>
                {
                    protocols.Add(protocol);
                    return Task.FromResult(new PrinterStatus());
                },
            }, CancellationToken.None);
            Assert.True(result.Success, result.Message);
            Assert.Equal([1, 2, 3], await received.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal(2, protocols.Count);
            Assert.All(protocols, p => Assert.Same(ZplStatusProtocol.Instance, p));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Befund_der_Sprache_verhindert_das_Senden()
    {
        var printer = new PrinterDefinition("n", "Lager", PrinterKind.Network, "127.0.0.1:1");
        var result = await PrintGate.SendAsync(printer, [1, 2, 3], 1, new PrintRoute
        {
            CheckStatus = true,
            StatusQuery = (_, _, _, _) => Task.FromResult(new PrinterStatus { ErrorCode = "x", LanguageProblems = ["Kopf offen (Sprache)"] }),
        }, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("Kopf offen (Sprache)", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Profil_ohne_Abfrage_fragt_weder_vor_noch_nach_dem_Druck()
    {
        var quiet = new PrinterProfile("zpl-quiet-test", PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, [], Query: false));
        using var _ = PrinterProfiles.UseForTests(quiet);
        var (listener, received, address) = Receiver();
        try
        {
            int queries = 0;
            var printer = new PrinterDefinition("n", "Emulation", PrinterKind.Network, address) { ProfileId = "zpl-quiet-test" };
            Assert.False(PrinterProfiles.For(printer).Query);
            var result = await PrintGate.SendAsync(printer, [7], 1, new PrintRoute
            {
                CheckStatus = true,
                StatusQuery = (_, _, _, _) =>
                {
                    queries++;
                    return Task.FromResult(new PrinterStatus());
                },
            }, CancellationToken.None);
            Assert.True(result.Success, result.Message);
            Assert.Equal([7], await received.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal(0, queries);
            Assert.Null(result.PrinterState);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void Abfrage_nur_bei_Sprache_mit_Statusprotokoll()
    {
        var route = new PrintRoute { CheckStatus = true };
        var zpl = new PrinterDefinition("n", "Z", PrinterKind.Network, "127.0.0.1");
        Assert.Same(ZplStatusProtocol.Instance, PrintGate.StatusProtocol(zpl, route));
        Assert.Null(PrintGate.StatusProtocol(zpl with { Language = PrinterLanguage.Epl2 }, route));
        // C2: cab JScript fragt mit ESC s; Brother QL (noch nicht gedruckt bzw. ohne Abfrage) nicht
        Assert.Same(JscriptStatusProtocol.Instance, PrintGate.StatusProtocol(zpl with { Language = PrinterLanguage.Jscript }, route));
        Assert.Null(PrintGate.StatusProtocol(zpl with { Language = PrinterLanguage.BrotherQl }, route));
        Assert.Null(PrintGate.StatusProtocol(zpl with { Kind = PrinterKind.File }, route));
        Assert.Null(PrintGate.StatusProtocol(zpl, route with { CheckStatus = false }));
        Assert.Null(PrintGate.StatusProtocol(zpl, route with { Language = PrinterLanguage.Tspl }));
    }

    /// <summary>Ein Statussimulator auf 127.0.0.1: liest die Anfrage, antwortet mit <paramref name="answer"/> und schließt.</summary>
    private static async Task<PrinterStatus> Simulate(IPrinterStatusProtocol protocol, string answer)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[16];
            _ = await stream.ReadAsync(buffer);
            if (answer.Length > 0) await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
        });
        try
        {
            return await PrinterStatusQuery.QueryAsync("127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture), protocol, TimeSpan.FromSeconds(5), CancellationToken.None);
        }
        finally
        {
            await server;
            listener.Stop();
        }
    }

    /// <summary>Ein Empfänger auf 127.0.0.1, der genau eine Sendung annimmt.</summary>
    private static (TcpListener Listener, Task<byte[]> Received, string Address) Receiver()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var memory = new MemoryStream();
            await client.GetStream().CopyToAsync(memory);
            return memory.ToArray();
        });
        return (listener, received, "127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
