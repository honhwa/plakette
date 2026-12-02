// SPDX-License-Identifier: MIT
using Plakette.Core.Resources;
using Plakette.Core.Settings.Updates;

namespace Plakette.UI.Options;

/// <summary>
/// Hinweis „neue Version verfügbar“ (Kapitel 14 UI-043, UI-871, SE-143): nur wenn der Benutzer die Abfrage eingeschaltet
/// hat (oder auf „Jetzt prüfen“ klickt) und keine Richtlinie sie verbietet. Das Ergebnis gilt für den Lauf (Seiten Start
/// und Info zeigen es).
/// </summary>
internal static class UpdateNotice
{
    /// <summary>Das letzte Ergebnis dieses Laufs, sonst null.</summary>
    public static UpdateCheckResult? Last { get; private set; }

    /// <summary>Ein neues Ergebnis liegt vor.</summary>
    public static event Action? Changed;

    /// <summary>Modul und Schlüssel des Proxy-Passworts bei den geheimen Werten.</summary>
    public const string ProxyModule = "proxy", ProxyKey = "password";

    /// <summary>
    /// Der eigene Proxy aus den Einstellungen (Kapitel 14 SE-145), mit Benutzer und Passwort aus den geheimen Werten;
    /// null = der Proxy des Systems.
    /// </summary>
    internal static System.Net.IWebProxy? Proxy(Core.Settings.PlaketteSettings settings, Core.Extensibility.SecretValue? password)
    {
        if (settings.ProxyAddress.Length == 0) return null;
        var proxy = new System.Net.WebProxy(settings.ProxyAddress);
        if (settings.ProxyUser.Length > 0)
            proxy.Credentials = new System.Net.NetworkCredential(settings.ProxyUser, password?.Use(span => span.ToString()) ?? "");
        return proxy;
    }

    /// <summary>Für Tests: eigene Antwort statt des Netzes.</summary>
    internal static HttpMessageHandler? Handler { get; set; }

    /// <summary>Ist die Abfrage durch eine Richtlinie gesperrt (dann zeigt die Oberfläche keinen Knopf)?</summary>
    public static bool Forbidden(AppState state) => state.IsLocked(nameof(Core.Settings.PlaketteSettings.CheckForUpdates)) && !state.Settings.CheckForUpdates;

    /// <summary>Beim Start (nur mit Opt-in): fragt, meldet eine neue Version in der Fußleiste, sonst still.</summary>
    public static async Task CheckOnStartAsync(AppState state)
    {
        if (!state.Settings.CheckForUpdates) return;
        var result = await CheckAsync(state);
        if (result.NewerAvailable) state.Report(NoticeKind.Info, result.Message);
    }

    /// <summary>„Jetzt prüfen“: fragt (auch ohne Opt-in für den Start, aber nie gegen eine Richtlinie) und meldet das Ergebnis.</summary>
    public static async Task<UpdateCheckResult> CheckNowAsync(AppState state)
    {
        if (Forbidden(state))
        {
            var refused = new UpdateCheckResult(false, false, null, null, OptionsStrings.Options_Update_Disabled);
            state.Report(NoticeKind.Info, refused.Message);
            return refused;
        }
        var result = await CheckAsync(state);
        state.Report(result.Success ? NoticeKind.Info : NoticeKind.Warning, result.Message);
        return result;
    }

    private static async Task<UpdateCheckResult> CheckAsync(AppState state)
    {
        using var password = Core.Settings.Secrets.PlaketteSecrets.Current.Get(ProxyModule, ProxyKey);
        var result = await UpdateCheck.CheckAsync(state.Settings.UpdateFeedUrl, AppInfo.Version, Handler, Proxy(state.Settings, password));
        Last = result;
        Changed?.Invoke();
        return result;
    }
}
