// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Ai;
using Plakette.Core.Automation;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.Security;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Ai;

/// <summary>
/// C9 Abnahme 4: <c>ai.enabled=false</c> → jedes Werkzeug <c>ai.disabled</c>; die Betriebsarten ReadOnly, NoSave und PrintOnly
/// nach §6.6; Einstellungen und Richtlinien wirken beim nächsten Aufruf ohne Neustart.
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class McpPolicyTests
{
    [Fact]
    public async Task Ohne_ai_enabled_antwortet_jedes_Werkzeug_ai_disabled()
    {
        await using var host = await McpTestHost.StartAsync();
        host.WriteSettings(host.Default() with { AiEnabled = false });
        foreach (var tool in await host.Client.ListToolsAsync())
        {
            var error = await host.FailAsync(tool.Name, new { });
            Assert.Equal(AutomationCodes.Disabled, (string?)error["code"]);
            Assert.Equal(AutomationStrings.Automation_Disabled, (string?)error["message"]);
        }
        // Ressourcen und Prompts ebenso
        await Assert.ThrowsAnyAsync<ModelContextProtocol.McpException>(() => host.Client.ReadResourceAsync("plakette://schema/file").AsTask());
        var arguments = new Dictionary<string, object?> { ["pfad"] = "etikett.plakette" };
        var prompt = await Assert.ThrowsAnyAsync<ModelContextProtocol.McpException>(() => host.Client.GetPromptAsync("etikett_pruefen", arguments).AsTask());
        Assert.Contains(AutomationStrings.Automation_Disabled, prompt.Message, StringComparison.Ordinal);
        Assert.All(host.LogLines(), l => Assert.Equal(AutomationCodes.Disabled, (string?)l["code"]));
        // Wieder eingeschaltet: ohne Neustart
        host.WriteSettings(host.Default());
        Assert.NotEmpty((await host.Client.GetPromptAsync("etikett_pruefen", arguments)).Messages);
    }

    [Theory]
    [InlineData(OperatorMode.ReadOnly)]
    [InlineData(OperatorMode.PrintOnly)]
    public async Task Bearbeiten_des_Etiketts_der_App_prueft_die_Betriebsart_vor_der_App(OperatorMode mode)
    {
        var live = new RecordingLiveDocuments();
        await using var host = await McpTestHost.StartAsync(live: live);
        host.WriteSettings(host.Default() with { AiLive = true, OperatorMode = mode });
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_edit", Edit("live")))["code"]);
        Assert.Equal(0, live.Applied);
        // Mit einer Betriebsart, die Bearbeiten erlaubt, erreicht der Aufruf die App
        host.WriteSettings(host.Default() with { AiLive = true });
        Assert.Equal(7, (int)(await host.OkAsync("label_edit", Edit("live")))["revision"]!);
        Assert.Equal(1, live.Applied);
        // Ohne ai.enabled bzw. ai.live gar nicht
        host.WriteSettings(host.Default() with { AiLive = false });
        Assert.Equal(AutomationCodes.LiveDisabled, (string?)(await host.FailAsync("label_edit", Edit("live")))["code"]);
        Assert.Equal(1, live.Applied);
    }

    /// <summary>Attrappe der Live-Verbindung: zählt, wie oft Operationen die App erreichen.</summary>
    private sealed class RecordingLiveDocuments : ILiveDocuments
    {
        private int _applied;

        /// <summary>Anzahl der Aufrufe von <see cref="ApplyAsync"/>.</summary>
        public int Applied => Volatile.Read(ref _applied);

        public JsonArray Instances() => [];

        public Task<LiveSnapshot> SnapshotAsync(string reference, AutomationPolicy policy, CancellationToken cancellationToken) =>
            Task.FromResult(new LiveSnapshot(C8Documents.Simple(), 7, "1"));

        public Task<OperationResult> ApplyAsync(string reference, JsonNode operations, AutomationPolicy policy, int? expectedRevision, string? description,
            bool dryRun, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _applied);
            return Task.FromResult(new OperationResult(7, ["c9live1"], [], [], new IssueDiff([], [], 0), dryRun));
        }
    }

    [Fact]
    public async Task Richtlinie_ai_enabled_und_Aenderungen_wirken_beim_naechsten_Aufruf()
    {
        await using var host = await McpTestHost.StartAsync();
        await host.OkAsync("plakette_status");

        // Richtlinie der Organisation (Registry/policies.json) mit Kurznamen
        host.Layers = SettingsLayers.Load([], [new FixedSettingsSource("HKLM", JsonNode.Parse("""{ "ai.enabled": false }""")!.AsObject())]);
        Assert.Equal(AutomationCodes.Disabled, (string?)(await host.FailAsync("plakette_status"))["code"]);
        host.Layers = SettingsLayers.Empty;
        var status = await host.OkAsync("plakette_status");
        Assert.NotEqual("policy", (string?)status["settings"]![0]!["origin"]);

        // Einstellung des Benutzers zur Laufzeit
        host.WriteSettings(host.Default() with { AiReadData = true });
        status = await host.OkAsync("plakette_status");
        var readData = status["settings"]!.AsArray().Single(s => (string?)s!["key"] == "ai.readData")!;
        Assert.True((bool)readData["value"]!);
        Assert.Equal("user", (string?)readData["origin"]);
        host.WriteSettings(host.Default() with { AiEnabled = false });
        Assert.Equal(AutomationCodes.Disabled, (string?)(await host.FailAsync("schema_get"))["code"]);
        host.WriteSettings(host.Default());
        await host.OkAsync("schema_get");
    }

    [Fact]
    public async Task Betriebsart_nur_lesen_erlaubt_Lesen_Vorschau_und_Export_als_ZPL_und_PDF()
    {
        await using var host = await McpTestHost.StartAsync();
        var file = Path.Combine(host.Output, "vorlage.plakette");
        LabelFile.Save(C8Documents.Simple(), file);
        host.WriteSettings(host.Default() with { OperatorMode = OperatorMode.ReadOnly });

        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_new", new { widthMm = 50, heightMm = 30 }))["code"]);
        var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;
        await host.OkAsync("label_get", new { document });
        await host.OkAsync("label_check", new { document });
        Assert.True((await host.CallAsync("label_preview", new { document })).IsError != true);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_edit", Edit(document)))["code"]);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_undo", new { document }))["code"]);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_save", new { document, path = Path.Combine(host.Output, "kopie.plakette") }))["code"]);
        await host.OkAsync("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "a.pdf") });
        await host.OkAsync("label_export", new { document, format = "zpl", outputPath = Path.Combine(host.Output, "a.zpl") });
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_export", new { document, format = "png", outputPath = Path.Combine(host.Output, "a.png") }))["code"]);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_export", new { document, format = "svg", outputPath = Path.Combine(host.Output, "a.svg") }))["code"]);
    }

    [Fact]
    public async Task Betriebsart_ohne_Speichern_bearbeitet_nur_im_Speicher()
    {
        await using var host = await McpTestHost.StartAsync();
        host.WriteSettings(host.Default() with { OperatorMode = OperatorMode.NoSave });
        var document = await host.NewLabelAsync();
        await host.OkAsync("label_edit", Edit(document));
        await host.OkAsync("label_undo", new { document });
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_save", new { document, path = Path.Combine(host.Output, "x.plakette") }))["code"]);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "x.pdf") }))["code"]);
        Assert.Empty(Directory.GetFiles(host.Output));
    }

    [Fact]
    public async Task Betriebsart_nur_drucken_bearbeitet_nicht()
    {
        await using var host = await McpTestHost.StartAsync();
        var file = Path.Combine(host.Output, "vorlage.plakette");
        LabelFile.Save(C8Documents.Simple(), file);
        host.WriteSettings(host.Default() with { OperatorMode = OperatorMode.PrintOnly });
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_new", new { widthMm = 50, heightMm = 30 }))["code"]);
        var document = (string)(await host.OkAsync("label_open", new { path = file }))["document"]!;
        Assert.True((await host.CallAsync("label_preview", new { document })).IsError != true);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_edit", Edit(document)))["code"]);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_save", new { document, path = Path.Combine(host.Output, "x.plakette") }))["code"]);
        Assert.Equal(AutomationCodes.Mode, (string?)(await host.FailAsync("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "x.pdf") }))["code"]);
    }

    [Fact]
    public async Task Ohne_ai_allowWrite_kein_Speichern_und_kein_Export_ohne_ai_readData_keine_Datensaetze()
    {
        await using var host = await McpTestHost.StartAsync();
        host.WriteSettings(host.Default() with { AiAllowWrite = false });
        var document = await host.NewLabelAsync();
        Assert.Equal(AutomationCodes.WriteDisabled, (string?)(await host.FailAsync("label_save", new { document, path = Path.Combine(host.Output, "x.plakette") }))["code"]);
        Assert.Equal(AutomationCodes.WriteDisabled, (string?)(await host.FailAsync("label_export", new { document, format = "pdf", outputPath = Path.Combine(host.Output, "x.pdf") }))["code"]);
        Assert.Equal(AutomationCodes.DataDisabled, (string?)(await host.FailAsync("label_preview", new { document, record = 1 }))["code"]);
        Assert.Equal(AutomationCodes.DataDisabled, (string?)(await host.FailAsync("data_resolve", new { document, record = 1 }))["code"]);
    }

    [Fact]
    public async Task Abgeschaltete_Funktionen_lehnen_Bearbeiten_und_Oeffnen_ab()
    {
        await using var host = await McpTestHost.StartAsync();
        var file = Path.Combine(host.Output, "vorlage.plakette");
        LabelFile.Save(C8Documents.Simple(), file);
        host.WriteSettings(host.Default() with { DisabledFeatures = ["object.barcode"] });
        Assert.Equal(AutomationCodes.OperationFeatureDisabled, (string?)(await host.FailAsync("label_open", new { path = file }))["code"]);
        var document = await host.NewLabelAsync();
        var error = await host.FailAsync("label_edit", new JsonObject
        {
            ["document"] = document,
            ["operations"] = JsonNode.Parse("""[{"op": "add", "item": {"type": "barcode", "x": 1, "y": 1, "content": "1"}}]"""),
        });
        Assert.Equal(AutomationCodes.OperationFeatureDisabled, (string?)error["code"]);
    }

    private static JsonObject Edit(string document) => new()
    {
        ["document"] = document,
        ["operations"] = JsonNode.Parse("""[{"op": "add", "item": {"type": "text", "x": 1, "y": 1, "content": "A"}}]"""),
    };
}
