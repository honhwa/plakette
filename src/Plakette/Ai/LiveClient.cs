// SPDX-License-Identifier: MIT
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Automation.Live;
using Plakette.Core.Resources;

namespace Plakette.Ai;

/// <summary>
/// Der MCP-Server als Client der Live-Verbindung zur laufenden App (Spezifikation 0.3 §7 C10 Nr. 3, SEC-040). Verbindet sich
/// unter Windows nur mit einer Pipe, deren Besitzer die SID des eigenen Benutzers ist (<see cref="IsOwnedByCurrentUser"/>), und
/// prüft mit <c>GetNamedPipeServerProcessId</c>, dass am anderen Ende genau der Prozess aus der Datei zum Auffinden sitzt;
/// unter Linux/macOS nur über den Socket im Ordner der Live-Verbindung und nur mit derselben UID der Gegenseite. <b>Erst
/// danach</b> geht <c>hello</c> mit dem Token hinaus – ein vorher von einem anderen Benutzer angelegter Pipe-Name
/// (Terminalserver) erhält weder Token noch Etikettdaten.
/// </summary>
internal sealed class LiveClient : IAsyncDisposable
{
    /// <summary>
    /// Optionen der Pipe (Windows): asynchron. Bewusst ohne <see cref="PipeOptions.CurrentUserOnly"/>: .NET vergleicht dabei
    /// den Besitzer der Pipe mit dem Besitzer des Tokens (<c>WindowsIdentity.Owner</c>), der bei erhöhten Rechten je nach
    /// Richtlinie „Standardbesitzer für von Administratoren erstellte Objekte“ (Windows Server: Gruppe „Administratoren“) nicht
    /// der Benutzer ist. Die App legt die Pipe aber mit der SID des Benutzers als Besitzer an (<c>LiveServer.CreatePipe</c>) –
    /// mit <c>CurrentUserOnly</c> würde ein erhöht laufender MCP-Server die echte App als fremd ablehnen. Dieselbe Prüfung,
    /// nur gegen die SID des Benutzers, macht <see cref="IsOwnedByCurrentUser"/> vor dem ersten Byte.
    /// </summary>
    internal const PipeOptions ClientPipeOptions = PipeOptions.Asynchronous;

    /// <summary>So lange wartet der Client auf die Pipe bzw. den Socket.</summary>
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    /// <summary>So lange wartet der Client auf die Antwort auf <c>hello</c> (Zustimmung in der App: 60 s, E5).</summary>
    internal static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(75);

    /// <summary>So lange wartet der Client auf die Antwort einer anderen Anfrage.</summary>
    internal static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(60);

    private readonly LiveChannel _channel;
    private readonly SemaphoreSlim _call = new(1, 1);
    private long _nextId;
    private volatile bool _closed;

    private LiveClient(LiveChannel channel, LiveEndpoint endpoint)
    {
        _channel = channel;
        Endpoint = endpoint;
    }

    /// <summary>Die App, mit der der Client verbunden ist.</summary>
    public LiveEndpoint Endpoint { get; }

    /// <summary>Die Kennung der Instanz (Prozess der App) für <c>live:&lt;instanz&gt;</c>.</summary>
    public string Instance => Endpoint.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Die Antwort der App auf <c>hello</c>.</summary>
    public JsonObject Welcome { get; private set; } = [];

    /// <summary>Ist die Verbindung noch offen?</summary>
    public bool IsOpen => !_closed;

    /// <summary>
    /// Verbindet sich mit der App aus <paramref name="endpoint"/>, prüft die Gegenseite und meldet sich mit dem Token an.
    /// Kehrt erst nach der Zustimmung in der App zurück.
    /// </summary>
    /// <param name="endpoint">Aus der Datei zum Auffinden.</param>
    /// <param name="location">Lage der Live-Verbindung (erlaubter Ordner der Sockets, Name der Pipe).</param>
    /// <param name="clientName">Name des MCP-Clients (z. B. Claude Code) für die Rückfrage und die Anzeige in der App.</param>
    /// <param name="cancellationToken">Abbruch.</param>
    /// <param name="helloTimeout">Wartezeit auf die Zustimmung; null = <see cref="HelloTimeout"/>.</param>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.LiveNotConnected"/> (nicht erreichbar) oder <see cref="AutomationCodes.LiveDenied"/>.</exception>
    public static async Task<LiveClient> ConnectAsync(LiveEndpoint endpoint, LiveLocation location, string clientName, CancellationToken cancellationToken,
        TimeSpan? helloTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(location);
        var stream = await OpenAsync(endpoint, location, cancellationToken).ConfigureAwait(false);
        var client = new LiveClient(new LiveChannel(stream), endpoint);
        try
        {
            var hello = new JsonObject
            {
                ["protocol"] = LiveProtocol.Version,
                ["token"] = endpoint.Token,
                ["client"] = new JsonObject { ["name"] = clientName },
                ["proxyPid"] = Environment.ProcessId,
            };
            client.Welcome = (await client.CallAsync(LiveProtocol.Hello, hello, cancellationToken, helloTimeout ?? HelloTimeout).ConfigureAwait(false)) as JsonObject ?? [];
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Öffnet Pipe bzw. Socket und prüft die Gegenseite, bevor irgendetwas gesendet wird: Windows Pipe-Name passend zur
    /// Lage, nur dem eigenen Benutzer gehörende Pipe und Server-Prozess = Prozess aus der Datei; Linux/macOS Socket im
    /// Ordner der Live-Verbindung und gleiche UID der Gegenseite.
    /// </summary>
    private static async Task<Stream> OpenAsync(LiveEndpoint endpoint, LiveLocation location, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!string.Equals(endpoint.Pipe, location.PipeName(endpoint.Pid), StringComparison.Ordinal)) throw Denied(LiveStrings.Live_Denied_Server);
            var pipe = new NamedPipeClientStream(".", endpoint.Pipe, PipeDirection.InOut, ClientPipeOptions);
            try
            {
                await pipe.ConnectAsync((int)ConnectTimeout.TotalMilliseconds, cancellationToken).ConfigureAwait(false);
                // SEC-040: Die Pipe muss dem eigenen Benutzer gehören (sonst hat sie ein anderer Benutzer angelegt) …
                if (!IsOwnedByCurrentUser(pipe.GetAccessControl())) throw Denied(LiveStrings.Live_Denied_Server);
                // … und der Server muss der Prozess aus der Datei sein, sonst bekommt er nichts (auch kein Token)
                if (LiveNative.ServerProcessId(pipe.SafePipeHandle) != endpoint.Pid) throw Denied(LiveStrings.Live_Denied_Server);
                return pipe;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                // Kein Zugriff auf die Pipe oder ihre Sicherheitsbeschreibung: nicht die Pipe des eigenen Benutzers
                if (ex is UnauthorizedAccessException) throw Denied(LiveStrings.Live_Denied_Server);
                throw new AutomationException(AutomationCodes.LiveNotConnected, LiveStrings.Live_Error_Unreachable, ex);
            }
            catch
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        // Linux/macOS: nur der Socket der Lage (nie ein Pfad aus der Datei außerhalb des eigenen Ordners)
        if (!string.Equals(endpoint.Pipe, location.SocketPath(endpoint.Pid), StringComparison.Ordinal)) throw Denied(LiveStrings.Live_Denied_Server);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(endpoint.Pipe), timeout.Token).ConfigureAwait(false);
            var (pid, uid) = LiveNative.PeerCredentials(socket);
            if (uid is not { } peer || peer != LiveNative.EffectiveUserId() || (pid is { } p && p != endpoint.Pid)) throw Denied(LiveStrings.Live_Denied_Server);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            throw new AutomationException(AutomationCodes.LiveNotConnected, LiveStrings.Live_Error_Unreachable, ex);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gehört die Pipe mit dieser Sicherheitsbeschreibung dem eigenen Benutzer? Verglichen wird der Besitzer mit der SID des
    /// Benutzers (<see cref="LiveNative.CurrentSid"/>), nicht mit dem Besitzer des Tokens: genau so legt die App die Pipe an,
    /// mit und ohne erhöhte Rechte. Ohne besondere Rechte (Wiederherstellen, Besitz übernehmen) kann ein anderer Benutzer keine
    /// Pipe mit dieser SID als Besitzer anlegen.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static bool IsOwnedByCurrentUser(PipeSecurity security)
    {
        ArgumentNullException.ThrowIfNull(security);
        return security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && owner.Equals(LiveNative.CurrentSid());
    }

    private static AutomationException Denied(string message) => new(AutomationCodes.LiveDenied, message);

    /// <summary>
    /// Eine Anfrage an die App und ihre Antwort (nacheinander, eine zur Zeit). Fachliche Fehler der App kommen als
    /// <see cref="AutomationException"/> mit ihrem Code; ist die Verbindung weg, <see cref="AutomationCodes.LiveNotConnected"/>.
    /// </summary>
    public async Task<JsonNode?> CallAsync(string method, JsonObject? parameters, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        if (_closed) throw Lost(null);
        await _call.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_closed) throw Lost(null);
            long id = Interlocked.Increment(ref _nextId);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout ?? CallTimeout);
            JsonObject? answer;
            // Zu große Anfrage: Ausnahme vor dem Senden, die Verbindung bleibt brauchbar
            var request = LiveProtocol.Request(id, method, parameters);
            AutomationLimits.CheckLiveMessage(System.Text.Encoding.UTF8.GetByteCount(request.ToJsonString(LiveProtocol.JsonText)));
            try
            {
                await _channel.WriteAsync(request, limit.Token).ConfigureAwait(false);
                answer = await _channel.ReadAsync(limit.Token).ConfigureAwait(false);
            }
            catch (AutomationException)
            {
                // Zu große Antwort: der Rest der Zeile steht noch im Strom, die Verbindung ist unbrauchbar
                _closed = true;
                throw;
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                _closed = true;
                throw Lost(ex);
            }
            catch (OperationCanceledException)
            {
                // Abbruch durch den Aufrufer mitten in einer Anfrage: die Antwort käme sonst zur nächsten Anfrage
                _closed = true;
                throw;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or LiveProtocolException)
            {
                _closed = true;
                throw Lost(ex);
            }
            if (answer is null)
            {
                _closed = true;
                throw Lost(null);
            }
            if (answer["id"] is not JsonValue answerId || !answerId.TryGetValue<long>(out var got) || got != id)
            {
                _closed = true;
                throw new AutomationException(AutomationCodes.Failed, LiveStrings.Live_Protocol_Invalid);
            }
            if (answer["error"] is JsonObject error) throw LiveProtocol.ToException(error);
            // Das Ergebnis ohne Eltern (die Aufrufer hängen es in eigene Ergebnisse)
            var result = answer["result"];
            answer.Remove("result");
            return result;
        }
        finally
        {
            _call.Release();
        }
    }

    private static AutomationException Lost(Exception? inner) => inner is null
        ? new AutomationException(AutomationCodes.LiveNotConnected, LiveStrings.Live_Error_Lost)
        : new AutomationException(AutomationCodes.LiveNotConnected, LiveStrings.Live_Error_Lost, inner);

    /// <summary>Beendet die Verbindung (mit <c>bye</c>, wenn sie noch offen ist).</summary>
    public async ValueTask DisposeAsync()
    {
        if (!_closed)
        {
            _closed = true;
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _channel.WriteAsync(LiveProtocol.Request(Interlocked.Increment(ref _nextId), LiveProtocol.Bye), limit.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or SocketException)
            {
                // Die App ist schon weg
            }
        }
        await _channel.DisposeAsync().ConfigureAwait(false);
    }
}
