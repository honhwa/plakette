// SPDX-License-Identifier: MIT
using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Automation.Live;

namespace Plakette.Tests.Ai.Live;

/// <summary>
/// C10: das Protokoll der Live-Verbindung ohne Pipe (Spezifikation 0.3 §7 C10, §6.5): JSON-RPC 2.0, eine Nachricht je Zeile,
/// höchstens 8 MiB; Token, Namen der Pipe, Lage der Dateien, Datei zum Auffinden, Ergebnis einer Änderung, Beschreibung im
/// Änderungsverlauf.
/// </summary>
public sealed class LiveProtocolTests
{
    [Fact]
    public void Token_hat_32_Zufallsbytes_in_Base64url_und_wird_zeitkonstant_verglichen()
    {
        var token = LiveProtocol.NewToken();
        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.NotEqual(token, LiveProtocol.NewToken());
        // Eingeschleuster Zufall: fest
        var fixedToken = LiveProtocol.NewToken(n => Enumerable.Repeat((byte)0xFB, n).ToArray());
        Assert.Equal(fixedToken, LiveProtocol.NewToken(n => Enumerable.Repeat((byte)0xFB, n).ToArray()));
        Assert.DoesNotContain('+', fixedToken);
        Assert.DoesNotContain('/', fixedToken);
        Assert.Throws<ArgumentException>(() => LiveProtocol.NewToken(n => new byte[n - 1]));

        Assert.True(LiveProtocol.TokenEquals(token, token));
        Assert.False(LiveProtocol.TokenEquals(token, token[..^1]));
        Assert.False(LiveProtocol.TokenEquals(token, token + "x"));
        Assert.False(LiveProtocol.TokenEquals(token, null));
        Assert.False(LiveProtocol.TokenEquals(null, null));
        Assert.False(LiveProtocol.TokenEquals("", ""));
    }

    [Fact]
    public void Name_der_Pipe_aus_Benutzer_und_Einstellungsordner_und_Prozess()
    {
        var a = new LiveLocation(@"C:\x\ki", @"C:\Users\a\AppData\Local\Plakette", "S-1-5-21-1-2-3-1001");
        Assert.Matches("^plakette-ai-[0-9a-f]{16}-4711$", a.PipeName(4711));
        // Anderer Benutzer bzw. anderer Einstellungsordner: anderer Name
        Assert.NotEqual(a.PipeName(4711), (a with { User = "S-1-5-21-1-2-3-1002" }).PipeName(4711));
        Assert.NotEqual(a.PipeName(4711), (a with { SettingsFolder = @"C:\anders" }).PipeName(4711));
        Assert.Equal(LiveLocation.Hash("u", "/a/b/"), LiveLocation.Hash("u", "/a/b"));
        Assert.Equal(Path.Combine(@"C:\x\ki", "4711.json"), a.EndpointFile(4711));
        Assert.Equal(Path.Combine(@"C:\x\ki", "4711.sock"), a.SocketPath(4711));
    }

    [Fact]
    public void Lage_nach_Betriebssystem_und_Einstellungsdatei_nie_im_gemeinsamen_tmp()
    {
        string root = OperatingSystem.IsWindows() ? @"C:\c10" : "/c10";
        string Combine(params string[] parts) => Path.Combine([root, .. parts]);
        var defaultSettings = Combine("config", "einstellungen.json");
        var data = Combine("data");
        Func<string, string?> Env(Dictionary<string, string> values) => name => values.TryGetValue(name, out var v) ? v : null;

        // Standard-Einstellungen: Windows und macOS im Datenordner
        var win = LiveLocation.For(null, "u", Env([]), windows: true, macOS: false, data, defaultSettings, null);
        Assert.Equal(Path.Combine(data, "ki"), win.Folder);
        Assert.Equal(Path.GetDirectoryName(Path.GetFullPath(defaultSettings)), win.SettingsFolder);
        var mac = LiveLocation.For(defaultSettings, "u", Env([]), windows: false, macOS: true, data, defaultSettings, null);
        Assert.Equal(Path.Combine(data, "ki"), mac.Folder);

        // Eigene Einstellungsdatei (--settings, Tests): neben ihr
        var own = LiveLocation.For(Combine("eigen", "e.json"), "u", Env([]), windows: true, macOS: false, data, defaultSettings, null);
        Assert.Equal(Combine("eigen", "ki"), own.Folder);

        // Linux: XDG_RUNTIME_DIR nur, wenn privat und nicht /tmp; sonst XDG_STATE_HOME bzw. ~/.local/state
        if (!OperatingSystem.IsWindows())
        {
            var runtime = LiveLocation.For(null, "1000", Env(new() { ["XDG_RUNTIME_DIR"] = "/run/user/1000", ["HOME"] = "/home/u" }), false, false, data, defaultSettings, _ => true);
            Assert.Equal("/run/user/1000/plakette/ki", runtime.Folder);
            var notPrivate = LiveLocation.For(null, "1000", Env(new() { ["XDG_RUNTIME_DIR"] = "/run/user/1000", ["HOME"] = "/home/u" }), false, false, data, defaultSettings, _ => false);
            Assert.Equal("/home/u/.local/state/plakette/ki", notPrivate.Folder);
            foreach (var shared in new[] { "/tmp", "/tmp/", "/var/tmp", "/dev/shm" })
            {
                var location = LiveLocation.For(null, "1000", Env(new() { ["XDG_RUNTIME_DIR"] = shared, ["HOME"] = "/home/u", ["XDG_STATE_HOME"] = "/home/u/state" }), false, false, data, defaultSettings, _ => true);
                Assert.Equal("/home/u/state/plakette/ki", location.Folder);
                Assert.False(location.Folder.StartsWith("/tmp", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void Datei_zum_Auffinden_im_Rundlauf_und_unvollstaendige_werden_uebergangen()
    {
        var endpoint = new LiveEndpoint(4711, "plakette-ai-0123456789abcdef-4711", "0.3.0", new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero), LiveProtocol.NewToken());
        var json = endpoint.ToJson();
        Assert.Equal(["pid", "pipe", "version", "started", "token"], json.Select(p => p.Key));
        Assert.Equal(endpoint, LiveEndpoint.Parse(json.ToJsonString()));
        Assert.Null(LiveEndpoint.Parse(null));
        Assert.Null(LiveEndpoint.Parse("{"));
        Assert.Null(LiveEndpoint.Parse("[]"));
        Assert.Null(LiveEndpoint.Parse("""{"pid": 0, "pipe": "x", "token": "t"}"""));
        Assert.Null(LiveEndpoint.Parse("""{"pid": 5, "pipe": "x"}"""));
        Assert.Null(LiveEndpoint.Parse("""{"pid": 5, "token": "t"}"""));
    }

    [Fact]
    public async Task Eine_Nachricht_je_Zeile_hin_und_zurueck()
    {
        var pipe = new Pipe();
        await using var writer = new LiveChannel(pipe.Writer.AsStream());
        await using var reader = new LiveChannel(pipe.Reader.AsStream());
        var request = LiveProtocol.Request(1, LiveProtocol.Hello, new JsonObject { ["text"] = "Zeile 1\nZeile 2 „ü“" });
        await writer.WriteAsync(request, CancellationToken.None);
        await writer.WriteAsync(LiveProtocol.Result(JsonValue.Create(1), new JsonObject { ["ok"] = true }), CancellationToken.None);
        var first = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(request.ToJsonString(), first!.ToJsonString());
        var second = await reader.ReadAsync(CancellationToken.None);
        Assert.True((bool)second!["result"]!["ok"]!);
        await pipe.Writer.CompleteAsync();
        Assert.Null(await reader.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Nachrichten_bis_8_MiB_und_eins_darueber_abgelehnt()
    {
        // Lesen: genau 8 MiB Zeile geht, ein Byte mehr gibt ai.size
        foreach (var (length, ok) in new[] { (AutomationLimits.MaxLiveMessageBytes, true), (AutomationLimits.MaxLiveMessageBytes + 1, false) })
        {
            var line = JsonLine(length);
            Assert.Equal(length, Encoding.UTF8.GetByteCount(line));
            await using var channel = new LiveChannel(new MemoryStream(Encoding.UTF8.GetBytes(line + "\n")));
            if (ok) Assert.NotNull(await channel.ReadAsync(CancellationToken.None));
            else Assert.Equal(AutomationCodes.Size, (await Assert.ThrowsAsync<AutomationException>(() => channel.ReadAsync(CancellationToken.None))).Code);
        }

        // Schreiben: über der Grenze wird nichts geschrieben
        var target = new MemoryStream();
        await using (var channel = new LiveChannel(target))
        {
            var big = new JsonObject { ["x"] = new string('a', AutomationLimits.MaxLiveMessageBytes) };
            Assert.Equal(AutomationCodes.Size, (await Assert.ThrowsAsync<AutomationException>(() => channel.WriteAsync(big, CancellationToken.None))).Code);
            Assert.Equal(0, target.Length);
        }
    }

    // Ein JSON-Objekt {"x":"aaa…"} mit genau length Bytes
    private static string JsonLine(int length) => "{\"x\":\"" + new string('a', length - 8) + "\"}";

    [Fact]
    public async Task Kein_JSON_Objekt_gibt_einen_Fehler_des_Protokolls()
    {
        await using var channel = new LiveChannel(new MemoryStream("[1,2]\nkein json\n"u8.ToArray()));
        await Assert.ThrowsAsync<LiveProtocolException>(() => channel.ReadAsync(CancellationToken.None));
        await Assert.ThrowsAsync<LiveProtocolException>(() => channel.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public void Fehler_tragen_den_Code_der_KI_und_ihre_Angaben()
    {
        var error = LiveProtocol.Error(JsonValue.Create(3), new AutomationException(AutomationCodes.LiveBusy, "beschäftigt") { Details = new JsonObject { ["revision"] = 4 } });
        Assert.Equal(LiveProtocol.ApplicationError, (int)error["error"]!["code"]!);
        var back = LiveProtocol.ToException(error["error"]!.AsObject());
        Assert.Equal(AutomationCodes.LiveBusy, back.Code);
        Assert.Equal("beschäftigt", back.Message);
        Assert.Equal(4, (int)back.Details!["revision"]!);
        // Fehler des Protokolls (ohne Code der KI) werden ai.failed
        var protocol = LiveProtocol.ProtocolError(JsonValue.Create(3), LiveProtocol.MethodNotFound, "unbekannt");
        Assert.Equal(AutomationCodes.Failed, LiveProtocol.ToException(protocol["error"]!.AsObject()).Code);
    }

    [Fact]
    public void Ergebnis_einer_Aenderung_im_Rundlauf()
    {
        var issue = new AutomationIssue("warning", "item.outside", "außerhalb", "70000001", 0, "main");
        var result = new OperationResult(5, ["a", "b"], ["c"], [], new IssueDiff([issue], [], 2), true);
        var back = LiveProtocol.ParseOperationResult(JsonNode.Parse(result.ToJson().ToJsonString()));
        Assert.Equal(result.ToJson().ToJsonString(), back.ToJson().ToJsonString());
        Assert.Equal(AutomationCodes.Failed, Assert.Throws<AutomationException>(() => LiveProtocol.ParseOperationResult(new JsonObject())).Code);
        Assert.Equal(AutomationCodes.Failed, Assert.Throws<AutomationException>(() => LiveProtocol.ParseOperationResult(null)).Code);
    }

    [Fact]
    public void Beschreibung_im_Aenderungsverlauf_einzeilig_und_hoechstens_120_Zeichen()
    {
        Assert.Null(LiveProtocol.CleanDescription(null));
        Assert.Null(LiveProtocol.CleanDescription(" \r\n\t\u2028 "));
        Assert.Equal("Text größer machen", LiveProtocol.CleanDescription("  Text\r\ngrößer\u0007\u2029machen  "));
        var longText = new string('x', 119) + "😀" + "danach";
        var clean = LiveProtocol.CleanDescription(longText)!;
        // Das Ersatzpaar an Stelle 120 wird nicht geteilt
        Assert.Equal(new string('x', 119), clean);
        Assert.Equal(120, LiveProtocol.CleanDescription(new string('y', 500))!.Length);
    }

    [Fact]
    public void Methoden_wie_im_Vertrag()
    {
        Assert.Equal(["hello", "status", "document.get", "document.apply", "select", "show", "capture", "open", "save", "bye"], LiveProtocol.Methods);
    }
}
