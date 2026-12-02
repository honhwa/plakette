// SPDX-License-Identifier: MIT
using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Core.Automation.Live;

/// <summary>
/// Das Protokoll der Live-Verbindung zwischen dem MCP-Server (<c>Plakette.exe mcp</c>) und der laufenden App (Spezifikation
/// 0.3 §7 C10): JSON-RPC 2.0, eine Nachricht je Zeile (UTF-8, ohne BOM), höchstens
/// <see cref="AutomationLimits.MaxLiveMessageBytes"/> je Zeile. Der MCP-Server ist der Client und fragt, die App antwortet.
/// Nach dem Verbinden kommt zuerst <see cref="Hello"/> mit dem Token; erst nach der Zustimmung in der App gelten die übrigen
/// Methoden. Ohne Systemaufrufe; Pipe, Socket und Prozessprüfung liegen in <c>src/Plakette</c>.
/// </summary>
public static class LiveProtocol
{
    /// <summary>Version des Protokolls (in <see cref="Hello"/>).</summary>
    public const int Version = 1;

    /// <summary>Kennung der JSON-RPC-Version.</summary>
    public const string JsonRpc = "2.0";

    /// <summary>Anmelden mit Token, Client und Prozess des MCP-Servers; Antwort nach der Zustimmung in der App.</summary>
    public const string Hello = "hello";

    /// <summary>Zustand der App: Reiter, Seite, Betriebsart, Revision.</summary>
    public const string Status = "status";

    /// <summary>Das aktive Etikett im Dateiformat mit Revision.</summary>
    public const string DocumentGet = "document.get";

    /// <summary>Operationen (§6.3) auf das aktive Etikett, ein Rückgängig-Schritt in der App.</summary>
    public const string DocumentApply = "document.apply";

    /// <summary>Objekte im Designer auswählen.</summary>
    public const string Select = "select";

    /// <summary>Eine Seite der App (und im Designer ein Etikett bzw. eine Etikettseite) zeigen.</summary>
    public const string Show = "show";

    /// <summary>Bild des eigenen Fensters bzw. der Arbeitsfläche als PNG.</summary>
    public const string Capture = "capture";

    /// <summary>Eine Datei in einem neuen Reiter öffnen.</summary>
    public const string Open = "open";

    /// <summary>Das aktive Etikett speichern (Pfad vom MCP-Server geprüft).</summary>
    public const string Save = "save";

    /// <summary>Die Verbindung beenden.</summary>
    public const string Bye = "bye";

    /// <summary>Alle Methoden in der Reihenfolge der Spezifikation.</summary>
    public static IReadOnlyList<string> Methods { get; } = [Hello, Status, DocumentGet, DocumentApply, Select, Show, Capture, Open, Save, Bye];

    /// <summary>Anfang des Namens der Pipe (Windows).</summary>
    public const string PipePrefix = "plakette-ai-";

    /// <summary>Name des Ordners mit den Dateien zum Auffinden (<c>&lt;pid&gt;.json</c>).</summary>
    public const string FolderName = "ki";

    /// <summary>Länge des Tokens in Bytes (vor Base64url).</summary>
    public const int TokenBytes = 32;

    /// <summary>Höchstlänge der Beschreibung einer Änderung im Änderungsverlauf der App (Zeichen).</summary>
    public const int MaxDescriptionChars = 120;

    // JSON-RPC 2.0, Abschnitt 5.1: feste Fehlercodes; -32000 für fachliche Fehler mit dem Code der KI in data.code
    /// <summary>Ungültiges JSON.</summary>
    public const int ParseError = -32700;

    /// <summary>Keine gültige Anfrage.</summary>
    public const int InvalidRequest = -32600;

    /// <summary>Unbekannte Methode.</summary>
    public const int MethodNotFound = -32601;

    /// <summary>Ungültige Angaben.</summary>
    public const int InvalidParams = -32602;

    /// <summary>Fachlicher Fehler (Code der KI in <c>data.code</c>).</summary>
    public const int ApplicationError = -32000;

    /// <summary>Schreibt JSON kompakt, Umlaute lesbar (wie die Ergebnisse des MCP-Servers).</summary>
    public static readonly JsonSerializerOptions JsonText = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ================= Token =================

    /// <summary>Ein neues Token: <see cref="TokenBytes"/> Zufallsbytes in Base64url (ohne „=“); <paramref name="random"/> nur für Tests.</summary>
    public static string NewToken(Func<int, byte[]>? random = null)
    {
        var bytes = random?.Invoke(TokenBytes) ?? RandomNumberGenerator.GetBytes(TokenBytes);
        if (bytes.Length != TokenBytes) throw new ArgumentException(null, nameof(random));
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Vergleicht zwei Token in konstanter Zeit (SEC-040); null oder leer passt nie.</summary>
    public static bool TokenEquals(string? expected, string? actual)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual)) return false;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(actual));
        // Über die Prüfsummen: gleiche Länge, Laufzeit unabhängig von Länge und Inhalt des Tokens
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    // ================= Nachrichten =================

    /// <summary>Eine Anfrage <c>{jsonrpc, id, method, params}</c>.</summary>
    public static JsonObject Request(long id, string method, JsonObject? parameters = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        var message = new JsonObject { ["jsonrpc"] = JsonRpc, ["id"] = id, ["method"] = method };
        if (parameters is not null) message["params"] = parameters;
        return message;
    }

    /// <summary>Eine Antwort <c>{jsonrpc, id, result}</c>.</summary>
    public static JsonObject Result(JsonNode? id, JsonNode? result) =>
        new() { ["jsonrpc"] = JsonRpc, ["id"] = id?.DeepClone(), ["result"] = result ?? new JsonObject() };

    /// <summary>Ein fachlicher Fehler: <c>error {code: -32000, message, data: {code, …}}</c>.</summary>
    public static JsonObject Error(JsonNode? id, AutomationException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new JsonObject
        {
            ["jsonrpc"] = JsonRpc,
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject { ["code"] = ApplicationError, ["message"] = error.Message, ["data"] = error.ToJson() },
        };
    }

    /// <summary>Ein Fehler des Protokolls (ungültiges JSON, unbekannte Methode …).</summary>
    public static JsonObject ProtocolError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = JsonRpc,
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    /// <summary>
    /// Der Fehler einer Antwort als Ausnahme: fachliche Fehler mit ihrem Code und ihren Angaben, Fehler des Protokolls als
    /// <see cref="AutomationCodes.Failed"/>.
    /// </summary>
    public static AutomationException ToException(JsonObject error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var message = error["message"] is JsonValue m && m.TryGetValue<string>(out var text) ? text : LiveStrings.Live_Protocol_Invalid;
        if (error["data"] is JsonObject data && data["code"] is JsonValue c && c.TryGetValue<string>(out var code) && !string.IsNullOrWhiteSpace(code))
        {
            var details = new JsonObject();
            foreach (var (key, value) in data)
                if (key is not "code" and not "message") details[key] = value?.DeepClone();
            return new AutomationException(code, message) { Details = details.Count == 0 ? null : details };
        }
        return new AutomationException(AutomationCodes.Failed, message);
    }

    /// <summary>Der Text einer Angabe in <paramref name="parameters"/>; null = fehlt oder kein Text.</summary>
    public static string? Text(JsonObject? parameters, string name) =>
        parameters?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>Eine ganze Zahl in <paramref name="parameters"/>; null = fehlt oder keine ganze Zahl.</summary>
    public static int? Int(JsonObject? parameters, string name)
    {
        if (parameters?[name] is not JsonValue value) return null;
        if (value.TryGetValue<int>(out var number)) return number;
        if (value.TryGetValue<long>(out var big) && big is >= int.MinValue and <= int.MaxValue) return (int)big;
        if (value.TryGetValue<double>(out var d) && d == Math.Floor(d) && d is >= int.MinValue and <= int.MaxValue) return (int)d;
        return null;
    }

    /// <summary>Ein Wahrheitswert in <paramref name="parameters"/>; fehlt er, <paramref name="fallback"/>.</summary>
    public static bool Bool(JsonObject? parameters, string name, bool fallback = false) =>
        parameters?[name] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;

    // ================= Ergebnis einer Änderung =================

    /// <summary>Liest das Ergebnis von <see cref="DocumentApply"/> (Form von <see cref="OperationResult.ToJson"/>).</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Failed"/>, wenn die Antwort nicht passt.</exception>
    public static OperationResult ParseOperationResult(JsonNode? node)
    {
        try
        {
            var json = node!.AsObject();
            var issues = json["issues"]!.AsObject();
            return new OperationResult(
                json["revision"]!.GetValue<int>(),
                Strings(json["created"]),
                Strings(json["changed"]),
                Strings(json["deleted"]),
                new IssueDiff(Issues(issues["new"]), Issues(issues["resolved"]), issues["remaining"]!.GetValue<int>()),
                json["dryRun"]?.GetValue<bool>() ?? false);
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or FormatException)
        {
            throw new AutomationException(AutomationCodes.Failed, LiveStrings.Live_Protocol_Invalid, ex);
        }

        static List<string> Strings(JsonNode? array) => [.. array!.AsArray().Select(n => n!.GetValue<string>())];

        static List<AutomationIssue> Issues(JsonNode? array) => [.. array!.AsArray().Select(n =>
        {
            var o = n!.AsObject();
            return new AutomationIssue(o["severity"]!.GetValue<string>(), o["code"]!.GetValue<string>(), o["message"]!.GetValue<string>(),
                o["itemId"]?.GetValue<string>(), o["label"]?.GetValue<int>(), o["page"]?.GetValue<string>(), o["dataSource"]?.GetValue<string>());
        })];
    }

    // ================= Beschreibung im Änderungsverlauf =================

    /// <summary>
    /// Die Beschreibung einer Änderung der KI für den Änderungsverlauf der App: einzeilig (Steuer-, Zeilen- und Absatztrenner
    /// werden zu Leerzeichen, mehrere Leerzeichen zu einem), höchstens <see cref="MaxDescriptionChars"/> Zeichen, ohne ein
    /// Ersatzpaar zu teilen; null, wenn nichts übrig bleibt.
    /// </summary>
    public static string? CleanDescription(string? description)
    {
        if (string.IsNullOrEmpty(description)) return null;
        var builder = new StringBuilder(description.Length);
        foreach (var c in description)
        {
            bool blank = char.IsControl(c) || char.IsWhiteSpace(c)
                || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Format;
            if (blank)
            {
                if (builder.Length > 0 && builder[^1] != ' ') builder.Append(' ');
            }
            else builder.Append(c);
        }
        var text = builder.ToString().Trim();
        if (text.Length > MaxDescriptionChars)
        {
            int length = char.IsHighSurrogate(text[MaxDescriptionChars - 1]) ? MaxDescriptionChars - 1 : MaxDescriptionChars;
            text = text[..length].TrimEnd();
        }
        return text.Length == 0 ? null : text;
    }
}

/// <summary>
/// Datei zum Auffinden einer laufenden App (<c>&lt;Ordner&gt;/ki/&lt;pid&gt;.json</c>, nur für den Besitzer lesbar):
/// Prozess, Pipe bzw. Socket, Version, Startzeit und Token (Spezifikation 0.3 §7 C10 Nr. 2).
/// </summary>
/// <param name="Pid">Prozess der App.</param>
/// <param name="Pipe">Name der Pipe (Windows) bzw. Pfad des Sockets (Linux/macOS).</param>
/// <param name="Version">Version der App.</param>
/// <param name="Started">Start des App-Prozesses (UTC); gleich für alle Angebote eines Prozesses.</param>
/// <param name="Token">32 Zufallsbytes in Base64url.</param>
public sealed record LiveEndpoint(int Pid, string Pipe, string Version, DateTimeOffset Started, string Token)
{
    /// <summary>Als JSON <c>{pid, pipe, version, started, token}</c>.</summary>
    public JsonObject ToJson() => new()
    {
        ["pid"] = Pid,
        ["pipe"] = Pipe,
        ["version"] = Version,
        ["started"] = Started.ToString("O", CultureInfo.InvariantCulture),
        ["token"] = Token,
    };

    /// <summary>Liest eine Datei zum Auffinden; null, wenn sie unvollständig oder kein gültiges JSON ist.</summary>
    public static LiveEndpoint? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return null;
            var pid = LiveProtocol.Int(o, "pid");
            var pipe = LiveProtocol.Text(o, "pipe");
            var version = LiveProtocol.Text(o, "version") ?? "";
            var token = LiveProtocol.Text(o, "token");
            var started = LiveProtocol.Text(o, "started") is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
                ? time : DateTimeOffset.MinValue;
            if (pid is not > 0 || string.IsNullOrWhiteSpace(pipe) || string.IsNullOrWhiteSpace(token)) return null;
            return new LiveEndpoint(pid.Value, pipe, version, started, token);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Wo die Live-Verbindung eines Benutzers liegt (Spezifikation 0.3 §7 C10 Nr. 1 – 2): der Ordner mit den Dateien zum Auffinden
/// (und unter Linux/macOS den Sockets), der Ordner der Einstellungen und der Benutzer (SID bzw. UID) für den Namen der Pipe.
/// </summary>
/// <param name="Folder">Ordner <c>ki</c>.</param>
/// <param name="SettingsFolder">Ordner der Einstellungen (Teil des Namens der Pipe).</param>
/// <param name="User">Benutzer: unter Windows die SID, sonst die UID.</param>
public sealed record LiveLocation(string Folder, string SettingsFolder, string User)
{
    /// <summary>
    /// Name der Pipe (Windows): <c>plakette-ai-&lt;16 hex SHA-256(benutzer|einstellungsordner)&gt;-&lt;pid&gt;</c>.
    /// </summary>
    public string PipeName(int pid) => LiveProtocol.PipePrefix + Hash(User, SettingsFolder) + "-" + pid.ToString(CultureInfo.InvariantCulture);

    /// <summary>Pfad des Sockets (Linux/macOS): <c>&lt;Ordner&gt;/&lt;pid&gt;.sock</c>.</summary>
    public string SocketPath(int pid) => Path.Combine(Folder, pid.ToString(CultureInfo.InvariantCulture) + ".sock");

    /// <summary>Pfad der Datei zum Auffinden: <c>&lt;Ordner&gt;/&lt;pid&gt;.json</c>.</summary>
    public string EndpointFile(int pid) => Path.Combine(Folder, pid.ToString(CultureInfo.InvariantCulture) + ".json");

    /// <summary>Die ersten 16 Hex-Zeichen von SHA-256 über <c>benutzer|einstellungsordner</c> (unter Windows ohne Groß-/Kleinschreibung des Ordners).</summary>
    public static string Hash(string user, string settingsFolder)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(settingsFolder);
        var folder = Path.TrimEndingDirectorySeparator(settingsFolder);
        if (OperatingSystem.IsWindows()) folder = folder.ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(user + "|" + folder));
        return Convert.ToHexStringLower(hash)[..16];
    }

    /// <summary>
    /// Die Lage für eine Einstellungsdatei (<paramref name="settingsPath"/>, null = der Standardpfad). Mit dem Standardpfad:
    /// Windows <c>%LocalAppData%\Plakette\ki</c> (Datenordner); Linux <c>$XDG_RUNTIME_DIR/plakette/ki</c>, wenn der Ordner nur
    /// dem Benutzer gehört und nicht <c>/tmp</c> ist, sonst <c>$XDG_STATE_HOME/plakette/ki</c> (<c>~/.local/state</c>); macOS
    /// im Datenordner. Mit einer eigenen Einstellungsdatei (<c>--settings</c>, Tests) der Ordner <c>ki</c> neben ihr. Nie im
    /// gemeinsamen <c>/tmp</c>.
    /// </summary>
    public static LiveLocation For(string? settingsPath, string user) => For(settingsPath, user, Environment.GetEnvironmentVariable,
        OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), AppPaths.DataDirectory, SettingsStore.DefaultPath, null);

    /// <summary>Wie <see cref="For(string?, string)"/> mit allen Eingaben (Tests).</summary>
    internal static LiveLocation For(string? settingsPath, string user, Func<string, string?> env, bool windows, bool macOS, string dataDirectory,
        string defaultSettingsPath, Func<string, bool>? isPrivate)
    {
        var full = Path.GetFullPath(settingsPath ?? defaultSettingsPath);
        var settingsFolder = Path.GetDirectoryName(full) ?? full;
        bool isDefault = string.Equals(full, Path.GetFullPath(defaultSettingsPath), windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        string folder;
        if (!isDefault) folder = Path.Combine(settingsFolder, LiveProtocol.FolderName);
        else if (windows || macOS) folder = Path.Combine(dataDirectory, LiveProtocol.FolderName);
        else if (env("XDG_RUNTIME_DIR") is { Length: > 0 } runtime && runtime.StartsWith('/') && !IsSharedTemp(runtime) && (isPrivate ?? IsPrivateFolder)(runtime))
            folder = Path.Combine(runtime, "plakette", LiveProtocol.FolderName);
        else
        {
            string home = env("HOME") is { Length: > 0 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
            string state = env("XDG_STATE_HOME") is { Length: > 0 } s && s.StartsWith('/') ? s : Path.Combine(home, ".local", "state");
            folder = Path.Combine(state, "plakette", LiveProtocol.FolderName);
        }
        return new LiveLocation(folder, settingsFolder, user);
    }

    // Die gemeinsamen Ordner für Zwischendateien aller Benutzer
    private static bool IsSharedTemp(string folder) => folder.TrimEnd('/') is "" or "/tmp" or "/var/tmp" or "/dev/shm";

    // Steht der Ordner nur dem Benutzer offen (vorhanden, keine Rechte für Gruppe und andere)?
    private static bool IsPrivateFolder(string folder)
    {
        if (OperatingSystem.IsWindows()) return true;
        try
        {
            if (!Directory.Exists(folder)) return false;
            const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            return (File.GetUnixFileMode(folder) & others) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// Eine Verbindung der Live-Verbindung als Folge von Zeilen: liest und schreibt je eine JSON-RPC-Nachricht je Zeile, jede
/// höchstens <see cref="AutomationLimits.MaxLiveMessageBytes"/> Bytes (§6.5). Schreiben ist vor gleichzeitigen Aufrufen
/// geschützt; gelesen wird von einem Aufrufer.
/// </summary>
public sealed class LiveChannel : IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly byte[] _buffer = new byte[64 * 1024];
    private int _start;
    private int _end;
    private int _disposed;

    /// <summary>Über einen Strom (Pipe, Socket, Test).</summary>
    public LiveChannel(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
    }

    /// <summary>Der Strom.</summary>
    public Stream Stream => _stream;

    /// <summary>
    /// Liest die nächste Nachricht; null am Ende des Stroms. Eine Zeile über der Grenze gibt <see cref="AutomationCodes.Size"/>
    /// (danach ist die Verbindung nicht mehr brauchbar), kein JSON-Objekt <see cref="LiveProtocolException"/>.
    /// </summary>
    public async Task<JsonObject?> ReadAsync(CancellationToken cancellationToken)
    {
        var line = new ArrayBufferWriter<byte>();
        while (true)
        {
            if (_start < _end)
            {
                int newline = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
                int take = (newline < 0 ? _end : newline) - _start;
                AutomationLimits.CheckLiveMessage((long)line.WrittenCount + take);
                line.Write(_buffer.AsSpan(_start, take));
                _start += take;
                if (newline >= 0)
                {
                    _start++;
                    var bytes = line.WrittenSpan;
                    // Leere Zeilen (z. B. „\r\n“ am Ende) überspringen
                    if (bytes.Length == 0 || (bytes.Length == 1 && bytes[0] == (byte)'\r'))
                    {
                        line.Clear();
                        continue;
                    }
                    return Parse(bytes);
                }
            }
            _start = 0;
            _end = await _stream.ReadAsync(_buffer, cancellationToken).ConfigureAwait(false);
            if (_end == 0) return line.WrittenCount == 0 ? null : Parse(line.WrittenSpan);
        }
    }

    private static JsonObject Parse(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return JsonNode.Parse(bytes) as JsonObject ?? throw new LiveProtocolException(LiveStrings.Live_Protocol_Invalid);
        }
        catch (JsonException ex)
        {
            throw new LiveProtocolException(LiveStrings.Live_Protocol_Invalid, ex);
        }
    }

    /// <summary>Schreibt eine Nachricht als eine Zeile und leert den Puffer.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.Size"/>, wenn die Nachricht über der Grenze liegt (nichts geschrieben).</exception>
    public async Task WriteAsync(JsonObject message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = message.ToJsonString(LiveProtocol.JsonText);
        int length = Encoding.UTF8.GetByteCount(text);
        AutomationLimits.CheckLiveMessage(length);
        // Nachricht und Zeilenende in einem Schreibvorgang
        var bytes = new byte[length + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        bytes[length] = (byte)'\n';
        await _write.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _write.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _stream.DisposeAsync().ConfigureAwait(false);
        _write.Dispose();
    }
}

/// <summary>Eine Nachricht der Live-Verbindung ist kein gültiges JSON-Objekt.</summary>
public sealed class LiveProtocolException : Exception
{
    /// <summary>Mit Meldung.</summary>
    public LiveProtocolException(string message) : base(message) { }

    /// <summary>Mit Meldung und Ursache.</summary>
    public LiveProtocolException(string message, Exception inner) : base(message, inner) { }
}
