// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Plakette.Core.Format;
using Plakette.Core.Production;
using Plakette.Services.Production;

namespace Plakette;

// B19: Produktion in der App – Monitor, Hotfolder, Druck-API, Änderungsprotokoll beim Speichern
internal sealed partial class AppState
{
    /// <summary>Hotfolder und Druck-API dieser App; null = nicht gestartet (Demo, Tests ohne Produktion).</summary>
    internal ProductionHost? Production { get; private set; }

    /// <summary>
    /// Startet die Produktion (App-Start): Monitor aus den Einstellungen, Hotfolder und Druck-API; folgt danach jeder
    /// Änderung der Einstellungen. Endet mit <see cref="StopProductionAsync"/>. <paramref name="monitorOnly"/>: ohne Hotfolder
    /// und Druck-API (C19, nur das Formular).
    /// </summary>
    internal void StartProduction(bool readOnly, bool monitorOnly = false)
    {
        if (Production is not null) return;
        var host = new ProductionHost(() => Settings, Platform, readOnly, monitorOnly);
        Production = host;
        SettingsChanged += OnProductionSettingsChanged;
        _ = Run(host.ApplyAsync);
    }

    /// <summary>Beendet Hotfolder und Druck-API (Schließen der App).</summary>
    internal async Task StopProductionAsync()
    {
        if (Production is not { } host) return;
        SettingsChanged -= OnProductionSettingsChanged;
        Production = null;
        await host.DisposeAsync().ConfigureAwait(false);
    }

    private void OnProductionSettingsChanged(Core.Settings.PlaketteSettings before, Core.Settings.PlaketteSettings after)
    {
        if (Production is not { } host) return;
        // Drucker und übrige Einstellungen liest die Produktion je Auftrag neu; neu starten nur bei eigenen Änderungen
        var options = ProductionLog.JsonOptions;
        if (System.Text.Json.JsonSerializer.Serialize(before.Production, options) == System.Text.Json.JsonSerializer.Serialize(after.Production, options)
            && before.OperatorMode == after.OperatorMode) return;
        _ = Run(host.ApplyAsync);
    }

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Plakette: Produktion nicht angewendet: {ex}");
            Report(NoticeKind.Error, ex.Message);
        }
    }

    /// <summary>Die Fassung, die beim Speichern nach <paramref name="path"/> ersetzt wird (für das Änderungsprotokoll); null = neu oder ohne Protokoll.</summary>
    internal static string? ProductionBefore(string path)
    {
        if (ProductionMonitor.Current is not { Settings.LogEnabled: true }) return null;
        try
        {
            return File.Exists(path) ? LabelFile.Serialize(LabelFile.Load(path)) : null;
        }
        catch (LabelFileException)
        {
            return null;
        }
    }

    /// <summary>Hält das Speichern im Änderungsprotokoll fest; ein Problem kommt als Hinweis.</summary>
    internal void ProductionSaved(string path, string? before)
    {
        if (ProductionMonitor.Current is not { } monitor) return;
        try
        {
            if (monitor.RecordSaved(path, Document, before) is { } warning) Report(NoticeKind.Warning, warning);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or IOException)
        {
            Trace.TraceWarning($"Plakette: Speichern nicht ins Änderungsprotokoll geschrieben: {ex.Message}");
        }
    }
}
