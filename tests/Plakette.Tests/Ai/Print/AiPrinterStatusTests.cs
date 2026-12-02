// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Tests.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Ai.Print;

/// <summary>
/// C11 Abnahme 6 (Spezifikation 0.3 §7 C11, §4.5): <c>printer_status</c> für ZPL und cab JScript gegen Simulatoren auf
/// 127.0.0.1 (nie ein echter Drucker, nie eine andere Netzwerkkarte); andere Drucker werden nicht abgefragt.
/// </summary>
[Collection(ProductionCollection.Name)]
public sealed class AiPrinterStatusTests : IDisposable
{
    private const string Stx = "\u0002", Etx = "\u0003";

    private readonly AiPrintHost _print = new();

    public void Dispose() => _print.Dispose();

    /// <summary>
    /// Ein Simulator auf 127.0.0.1: nimmt eine Verbindung an, liest die Anfrage und antwortet mit <paramref name="answer"/>,
    /// dann schließt er (ein ZPL-Drucker ohne <c>~HQES</c>).
    /// </summary>
    private static (TcpListener Listener, Task<string> Request, string Address) Simulator(string answer)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var request = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[64];
            int read = await stream.ReadAsync(buffer);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
            return Encoding.Latin1.GetString(buffer, 0, read);
        });
        return (listener, request, "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Zpl_Drucker_meldet_Pause_ueber_den_Simulator()
    {
        string answer = Stx + "030,0,1,1245,000,0,0,0,000,0,0,0" + Etx + "\r\n" + Stx + "001,0,0,0,0,2,4,0,00000003,1,000" + Etx + "\r\n" + Stx + "1234,0" + Etx + "\r\n";
        var (listener, request, address) = Simulator(answer);
        try
        {
            var printer = new PrinterDefinition("zpl", "Lager ZPL", PrinterKind.Network, address);
            await using var host = await _print.StartAsync(_print.Settings(printer));
            var result = await host.OkAsync("printer_status", new { printerId = "zpl" });

            Assert.True((bool)result["queried"]!);
            Assert.Equal("error", (string?)result["state"]);
            Assert.Equal("zpl", (string?)result["language"]);
            Assert.Contains(JobStrings.Job_Status_Paused, result["problems"]!.AsArray().Select(p => (string?)p));
            Assert.Equal(3, (long)result["labelsRemaining"]!);
            Assert.StartsWith("~HS", await request, StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
        }
    }

    [LanguageImplementedFact("jscript")]
    public async Task Jscript_Drucker_meldet_Fehlerbuchstaben_ueber_den_Simulator()
    {
        // Handbuch-Format von ESC s: online, Fehlerbuchstabe, sechs Ziffern, Auftrag läuft
        var (listener, request, address) = Simulator("YP000002N");
        try
        {
            var printer = new PrinterDefinition("cab", "Lager cab", PrinterKind.Network, address) { Language = Core.Model.PrinterLanguage.Jscript, Dpi = 300 };
            await using var host = await _print.StartAsync(_print.Settings(printer));
            var result = await host.OkAsync("printer_status", new { printerId = "cab" });

            Assert.True((bool)result["queried"]!);
            Assert.Equal("error", (string?)result["state"]);
            Assert.Equal("jscript", (string?)result["language"]);
            Assert.Equal("P", (string?)result["errorCode"]);
            Assert.Equal(2, (long)result["labelsRemaining"]!);
            Assert.Equal("YP000002N", (string?)result["raw"]);
            Assert.Equal("\u001bs", await request);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Ohne_Antwort_unbekannt_und_andere_Drucker_werden_nicht_abgefragt()
    {
        // Ein geschlossener Port auf 127.0.0.1: keine Antwort
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var closed = new PrinterDefinition("zu", "Zu", PrinterKind.Network, "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture));
        var file = _print.FilePrinter();
        var epl = new PrinterDefinition("epl", "EPL", PrinterKind.Network, "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture)) { Language = Core.Model.PrinterLanguage.Epl2 };
        var tls = new PrinterDefinition("tls", "TLS", PrinterKind.Network, "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture)) { CertificateSha256 = new string('a', 64) };
        await using var host = await _print.StartAsync(_print.Settings(closed, file, epl, tls));

        var none = await host.OkAsync("printer_status", new { printerId = "zu" });
        Assert.True((bool)none["queried"]!);
        Assert.Equal("unknown", (string?)none["state"]);
        Assert.Null(none["labelsRemaining"]);
        foreach (var id in new[] { "datei", "epl", "tls" })
        {
            var result = await host.OkAsync("printer_status", new { printerId = id });
            Assert.False((bool)result["queried"]!);
            Assert.Equal("unknown", (string?)result["state"]);
            Assert.False(string.IsNullOrWhiteSpace((string?)result["message"]));
        }
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("printer_status", new { printerId = "fehlt" }))["code"]);
        Assert.Equal(AutomationCodes.Argument, (string?)(await host.FailAsync("printer_status", new JsonObject()))["code"]);
        Assert.True(PrinterLanguageCatalog.Find(Core.Model.PrinterLanguage.Epl2)?.Status is null);
    }
}
