// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Plakette.Core.Resources;

namespace Plakette.Core.Settings.Updates;

/// <summary>Ergebnis einer Versionsabfrage.</summary>
/// <param name="Success">Die Abfrage hat geklappt.</param>
/// <param name="NewerAvailable">Es gibt eine neuere Version als die laufende.</param>
/// <param name="Latest">Die neueste Version laut Quelle (ohne „v“), sonst null.</param>
/// <param name="Url">Seite der neuesten Version (nur https), sonst null.</param>
/// <param name="Message">Übersetzte Meldung für die Oberfläche.</param>
public sealed record UpdateCheckResult(bool Success, bool NewerAvailable, string? Latest, string? Url, string Message);

/// <summary>
/// Freiwillige Versionsabfrage (Kapitel 14 SE-143, SE-221, UI-043, UI-871): nur mit Opt-in
/// (<see cref="PlaketteSettings.CheckForUpdates"/>, Standard aus, per Richtlinie abschaltbar), nur über https mit
/// geprüftem Zertifikat, nur ein GET ohne Daten über Rechner, Benutzer oder Lizenz (keine Version im User-Agent, keine
/// Kennung, keine Cookies). Plakette lädt und startet nie etwas – es zeigt nur die Nummer und den Link zur
/// Release-Seite.
/// </summary>
public static class UpdateCheck
{
    /// <summary>Die Releases des öffentlichen Repositorys (GitHub-API „latest release“).</summary>
    public const string DefaultFeed = "https://api.github.com/repos/ict-baden/plakette/releases/latest";

    /// <summary>Zeitlimit der Abfrage.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private const int MaxAnswerBytes = 1024 * 1024;

    /// <summary>
    /// Fragt <paramref name="feedUrl"/> ("" = <see cref="DefaultFeed"/>) und vergleicht mit <paramref name="currentVersion"/>.
    /// Wirft nie; <paramref name="handler"/> nur für Tests (Standard: eigener HttpClient ohne Cookies).
    /// </summary>
    public static Task<UpdateCheckResult> CheckAsync(string? feedUrl, string currentVersion, HttpMessageHandler? handler = null,
        CancellationToken cancellationToken = default) => CheckAsync(feedUrl, currentVersion, handler, null, cancellationToken);

    /// <summary>
    /// Wie <see cref="CheckAsync(string?, string, HttpMessageHandler?, CancellationToken)"/> über einen eigenen Proxy
    /// (<paramref name="proxy"/>; null = der Proxy des Systems, Kapitel 14 SE-145).
    /// </summary>
    public static async Task<UpdateCheckResult> CheckAsync(string? feedUrl, string currentVersion, HttpMessageHandler? handler,
        IWebProxy? proxy, CancellationToken cancellationToken = default)
    {
        var url = string.IsNullOrWhiteSpace(feedUrl) ? DefaultFeed : feedUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return Failed(OptionsStrings.Options_Update_NotHttps);
        try
        {
            using var client = handler is null
                ? new HttpClient(new SocketsHttpHandler
                {
                    UseCookies = false, AllowAutoRedirect = true, MaxAutomaticRedirections = 3,
                    // Ohne eigenen Proxy der des Systems (Standard von .NET)
                    Proxy = proxy, UseProxy = true,
                })
                : new HttpClient(handler, disposeHandler: false);
            client.Timeout = Timeout;
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            // Nur, was der Server zwingend braucht: einen Namen (GitHub verlangt einen User-Agent), keine Version
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Plakette", null));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return Failed(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Update_HttpStatus, (int)response.StatusCode));
            // Eine Weiterleitung darf nie auf http führen
            if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps) return Failed(OptionsStrings.Options_Update_NotHttps);
            var body = await ReadLimitedAsync(response, cancellationToken).ConfigureAwait(false);
            return Evaluate(body, currentVersion);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(OptionsStrings.Options_Update_Timeout);
        }
        catch (HttpRequestException ex)
        {
            return Failed(ex.HttpRequestError == HttpRequestError.Unknown ? ex.GetType().Name : ex.HttpRequestError.ToString());
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException)
        {
            return Failed(ex.GetType().Name);
        }
    }

    /// <summary>Wertet die Antwort aus: GitHub (<c>tag_name</c>, <c>html_url</c>) oder ein eigener Feed (<c>version</c>, <c>url</c>).</summary>
    public static UpdateCheckResult Evaluate(byte[] json, string currentVersion)
    {
        ArgumentNullException.ThrowIfNull(json);
        string? latest = null, url = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                latest = Text(root, "version") ?? Text(root, "tag_name");
                url = Text(root, "url") ?? Text(root, "html_url");
            }
        }
        catch (JsonException)
        {
        }
        if (latest is null || !TryParseVersion(latest, out var latestVersion)) return Failed(OptionsStrings.Options_Update_BadAnswer);
        url = Settings.SettingsStore.NormalizeHttps(url) is { Length: > 0 } safe ? safe : null;
        var display = Display(latestVersion);
        bool newer = TryParseVersion(currentVersion, out var current) && latestVersion > current;
        var message = newer
            ? string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Update_Available, display, currentVersion)
            : string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Update_Current, currentVersion);
        return new UpdateCheckResult(true, newer, display, url, message);
    }

    /// <summary>„v0.2.0“, „0.2“, „0.2.0-beta.1“ (der Anhang zählt nicht) → Version; false bei allem anderen.</summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0);
        var value = text?.Trim() ?? "";
        if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
        int cut = value.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) value = value[..cut];
        if (!Version.TryParse(value.Contains('.') ? value : value + ".0", out var parsed)) return false;
        version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
        return true;
    }

    private static string Display(Version version) => version.ToString(3);

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxAnswerBytes) break;
        }
        return buffer.ToArray();
    }

    private static UpdateCheckResult Failed(string reason) =>
        new(false, false, null, null, string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Update_Failed, reason));
}
