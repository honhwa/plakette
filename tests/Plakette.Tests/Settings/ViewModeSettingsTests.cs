// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Settings;

/// <summary>Einfache Ansicht in den Einstellungen: Standard, alte Dateien, Rundlauf, unbrauchbare Werte, Richtlinie.</summary>
public sealed class ViewModeSettingsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string FilePath => _temp.File("einstellungen.json");

    [Fact]
    public void Standard_ist_die_vollstaendige_Ansicht_mit_Abfrage()
    {
        var settings = new PlaketteSettings();

        Assert.Equal(ViewMode.Full, settings.ViewMode);
        Assert.False(settings.HideViewModePrompt);
    }

    [Fact]
    public void Bestehende_Datei_ohne_Eintrag_behaelt_die_vollstaendige_Ansicht()
    {
        File.WriteAllText(FilePath, """{ "Language": "de", "FirstRunDone": true, "ShowGrid": false }""");

        var loaded = SettingsStore.Load(FilePath, out var problem, out var state);

        Assert.Null(problem);
        Assert.Equal(SettingsFileState.Loaded, state);
        Assert.Equal(ViewMode.Full, loaded.ViewMode);
        Assert.False(loaded.HideViewModePrompt);
        Assert.True(loaded.FirstRunDone);
    }

    [Fact]
    public void Rundlauf_mit_Namen_in_der_Datei()
    {
        SettingsStore.Save(new PlaketteSettings { ViewMode = ViewMode.Simple, HideViewModePrompt = true }, FilePath);

        var text = File.ReadAllText(FilePath);
        var loaded = SettingsStore.Load(FilePath, out var problem);

        Assert.Contains("\"ViewMode\": \"Simple\"", text, StringComparison.Ordinal);
        Assert.Null(problem);
        Assert.Equal(ViewMode.Simple, loaded.ViewMode);
        Assert.True(loaded.HideViewModePrompt);
    }

    [Fact]
    public void Unbrauchbarer_Wert_gilt_als_vollstaendige_Ansicht()
    {
        File.WriteAllText(FilePath, """{ "ViewMode": "Kompliziert" }""");
        var named = SettingsStore.Load(FilePath, out var problem, out var state);
        Assert.Equal(ViewMode.Full, named.ViewMode);
        Assert.Equal(SettingsFileState.Repaired, state);
        Assert.NotNull(problem);

        File.WriteAllText(FilePath, """{ "ViewMode": 7 }""");
        Assert.Equal(ViewMode.Full, SettingsStore.Load(FilePath).ViewMode);
    }

    [Fact]
    public void Richtlinie_mit_Kurznamen_legt_die_Ansicht_fest()
    {
        var policy = JsonNode.Parse("""{ "ui.viewMode": "Simple", "ui.hideViewModePrompt": true }""")!.AsObject();
        var layers = SettingsLayers.Load([], [new FixedSettingsSource("HKLM", policy)]);

        var effective = layers.ApplyPolicies(new PlaketteSettings());

        Assert.True(layers.IsLocked(nameof(PlaketteSettings.ViewMode)));
        Assert.True(layers.IsLocked(nameof(PlaketteSettings.HideViewModePrompt)));
        Assert.Equal(ViewMode.Simple, effective.ViewMode);
        Assert.True(effective.HideViewModePrompt);
    }
}
