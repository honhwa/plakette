// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Plakette.Core.Automation;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Security;
using Plakette.Core.Zpl;

namespace Plakette.Ai;

/// <summary>Ein Werkzeug des MCP-Servers: Beschreibung für <c>tools/list</c> und die Ausführung.</summary>
/// <param name="Tool">Name, Titel, Beschreibung, Schemata, Annotationen und <c>_meta</c> (englisch, fest; E3).</param>
/// <param name="Arguments">Die erlaubten Argumente (Namen aus dem Eingabeschema).</param>
/// <param name="Handler">Die Ausführung (läuft im Bereich der KI, mit Tor und Abbruch).</param>
internal sealed record ToolDefinition(Tool Tool, IReadOnlyList<string> Arguments, Func<ToolCall, Task<ToolOutcome>> Handler)
{
    /// <summary>Schreibt das Werkzeug (nicht <c>readOnlyHint</c>)? Dann gilt das globale Tor.</summary>
    public bool Writes => Tool.Annotations?.ReadOnlyHint != true;
}

/// <summary>Ein laufender Werkzeugaufruf.</summary>
/// <param name="Arguments">Die geprüften Argumente.</param>
/// <param name="Policy">Die Leitplanken aus den Einstellungen dieses Aufrufs.</param>
/// <param name="Client">Name und Version des Clients (oder „unbekannter MCP-Client“).</param>
/// <param name="CancellationToken">Abbruch (<c>notifications/cancelled</c>, Ende der Verbindung).</param>
internal sealed record ToolCall(ToolArguments Arguments, AutomationPolicy Policy, string Client, CancellationToken CancellationToken)
{
    /// <summary>Für das Aktivitätsprotokoll: Kennung des Dokuments.</summary>
    public string? LoggedDocument { get; set; }

    /// <summary>Für das Aktivitätsprotokoll: Pfad aus dem Aufruf.</summary>
    public string? LoggedPath { get; set; }
}

/// <summary>Eine Liste, die <see cref="PlaketteTools.Fit(JsonObject, IReadOnlyList{FitList}, int)"/> kürzen darf.</summary>
/// <param name="Container">Das Objekt mit der Liste (bekommt <c>truncated</c> und die volle Anzahl).</param>
/// <param name="List">Name der Liste.</param>
/// <param name="TotalKey">Name für die volle Anzahl; null = keiner.</param>
internal sealed record FitList(JsonObject Container, string List, string? TotalKey);

/// <summary>Ergebnis eines Werkzeugs mit den Angaben für das Protokoll.</summary>
/// <param name="Result">Das Ergebnis für den Client.</param>
/// <param name="Revision">Revision des Dokuments danach; null = keine.</param>
internal sealed record ToolOutcome(CallToolResult Result, int? Revision = null);

/// <summary>
/// Die Werkzeuge des MCP-Servers <c>Plakette.exe mcp</c> (Spezifikation 0.3 §6.4, Baustein C9): feste Liste in der
/// Reihenfolge der Tabelle, alle Annotationen ausdrücklich gesetzt. Jeder Aufruf liest Einstellungen und Richtlinien neu
/// (<see cref="AutomationPolicy"/>), setzt den Pfad-Wächter aus ihnen und läuft im Bereich
/// <see cref="PathGuard.TrustedHostsOnly"/> (§6.8). Schreibende Werkzeuge laufen nacheinander (globales Tor, wegen
/// statischem Zustand im Kern); lesende sperren je Dokument. Fachliche Fehler kommen als <c>isError</c> mit
/// <c>{code, message}</c>; jeder Aufruf steht ohne Inhalte im Aktivitätsprotokoll.
/// </summary>
/// <remarks>
/// Die Logik ruft direkt den Kern (<c>LabelFile</c>, <c>LabelImport</c>, <c>LabelExport</c>, <c>StockCatalog</c>,
/// <c>TemplateLibrary</c>, <c>PrinterLanguages</c>, Automationskern). Die Teile <c>PlaketteTools.Live.cs</c> (C10) und
/// <c>PlaketteTools.Print.cs</c> (C11) hängen ihre Werkzeuge über <see cref="AddPrintTools"/> und <see cref="AddLiveTools"/>
/// an der Stelle der Tabelle an.
/// </remarks>
internal sealed partial class PlaketteTools
{
    /// <summary>Schlüssel für die größte Länge eines Textergebnisses (Claude Code).</summary>
    public const string MaxResultSizeKey = "anthropic/maxResultSizeChars";

    private readonly McpEnvironment _env;
    private readonly AutomationWorkspace _workspace;
    private readonly AiActivityLog _log;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly List<ToolDefinition> _tools;

    /// <summary>Mit der Umgebung; die Liste der Werkzeuge steht danach fest.</summary>
    public PlaketteTools(McpEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _env = environment;
        _workspace = new AutomationWorkspace(environment.Clock, environment.Random);
        _log = new AiActivityLog(environment.LogFolder, environment.LogRotateBytes);
        _tools = BuildTools();
    }

    /// <summary>Der Arbeitsbereich (Tests).</summary>
    internal AutomationWorkspace Workspace => _workspace;

    /// <summary>Das Aktivitätsprotokoll.</summary>
    internal AiActivityLog ActivityLog => _log;

    /// <summary>Die Werkzeuge in fester Reihenfolge.</summary>
    public IReadOnlyList<ToolDefinition> Definitions => _tools;

    /// <summary>Die Werkzeuge für <c>tools/list</c>.</summary>
    public IList<Tool> ProtocolTools => [.. _tools.Select(t => t.Tool)];

    private List<ToolDefinition> BuildTools()
    {
        var tools = new List<ToolDefinition>();
        AddInfoTools(tools);
        AddLabelTools(tools);
        AddLibraryTools(tools);
        // Einrichtung durch die KI: setup_guide, printer_discover, printer_add, printer_media_query, printer_media_set
        AddSetupTools(tools);
        // Gespeicherte Datenquellen (nur lesen)
        AddDataSourceTools(tools);
        // C11: printer_status, print (nur, wenn ai.allowPrint beim Start galt)
        AddPrintTools(tools);
        // C10: live_status … live_disconnect (immer gelistet)
        AddLiveTools(tools);
        return tools;
    }

    /// <summary>C11 hängt hier <c>printer_status</c> und <c>print</c> an (PlaketteTools.Print.cs).</summary>
    partial void AddPrintTools(List<ToolDefinition> tools);

    /// <summary>C10 hängt hier die <c>live_*</c>-Werkzeuge an (PlaketteTools.Live.cs).</summary>
    partial void AddLiveTools(List<ToolDefinition> tools);

    // ================= Aufruf =================

    /// <summary>Führt einen Aufruf aus (Handler für <c>tools/call</c>).</summary>
    /// <exception cref="McpProtocolException">Unbekanntes Werkzeug (Protokollfehler).</exception>
    public async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = request.Params?.Name ?? "";
        var definition = _tools.FirstOrDefault(t => t.Tool.Name == name)
            ?? throw new McpProtocolException(string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Tool_Unknown, name), McpErrorCode.InvalidParams);
        var client = ClientName(request.Server?.ClientInfo);
        var arguments = new JsonObject();
        foreach (var (key, value) in request.Params?.Arguments ?? new Dictionary<string, JsonElement>())
            arguments[key] = JsonNode.Parse(value.GetRawText());
        return await CallAsync(definition, arguments, client, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Führt einen Aufruf mit schon gelesenen Argumenten aus (auch für Tests).</summary>
    internal async Task<CallToolResult> CallAsync(ToolDefinition definition, JsonObject arguments, string client, CancellationToken cancellationToken)
    {
        string code = "ok";
        ToolCall? call = null;
        int? revision = null;
        try
        {
            // Größe der Eingabe zuerst (vor jeder Arbeit)
            AutomationLimits.CheckInput(Encoding.UTF8.GetByteCount(arguments.ToJsonString()));
            // Einstellungen und Richtlinien bei jedem Aufruf neu (wirken ohne Neustart); Pfad-Wächter aus ihnen (§6.1)
            var policy = AutomationPolicy.Load(_env.Layers(), _env.SettingsPath, _env.Environment);
            PathGuard.Configure(policy.Settings.RemoteFiles, policy.Settings.TrustedFileHosts);
            if (policy.Check(AutomationAction.Read) is { Code: AutomationCodes.Disabled } disabled) throw disabled.ToException();
            // Gespeicherte Datenquellen: Bibliotheken und Firmendatei aus den Einstellungen dieses Aufrufs
            UI.Options.AppOptions.SyncDataSources(policy.Settings);
            call = new ToolCall(new ToolArguments(arguments, definition.Arguments), policy, client, cancellationToken);
            var outcome = await RunAsync(definition, call).ConfigureAwait(false);
            revision = outcome.Revision;
            if (outcome.Result.IsError == true) code = ErrorCode(outcome.Result) ?? AutomationCodes.Failed;
            return outcome.Result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            code = "cancelled";
            throw;
        }
        catch (Exception ex) when (Fault(ex) is { } fault)
        {
            code = fault.Code;
            return Error(fault);
        }
        catch (Exception)
        {
            // Geht an das SDK (z. B. ein Abbruch ohne Wunsch des Clients): im Protokoll nie als „ok“
            code = AutomationCodes.Failed;
            throw;
        }
        finally
        {
            _log.Write(new AiActivity(_env.Clock.Now, definition.Tool.Name, code, client, call?.LoggedDocument, call?.LoggedPath, revision));
        }
    }

    private async Task<ToolOutcome> RunAsync(ToolDefinition definition, ToolCall call)
    {
        // Schreibende Werkzeuge nacheinander (statischer Zustand im Kern, z. B. PrintGate); lesende sperren je Dokument
        bool gated = definition.Writes;
        if (gated) await _writeGate.WaitAsync(call.CancellationToken).ConfigureAwait(false);
        try
        {
            // Druckwege und Funktionsschalter des Kerns lesen die Einstellungen dieses Aufrufs; Pfade nur von
            // vertrauenswürdigen Rechnern, ohne Rückfrage (§6.8, SEC-039, SEC-044) – auch in dem, was der Aufruf startet
            using var settings = PrintGate.UseSettings(() => call.Policy.Settings, local: true);
            using var scope = PathGuard.TrustedHostsOnly();
            return await Task.Run(() => definition.Handler(call), call.CancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (gated) _writeGate.Release();
        }
    }

    /// <summary>„Name Version“ des Clients, sonst „unbekannter MCP-Client“ (Spezifikation 0.3 §6.1).</summary>
    internal static string ClientName(Implementation? client)
    {
        var name = client?.Name?.Trim();
        if (string.IsNullOrEmpty(name)) return AiStrings.Ai_Client_Unknown;
        var version = client!.Version?.Trim();
        return string.IsNullOrEmpty(version) ? name : name + " " + version;
    }

    /// <summary>
    /// Ordnet einen Fehler einem festen Code zu (fachliche Fehler); null = kein erwarteter Fehler (dann geht er an das SDK).
    /// Meldungen sind übersetzt und enthalten nie Geheimnisse.
    /// </summary>
    internal static AutomationException? Fault(Exception ex) => ex switch
    {
        AutomationException automation => automation,
        LabelFileException file => new AutomationException(AutomationCodes.FileInvalid, file.Message, file),
        LabelImportException import => new AutomationException(AutomationCodes.ImportFailed, import.Message, import),
        LabelExportException export => new AutomationException(AutomationCodes.ItemError, export.Message, export),
        ZplException zpl => new AutomationException(AutomationCodes.ItemError, ZplMessage(zpl), zpl),
        LibraryException library => new AutomationException(library.Code, library.Message, library),
        DatabaseException database => new AutomationException(AutomationCodes.DataError, database.Message, database),
        GlobalVariableException globals => new AutomationException(AutomationCodes.DataError, globals.Message, globals),
        IOException or UnauthorizedAccessException => new AutomationException(AutomationCodes.Io, ex.Message, ex),
        OperationCanceledException => null,
        OutOfMemoryException => null,
        // Unerwartet: nur die Art des Fehlers (nie ein roher Text mit möglichen Interna)
        _ => Unexpected(ex),
    };

    private static AutomationException Unexpected(Exception ex)
    {
        Trace.TraceWarning($"Plakette: Werkzeug der KI gescheitert: {ex.GetType().FullName}");
        return new AutomationException(AutomationCodes.Failed, string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Failed, ex.GetType().Name), ex);
    }

    private static string ZplMessage(ZplException ex) =>
        ex.Errors.Count == 0 ? ex.Message : string.Join(Environment.NewLine, ex.Errors.Select(e => e.Message).Distinct(StringComparer.Ordinal));

    /// <summary>
    /// Ein fachlicher Fehler als Ergebnis: <c>isError: true</c> und <c>{code, message, …}</c> als Text mit höchstens
    /// <see cref="AutomationLimits.MaxTextChars"/> Zeichen (§6.5, <see cref="ErrorJson"/>).
    /// </summary>
    internal static CallToolResult Error(AutomationException ex) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = ErrorJson(ex).ToJsonString(JsonText) }],
    };

    /// <summary>
    /// <c>{code, message, …}</c> eines Fehlers mit höchstens <paramref name="maxChars"/> Zeichen (§6.5). Meldungen aus
    /// vielen Fehlern eines Etiketts (z. B. tausende ungültige Strichcodes) werden an ganzen Zeilen gekürzt; danach steht
    /// ein übersetzter Hinweis auf die ausgelassenen Zeilen, dazu <c>truncated: true</c> und <c>messageLines</c> mit der
    /// vollen Anzahl. Eine einzelne zu lange Zeile wird mit „…“ abgeschnitten. Passen die übrigen Angaben nicht, bleiben
    /// nur Code und Meldung.
    /// </summary>
    internal static JsonObject ErrorJson(AutomationException ex, int maxChars = AutomationLimits.MaxTextChars)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var json = ex.ToJson();
        if (TextLength(json) <= maxChars) return json;
        var lines = ex.Message.Split(["\r\n", "\n"], StringSplitOptions.None);
        json["message"] = "";
        json["truncated"] = true;
        json["messageLines"] = lines.Length;
        // Hinweis mit der größten möglichen Zahl und dem längeren von Einzahl/Mehrzahl (vorsichtig), Zeilenende davor
        int note = EncodedLength(Environment.NewLine) + Math.Max(EncodedLength(MoreLines(lines.Length)), EncodedLength(MoreLines(1)));
        if (TextLength(json) + note + 1 > maxChars)
            json = new JsonObject { ["code"] = ex.Code, ["message"] = "", ["truncated"] = true, ["messageLines"] = lines.Length };
        long room = maxChars - (long)TextLength(json) - note;
        int separator = EncodedLength(Environment.NewLine);
        var kept = new StringBuilder();
        long used = 0;
        int keep = 0;
        while (keep < lines.Length)
        {
            long add = EncodedLength(lines[keep]) + (keep > 0 ? separator : 0);
            if (used + add > room) break;
            if (keep > 0) kept.Append(Environment.NewLine);
            kept.Append(lines[keep]);
            used += add;
            keep++;
        }
        if (keep == 0)
        {
            // Schon die erste Zeile ist zu lang: so viel von ihr, wie mit „…“ passt (nie ein halbes Ersatzzeichenpaar)
            kept.Append(Prefix(lines[0], room - EncodedLength("…"))).Append('…');
            keep = 1;
        }
        if (keep < lines.Length)
            kept.Append(Environment.NewLine).Append(MoreLines(lines.Length - keep));
        json["message"] = kept.ToString();
        return json;
    }

    /// <summary>
    /// Übersetzter Hinweis auf <paramref name="omitted"/> ausgelassene Zeilen einer gekürzten Fehlermeldung: Einzahl
    /// (<c>Ai_Message_MoreOne</c>) für genau eine Zeile, sonst Mehrzahl (<c>Ai_Message_More</c>).
    /// </summary>
    internal static string MoreLines(int omitted) => omitted == 1
        ? AiStrings.Ai_Message_MoreOne
        : string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Message_More, omitted);

    // Länge eines Texts im JSON (mit Maskierung, ohne Anführungszeichen), wie JsonText ihn schreibt
    private static int EncodedLength(string text) => JsonValue.Create(text).ToJsonString(JsonText).Length - 2;

    // Der längste Anfang von text, dessen JSON-Form höchstens maxChars Zeichen hat
    private static string Prefix(string text, long maxChars)
    {
        int low = 0, high = (int)Math.Clamp(maxChars, 0, text.Length);
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (EncodedLength(Cut(text, middle)) <= maxChars) low = middle;
            else high = middle - 1;
        }
        return Cut(text, low);

        static string Cut(string value, int length) =>
            length > 0 && length < value.Length && char.IsHighSurrogate(value[length - 1]) ? value[..(length - 1)] : value[..length];
    }

    private static string? ErrorCode(CallToolResult result)
    {
        if (result.Content.FirstOrDefault() is not TextContentBlock text) return null;
        try
        {
            return JsonNode.Parse(text.Text)?["code"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    // ================= Ergebnisse =================

    /// <summary>JSON-Ausgabe der Ergebnisse: kompakt, Umlaute lesbar.</summary>
    internal static readonly JsonSerializerOptions JsonText = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Ein JSON-Ergebnis als Text (große Ergebnisse ohne <c>outputSchema</c>).</summary>
    internal static ToolOutcome Json(JsonNode value, int? revision = null) =>
        new(new CallToolResult { Content = [new TextContentBlock { Text = value.ToJsonString(JsonText) }] }, revision);

    /// <summary>Ein kleines Ergebnis mit <c>structuredContent</c> (passt zum <c>outputSchema</c>) und demselben JSON als Text.</summary>
    internal static ToolOutcome Structured(JsonObject value, int? revision = null)
    {
        var text = value.ToJsonString(JsonText);
        return new(new CallToolResult
        {
            Content = [new TextContentBlock { Text = text }],
            StructuredContent = JsonDocument.Parse(text).RootElement.Clone(),
        }, revision);
    }

    /// <summary>Platz für den zweiten Text einer Seite (<c>{nextCursor, totalChars}</c>) innerhalb der Grenze des Ergebnisses.</summary>
    internal const int PageInfoChars = 200;

    /// <summary>
    /// Ein langes Textergebnis seitenweise (§6.5): passt es, als ein Text; sonst der Ausschnitt und ein zweiter Text
    /// <c>{nextCursor, totalChars}</c>, zusammen höchstens <paramref name="maxChars"/> Zeichen.
    /// </summary>
    /// <param name="text">Das ganze Ergebnis.</param>
    /// <param name="cursor">Kennung der Seite aus dem Aufruf; null = erste Seite.</param>
    /// <param name="maxChars">Grenze des Ergebnisses in Zeichen.</param>
    /// <param name="revision">Revision des Dokuments für das Protokoll.</param>
    /// <param name="wrapCursor">Verpackt die Kennung der nächsten Seite (z. B. mit der Uhrzeit der Auflösung); null = unverändert.</param>
    internal static ToolOutcome Paged(string text, string? cursor, int maxChars, int? revision = null, Func<string, string>? wrapCursor = null)
    {
        if (cursor is null && text.Length <= maxChars) return new(new CallToolResult { Content = [new TextContentBlock { Text = text }] }, revision);
        TextPage page;
        try
        {
            page = AutomationLimits.Page(text, cursor, maxChars - PageInfoChars);
        }
        catch (ArgumentException ex)
        {
            throw new AutomationException(AutomationCodes.Argument, ex.Message, ex);
        }
        var next = page.NextCursor is { } inner && wrapCursor is not null ? wrapCursor(inner) : page.NextCursor;
        var info = new JsonObject { ["nextCursor"] = next, ["totalChars"] = page.TotalChars };
        return new(new CallToolResult { Content = [new TextContentBlock { Text = page.Text }, new TextContentBlock { Text = info.ToJsonString(JsonText) }] }, revision);
    }

    /// <summary>Länge des JSON-Textes, wie ihn <see cref="Json"/> bzw. <see cref="Structured"/> ausgeben.</summary>
    internal static int TextLength(JsonNode value) => value.ToJsonString(JsonText).Length;

    /// <summary>
    /// Kürzt die Liste <paramref name="list"/> in <paramref name="container"/> von hinten, bis der Text von <paramref name="root"/>
    /// höchstens <paramref name="maxChars"/> Zeichen hat (§6.5). Gekürzt wird nur, wenn nötig; dann steht in
    /// <paramref name="container"/> <c>truncated: true</c> und – mit <paramref name="totalKey"/> – die volle Anzahl.
    /// </summary>
    /// <returns>Wurde gekürzt?</returns>
    internal static bool Fit(JsonObject root, JsonObject container, string list, string? totalKey, int maxChars = AutomationLimits.MaxTextChars) =>
        Fit(root, [new FitList(container, list, totalKey)], maxChars);

    /// <summary>
    /// Kürzt mehrere Listen gemeinsam, bis der Text von <paramref name="root"/> höchstens <paramref name="maxChars"/> Zeichen
    /// hat (§6.5). Der freie Platz wird gleichmäßig verteilt: Listen, die in ihren Anteil passen, bleiben ganz; was sie
    /// übrig lassen, bekommen die längeren. So leert eine lange Liste nie eine kurze. Jede gekürzte Liste verliert Einträge
    /// von hinten; in ihrem Behälter steht dann <c>truncated: true</c> und – mit <see cref="FitList.TotalKey"/> – die volle
    /// Anzahl.
    /// </summary>
    /// <returns>Wurde eine Liste gekürzt?</returns>
    internal static bool Fit(JsonObject root, IReadOnlyList<FitList> lists, int maxChars = AutomationLimits.MaxTextChars)
    {
        if (TextLength(root) <= maxChars) return false;
        var present = lists.Where(l => l.Container[l.List] is JsonArray).ToList();
        if (present.Count == 0) return false;
        // Hatte ein Behälter schon „truncated“ (von früher), bleibt es stehen
        var marked = present.Select(l => l.Container).Distinct().Where(c => c["truncated"] is JsonValue v && v.GetValueKind() == JsonValueKind.True).ToHashSet();
        var items = new List<List<JsonNode?>>();
        var lengths = new List<List<int>>();
        var full = new long[present.Count];
        for (int i = 0; i < present.Count; i++)
        {
            var array = (JsonArray)present[i].Container[present[i].List]!;
            items.Add([.. array]);
            // Kompakte Ausgabe: Länge einer Liste = Summe der Einträge + Kommas dazwischen (genau, ohne jedes Mal neu zu schreiben)
            lengths.Add([.. items[i].Select(n => n is null ? 4 : TextLength(n))]);
            full[i] = lengths[i].Sum(l => (long)l) + Math.Max(0, items[i].Count - 1);
            array.Clear();
        }
        // Rest mit allen Merkmalen (vorsichtig: nicht gekürzte Listen verlieren sie danach wieder, der Text wird nur kürzer)
        foreach (var (container, list, totalKey) in present)
        {
            container["truncated"] = true;
            if (totalKey is not null) container[totalKey] = items[present.FindIndex(p => p.Container == container && p.List == list)].Count;
        }
        long room = Math.Max(0, maxChars - (long)TextLength(root));
        // Gleichmäßig verteilen, die kürzesten Listen zuerst
        var budget = new long[present.Count];
        int left = present.Count;
        foreach (int i in Enumerable.Range(0, present.Count).OrderBy(i => full[i]))
        {
            budget[i] = Math.Min(full[i], room / left);
            room -= budget[i];
            left--;
        }
        bool cut = false;
        var truncatedContainers = new HashSet<JsonObject>(marked);
        for (int i = 0; i < present.Count; i++)
        {
            var (container, list, totalKey) = present[i];
            var array = (JsonArray)container[list]!;
            long length = 0;
            int keep = 0;
            while (keep < items[i].Count && length + lengths[i][keep] + (keep > 0 ? 1 : 0) <= budget[i])
            {
                length += lengths[i][keep] + (keep > 0 ? 1 : 0);
                keep++;
            }
            foreach (var item in items[i].Take(keep)) array.Add(item);
            if (keep < items[i].Count)
            {
                cut = true;
                truncatedContainers.Add(container);
            }
            else if (totalKey is not null)
            {
                container.Remove(totalKey);
            }
        }
        foreach (var container in present.Select(l => l.Container).Distinct())
            if (!truncatedContainers.Contains(container)) container.Remove("truncated");
        return cut;
    }

    // ================= Beschreibung der Werkzeuge =================

    /// <summary>
    /// Ein Werkzeug mit allen vier Annotationen und Titel (das SDK hätte sonst <c>destructive</c> und <c>openWorld</c> an);
    /// Schemata als JSON Schema 2020-12.
    /// </summary>
    internal static Tool Describe(string name, string title, string description, string inputSchema, string? outputSchema,
        bool readOnly, bool destructive, bool idempotent, bool openWorld, int? maxResultChars = null)
    {
        var tool = new Tool
        {
            Name = name,
            Title = title,
            Description = description,
            InputSchema = Schema(inputSchema),
            OutputSchema = outputSchema is null ? null : Schema(outputSchema),
            Annotations = new ToolAnnotations
            {
                Title = title,
                ReadOnlyHint = readOnly,
                DestructiveHint = destructive,
                IdempotentHint = idempotent,
                OpenWorldHint = openWorld,
            },
        };
        if (maxResultChars is { } max) tool.Meta = new JsonObject { [MaxResultSizeKey] = max };
        return tool;
    }

    /// <summary>Das Schema mit <c>$schema</c> (2020-12), Typ <c>object</c>.</summary>
    private static JsonElement Schema(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        var result = new JsonObject { ["$schema"] = "https://json-schema.org/draft/2020-12/schema" };
        foreach (var (key, value) in node) result[key] = value?.DeepClone();
        return JsonDocument.Parse(result.ToJsonString()).RootElement.Clone();
    }

    /// <summary>Die Namen der Eigenschaften eines Eingabeschemas (erlaubte Argumente).</summary>
    internal static IReadOnlyList<string> ArgumentNames(Tool tool) =>
        tool.InputSchema.TryGetProperty("properties", out var properties) ? [.. properties.EnumerateObject().Select(p => p.Name)] : [];

    /// <summary>Legt ein Werkzeug an.</summary>
    private static ToolDefinition Define(Tool tool, Func<ToolCall, Task<ToolOutcome>> handler) => new(tool, ArgumentNames(tool), handler);

    /// <summary>Wie <see cref="Define(Tool, Func{ToolCall, Task{ToolOutcome}})"/> für synchrone Arbeit.</summary>
    private static ToolDefinition Define(Tool tool, Func<ToolCall, ToolOutcome> handler) =>
        new(tool, ArgumentNames(tool), call => Task.FromResult(handler(call)));

    // Wiederkehrende Teile der Eingabeschemata
    internal const string DocumentProperty = """
        "document": {"type": "string", "description": "Document ID returned by label_new, label_open, label_import or library_open (\"doc_…\"), or \"live\" for the label in the running Plakette app. An unknown or expired ID gives the error ai.document.unknown: open the file again."}
        """;

    internal const string PathProperty = """
        "path": {"type": "string", "description": "Path of a label file (.plakette, ZPL .zpl/.prn/.txt or a format of an import module) to read instead of a document ID."}
        """;

    internal const string LabelProperty = """
        "label": {"type": "integer", "minimum": 0, "description": "Index of the label in the file (0 = first)."}
        """;

    internal const string PageProperty = """
        "page": {"type": "string", "description": "Page: \"main\" (default), \"back\", \"header\", \"footer\" or a page ID."}
        """;

    internal const string CursorProperty = """
        "cursor": {"type": "string", "description": "nextCursor of the previous page."}
        """;

    internal const string ValuesProperty = """
        "values": {"type": "object", "additionalProperties": {"type": ["string", "number", "boolean"]}, "description": "Values of prompted variables (name -> value). Missing ones use their default value."}
        """;
}
