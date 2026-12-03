// SPDX-License-Identifier: MIT
using Avalonia.Threading;
using Plakette.Core.Data.Databases;
using Plakette.Core.Settings;

namespace Plakette;

/// <summary>
/// Gespeicherte Datenquellen der App (Seite <i>Datenquellen</i>): eigene Datei neben den Einstellungen, Firmenvorgabe und
/// die Dateien der Bibliotheken; in Demo und Screenshots nur im Speicher mit einem Beispiel.
/// </summary>
internal sealed partial class AppState
{
    private SavedDataSources? _dataSources;
    private bool _dataSourcesWatched;

    /// <summary>Die gespeicherten Datenquellen (entstehen beim ersten Zugriff).</summary>
    internal SavedDataSources DataSources
    {
        get
        {
            if (_dataSources is not null) return _dataSources;
            _dataSources = CreateDataSources();
            _dataSources.Changed += OnDataSourcesChanged;
            if (!_dataSourcesWatched)
            {
                _dataSourcesWatched = true;
                SettingsChanged += OnSettingsForDataSources;
            }
            return _dataSources;
        }
    }

    /// <summary>Datenquellen gespeichert, gelöscht oder neu gelesen (auf dem UI-Thread).</summary>
    public event Action? DataSourcesChanged;

    /// <summary>Ordner der Demo (Demo-Drucker, Beispiel-Datenquelle); null außerhalb der Demo.</summary>
    internal string? DemoFolder { get; private init; }

    /// <summary>Datei der Demo-Datenquelle (Tests, Screenshots); null außerhalb der Demo.</summary>
    internal string? DemoDataSourceFile { get; private set; }

    /// <summary>„Etikett aus Datenquelle drucken“: auf der Seite Drucken gleich die Datensätze zur Auswahl zeigen.</summary>
    internal bool ChooseRecordsOnPrint { get; set; }

    /// <summary>Eine gespeicherte Datenquelle soll ins offene Etikett (Designer: Liste der Datenbanken).</summary>
    internal event Action<SavedDataSourceEntry>? UseDataSourceRequested;

    /// <summary>Bittet den Designer, die Datenquelle als Datenbank mit Verweis ins offene Etikett zu nehmen.</summary>
    internal void RequestUseDataSource(SavedDataSourceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        UseDataSourceRequested?.Invoke(entry);
    }

    private SavedDataSources CreateDataSources()
    {
        if (IsDemo || SettingsFilePath is null)
        {
            var demo = new SavedDataSources(null, []);
            if (IsDemo && DemoFolder is { } folder && Demo.DemoData.DataSource(folder, write: !Strict) is { } sample)
            {
                DemoDataSourceFile = sample.Definition.Connection.FilePath;
                demo.Save(sample);
            }
            return demo;
        }
        return SavedDataSources.ForSettings(SettingsFilePath, Settings);
    }

    private void OnSettingsForDataSources(PlaketteSettings old, PlaketteSettings now)
    {
        if (_dataSources is null || IsDemo || SettingsFilePath is null) return;
        if (old.DataSourcesFile == now.DataSourcesFile && old.LibraryFolders.SequenceEqual(now.LibraryFolders, SettingsStore.PathComparer)) return;
        _dataSources.Changed -= OnDataSourcesChanged;
        _dataSources = SavedDataSources.ForSettings(SettingsFilePath, now);
        _dataSources.Changed += OnDataSourcesChanged;
        if (_publishDataSources) SavedDataSources.Use(_dataSources);
        OnDataSourcesChanged();
    }

    private bool _publishDataSources;

    /// <summary>
    /// Die Datenquellen dieser App gelten auch für Formulare, Druck-API und alles, was den Rahmen nicht selbst setzt
    /// (<see cref="SavedDataSources.Current"/>; App beim Start).
    /// </summary>
    internal void PublishDataSources()
    {
        _publishDataSources = true;
        SavedDataSources.Use(DataSources);
    }

    private void OnDataSourcesChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnDataSourcesChanged);
            return;
        }
        // Etiketten, die auf eine Datenquelle verweisen, öffnen sie neu
        Databases.Reload();
        DataSourcesChanged?.Invoke();
    }
}
