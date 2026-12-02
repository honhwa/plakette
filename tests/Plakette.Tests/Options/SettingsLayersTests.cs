// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Options;

/// <summary>B18: Ebenen der Einstellungen – Vorgaben des Rechners, Datei des Benutzers, Richtlinien (Kapitel 14 DF-600/601, IC-346, IC-588).</summary>
public sealed class SettingsLayersTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static FixedSettingsSource Source(string name, string json) => new(name, JsonNode.Parse(json)!.AsObject());

    [Fact]
    public void Ohne_Quellen_gelten_die_eingebauten_Standardwerte()
    {
        var layers = SettingsLayers.Load([], []);

        Assert.True(SettingsStore.SameValues(new PlaketteSettings(), layers.Defaults));
        Assert.False(layers.HasPolicies);
        Assert.Empty(layers.Problems);
    }

    [Fact]
    public void Vorgaben_gelten_wo_die_Datei_des_Benutzers_nichts_sagt()
    {
        var layers = SettingsLayers.Load([Source("vendor", """{ "Language": "fr", "Unit": "Inch" }"""), Source("machine", """{ "Language": "de" }""")], []);
        var path = _temp.File("einstellungen.json");
        File.WriteAllText(path, """{ "Unit": "Millimeter" }""");

        var file = new SettingsFile(path, layers.Defaults);

        // Spätere Vorgabe überschreibt frühere, der Benutzerwert hat Vorrang vor jeder Vorgabe (DF-601)
        Assert.Equal("de", file.Current.Language);
        Assert.Equal(MeasureUnit.Millimeter, file.Current.Unit);
        Assert.Equal(SettingOrigin.MachineDefault, layers.OriginOf(nameof(PlaketteSettings.Language), inUserFile: false));
        Assert.Equal(SettingOrigin.User, layers.OriginOf(nameof(PlaketteSettings.Unit), inUserFile: true));
        Assert.Equal(SettingOrigin.BuiltIn, layers.OriginOf(nameof(PlaketteSettings.GridMm), inUserFile: false));
    }

    [Fact]
    public void Fehlt_die_Datei_gelten_die_Vorgaben_auch_beim_Laden_ohne_SettingsFile()
    {
        var layers = SettingsLayers.Load([Source("machine", """{ "CheckForUpdates": true, "GridMm": 2 }""")], []);

        var settings = SettingsStore.Load(_temp.File("fehlt.json"), out _, out var state, layers.Defaults);

        Assert.Equal(SettingsFileState.Missing, state);
        Assert.True(settings.CheckForUpdates);
        Assert.Equal(2, settings.GridMm);
    }

    [Fact]
    public void Richtlinie_hat_Vorrang_und_die_erste_Quelle_gewinnt()
    {
        var layers = SettingsLayers.Load([], [Source("HKLM", """{ "CheckForUpdates": false, "Language": "de" }"""), Source("HKCU", """{ "Language": "fr", "Unit": "Inch" }""")]);
        var user = new PlaketteSettings { CheckForUpdates = true, Language = "es" };

        var effective = layers.ApplyPolicies(user);

        Assert.False(effective.CheckForUpdates);
        Assert.Equal("de", effective.Language);
        Assert.Equal(MeasureUnit.Inch, effective.Unit);
        Assert.True(layers.IsLocked(nameof(PlaketteSettings.Language)));
        Assert.False(layers.IsLocked(nameof(PlaketteSettings.GridMm)));
        Assert.Equal(SettingOrigin.Policy, layers.OriginOf(nameof(PlaketteSettings.Unit), inUserFile: true));
        Assert.Equal(["HKLM", "HKCU"], layers.PolicySources);
    }

    [Fact]
    public void In_die_Datei_kommt_bei_Richtlinien_der_eigene_Wert_des_Benutzers()
    {
        var layers = SettingsLayers.Load([], [Source("policy", """{ "Language": "de" }""")]);
        var user = new PlaketteSettings { Language = "fr", GridMm = 1 };
        var effective = layers.ApplyPolicies(user) with { GridMm = 3 };

        var toSave = layers.UserPart(effective, user);

        Assert.Equal("fr", toSave.Language);
        Assert.Equal(3, toSave.GridMm);
    }

    [Fact]
    public void Kurznamen_unbekannte_und_unbrauchbare_Werte_werden_gemeldet()
    {
        var layers = SettingsLayers.Load(
            [Source("defaults", """{ "gridmm": "breit", "Bogus": 1, "$comment": "egal" }""")],
            [Source("policy", """{ "devices.allowStore": false, "updates.check": false, "features.disabled": ["object.rfid"] }""")]);

        var effective = layers.ApplyPolicies(new PlaketteSettings());

        Assert.False(effective.AllowStoreInPrinter);
        Assert.False(effective.CheckForUpdates);
        Assert.Equal(["object.rfid"], effective.DisabledFeatures);
        Assert.Equal(1.0, layers.Defaults.GridMm);
        Assert.Equal(2, layers.Problems.Count);
        Assert.Contains(layers.Problems, p => p.Contains("Bogus", StringComparison.Ordinal));
        Assert.DoesNotContain(layers.Problems, p => p.Contains("comment", StringComparison.Ordinal));
    }

    [Fact]
    public void Kaputte_und_fehlende_Dateien_halten_den_Start_nicht_auf()
    {
        var broken = _temp.File("policies.json");
        File.WriteAllText(broken, "{ kein json");

        var layers = SettingsLayers.Load([new JsonFileSettingsSource(_temp.File("fehlt.json"))], [new JsonFileSettingsSource(broken)]);

        Assert.False(layers.HasPolicies);
        Assert.Empty(layers.DefaultSources);
        Assert.Single(layers.Problems);
    }

    [Fact]
    public void Datei_mit_Kommentaren_und_BOM_wird_gelesen()
    {
        var path = _temp.File("defaults.json");
        File.WriteAllText(path, "{ // Kommentar" + Environment.NewLine + " \"Language\": \"de\", }", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var layers = SettingsLayers.Load([new JsonFileSettingsSource(path)], []);

        Assert.Equal("de", layers.Defaults.Language);
        Assert.Equal([path], layers.DefaultSources);
    }

    [Fact]
    public void Eine_werfende_Quelle_wird_als_Problem_ohne_Inhalt_gemeldet()
    {
        var layers = SettingsLayers.Load([new ThrowingSource()], []);

        Assert.Single(layers.Problems);
        Assert.DoesNotContain("geheim", layers.Problems[0], StringComparison.Ordinal);
    }

    private sealed class ThrowingSource : ISettingsSource
    {
        public string Name => "kaputt";

        public JsonObject? Read(out string? problem) => throw new InvalidOperationException("geheim");
    }
}
