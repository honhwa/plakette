// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Format;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Automation;

/// <summary>C8 Abnahme 1: JSON Merge Patch nach RFC 7396 (Testfälle aus Anhang A) und „null = Standard“ im Dateiformat.</summary>
public sealed class MergePatchTests
{
    // RFC 7396, Appendix A „Example Test Cases“: Original, Patch, Ergebnis
    [Theory]
    [InlineData("""{"a":"b"}""", """{"a":"c"}""", """{"a":"c"}""")]
    [InlineData("""{"a":"b"}""", """{"b":"c"}""", """{"a":"b","b":"c"}""")]
    [InlineData("""{"a":"b"}""", """{"a":null}""", """{}""")]
    [InlineData("""{"a":"b","b":"c"}""", """{"a":null}""", """{"b":"c"}""")]
    [InlineData("""{"a":["b"]}""", """{"a":"c"}""", """{"a":"c"}""")]
    [InlineData("""{"a":"c"}""", """{"a":["b"]}""", """{"a":["b"]}""")]
    [InlineData("""{"a":{"b":"c"}}""", """{"a":{"b":"d","c":null}}""", """{"a":{"b":"d"}}""")]
    [InlineData("""{"a":[{"b":"c"}]}""", """{"a":[1]}""", """{"a":[1]}""")]
    [InlineData("""["a","b"]""", """["c","d"]""", """["c","d"]""")]
    [InlineData("""{"a":"b"}""", """["c"]""", """["c"]""")]
    [InlineData("""{"a":"foo"}""", "null", "null")]
    [InlineData("""{"a":"foo"}""", "\"bar\"", "\"bar\"")]
    [InlineData("""{"e":null}""", """{"a":1}""", """{"e":null,"a":1}""")]
    [InlineData("""[1,2]""", """{"a":"b","c":null}""", """{"a":"b"}""")]
    [InlineData("""{}""", """{"a":{"bb":{"ccc":null}}}""", """{"a":{"bb":{}}}""")]
    public void Testfaelle_aus_RFC_7396_Anhang_A(string original, string patch, string expected)
    {
        var target = JsonNode.Parse(original);
        var before = target?.ToJsonString();

        var result = MergePatch.Apply(target, JsonNode.Parse(patch));

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), result), $"{result?.ToJsonString()} ≠ {expected}");
        Assert.Equal(before, target?.ToJsonString()); // das Ziel bleibt unverändert
    }

    [Fact]
    public void Null_setzt_auf_den_Standard_und_die_Eigenschaft_verschwindet_aus_der_Datei()
    {
        var workspace = new AutomationWorkspace();
        var entry = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.New);
        var policy = new AutomationPolicy(new PlaketteSettings());

        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"update","id":"70000001","set":{"fontHeightMm":6,"bold":true}}]"""), policy);
        var text = Assert.IsType<Core.Model.TextItem>(entry.Document.Items[0]);
        Assert.Equal(6, text.FontHeightMm);
        Assert.Contains("\"bold\": true", LabelFile.Serialize(entry.Document), StringComparison.Ordinal);

        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"update","id":"70000001","set":{"fontHeightMm":null,"bold":null}}]"""), policy);
        text = Assert.IsType<Core.Model.TextItem>(entry.Document.Items[0]);
        Assert.Equal(new Core.Model.TextItem().FontHeightMm, text.FontHeightMm);
        Assert.False(text.Bold);
        var file = LabelFile.Serialize(entry.Document);
        Assert.DoesNotContain("\"bold\"", file, StringComparison.Ordinal);
        Assert.DoesNotContain("\"fontHeightMm\"", file, StringComparison.Ordinal);
    }
}
