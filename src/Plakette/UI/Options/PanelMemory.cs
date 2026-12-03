// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Input;

namespace Plakette.UI.Options;

/// <summary>
/// Trenner im Designer (Kapitel 14 UI-004, UI-1147/1148, DF-596): linke Spalte (Objekte, Variablen), rechte Spalte
/// (Eigenschaften) und die Teilung Objekte/Variablen lassen sich ziehen; die Lage steht in
/// <see cref="Core.Settings.PlaketteSettings.Panels"/> und gilt beim nächsten Start wieder.
/// </summary>
internal static class PanelMemory
{
    /// <summary>Schlüssel in <see cref="Core.Settings.PlaketteSettings.Panels"/>.</summary>
    public const string LeftKey = "designer.left", RightKey = "designer.right", SplitKey = "designer.objects";

    /// <summary>Grenzen der Spalten in Bildschirmpunkten.</summary>
    public const double MinLeft = 120, MaxLeft = 480, MinRight = 200, MaxRight = 560;

    /// <summary>
    /// Stellt die gemerkte Lage her, sobald <paramref name="page"/> im Baum hängt, und speichert sie nach jedem Ziehen.
    /// <paramref name="body"/>: Spalten 0 (links) und 4 (rechts); <paramref name="side"/>: Zeilen 0 und 2 (Objekte, Variablen).
    /// </summary>
    public static void Attach(Control page, AppState state, Grid body, Grid side, IEnumerable<GridSplitter> splitters)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(state);
        body.ColumnDefinitions[0].MinWidth = MinLeft;
        body.ColumnDefinitions[0].MaxWidth = MaxLeft;
        body.ColumnDefinitions[4].MinWidth = MinRight;
        body.ColumnDefinitions[4].MaxWidth = MaxRight;
        Restore(state, body, side);
        // Schmales Fenster: Die Spalten geben Platz an die Arbeitsfläche ab (nur Höchstbreite, die gemerkte Breite bleibt)
        body.SizeChanged += (_, e) => FitToWidth(body, e.NewSize.Width);
        foreach (var splitter in splitters)
            splitter.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Save(state, body, side), handledEventsToo: true);
        void OnSettingsChanged(Core.Settings.PlaketteSettings old, Core.Settings.PlaketteSettings now)
        {
            if (!old.Panels.OrderBy(p => p.Key).SequenceEqual(now.Panels.OrderBy(p => p.Key))) Restore(state, body, side);
        }
        // Nur solange die Seite im Baum hängt (der Zustand lebt länger als die Seite)
        page.WhileAttached(() => state.SettingsChanged += OnSettingsChanged, () => state.SettingsChanged -= OnSettingsChanged);
    }

    /// <summary>Unter dieser Breite des Designers (Bildpunkte) werden linke und rechte Spalte schmaler.</summary>
    internal const double NarrowBelow = 600;

    /// <summary>Höchstbreiten der Spalten zur Breite des Designers: darunter anteilig, nie unter den Mindestbreiten.</summary>
    internal static (double Left, double Right) MaxWidths(double width) =>
        width >= NarrowBelow ? (MaxLeft, MaxRight) : (Math.Max(MinLeft, Math.Round(width * 0.24)), Math.Max(MinRight, Math.Round(width * 0.4)));

    private static void FitToWidth(Grid body, double width)
    {
        var (left, right) = MaxWidths(width);
        if (body.ColumnDefinitions[0].MaxWidth != left) body.ColumnDefinitions[0].MaxWidth = left;
        if (body.ColumnDefinitions[4].MaxWidth != right) body.ColumnDefinitions[4].MaxWidth = right;
    }

    /// <summary>Die gemerkte Lage aus den Einstellungen (fehlt ein Wert, bleibt die Vorgabe 160 / 256 / 3:2).</summary>
    internal static void Restore(AppState state, Grid body, Grid side)
    {
        var panels = state.Settings.Panels;
        if (panels.TryGetValue(LeftKey, out var left)) body.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(left, MinLeft, MaxLeft));
        if (panels.TryGetValue(RightKey, out var right)) body.ColumnDefinitions[4].Width = new GridLength(Math.Clamp(right, MinRight, MaxRight));
        if (panels.TryGetValue(SplitKey, out var split))
        {
            var ratio = Math.Clamp(split, 0.1, 0.9);
            side.RowDefinitions[0].Height = new GridLength(ratio, GridUnitType.Star);
            side.RowDefinitions[2].Height = new GridLength(1 - ratio, GridUnitType.Star);
        }
    }

    /// <summary>Speichert die aktuelle Lage (nur, wenn sie sich geändert hat – <see cref="AppState.UpdateSettings"/> vergleicht).</summary>
    internal static void Save(AppState state, Grid body, Grid side)
    {
        double left = body.ColumnDefinitions[0].ActualWidth, right = body.ColumnDefinitions[4].ActualWidth;
        double top = side.RowDefinitions[0].ActualHeight, bottom = side.RowDefinitions[2].ActualHeight;
        if (left <= 0 || right <= 0) return;
        state.UpdateSettings(s =>
        {
            var panels = new Dictionary<string, double>(s.Panels, StringComparer.Ordinal)
            {
                [LeftKey] = Math.Round(left),
                [RightKey] = Math.Round(right),
            };
            if (top + bottom > 0) panels[SplitKey] = Math.Round(top / (top + bottom), 3);
            return s with { Panels = panels };
        });
    }
}
