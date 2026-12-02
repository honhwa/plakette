// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using Plakette.Ai;
using Plakette.Tests.TestSupport;
using Xunit.Abstractions;

namespace Plakette.Tests.Ai;

/// <summary>
/// C9 Abnahme 9: Rauchtest über stdio mit dem gebauten Programm (<see cref="ExeBuiltFactAttribute"/>). Im Arbeitsordner liegt
/// eine Datei namens <c>mcp</c>; der Start über <see cref="StdioClientTransport"/> listet die Werkzeuge; stdout enthält
/// ausschließlich JSON-Zeilen; nach dem Schließen von stdin endet der Prozess binnen 250 ms mit vollständig geschriebenem
/// Aktivitätsprotokoll. Das Protokoll liegt in einem Temp-Ordner (<c>PLAKETTE_MCP_LOG_FOLDER</c>), nie im Datenordner des
/// Benutzers. Die Startzeit steht in der Ausgabe des Tests (für die Abnahmeliste).
/// </summary>
public sealed class McpStdioSmokeTests(ITestOutputHelper output) : IDisposable
{
    private readonly C8TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string WorkingFolder()
    {
        var folder = _temp.File("arbeitsordner");
        Directory.CreateDirectory(folder);
        // Eine Datei „mcp“ darf den Start nicht zum Öffnen einer Datei machen (§6.1)
        File.WriteAllText(Path.Combine(folder, "mcp"), "keine Etikettdatei");
        return folder;
    }

    [ExeBuiltFact]
    public async Task Werkzeuge_ueber_StdioClientTransport()
    {
        var exe = ExeBuiltFactAttribute.ExecutablePath()!;
        var log = _temp.File("protokoll");
        var watch = Stopwatch.StartNew();
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = exe,
            Arguments = ["mcp"],
            WorkingDirectory = WorkingFolder(),
            EnvironmentVariables = new Dictionary<string, string?> { [McpEnvironment.LogFolderVariable] = log },
            ShutdownTimeout = TimeSpan.FromSeconds(5),
        });
        await using (var client = await McpClient.CreateAsync(transport, new McpClientOptions { ClientInfo = new() { Name = "c9-rauchtest", Version = "1" } }))
        {
            var tools = await client.ListToolsAsync();
            output.WriteLine($"Startzeit bis tools/list (StdioClientTransport, {client.NegotiatedProtocolVersion}): {watch.ElapsedMilliseconds} ms");
            Assert.Equal(McpProtocolTests.Table.Select(t => t.Name), tools.Select(t => t.Name).Take(McpProtocolTests.Table.Length));
            // Die Einstellungen des Rechners gelten (nur gelesen); ein Ergebnis kommt in jedem Fall, ggf. ai.disabled
            var status = await client.CallToolAsync("plakette_status");
            Assert.NotEmpty(status.Content);
        }
    }

    [ExeBuiltFact]
    public async Task Stdout_nur_JSON_Zeilen_und_Ende_binnen_250_ms_nach_EOF()
    {
        // C13: Robust unter Last – bis zu drei Läufe; jeder Lauf prüft stdout und Protokoll vollständig, und mindestens einer
        // muss binnen 250 ms nach EOF enden. Ein Server, der nach EOF wartet, ist in jedem Lauf zu langsam; eine kurze Last
        // auf dem Testrechner (Start des Prozesses, Virenscanner) trifft nicht alle drei.
        long fastest = long.MaxValue;
        for (int attempt = 1; attempt <= 3 && fastest >= 250; attempt++)
            fastest = Math.Min(fastest, await RunOnceAsync(_temp.File("protokoll" + attempt.ToString(CultureInfo.InvariantCulture))));
        Assert.True(fastest < 250, $"Ende frühestens nach {fastest} ms");

        async Task<long> RunOnceAsync(string log)
        {
            var exe = ExeBuiltFactAttribute.ExecutablePath()!;
            var info = new ProcessStartInfo(exe, ["mcp"])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = WorkingFolder(),
                StandardOutputEncoding = Encoding.UTF8,
            };
            info.Environment[McpEnvironment.LogFolderVariable] = log;
            var watch = Stopwatch.StartNew();
            using var process = Process.Start(info)!;
            var stdin = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
            var stderr = process.StandardError.ReadToEndAsync();
            await stdin.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"c9-roh","version":"1"}}}""");
            var lines = new List<string> { (await process.StandardOutput.ReadLineAsync())! };
            output.WriteLine($"Startzeit bis zur Antwort auf initialize: {watch.ElapsedMilliseconds} ms");
            await stdin.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            await stdin.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            lines.Add((await process.StandardOutput.ReadLineAsync())!);
            for (int i = 0; i < 5; i++)
            {
                await stdin.WriteLineAsync("""{"jsonrpc":"2.0","id":""" + (10 + i).ToString(CultureInfo.InvariantCulture) + ""","method":"tools/call","params":{"name":"plakette_status","arguments":{}}}""");
                lines.Add((await process.StandardOutput.ReadLineAsync())!);
            }

            // EOF auf stdin: der Prozess endet binnen 250 ms
            var exit = Stopwatch.StartNew();
            process.StandardInput.Close();
            Assert.True(process.WaitForExit(5000), "Der Server endet nach EOF nicht.");
            exit.Stop();
            output.WriteLine($"Ende nach EOF: {exit.ElapsedMilliseconds} ms, Exitcode {process.ExitCode}");
            lines.AddRange((await process.StandardOutput.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries));
            output.WriteLine("stderr: " + await stderr);

            Assert.Equal(0, process.ExitCode);
            // stdout: ausschließlich JSON-RPC, eine Nachricht je Zeile
            foreach (var line in lines)
            {
                var message = JsonNode.Parse(line)!.AsObject();
                Assert.Equal("2.0", (string?)message["jsonrpc"]);
            }
            Assert.Equal(7, lines.Count);
            Assert.Contains("plakette_status", lines[1], StringComparison.Ordinal);
            // Aktivitätsprotokoll vollständig geschrieben
            var logLines = File.ReadAllLines(Path.Combine(log, AiActivityLog.FileName));
            Assert.Equal(5, logLines.Length);
            Assert.All(logLines, l => Assert.Equal("c9-roh 1", (string?)JsonNode.Parse(l)!["client"]));
            return exit.ElapsedMilliseconds;
        }
    }
}
