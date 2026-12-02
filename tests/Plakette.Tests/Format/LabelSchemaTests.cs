// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Core.Format;

namespace Plakette.Tests.Format;

/// <summary>
/// Die Schemadatei <c>docs/schema/plakette-3.schema.json</c> passt zum Modell; <c>plakette-2.schema.json</c> bleibt
/// eingefroren (Spezifikation 0.3 §5.1).
/// </summary>
public sealed class LabelSchemaTests
{
    /// <summary>SHA-256 von <c>plakette-2.schema.json</c> (Zeilenende LF) im Stand von Plakette 0.2.</summary>
    private const string FrozenV2Sha256 = "15ee84afa1acba684bb9cd376ba59d2dea80ee107521dfe05856b2e75358a911";

    [Fact]
    public void Schemadatei_passt_zum_Modell()
    {
        var actual = LabelSchema.Generate();
        if (Environment.GetEnvironmentVariable("PLAKETTE_GOLDEN_UPDATE") == "1")
        {
            File.WriteAllText(RepositoryFile("plakette-3.schema.json"), actual, new UTF8Encoding(false));
            return;
        }
        var path = Path.Combine(AppContext.BaseDirectory, "Schema", "plakette-3.schema.json");
        Assert.True(File.Exists(path), "Schemadatei fehlt (mit PLAKETTE_GOLDEN_UPDATE=1 erzeugen)");
        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal), actual);
    }

    [Fact]
    public void Schema_Version_2_bleibt_eingefroren()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Schema", "plakette-2.schema.json");
        Assert.True(File.Exists(path), "Schemadatei der Version 2 fehlt");
        var bytes = Encoding.UTF8.GetBytes(File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Equal(FrozenV2Sha256, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
    }

    [Fact]
    public void Schema_beschreibt_Version_Objektarten_und_Standardwerte()
    {
        var schema = JsonNode.Parse(LabelSchema.Generate())!;
        var text = schema.ToJsonString();

        // Spezifikation 0.3 §5.1: Version 2 oder 3 (E1), die neuen Druckersprachen in der Aufzählung
        var versions = schema["properties"]!["formatVersion"]!["enum"]!.AsArray().Select(v => (int)v!).ToList();
        Assert.Equal([2, 3], versions);
        Assert.Contains("plakette-3.schema.json", (string?)schema["$id"], StringComparison.Ordinal);
        Assert.Contains("\"jscript\"", text, StringComparison.Ordinal);
        Assert.Contains("\"brotherQl\"", text, StringComparison.Ordinal);
        foreach (var kind in new[] { "text", "barcode", "textBox", "richText", "arcText", "inverse", "polygon", "symbol", "tracingImage", "group", "table", "rfid", "nfc" })
            Assert.Contains($"\"const\":\"{kind}\"", text, StringComparison.Ordinal);
        Assert.Contains("\"gs1DigitalLinkQr\"", text, StringComparison.Ordinal);
        Assert.Contains("\"default\":\"Text\"", text, StringComparison.Ordinal);

        // Jeder Verweis zeigt auf eine Definition
        var defs = schema["$defs"]!.AsObject();
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, @"""\$ref"":""([^""]+)"""))
        {
            var target = match.Groups[1].Value;
            Assert.StartsWith("#/$defs/", target, StringComparison.Ordinal);
            Assert.True(defs.ContainsKey(target["#/$defs/".Length..]), target);
        }
        Assert.True(defs.ContainsKey("TextItem") && defs.ContainsKey("LabelItem") && defs.ContainsKey("Variable"));
    }

    private static string RepositoryFile(string name, [CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "..", "docs", "schema", name));
}
