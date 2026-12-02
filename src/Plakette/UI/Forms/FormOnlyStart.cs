// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Threading;
using Plakette.Core.Forms;
using Plakette.Core.Resources;

namespace Plakette.UI.Forms;

/// <summary>
/// Spezifikation §7 C19: <c>--nur-formular[=Kennung]</c> zeigt nur das Formular (sonst das Startformular) – kein
/// Hauptfenster, kein Taskleisteneintrag dafür. Das Formularfenster ist das einzige Fenster; schließt es (auch über die
/// Aktion „Formular schließen“), endet Plakette. Ein Fehler beim Start zeigt eine kleine Meldung und endet mit Exitcode 3.
/// Drucker, Werte, Richtlinien, Bedienermodus und Rückfragen gelten wie bei <c>--formular</c>.
/// </summary>
internal static class FormOnlyStart
{
    /// <summary>Exitcode bei einem Fehler (wie die Befehlszeile).</summary>
    public const int ExitError = Cli.CommandLine.ExitError;

    /// <summary>Wohin die Fenster gehen und wie Plakette endet (Desktop-Lebensdauer; Tests ersetzen sie).</summary>
    internal interface IHost
    {
        /// <summary>Das Fenster wird das Hauptfenster der Lebensdauer.</summary>
        void SetMainWindow(Window window);

        /// <summary>Beendet Plakette mit dem Exitcode.</summary>
        void Shutdown(int exitCode);

        /// <summary>Plakette endet nur noch ausdrücklich (nicht schon mit dem letzten Fenster).</summary>
        void ShutdownExplicitly();

        /// <summary>Was beim Ende von Plakette aufgeräumt wird.</summary>
        void OnExit(Action action);
    }

    /// <summary>Ergebnis des Öffnens: das Formularfenster oder die Meldung.</summary>
    /// <param name="Window">Das Formular; null bei einem Fehler.</param>
    /// <param name="Error">Die Meldung; null, wenn das Formular läuft.</param>
    internal sealed record Launch(FormRunnerWindow? Window, string? Error);

    /// <summary>
    /// Der Start aus <c>App</c>: Produktion nur als Monitor (Druckprotokoll, Freigabesperre, Nur-lesen – keine Hotfolder,
    /// keine Druck-API), Aufräumen beim Ende, dann nur das Formular. Kein Hauptfenster, keine Wiederherstellung.
    /// </summary>
    public static void Start(IClassicDesktopStyleApplicationLifetime desktop, AppState state, StartOptions options)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        Start(new DesktopHost(desktop), state, options);
    }

    /// <summary>Wie <see cref="Start(IClassicDesktopStyleApplicationLifetime, AppState, StartOptions)"/> mit eigener Lebensdauer (Tests).</summary>
    internal static void Start(IHost host, AppState state, StartOptions options)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(options);
        state.StartProduction(options.ReadOnly, monitorOnly: true);
        host.OnExit(() => state.StopProductionAsync().GetAwaiter().GetResult());
        host.OnExit(state.Dispose);
        host.ShutdownExplicitly();
        Dispatcher.UIThread.Post(() => _ = GuardedAsync(host, state, options));
    }

    /// <summary>
    /// <see cref="RunAsync"/> mit Absicherung: Geht dabei etwas Unerwartetes schief, endet Plakette mit Exitcode 3 – nie
    /// läuft es ohne Fenster unsichtbar weiter.
    /// </summary>
    internal static async Task<Window?> GuardedAsync(IHost host, AppState state, StartOptions options)
    {
        ArgumentNullException.ThrowIfNull(host);
        try
        {
            return await RunAsync(host, state, options);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Plakette: Nur das Formular ohne Fenster beendet: {ex}");
            host.Shutdown(ExitError);
            return null;
        }
    }

    /// <summary>Öffnet das Formular bzw. die Fehlermeldung und verbindet das Schließen mit dem Ende von Plakette.</summary>
    internal static async Task<Window> RunAsync(IHost host, AppState state, StartOptions options)
    {
        ArgumentNullException.ThrowIfNull(host);
        Launch launch;
        try
        {
            launch = await OpenAsync(state, options);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Plakette: Formular nicht gestartet: {ex}");
            launch = new Launch(null, ex.Message);
        }
        if (launch.Window is not { } window)
        {
            var error = ErrorWindow(launch.Error ?? "");
            error.Closed += (_, _) => host.Shutdown(ExitError);
            host.SetMainWindow(error);
            error.Show();
            return error;
        }
        // Meldungen, die sonst in der Fußleiste des Hauptfensters stünden, als kleine Meldung über dem Formular
        void OnNotice(NoticeKind kind, string text)
        {
            if (kind is NoticeKind.Error or NoticeKind.Warning)
                Dispatcher.UIThread.Post(() => _ = FormUi.MessageAsync(window, "", text, "ok", kind == NoticeKind.Error ? "error" : "warning"));
        }
        state.Notice += OnNotice;
        window.Closed += (_, _) =>
        {
            state.Notice -= OnNotice;
            host.Shutdown(0);
        };
        host.SetMainWindow(window);
        // Schon beim Laden geschlossen (Aktion „Formular schließen“ im Ereignis „geladen“): Plakette endet
        if (!window.IsVisible)
        {
            state.Notice -= OnNotice;
            host.Shutdown(0);
            return window;
        }
        if (state.StartupProblem is { } problem) OnNotice(NoticeKind.Warning, problem);
        return window;
    }

    /// <summary>
    /// Prüft die Angaben und öffnet das Formular in einem eigenen Fenster (ohne Besitzer). Fehler: keine Datei, Datei fehlt
    /// oder ist unlesbar, abgeschaltete Funktion, kein Formular, unbekannte Kennung bzw. fehlendes Startformular.
    /// </summary>
    internal static async Task<Launch> OpenAsync(AppState state, StartOptions options)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(options);
        if (options.FilePath is not { } path) return new Launch(null, FormStrings.Form_FormOnly_NoFile);
        if (state.OpenForFormOnly(path) is { } problem) return new Launch(null, problem);
        var document = state.Document;
        string file = Path.GetFileName(state.DocumentPath ?? path);
        if (document.Forms.Count == 0) return new Launch(null, string.Format(CultureInfo.CurrentCulture, FormStrings.Form_FormOnly_NoForm, file));
        string? id = options.FormOnly is { Length: > 0 } given ? given.Trim() : null;
        string? wanted = id ?? document.StartFormId;
        // §7 C19: ohne Kennung und ohne Startformular kein beliebiges Formular, sondern eine Meldung (anders als --run-form)
        if (wanted is null) return new Launch(null, string.Format(CultureInfo.CurrentCulture, FormStrings.Form_FormOnly_NoStartForm, file));
        if (!document.Forms.Any(f => f is not null && string.Equals(f.Id, wanted, StringComparison.OrdinalIgnoreCase)))
            return new Launch(null, string.Format(CultureInfo.CurrentCulture, FormStrings.Form_FormOnly_UnknownForm, file, wanted));
        FormRunnerWindow window;
        try
        {
            window = await FormRunnerWindow.OpenAsync(null, state, document, state.DocumentPath, id, FormStart.Presets(options), debug: false);
        }
        catch (FormActionException ex)
        {
            return new Launch(null, ex.Message);
        }
        window.Icon = AppIcon();
        window.ShowInTaskbar = true;
        return new Launch(window, null);
    }

    /// <summary>Das Plakette-Symbol fürs Fenster; null, wenn es nicht geladen werden kann.</summary>
    internal static WindowIcon? AppIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Plakette/Assets/plakette.ico"));
            return new WindowIcon(stream);
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Die kleine Meldung, wenn das Formular nicht starten kann (einziges Fenster, OK beendet).</summary>
    internal static Window ErrorWindow(string message)
    {
        var window = new Window
        {
            Title = FormStrings.Form_FormOnly_ErrorTitle,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            CanMinimize = false,
            CanMaximize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Icon = AppIcon(),
        };
        window.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        window.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");
        var symbol = new TextBlock { Text = "", FontSize = 22, Margin = new Thickness(0, 2, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        symbol.Classes.Add("icon");
        symbol.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        var heading = FormUi.Text(FormStrings.Form_FormOnly_ErrorHeading, "bodyStrong");
        var text = FormUi.Text(message);
        text.Name = "FormOnlyError";
        text.Margin = new Thickness(0, 6, 0, 0);
        var texts = new StackPanel();
        texts.Children.Add(heading);
        texts.Children.Add(text);
        Grid.SetColumn(texts, 1);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        body.Children.Add(symbol);
        body.Children.Add(texts);
        var ok = new Button { Content = FormStrings.Form_Ui_Answer_ok, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        ok.Name = "FormOnlyClose";
        ok.Classes.Add("accent");
        AutomationProperties.SetName(ok, FormStrings.Form_Ui_Answer_ok);
        ok.Click += (_, _) => window.Close();
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(body);
        root.Children.Add(ok);
        window.Content = root;
        window.Opened += (_, _) => ok.Focus();
        return window;
    }

    private sealed class DesktopHost(IClassicDesktopStyleApplicationLifetime desktop) : IHost
    {
        public void SetMainWindow(Window window) => desktop.MainWindow = window;

        public void Shutdown(int exitCode) => desktop.Shutdown(exitCode);

        public void ShutdownExplicitly() => desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        public void OnExit(Action action) => desktop.Exit += (_, _) => action();
    }
}
