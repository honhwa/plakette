// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Plakette.Core.Data;
using Plakette.Core.Production;
using Plakette.Core.Settings;

namespace Plakette.Services.Production;

/// <summary>
/// Produktion in der laufenden App (B19): setzt den <see cref="ProductionMonitor"/> aus den Einstellungen (Protokoll,
/// Freigabesperre, Nur-lesen) und betreibt die eingeschalteten Hotfolder und die lokale Druck-API, solange Plakette offen ist.
/// Ändern sich die Einstellungen, wird nur neu gestartet, was sich geändert hat.
/// </summary>
internal sealed class ProductionHost : IAsyncDisposable
{
    private readonly Func<PlaketteSettings> _settings;
    private readonly Func<Core.Platform.IPlatform> _platform;
    private readonly bool _readOnlyStart;
    private readonly bool _monitorOnly;
    private readonly List<Hotfolder> _hotfolders = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ProductionSettings? _applied;
    private PrintApiServer? _api;

    /// <summary>
    /// Mit den geltenden Einstellungen und der Plattform; <paramref name="readOnlyStart"/> = gestartet mit <c>--nur-lesen</c>,
    /// <paramref name="monitorOnly"/> = nur Protokoll, Freigabesperre und Nur-lesen, ohne Hotfolder und Druck-API (Spezifikation
    /// 0.3 §7 C19: <c>--nur-formular</c> läuft neben dem Plakette, das sie betreibt).
    /// </summary>
    public ProductionHost(Func<PlaketteSettings> settings, Func<Core.Platform.IPlatform> platform, bool readOnlyStart, bool monitorOnly = false)
    {
        _settings = settings;
        _platform = platform;
        _readOnlyStart = readOnlyStart;
        _monitorOnly = monitorOnly;
    }

    /// <summary>Die laufenden bzw. eingerichteten Hotfolder.</summary>
    public IReadOnlyList<Hotfolder> Hotfolders => _hotfolders;

    /// <summary>Die Druck-API, wenn sie läuft.</summary>
    public PrintApiServer? Api => _api;

    /// <summary>Warum die Druck-API nicht läuft (übersetzt); null = läuft oder ist aus.</summary>
    public string? ApiProblem { get; private set; }

    /// <summary>Gestartet mit <c>--nur-lesen</c>.</summary>
    public bool ReadOnlyStart => _readOnlyStart;

    /// <summary>Nur Protokoll, Freigabesperre und Nur-lesen, ohne Hotfolder und Druck-API (C19, nur das Formular).</summary>
    public bool MonitorOnly => _monitorOnly;

    /// <summary>Hotfolder oder Druck-API haben sich geändert (aus einem Hintergrund-Thread möglich).</summary>
    public event Action? Changed;

    /// <summary>Wendet die Einstellungen an: Monitor, Hotfolder, Druck-API.</summary>
    public async Task ApplyAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ApplyCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke();
    }

    private async Task ApplyCoreAsync()
    {
        var settings = _settings();
        var production = ProductionSettings.Normalize(settings.Production);
        // Zusammenführung B14/B19: ein Nur-lesen-Modus – Startangabe --nur-lesen oder Betriebsart „Nur lesen“
        if (_readOnlyStart || settings.OperatorMode == Core.Library.OperatorMode.ReadOnly) production = production with { ReadOnly = true };
        // SEC-008: Vertrauensanker der Freigaben nur aus der Richtlinie
        production = production.WithPolicyKeys(Services.Options.SystemSettings.Layers);
        ProductionMonitor.Use(new ProductionMonitor(production, SystemClock.Instance));
        var old = _applied;
        _applied = production;
        if (_monitorOnly) return;

        if (old is null || !SameHotfolders(old.Hotfolders, production.Hotfolders))
        {
            foreach (var hotfolder in _hotfolders)
            {
                hotfolder.StatusChanged -= OnStatus;
                await hotfolder.StopAsync().ConfigureAwait(false);
            }
            _hotfolders.Clear();
            foreach (var definition in production.Hotfolders.Where(h => h.Enabled && h.Folder.Length > 0))
            {
                var hotfolder = new Hotfolder(definition, _settings, SystemClock.Instance, _platform);
                hotfolder.StatusChanged += OnStatus;
                _hotfolders.Add(hotfolder);
                hotfolder.Start();
            }
        }

        if (old is null || !Equals(old.Api, production.Api))
        {
            if (_api is not null) await _api.StopAsync().ConfigureAwait(false);
            _api = null;
            ApiProblem = null;
            if (production.Api.Enabled)
            {
                var server = new PrintApiServer(new PrintApiOptions
                {
                    Api = production.Api,
                    Settings = _settings,
                    Platform = _platform,
                    Version = AppInfo.Version,
                });
                try
                {
                    server.Start();
                    _api = server;
                }
                catch (ProductionException ex)
                {
                    ApiProblem = ex.Message;
                    Trace.TraceWarning($"Plakette: Druck-API nicht gestartet: {ex.Message}");
                }
            }
        }
    }

    /// <summary>Beendet Hotfolder und Druck-API und nimmt den Monitor zurück.</summary>
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        foreach (var hotfolder in _hotfolders)
        {
            hotfolder.StatusChanged -= OnStatus;
            await hotfolder.StopAsync().ConfigureAwait(false);
        }
        _hotfolders.Clear();
        if (_api is not null) await _api.StopAsync().ConfigureAwait(false);
        _api = null;
        ProductionMonitor.Use(null);
    }

    private void OnStatus(HotfolderStatus status) => Changed?.Invoke();

    private static bool SameHotfolders(IReadOnlyList<HotfolderDefinition> a, IReadOnlyList<HotfolderDefinition> b) =>
        System.Text.Json.JsonSerializer.Serialize(a, ProductionLog.JsonOptions) == System.Text.Json.JsonSerializer.Serialize(b, ProductionLog.JsonOptions);
}
