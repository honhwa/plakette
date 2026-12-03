// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Devices;
using Plakette.Core.Resources;
using Plakette.UI.Devices;

namespace Plakette.UI.Printers;

/// <summary>Zustand der CUPS-Weboberfläche auf diesem Rechner.</summary>
internal enum CupsWebState
{
    /// <summary>Läuft und zeigt die Seite des Druckers.</summary>
    Reachable,
    /// <summary>CUPS antwortet, die Weboberfläche ist aber ausgeschaltet (Standard unter macOS).</summary>
    Disabled,
    /// <summary>Keine Antwort (CUPS lauscht nicht auf Port 631 oder ist nicht installiert).</summary>
    Unreachable,
}

/// <summary>
/// „Systemeinstellungen des Druckers“ unter macOS und Linux (CUPS): Plakette schickt nie auf die Fehlerseite „Web
/// Interface is Disabled“. Die CUPS-Weboberfläche wird nur geöffnet, wenn sie läuft; sonst zeigt ein eigenes Fenster die
/// Angaben der Warteschlange (Modell, Anschluss, Optionen aus <c>lpoptions</c>) und unter macOS einen Knopf zu
/// Systemeinstellungen › Drucker &amp; Scanner. <c>cupsctl</c> führt Plakette nie aus – das änderte eine Systemeinstellung.
/// </summary>
internal static class SystemPrinterSettings
{
    /// <summary>Port der CUPS-Weboberfläche (nur dieser Rechner).</summary>
    private const string CupsBase = "http://localhost:631/printers/";

    /// <summary>Systemeinstellungen › Drucker &amp; Scanner (macOS 13 und neuer, ältere Versionen öffnen die Systemeinstellungen).</summary>
    internal const string MacPrinterSettings = "x-apple.systempreferences:com.apple.Print-Scanner-Settings.extension";

    /// <summary>Text der CUPS-Seite, wenn die Weboberfläche ausgeschaltet ist (CUPS antwortet trotzdem).</summary>
    private const string DisabledMarker = "Web Interface is Disabled";

    /// <summary>Prüft die Weboberfläche für eine Warteschlange (Tests setzen eine Antwort; nie ein echter Drucker).</summary>
    internal static Func<string, CancellationToken, Task<CupsWebState>> Probe { get; set; } = ProbeAsync;

    /// <summary>Öffnet Systemeinstellungen › Drucker &amp; Scanner; Fehlermeldung oder null (Tests ersetzen es).</summary>
    internal static Func<string?> OpenMacSettings { get; set; } = OpenMacSettingsCore;

    /// <summary>Öffnet die CUPS-Seite der Warteschlange; Fehlermeldung oder null (Tests ersetzen es).</summary>
    internal static Func<Uri, string?> OpenWeb { get; set; } = Services.Shell.OpenLink;

    /// <summary>Zeigt das Fenster (Tests ersetzen es und bekommen das Fenster, ohne dass es aufgeht).</summary>
    internal static Func<Window, Visual, Task> ShowWindow { get; set; } = async (window, owner) =>
    {
        if (TopLevel.GetTopLevel(owner) is Window parent && parent.IsVisible) await window.ShowDialog(parent);
        else window.Show();
    };

    /// <summary>Die Seite der Warteschlange in der CUPS-Weboberfläche.</summary>
    internal static Uri WebLink(string queueName) => new(CupsBase + Uri.EscapeDataString(queueName));

    /// <summary>Beschriftung des Knopfs: mit Treiberdialog (Windows) „Druckereigenschaften“, sonst „Systemeinstellungen des Druckers“.</summary>
    internal static (string Text, string Tip) ButtonText(bool hasDialog) => hasDialog
        ? (DeviceStrings.Device_Ui_DriverProperties, DeviceStrings.Device_Ui_DriverPropertiesTip)
        : (DeviceStrings.Device_Ui_SystemSettings, DeviceStrings.Device_Ui_SystemSettingsTip);

    /// <summary>Was die Antwort der CUPS-Seite bedeutet (Statuscode, Inhalt).</summary>
    internal static CupsWebState Classify(int status, string? body)
    {
        if (body is not null && body.Contains(DisabledMarker, StringComparison.OrdinalIgnoreCase)) return CupsWebState.Disabled;
        return status is >= 200 and < 300 ? CupsWebState.Reachable : CupsWebState.Unreachable;
    }

    /// <summary>Linux mit laufender Weboberfläche: gleich dorthin; sonst (und immer unter macOS) das eigene Fenster.</summary>
    internal static bool OpensWebDirectly(bool mac, CupsWebState web) => !mac && web == CupsWebState.Reachable;

    /// <summary>
    /// Zeigt die Einstellungen einer Warteschlange: unter Linux mit laufender Weboberfläche deren Seite, sonst das eigene
    /// Fenster. Rückgabe: das Fenster (Tests), null wenn die Weboberfläche geöffnet wurde.
    /// </summary>
    public static async Task<Window?> ShowAsync(Visual owner, AppState state, IPrinterDriverSettings? driver, string printerName, string queueName, bool mac)
    {
        ArgumentNullException.ThrowIfNull(state);
        var web = await Probe(queueName, CancellationToken.None);
        if (OpensWebDirectly(mac, web))
        {
            if (OpenWeb(WebLink(queueName)) is { } problem) state.Report(NoticeKind.Warning, problem);
            return null;
        }
        // lpoptions startet ein Programm – nicht auf dem UI-Thread warten
        var (info, options) = await Task.Run(() => (driver?.DriverInfo(queueName), driver?.Options(queueName) ?? []));
        var window = Build(state, printerName, queueName, info, options, web, mac);
        await ShowWindow(window, owner);
        return window;
    }

    /// <summary>Das Fenster mit den Angaben der Warteschlange, Hinweis zur Weboberfläche und den passenden Knöpfen.</summary>
    internal static Window Build(AppState? state, string printerName, string queueName, PrinterDriverInfo? info, IReadOnlyList<DriverOption> options,
        CupsWebState web, bool mac)
    {
        var window = new Window
        {
            Title = DeviceUi.Format(DeviceStrings.Device_Sys_Title, printerName),
            Width = 520,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 640,
            CanMinimize = false,
            CanMaximize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.SetResource(TemplatedControl.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResource(TemplatedControl.FontFamilyProperty, "UiFont");
        window.SetResource(TemplatedControl.ForegroundProperty, "TextFillColorPrimaryBrush");

        var body = new StackPanel { Spacing = 6 };
        var title = new TextBlock { Text = printerName, TextWrapping = TextWrapping.Wrap };
        title.Classes.Add("bodyStrong");
        body.Children.Add(title);
        body.Children.Add(Row(DeviceStrings.Device_Sys_Queue, queueName));
        body.Children.Add(Row(DeviceStrings.Device_Sys_Model, info?.Model ?? info?.DriverName));
        body.Children.Add(Row(DeviceStrings.Device_Sys_Connection, info?.Port));

        var heading = new TextBlock { Text = DeviceStrings.Device_Sys_Options, Margin = new Thickness(0, 10, 0, 0) };
        heading.Classes.Add("bodyStrong");
        body.Children.Add(heading);
        if (options.Count == 0) body.Children.Add(Caption(DeviceStrings.Device_Sys_NoOptions));
        foreach (var option in options)
        {
            var current = option.Choices.FirstOrDefault(c => c.Value == option.Current)?.Label ?? option.Current;
            body.Children.Add(Row(option.Label.Length > 0 ? option.Label : option.Key, current));
        }
        body.Children.Add(Caption(DeviceStrings.Device_Sys_RawHint, top: 10));

        var hint = Caption(web switch
        {
            CupsWebState.Disabled => DeviceStrings.Device_Sys_WebOff,
            CupsWebState.Unreachable => DeviceStrings.Device_Sys_WebUnreachable,
            _ => null,
        }, top: 6);
        hint.Name = "WebHint";
        hint.IsVisible = web != CupsWebState.Reachable;
        body.Children.Add(hint);

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 18, 0, 0) };
        if (mac)
        {
            var settings = new Button { Name = "OpenMacSettings", Content = DeviceStrings.Device_Sys_OpenMac, IsDefault = true };
            settings.Classes.Add("accent");
            settings.Click += (_, _) =>
            {
                if (OpenMacSettings() is { } problem) state?.Report(NoticeKind.Warning, problem);
            };
            buttons.Children.Add(settings);
        }
        if (web == CupsWebState.Reachable)
        {
            var open = new Button { Name = "OpenWeb", Content = DeviceStrings.Device_Sys_OpenWeb };
            open.Click += (_, _) =>
            {
                if (OpenWeb(WebLink(queueName)) is { } problem) state?.Report(NoticeKind.Warning, problem);
            };
            buttons.Children.Add(open);
        }
        var close = new Button { Name = "Close", Content = DeviceStrings.Device_Sys_Close, IsCancel = true, IsDefault = !mac };
        close.Click += (_, _) => window.Close();
        buttons.Children.Add(close);

        window.Content = new DockPanel
        {
            Margin = new Thickness(24, 20),
            Children =
            {
                Docked(buttons, Dock.Bottom),
                new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            },
        };
        window.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            window.Close();
        };
        return window;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    private static Grid Row(string label, string? value)
    {
        var name = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        name.Classes.Add("caption");
        var text = new SelectableTextBlock { Text = string.IsNullOrWhiteSpace(value) ? DeviceStrings.Device_Sys_Unknown : value, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(text, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("160,*"), Children = { name, text } };
    }

    private static TextBlock Caption(string? text, double top = 0)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
        block.Classes.Add("caption");
        return block;
    }

    /// <summary>Fragt die CUPS-Seite der Warteschlange auf diesem Rechner ab (kurze Frist, ohne Proxy).</summary>
    private static async Task<CupsWebState> ProbeAsync(string queueName, CancellationToken ct)
    {
        try
        {
            using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await client.GetAsync(WebLink(queueName), ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return Classify((int)response.StatusCode, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return CupsWebState.Unreachable;
        }
    }

    private static string? OpenMacSettingsCore()
    {
        try
        {
            // Feste Adresse, kein Text des Anwenders: „open“ startet die Systemeinstellungen
            var info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            info.ArgumentList.Add(MacPrinterSettings);
            Process.Start(info)?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return DeviceUi.Format(DeviceStrings.Device_Sys_MacFailed, ex.Message);
        }
    }
}
