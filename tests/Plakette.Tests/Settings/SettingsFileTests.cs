// SPDX-License-Identifier: MIT
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Settings;

/// <summary>Die Einstellungsdatei der laufenden App: kaputte Dateien werden vor dem Überschreiben gesichert.</summary>
public sealed class SettingsFileTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private string FilePath => _temp.File("einstellungen.json");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Fehlende_Datei_wird_beim_ersten_Speichern_angelegt()
    {
        var file = new SettingsFile(FilePath);
        Assert.Equal(SettingsFileState.Missing, file.State);
        Assert.Null(file.Problem);

        var result = file.Save(file.Current with { ShowGrid = false });

        Assert.Equal(SettingsSaveStatus.Saved, result.Status);
        Assert.False(SettingsStore.Load(FilePath).ShowGrid);
        Assert.Equal(SettingsFileState.Loaded, file.State);
    }

    [Fact]
    public void Gleiche_Werte_schreiben_nichts()
    {
        var file = new SettingsFile(FilePath);

        var result = file.Save(new PlaketteSettings());

        Assert.Equal(SettingsSaveStatus.Unchanged, result.Status);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Kaputte_Datei_wird_vor_dem_Speichern_gesichert()
    {
        File.WriteAllText(FilePath, "{ kaputt");
        var file = new SettingsFile(FilePath, () => new DateTime(2026, 11, 27, 10, 30, 0));
        Assert.Equal(SettingsFileState.Broken, file.State);
        Assert.NotNull(file.LoadProblem);

        var result = file.Save(file.Current with { SnapToGrid = false });

        Assert.Equal(SettingsSaveStatus.Saved, result.Status);
        Assert.Contains("einstellungen.json.defekt-20261127-103000", result.Message);
        Assert.Equal("{ kaputt", File.ReadAllText(_temp.File("einstellungen.json.defekt-20261127-103000")));
        Assert.False(SettingsStore.Load(FilePath).SnapToGrid);
        Assert.Null(file.Problem);
    }
}
