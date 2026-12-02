// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Plakette.Core.Production;
using Plakette.Core.Resources;
using Plakette.Tests.Production;

namespace Plakette.Tests.Ai.Print;

/// <summary>
/// C11 Abnahme 5 (Spezifikation 0.3 §7 C11 Nr. 5): Kennzeichnung „über KI“ im Druckprotokoll (<see cref="ProductionEvent.Agent"/>)
/// – rückwärtskompatibel für den Lesecode von Plakette 0.2, ohne <c>clientInfo</c> „MCP-Client über MCP“, in der
/// Befehlszeile mit <c>CLAUDECODE=1</c> „Claude Code über Befehlszeile“. Das Protokoll liegt im Temp-Ordner.
/// </summary>
[Collection(ProductionCollection.Name)]
public sealed class AiPrintLogTests : IDisposable
{
    private readonly AiPrintHost _print = new();

    public void Dispose() => _print.Dispose();

    /// <summary>Der Eintrag im Stand von Plakette 0.2 (ohne <c>Warnings</c> und <c>Agent</c>) – so liest ihn 0.2.</summary>
    private sealed record EventV02
    {
        public long Sequence { get; init; }
        public string Id { get; init; } = "";
        public DateTimeOffset Time { get; init; }
        public ProductionEventKind Kind { get; init; }
        public ProductionSource Source { get; init; }
        public string User { get; init; } = "";
        public string Machine { get; init; } = "";
        public string? Template { get; init; }
        public string? Printer { get; init; }
        public int Quantity { get; init; }
        public int Copies { get; init; }
        public int Labels { get; init; }
        public bool Success { get; init; }
        public string? Message { get; init; }
        public string? Reason { get; init; }
    }

    /// <summary>
    /// Die Leseoptionen von Plakette 0.2 (wie <c>ProductionLog.JsonOptions</c> im Stand 0.2: camelCase, Aufzählungen als Text
    /// mit dem strengen Konverter, unbekannte Felder übergangen) – hier fest, damit eine spätere Änderung sie nicht mitzieht.
    /// </summary>
    private static readonly JsonSerializerOptions s_v02 = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public async Task Protokoll_mit_Agent_und_Warnings_liest_0_2_und_ohne_clientInfo_steht_MCP_Client()
    {
        var printer = _print.FilePrinter();
        var settings = _print.Settings(printer);
        await using var host = McpTestHost.StartRaw(settings);
        host.Tools.PrintPlatform = () => new Core.Platform.UnsupportedPlatform();
        var label = _print.Save(AiPrintHost.Document());
        // Ein Eintrag ohne Kennzeichnung (wie aus 0.2) und einer mit Warnungen davor
        var log = new ProductionLog(_print.LogFolder);
        log.Append(new ProductionEvent { Id = ProductionLog.NewId(), Time = McpTestHost.Now, Kind = ProductionEventKind.Printed, User = "anna", Printer = "Lager", Labels = 1, Success = true });
        log.Append(new ProductionEvent
        {
            Id = ProductionLog.NewId(), Time = McpTestHost.Now, Kind = ProductionEventKind.Printed, User = "anna", Printer = "Emulation", Labels = 2, Success = true,
            Warnings = ["print.profileOmitted: setup.speedIps"],
        });

        // Protokoll 2026-07-28 ohne clientInfo (nur SHOULD): server/discover, dann print
        await host.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}""");
        Assert.NotNull((await host.ReceiveAsync())["result"]);
        var call = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "print",
                ["arguments"] = new JsonObject { ["path"] = label, ["printerId"] = "datei", ["quantity"] = 1 },
                ["_meta"] = new JsonObject { ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28", ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject() },
            },
        };
        await host.SendAsync(call.ToJsonString());
        var response = await host.ReceiveAsync();
        Assert.NotEqual(true, (bool?)response["result"]!["isError"]);
        var logId = (string?)response["result"]!["structuredContent"]!["logId"];

        // Lesecode aus 0.3
        var entries = log.Read();
        Assert.Equal(3, entries.Count);
        Assert.Null(entries[0].Agent);
        Assert.Null(entries[1].Agent);
        Assert.Equal(logId, entries[2].Id);
        Assert.Equal(AiStrings.Ai_Print_AgentUnknown, entries[2].Agent);
        Assert.Equal(AiStrings.Ai_Client_Unknown, (string?)host.LogLines().Single(l => (string?)l["tool"] == "print")["client"]);

        // Rohtext: agent nur im dritten Eintrag, warnings nur im zweiten (null wird nicht geschrieben)
        var raw = log.Files().SelectMany(File.ReadAllLines).Where(l => l.Length > 0).Select(l => JsonNode.Parse(l)!["entry"]!).ToList();
        Assert.Null(raw[0]["agent"]);
        Assert.Null(raw[1]["agent"]);
        Assert.Equal(AiStrings.Ai_Print_AgentUnknown, (string?)raw[2]["agent"]);
        Assert.Null(raw[2]["warnings"]);
        Assert.NotNull(raw[1]["warnings"]);
        // C13: die Sprache der Daten für den Nachdruck (Datei-Drucker in ZPL)
        Assert.Equal("zpl", (string?)raw[2]["language"]);

        // Lesecode aus 0.2: strenger Konverter, Record ohne Agent, Warnings und Language – kein Fehler, alle Einträge lesbar
        var old = raw.Select(e => e.Deserialize<EventV02>(s_v02)!).ToList();
        Assert.Equal([ProductionSource.App, ProductionSource.App, ProductionSource.CommandLine], old.Select(e => e.Source));
        Assert.Equal(1, old[2].Labels);
        Assert.Equal(Path.GetFullPath(label), old[2].Template);

        // Hash-Kette über den rohen JSON-Text gültig
        var verification = log.Verify();
        Assert.True(verification.Valid, verification.Problem);
        Assert.Equal(3, verification.Entries);
    }

    [Fact]
    public async Task Befehlszeile_mit_CLAUDECODE_kennzeichnet_den_Druck_ohne_nicht()
    {
        var printer = _print.FilePrinter();
        await using var host = await _print.StartAsync(_print.Settings(printer));
        var label = _print.Save(AiPrintHost.Document());

        var (code, error) = AiPrintHost.RunCli(host, new Dictionary<string, string> { ["CLAUDECODE"] = "1" }, true, "drucken", label, "--drucker", "datei", "--ohne-status");
        Assert.True(code == 0, error);
        (code, error) = AiPrintHost.RunCli(host, null, true, "drucken", label, "--drucker", "datei", "--ohne-status");
        Assert.True(code == 0, error);
        // Auch der CSV-Stapel von drucken
        var csv = _print.Temp.File("stapel.csv");
        File.WriteAllText(csv, "Charge\nC1\n");
        (code, error) = AiPrintHost.RunCli(host, new Dictionary<string, string> { ["CLAUDECODE"] = "1" }, true, "drucken", label, "--drucker", "datei", "--csv", csv, "--ohne-status");
        Assert.True(code == 0, error);

        var entries = _print.Log();
        Assert.Equal(3, entries.Count);
        Assert.Equal(AiStrings.Ai_Print_AgentCommandLine, entries[0].Agent);
        Assert.Null(entries[1].Agent);
        Assert.Equal(AiStrings.Ai_Print_AgentCommandLine, entries[2].Agent);
        Assert.All(entries, e => Assert.Equal(ProductionSource.CommandLine, e.Source));
        Assert.True(new ProductionLog(_print.LogFolder).Verify().Valid);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Print_Agent, "x"), Core.Automation.AiPrintAgent.Mcp("x"));
    }
}
