// SPDX-License-Identifier: MIT
using Plakette.Core.Settings;
using Plakette.UI.Designer;

namespace Plakette.UI.Options;

/// <summary>
/// Verbindet die Ansichtsoptionen des Designers (B3, <see cref="DesignerViewOptions"/>) mit den gespeicherten
/// Einstellungen (B18): Fangen an Objekten, Objektmarker, Rahmenauswahl, Beschriftung des Werkzeugkastens,
/// Rasterversatz und Druckbereich gelten beim Start aus <c>einstellungen.json</c> und werden beim Ändern gemerkt; Änderungen auf der
/// Seite Einstellungen wirken sofort auf der Fläche.
/// </summary>
internal static class DesignerViewSettings
{
    /// <summary>Überträgt die Einstellungen in die Ansicht und hält beide in Gleichlauf (einmal je Zustand).</summary>
    public static void Attach(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var view = state.View;
        if (view.BoundToSettings) return;
        view.BoundToSettings = true;
        bool syncing = true;
        Apply(view, state.Settings);
        syncing = false;
        state.SettingsChanged += (_, now) =>
        {
            if (syncing) return;
            syncing = true;
            try
            {
                Apply(view, now);
                view.Notify();
            }
            finally { syncing = false; }
        };
        view.Changed += () =>
        {
            if (syncing) return;
            syncing = true;
            try
            {
                state.UpdateSettings(s => Store(s, view));
            }
            finally { syncing = false; }
        };
    }

    /// <summary>Werte der Einstellungen in die Ansicht (ohne Meldung).</summary>
    internal static void Apply(DesignerViewOptions view, PlaketteSettings settings)
    {
        // Fangmodus: „An Objekten“ aus der Einstellung; sonst am Raster, wenn der Fang am Raster an ist
        view.Snap = settings.SnapToObjects ? SnapMode.Objects : settings.SnapToGrid ? SnapMode.Grid : SnapMode.None;
        view.ShowNames = settings.ShowNameMarker;
        view.ShowPrinterElements = settings.ShowPrinterElementMarker;
        view.ShowDataSources = settings.ShowDataSourceMarker;
        view.ShowCounters = settings.ShowCounterMarker;
        view.ShowLocked = settings.ShowLockedMarker;
        view.ShowEvents = settings.ShowEventsMarker;
        view.PartialFrame = settings.RubberBand == RubberBandMode.Touching;
        view.ToolboxLabels = settings.ShowToolboxLabels;
        view.GridOffsetXMm = double.IsFinite(settings.GridOffsetXMm) ? settings.GridOffsetXMm : 0;
        view.GridOffsetYMm = double.IsFinite(settings.GridOffsetYMm) ? settings.GridOffsetYMm : 0;
        view.ShowPrintArea = settings.ShowPrintArea;
    }

    /// <summary>Werte der Ansicht in die Einstellungen.</summary>
    internal static PlaketteSettings Store(PlaketteSettings settings, DesignerViewOptions view) => settings with
    {
        SnapToObjects = view.Snap == SnapMode.Objects,
        SnapToGrid = view.Snap switch { SnapMode.Grid => true, SnapMode.None => false, _ => settings.SnapToGrid },
        ShowNameMarker = view.ShowNames,
        ShowPrinterElementMarker = view.ShowPrinterElements,
        ShowDataSourceMarker = view.ShowDataSources,
        ShowCounterMarker = view.ShowCounters,
        ShowLockedMarker = view.ShowLocked,
        ShowEventsMarker = view.ShowEvents,
        RubberBand = view.PartialFrame ? RubberBandMode.Touching : RubberBandMode.Enclosed,
        ShowToolboxLabels = view.ToolboxLabels,
        GridOffsetXMm = view.GridOffsetXMm,
        GridOffsetYMm = view.GridOffsetYMm,
        ShowPrintArea = view.ShowPrintArea,
    };
}
