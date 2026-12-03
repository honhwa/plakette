// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Options;

/// <summary>
/// Das Hauptfenster mit den Optionen (B18): F1 öffnet die Hilfe zum aktuellen Bereich, Strg+, (macOS ⌘,) die
/// Einstellungen, Dateien lassen sich aufs Fenster ziehen, Lage und Größe des Fensters gelten beim nächsten Start wieder
/// (Kapitel 14 DF-596).
/// </summary>
internal static class WindowOptions
{
    /// <summary>Hängt F1, Strg+, Ziehen und Ablegen und das Merken der Fensterlage an <paramref name="window"/>.</summary>
    public static void Attach(MainWindow window, AppState state, bool screenshotMode)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(state);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) => OnKeyDown(window, state, e), RoutingStrategies.Tunnel);
        if (screenshotMode) return;

        DragDrop.SetAllowDrop(window, true);
        window.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DroppedFiles(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None);
        window.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var files = DroppedFiles(e);
            if (files.Count == 0) return;
            e.Handled = true;
            OpenDropped(window, state, files[0]);
        });

        if (!state.IsDemo) RestorePlacement(window, state.Settings.MainWindow);
        // Kleine Bildschirme (z. B. 1024 × 768 bei 150 %): nie größer als der Arbeitsbereich, sonst fehlt rechts die Hälfte
        window.Opened += (_, _) => FitToScreen(window);
        window.Closing += (_, e) =>
        {
            if (!e.Cancel && !state.IsDemo) state.UpdateSettings(s => s with { MainWindow = CurrentPlacement(window, s.MainWindow) });
        };
        window.PositionChanged += (_, _) => RememberNormal(window);
        window.Resized += (_, _) => RememberNormal(window);
    }

    private static void OnKeyDown(MainWindow window, AppState state, KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            var focused = window.FocusManager?.GetFocusedElement() as Visual;
            HelpWindow.Show(window, state, Help.TopicFor(focused, window.CurrentSlug));
        }
        else if (e.Key == Key.OemComma && e.KeyModifiers == primary)
        {
            e.Handled = true;
            window.ShowPage("einstellungen");
        }
    }

    // ================= Ziehen und Ablegen =================

    private static IReadOnlyList<string> DroppedFiles(DragEventArgs e)
    {
        var items = e.DataTransfer.TryGetFiles();
        if (items is null) return [];
        return items.Select(i => i.TryGetLocalPath()).OfType<string>().Where(File.Exists).ToArray();
    }

    /// <summary>Kann Plakette die Datei öffnen (Etikett oder ein installiertes Import-Modul)?</summary>
    internal static bool CanOpen(string path) =>
        LabelFile.IsLabelPath(path) || LabelImport.HasImporterFor(PlaketteModules.Current, path);

    /// <summary>Eine aufs Fenster gezogene Datei: Etikett öffnen (nach Rückfrage), sonst eine Meldung.</summary>
    internal static void OpenDropped(MainWindow window, AppState state, string path)
    {
        if (LabelImport.NeedsMissingModule(PlaketteModules.Current, path))
        {
            // UX-006: Vorlage eines anderen Programms ohne Importmodul – mit dem Hinweis, wie man es bekommt
            state.Report(NoticeKind.Warning, LabelImport.ModuleMissingMessage(path));
            return;
        }
        if (!CanOpen(path))
        {
            state.Report(NoticeKind.Warning, string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Drop_NotLabel, Path.GetFileName(path)));
            return;
        }
        if (AppOptions.StartInNewWindow(state, path)) return;
        window.OpenFromSystem(path);
    }

    /// <summary>Ein Ordner der Optionen als Startort eines Dateidialogs; null, wenn er nicht gesetzt ist oder fehlt.</summary>
    public static async Task<IStorageFolder?> StartFolderAsync(IStorageProvider storage, string folder)
    {
        ArgumentNullException.ThrowIfNull(storage);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
        try { return await storage.TryGetFolderFromPathAsync(folder); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    // ================= Lage des Fensters =================

    private static readonly AttachedProperty<WindowPlacement?> NormalProperty =
        AvaloniaProperty.RegisterAttached<Window, WindowPlacement?>("NormalPlacement", typeof(WindowOptions));

    /// <summary>Stellt Größe und Lage her – nur, wenn die Lage noch auf einem Bildschirm liegt (sonst mittig).</summary>
    internal static void RestorePlacement(Window window, WindowPlacement? placement)
    {
        if (placement is null) return;
        window.Width = Math.Max(window.MinWidth, placement.Width);
        window.Height = Math.Max(window.MinHeight, placement.Height);
        var topLeft = new PixelPoint(placement.X, placement.Y);
        var screens = window.Screens?.All ?? [];
        if (screens.Any(s => s.WorkingArea.Contains(topLeft + new PixelPoint(40, 20))))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = topLeft;
        }
        if (placement.Maximized) window.WindowState = WindowState.Maximized;
        window.SetValue(NormalProperty, placement with { Maximized = false });
    }

    /// <summary>
    /// Verkleinert ein Fenster, das größer als der Arbeitsbereich seines Bildschirms ist (gemerkte Größe von einem
    /// größeren Bildschirm, Vorgabegröße bei hoher Skalierung), und schiebt es ganz auf den Bildschirm.
    /// </summary>
    internal static void FitToScreen(Window window)
    {
        if (window.WindowState != WindowState.Normal) return;
        var screen = window.Screens?.ScreenFromWindow(window) ?? window.Screens?.Primary;
        if (screen is null || screen.Scaling <= 0) return;
        var area = screen.WorkingArea;
        var size = FitSize(window.Width, window.Height, area.Width / screen.Scaling, area.Height / screen.Scaling, window.MinWidth, window.MinHeight);
        if (size.Width < window.Width) window.Width = size.Width;
        if (size.Height < window.Height) window.Height = size.Height;
        // Ganz auf den Bildschirm (Position in Bildschirmpunkten)
        int width = (int)Math.Ceiling(window.Width * screen.Scaling), height = (int)Math.Ceiling(window.Height * screen.Scaling);
        int x = Math.Clamp(window.Position.X, area.X, Math.Max(area.X, area.Right - width));
        int y = Math.Clamp(window.Position.Y, area.Y, Math.Max(area.Y, area.Bottom - height));
        if (x != window.Position.X || y != window.Position.Y) window.Position = new PixelPoint(x, y);
    }

    /// <summary>Größe, die in den Arbeitsbereich passt (nie kleiner als die Mindestgröße des Fensters).</summary>
    internal static Size FitSize(double width, double height, double areaWidth, double areaHeight, double minWidth, double minHeight) =>
        new(Math.Max(minWidth, Math.Min(width, areaWidth)), Math.Max(minHeight, Math.Min(height, areaHeight)));

    private static void RememberNormal(Window window)
    {
        if (window.WindowState != WindowState.Normal || !window.IsVisible) return;
        window.SetValue(NormalProperty, new WindowPlacement
        {
            X = window.Position.X,
            Y = window.Position.Y,
            Width = Math.Round(window.Width),
            Height = Math.Round(window.Height),
        });
    }

    /// <summary>Was beim Schließen gemerkt wird: die letzte normale Lage, dazu ob das Fenster maximiert war.</summary>
    internal static WindowPlacement? CurrentPlacement(Window window, WindowPlacement? previous)
    {
        RememberNormal(window);
        var normal = window.GetValue(NormalProperty) ?? previous;
        if (normal is null) return null;
        return normal with { Maximized = window.WindowState == WindowState.Maximized };
    }
}
