// SPDX-License-Identifier: MIT
using Avalonia.Input;
using Avalonia.Interactivity;
using Plakette.Core.Library;

namespace Plakette.UI;

/// <summary>
/// B14 im Hauptfenster: In der Betriebsart „nur drucken“ (Druckstation) fehlt der Designer in der Navigation, wer
/// dorthin will, landet auf der Seite Drucken; Strg+Umschalt+F12 öffnet die versteckte Entwickler-Konsole (UI-933).
/// </summary>
public partial class MainWindow
{
    private void AttachLibrary()
    {
        ApplyOperatorMode();
        _state.SettingsChanged += OnOperatorSettings;
        Closed += (_, _) => _state.SettingsChanged -= OnOperatorSettings;
        NavDesigner.IsCheckedChanged += (_, _) =>
        {
            // Nach dem Wechsel der Navigation: zurück zur Seite Drucken, solange der Designer ausgeblendet ist
            if (NavDesigner.IsChecked == true && !OperatorRules.ShowsDesigner(_state.OperatorMode)) NavPrint.IsChecked = true;
        };
        AddHandler(KeyDownEvent, OnLibraryKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnOperatorSettings(Core.Settings.PlaketteSettings old, Core.Settings.PlaketteSettings now)
    {
        if (old.OperatorMode != now.OperatorMode) ApplyOperatorMode();
    }

    /// <summary>Navigation passend zur Betriebsart.</summary>
    private void ApplyOperatorMode()
    {
        bool designer = OperatorRules.ShowsDesigner(_state.OperatorMode);
        NavDesigner.IsVisible = designer;
        if (!designer && NavDesigner.IsChecked == true) NavPrint.IsChecked = true;
    }

    private void OnLibraryKeyDown(object? sender, KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key != Key.F12 || e.KeyModifiers != (primary | KeyModifiers.Shift)) return;
        e.Handled = true;
        Ui.Run(_state, () => Library.LibraryDialogs.ShowConsoleAsync(this, _state), Core.Resources.LibraryStrings.Library_Console_Title);
    }
}
