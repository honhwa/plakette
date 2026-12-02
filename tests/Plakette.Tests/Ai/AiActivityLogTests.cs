// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Ai;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Ai;

/// <summary>
/// C9 Abnahme 11: Das Aktivitätsprotokoll verträgt mehrere Server gleichzeitig – zwei Protokolle auf demselben Datenordner
/// (wie zwei Server-Prozesse) schreiben je 10 000 Zeilen über die Rotationsgrenze; danach ist jede Zeile gültiges JSON,
/// keine fehlt, und es gibt genau eine Vorgängerdatei. Zeilen höchstens 4 KiB, ohne Inhalte.
/// </summary>
public sealed class AiActivityLogTests : IDisposable
{
    private readonly C8TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Zwei_Server_schreiben_parallel_ueber_die_Rotationsgrenze_ohne_Verlust()
    {
        var folder = _temp.File("daten");
        var first = new AiActivityLog(folder);
        var second = new AiActivityLog(folder);
        const int PerServer = 10_000;
        // Zeilen von gut 300 Bytes: zusammen über 5 MB (eine Rotation), aber unter 10 MB (keine zweite)
        var padding = new string('p', 240);
        var time = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        void Write(AiActivityLog log, string server)
        {
            for (int i = 0; i < PerServer; i++)
                log.Write(new AiActivity(time, "label_get", "ok", server, "doc_" + i.ToString(CultureInfo.InvariantCulture), padding, i));
        }
        Parallel.Invoke(() => Write(first, "a"), () => Write(second, "b"));

        var files = Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal([AiActivityLog.PreviousFileName, AiActivityLog.FileName], files);
        var lines = File.ReadAllLines(first.PreviousPath, Encoding.UTF8).Concat(File.ReadAllLines(first.FilePath, Encoding.UTF8)).ToList();
        Assert.Equal(2 * PerServer, lines.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            Assert.True(Encoding.UTF8.GetByteCount(line) + 1 <= AiActivityLog.MaxLineBytes);
            var node = JsonNode.Parse(line)!;
            Assert.True(seen.Add((string)node["client"]! + "/" + (string)node["document"]!), line);
        }
        Assert.True(new FileInfo(first.PreviousPath).Length >= AiActivityLog.RotateBytes);
    }

    [Fact]
    public void Zeile_ist_kompakt_und_kuerzt_lange_Angaben()
    {
        var line = AiActivityLog.Line(new AiActivity(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(1)), "label_save", "ok", "Claude Code 2.0",
            "doc_abc", new string('ä', 5000), 3));
        Assert.True(Encoding.UTF8.GetByteCount(line) + 1 <= AiActivityLog.MaxLineBytes);
        var node = JsonNode.Parse(line)!.AsObject();
        Assert.Equal(["time", "tool", "code", "document", "path", "revision", "client"], node.Select(p => p.Key));
        Assert.Equal("2026-12-01T09:00:00.000Z", (string?)node["time"]);
        Assert.Contains("ä", (string?)node["path"], StringComparison.Ordinal);

        // Steuerzeichen (sechs Bytes je Zeichen in der Zeile), Zeichen außerhalb von ASCII und Ersatzzeichenpaare in jedem
        // Feld: die Zeile bleibt unter 4 KiB, ist gültiges JSON und endet nie mit einem halben Ersatzzeichenpaar
        foreach (var text in new[] { new string('\u0001', 5000), new string('€', 5000), string.Concat(Enumerable.Repeat("\U0001F600", 3000)), new string('"', 5000) })
        {
            var all = AiActivityLog.Line(new AiActivity(DateTimeOffset.UnixEpoch, text, text, text, text, text, int.MaxValue));
            Assert.True(Encoding.UTF8.GetByteCount(all) + 1 <= AiActivityLog.MaxLineBytes, Encoding.UTF8.GetByteCount(all).ToString(CultureInfo.InvariantCulture));
            var parsed = JsonNode.Parse(all)!.AsObject();
            Assert.Equal(["time", "tool", "code", "document", "path", "revision", "client"], parsed.Select(p => p.Key));
            foreach (var key in new[] { "tool", "code", "document", "path", "client" })
            {
                var value = (string)parsed[key]!;
                Assert.EndsWith("…", value, StringComparison.Ordinal);
                Assert.False(char.IsHighSurrogate(value[^2]));
                Assert.True(value.Length > 10, key);
            }
        }
    }

    [Fact]
    public void Ohne_beschreibbaren_Ordner_haelt_das_Protokoll_nichts_auf()
    {
        var blocker = _temp.File("datei-statt-ordner");
        File.WriteAllText(blocker, "x");
        var log = new AiActivityLog(Path.Combine(blocker, "unter"));
        log.Write(new AiActivity(DateTimeOffset.UnixEpoch, "plakette_status", "ok", "c"));
        Assert.False(File.Exists(log.FilePath));
    }

    [Fact]
    public void Ordner_des_Protokolls_aus_der_Umgebung_nur_absolut()
    {
        var absolute = _temp.File("eigen");
        Assert.Equal(absolute, McpEnvironment.DefaultLogFolder(n => n == McpEnvironment.LogFolderVariable ? absolute : null));
        Assert.Equal(Core.Settings.AppPaths.DataDirectory, McpEnvironment.DefaultLogFolder(n => n == McpEnvironment.LogFolderVariable ? "relativ" : null));
        Assert.Equal(Core.Settings.AppPaths.DataDirectory, McpEnvironment.DefaultLogFolder(_ => null));
    }
}
