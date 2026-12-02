// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Plakette.Ai;
using Plakette.Core.Automation.Live;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Ai;

/// <summary>
/// Die Anzeige der Live-Verbindung in der Fußleiste (Spezifikation 0.3 §7 C10 Nr. 6 – 7): solange eine KI verbunden ist, steht
/// dort dauerhaft „KI verbunden – {Client}“ mit dem Knopf <b>Trennen</b>. <see cref="Attach"/> hängt sie an das Hauptfenster
/// und startet den <see cref="LiveServer"/> der App, der der Einstellung <c>ai.live</c> (und <c>ai.enabled</c>, Richtlinien)
/// zur Laufzeit folgt; Schließen des Fensters beendet die Verbindung.
/// </summary>
public partial class AiIndicator : UserControl
{
    private static readonly ConditionalWeakTable<Window, AiIndicator> Attached = [];
    private LiveServer? _server;

    /// <summary>Für den XAML-Vorschauer.</summary>
    public AiIndicator() => InitializeComponent();

    /// <summary>Der Server der Live-Verbindung; null in Demo und Screenshots (dort wird nichts angeboten).</summary>
    internal LiveServer? Server => _server;

    /// <summary>Der Text der Anzeige (Tests).</summary>
    internal string Text => StatusText.Text ?? "";

    /// <summary>Der Knopf „Trennen“ (Tests).</summary>
    internal Button Disconnect => DisconnectButton;

    /// <summary>Die Anzeige eines Hauptfensters (Tests); null, wenn keine angehängt ist.</summary>
    internal static AiIndicator? For(Window window) => Attached.TryGetValue(window, out var indicator) ? indicator : null;

    /// <summary>
    /// Hängt die Anzeige als eigene Zeile unter die Meldungen des Hauptfensters und startet – außer in Demo und
    /// Screenshots – den Server der Live-Verbindung für die Einstellungsdatei der App.
    /// </summary>
    internal static AiIndicator Attach(MainWindow window, AppState state, bool screenshotMode)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(state);
        var indicator = new AiIndicator();
        Attached.AddOrUpdate(window, indicator);
        if (window.FindControl<Border>("InfoBar")?.Parent is Grid footer)
        {
            footer.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(indicator, footer.RowDefinitions.Count - 1);
            footer.Children.Add(indicator);
        }
        if (screenshotMode || state.IsDemo || state.SettingsFilePath is not { } settingsPath) return indicator;

        var server = new LiveServer(state, () => window, LiveLocation.For(settingsPath, LiveNative.CurrentUser()));
        indicator._server = server;
        server.ConnectionChanged += indicator.Refresh;
        void OnSettings(PlaketteSettings before, PlaketteSettings now) => server.Update();
        state.SettingsChanged += OnSettings;
        window.Opened += (_, _) => server.Update();
        window.Closed += (_, _) =>
        {
            state.SettingsChanged -= OnSettings;
            server.ConnectionChanged -= indicator.Refresh;
            server.Dispose();
        };
        return indicator;
    }

    /// <summary>Zeigt den Zustand des Servers (verbunden: Anzeige mit Client, sonst unsichtbar).</summary>
    private void Refresh()
    {
        if (_server is { IsConnected: true, ClientName: var client }) Show(client ?? AiStrings.Ai_Client_Unknown);
        else IsVisible = false;
    }

    /// <summary>Zeigt „KI verbunden – {Client}“ (auch für Bilder der Oberfläche ohne Verbindung).</summary>
    internal void Show(string client)
    {
        StatusText.Text = string.Format(CultureInfo.CurrentCulture, LiveStrings.Live_Indicator_Connected, client);
        IsVisible = true;
    }

    private void Disconnect_Click(object? sender, RoutedEventArgs e) => _server?.Disconnect();
}
