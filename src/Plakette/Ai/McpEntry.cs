// SPDX-License-Identifier: MIT
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Plakette.Cli;
using Plakette.Core.Automation;

namespace Plakette.Ai;

/// <summary>
/// Betriebsart <c>Plakette.exe mcp</c> (Spezifikation 0.3 §6.1, Baustein C9): ein MCP-Server über stdio ohne Oberfläche. Auf
/// stdout steht ausschließlich MCP (eine JSON-RPC-Nachricht je Zeile, UTF-8 ohne BOM, rohe Ströme); alles andere geht nach
/// stderr oder gar nicht. Bei EOF auf stdin endet der Prozess; es gibt keinen Strg+C-Handler und keine Konsolensitzung.
/// Protokoll 2026-07-28 (<c>server/discover</c>, zustandslos) und das ältere <c>initialize</c> (2025-11-25) – beides vom SDK.
/// </summary>
internal static class McpEntry
{
    /// <summary>Das Befehlswort.</summary>
    public const string Word = "mcp";

    /// <summary>Name des Servers in <c>serverInfo</c>.</summary>
    public const string ServerName = "plakette";

    /// <summary>
    /// Startet Plakette als MCP-Server? <paramref name="args"/>[0] ist „mcp“ (ohne Groß-/Kleinschreibung) und danach folgt
    /// weder <c>--anleitung</c> noch <c>--setup</c> (noch eine Hilfe) – auch wenn im Arbeitsordner eine Datei „mcp“ liegt.
    /// </summary>
    public static bool IsServer(string[] args) =>
        args.Length >= 1 && args[0].Trim().Equals(Word, StringComparison.OrdinalIgnoreCase) && !McpSetupCommand.Handles(args);

    /// <summary>
    /// Allererster Schritt in <c>Main</c> (§6.1): stdout gehört ab jetzt nur dem Protokoll – was sonst auf
    /// <see cref="Console.Out"/> schriebe, landet auf stderr.
    /// </summary>
    public static StartOptions Begin()
    {
        Console.SetOut(Console.Error);
        return new StartOptions(AppMode.Mcp);
    }

    /// <summary>Der Server über die rohen Ströme stdin/stdout, bis stdin endet; Exitcode 0.</summary>
    public static int Run()
    {
        // Rohe Ströme ohne Codepage-Writer; das SDK schreibt UTF-8 ohne BOM, eine Nachricht je Zeile
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        // C10: die Live-Verbindung zur laufenden App des Benutzers
        RunAsync(input, output, new McpEnvironment { Live = LiveDocuments.ForCurrentUser() }, CancellationToken.None).GetAwaiter().GetResult();
        return CommandLine.ExitOk;
    }

    /// <summary>Der Server über beliebige Ströme (stdio, Tests im Prozess), bis der Eingang endet oder abgebrochen wird.</summary>
    public static async Task RunAsync(Stream input, Stream output, McpEnvironment environment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        var options = CreateOptions(environment, out _);
        await using var transport = new StreamServerTransport(input, output, ServerName);
        await using var server = McpServer.Create(transport, options);
        try
        {
            await server.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Abbruch von außen (Tests): ein normales Ende
        }
    }

    /// <summary>
    /// Die Optionen des Servers: Name und Version, Anweisungen, Werkzeuge (feste Liste), Ressourcen und Prompts – direkt
    /// aufgebaut, ohne Generic Host und ohne Konsolen-Logger (§3).
    /// </summary>
    internal static McpServerOptions CreateOptions(McpEnvironment environment, out PlaketteTools tools)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var registry = new PlaketteTools(environment);
        tools = registry;
        var resources = new McpResources(environment);
        return new McpServerOptions
        {
            ServerInfo = new Implementation { Name = ServerName, Title = "Plakette", Version = AppInfo.Version },
            ServerInstructions = ServerInstructions.Text,
            Capabilities = new ServerCapabilities
            {
                Tools = new ToolsCapability { ListChanged = false },
                Resources = new ResourcesCapability { Subscribe = false, ListChanged = false },
                Prompts = new PromptsCapability { ListChanged = false },
            },
            Handlers = new McpServerHandlers
            {
                // tools/list steht ab Serverstart fest (§6.4); Einstellungen gelten bei jedem Aufruf
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = registry.ProtocolTools }),
                CallToolHandler = registry.CallAsync,
                ListResourcesHandler = (_, _) => ValueTask.FromResult(new ListResourcesResult { Resources = McpResources.List() }),
                ListResourceTemplatesHandler = (_, _) => ValueTask.FromResult(new ListResourceTemplatesResult { ResourceTemplates = McpResources.Templates() }),
                ReadResourceHandler = (request, _) => ValueTask.FromResult(resources.Read(request.Params?.Uri ?? "")),
                ListPromptsHandler = (_, _) => ValueTask.FromResult(new ListPromptsResult { Prompts = McpPrompts.List() }),
                GetPromptHandler = (request, _) => ValueTask.FromResult(GetPrompt(environment, request.Params?.Name ?? "", request.Params?.Arguments)),
            },
        };
    }

    /// <summary>
    /// Ein Prompt – wie Werkzeuge und Ressourcen nur mit <c>ai.enabled</c> (Einstellungen und Richtlinien bei jedem Aufruf neu).
    /// </summary>
    /// <exception cref="McpProtocolException">KI-Assistenten abgeschaltet oder unbekannter Prompt.</exception>
    private static GetPromptResult GetPrompt(McpEnvironment environment, string name, IDictionary<string, JsonElement>? arguments)
    {
        var policy = AutomationPolicy.Load(environment.Layers(), environment.SettingsPath, environment.Environment);
        if (policy.Check(AutomationAction.Read) is { } denial) throw new McpProtocolException(denial.Message, McpErrorCode.InvalidRequest);
        return McpPrompts.Get(name, PromptArguments(arguments));
    }

    private static Dictionary<string, string> PromptArguments(IDictionary<string, JsonElement>? arguments)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in arguments ?? new Dictionary<string, JsonElement>())
            result[key] = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText();
        return result;
    }
}
