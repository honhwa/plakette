// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Automation.Live;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.Ai;

/// <summary>
/// Die Live-Verbindung aus Sicht der <c>live_*</c>-Werkzeuge (Spezifikation 0.3 §6.4): laufende Apps finden, verbinden,
/// trennen und Anfragen an die verbundene App stellen.
/// </summary>
internal interface ILiveConnection
{
    /// <summary>Die verbundene Instanz; null = keine Verbindung.</summary>
    string? Connected { get; }

    /// <summary>Die laufenden Apps mit eingeschalteter Live-Verbindung (<c>{instance, pid, version, started, connected}</c>).</summary>
    JsonArray Instances();

    /// <summary>
    /// Verbindet mit der App <paramref name="instance"/> (null = der einzigen laufenden) und wartet auf die Zustimmung in der
    /// App; ist sie schon verbunden, bleibt es dabei.
    /// </summary>
    Task<string> ConnectAsync(string? instance, string client, CancellationToken cancellationToken);

    /// <summary>Beendet die Verbindung (ohne Verbindung nichts); true, wenn eine bestand.</summary>
    Task<bool> DisconnectAsync();

    /// <summary>Eine Anfrage an die verbundene App (<paramref name="reference"/>: <c>live</c>, <c>live:&lt;instanz&gt;</c> oder null).</summary>
    Task<JsonNode?> CallAsync(string? reference, string method, JsonObject? parameters, CancellationToken cancellationToken);
}

/// <summary>
/// Das aktive Etikett der laufenden App für den MCP-Server (Spezifikation 0.3 §6.2, §7 C10): setzt
/// <see cref="ILiveDocuments"/> über die Live-Verbindung um. Die Apps legen je eine Datei <c>ki/&lt;pid&gt;.json</c> an;
/// verbunden wird nur auf <c>live_connect</c> (mit Zustimmung in der App), danach gelten <c>document: "live"</c> bzw.
/// <c>"live:&lt;instanz&gt;"</c> (Instanz = Prozess der App). Ohne Verbindung antwortet jeder Zugriff mit
/// <see cref="AutomationCodes.LiveNotConnected"/>.
/// </summary>
internal sealed class LiveDocuments : ILiveDocuments, ILiveConnection, IAsyncDisposable
{
    private readonly Func<LiveLocation> _location;
    private readonly Func<int, bool> _isRunning;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private LiveClient? _client;

    /// <summary>Mit der Lage der Live-Verbindung (bei jedem Zugriff neu, Einstellungen können wechseln).</summary>
    /// <param name="location">Ordner, Einstellungsordner und Benutzer.</param>
    /// <param name="isRunning">Läuft ein Prozess noch? null = über das System.</param>
    /// <param name="helloTimeout">Wartezeit auf die Zustimmung; null = Standard des Clients.</param>
    public LiveDocuments(Func<LiveLocation> location, Func<int, bool>? isRunning = null, TimeSpan? helloTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(location);
        _location = location;
        _isRunning = isRunning ?? LiveNative.IsRunning;
        HelloTimeout = helloTimeout;
    }

    /// <summary>Für <c>Plakette.exe mcp</c>: die Lage zu den Standard-Einstellungen des Benutzers.</summary>
    public static LiveDocuments ForCurrentUser() => new(() => LiveLocation.For(null, LiveNative.CurrentUser()));

    /// <summary>Wartezeit auf die Zustimmung (Tests kürzer).</summary>
    internal TimeSpan? HelloTimeout { get; }

    /// <inheritdoc/>
    public string? Connected => _client is { IsOpen: true } client ? client.Instance : null;

    // ================= Auffinden =================

    /// <summary>Die Dateien zum Auffinden laufender Apps (verwaiste übergangen), älteste zuerst.</summary>
    internal IReadOnlyList<LiveEndpoint> Endpoints()
    {
        var folder = _location().Folder;
        var result = new List<LiveEndpoint>();
        string[] files;
        try
        {
            if (!Directory.Exists(folder)) return result;
            files = Directory.GetFiles(folder, "*.json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return result;
        }
        foreach (var file in files)
        {
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            // Nur Dateien, deren Name zum Prozess passt, und nur laufende Prozesse
            if (LiveEndpoint.Parse(text) is { } endpoint
                && string.Equals(Path.GetFileNameWithoutExtension(file), endpoint.Pid.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                && _isRunning(endpoint.Pid))
                result.Add(endpoint);
        }
        return [.. result.OrderBy(e => e.Started).ThenBy(e => e.Pid)];
    }

    /// <inheritdoc/>
    public JsonArray Instances()
    {
        var connected = Connected;
        return [.. Endpoints().Select(e => (JsonNode)new JsonObject
        {
            ["instance"] = e.Pid.ToString(CultureInfo.InvariantCulture),
            ["pid"] = e.Pid,
            ["version"] = e.Version,
            ["started"] = e.Started.ToString("O", CultureInfo.InvariantCulture),
            ["connected"] = connected == e.Pid.ToString(CultureInfo.InvariantCulture),
        })];
    }

    // ================= Verbinden =================

    /// <inheritdoc/>
    public async Task<string> ConnectAsync(string? instance, string client, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var endpoints = Endpoints();
            LiveEndpoint endpoint;
            var wanted = instance?.Trim();
            if (!string.IsNullOrEmpty(wanted))
            {
                endpoint = endpoints.FirstOrDefault(e => e.Pid.ToString(CultureInfo.InvariantCulture) == wanted)
                    ?? throw new AutomationException(AutomationCodes.LiveNotConnected, string.Format(CultureInfo.CurrentCulture,
                        LiveStrings.Live_Error_InstanceUnknown, wanted, List(endpoints)));
            }
            else
            {
                if (endpoints.Count == 0) throw new AutomationException(AutomationCodes.LiveNotConnected, LiveStrings.Live_Error_NoApp);
                if (endpoints.Count > 1)
                    throw new AutomationException(AutomationCodes.Argument, string.Format(CultureInfo.CurrentCulture, LiveStrings.Live_Error_SeveralInstances, List(endpoints)));
                endpoint = endpoints[0];
            }
            // Schon mit derselben App (und demselben Angebot) verbunden: bleibt so
            if (_client is { IsOpen: true } open && open.Endpoint.Pid == endpoint.Pid && open.Endpoint.Token == endpoint.Token) return open.Instance;
            await CloseAsync().ConfigureAwait(false);
            _client = await LiveClient.ConnectAsync(endpoint, _location(), client, cancellationToken, HelloTimeout).ConfigureAwait(false);
            return _client.Instance;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string List(IReadOnlyList<LiveEndpoint> endpoints) =>
        endpoints.Count == 0 ? "–" : string.Join(", ", endpoints.Select(e => e.Pid.ToString(CultureInfo.InvariantCulture)));

    /// <inheritdoc/>
    public async Task<bool> DisconnectAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            bool was = _client is { IsOpen: true };
            await CloseAsync().ConfigureAwait(false);
            return was;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task CloseAsync()
    {
        var client = Interlocked.Exchange(ref _client, null);
        if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Der Client für <paramref name="reference"/>; ohne passende Verbindung <see cref="AutomationCodes.LiveNotConnected"/>.</summary>
    private LiveClient Resolve(string? reference)
    {
        var client = _client;
        if (client is not { IsOpen: true }) throw new AutomationException(AutomationCodes.LiveNotConnected, AiStrings.Ai_Live_NotConnected);
        var key = reference?.Trim() ?? "live";
        if (key.StartsWith("live:", StringComparison.OrdinalIgnoreCase) && !string.Equals(key[5..].Trim(), client.Instance, StringComparison.Ordinal))
            throw new AutomationException(AutomationCodes.LiveNotConnected, string.Format(CultureInfo.CurrentCulture, LiveStrings.Live_Error_OtherInstance, key[5..].Trim(), client.Instance));
        return client;
    }

    /// <inheritdoc/>
    public async Task<JsonNode?> CallAsync(string? reference, string method, JsonObject? parameters, CancellationToken cancellationToken)
    {
        var client = Resolve(reference);
        try
        {
            return await client.CallAsync(method, parameters, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Verbindung weg (App geschlossen, getrennt): beim nächsten Zugriff „nicht verbunden“
            if (!client.IsOpen) Interlocked.CompareExchange(ref _client, null, client);
        }
    }

    // ================= ILiveDocuments =================

    /// <inheritdoc/>
    public async Task<LiveSnapshot> SnapshotAsync(string reference, AutomationPolicy policy, CancellationToken cancellationToken)
    {
        var client = Resolve(reference);
        var answer = await CallAsync(reference, LiveProtocol.DocumentGet, null, cancellationToken).ConfigureAwait(false) as JsonObject;
        var text = LiveProtocol.Text(answer, "document") ?? throw new AutomationException(AutomationCodes.Failed, LiveStrings.Live_Protocol_Invalid);
        var revision = LiveProtocol.Int(answer, "revision") ?? 0;
        LabelDocument document;
        try
        {
            document = LabelFile.Deserialize(text);
        }
        catch (LabelFileException ex)
        {
            throw new AutomationException(AutomationCodes.FileInvalid, ex.Message, ex);
        }
        // Relative Bilder wie in der App: Ordner der Datei des Reiters
        if (LiveProtocol.Text(answer, "path") is { Length: > 0 } path) LabelImages.SetBaseDirectory(document, Path.GetDirectoryName(path));
        ItemNames.Register(document);
        return new LiveSnapshot(document, revision, client.Instance);
    }

    /// <inheritdoc/>
    public async Task<OperationResult> ApplyAsync(string reference, JsonNode operations, AutomationPolicy policy, int? expectedRevision, string? description, bool dryRun,
        CancellationToken cancellationToken)
    {
        var parameters = new JsonObject { ["operations"] = operations.DeepClone(), ["dryRun"] = dryRun };
        if (expectedRevision is { } expected) parameters["expectedRevision"] = expected;
        if (description is not null) parameters["description"] = description;
        var answer = await CallAsync(reference, LiveProtocol.DocumentApply, parameters, cancellationToken).ConfigureAwait(false);
        return LiveProtocol.ParseOperationResult(answer);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
