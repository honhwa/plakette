// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Plakette.Cli;
using Plakette.Core.Data;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.Ai;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Integrations;

/// <summary>
/// C12: Was der Skill <c>etiketten</c> vormacht, funktioniert auch: Beispiel 1 aus <c>beispiele.md</c> läuft über den
/// Server ohne Befund durch <c>label_check</c>, jeder Befehl des Rückfalls über die Befehlszeile (<c>SKILL.md</c>,
/// <c>beispiele.md</c> Nr. 5) wird von der Befehlszeile angenommen – mit <c>--json</c> nur dort, wo sie JSON liefert.
/// </summary>
public sealed class SkillExampleTests : IDisposable
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(1)));
    private readonly TempFolder _temp = new();
    private readonly MemoryStream _stdout = new();

    private static string SkillFolder => Path.Combine(McpTestHost.RepositoryRoot(), "integrations", "claude-code", "plakette", "skills", "etiketten");

    /// <summary>Räumt den Temp-Ordner auf.</summary>
    public void Dispose()
    {
        _stdout.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Beispiel_1_laeuft_ohne_Befund_durch_label_check()
    {
        var text = File.ReadAllText(Path.Combine(SkillFolder, "beispiele.md"), Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = text.IndexOf("\n## 1.", StringComparison.Ordinal);
        var end = text.IndexOf("\n## 2.", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "Beispiel 1 fehlt");
        var example = text[start..end];

        await using var host = await McpTestHost.StartAsync();
        var newArgs = JsonNode.Parse(Regex.Match(example, @"`label_new` `(\{[^`]*\})`").Groups[1].Value)!.AsObject();
        var document = (string)(await host.OkAsync("label_new", newArgs))["document"]!;

        var edit = JsonNode.Parse(Regex.Match(example, "```json\\s*(\\{.*?\\})\\s*```", RegexOptions.Singleline).Groups[1].Value)!.AsObject();
        edit["document"] = document;
        var edited = await host.OkAsync("label_edit", edit);
        Assert.Equal(edit["operations"]!.AsArray().Count, edited["created"]!.AsArray().Count);

        var check = await host.OkAsync("label_check", new { document });
        Assert.True(check["issues"]!.AsArray().Count == 0, "label_check meldet: " + check.ToJsonString());
    }

    [Fact]
    public void Rueckfall_der_Befehlszeile_im_Skill_wird_angenommen()
    {
        var skill = File.ReadAllText(Path.Combine(SkillFolder, "SKILL.md"), Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = skill.IndexOf("\n## Without the MCP server", StringComparison.Ordinal);
        Assert.True(start >= 0, "Abschnitt zur Befehlszeile fehlt");
        var end = skill.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        var section = end < 0 ? skill[start..] : skill[start..end];

        var bullets = Regex.Matches(section, @"^- `([a-z]+)([^`]*)`", RegexOptions.Multiline).Select(m => (Command: m.Groups[1].Value, Json: m.Groups[2].Value.Contains("--json", StringComparison.Ordinal))).ToList();
        Assert.NotEmpty(bullets);
        foreach (var (command, json) in bullets)
        {
            var args = Probe(command);
            if (json) args = [.. args, "--json"];
            Accepted(args, json);
        }
    }

    [Fact]
    public void Befehle_in_Beispiel_5_werden_angenommen()
    {
        var text = File.ReadAllText(Path.Combine(SkillFolder, "beispiele.md"), Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = text.Split('\n').Where(l => l.StartsWith("Plakette.exe ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(lines);
        var files = Files();
        foreach (var line in lines)
        {
            var args = Split(line).Skip(1).Select(a => files.TryGetValue(a, out var path) ? path : a).ToArray();
            Accepted(args, args.Contains("--json"));
        }
    }

    // Ein Aufruf je Befehl mit echten Dateien im Temp-Ordner
    private string[] Probe(string command)
    {
        var files = Files();
        return command switch
        {
            "check" => ["check", files["produkt.plakette"]],
            "render" => ["render", files["produkt.plakette"], files["produkt.png"]],
            "convert" => ["convert", files["produkt.plakette"], files["produkt.epl"], "--printer-language", "epl2"],
            "import" => ["import", files["altes-etikett.zpl"], files["altes-etikett.plakette"]],
            "library" => ["library", "list"],
            "export" => ["export", files["produkt.plakette"], _temp.File("produkt.pdf")],
            _ => throw new Xunit.Sdk.XunitException("Kein Probeaufruf für den Befehl " + command + " – im Test ergänzen"),
        };
    }

    private Dictionary<string, string> Files()
    {
        var label = _temp.File("produkt.plakette");
        if (!File.Exists(label))
        {
            var document = new LabelDocument { Setup = { WidthMm = 57, HeightMm = 32 } };
            document.Variables.Add(new PromptVariable { Name = "Article", DefaultValue = "Muster" });
            document.Items.Add(new TextItem { Name = "Article", Content = "{Article}", X = 2, Y = 2 });
            LabelFile.Save(document, label);
            File.WriteAllText(_temp.File("altes-etikett.zpl"), "^XA^FO50,50^A0N,30,30^FDHallo^FS^XZ", Encoding.ASCII);
            // Eine leere Vorlagenbibliothek, in den Einstellungen eingetragen (library ohne --library)
            var library = _temp.File("bibliothek");
            Assert.Equal(0, Run(["library", "init", library]).Code);
            SettingsStore.Save(new PlaketteSettings { LibraryFolders = [library] }, _temp.File("einstellungen.json"));
        }
        var target = _temp.File("altes-etikett.plakette");
        if (File.Exists(target)) File.Delete(target);
        return new(StringComparer.Ordinal)
        {
            ["produkt.plakette"] = label,
            ["produkt.png"] = _temp.File("produkt.png"),
            ["produkt.epl"] = _temp.File("produkt.epl"),
            ["altes-etikett.zpl"] = _temp.File("altes-etikett.zpl"),
            ["altes-etikett.plakette"] = target,
        };
    }

    // Angenommen: mit --json genau ein JSON-Objekt ohne Meldung „usage“, sonst Exitcode 0
    private void Accepted(string[] args, bool json)
    {
        var (code, output, error) = Run(args);
        var call = string.Join(' ', args);
        if (!json)
        {
            Assert.True(code == 0, call + " → " + code + ": " + output + error);
            return;
        }
        JsonObject answer;
        try
        {
            answer = JsonNode.Parse(output)!.AsObject();
        }
        catch (JsonException e)
        {
            throw new Xunit.Sdk.XunitException(call + " liefert kein JSON (" + code + "): " + output + error + " " + e.Message);
        }
        Assert.NotNull(answer["status"]);
        var codes = answer["messages"]?.AsArray().Select(m => (string?)m!["code"]).ToList() ?? [];
        Assert.False(codes.Contains("usage"), call + " → Aufruf abgelehnt: " + output);
        Assert.True(code != 3 || codes.Count > 0, call + " → 3 ohne Meldung");
    }

    private (int Code, string Out, string Err) Run(string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = _temp.File("einstellungen.json"),
            Clock = Clock,
            OpenStandardOutput = () => _stdout,
            Input = new StringReader(""),
            Layers = SettingsLayers.Empty,
            Modules = () => new ModuleCatalog(),
            Secrets = () => new MemorySecretStore(),
            Environment = _ => null,
            DesktopFolder = _temp.Path,
            ExecutablePath = OperatingSystem.IsWindows() ? @"C:\Programme\Plakette\Plakette.exe" : "/usr/bin/plakette",
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    // Zerlegt eine Befehlszeile an Leerzeichen; Anführungszeichen fassen zusammen (auch mitten im Wort: Name="a b")
    private static List<string> Split(string line)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in line)
        {
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (c == ' ' && !quoted)
            {
                if (any) parts.Add(current.ToString());
                current.Clear();
                any = false;
                continue;
            }
            current.Append(c);
            any = true;
        }
        if (any) parts.Add(current.ToString());
        return parts;
    }
}
